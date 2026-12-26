// Straftat Tournaments - a STRAFTAT mod (BepInEx 5).

using System;
using System.Collections;
using System.Linq;
using FishNet.Transporting;
using HeathenEngineering.SteamworksIntegration;
using Steamworks;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StraftatTournaments
{
    internal static partial class RankedClient
    {
        private static Handoff _returning;
        internal static bool Returning => _returning != null;

        internal sealed partial class Handoff
        {
            private bool _finished;

            // NewSceneSpawn can save before the score screen starts. Restore locally without
            // changing the peer's round target or markers while their last scene is loading.
            private static void BeforeSave()
            {
                if (_setup != null && _setup._restartDeadline == 0 && !_setup._finished && SceneManager.GetActiveScene().name == "VictoryScene")
                    _setup.FinishGame();
            }

            // LeaveMatch returns a host to the same Steam lobby. After a verified
            // result we need the full LeaveLobby path, even before the Steam callback.
            private static bool BeforeLeaveMatch(SteamLobby __instance)
            {
                if (_returning != null && _returning.OwnsResult(__instance)) return false;
                var room = _setup;
                if (room != null && room.OwnsResult(__instance))
                {
                    room.ExitResult(false, true);
                    return false;
                }
                if (room != null && room._playing && room.Interrupt(__instance, departure: "self")) return false;
                if (room != null && room._menu == __instance) StopSetup();
                return true;
            }

            internal static void BeforeExit(SteamLobby __instance)
            {
                var room = _setup;
                if (room == null || room._menu != __instance) return;
                if (room.OwnsResult(__instance)) room.ExitResult(false, true, nativeLeaving: true);
                else
                {
                    if (room._playing) Trace("native full lobby exit before results");
                    StopSetup();
                }
            }

            private bool OwnsResult(SteamLobby menu) => _finished && _me == LobbyState.Me &&
                menu != null && menu == _menu && menu == SteamLobby.Instance && menu.CurrentLobbyID == Id;

            private void FinishGame()
            {
                if (_finished) return;
                if (Duo) { FinishTest(); return; }
                try
                {
                    var score = ScoreManager.Instance;
                    if (_loaded && _playing && !_scoreInvalid && _seenStart && SamePair() && RulesOk() && PeerRules == _rules && Data(StartKey) == _rules &&
                        score != null && score.PlayerIdToTeamId.TryGetValue(0, out int a) &&
                        score.PlayerIdToTeamId.TryGetValue(1, out int b) && a != b)
                    {
                        int first = score.GetPoints(a), second = score.GetPoints(b);
                        int high = Math.Max(first, second), low = Math.Min(first, second);
                        if (high == TargetWins && low >= 0 && low < TargetWins && Teams(out int hostTeam,out int guestTeam) &&
                            score.GetPoints(hostTeam) >= _observedHost && score.GetPoints(guestTeam) >= _observedGuest)
                        {
                            RestoreSettings();
                            _finished = true;
                            TraceResult(first, second);
                            RankedTab.ResultTarget(TargetWins);
                            return;
                        }
                    }
                }
                catch (Exception e) { TournamentPlugin.LogErrorOnce(e); }
                StopSetup();
            }

            // Compare both testers' observations offline, regardless of slot order.
            // A missing identity or log failure must never block the exit buttons.
            private void TraceResult(int first, int second)
            {
                try
                {
                    var players = ClientInstance.playerInstances;
                    ulong zero = players[0].PlayerSteamID, one = players[1].PlayerSteamID;
                    if (!(zero == _me && one == _peer || zero == _peer && one == _me)) return;
                    string tag = GameTag;
                    string role = _host ? "host" : "guest";
                    int host = zero == Host ? first : second;
                    int guest = zero == Host ? second : first;
                    RecordResult(host, guest);
                    Trace($"local result {tag} role {role} target {TargetWins} host {host} guest {guest}");
                    string rounds = RankedRounds.Advance(_rounds, host, guest);
                    Trace($"rounds {tag} role {role} game {(_second ? 2 : 1)} {rounds}");
                    if (_localReport != null)
                    {
                        try
                        {
                            var folder = System.IO.Path.Combine(BepInEx.Paths.ConfigPath, "RankedReports", Build);
                            bool saved = _localReport.WriteCompleted(folder, tag, host, guest, rounds);
                            Trace(saved ? "saved local report " + tag : "no new local report " + tag);
                        }
                        catch (Exception) { Trace("local report write failed, use the game log"); }
                        _localReport = null;
                        SendScore(host, guest, true);
                    }
                }
                catch (Exception) { Trace("local result unavailable"); }
            }

            private bool AtResult() => _finished && _me == LobbyState.Me && _menu != null &&
                _menu == SteamLobby.Instance && _menu.lobbyManager != null &&
                LobbyState.LobbyId == Id && _menu.lobbyManager.Lobby == Id &&
                SceneManager.GetActiveScene().name == "VictoryScene";

            // Native guests normally have no Return to Menu pedestal.
            private static bool HideResultButton(bool ___returnMenu)
            {
                if (!___returnMenu || _setup == null) return true;
                BeforeSave();
                return _setup == null || !_setup.AtResult();
            }

            private bool CloseEmptyResult(bool peerLeft = false)
            {
                if (!AtResult() || Returning || !SteamUser.BLoggedOn() ||
                    (!peerLeft && (SteamMatchmaking.GetNumLobbyMembers(_lobby) != 1 ||
                    SteamMatchmaking.GetLobbyMemberByIndex(_lobby, 0).m_SteamID != _me)) ||
                    Data(PairKey) != _pair) return false;
                Trace("opponent left results, closing the finished lobby");
                ExitResult(false, true);
                return true;
            }

            // Keep the game’s podiums, focus animation, vote RPC and names.
            private static void ResultButton(bool ___restartGame, FishNet.Object.Synchronizing.SyncList<int> ___VotedPlayers)
            {
                if (!___restartGame || !InRanked) return;
                BeforeSave();
                if (_setup != null && _setup.AtResult()) _setup._votes = ___VotedPlayers;
            }

            private static void ResultState(bool ___restartGame, TMP_Text ___voteRematchText)
            {
                var room = _setup;
                if (!___restartGame || room == null || !room._finished || ___voteRematchText == null) return;
                if (room._second || Now >= room._voteUntil || !room._sending && !room.Eligible)
                    ___voteRematchText.text = "NO REMATCH";
                else if (room._openingRematch || room._sending)
                    ___voteRematchText.text = "CONFIRMING";
            }

            private static bool Interact(bool ___restartGame, bool ___returnMenu, bool ___scrambleTeams)
            {
                if (InDuos && ___scrambleTeams) return false;
                if (___returnMenu && _setup != null)
                {
                    _setup._requested = _setup._checkingSolo = false;
                    return true;
                }
                if (!___restartGame || ___returnMenu || !InRanked) return true;
                var room = _setup;
                if (room == null || room._openingRematch || !room.Eligible || room._votes == null ||
                    !Application.isFocused || TournamentPlugin.Chatting() || !room.SameResult()) return false;
                room._requested = !room._requested;
                return true;
            }

            private void ExitResult(bool search, bool passive, bool nativeLeaving = false)
            {
                if (Returning || this != _setup || !OwnsResult(_menu)) return;
                if (Duo && !_second && !_openingRematch && !nativeLeaving && !_checkingSolo)
                    TournamentPlugin.I.StartCoroutine(DuoSignal(_pair, "no"));
                ExitToRanked(search, passive, nativeLeaving);
            }

            private string _exitNotice;

            // A native LeaveMatch can return the host to a one-person lobby.
            // Only leave the exact private room that completed the ranked handoff.
            private string _departure;
            private bool Interrupt(SteamLobby menu, string notice = null, string departure = null)
            {
                if (!_complete || _finished || Returning || this != _setup || _me != LobbyState.Me ||
                    menu == null || menu != _menu || menu != SteamLobby.Instance || menu.CurrentLobbyID != Id ||
                    SceneManager.GetActiveScene().name == "VictoryScene") return false;
                _departure = departure;
                _exitNotice = notice ?? (Duo ? "Checking 2v2 recovery." : "Match interrupted. Check Ranked for recovery.");
                ExitToRanked(false, true, false);
                return Returning;
            }

            private void ExitToRanked(bool search, bool passive, bool nativeLeaving)
            {
                try
                {
                    var transport = LobbyState.FishySteamworks(_menu);
                    if (search && transport == null) return;
                    Trace(_exitNotice != null ? "interrupted, returning without a score" : search ? "queue again, leaving results" : passive ? "peer exit, leaving results" : "return to ranked");
                    _returning = this;
                    _status = "Leaving the ranked lobby...";
                    StopSetup();
                    if (!nativeLeaving) _menu.LeaveLobby();
                    TournamentPlugin.I.StartCoroutine(ReturnToMenu(transport, search, passive));
                }
                catch (Exception e)
                {
                    _returning = null;
                    TournamentPlugin.LogErrorOnce(e);
                    Popup.Say("Ranked " + MatchMode, "Could not leave the ranked lobby. Check the menu.", topClose: true);
                }
            }

            private IEnumerator ReturnToMenu(Transport transport, bool search, bool passive)
            {
                var pause = new WaitForSecondsRealtime(0.2f);
                double timeout = Now + 20;
                SteamLobby opened = null;
                LobbyData old = _lobby;
                try
                {
                    while (_returning == this)
                    {
                        var lobby = SteamLobby.Instance;
                        if (_account != _me || LobbyState.Me != _me || !SteamUser.BLoggedOn() || !Patches.LeaderboardsBlocked ||
                            lobby != null && (lobby.findingQuickMatchLobby || lobby.isInExplorationMap ||
                                lobby.CurrentLobbyID != 0 && lobby.CurrentLobbyID != Id)) break;

                        if (ReferenceEquals(opened, null))
                        {
                            if (Now >= timeout) break;
                            if (SceneManager.GetActiveScene().name != "MainMenu" || lobby == null || RankedLobby.Reloading ||
                                PauseManager.Instance == null || !PauseManager.Instance.inMainMenu || lobby.CurrentLobbyID != 0)
                            { yield return pause; continue; }
                            if (!Ranked.OpenPanel(lobby)) { yield return pause; continue; }
                            opened = lobby;
                        }
                        if (!Ranked.PanelOpen(opened) || SceneManager.GetActiveScene().name != "MainMenu" ||
                            PauseManager.Instance == null || !PauseManager.Instance.inMainMenu) break;

                        if (transport != null && !RankedLobby.Stopped(transport) || RankedLobby.Blocked() != null ||
                            ClientInstance.playerInstances.Count != 0 ||
                            old.IsAMember(new CSteamID(_me)))
                        {
                            if (Now >= timeout || opened.inSteamLobby) break;
                            _status = "Waiting for multiplayer to disconnect.";
                        }
                        else if (!search)
                        {
                            _returning = null;
                            _progress = _status = "Ranked lobby closed.";
                            Trace("returned to ranked, previous lobby disconnected");
                            Ranked.ClosePanel(opened);
                            if (passive && SecondsLeft > 0 && _departure != "self" && _ticket.Binding.Length != 0)
                                Popup.Say("Ranked 1v1", "Reconnecting to your opponent...", topClose: true);
                            else if (passive && SecondsLeft > 0) Ranked.PromptReconnect();
                            else if (passive) Popup.Say("Ranked lobby closed",
                                _exitNotice ?? "The match has ended. You are back in Ranked.", topClose: true);
                            yield break;
                        }
                        else if (Reserved)
                            _status = $"Next search in {Math.Ceiling(_reservedUntil - Now)}s. Waiting for the previous match to close.";
                        else
                        {
                            _returning = null;
                            Find(_search, Duo ? TestMode.Duo : TestMode.Standard);
                            Ranked.RefreshPanel();
                            yield break;
                        }
                        yield return pause;
                    }
                }
                finally
                {
                    if (_returning == this)
                    {
                        _returning = null;
                        _progress = _status = search ? "Queue Again stopped. Check the menu and try again." :
                            "Could not confirm the lobby exit. Check the menu.";
                        Ranked.RefreshPanel();
                        Popup.Say("Ranked " + MatchMode, _status, topClose: true);
                    }
                }
            }
        }
    }
}
