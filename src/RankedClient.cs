// Straftat Tournaments - a STRAFTAT mod (BepInEx 5).

#if RANKED_DEV
using System;
using System.Collections;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Steamworks;
using UnityEngine;
using UnityEngine.Networking;

namespace StraftatTournaments
{
    internal static class RankedClient
    {
        private const string Url = TournamentPlugin.Site + "/api/ranked/";
        private static string _token, _unconfirmed, _status = "Find a ranked opponent.", _connection = "Not connected";
        private static ulong _account;
        private static double _expires, _reservedUntil, _replyDeadline;
        private static float _started;
        private static JObject _reply;
        private static UnityWebRequest _poll;
        internal static double Now => Time.realtimeSinceStartupAsDouble;
        internal static double OfferUntil { get; private set; }
        internal static bool Reserved => _reservedUntil > Now && _account == LobbyState.Me;
        internal static bool Active { get; private set; }
        internal static bool Cancelling { get; private set; }
        internal static string Connection => _token != null && _expires <= Now ? "Session expired" : _connection;
        internal static string Status
        {
            get
            {
                if (Reserved) return "Match confirmed. Your place is reserved.";
                if (Cancelling) return "Cancelling...";
                if (_started == 0) return _status;
                int seconds = (int)(Time.realtimeSinceStartup - _started);
                return $"Searching   {seconds / 60:00}:{seconds % 60:00}";
            }
        }

        internal static void Find()
        {
            if (Active || Reserved || RankedLobby.Blocked() != null) return;
            _reservedUntil = 0;
            if (_account != LobbyState.Me || _expires <= Now) _token = null;
            _account = LobbyState.Me;
            Active = true;
            _status = "Connecting...";
            TournamentPlugin.I.StartCoroutine(Search());
        }

        internal static void Cancel()
        {
            if (!Active || Cancelling) return;
            Cancelling = true;
            InterruptPoll();
        }

        // Only a status read can be discarded. A write may already have reached the server.
        private static void InterruptPoll()
        {
            _poll?.Abort();
            _poll = null;
        }

        private static bool Stopped()
        {
            if (_account != LobbyState.Me || RankedLobby.Blocked() != null) Cancel();
            return Cancelling;
        }

