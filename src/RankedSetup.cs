// Straftat Tournaments - a STRAFTAT mod (BepInEx 5).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Reflection.Emit;
using System.Threading.Tasks;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using Steamworks;
using TMPro;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace StraftatTournaments
{
    internal static partial class RankedClient
    {
        // Test-session only. Never send a strike, write saves or alter a rating.
        private static readonly Dictionary<ulong, double> ReadyMisses = new Dictionary<ulong, double>();
        internal static string ReadyPause =>
            ReadyMisses.TryGetValue(LobbyState.Me, out double until) && until > Now
                ? $"Ready missed twice. Search again in {Math.Ceiling(until - Now)}s." : null;

        private static string MissedReady(ulong player)
        {
            if (ReadyMisses.TryGetValue(player, out double prior) && prior == 0)
            {
                ReadyMisses[player] = Now + 180;
                return "You missed Ready twice. Ranked paused for 3 minutes.";
            }
            ReadyMisses[player] = 0;
            return "You missed Ready. Another miss pauses Ranked for 3 minutes.";
        }

        internal sealed partial class Handoff
        {
            // Preserve the solo protocol. The selected queue determines the pool, never the player count.
            private const string Mode = "1v1";
            private int TargetWins => _mode == TestMode.Recover ? _resume.Target : 6;
            private const string PoolUrl = TournamentPlugin.Site + "/api/tournament";
            private const string RulesKey = PairKey + "_rules", StartKey = PairKey + "_start";
            private static Handoff _setup, _interrupted;
            private double _transitionUntil;
            internal static bool RoomClosed => _setup == null && _handoff == null && LobbyState.LobbyId == 0;
            private HttpClient _publicRead;
            private Task<string> _response;
            private SceneMotor _motor;
            private List<string> _maps;
            private WeaponRemapPreset _preset;
            private string _rules, _checkedMap;
            private double _swapDeadline, _guestRulesUntil;
            private bool _waitingForRules;
            private int _previousRounds;
            private bool _prompted, _playing, _loaded;
            private Action _restore;

            // Keep failed and finished ranked rooms closed to ordinary starts until the player leaves.
            internal static bool InRanked
            {
                get
                {
                    var lobby = SteamLobby.Instance;
                    // A native ID gap must not turn an accepted room into an ordinary start.
                    if (lobby == null || lobby.CurrentLobbyID == 0)
                        return _handoff != null || _setup != null || lobby != null && lobby.inSteamLobby &&
                            lobby.lobbyManager != null && Attempts.Contains((ulong)lobby.lobbyManager.Lobby);
                    if (_setup != null && (lobby != _setup._menu || lobby.CurrentLobbyID != _setup.Id))
                        StopSetup();
                    return Attempts.Contains(lobby.CurrentLobbyID);
                }
            }

            // Keep the upload hook side-effect free even during a lobby transition.
            internal static bool SuppressSteamScore
            {
                get
                {
                    if (_setup != null || _handoff != null || Returning) return true;
                    var lobby = SteamLobby.Instance;
                    return lobby != null && (Attempts.Contains(lobby.CurrentLobbyID) ||
                        lobby.inSteamLobby && lobby.lobbyManager != null && Attempts.Contains((ulong)lobby.lobbyManager.Lobby));
                }
            }

            private static bool Ordinary() => !InRanked;
            private static bool CanSwitch() => Free() && !InRanked;
            private static bool ReadyState(bool __0) => !__0 || !InRanked;

            private bool SamePair() => _menu != null && _menu == SteamLobby.Instance && LobbyState.LobbyId == Id &&
                _menu.lobbyManager != null && _menu.lobbyManager.Lobby == Id &&
                _me == LobbyState.Me && Patches.LeaderboardsBlocked && SteamUser.BLoggedOn() &&
                !_menu.startAutomatically && !_menu.isInExplorationMap && !_menu.findingQuickMatchLobby &&
                (!_host || _menu.lobbyType == ELobbyType.k_ELobbyTypePrivate && _menu.maxPlayers == Size) &&
                Ready() && LobbyState.Spectators.Count == 0 && LobbyState.Ban == null &&
                (Duo ? _verifiedTeams && ObservedTeams() :
                    ClientInstance.playerInstances.ContainsKey(0) && ClientInstance.playerInstances.ContainsKey(1) &&
                    LobbyState.TeamOf(0) != LobbyState.TeamOf(1));

            // Public tournament settings must never receive account cookies or a Ranked token.
            private bool ReadPool()
            {
                if (_response == null)
                {
                    _motor = SceneMotor.Instance;
                    if (_motor == null || MapsManager.Instance == null) return false;
                    if (_motor.testMap) { StopSetup(); return false; }
                    _previousRounds = _motor.roundAmount;
                    var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false };
                    _publicRead = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
                    Trace("reading " + MatchMode + " playlist and swapper");
                    _response = _publicRead.GetStringAsync(PoolUrl);
                }
                if (!_response.IsCompleted) return false;
                if (_motor == null || _motor != SceneMotor.Instance || _motor.testMap ||
                    ClientInstance.playerInstances.Values.Any(p => p.Ready))
                {
                    StopSetup("The lobby changed. Leave this lobby.");
                    return false;
                }
                try
                {
                    if (DecodePool(JObject.Parse(_response.GetAwaiter().GetResult()), MatchMode)) return true;
                }
                catch (Exception ex) { Trace($"pool read failed: {ex.GetType().Name}"); }
                finally
                {
                    _publicRead?.Dispose();
                    _publicRead = null;
                    _response = null;
                }
                StopSetup(MatchMode + " pool or preset unavailable. Leave this lobby.");
                return false;
            }

            // The Swapper editor can leave an unused row. Keep incomplete
            // mappings invalid and change only the freshly decoded lobby copy.
            private static bool PrepareDuoPreset(WeaponRemapPreset preset)
            {
                foreach (var map in preset.Maps)
                {
                    map.WeaponRemaps.RemoveAll(row => row != null &&
                        row.Precursor == "" && row.Result == "");
                    if (map.WeaponRemaps.Any(row => row == null ||
                        string.IsNullOrWhiteSpace(row.Precursor) || string.IsNullOrWhiteSpace(row.Result)))
                        return false;
                }
                return true;
            }

            private bool DecodePool(JObject data, string mode)
            {
                string playlist, swapper;
                if (Duo)
                {
                    if (!DuoRoster.Pool(data, out playlist, out swapper))
                    {
                        Trace("2v2 missing playlist or swapper code");
                        return false;
                    }
                }
                else
                {
                    var pool = (data["pools"] as JObject)?[mode] as JObject;
                    playlist = (string)(pool?["playlist"] as JObject)?["code"];
                    swapper = (string)(pool?["swapper"] as JObject)?["code"];
                }
                if (!(Updater.Decode(playlist)?["maps"] is JArray maps) || maps.Count == 0) return false;
                foreach (var map in maps)
                {
                    if (map.Type != JTokenType.String || string.IsNullOrWhiteSpace((string)map)) return false;
                    if (!MapsManager.Instance.allMapsDict.ContainsKey((string)map))
                    {
                        Trace($"playlist map unavailable at index {maps.IndexOf(map)}");
                        return false;
                    }
                }
                _preset = Updater.Decode(swapper)?["Preset"]?.ToObject<WeaponRemapPreset>();
                if (_preset?.Maps == null || _preset.Maps.Count == 0 ||
                    _preset.Maps.Any(m => m == null || string.IsNullOrWhiteSpace(m.MapString) || m.WeaponRemaps == null)) return false;
                if (Duo && !PrepareDuoPreset(_preset))
                {
                    Trace("2v2 incomplete weapon mapping");
                    return false;
                }
                _maps = maps.Select(m => (string)m).Distinct().ToList();
                if (_maps.Count != maps.Count) return false;
                // Resolve each entry once here so a bad preset cannot fail halfway through play.
                int changed = 0, covered = 0;
                foreach (string map in _maps)
                {
                    var swaps = _preset.WeaponMap(map);
                    if (swaps.Any(kv => string.IsNullOrWhiteSpace(kv.Key) || string.IsNullOrWhiteSpace(kv.Value))) return false;
                    int count = swaps.Count(kv => kv.Key != kv.Value);
                    if (count > 0) covered++;
                    changed += count;
                }
                if (changed == 0) return false;
                Trace($"pool decoded: {_maps.Count} maps, {covered} with changes, {changed} swaps");
                if (Duo)
                {
                    _rules = MatchLog.Sha(_pair + "|" + Id + "|2v2|" + TargetWins + "|" + playlist + "|" + swapper + "|" + _duoSeed + "|" + _second);
                    return true;
                }
                if (!BindTest(playlist, swapper))
                {
                    Interrupt(_menu, "Recovery expired or the opponent or playlist changed.");
                    return false;
                }
                _rules = MatchLog.Sha(_pair + "|" + Id + "|" + mode + "|" + TargetWins + "|" + playlist + "|" + swapper + "|" + _intent);
                PrepareReport(playlist, swapper);
                return true;
            }

            private void Lock(Toggle box, bool value)
            {
                bool old = box.isOn, enabled = box.interactable;
                _restore += () =>
                {
                    if (box == null) return;
                    if (box.isOn == value) box.SetIsOnWithoutNotify(old);
                    box.interactable = enabled;
                };
                box.SetIsOnWithoutNotify(value);
                box.interactable = false;
            }

            // Only the host's lobby controls feed GameManager.StartGame. FishNet syncs the rules.
            private void ConfigureHost(bool restart = false)
            {
                var rounds = Traverse.Create(_motor).Field("roundAmountDropdown").GetValue<TMP_Dropdown>();
                int old = rounds.value;
                bool enabled = rounds.interactable, wins = _motor.firstToXWins;
                _restore += () =>
                {
                    if (_motor != null) _motor.firstToXWins = wins;
                    if (rounds != null)
                    {
                        if (rounds.value == TargetWins - 2) rounds.SetValueWithoutNotify(old);
                        rounds.interactable = enabled;
                    }
                };
                Lock(_menu.enemyOutlineToggle, true);
                Lock(_menu.friendlyFireToggle, false);
                if (RNGWeaponButton.toggle != null) Lock(RNGWeaponButton.toggle, false);
                _motor.firstToXWins = true;
                rounds.SetValueWithoutNotify(TargetWins - 2);
                rounds.interactable = false;
                if (restart)
                {
                    _motor.sync___set_value_roundAmount(TargetWins, true);
                    _motor.roundAmount = TargetWins;
                }
                else _motor.CmdChangeRoundAmount();
            }

            private string RuleIssue(out bool canSync)
            {
                canSync = false;
                if (_motor == null || SceneMotor.Instance != _motor) return "scene manager changed";
                if (_motor.testMap) return "test map enabled";
                if (_motor.roundAmount != TargetWins) return "round target changed";
                if (_host && !_motor.firstToXWins) return "first-to wins disabled";
                if (_loaded || _host && _playing)
                {
                    canSync = !_host;
                    var game = GameManager.Instance;
                    if (game == null) return "game manager unavailable";
                    if (!game.EnemyOutlinesEnabled) return "outlines off";
                    if (game.FriendlyFireEnabled) return "friendly fire on";
                }
                else if (_host)
                {
                    if (_menu.enemyOutlineToggle == null || !_menu.enemyOutlineToggle.isOn) return "lobby outlines off";
                    if (_menu.friendlyFireToggle == null || _menu.friendlyFireToggle.isOn) return "lobby friendly fire on";
                    if (RNGWeaponButton.toggle != null && RNGWeaponButton.toggle.isOn) return "randomizer on";
                }
                return null;
            }

            private bool RulesOk() => RuleIssue(out _) == null;

            // The guest can receive the scene before its two replicated game options.
            // This window opens once. No host, Ready, score or map gate uses it.
            private bool CheckRules()
            {
                string issue = RuleIssue(out bool canSync);
                if (issue == null)
                {
                    if (_waitingForRules) Trace("guest game settings synchronized");
                    _waitingForRules = false;
                    _guestRulesUntil = 0;
                    return true;
                }
                if (canSync && _guestRulesUntil > Now && (_checkedMap == null || SceneManager.GetActiveScene().name == _checkedMap))
                {
                    if (!_waitingForRules) Trace("guest waiting for game settings: " + issue);
                    _waitingForRules = true;
                    return true;
                }
                string phase = _loaded ? "map" : _playing ? "start" : "lobby";
                string role = _host ? "host" : "guest";
                Trace($"{role} {phase}: {issue}, target {TargetWins}, observed {(_motor == null ? -1 : _motor.roundAmount)}, prior {_previousRounds}");
                StopSetup("Ranked rules changed. Leave this lobby.");
                return false;
            }

            private string PeerRules => Duo ? TeamRules() : SteamMatchmaking.GetLobbyMemberData(_lobby, new CSteamID(_peer), RulesKey);

            internal static void SetupTick()
            {
                if (_interrupted != null && (_setup != null || _interrupted._menu == null ||
                    _interrupted._menu != SteamLobby.Instance || _interrupted._menu.CurrentLobbyID != _interrupted.Id))
                    _interrupted = null;
                if (_setup == null) { CheckRelaunch(); TryRelease(); return; }
                try { _setup.CheckSetup(); }
                catch (Exception e) { TournamentPlugin.LogErrorOnce(e); StopSetup("Setup failed. Leave this lobby."); }
            }

            private double _lastCheck, _readySent;
            private void CheckSetup()
            {
                if (WaitForRestart()) return;
                if (!_playing && !_finished && _prompted)
                {
                    if (_lastCheck > 0 && Now - _lastCheck > 2)
                    {
                        _uncertain = true;
                        Trace($"lobby update gap {Now - _lastCheck:F1}s");
                    }
                    _lastCheck = Now;
                    if (_readySent > 0 && Now - _readySent > 3)
                    {
                        _uncertain = true;
                        _readySent = 0;
                        Trace("no local Ready update after 3s");
                        Popup.Say("Ranked " + MatchMode, "Waiting for the host to confirm Ready.", topClose: true);
                    }
                }
                if (_finished)
                {
                    if (_menu == null || _menu != SteamLobby.Instance || LobbyState.LobbyId != Id ||
                        SceneManager.GetActiveScene().name != "VictoryScene") StopSetup();
                    else if (Duo || !CloseEmptyResult()) ResultsTick();
                    return;
                }
                if (_loaded && SceneManager.GetActiveScene().name == "VictoryScene") { FinishGame(); return; }
                if (!Duo && (_playing || _prompted) && SteamUser.BLoggedOn() && _menu != null &&
                    _menu == SteamLobby.Instance && LobbyState.LobbyId == Id && Data(PairKey) == _pair &&
                    SteamMatchmaking.GetNumLobbyMembers(_lobby) == 1 &&
                    (_confirmed != null || !ClientInstance.playerInstances.Values.Any(p => p != null && p.PlayerSteamID == _peer)) &&
                    SteamMatchmaking.GetLobbyMemberByIndex(_lobby, 0).m_SteamID == _me &&
                    Interrupt(_menu, "Opponent disconnected. Check Ranked for recovery.", "peer")) return;
                if (!SamePair())
                {
                    if (Duo && _seenStart && Interrupt(_menu, "Checking 2v2 recovery.", "peer")) return;
                    StopSetup("The ranked lobby changed. Leave this lobby.");
                    return;
                }
                // A guest can receive the first scene before Steam delivers the host's start marker.
                if (!_playing && !_host && _prompted && (Reserved || _loaded) && Data(StartKey) == _rules) _playing = true;
                if (!_playing && !Reserved)
                {
                    if (!_prompted || !Interrupt(_menu, "Reservation expired. No penalty."))
                        StopSetup("Reservation expired. Leave this lobby.");
                    return;
                }
                if (_rules == null)
                {
                    if (LobbyState.InMatch || PauseManager.Instance == null) { StopSetup(); return; }
                    if (!ReadPool()) return;
                    if (!Reserved) { StopSetup("Reservation expired. Leave this lobby."); return; }
                    if (_host) ConfigureHost();
                    Trace($"rules sent, local target {_motor.roundAmount}");
                    Popup.Say("Ranked " + MatchMode, "Checking match settings...", topClose: true);
                    SteamMatchmaking.SetLobbyMemberData(_lobby, RulesKey, _rules);
                }

                string peer = PeerRules;
                if (_mode == TestMode.Recover && !_prompted && !ResumeValid())
                {
                    Interrupt(_menu, "Recovery expired or opponent changed.");
                    return;
                }
                if (!_prompted && LobbyState.InMatch) { StopSetup(); return; }
                if (!_prompted && string.IsNullOrEmpty(peer)) return;
                if (peer != _rules)
                {
                    if (Duo)
                    {
                        if (_seenStart && Interrupt(_menu, "Checking 2v2 recovery.", "peer")) return;
                        StopSetup("Team settings differ. Leave this lobby.");
                        return;
                    }
                    if (_playing && _loaded && string.IsNullOrEmpty(peer) &&
                        Interrupt(_menu, "Opponent disconnected. No result recorded.")) return;
                    if (!_playing && _prompted && string.IsNullOrEmpty(peer) && Now >= _readyUntil - 3 &&
                        Interrupt(_menu, "Ready window closed. No result recorded.")) return;
                    if (!_playing && !_prompted && !string.IsNullOrEmpty(peer) &&
                        Interrupt(_menu, "Test modes or saved scores differ. Both choose the same test.")) return;
                    StopSetup(string.IsNullOrEmpty(peer) ? "Opponent setup ended. Leave this lobby." : "1v1 settings differ. Leave this lobby.");
                    return;
                }
                if (!_prompted && !_host && _motor != null && _motor.roundAmount != TargetWins) return;
                if (!CheckRules()) return;

                if (_playing || _loaded || LobbyState.InMatch)
                {
                    if (_matchup) HideMatchup();
                    string scene = SceneManager.GetActiveScene().name;
                    // FishNet unloads the old scene before the new map becomes active.
                    // A staging scene is never a playable map or evidence of a successful load.
                    if (IsTransition(scene))
                    {
                        if (_transitionUntil == 0)
                        {
                            Trace("waiting for map during " + scene);
                            _transitionUntil = Now + 20;
                        }
                        if (Now >= _transitionUntil) StopSetup("Map load timed out. Leave this lobby.");
                        return;
                    }
                    _transitionUntil = 0;
                    if (_maps.Contains(scene) && (_playing || !_host && _prompted))
                    {
                        if (!_loaded)
                        {
                            Popup.Hide();
                            _loaded = true;
                            if (!_host)
                            {
                                _guestRulesUntil = Now + 3;
                                if (!CheckRules()) return;
                            }
                        }
                        CheckSwaps(scene);
                        if (_setup == this)
                        {
                            if (Duo) TrackDuoScore();
                            else TrackScore();
                        }
                    }
                    else if (scene != "MainMenu" || _loaded)
                    {
                        Trace("unexpected active scene: " + scene);
                        StopSetup(scene == "MainMenu" ? null : "Unexpected map. Leave this lobby.");
                        return;
                    }
                    if (!_loaded && !Reserved && !_motor.inLoadingScreen) StopSetup("Start failed. Leave this lobby.");
                    return;
                }
                if (!_prompted)
                {
                    _prompted = true;
                    if (Duo) StartDuoReport();
                    else
                    {
                        ConfirmIntent();
                        if (_mode != TestMode.Recover) StartReport();
                    }
                    _readyUntil = _reservedUntil - StartDelay - 3;
                    _lastCheck = Now;
                    _uncertain = _readyUntil - Now < 30;
                    if (!Duo) ShowMatchup();
                    Trace($"settings agreed, target {_motor.roundAmount}, {_maps.Count} maps, preset ready");
                }
                ReadyTick();
            }

            // The queue reservation already runs during handoff. Never extend it locally.
            private const int StartDelay = 3;
            private double _readyUntil, _startAt;
            private int _lastSecond;
            private bool _launching, _uncertain;

            private void ReadyTick()
            {
                bool mine = false, other = true;
                foreach (var p in ClientInstance.playerInstances.Values)
                {
                    if (p.PlayerSteamID == _me) mine = p.Ready;
                    else other &= p.Ready;
                }
                if (!mine || !other) _startAt = 0;
                if (_startAt == 0 && Now >= _readyUntil)
                {
                    // A ready peer stays briefly to allow the idle client to see its deadline.
                    if (mine && !other && Now < _readyUntil + 2) return;
                    string message = "Ready time expired. No result recorded.";
                    if (!mine && !_uncertain && _readySent == 0 && Now < _readyUntil + 2 &&
                        _me == LobbyState.Me && _menu.players.Count == Size && _menu.CurrentLobbyID == Id)
                        message = MissedReady(_me);
                    Trace("Ready expired, self ready " + mine + ", peer ready " + other);
                    Interrupt(_menu, message);
                    return;
                }

                if (mine && other)
                {
                    if (_startAt == 0) _startAt = Now + StartDelay;
                    int remaining = Math.Max(0, (int)Math.Ceiling(_startAt - Now));
                    if (remaining != _lastSecond)
                    {
                        _lastSecond = remaining;
                        Popup.Say("Ranked " + MatchMode, remaining == 0 ? "Starting match..." :
                            $"Starting in {remaining}s", topClose: true);
                    }
                    if (remaining != 0 || !_host) return;
                    if (!CanStart() || PauseManager.Instance == null || PauseManager.Instance.gameStarted)
                    {
                        Interrupt(_menu, "Could not verify the start. No penalty.");
                        return;
                    }
                    _launching = true;
                    try { PauseManager.Instance.StartGameSteam(); }
                    finally { _launching = false; }
                    if (!_playing && this == _setup) Interrupt(_menu, "Start failed. No penalty.");
                    return;
                }

                int seconds = (int)Math.Ceiling(_readyUntil - Now);
                if (_lastSecond == -seconds) return;
                _lastSecond = -seconds;
                _progress = (mine ? (Duo ? "Waiting for players." : "Waiting for opponent.") : "Click Ready.") + $" {seconds}s left.";
                Popup.Say($"Ranked {MatchMode}   First to {TargetWins}",
                    (Duo || _mode == TestMode.Standard ? "" : _reporting ? $"Resume {_seedHost}–{_seedGuest}. " :
                    $"Unrated {(_mode == TestMode.Drill ? "drill" : "recovery")}. Host {_seedHost}–{_seedGuest} guest. ") + _progress, topClose: true);
            }

            private static bool CountdownStart() =>
                !InRanked || (_setup != null && _setup._launching && CanStart());

            private bool RestoreSettings()
            {
                var restore = _restore;
                _restore = null;
                restore?.Invoke();
                bool reset = _motor != null && _motor.roundAmount == TargetWins && _previousRounds > 0 && _previousRounds != TargetWins;
                if (reset) _motor.roundAmount = _previousRounds;
                return reset;
            }

            internal static void StopSetup(string reason = null)
            {
                var room = _setup;
                if (room == null) return;
                try
                {
                    if (room.Duo) room.EndDuoReport();
                    else room.CloseSession(reason);
                }
                catch (Exception e) { TournamentPlugin.LogErrorOnce(e); }
                _setup = null;
                if (room.Duo)
                {
                    room.CloseTeamVoice();
                    room.CloseTeamChat();
                }
                RankedTab.ResultTarget(0);
                if (room._mode == TestMode.Recover) _reservedUntil = 0;
                else if (room._complete && Reserved) _departed = room;
                if (room._host && room._playing && !room._finished && reason != null) _interrupted = room;
                Trace((room._host ? "host " : "guest ") + (reason ?? "setup closed") +
                    " in " + SceneManager.GetActiveScene().name);
                _progress = "Ranked setup ended.";
                room._publicRead?.Dispose();
                if (!room._loaded) Popup.Hide();
                var motor = room._motor;
                bool reset = !room._finished && room.RestoreSettings();
                if (reset) Trace($"restored local target {room._previousRounds}");
                if (room._menu == null || room._menu != SteamLobby.Instance || room._menu.CurrentLobbyID != room.Id) return;
                if (reason != null)
                {
                    _progress = reason;
                    Popup.Say("Ranked " + room.MatchMode, reason, topClose: true);
                }
                try
                {
                    if (!SteamUser.BLoggedOn() || room._me != LobbyState.Me || room.Data(PairKey) != room._pair) return;
                    SteamMatchmaking.SetLobbyMemberData(room._lobby, RulesKey, "");
                    if (!room._host || !LobbyState.IsHost) return;
                    // Never send the host's saved menu target into an already starting game.
                    if (reset && !room._playing && !room._loaded && motor == SceneMotor.Instance &&
                        FishNet.InstanceFinder.NetworkManager?.IsServer == true)
                    {
                        Trace($"host restored lobby target {room._previousRounds}");
                        motor.sync___set_value_roundAmount(room._previousRounds, true);
                    }
                    if (room._playing && room.Data(StartKey) == room._rules)
                        SteamMatchmaking.SetLobbyData(room._lobby, StartKey, "");
                }
                catch (Exception e) { TournamentPlugin.LogErrorOnce(e); }
            }

            internal static bool LocalReady()
            {
                bool ok = CanReady();
                if (!ok) Trace("Ready click blocked by local checks");
                if (ok && _setup != null && _setup._readySent == 0) _setup._readySent = Now;
                return ok;
            }

            private static bool ServerReady()
            {
                if (!InRanked) return true;
                bool ok = CanReady();
                if (!ok) Trace("Ready blocked by host checks");
                return ok;
            }

            private static void ReadyUpdate(ClientInstance __instance, bool __0)
            {
                var room = _setup;
                if (room == null || room._playing || room._finished || __instance == null) return;
                ulong who = __instance.PlayerSteamID;
                if (!room.HasMember(who)) return;
                if (!__0) room._startAt = 0;
                if (who == room._me) room._readySent = 0;
                Trace($"Ready update {(who == room._me ? "self" : "peer")} = {__0}");
            }

            private static void ConnectionEnd(SteamNetConnectionStatusChangedCallback_t __0)
            {
                if (_setup == null && _handoff == null) return;
                int state = (int)__0.m_info.m_eState;
                if (state == 4 || state == 5)
                {
                    if (_setup != null) _setup._uncertain = true;
                    Trace($"Steam transport ended, state {state}, reason {__0.m_info.m_eEndReason}");
                }
            }

            internal static bool CanReady()
            {
                if (!InRanked) return true;
                var room = _setup;
                try
                {
                    return room != null && room._preset != null && room._prompted && !room._playing && !room._loaded && Reserved && !LobbyState.InMatch &&
                        room.SamePair() && room.RulesOk() && room.PeerRules == room._rules;
                }
                catch (Exception e) { TournamentPlugin.LogErrorOnce(e); return false; }
            }

            private static bool CanStart()
            {
                if (!InRanked)
                {
                    if (Reserved) Trace("native start outside the bound ranked lobby");
                    return true;
                }
                bool ok = CanReady() && _setup._host && GameManager.Instance != null && SpawnerManager.Instance != null &&
                    LobbySlots.Complete(_setup._menu, _setup.Size) && ClientInstance.playerInstances.Values.All(p => p.Ready) && LobbyState.PlayersReady();
                if (!ok)
                {
                    Trace("start blocked: settings or readiness incomplete");
                    Popup.Say("Ranked", "Check match settings and all Ready buttons.", topClose: true);
                }
                return ok;
            }

            internal static bool Start(SceneMotor motor)
            {
                if (!CountdownStart()) return false;
                var room = _setup;
                if (room == null || motor != room._motor) return false;
                try
                {
                    room.ApplyMaps(motor);
                    if (room.QueueMatches(motor) &&
                        SteamMatchmaking.SetLobbyData(room._lobby, StartKey, room._rules))
                    {
                        Trace($"start authorized: target {motor.roundAmount}, {room._maps.Count} maps");
                        room._playing = true;
                        room.HideMatchup();
                        return true;
                    }
                }
                catch (Exception e) { TournamentPlugin.LogErrorOnce(e); }
                if (PauseManager.Instance != null) PauseManager.Instance.gameStarted = false;
                StopSetup("Start failed. Leave this lobby.");
                return false;
            }

            // The reservation gates the start. Only the same pair in this game may continue after it expires.
            private bool CanContinue() => !_finished && _host && _playing && SamePair() && RulesOk() && PeerRules == _rules;

            private bool QueueMatches(SceneMotor motor) => motor.PlayListMaps.SequenceEqual(_maps) &&
                motor.PlayListMapsQueue.Count == _maps.Count && new HashSet<string>(motor.PlayListMapsQueue).SetEquals(_maps);

            private static bool NextRound(SceneMotor __instance)
            {
                if (!InRanked) return true;
                var room = _setup;
                if (room != null && room._motor == __instance && room.CanContinue() && room.QueueMatches(__instance))
                    return true;

                // Blocking ChangeNetworkScene alone strands both clients on the loading screen.
                // Only the original host of this exact failed match may take the native exit.
                if (room != null && room._host && room._playing && !room._finished && room._motor == __instance)
                    StopSetup("Round validation failed. Leave this lobby.");
                var failed = _interrupted;
                if (failed != null && failed._motor != null && failed._motor == __instance && __instance == SceneMotor.Instance &&
                    failed._menu != null && failed._menu == SteamLobby.Instance && failed.Id == LobbyState.LobbyId &&
                    failed._me == LobbyState.Me && LobbyState.IsHost && LobbyState.InMatch &&
                    FishNet.InstanceFinder.NetworkManager?.IsServer == true && failed.Verified())
                {
                    _interrupted = null;
                    Trace("invalid next round: leaving the failed ranked lobby");
                    failed._menu.LeaveLobby();
                }
                return false;
            }

            private static bool IsTransition(string scene) => scene == "EmptyScene" || scene == "MovedObjectsHolder" ||
                scene == "FallbackActiveScene" || scene == "DelayedDestroy";

            // Redirect only the host's per-map read. SelectedPreset remains the player's, even during a save.
            private static WeaponRemapPreset ForMap(string map)
            {
                if (!InRanked) return WeaponRemapper.SelectedPreset;
                var room = _setup;
                if (room == null) return null;
                if (room._finished) return WeaponRemapper.SelectedPreset;
                if (!room._playing || map == "VictoryScene" || IsTransition(map)) return null;
                if (room._motor != null && room._maps.Contains(map) &&
                    Traverse.Create(room._motor).Field("currentSceneName").GetValue<string>() == map && room.CanContinue())
                {
                    return room._preset;
                }
                StopSetup("Ranked map or settings mismatch. Leave this lobby.");
                return null;
            }

            // The host bakes the dictionary on scene load. The guest receives it via FishNet.
            private void CheckSwaps(string scene)
            {
                if (_checkedMap != scene)
                {
                    _checkedMap = scene;
                    _swapDeadline = Now + 3;
                }
                if (_swapDeadline == 0) return;
                var spawner = SpawnerManager.Instance;
                var expected = _preset.WeaponMap(scene);
                var actual = spawner?.Swaps;
                bool ok = spawner != null && !spawner.randomiseWeapons && spawner.swapGuns && actual != null &&
                    actual.Count == expected.Count && expected.All(kv => actual.TryGetValue(kv.Key, out string value) && value == kv.Value);
                if (!ok && Now < _swapDeadline) return;
                _swapDeadline = 0;
                int applied = actual?.Count(kv => kv.Key != kv.Value) ?? 0;
                Trace($"{scene}: expected {expected.Count(kv => kv.Key != kv.Value)}, observed {applied}, match {ok}");
                if (!ok) StopSetup("Ranked swapper not applied. Leave this lobby.");
            }

            private static IEnumerable<CodeInstruction> PresetReads(IEnumerable<CodeInstruction> code, ILGenerator generator)
            {
                var selected = AccessTools.Field(typeof(WeaponRemapper), nameof(WeaponRemapper.SelectedPreset));
                var read = generator.DeclareLocal(typeof(WeaponRemapPreset));
                var list = code.ToList();
                var reads = list.Where(i => i.LoadsField(selected)).ToArray();
                if (reads.Length != 2) throw new InvalidOperationException("Ranked preset hook unavailable.");
                // The null check and the subsequent use must see the same value.
                reads[0].opcode = OpCodes.Ldarg_0;
                reads[0].operand = null;
                list.InsertRange(list.IndexOf(reads[0]) + 1, new[]
                {
                    new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(Handoff), nameof(ForMap))),
                    new CodeInstruction(OpCodes.Stloc, read),
                    new CodeInstruction(OpCodes.Ldloc, read)
                });
                reads[1].opcode = OpCodes.Ldloc;
                reads[1].operand = read;
                return list;
            }
        }
    }
}
