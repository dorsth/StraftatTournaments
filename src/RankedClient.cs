// Straftat Tournaments - a STRAFTAT mod (BepInEx 5).

#if RANKED_DEV
using System;
using System.Collections;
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
        private static long _expires;
        private static float _started;
        private static JObject _reply;
        private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        internal static bool Active { get; private set; }
        internal static bool Cancelling { get; private set; }
        internal static string Connection => _token != null && _expires <= Now ? "Session expired" : _connection;
        internal static string Status
        {
            get
            {
                if (Cancelling) return "Cancelling...";
                if (_started == 0) return _status;
                int seconds = (int)(Time.realtimeSinceStartup - _started);
                return $"Searching   {seconds / 60:00}:{seconds % 60:00}";
            }
        }

        internal static void Find()
        {
            if (Active || RankedLobby.Blocked() != null) return;
            if (_account != LobbyState.Me || _expires <= Now) _token = null;
            _account = LobbyState.Me;
            Active = true;
            _status = "Connecting...";
            TournamentPlugin.I.StartCoroutine(Search());
        }

        internal static void Cancel()
        {
            if (Active) Cancelling = true;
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
            long deadline = 0;
            float renew = 0;
            try
            {
                while (!Stopped())
                {
                    if (_token == null || _expires <= Now + 60)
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
                    else if (pair == null && Time.realtimeSinceStartup >= renew)
                    {
                        yield return Send("queue", "PATCH", new JObject { ["search"] = search, ["expires"] = deadline });
                        renew = Time.realtimeSinceStartup + 20;
                    }
                    else yield return Send("queue", "GET");

                    if (Stopped() || _reply == null) break;
                    if (Text("search") != search || Text("status") == "idle")
                    {
                        _status = "Search ended.";
                        yield break;
                    }
                    deadline = Deadline();
                    if (Text("status") == "searching" && pair == null && deadline > 0)
                    {
                        if (_started == 0) _started = Time.realtimeSinceStartup;
                    }
                    else if (Text("status") == "paired" && Guid.TryParseExact(Text("pair"), "D", out _))
                    {
                        pair = Text("pair");
                        _started = 0;
                        _status = "Match found. Acceptance is not available yet.";
                    }
                    else if (Text("status") == "confirmed")
                    {
                        _status = "Match reserved. Lobby creation is not available yet.";
                        yield break;
                    }
                    else break;
                    yield return new WaitForSecondsRealtime(2f);
                }

                _status = Cancelling ? "Search cancelled." : "Ranked unavailable. Try again later.";
                if (Cancelling) _connection = _token == null || _account != LobbyState.Me ? "Not connected" : "Signed in with Steam";
                if (search == null) yield break;
                _reply = null;
                if (_token != null && _account == LobbyState.Me && _expires > Now)
                {
                    var body = new JObject { ["search"] = search };
                    yield return Send("queue", "DELETE", body);
                    // A pair may have formed while the cancellation was in flight.
                    if (Text("search") == search && Text("status") == "paired" && Guid.TryParseExact(Text("pair"), "D", out _))
                    {
                        body["pair"] = Text("pair");
                        yield return Send("queue", "DELETE", body);
                    }
                }
                if (Text("search") != search || Text("status") != "idle")
                {
                    _unconfirmed = search;
                    _status = "Could not confirm cancellation. Waiting for expiry.";
                }
            }
            finally
            {
                _started = 0;
                _reply = null;
                Active = Cancelling = false;
            }
        }

        private static IEnumerator SignIn()
        {
            _connection = "Connecting to the local server...";
            yield return Send("challenge", "POST");
            if (Stopped() || _reply == null) yield break;
            _connection = "Steam sign-in unavailable";
            string challenge = Text("challenge"), identity = Text("identity");
            if (!Regex.IsMatch(challenge, "^[a-f0-9]{32}$") || identity != "ranked-dev:" + challenge || Deadline() <= Now) yield break;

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
                if (Stopped() || ticket == null || Deadline() <= Now) yield break;
                yield return Send("session", "POST", new JObject { ["challenge"] = challenge, ["ticket"] = ticket });
                if (Stopped() || !Regex.IsMatch(Text("token"), "^[a-f0-9]{64}$") || Deadline() <= Now + 60) yield break;
                _token = Text("token");
                _expires = Deadline();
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
        private static long Deadline() => long.TryParse(_reply?["expires"]?.ToString(), out long value) ? value : 0;

        private static IEnumerator Send(string route, string method, JObject body = null)
        {
            _reply = null;
            using var req = new UnityWebRequest(Url + route, method);
            req.redirectLimit = 0;
            req.timeout = 10;
            req.downloadHandler = new DownloadHandlerBuffer();
            if (route == "queue") req.SetRequestHeader("Authorization", "Bearer " + _token);
            if (body != null)
            {
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body.ToString(Newtonsoft.Json.Formatting.None)));
                req.SetRequestHeader("Content-Type", "application/json");
            }
            UnityWebRequestAsyncOperation operation;
            try { operation = req.SendWebRequest(); }
            catch { _connection = "Local server unavailable"; yield break; }
            yield return operation;
            if (req.result == UnityWebRequest.Result.Success)
            {
                try { _reply = JObject.Parse(req.downloadHandler.text); }
                catch { _connection = "Invalid server response"; }
                if (_reply != null && route == "queue" && method != "DELETE") _connection = "Signed in with Steam";
            }
            else
            {
                if (req.responseCode == 401 && route == "queue") _token = null;
                _connection = req.responseCode == 403 ? "Account unavailable" :
                    req.responseCode == 401 ? "Sign-in failed" : "Local server unavailable";
            }
        }
    }
}
#endif