        // One request at a time. Keep the search key until even a late join has been withdrawn.
        private static IEnumerator Search()
        {
            string search = null, pair = null;
            Ranked.Offer offer = null;
            bool accept = false;
            long lease = 0;
            float renew = 0;
            var pause = new WaitForSecondsRealtime(0.1f);
            bool Mismatch() => Text("search") != search || (pair != null && Text("pair") != pair);
            try
            {
                while (!Stopped())
                {
                    if (_token == null || _expires <= Now || (pair == null && _expires <= Now + 60))
                    {
                        yield return SignIn();
                        if (Stopped() || _token == null || _expires <= Now + 60) break;
                    }

                    if (search == null)
                    {
                        yield return Send("queue", "GET");
                        if (Stopped() || _reply == null) break;
                        // A previous cancellation may still be in flight. Only start with a fresh idle key.
                        if (Text("status") != "idle" || Text("search") == _unconfirmed)
                        {
                            _status = "A previous search or match is still active.";
                            yield break;
                        }
                        search = Text("search");
                        if (!Guid.TryParseExact(search, "D", out _))
                        {
                            search = null;
                            break;
                        }
                        yield return Send("queue", "POST", new JObject { ["search"] = search });
                        renew = Time.realtimeSinceStartup + 20;
                    }
                    else if (accept && OfferUntil > Now)
                    {
                        yield return Send("accept", "POST", new JObject { ["search"] = search, ["pair"] = pair });
                        accept = false;
                        // A lost reply can still mean the server accepted the offer.
                        if (_reply == null && _token != null && !Stopped()) yield return Send("queue", "GET");
                    }
                    else if (pair == null && Time.realtimeSinceStartup >= renew)
                    {
                        yield return Send("queue", "PATCH", new JObject { ["search"] = search, ["expires"] = lease });
                        renew = Time.realtimeSinceStartup + 20;
                    }
                    else
                    {
                        accept = false;
                        yield return Send("queue", "GET");
                    }

                    // Never replace this search's keys with another offer's. Recheck once before ending it.
                    if (_reply != null && Text("status") != "idle" && Mismatch() && !Stopped())
                        yield return Send("queue", "GET");
                    if (accept && _reply == null) continue;
                    if (Confirmed(search, pair)) yield break;
                    if (Stopped() || _reply == null) break;
                    if (Text("status") == "idle" || Mismatch())
                    {
                        _status = pair == null ? "Search ended." : OfferUntil <= Now ? "Match offer expired." : "Match offer withdrawn.";
                        yield break;
                    }
                    if (Text("status") == "searching" && pair == null &&
                        long.TryParse(_reply["expires"]?.ToString(), out lease) && lease > 0)
                    {
                        if (_started == 0) _started = Time.realtimeSinceStartup;
                    }
                    else if (Text("status") == "paired" && Guid.TryParseExact(Text("pair"), "D", out _) &&
                        _reply["accepted"]?.Type == JTokenType.Boolean && _replyDeadline > 0)
                    {
                        // One fixed deadline per pair. A slower poll must not restart the countdown.
                        if (pair == null) OfferUntil = _replyDeadline;
                        pair = Text("pair");
                        _started = 0;
                        bool waiting = (bool)_reply["accepted"];
                        if (waiting || OfferUntil <= Now) accept = false;
                        _status = OfferUntil <= Now ? "Checking match status..." : waiting ? "Waiting for opponent..." :
                            accept ? "Accepting..." : "Match found.";
                        if (offer == null && OfferUntil > Now)
                            offer = Ranked.Offer.Show(() =>
                            {
                                accept = true;
                                _status = "Accepting...";
                                InterruptPoll();
                            });
                        if (offer != null) offer.Refresh(!waiting && !accept);
                    }
                    else break;
                    // Keep the two-second polling interval interruptible for both buttons.
                    double poll = Now + 2;
                    while (!accept && !Cancelling && Now < poll) yield return pause;
                }

                _status = Cancelling ? "Search cancelled." : "Ranked unavailable. Try again later.";
                if (offer != null) offer.gameObject.SetActive(false);
                if (Cancelling) _connection = _token == null || _account != LobbyState.Me ? "Not connected" : "Signed in with Steam";
                if (search == null) yield break;
                _reply = null;
                if (_token != null && _account == LobbyState.Me && _expires > Now)
                {
                    var body = new JObject { ["search"] = search };
                    if (pair != null) body["pair"] = pair;
                    yield return Send("queue", "DELETE", body);
                    // A pair may have formed while the cancellation was in flight.
                    if (pair == null && Text("search") == search && Text("status") == "paired" && Guid.TryParseExact(Text("pair"), "D", out _))
                    {
                        pair = Text("pair");
                        body["pair"] = pair;
                        yield return Send("queue", "DELETE", body);
                    }
                    if (Confirmed(search, pair)) yield break;
                }
                if (Text("search") != search || Text("status") != "idle")
                {
                    _unconfirmed = search;
                    _status = "Could not confirm cancellation. Waiting for expiry.";
                }
            }
            finally
            {
                if (offer != null) UnityEngine.Object.Destroy(offer.gameObject);
                OfferUntil = 0;
                _started = 0;
                _poll = null;
                _reply = null;
                Active = Cancelling = false;
            }
        }

        // The second acceptance may have won a race with cancellation.
        private static bool Confirmed(string search, string pair)
        {
            if (pair == null || Text("status") != "confirmed" || Text("search") != search ||
                Text("pair") != pair || _replyDeadline <= Now || _account != LobbyState.Me) return false;
            _reservedUntil = _replyDeadline;
            _status = "Reservation ended.";
            if (!Stopped()) Popup.Say("Match confirmed", "Both players accepted. Your place is reserved.");
            return true;
        }

        private static string TicketIdentity(string challenge)
        {
            // A leading zero keeps hex challenges with the high bit set positive.
            var value = BigInteger.Parse("0" + challenge, NumberStyles.HexNumber);
            var digits = new char[25];
            for (int i = digits.Length - 1; i >= 0; i--)
            {
                value = BigInteger.DivRem(value, 36, out var digit);
                digits[i] = "0123456789abcdefghijklmnopqrstuvwxyz"[(int)digit];
            }
            return "rd" + new string(digits);
        }

