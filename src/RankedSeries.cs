using System;
using System.Linq;
using Steamworks;
using FishNet.Object.Synchronizing;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StraftatTournaments
{
    internal static partial class RankedClient
    {
        internal sealed partial class Handoff
        {
            private const string VoteKey = PairKey + "_vote", CommitKey = PairKey + "_commit";
            private bool _requested, _published, _boundNext;
            private bool _openingRematch;
            private double _voteUntil;
            private string _result, _commit;
            private double _restartDeadline;
            private bool _restartCall;

            private SyncList<int> _votes;
            private string[] _remainingMaps;

            private void ApplyMaps(SceneMotor motor, bool continuing = false)
            {
                var maps = motor.PlayListMaps.ToArray();
                var queue = motor.PlayListMapsQueue.ToArray();
                _restore += () =>
                {
                    if (motor == null || !motor.PlayListMaps.SequenceEqual(_maps)) return;
                    // Restore menu settings before the game saves. Keep a separate copy
                    // of the rotated queue, including the very next unplayed map.
                    if (!_second && QueueMatches(motor)) _remainingMaps = motor.PlayListMapsQueue.ToArray();
                    motor.PlayListMaps.Clear();
                    motor.PlayListMaps.AddRange(maps);
                    motor.PlayListMapsQueue.Clear();
                    foreach (string map in queue) motor.PlayListMapsQueue.Enqueue(map);
                };
                if (!continuing) { LobbyState.SetMaps(motor, _maps); return; }
                motor.PlayListMaps.Clear();
                motor.PlayListMaps.AddRange(_maps);
                motor.PlayListMapsQueue.Clear();
                foreach (string map in _remainingMaps) motor.PlayListMapsQueue.Enqueue(map);
            }

            private void RecordResult(int host, int guest)
            {
                StopTracking();
                ForgetCheckpoint();
                _confirmed = null;
                if (_host) SteamMatchmaking.SetLobbyJoinable(_lobby, false);
                _result = MatchLog.Sha($"result|{_rules}|{GameTag}|{host}|{guest}");
                _voteUntil = Now + 120;
            }

            private bool Eligible => !_second && _result != null && Now < _voteUntil &&
                (_openingRematch || !_sending && _delivery?.State == "agreed" && _canRematch);

            // VotedPlayers contains native player IDs, not Steam IDs or team IDs.
            // Never infer consent from the number of people still connected.
            private bool Unanimous()
            {
                if (!_requested || _votes == null || _votes.Count != Size ||
                    ClientInstance.playerInstances.Count != Size) return false;
                foreach (var player in ClientInstance.playerInstances.Values)
                    if (player == null || !_votes.Contains(player.PlayerId)) return false;
                return true;
            }

            private bool SameResult() => _setup == this && !Returning && AtResult() && SamePair() &&
                PeerRules == _rules && Data(StartKey) == _rules && (!_host || _remainingMaps != null);

            private bool GuestsConfirmed(string marker)
            {
                foreach (var player in ClientInstance.playerInstances.Values)
                    if (player.PlayerSteamID != _me && SteamMatchmaking.GetLobbyMemberData(
                        _lobby, new CSteamID(player.PlayerSteamID), VoteKey) != marker) return false;
                return true;
            }

            private void Unavailable()
            {
                _voteUntil = 0;
                Trace("rematch unavailable, keeping completed result");
            }

            // The native vote is revocable until unanimity. Each client then binds
            // the next rated game before the host can commit the scene transition.
            private void ResultsTick()
            {
                if (!Eligible || !Unanimous() || !SameResult()) return;
                if (!_openingRematch)
                {
                    _openingRematch = true;
                    _voteUntil = Now + 40;
                    if (Duo) TournamentPlugin.I.StartCoroutine(ReserveRematch());
                    else BindNext(_delivery.Rematch());
                    return;
                }
                if (!_boundNext || _sending) return;
                if (_delivery == null || !(_delivery.State == "bound" || _delivery.State == "playing"))
                {
                    Unavailable();
                    return;
                }
                if (!_published)
                {
                    SteamMatchmaking.SetLobbyMemberData(_lobby, VoteKey, _result);
                    _published = true;
                }
                if (_host)
                {
                    if (_commit == null)
                    {
                        if (!GuestsConfirmed(_result) || !SteamMatchmaking.SetLobbyJoinable(_lobby, false) ||
                            !SteamMatchmaking.SetLobbyData(_lobby, CommitKey, _result)) return;
                        _commit = _result;
                    }
                    if (!GuestsConfirmed("ready-" + _result)) return;
                }
                else if (Data(CommitKey) != _result) return;

                ArmRestart();
            }

            private void BindNext(RankedReport next)
            {
                if (next == null || !OwnsReport) { Unavailable(); return; }
                _delivery = next;
                _boundNext = true;
                StartReport();
            }

            private void ArmRestart()
            {
                if (Duo) CloseTeamChat();
                _votes = null;
                _presenceStarted = _requested = _canRematch = false;
                _dirty = true;
                _second = true;
                if (_rounds != RankedRounds.Drill) _rounds = RankedRounds.Missing;
                _gameTag = null;
                _localReport = null;
                RankedTab.ResultTarget(0);
                _finished = _loaded = false;
                _checkedMap = _lastSent = _confirmed = null;
                _waitingForRules = _seenStart = false;
                _guestRulesUntil = _scoreDeadline = _transitionUntil = 0;
                _seedHost = _seedGuest = _observedHost = _observedGuest = 0;
                _restartDeadline = Now + 20;
                if (Duo)
                {
                    OpenTeamChat();
                    OpenTeamVoice();
                }
                if (!_host)
                {
                    _motor.roundAmount = TargetWins;
                    SteamMatchmaking.SetLobbyMemberData(_lobby,VoteKey,"ready-" + _result);
                    Trace("guest armed rematch");
                    return;
                }
                ConfigureHost(restart:true);
                if (Duo)
                {
                    // SetGamemode would reseed the teams. Retain the verified split.
                    var mode = _menu.GamemodeDropdown;
                    int before = mode.value;
                    bool enabled = mode.interactable;
                    _restore += () =>
                    {
                        if (mode == null) return;
                        mode.SetValueWithoutNotify(before);
                        mode.interactable = enabled;
                    };
                    mode.SetValueWithoutNotify(1);
                    mode.interactable = false;
                }
                ApplyMaps(_motor, continuing:true);
                _restartCall = true;
                try { _motor.ServerRestartGameScene(); }
                finally { _restartCall = false; }
            }

            internal static bool AllowRestart(SceneMotor motor)
            {
                var room = _setup;
                if (room == null || !room._restartCall || !room._second || !room._host ||
                    room._motor != motor || !room.CanContinue() || !room.QueueMatches(motor) ||
                    room._commit != room._result || room.Data(CommitKey) != room._result ||
                    SceneManager.GetActiveScene().name != "VictoryScene") return false;
                room._restartCall = false;
                Trace("same-lobby rematch authorized by all players");
                return true;
            }

            private bool WaitForRestart()
            {
                if (_restartDeadline == 0) return false;
                if (Now >= _restartDeadline || _menu == null || _menu != SteamLobby.Instance ||
                    LobbyState.LobbyId != Id || _me != LobbyState.Me || !Members() ||
                    SteamMatchmaking.GetNumLobbyMembers(_lobby) != Size)
                {
                    Trace("rematch transition stopped");
                    StopSetup();
                    if (_menu != null && _menu == SteamLobby.Instance && _menu.CurrentLobbyID == Id &&
                        _me == LobbyState.Me) _menu.LeaveLobby();
                    return true;
                }
                string scene = SceneManager.GetActiveScene().name;
                if (scene == "VictoryScene" || IsTransition(scene)) return true;
                _restartDeadline = 0;
                return false;
            }
        }
    }
}
