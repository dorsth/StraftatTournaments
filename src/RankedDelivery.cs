using System;
using System.Collections;
using System.Collections.Generic;
using BepInEx.Bootstrap;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace StraftatTournaments
{
    internal static partial class RankedClient
    {
        private static IEnumerable<KeyValuePair<string, string>> LoadedMods()
        {
            foreach (var plugin in Chainloader.PluginInfos.Values)
                if (!(plugin?.Instance is TournamentPlugin)) // Private Ranked builds aren't published on Thunderstore.
                    yield return new KeyValuePair<string, string>(plugin?.Location, plugin?.Metadata?.Name);
        }

        internal static void PrepareModPrints()
        {
            try
            {
                var paths = new List<string>();
                foreach (var mod in LoadedMods()) paths.Add(mod.Key);
                MatchLogCode.WarmFiles(paths);
            }
            catch (Exception e) { TournamentPlugin.WarnOnce("Ranked.ModWarm", e); }
        }

        private static void AttachMods(UnityWebRequest request)
        {
            try
            {
                // Rebuild for each start, including rematches. A partial first
                // snapshot must never freeze the evidence for the whole session.
                var header = RankedModList.Encode(LoadedMods(), MatchLogCode.CachedPrint);
                request.SetRequestHeader("X-Ranked-Mods", header);
            }
            catch (Exception e) { TournamentPlugin.WarnOnce("Ranked.ModReport", e); }
        }

        private static ulong _trialOwner;
        private static RankedCard _trialCard;
        private static ulong _duoOwner;
        private static int _duoPlayed;
        internal static int DuoPlayed(ulong owner) => owner == _duoOwner ? _duoPlayed : 0;
        internal static RankedCard TrialCard(ulong steam) => steam != 0 && steam == _trialOwner ? _trialCard : null;

        internal sealed partial class Handoff
        {
            private RankedReport _delivery;
            private bool _sending;
            private bool _canRematch;
            private bool OwnsReport => _me != 0 && _account == _me && _me == LobbyState.Me;
            private bool SessionValid => OwnsReport && _token != null && _expires > Now;

            private void PrepareReport(string playlist, string swapper)
            {
                if (!_reporting || TargetWins != 6) return;
                if (_mode == TestMode.Recover)
                {
                    var parts = _resume.Binding.Split('|');
                    _delivery = new RankedReport(_me.ToString(), _host, parts[0], parts[1], parts[2], 6,
                        playlist, swapper, _second);
                    if (_delivery.Binding != _resume.Binding) throw new InvalidOperationException("Recovery rules changed");
                    return;
                }
                try
                {
                    _delivery = new RankedReport(_me.ToString(), _host, _pair, Id.ToString(), _search, 6, playlist, swapper);
                }
                catch (ArgumentException) { Trace("invalid report binding, keeping local scores"); }
            }

            private void StartReport()
            {
                if (_delivery == null)
                {
                    if (_mode == TestMode.Standard) Trace("local reports only");
                    return;
                }
                if (_delivery.Start(true, OwnsReport)) Drain();
            }

            private void SendScore(int h, int g, bool final)
            {
                if (_delivery == null) return;
                int mine = _host ? h : g, theirs = _host ? g : h;
                if (final ? _delivery.Finish(mine, theirs) : _delivery.Round(mine, theirs)) Drain();
            }

            // Only wake on a verified event. Never hold Ready or the results screen for a request.
            private void Drain()
            {
                if (!_sending && OwnsReport) TournamentPlugin.I.StartCoroutine(Deliver());
            }

            internal static JObject ReadResult(UnityWebRequest request)
            {
                try { return JObject.Parse(request.downloadHandler.text ?? ""); }
                catch (Newtonsoft.Json.JsonException) { return null; }
            }

            private IEnumerator Deliver()
            {
                _sending = true;
                int checks = 0;
                try
                {
                    while (OwnsReport)
                    {
                        var attempt = _delivery.Poll(Now, _me.ToString(), SessionValid);
                        if (attempt == null)
                        {
                            if (_delivery.State == "sign-in required")
                            {
                                // Only refresh for a queued event. Queue and handoff own the shared reply slot.
                                if (!SessionValid && !Active && !Cancelling && _handoff == null)
                                    yield return SignIn(Login.Report);
                                if (!SessionValid || !_delivery.SessionRenewed(_me.ToString()))
                                {
                                    Trace("result session unavailable, keeping local scores");
                                    _delivery = null;
                                    yield break;
                                }
                                continue;
                            }
                            if (_delivery.State != "retrying") yield break;
                            yield return new WaitForSecondsRealtime(.25f);
                            continue;
                        }
                        var session = _token;
                        RankedCard updated = null;
                        string route = (_delivery.IsDuo ? "2v2/result/" : "result/") + attempt.Event;
                        using (var req = RequestFor(route, "POST", JObject.FromObject(attempt.Body)))
                        {
                            if (attempt.Event == "start") AttachMods(req);
                            req.timeout = 5;
                            UnityWebRequestAsyncOperation op = null;
                            try { op = req.SendWebRequest(); }
                            catch (Exception) { Trace("result request unavailable"); }
                            if (op != null) yield return op;
                            if (!OwnsReport) yield break;
                            if (op != null && req.responseCode == 401 && _token == session) _token = null;
                            var reply = op != null && (req.responseCode == 200 || req.responseCode == 409) ? ReadResult(req) : null;
                            _delivery.Reply(attempt, Now, op == null ? 0 : (int)req.responseCode, reply?["state"]?.ToString());
                            if (_delivery.IsDuo && reply != null && req.responseCode == 200 &&
                                (attempt.Event == "start" || _delivery.State == "agreed"))
                                SetDuoRanks(reply?["ranks"] as JObject);
                            if (_delivery.IsDuo && _delivery.State == "agreed" &&
                                reply?["rematch"]?.Type == JTokenType.Boolean && !(bool)reply["rematch"])
                                _voteUntil = 0;
                            if (_delivery.IsDuo && _delivery.State == "agreed")
                                _canRematch = !_second && _voteUntil > Now && reply?["rated"]?.Type == JTokenType.Boolean &&
                                    (bool)reply["rated"];
                            if (_delivery.IsDuo && _delivery.State == "agreed" && reply?["rated"]?.Type == JTokenType.Boolean &&
                                (bool)reply["rated"] && int.TryParse(reply["played"]?.ToString(), out int played) && played > DuoPlayed(_me))
                            {
                                _duoOwner = _me;
                                _duoPlayed = played;
                                Trace($"2v2 {GameTag} credited, game {played}");
                            }
                            if (!_delivery.IsDuo && _delivery.State == "agreed")
                            {
                                _canRematch = !_second && reply?["rematch"]?.Type == JTokenType.Boolean &&
                                    (bool)reply["rematch"];
                                SetOpponentRank(reply?["opponentRank"] as JObject);
                                updated = RankedStandings.ReadCard(reply?["card"] as JObject);
                            }
                        }
                        string state = _delivery.State;
                        if (state == "retrying" || state == "sign-in required") continue;
                        if (_delivery.IsDuo)
                        {
                            Trace($"2v2 {GameTag} {attempt.Event} {state}");
                            if (attempt.Event == "start") continue;
                            if (state != "pending") yield break;
                        }
                        else if (attempt.Event == "interrupt")
                        {
                            attempt.Body.TryGetValue("departure", out var observed);
                            Trace($"trial interrupt {state}, observed {observed ?? "unknown"}, cycle {_delivery.Cycle}");
                            if (state == "recovering" && _ticket?.Binding == _delivery.Binding)
                                TournamentPlugin.I.StartCoroutine(RefreshAfterBreak(_ticket));
                        }
                        else if (attempt.Event != "round" || (state != "saved" && state != "waiting"))
                            Trace("trial " + attempt.Event + " " + state);
                        if (state == "pending" && (attempt.Event == "finish" || attempt.Event == "receipt"))
                        {
                            // Keep the fast checks. After that only poll the current victory
                            // screen, with the original deadline and no score resubmission.
                            var pending = _delivery;
                            bool Waiting() => _setup == this && AtResult() && !Returning &&
                                OwnsReport && _delivery == pending && Now < _voteUntil;
                            bool extra = checks >= 3;
                            int delay = extra ? 5 : 1 << checks;
                            if (extra && (!Waiting() || Now + delay >= _voteUntil)) yield break;
                            checks++;
                            yield return new WaitForSecondsRealtime(delay);
                            if (!OwnsReport || _delivery != pending || (extra && !Waiting()) ||
                                !pending.CheckReceipt()) yield break;
                            continue;
                        }
                        if (state == "agreed")
                        {
                            if (SessionValid && updated != null) StoreCard(_me, updated);
                            else if (SessionValid) yield return ReadTrialCard(_me);
                            yield break;
                        }
                    }
                }
                finally { _sending = false; }
            }

            // Expiry settles on the next backend read. Refresh once after
            // the server's grace window, only if this ticket never resumed.
            private IEnumerator RefreshAfterBreak(RecoveryTicket point)
            {
                yield return new WaitForSecondsRealtime(CrashCheckpoint.Window + 1);
                if (_ticket == point && SessionValid && !Active && !Reserved && !Returning &&
                    !CardLoading && RoomClosed && RankedLobby.Blocked() == null)
                    yield return ReadCard(_me);
            }

            internal static IEnumerator ReadTrialCard(ulong owner)
            {
                var session = _token;
                using var req = RequestFor("result/profile", "GET", null);
                req.timeout = 5;
                UnityWebRequestAsyncOperation op;
                try { op = req.SendWebRequest(); }
                catch (Exception) { yield break; }
                yield return op;
                if (_token != session || _account != owner || owner != LobbyState.Me ||
                    _expires <= Now) yield break;
                if (req.result != UnityWebRequest.Result.Success)
                {
                    // A rejected idle session must be renewed on the next card click.
                    TournamentPlugin.Log.LogInfo("Ranked profile request failed (HTTP " + req.responseCode + ").");
                    if (req.responseCode == 401 && !Active && !Reserved && _handoff == null)
                        _token = null;
                    yield break;
                }
                var profile = ReadResult(req);
                if (profile?["duoRecovery"] is JObject recovery && !Active && RoomClosed && !Returning && !Reserved)
                    OfferReturn(recovery);
                var card = RankedStandings.ReadCard(profile);
                TournamentPlugin.Log.LogInfo(card == null ? "Ranked profile rejected by card parser." : "Ranked profile loaded.");
                if (card != null) StoreCard(owner, card);
            }

            internal static void StoreCard(ulong owner, RankedCard card)
            {
                var previous = TrialCard(owner);
                if (previous != null && (card.Played < previous.Played ||
                    (card.Played == previous.Played && card.Wins == previous.Wins && card.Tier == previous.Tier &&
                     card.Elo == previous.Elo && card.Peak == previous.Peak))) return;
                _trialOwner = owner;
                _trialCard = card;
                RankedEmblems.Refresh();
            }
        }
    }
}
