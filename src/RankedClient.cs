// Straftat Tournaments - a STRAFTAT mod (BepInEx 5).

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
    internal static partial class RankedClient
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
        internal static bool WaitingInQueue => Active && _started > 0 && !Cancelling && OfferUntil <= 0;
        internal static bool CanReadQueues => (!Active || WaitingInQueue) && !Cancelling && _token != null && _expires > Now;
        private static double _nextCountLogin;
        private static ulong _countLoginOwner;
        internal static IEnumerator QueueCounts(ulong owner, bool searching, Func<bool> viewing, Action<int,int> show)
        {
            // No queue lease, card fetch or idle sign-in. Only renew while viewing the selector.
            bool Free() => owner != 0 && owner == LobbyState.Me && !Cancelling && !Returning && !Reserved &&
                (searching ? WaitingInQueue : !Active && _handoff == null && _following == null);
            int solo = -1, teams = -1;
            try
            {
                if (!Free() || !viewing()) yield break;
                if (!CanReadQueues || _account != owner)
                {
                    if (searching || CardLoading || !SteamUser.BLoggedOn() ||
                        (_countLoginOwner == owner && Now < _nextCountLogin)) yield break;
                    _countLoginOwner = owner;
                    _nextCountLogin = Now + 60;
                    _account = owner;
                    _token = null;
                    yield return SignIn(Login.Counts);
                }
                if (!Free() || !viewing() || !CanReadQueues || _account != owner) yield break;
                var session = _token;
                using var req = RequestFor("queue?counts=1", "GET", null);
                req.timeout = 5;
                yield return req.SendWebRequest();
                if (!Free() || session != _token || _account != owner) yield break;
                if (req.responseCode == 401 && !searching && !_signingIn) _token = null;
                if (req.responseCode != 200 || !CanReadQueues) yield break;
                var data = Handoff.ReadResult(req);
                if (int.TryParse(data?["solo"]?.ToString(), out int a) && a >= 0 &&
                    int.TryParse(data?["duo"]?.ToString(), out int b) && b >= 0)
                { solo = a; teams = b; }
            }
            finally { show(solo, teams); }
        }
        internal static string Connection => _token != null && _expires <= Now ? "Session expired" : _connection;
        internal static string Status
        {
            get
            {
                if (Returning) return _status;
                if (Handoff.WaitingForPeer && _progress != null) return _progress;
                if (Reserved && Handoff.RoomClosed && _progress != null)
                    return RankedLobby.Blocked() ?? $"Search again in {Math.Max(1, Math.Ceiling(_reservedUntil - Now))}s.";
                if (Reserved) return _progress ?? "Match confirmed. Your place is reserved.";
                if (Cancelling) return "Cancelling...";
                if (_started == 0) return _status;
                int seconds = (int)(Time.realtimeSinceStartup - _started);
                return $"Time in queue   {seconds / 60:00}:{seconds % 60:00}";
            }
        }

        internal static void Find(string previous = null, Handoff.TestMode mode = Handoff.TestMode.Standard)
        {
            if (Returning || Active || Reserved || _handoff != null || _following != null || ReadyPause != null || RankedLobby.Blocked() != null) return;
            if (!Handoff.SelectMode(mode)) return;
            PrepareModPrints();
            Handoff.ForgetDeparture();
            _progress = null;
            _reservedUntil = 0;
            if (_account != LobbyState.Me || _expires <= Now) _token = null;
            _account = LobbyState.Me;
            Active = true;
            _status = "Connecting...";
            TournamentPlugin.I.StartCoroutine(Search(previous, mode == Handoff.TestMode.Duo));
        }

        internal static void Cancel()
        {
            if (Returning)
            {
                _returning = null;
                _progress = _status = "Queue Again cancelled.";
                return;
            }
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

        private static bool Reconnecting()
        {
            if (Text("status") != "recovering") return false;
            if (_reply["duoRecovery"] is JObject recovery)
            {
                Handoff.OfferReturn(recovery);
                _status = "Recover your 2v2 match.";
                return true;
            }
            Handoff.HoldQueue(_replyDeadline);
            string reason = Text("reason") == "repeat_leave" ? "Left twice." : "Match interrupted.";
            _status = $"{reason} Search again in {Handoff.QueueWait}s.";
            return true;
        }

        private static bool Stopped()
        {
            if (_account != LobbyState.Me || RankedLobby.Blocked() != null) Cancel();
            return Cancelling;
        }

        // One request at a time. Keep the search key until even a late join has been withdrawn.
        private static IEnumerator Search(string previous, bool duo)
        {
            string queue = duo ? "2v2/queue" : "queue";
            var menu = SteamLobby.Instance;
            bool checkedExpiry = false;
            string search = null, pair = null;
            Ranked.Offer offer = null;
            bool accept = false;
            long lease = 0;
            float renew = 0;
            var pause = new WaitForSecondsRealtime(0.1f);
            bool Mismatch() => Text("search") != search || (pair != null && Text("pair") != pair);
            bool enableBackground = !Application.runInBackground;
            try
            {
                if (enableBackground) Application.runInBackground = true;
                while (!Stopped())
                {
                    if (_token == null || _expires <= Now || (pair == null && _expires <= Now + 60))
                    {
                        yield return SignIn();
                        if (Stopped() || _token == null || _expires <= Now + 60) break;
                    }

                    if (search == null)
                    {
                        if (previous == null || Ranked.PanelOpen(menu)) yield return Send(queue, "GET");
                        if (previous != null && !Ranked.PanelOpen(menu))
                        {
                            _status = "Queue Again cancelled.";
                            yield break;
                        }
                        if (Stopped() || _reply == null || Text("status") == "closed") break;
                        if (Reconnecting()) yield break;
                        // Our deadline starts at send time. The server can still have a fraction of the lease left.
                        if (!checkedExpiry && previous != null && Text("status") == "confirmed" && Text("search") == previous &&
                            _replyDeadline > 0 && _replyDeadline <= Now + 90)
                        {
                            checkedExpiry = true;
                            _status = "Waiting for the previous match to close.";
                            double retry = Math.Max(Now, _replyDeadline) + 1;
                            while (!Stopped() && Now < retry) yield return pause;
                            continue;
                        }
                        // A previous cancellation may still be in flight. Only start with a fresh idle key.
                        if (Text("status") != "idle" || Text("search") == _unconfirmed || Text("search") == previous)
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
                        var join = new JObject { ["search"] = search };
                        if (!TournamentPlugin.CanHostRanked.Value && _reply["hostPreference"]?.Type == JTokenType.Boolean &&
                            (bool)_reply["hostPreference"])
                            join["guestOnly"] = true;
                        if (duo) join["protocol"] = "D54";
                        else if (_reply["avoidLast"]?.Type == JTokenType.Boolean && (bool)_reply["avoidLast"])
                        {
                            ulong peer = Handoff.TakeAvoid(_account);
                            if (peer != 0)
                            {
                                join["avoidLast"] = true;
                                join["avoidPeer"] = peer.ToString();
                            }
                        }
                        yield return Send(queue, "POST", join);
                        if (Text("status") == "closed") { search = null; break; }
                        if (Text("status") == "playing")
                        {
                            // No new search was created. Do not cancel the existing match.
                            search = null;
                            _status = "Your last match is still active. Check Ranked again shortly.";
                            yield break;
                        }
                        renew = Time.realtimeSinceStartup + 20;
                    }
                    else if (accept && OfferUntil > Now)
                    {
                        yield return Send(duo ? "2v2/accept" : "accept", "POST", new JObject { ["search"] = search, ["pair"] = pair });
                        accept = false;
                        // A lost reply can still mean the server accepted the offer.
                        if (_reply == null && _token != null && !Stopped()) yield return Send(queue, "GET");
                    }
                    else if (pair == null && Time.realtimeSinceStartup >= renew)
                    {
                        yield return Send(queue, "PATCH", new JObject { ["search"] = search, ["expires"] = lease });
                        renew = Time.realtimeSinceStartup + 20;
                    }
                    else
                    {
                        accept = false;
                        yield return Send(queue, "GET");
                    }

                    // Never replace this search's keys with another offer's. Recheck once before ending it.
                    if (_reply != null && Text("status") is not ("idle" or "closed" or "recovering") &&
                        Mismatch() && !Stopped()) yield return Send(queue, "GET");
                    if (Text("status") == "closed") break;
                    if (_reply != null && Reconnecting()) yield break;
                    if (accept && _reply == null) continue;
                    if (Confirmed(search, pair)) yield break;
                    if (Stopped() || _reply == null) break;
                    if (Text("status") == "idle" || Mismatch())
                    {
                        _status = pair == null ? "Search ended." :
                            OfferUntil <= Now ? "Match offer expired." : "Match offer withdrawn.";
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
                        bool first = pair == null;
                        if (first) OfferUntil = _replyDeadline;
                        pair = Text("pair");
                        _started = 0;
                        bool waiting = (bool)_reply["accepted"];
                        if (waiting || OfferUntil <= Now) accept = false;
                        var votes = _reply["acceptedCount"];
                        var labels = Ranked.OfferLabels(duo, waiting,
                            votes?.Type == JTokenType.Integer && int.TryParse(votes.ToString(), out int count) ? count : -1);
                        _status = OfferUntil <= Now ? "Checking match status..." : waiting ? labels.waiting :
                            accept ? "Accepting..." : "Match found.";
                        if (offer == null && OfferUntil > Now)
                            offer = Ranked.Offer.Show(() =>
                            {
                                accept = true;
                                _status = "Accepting...";
                                InterruptPoll();
                            }, first && !waiting);
                        if (offer != null) offer.Refresh(!waiting && !accept, labels.tally);
                    }
                    else break;
                    // Keep the two-second polling interval interruptible for both buttons.
                    double poll = Now + 2;
                    while (!accept && !Cancelling && Now < poll) yield return pause;
                }

                _status = Cancelling ? "Search cancelled." : QueueFailure(Text("status"), Text("phase"));
                if (offer != null) offer.gameObject.SetActive(false);
                if (Cancelling) _connection = _token == null || _account != LobbyState.Me ? "Not connected" : "Signed in with Steam";
                if (search == null) yield break;
                _reply = null;
                if (_token != null && _account == LobbyState.Me && _expires > Now)
                {
                    var body = new JObject { ["search"] = search };
                    if (pair != null) body["pair"] = pair;
                    yield return Send(queue, "DELETE", body);
                    // A pair may have formed while the cancellation was in flight.
                    if (pair == null && Text("search") == search && Text("status") == "paired" && Guid.TryParseExact(Text("pair"), "D", out _))
                    {
                        pair = Text("pair");
                        body["pair"] = pair;
                        yield return Send(queue, "DELETE", body);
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
                if (enableBackground) Application.runInBackground = false;
                if (offer != null)
                {
                    offer.gameObject.SetActive(false);
                    UnityEngine.Object.Destroy(offer.gameObject);
                }
                OfferUntil = 0;
                _started = 0;
                _poll = null;
                _reply = null;
                Active = Cancelling = false;
                if (Reserved) Ranked.ClosePanel(SteamLobby.Instance);
                else Ranked.RefreshPanel();
                if (_handoff != null) TournamentPlugin.I.StartCoroutine(_handoff.Run());
            }
        }

        // The final acceptance may have won a race with cancellation.
        private static bool Confirmed(string search, string pair)
        {
            if (pair == null || Text("status") != "confirmed" || Text("search") != search ||
                Text("pair") != pair || !(_replyDeadline > Now && _replyDeadline <= Now + 90) || _account != LobbyState.Me) return false;
            _reservedUntil = _replyDeadline;
            _status = "Reservation ended.";
            if (!Stopped())
            {
                Popup.Say("Match confirmed", Handoff.SearchingDuos ? "All four players accepted." : "Both players accepted. Your place is reserved.", topClose: true);
                var handoff = new Handoff();
                if (handoff.Matches()) _handoff = handoff;
                else _progress = "Lobby details unavailable. Wait for the reservation to end.";
            }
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
            return "rs" + new string(digits);
        }

        private static bool _signingIn;
        private static bool _readingCard;
        internal static bool CardLoading => _signingIn || _readingCard;

        // Only the first visible menu for this Steam account initiates a read.
        // Rebuilding the menu must never restart the automatic attempt.
        private static ulong _menuCardOwner;
        internal static void PrepareMenuCard(ulong owner)
        {
            if (owner == 0 || owner == _menuCardOwner || owner != LobbyState.Me ||
                Active || Cancelling || Reserved || Returning || _handoff != null || CardLoading) return;
            _menuCardOwner = owner;
            RequestCard(owner, startup: true);
        }

        // The menu, a click and a lobby all ask for the card here. It never creates a queue lease.
        internal static void RequestCard(ulong owner, bool startup = false)
        {
            if (owner == 0 || owner != LobbyState.Me || CardLoading || TrialCard(owner) != null ||
                Cancelling || Reserved || Returning || _handoff != null) return;
            if (_account == owner && _token != null && _expires > Now + 60)
            {
                TournamentPlugin.I.StartCoroutine(ReadCard(owner));
                return;
            }
            if (Active) return; // Search owns session renewal and starts its own profile read.
            _token = null;
            _account = owner;
            TournamentPlugin.I.StartCoroutine(SignIn(startup ? Login.Startup : Login.Profile));
        }

        private static IEnumerator ReadCard(ulong owner)
        {
            _readingCard = true;
            try { yield return Handoff.ReadTrialCard(owner); }
            finally { _readingCard = false; }
        }

        // Session requests share the reply slot. If the user queues during a card login,
        // finish that exchange before the queue can issue its first request.
        private enum Login { Queue, Startup, Profile, Report, Counts }

        private static IEnumerator SignIn(Login purpose = Login.Queue)
        {
            if (_signingIn)
            {
                while (_signingIn) yield return null;
                yield break;
            }
            _signingIn = true;
            try { yield return Authenticate(_account, purpose); }
            finally { _signingIn = false; }
        }

        private static IEnumerator Authenticate(ulong owner, Login purpose)
        {
            bool profile = purpose == Login.Startup || purpose == Login.Profile || purpose == Login.Counts;
            bool Interrupted() => owner != _account || owner != LobbyState.Me ||
                (profile ? Reserved || Returning || _handoff != null :
                 purpose == Login.Report ? Cancelling : Stopped());
            _connection = "Connecting to Ranked...";
            yield return Send("challenge", "POST");
            if (Interrupted() || _reply == null) yield break;
            _connection = "Steam sign-in unavailable";
            string challenge = Text("challenge"), identity = Text("identity");
            if (!Regex.IsMatch(challenge, @"^[a-f0-9]{32}\z") || identity != TicketIdentity(challenge) || _replyDeadline <= Now) yield break;

            // Steam can supply the account ID before it can issue a ticket. Reuse the
            // unspent challenge once, only on startup and before sending any session POST.
            for (int attempt = 0; attempt < (purpose == Login.Startup ? 2 : 1); attempt++)
            {
                if (attempt != 0)
                {
                    yield return new WaitForSecondsRealtime(3);
                    if (Interrupted() || Cancelling || !RankedPreview.MenuVisible() || _replyDeadline <= Now) yield break;
                }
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
                    catch { continue; }
                    if (handle == HAuthTicket.Invalid) continue;
                    _connection = "Signing in with Steam...";
                    float until = Time.realtimeSinceStartup + 10;
                    while (!done && (profile || !Cancelling) && Time.realtimeSinceStartup < until) yield return null;
                    _connection = "Steam sign-in failed";
                    if (Interrupted() || _replyDeadline <= Now) yield break;
                    if (ticket == null) continue;
                    yield return Send("session", "POST", new JObject { ["challenge"] = challenge, ["ticket"] = ticket });
                    if (Interrupted() || !Regex.IsMatch(Text("token"), "^[a-f0-9]{64}$") || _replyDeadline <= Now + 60) yield break;
                    _token = Text("token");
                    _expires = _replyDeadline;
                    _connection = "Signed in with Steam";
                    if (purpose != Login.Report && purpose != Login.Counts) TournamentPlugin.I.StartCoroutine(ReadCard(owner));
                    yield break;
                }
                finally
                {
                    callback?.Dispose();
                    if (handle != HAuthTicket.Invalid)
                        try { SteamUser.CancelAuthTicket(handle); } catch { }
                }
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

        internal sealed partial class Handoff
        {
            private static Handoff _departed;
            private FishNet.Transporting.Transport _originalTransport;
            private bool _releasing;

            internal static void ForgetDeparture() => _departed = null;

            // A game can still own its lobby in MainMenu. Wait for both Steam and
            // FishNet, including the old transport, before releasing this exact pair.
            private static void TryRelease()
            {
                var room = _departed;
                if (room == null || room._releasing) return;
                if (!Reserved || Active || _handoff != null || room._me != _account ||
                    _token == null || _expires <= Now || LobbyState.LobbyId != 0 && LobbyState.LobbyId != room.Id)
                {
                    _departed = null;
                    return;
                }
                if (!RoomClosed || RankedLobby.Blocked() != null || ClientInstance.playerInstances.Count != 0 ||
                    room._originalTransport != null && !RankedLobby.Stopped(room._originalTransport)) return;
                HeathenEngineering.SteamworksIntegration.LobbyData old = room._lobby;
                if (old.IsAMember(new CSteamID(room._me))) return;
                room._releasing = true;
                TournamentPlugin.I.StartCoroutine(room.Release());
            }

            private IEnumerator Release()
            {
                // Separate from the active poll so late responses cannot overwrite a new search.
                var body = new JObject { ["search"] = _rematchSearch ?? _search,
                    ["pair"] = _rematchSearch == null ? _pair : _rematchPair, ["lobby"] = Id.ToString(), ["release"] = true };
                using var req = RequestFor(QueueRoute, "DELETE", body);
                req.timeout = 5;
                UnityWebRequestAsyncOperation operation;
                try { operation = req.SendWebRequest(); }
                catch { Trace("release unavailable, keeping original expiry"); yield break; }
                yield return operation;
                if (_departed != this || !Reserved || _account != _me || Active || !RoomClosed) yield break;
                _departed = null;
                JObject reply = null;
                if (req.result == UnityWebRequest.Result.Success)
                {
                    try { reply = JObject.Parse(req.downloadHandler.text); }
                    catch (Newtonsoft.Json.JsonException) { }
                }
                if (reply?["status"]?.ToString() == "idle" && reply["search"]?.ToString() == _search)
                {
                    Trace("disconnected reservation released");
                    _reservedUntil = 0;
                    if (!Returning) _status = "Ready to find a match.";
                }
                else Trace("release unconfirmed, keeping original expiry");
                Ranked.RefreshPanel();
            }
        }

        private static string QueueFailure(string status, string phase)
        {
            if (status != "closed") return "Ranked unavailable. Try again later.";
            return phase switch
            {
                "scheduled" => "Season 0 hasn't started yet.",
                "closed" => "Season 0 has ended.",
                _ => "Ranked queues are temporarily closed."
            };
        }

        private static bool QueueRequest(string route) => route is "queue" or "accept" or "2v2/queue" or "2v2/accept" or "2v2/ready";

        private static UnityWebRequest RequestFor(string route, string method, JObject body)
        {
            var req = new UnityWebRequest(Url + route, method);
            req.redirectLimit = 0;
            req.timeout = 10;
            req.downloadHandler = new DownloadHandlerBuffer();
            bool authenticated = QueueRequest(route) || route is "queue?counts=1" or "result/start" or "result/round"
                or "2v2/result/start" or "2v2/result/finish" or "2v2/result/interrupt" or "2v2/result/receipt" or "2v2/result/standings" or "2v2/result/follow"
                or "result/finish" or "result/receipt" or "result/profile" or "result/standings"
                or "result/interrupt" or "result/return" or "result/resume" or "result/pulse" or "result/waiting";
            if (authenticated || route.StartsWith("result/standings?", StringComparison.Ordinal))
                req.SetRequestHeader("Authorization", "Bearer " + _token);
            if (body != null)
            {
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body.ToString(Newtonsoft.Json.Formatting.None)));
                req.SetRequestHeader("Content-Type", "application/json");
            }
            return req;
        }

        private static IEnumerator Send(string route, string method, JObject body = null)
        {
            _reply = null;
            _replyDeadline = 0;
            _retryable = false;
            bool authenticated = QueueRequest(route);
            using var req = RequestFor(route, method, body);
            UnityWebRequestAsyncOperation operation;
            double sent = Now;
            try { operation = req.SendWebRequest(); }
            catch { _connection = "Ranked unavailable"; _retryable = true; yield break; }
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
                // A season refusal is final. Unrelated 409s still use the existing
                // lost-confirmation and cancellation paths.
                if (authenticated && req.responseCode == 409 && method != "DELETE")
                {
                    var refusal = Handoff.ReadResult(req);
                    if (refusal?["status"]?.Type == JTokenType.String && (string)refusal["status"] == "closed")
                    {
                        _reply = refusal;
                        _connection = "Signed in with Steam";
                        yield break;
                    }
                }
                _retryable = req.responseCode == 0 || req.responseCode >= 500;
                if (req.responseCode == 401)
                {
                    if (authenticated) _token = null;
                    TournamentPlugin.Log.LogWarning($"Ranked {method} {route} returned HTTP 401 ({UnauthorizedReason(req.downloadHandler.text)}).");
                }
                _connection = req.responseCode == 403 ? "Account unavailable" :
                    req.responseCode == 401 ? "Sign-in failed" : "Ranked unavailable";
            }
        }
    }
}