        private static IEnumerator SignIn()
        {
            _connection = "Connecting to the test server...";
            yield return Send("challenge", "POST");
            if (Stopped() || _reply == null) yield break;
            _connection = "Steam sign-in unavailable";
            string challenge = Text("challenge"), identity = Text("identity");
            if (!Regex.IsMatch(challenge, @"^[a-f0-9]{32}\z") || identity != TicketIdentity(challenge) || _replyDeadline <= Now) yield break;

            var handle = HAuthTicket.Invalid;
            Callback<GetTicketForWebApiResponse_t> callback = null;
            bool done = false;
            string ticket = null;
            try
            {
                try
                {
                    callback = Callback<GetTicketForWebApiResponse_t>.Create(r =>
                    {
                        if (r.m_hAuthTicket != handle) return;
                        done = true;
                        if (r.m_eResult == EResult.k_EResultOK && r.m_cubTicket > 0 && r.m_cubTicket <= r.m_rgubTicket?.Length)
                            ticket = BitConverter.ToString(r.m_rgubTicket, 0, r.m_cubTicket).Replace("-", "").ToLowerInvariant();
                    });
                    handle = SteamUser.GetAuthTicketForWebApi(identity);
                }
                catch { yield break; }
                if (handle == HAuthTicket.Invalid) yield break;
                _connection = "Signing in with Steam...";
                float until = Time.realtimeSinceStartup + 10;
                while (!done && !Cancelling && Time.realtimeSinceStartup < until) yield return null;
                _connection = "Steam sign-in failed";
                if (Stopped() || ticket == null || _replyDeadline <= Now) yield break;
                yield return Send("session", "POST", new JObject { ["challenge"] = challenge, ["ticket"] = ticket });
                if (Stopped() || !Regex.IsMatch(Text("token"), "^[a-f0-9]{64}$") || _replyDeadline <= Now + 60) yield break;
                _token = Text("token");
                _expires = _replyDeadline;
                _connection = "Signed in with Steam";
            }
            finally
            {
                callback?.Dispose();
                if (handle != HAuthTicket.Invalid)
                    try { SteamUser.CancelAuthTicket(handle); } catch { }
            }
        }

        private static string Text(string key) => _reply?[key]?.Type == JTokenType.String ? (string)_reply[key] : "";

        // Only log known reasons. An unexpected response can contain credentials.
        private static string UnauthorizedReason(string body)
        {
            string error;
            try { error = (string)JObject.Parse(body)["error"]; }
            catch { return "unreadable response"; }
            return error switch
            {
                "invalid or expired challenge" => "challenge rejected",
                "Steam couldn't verify this ticket" => "Steam ticket verification failed",
                "sign in first" => "session not recognized",
                _ => "unknown response"
            };
        }

        private static IEnumerator Send(string route, string method, JObject body = null)
        {
            _reply = null;
            _replyDeadline = 0;
            using var req = new UnityWebRequest(Url + route, method);
            req.redirectLimit = 0;
            req.timeout = 10;
            req.downloadHandler = new DownloadHandlerBuffer();
            bool authenticated = route == "queue" || route == "accept";
            if (authenticated) req.SetRequestHeader("Authorization", "Bearer " + _token);
            if (body != null)
            {
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body.ToString(Newtonsoft.Json.Formatting.None)));
                req.SetRequestHeader("Content-Type", "application/json");
            }
            UnityWebRequestAsyncOperation operation;
            double sent = Now;
            try { operation = req.SendWebRequest(); }
            catch { _connection = "Test server unavailable"; yield break; }
            if (method == "GET")
            {
                _poll = req;
                yield return operation;
                if (_poll == null) yield break;
                _poll = null;
            }
            else yield return operation;
            if (req.result == UnityWebRequest.Result.Success)
            {
                try
                {
                    _reply = JObject.Parse(req.downloadHandler.text);
                    // Count from send time to allow for transit without trusting the PC clock.
                    if (_reply["remaining"]?.Type is JTokenType.Float or JTokenType.Integer)
                        _replyDeadline = sent + (double)_reply["remaining"];
                }
                catch { _reply = null; _connection = "Invalid server response"; }
                if (_reply != null && authenticated && method != "DELETE") _connection = "Signed in with Steam";
            }
            else
            {
                if (req.responseCode == 401)
                {
                    if (authenticated) _token = null;
                    TournamentPlugin.Log.LogWarning($"Ranked {method} {route} returned HTTP 401 ({UnauthorizedReason(req.downloadHandler.text)}).");
                }
                _connection = req.responseCode == 403 ? "Account unavailable" :
                    req.responseCode == 401 ? "Sign-in failed" : "Test server unavailable";
            }
        }
    }
}
#endif
