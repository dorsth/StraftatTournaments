using System.Collections;
using Newtonsoft.Json.Linq;
using Steamworks;
using UnityEngine;

namespace StraftatTournaments
{
    internal static partial class RankedClient
    {
        internal sealed partial class Handoff
        {
            private bool _verifiedTeams;
            private bool _duoReports;
            private bool _presenceStarted;

            // Leave normal lobbies alone. In this test the queue owns the team split.
            private static bool KeepTeam(TMPro.TMP_Dropdown __0, int ___PlayerIdNumber)
            {
                if (!InDuos || !InRanked) return true;
                var score = ScoreManager.Instance;
                if (__0 != null && score != null && score.PlayerIdToTeamId.TryGetValue(___PlayerIdNumber, out int team))
                    __0.SetValueWithoutNotify(team);
                return false;
            }

            private string TeamRules()
            {
                bool waiting = false;
                foreach (var player in ClientInstance.playerInstances.Values)
                {
                    if (player.PlayerSteamID == _me) continue;
                    string rules = SteamMatchmaking.GetLobbyMemberData(_lobby, new CSteamID(player.PlayerSteamID), RulesKey);
                    if (string.IsNullOrEmpty(rules)) waiting = true;
                    else if (rules != _rules) return rules;
                }
                return waiting ? null : _rules;
            }

            private void StartDuoReport()
            {
                if (!_duoReports || !_verifiedTeams || !OwnsReport) return;
                _delivery = new RankedReport(_me.ToString(), _pair, Id.ToString(), _search, _rules, _duoSeed);
                StartReport();
            }

            private void TrackDuoScore()
            {
                if (_delivery == null || _scoreInvalid) return;
                var scores = ScoreManager.Instance;
                if (scores == null) return;
                if (!_seenStart)
                {
                    if (_scoreDeadline == 0) _scoreDeadline = Now + 5;
                    if (scores.GetPoints(0) != _seedHost || scores.GetPoints(1) != _seedGuest)
                    {
                        if (Now >= _scoreDeadline)
                        {
                            _scoreInvalid = true;
                            Interrupt(_menu, "Could not verify the 2v2 opening score.");
                        }
                        return;
                    }
                    _seenStart = true;
                    Trace($"2v2 opening score {_seedHost}-{_seedGuest}");
                }
                // The guest's map can load before Steam delivers the host start marker.
                if (_playing && !_presenceStarted)
                {
                    _presenceStarted = true;
                    TournamentPlugin.I.StartCoroutine(DuoPresence());
                }
                if (_points != scores.Points)
                {
                    StopTracking();
                    _points = scores.Points;
                    if (_points != null) _points.OnChange += ScoreChanged;
                    _dirty = true;
                }
                if (!_dirty) return;
                _dirty = false;
                if (!_delivery.ObserveTeams(scores.GetPoints(0), scores.GetPoints(1)))
                {
                    _scoreInvalid = true;
                    Trace($"2v2 {GameTag} round history unavailable");
                }
            }

            private void EndDuoReport()
            {
                StopTracking();
                if (_delivery == null || !OwnsReport) return;
                _delivery.Disconnect(_departure);
                Drain();
                if (!_finished && _seenStart && !_scoreInvalid)
                {
                    _reservedUntil = 0;
                    BeginFollow(DuoGame, false);
                }
            }

            private void FinishTest()
            {
                if (_finished) return;
                _finished = true;
                _voteUntil = Now + 40;
                // VictoryScene is shared by both sides. Keep team text available until lobby exit.
                try
                {
                    CloseTeamVoice();
                    if (_label != null && _label.gameObject.activeSelf) DrawChannel();
                }
                catch (System.Exception e) { TournamentPlugin.WarnOnce("Ranked.ResultChat", e); }
                try
                {
                    StopTracking();
                    var score = ScoreManager.Instance;
                    string result = _loaded && _playing && _verifiedTeams && score != null && ObservedTeams()
                        ? DuoRoster.FinalScore(score.GetPoints(0), score.GetPoints(1), TargetWins) : null;
                    Trace($"2v2 {GameTag} team {_roster.Team(_me) + 1}, {result ?? "score unavailable"}");
                    if (_delivery != null && OwnsReport)
                    {
                        if (result != null && _seenStart && !_scoreInvalid &&
                            _delivery.ObserveTeams(score.GetPoints(0), score.GetPoints(1), final: true))
                        {
                            _result = MatchLog.Sha($"result|{DuoGame}|{_rules}|{result}");
                            Drain();
                        }
                        else EndDuoReport();
                    }
                }
                catch (System.Exception e) { TournamentPlugin.LogErrorOnce(e); }
                finally { RestoreSettings(); }
            }

            private bool ObservedTeams(JArray observed = null)
            {
                var scores = ScoreManager.Instance;
                var players = ClientInstance.playerInstances.Values;
                if (scores == null || !LobbyState.PlayingTeams || players.Count != DuoRoster.Size) return false;
                int seen = 0;
                foreach (var player in players)
                {
                    if (player == null || !scores.PlayerIdToTeamId.TryGetValue(player.PlayerId, out int team) ||
                        !_roster.Observe(player.PlayerSteamID, team, ref seen, observed)) return false;
                }
                return true;
            }

            private bool AssignTeams()
            {
                var mode = _menu.GamemodeDropdown;
                if (!LobbyState.IsHost || mode == null || mode.options.Count < 2 || ScoreManager.Instance == null) return false;
                int previous = mode.value;
                bool enabled = mode.interactable;
                _restore += () =>
                {
                    if (mode == null) return;
                    mode.SetValueWithoutNotify(previous);
                    mode.interactable = enabled;
                };
                mode.SetValueWithoutNotify(1);
                mode.interactable = false;
                // SetGamemode seeds default teams. Apply the approved split after that reset.
                _menu.SetGamemode(1);
                foreach (var player in ClientInstance.playerInstances.Values)
                    ScoreManager.Instance.SetTeamIdServer(player.PlayerId, _roster.Team(player.PlayerSteamID), null);
                return true;
            }

            private IEnumerator ConfirmTeams()
            {
                Popup.Say("Ranked 2v2", "Checking both teams...", topClose: true);
                if (_host && !AssignTeams()) yield break;
                var pause = new WaitForSecondsRealtime(0.2f);
                while (Connected() && Ready() && !ObservedTeams()) yield return pause;
                var members = new JArray();
                if (!Connected() || !Ready() || !ObservedTeams(members)) yield break;
                Trace($"teams synchronized, local team {_roster.Team(_me) + 1}");
                var body = DuoRoster.ReadyBody(_search, _pair, Id.ToString(), members);
                body["protocol"] = "D54";
                yield return Send("2v2/ready", "POST", body);
                if (_retryable && Connected() && Ready() && ObservedTeams())
                    yield return Send("2v2/ready", "POST", body);
                while (Connected() && Ready() && ObservedTeams() && Matches())
                {
                    if (_reply["ready"]?.Type != JTokenType.Boolean) yield break;
                    if ((bool)_reply["ready"])
                    {
                        _verifiedTeams = _duoReports = Text("report") == "D54";
                        yield break;
                    }
                    yield return new WaitForSecondsRealtime(2);
                    if (!Connected() || !Ready() || !ObservedTeams()) yield break;
                    yield return Send("2v2/queue", "GET");
                }
            }
        }
    }
}
