using System;
using System.Collections;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace StraftatTournaments
{
    internal static partial class RankedClient
    {
        private static string _following;

        internal sealed partial class Handoff
        {
            private readonly string _duoParent, _duoSeed;
            private readonly bool _duoRecovery;
            private static string _duoReturn;
            private static double _duoUntil;
            private static ulong _duoAccount;

            internal static int DuoRecoveryLeft => _duoAccount == LobbyState.Me && _duoReturn != null &&
                _duoUntil > Now ? (int)Math.Ceiling(_duoUntil - Now) : 0;

            internal static void OfferReturn(JObject recovery)
            {
                if (!Guid.TryParseExact((string)recovery["pair"], "D", out _) ||
                    recovery["remaining"]?.Type is not (JTokenType.Integer or JTokenType.Float)) return;
                double seconds = (double)recovery["remaining"];
                if (seconds <= 0 || seconds > 90 || _following != null) return;
                _duoAccount = _account;
                _duoReturn = (string)recovery["pair"];
                _duoUntil = Now + seconds;
                HoldQueue(_duoUntil);
                Ranked.PromptReconnect();
            }

            internal static void ReturnToDuo()
            {
                if (DuoRecoveryLeft > 0 && RoomClosed && RankedLobby.Blocked() == null)
                    BeginFollow(_duoReturn, false);
            }

            // Independent of the queue reply slot. Only a real loaded map sends presence.
            private static IEnumerator DuoSignal(string pair, string action, Action<JObject> done = null, ulong lobby = 0)
            {
                var owner = _account;
                var session = _token;
                if (owner == 0 || owner != LobbyState.Me || session == null || _expires <= Now) yield break;
                var body = new JObject { ["pair"] = pair, ["action"] = action };
                if (lobby != 0) body["lobby"] = lobby.ToString();
                using var req = RequestFor("2v2/result/follow", "POST", body);
                req.timeout = 4;
                UnityWebRequestAsyncOperation op;
                try { op = req.SendWebRequest(); }
                catch (Exception) { yield break; }
                yield return op;
                if (owner != LobbyState.Me || owner != _account || _token != session) yield break;
                if (req.responseCode == 401) _token = null;
                if (req.responseCode == 200) done?.Invoke(ReadResult(req));
            }

            // A menu vote alone cannot count as entry. Continue witnessing the
            // original deadline while Steam creates the room or waits for a guest.
            private IEnumerator WatchReplacement()
            {
                while (Current && !_verifiedTeams)
                {
                    JObject answer = null;
                    bool arrived = _started && Id != 0 && LobbyState.LobbyId == Id && Verified();
                    yield return DuoSignal(_duoParent, arrived ? "arrived" : "wait",
                        data => answer = data, arrived ? Id : 0);
                    if (!Current || _verifiedTeams) yield break;
                    string state = (string)answer?["state"];
                    if (state == "resumed") yield break;
                    if (state == "forfeit" || state == "review")
                    {
                        Trace("2v2 recovery expired: " + state);
                        _failed = true;
                        _reservedUntil = 0;
                        Popup.Say("Ranked 2v2", state == "forfeit" ? "Forfeit recorded." : "No confirmed result.", topClose:true);
                        yield break;
                    }
                    yield return new WaitForSecondsRealtime(8);
                }
            }

            private IEnumerator DuoPresence()
            {
                var game = DuoGame;
                bool Playing() => game == DuoGame && _setup == this && OwnsReport && _playing && _loaded && !_finished && !_scoreInvalid;
                var pause = new WaitForSecondsRealtime(20);
                while (Playing())
                {
                    if (!SessionValid && !Active && !Cancelling && _handoff == null) yield return SignIn(Login.Report);
                    if (!Playing()) yield break;
                    JObject reply = null;
                    yield return DuoSignal(game, "live", data => reply = data);
                    if (!Playing()) yield break;
                    if ((string)reply?["state"] == "recovering")
                    {
                        Interrupt(_menu, "Checking 2v2 recovery.", "peer");
                        yield break;
                    }
                    yield return pause;
                }
            }

            // A native "yes" can be withdrawn. Only submit it for solo fallback
            // after a departure and a separate, explicit decline on the Worker.
            private bool _checkingSolo;
            private void CheckSoloReturn()
            {
                if (_checkingSolo || !_requested || _openingRematch || !Eligible) return;
                _checkingSolo = true;
                TournamentPlugin.I.StartCoroutine(ConfirmSoloReturn());
            }

            private IEnumerator ConfirmSoloReturn()
            {
                bool CurrentVote() => _requested && !_openingRematch && SessionValid && !Active &&
                    _following == null && Now < _voteUntil && (_setup == this || _returning == this || RoomClosed);
                bool declined = false, sent = false;
                var pause = new WaitForSecondsRealtime(2);
                while (CurrentVote())
                {
                    JObject reply = null;
                    yield return DuoSignal(_pair, declined && !sent ? "yes" : "status", data => reply = data);
                    if (!CurrentVote()) yield break;
                    if ((string)reply?["state"] == "solo")
                    {
                        if (_setup == this) ExitResult(false, true);
                        BeginFollow(_pair, true);
                        yield break;
                    }
                    if ((string)reply?["state"] != "vote") yield break;
                    sent = declined;
                    declined = (bool?)reply["declined"] == true;
                    yield return pause;
                }
            }

            // The Steam room keeps the first pair's metadata. Reports, recovery
            // and private packets must instead use the current game identity.
            private string _rematchPair, _rematchSearch;
            private string DuoGame => _rematchPair ?? _pair;

            private bool InVote() => Eligible && OwnsReport && !Active && Unanimous() && SameResult();

            private IEnumerator ReserveRematch()
            {
                bool voted = false, ready = false;
                var pause = new WaitForSecondsRealtime(1);
                while (InVote())
                {
                    if (!SessionValid && !Cancelling && _handoff == null) yield return SignIn(Login.Report);
                    if (!InVote() || !SessionValid) break;
                    JObject reply = null;
                    if (_rematchPair == null)
                    {
                        yield return DuoSignal(_pair, voted ? "status" : "yes", data => reply = data);
                        if (!InVote()) break;
                        string phase = (string)reply?["state"];
                        if (phase == "vote") voted = true;
                        else if (phase == "rematch")
                        {
                            string child = (string)reply["child"];
                            if (!Guid.TryParseExact(child, "D", out _) || child == _pair) break;
                            _rematchPair = child;
                            _result = MatchLog.Sha(_result + "|" + child);
                            continue;
                        }
                        else if (phase != null) break;
                        yield return pause;
                        continue;
                    }

                    // No CreateLobby, join, new map pool or team assignment. A
                    // fresh private ticket and all four team observations are mandatory.
                    JObject body = null;
                    if (_rematchSearch != null && !ready)
                    {
                        var seen = new JArray();
                        if (!ObservedTeams(seen)) break;
                        body = DuoRoster.ReadyBody(_rematchSearch, _rematchPair, Id.ToString(), seen);
                        body["protocol"] = "D54";
                    }
                    using (var req = body == null ? RequestFor("2v2/queue", "GET", null) :
                        RequestFor("2v2/ready", "POST", body))
                    {
                        req.timeout = 4;
                        UnityWebRequestAsyncOperation op;
                        try { op = req.SendWebRequest(); }
                        catch (Exception) { break; }
                        yield return op;
                        if (!InVote()) break;
                        if (req.responseCode == 200) reply = ReadResult(req);
                        else if (req.responseCode >= 400 && req.responseCode < 500) break;
                    }
                    if (reply == null) { yield return pause; continue; }
                    string search = (string)reply["search"];
                    if ((string)reply["status"] != "confirmed" || (string)reply["parent"] != _pair ||
                        (string)reply["pair"] != _rematchPair || (string)reply["lobby"] != Id.ToString() ||
                        (bool?)reply["second"] != true || (bool?)reply["recovery"] != false ||
                        (string)reply["seed"] != "" || !_roster.Same(DuoRoster.Read(reply, _me)) ||
                        !Guid.TryParseExact(search, "D", out _) || search == _search ||
                        _rematchSearch != null && _rematchSearch != search) break;
                    if (_rematchSearch == null)
                    {
                        _rematchSearch = search;
                        _reservedUntil = Now + Math.Min(90, (double?)reply["remaining"] ?? 90);
                        continue;
                    }
                    ready = true;
                    if ((bool?)reply["ready"] == true && (string)reply["report"] == "D54")
                    {
                        BindNext(new RankedReport(_me.ToString(), _rematchPair, Id.ToString(),
                            search, MatchLog.Sha("rematch|" + _rules + "|" + _rematchPair)));
                        yield break;
                    }
                    yield return pause;
                }
                Unavailable();
            }

            // Only an actual disconnect should construct a replacement lobby.
            private static void BeginFollow(string pair, bool solo, string child = null)
            {
                if (_following != null || !Guid.TryParseExact(pair, "D", out _) || Active ||
                    _account == 0 || _account != LobbyState.Me) return;
                _following = pair;
                _duoReturn = null;
                _reservedUntil = 0;
                ForgetDeparture();
                TournamentPlugin.I.StartCoroutine(FollowRoom(_account, pair, solo, child));
            }

            private static IEnumerator FollowRoom(ulong owner, string pair, bool solo, string child)
            {
                bool recovery = !solo && child == null;
                double end = Now + (recovery ? 98 : 25);
                bool CurrentOwner() => _account == owner && LobbyState.Me == owner && !Active && _following == pair;
                bool Free() => !Returning && RoomClosed && RankedLobby.Blocked() == null && ClientInstance.playerInstances.Count == 0;
                var pause = new WaitForSecondsRealtime(.4f);
                bool announced = false;
                try
                {
                    while (CurrentOwner() && Now < end)
                    {
                        if (!Free())
                        {
                            if (!Returning && LobbyState.LobbyId != 0 && _setup == null && announced) yield break;
                            yield return pause;
                            continue;
                        }
                        if (solo)
                        {
                            _following = null;
                            Find(null, TestMode.Duo);
                            Ranked.RefreshPanel();
                            yield break;
                        }
                        if (_token == null || _expires <= Now) yield return SignIn(Login.Report);
                        if (!CurrentOwner() || !Free()) yield break;
                        if (child == null)
                        {
                            JObject answer = null;
                            yield return DuoSignal(pair, "wait", value => answer = value);
                            if (!CurrentOwner() || !Free()) yield break;
                            string state = (string)answer?["state"];
                            if (state == "replacing") child = (string)answer["child"];
                            else if (state == "recovering")
                            {
                                double left = (double)answer["remaining"];
                                HoldQueue(Now + left);
                                end = Math.Min(end, Now + left + 6);
                                if (!announced)
                                {
                                    Popup.Say("Ranked 2v2", "Waiting for all four players to return.", topClose:true);
                                    announced = true;
                                }
                            }
                            else if (state == "forfeit" || state == "review" || state == "closed")
                            {
                                HoldQueue(0);
                                Popup.Say("Ranked 2v2", state == "forfeit" ? "Forfeit recorded." : "No confirmed result.", topClose:true);
                                yield break;
                            }
                            else if (state == "open" && !announced) end = Math.Min(end, Now + 10);
                            if (child == null) { yield return new WaitForSecondsRealtime(3); continue; }
                        }
                        if (!Guid.TryParseExact(child, "D", out _) || _signingIn) { yield return pause; continue; }
                        yield return Send("2v2/queue", "GET");
                        if (!CurrentOwner() || !Free()) yield break;
                        if (_reply == null) { yield return new WaitForSecondsRealtime(2); continue; }
                        if (Text("pair") != child || Text("parent") != pair || Text("status") != "confirmed") break;
                        _requestMode = TestMode.Duo;
                        _progress = null;
                        if (!Confirmed(Text("search"), child) || _handoff == null) break;
                        HoldQueue(0);
                        _following = null;
                        Ranked.ClosePanel(SteamLobby.Instance);
                        TournamentPlugin.I.StartCoroutine(_handoff.Run());
                        yield break;
                    }
                    if (CurrentOwner() && Free()) Popup.Say("Ranked 2v2", "Could not confirm the next lobby.", topClose:true);
                }
                finally
                {
                    if (_following == pair) _following = null;
                }
            }
        }
    }
}
