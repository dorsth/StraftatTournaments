// Straftat Tournaments - a STRAFTAT mod (BepInEx 5).

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using HeathenEngineering.SteamworksIntegration;
using Newtonsoft.Json.Linq;
using Steamworks;
using UnityEngine;

namespace StraftatTournaments
{
    internal static partial class RankedClient
    {
        private static Handoff _handoff;
        private static string _progress;
        private static bool _retryable;

        // A reservation owns one Steam request. Global Steam events can arrive before its call result.
        internal sealed partial class Handoff
        {
            // Older handoffs have no start guard. Require the same setup protocol before connecting.
            private const string PairKey = "dorsth_t_ranked_1v1";
            internal const string Build = "v1.5-S0";
            private const string BuildKey = PairKey + "_build";
            // All four clients must agree when the mic and default chat switch to public.
            private string RoomBuild => Build + (Duo ? "-teams3" : "-duel2");
            internal static void Trace(string stage) => TournamentPlugin.Log.LogInfo("Ranked " + Build + ": " + stage);
            private string PeerBuild => SteamMatchmaking.GetLobbyMemberData(_lobby, new CSteamID(_peer), BuildKey);
            private static readonly HashSet<ulong> Attempts = new();
            internal static bool Issuing { get; private set; }
            private static int _unresolved;
            private static ulong _ordinary;
            private static readonly Dictionary<ulong, LobbyEnter_t> Early = new();
            private static readonly HashSet<ulong> Deferred = new();
            private readonly SteamLobby _menu = SteamLobby.Instance;
            private readonly ulong _me = _account;
            private readonly string _search = Text("search"), _pair = Text("pair");
            // The server's results protocol is independent of the lobby build number.
            private const string ReportProtocol = "D26";
            private readonly bool _canReport = Text("reporting") == ReportProtocol;
            private bool _reporting;
            private readonly JToken _expiry = _reply?["expires"];
            private readonly DuoRoster _roster;
            private readonly bool _host = Text("role") == "host";
            private readonly ulong _peer;
            private CSteamID _lobby;
            private LobbyCreated_t _created;
            private LobbyEnter_t _entered;
            private bool _failed, _dispatch, _started, _complete, _issued, _returned;

            internal Handoff()
            {
                _mode = _requestMode;
                if (Duo)
                {
                    _roster = DuoRoster.Read(_reply, _me);
                    _duoParent = Text("parent");
                    _duoSeed = Text("seed") ?? "";
                    _second = _reply?["second"]?.Type == JTokenType.Boolean && (bool)_reply["second"];
                    _duoRecovery = _reply?["recovery"]?.Type == JTokenType.Boolean && (bool)_reply["recovery"];
                    foreach (char t in _duoSeed)
                        if (t == '1') _seedHost++;
                        else if (t == '2') _seedGuest++;
                        else _failed = true;
                    if (_seedHost >= 6 || _seedGuest >= 6 || !_duoRecovery && _duoSeed.Length != 0) _failed = true;
                }
                if (ulong.TryParse(Text("opponent"), out ulong peer)) _peer = peer;
            }

            private ulong Id => _lobby.m_SteamID;
            private ulong Host => Duo ? _roster.Host : _host ? _me : _peer;
            private string _hostAddress;
            private string HostAddress => _hostAddress ??= Host.ToString();
            private bool Current => this == _handoff && !_failed && Reserved && _menu != null &&
                _menu == SteamLobby.Instance && Patches.LeaderboardsBlocked && SteamUser.BLoggedOn() &&
                (_link != null ? _resume == _ticket && _resume.Valid(_me, _peer, _resume.Pool, Now)
                               : _token != null && _expires > Now) && !_menu.findingQuickMatchLobby && !_menu.isInExplorationMap &&
                PauseManager.Instance != null && PauseManager.Instance.inMainMenu &&
                (_menu.CurrentLobbyID == 0 || (Id != 0 && _menu.CurrentLobbyID == Id));

            internal bool Matches()
            {
                if (Duo)
                {
                    if (_failed || !_voiceReady || _roster == null || !_roster.Same(DuoRoster.Read(_reply, _me)) ||
                        _duoParent != Text("parent") || _duoSeed != (Text("seed") ?? "") ||
                        !(_expiry?.Type is JTokenType.Integer or JTokenType.Float)) return false;
                }
                else if (_expiry?.Type != JTokenType.Integer || !long.TryParse(_expiry.ToString(), out long expiry) || expiry <= 0 ||
                    _peer == _me || !new CSteamID(_peer).IsValid() ||
                    new CSteamID(_peer).GetEAccountType() != EAccountType.k_EAccountTypeIndividual ||
                    new CSteamID(_peer).GetEUniverse() != EUniverse.k_EUniversePublic ||
                    Text("opponent") != _peer.ToString() || Text("host") != HostAddress ||
                    Text("role") != (_host ? "host" : "guest")) return false;
                if ((_reply["mode"] != null && Text("mode") != MatchMode) || !JToken.DeepEquals(_reply["expires"], _expiry) ||
                    Text("status") != "confirmed" || Text("search") != _search || Text("pair") != _pair ||
                    !(_replyDeadline > Now && _replyDeadline <= Now + 90)) return false;
                _reservedUntil = Math.Min(_reservedUntil, _replyDeadline);
                if (_reply["lobby"] == null) return Id == 0;
                if (!ulong.TryParse(Text("lobby"), out ulong id) || Text("lobby") != id.ToString() ||
                    !Valid(id) || (Id != 0 && id != Id)) return false;
                _lobby = new CSteamID(id);
                _reporting = _mode == TestMode.Standard && Text("report") == ReportProtocol;
                if (_reporting) SetOpponentRank(_reply["opponentRank"] as Newtonsoft.Json.Linq.JObject);
                return true;
            }

            private static bool Valid(ulong id)
            {
                var lobby = new CSteamID(id);
                return lobby.IsValid() && lobby.IsLobby() && lobby.GetEUniverse() == EUniverse.k_EUniversePublic;
            }

            internal static void Apply(Harmony h)
            {
                void Guard(Type type, string method, string prefix) =>
                    h.Patch(AccessTools.Method(type, method), prefix: new HarmonyMethod(typeof(Handoff), prefix));
                var t = typeof(SteamLobby);
                Guard(t, "OnLobbyCreated", nameof(Created));
                Guard(t, "OnLobbyEntered", nameof(Entered));
                Guard(typeof(LobbiesListManager), "DisplayLobbyWithData", nameof(ShowBrowserRow));
                Guard(t, "OnInviteReceived", nameof(Invite));
                Guard(t, "OnLobbyKicked", nameof(Kicked));
                Guard(t, "OnLobbyChatUpdate", nameof(ChatUpdate));
                Guard(t, "OnJoinRequest", nameof(JoinRequest));
                Guard(t, "OnRichPresenceJoinRequested", nameof(GuardRichPresenceJoin));
                Guard(t, "JoinLobby", nameof(JoinById));
                Guard(t, "JoinLobbyWithText", nameof(JoinByText));
                foreach (string name in new[] {
                    "Create", "CreateLobbyDirect", "RunQuickMatch", "EnterExplorationMap" })
                    Guard(t, name, nameof(CanSwitch));
                Guard(typeof(LobbyInviteInstance), "Join", nameof(InviteCard));
                Guard(typeof(SteamMatchmaking), "JoinLobby", nameof(AllowedLobby));
                Guard(t, "LeaveLobby", nameof(BeforeExit));
                Guard(t, "LeaveMatch", nameof(BeforeLeaveMatch));
                Guard(typeof(SaveLoadSystem), "Save", nameof(BeforeSave));
                Guard(typeof(PlayerListItem), "SetSelfTeamId", nameof(KeepTeam));
                h.Patch(AccessTools.Method(typeof(PlayerListItem), "Start"),
                    postfix: new HarmonyMethod(typeof(Handoff), nameof(HideRemovalButtons)));
                Guard(typeof(PlayerListItem), "KickPlayer", nameof(AllowPlayerRemoval));
                Guard(typeof(PlayerListItem), "LobbyBan", nameof(AllowPlayerRemoval));
                Guard(typeof(VictoryMenu), "OnInteract", nameof(ResultInteract));
                Guard(typeof(VictoryMenu), "HideButton", nameof(HideResultButton));
                h.Patch(AccessTools.Method(typeof(VictoryMenu), "Update"),
                    postfix: new HarmonyMethod(typeof(Handoff), nameof(ResultState)));
                h.Patch(AccessTools.Method(typeof(VictoryMenu), "Start"),
                    postfix: new HarmonyMethod(typeof(Handoff), nameof(ResultStarted)));
                Guard(typeof(SteamMatchmaking), "SetLobbyType", nameof(Private));
                Guard(typeof(PauseManager), "StartGameSteam", nameof(CountdownStart));
                Guard(typeof(ClientInstance), "RpcLogic___ServerSetPlayerReady_2166136261", nameof(ServerReady));
                h.Patch(AccessTools.Method(typeof(ClientInstance), "RpcLogic___PlayerReadyUpdate_1140765316"),
                    postfix: new HarmonyMethod(typeof(Handoff), nameof(ReadyUpdate)));
                Guard(typeof(FishySteamworks.Server.ServerSocket), "OnRemoteConnectionState", nameof(ConnectionEnd));
                Guard(typeof(FishySteamworks.Client.ClientSocket), "OnLocalConnectionState", nameof(ConnectionEnd));
                Guard(typeof(ClientInstance), "RpcLogic___ServerSetPlayerReadyState_1140765316", nameof(ReadyState));
                Guard(typeof(SceneMotor), "ChangeNetworkScene", nameof(NextRound));
                h.Patch(AccessTools.Method(typeof(GameManager), "StartGame"),
                    postfix: new HarmonyMethod(typeof(Handoff), nameof(RestoreAfterReset)));
                Guard(typeof(GameManager), "StartCompetitiveMatchTracking", nameof(Ordinary));
                foreach (string name in new[] { "CompleteAchievementGame", "IncreaseGamesPlayed",
                    "IncreaseGamesWon", "IncreaseGamesLost" })
                    Guard(typeof(global::Settings), name, nameof(Ordinary));
                Guard(typeof(SceneMotor), "RpcLogic___EnterScene_2943234052", nameof(Ordinary));
                Guard(typeof(SceneLoader), "LoadSceneFromMenu", nameof(Ordinary));
                Guard(typeof(SceneLoader), "LoadSceneInternal", nameof(Ordinary));
                h.Patch(AccessTools.Method(typeof(SpawnerManager), "TryBakeSyncForMap"),
                    transpiler: new HarmonyMethod(typeof(Handoff), nameof(PresetReads)));
                Trace("setup, start and swapper hooks registered");
            }

            // Guard the host controls, leaving the automatic private-roster checks intact.
            // Check the row's original lobby too, in case a click outlives the room.
            internal static bool AllowPlayerRemoval(ulong ___lobbyID) =>
                !Attempts.Contains(___lobbyID) && CanSwitch();

            private static void HideRemovalButtons(ulong ___lobbyID, GameObject ___kickbutton, GameObject ___banbutton)
            {
                if (AllowPlayerRemoval(___lobbyID)) return;
                if (___kickbutton != null) ___kickbutton.SetActive(false);
                if (___banbutton != null) ___banbutton.SetActive(false);
            }

            // These native paths can leave the current lobby before trying the new one.
            private static bool Free() => _handoff == null;
            internal static bool AllowedLobby(CSteamID __0) => Issuing || !Attempts.Contains(__0.m_SteamID);
            private static bool JoinById(CSteamID __0) => CanSwitch() && AllowedLobby(__0);
            private static bool JoinByText(TMPro.TMP_InputField __0) => CanSwitch() && !OldRoom(__0.text);
            private static bool GuardRichPresenceJoin(GameRichPresenceJoinRequested_t __0) => CanSwitch() && !OldRoom(__0.m_rgchConnect);
            private static bool OldRoom(string text) => Attempts.Count != 0 && ulong.TryParse(text, out ulong id) && Attempts.Contains(id);
            private static bool InviteCard(LobbyInviteInstance __instance) => CanSwitch() && !Attempts.Contains(__instance.lobbyID);
            private static bool JoinRequest(GameLobbyJoinRequested_t __0) => CanSwitch() && !Attempts.Contains(__0.m_steamIDLobby.m_SteamID);
            private static bool Private(CSteamID __0, ELobbyType __1) =>
                !Attempts.Contains(__0.m_SteamID) || __1 == ELobbyType.k_ELobbyTypePrivate;
            private static bool Stale(ulong id) =>
                (_handoff != null || _unresolved != 0 || Attempts.Contains(id)) && LobbyState.LobbyId != id;
            private static bool Kicked(LobbyKicked_t __0)
            {
                ulong id = __0.m_ulSteamIDLobby;
                if (_handoff?.Id == id) _handoff._failed = true;
                return !Stale(id);
            }
            private static bool ChatUpdate(LobbyChatUpdate_t __0)
            {
                if (Stale(__0.m_ulSteamIDLobby)) return false;
                var room = _setup ?? _handoff;
                if (room != null && __0.m_ulSteamIDLobby == room.Id &&
                    (__0.m_rgfChatMemberStateChange & (uint)EChatMemberStateChange.k_EChatMemberStateChangeEntered) != 0)
                {
                    try { room.RejectUnexpected(__0.m_ulSteamIDUserChanged); }
                    catch (Exception e) { TournamentPlugin.LogErrorOnce(e); }
                }
                if (room != null && room._prompted && !room._finished && __0.m_ulSteamIDLobby == room.Id &&
                    room.HasMember(__0.m_ulSteamIDUserChanged) && __0.m_ulSteamIDUserChanged != room._me &&
                    (__0.m_rgfChatMemberStateChange & (uint)(EChatMemberStateChange.k_EChatMemberStateChangeLeft |
                        EChatMemberStateChange.k_EChatMemberStateChangeDisconnected)) != 0 &&
                    room.Interrupt(room._menu, room.Duo ? "Player left. Checking 2v2 recovery." : "Opponent left. Check Ranked for recovery.", "peer")) return false;
                if (room != null && room.Duo && room._finished && room.Id == __0.m_ulSteamIDLobby &&
                    __0.m_ulSteamIDUserChanged != room._me && room.HasMember(__0.m_ulSteamIDUserChanged) &&
                    (__0.m_rgfChatMemberStateChange & (uint)EChatMemberStateChange.k_EChatMemberStateChangeLeft) != 0)
                    room.CheckSoloReturn();
                if (room == null || !room._finished || __0.m_ulSteamIDLobby != room.Id ||
                    __0.m_ulSteamIDUserChanged != room._peer) return true;
                // Close before the game's host-only LeaveMatch can return us to an empty lobby.
                try { return !room.CloseEmptyResult((__0.m_rgfChatMemberStateChange & (uint)EChatMemberStateChange.k_EChatMemberStateChangeLeft) != 0); }
                catch (Exception e) { TournamentPlugin.LogErrorOnce(e); return true; }
            }

            private static bool Invite(LobbyInvite_t __0) => Free() && !Attempts.Contains(__0.m_ulSteamIDLobby);

            // A missing ranked result must not lock the menu. Until it arrives, distinguish
            // ordinary requests by their own ID or handle, even if the global event came first.
            internal static void OrdinaryJoin(ulong id) => _ordinary = id;

            internal static void OrdinaryCreated(LobbyCreated_t result)
            {
                if (!Free() || result.m_eResult != EResult.k_EResultOK ||
                    (_unresolved == 0 && !Deferred.Contains(result.m_ulSteamIDLobby) && !Early.ContainsKey(result.m_ulSteamIDLobby))) return;
                ulong id = result.m_ulSteamIDLobby;
                if (SteamLobby.Instance == null || (SteamLobby.Instance.CurrentLobbyID != 0 && SteamLobby.Instance.CurrentLobbyID != id))
                {
                    Deferred.Remove(id);
                    Early.Remove(id);
                    return;
                }
                _ordinary = id;
                if (Deferred.Remove(_ordinary))
                    AccessTools.Method(typeof(SteamLobby), "OnLobbyCreated").Invoke(SteamLobby.Instance, new object[] { result });
                if (Early.Remove(_ordinary, out var entered))
                    AccessTools.Method(typeof(SteamLobby), "OnLobbyEntered").Invoke(SteamLobby.Instance, new object[] { entered });
            }

            private static bool Created(LobbyCreated_t __0)
            {
                ulong id = __0.m_ulSteamIDLobby;
                if (!Free()) return _handoff._dispatch && _handoff._host && _handoff.Id == id;
                if (Attempts.Contains(id)) return false;
                if (_unresolved == 0 || id == _ordinary || __0.m_eResult != EResult.k_EResultOK) return true;
                Deferred.Add(id);
                return false;
            }

            private static bool Entered(LobbyEnter_t __0)
            {
                ulong id = __0.m_ulSteamIDLobby;
                if (_handoff?._dispatch == true) return _handoff.Id == id;
                if (Attempts.Contains(id) && _handoff?.Id != id) return false;
                if (Free() && (_unresolved == 0 || id == _ordinary)) return true;
                if (Valid(id) && (_handoff == null || _handoff._host && _handoff._issued))
                    Early[id] = __0;
                return false;
            }

            private void OnCreated(LobbyCreated_t result, bool failed)
            {
                if (_returned) return;
                _returned = true;
                _unresolved--;
                ulong id = result.m_ulSteamIDLobby;
                if (failed || result.m_eResult != EResult.k_EResultOK || !Valid(id) || !RememberRoom(id))
                {
                    _failed = true;
                    return;
                }
                _created = result;
                _lobby = new CSteamID(id);
                Deferred.Remove(id);
                if (!Current)
                {
                    Early.Remove(id);
                    Leave();
                }
            }

            private void OnJoined(LobbyEnter_t result, bool failed)
            {
                if (_returned) return;
                _returned = true;
                if (failed || result.m_EChatRoomEnterResponse != 1 || result.m_ulSteamIDLobby != Id)
                {
                    Trace("Steam refused lobby entry, response " + result.m_EChatRoomEnterResponse);
                    _failed = true;
                }
                else _entered = result;
                if (this != _handoff) Leave();
            }

            private bool Request()
            {
                Issuing = true;
                try
                {
                    var call = _host ? SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypePrivate, Size) : SteamMatchmaking.JoinLobby(_lobby);
                    if (call == SteamAPICall_t.Invalid) return false;
                    _issued = true;
                    if (_host)
                    {
                        _unresolved++;
                        CallResult<LobbyCreated_t>.Create(OnCreated).Set(call);
                    }
                    else CallResult<LobbyEnter_t>.Create(OnJoined).Set(call);
                    return true;
                }
                catch (Exception e) { TournamentPlugin.WarnOnce("Ranked.LobbyRequest", e); return false; }
                finally { Issuing = false; }
            }

            // The native ban flag is advisory. Members() still rejects an unexpected roster.
            private void RejectUnexpected(ulong user)
            {
                if (Duo)
                {
                    if (_roster.Team(user) < 0)
                    {
                        _failed = true;
                        if (this == _setup) StopSetup("Unexpected player. Leave this lobby.");
                    }
                    return;
                }
                if (!_host || user == _me || user == _peer || !new CSteamID(user).IsValid() ||
                    new CSteamID(user).GetEAccountType() != EAccountType.k_EAccountTypeIndividual ||
                    Id == 0 || _me != LobbyState.Me || _menu == null || _menu != SteamLobby.Instance ||
                    _menu.CurrentLobbyID != Id || LobbyState.LobbyId != Id || !LobbyState.IsHost ||
                    FishNet.InstanceFinder.NetworkManager?.IsServer != true ||
                    SteamMatchmaking.GetLobbyOwner(_lobby).m_SteamID != _me ||
                    SteamMatchmaking.GetLobbyMemberLimit(_lobby) != 2 || Data(PairKey) != _pair ||
                    Data("HostAddress") != _me.ToString() || Data("z_heathenType") != "0" ||
                    SteamMatchmaking.GetNumLobbyMembers(_lobby) != 2) return;
                ulong a = SteamMatchmaking.GetLobbyMemberByIndex(_lobby, 0).m_SteamID;
                ulong b = SteamMatchmaking.GetLobbyMemberByIndex(_lobby, 1).m_SteamID;
                if (a == _me && b == user || b == _me && a == user)
                {
                    Trace("rejecting unexpected lobby member");
                    _menu.AddLobbyBan(user);
                }
            }

            private bool HasMember(ulong player) => Duo ? _roster.Team(player) >= 0 : player == _me || player == _peer;

            private bool DuoMembers()
            {
                int count = SteamMatchmaking.GetNumLobbyMembers(_lobby);
                if (count < 1 || count > DuoRoster.Size) return false;
                bool self = false, host = false;
                int seen = 0;
                for (int i = 0; i < count; i++)
                {
                    ulong id = SteamMatchmaking.GetLobbyMemberByIndex(_lobby, i).m_SteamID;
                    if (!_roster.AddMember(id, ref seen)) return false;
                    self |= id == _me;
                    host |= id == Host;
                }
                return self && host;
            }

            private bool Members()
            {
                if (Id == 0 || SteamMatchmaking.GetLobbyOwner(_lobby).m_SteamID != Host ||
                    SteamMatchmaking.GetLobbyMemberLimit(_lobby) != Size) return false;
                if (Duo) return DuoMembers();
                int n = SteamMatchmaking.GetNumLobbyMembers(_lobby);
                if (n < 1 || n > 2) return false;
                ulong first = SteamMatchmaking.GetLobbyMemberByIndex(_lobby, 0).m_SteamID;
                if (n == 1) return _host && first == _me;
                ulong second = SteamMatchmaking.GetLobbyMemberByIndex(_lobby, 1).m_SteamID;
                return first == _me && second == _peer || second == _me && first == _peer;
            }

            private string Data(string key) => SteamMatchmaking.GetLobbyData(_lobby, key);
            private string Version => _menu.lobbyManager.createArguments.metadata[0].value;

            private bool Verified() => !string.IsNullOrEmpty(Version) && Members() && Data(PairKey) == _pair && Data("HostAddress") == HostAddress &&
                Data("version") == Version && Data("z_heathenType") == "0" &&
                LobbyState.RankedMember(_lobby, new CSteamID(Host));

            private bool Enter()
            {
                if (!Current || !Members() || _menu.startAutomatically || _menu.inSteamLobby ||
                    _menu.CurrentLobbyID != 0 || RankedLobby.Blocked(Id) != null) return false;
                if (_host)
                {
                    // Use the game's version and native callbacks, without LobbyManager.Create's automatic leave.
                    LobbyData data = _lobby;
                    if (!data.SetType(ELobbyType.k_ELobbyTypePrivate) || string.IsNullOrEmpty(Version) ||
                        !SteamMatchmaking.SetLobbyData(_lobby, "version", Version) ||
                        !SteamMatchmaking.SetLobbyData(_lobby, PairKey, _pair)) return false;
                    _menu.lobbyManager.Lobby = data;
                }
                else if (!Verified()) return false;

                if (Panel.IsOpen) Panel.Toggle();
                _dispatch = true;
                try
                {
                    if (_host)
                    {
                        var type = _menu.LobbyTypeDropdownBeforeLobby;
                        var size = _menu.MaxPlayersDropdown;
                        int oldType = type.value, oldSize = size.value;
                        int slots = _menu.lobbyManager.createArguments.slots;
                        try
                        {
                            type.SetValueWithoutNotify(2);
                            // The native dropdown starts at two players (index zero).
                            int slotIndex = Size - 2;
                            size.SetValueWithoutNotify(slotIndex);
                            if (type.value != 2 || size.value != slotIndex) return false;
                            _started = true;
                            AccessTools.Method(typeof(SteamLobby), "OnLobbyCreated").Invoke(_menu, new object[] { _created });
                        }
                        finally
                        {
                            type.SetValueWithoutNotify(oldType);
                            size.SetValueWithoutNotify(oldSize);
                            _menu.lobbyManager.createArguments.slots = slots;
                        }
                        if (!Current || !LobbyState.IsHost || _menu.lobbyType != ELobbyType.k_ELobbyTypePrivate ||
                            _menu.maxPlayers != Size || Data("HostAddress") != _me.ToString()) return false;
                    }
                    if (!Current || !Members() || _entered.m_ulSteamIDLobby != Id) return false;
                    _started = true;
                    AccessTools.Method(typeof(SteamLobby), "OnLobbyEntered").Invoke(_menu, new object[] { _entered });
                    return Current && LobbyState.LobbyId == Id;
                }
                finally { _dispatch = false; }
            }

            private bool Connected() => Current && LobbyState.LobbyId == Id && Members() &&
                ClientInstance.playerInstances.Values.All(p => p == null || p.PlayerSteamID == 0 || HasMember(p.PlayerSteamID)) &&
                (!_host || _menu.lobbyType == ELobbyType.k_ELobbyTypePrivate && _menu.maxPlayers == Size);

            private bool Ready()
            {
                var manager = FishNet.InstanceFinder.NetworkManager;
                var players = ClientInstance.playerInstances.Values;
                if (manager == null || !manager.IsClient || manager.IsServer != _host || players.Count != Size) return false;
                if (!_complete && !LobbySlots.Complete(_menu, Size)) return false;
                if (Duo)
                {
                    if (SteamMatchmaking.GetNumLobbyMembers(_lobby) != Size || !LobbyState.RankedLobbyVerified() || !Verified()) return false;
                    int seen = 0;
                    foreach (var player in players)
                    {
                        if (player == null || !_roster.AddMember(player.PlayerSteamID, ref seen)) return false;
                        var id = new CSteamID(player.PlayerSteamID);
                        if (SteamMatchmaking.GetLobbyMemberData(_lobby, id, PairKey) != _pair ||
                            SteamMatchmaking.GetLobbyMemberData(_lobby, id, BuildKey) != RoomBuild) return false;
                    }
                    return true;
                }
                bool mine = false, peer = false;
                foreach (var player in players)
                {
                    if (player == null) return false;
                    ulong id = player.PlayerSteamID;
                    if (id == _me) mine = true;
                    else if (id == _peer) peer = true;
                }
                return mine && peer &&
                    SteamMatchmaking.GetNumLobbyMembers(_lobby) == 2 && LobbyState.RankedLobbyVerified() && Verified() &&
                    SteamMatchmaking.GetLobbyMemberData(_lobby, new CSteamID(_peer), PairKey) == _pair && PeerBuild == RoomBuild;
            }

            private void Leave()
            {
                if (!_issued || Id == 0 || !Attempts.Contains(Id) || LobbyState.Me != _me) return;
                Early.Remove(Id);
                if (_started && _menu != null && _menu == SteamLobby.Instance && _menu.CurrentLobbyID == Id &&
                    _menu.lobbyManager.Lobby == Id && PauseManager.Instance != null && PauseManager.Instance.inMainMenu)
                    _menu.LeaveLobby();
                else if (LobbyState.LobbyId != Id && _handoff?.Id != Id)
                {
                    LobbyData data = _lobby;
                    if (data.IsAMember(new CSteamID(_me))) data.Leave();
                }
            }

            internal IEnumerator Run()
            {
                var pause = new WaitForSecondsRealtime(0.1f);
                try
                {
                    Trace(_link != null ? "private recovery requested" : _host ? "confirmed host" : "confirmed guest");
                    if (!Current || RankedLobby.Blocked() != null) yield break;
                    PrepareModPrints();
                    if (_duoRecovery) TournamentPlugin.I.StartCoroutine(WatchReplacement());
                    if (_link != null)
                    {
                        if (_reporting) yield return CheckRecovery("return");
                        if (!Current) yield break;
                        yield return WaitForPeer();
                        if (!Current || !_peerConfirmed) yield break;
                        Trace("original opponent confirmed private recovery");
                    }
                    else if (_expires < _reservedUntil)
                    {
                        yield return SignIn();
                        if (!Current || _expires < _reservedUntil) yield break;
                    }
                    if (_host)
                    {
                        _progress = "Creating a private lobby...";
                        if (Id != 0 || RankedLobby.Blocked() != null || _menu.startAutomatically) yield break;
                    }
                    else
                    {
                        _progress = "Waiting for the host's private lobby...";
                        while (_link == null && Current && RankedLobby.Blocked() == null && Id == 0)
                        {
                            yield return Send(QueueRoute, "GET");
                            if (_reply == null ? !_retryable : !Matches()) yield break;
                            double poll = Now + 2;
                            while (Current && Now < poll && Id == 0) yield return pause;
                        }
                        if (!Current || RankedLobby.Blocked() != null || Id == 0 || !RememberRoom(Id)) yield break;
                        _progress = "Joining the private lobby...";
                    }

                    if (!Request()) yield break;
                    while (Current && (Id == 0 || (_host ? !Early.ContainsKey(Id) : !_returned))) yield return pause;
                    if (!Current) yield break;
                    if (_host) Early.Remove(Id, out _entered);
                    if (_entered.m_EChatRoomEnterResponse != 1 || _entered.m_ulSteamIDLobby != Id)
                    {
                        Trace("Steam lobby entry response " + _entered.m_EChatRoomEnterResponse);
                        yield break;
                    }
                    double until = Now + 3;
                    while (Current && Now < until && !(_host ? Members() : Verified())) yield return pause;
                    if (!Enter()) yield break;
                    if (Duo) _lastVoiceLobby = Id;
                    SteamMatchmaking.SetLobbyMemberData(_lobby, BuildKey, RoomBuild);
                    SteamMatchmaking.SetLobbyMemberData(_lobby, PairKey, _pair);
                    Trace("private lobby entered, checking players and builds");
                    Popup.Say("Ranked " + MatchMode, "Checking players. Wait before clicking Ready.", topClose: true);
                    if (_host)
                    {
                        while (Connected() && (!Verified() || FishNet.InstanceFinder.NetworkManager?.IsServer != true ||
                            FishNet.InstanceFinder.NetworkManager?.IsClient != true)) yield return pause;
                        if (!Connected() || SteamMatchmaking.GetNumLobbyMembers(_lobby) != 1) yield break;
                        if (_link != null) _sendAt = 0;
                        else
                        {
                            var body = new JObject { ["search"] = _search, ["pair"] = _pair, ["lobby"] = Id.ToString() };
                            if (_canReport && _mode == TestMode.Standard) body["report"] = ReportProtocol;
                            yield return Send(QueueRoute, "PUT", body);
                            if (_retryable && Connected()) yield return Send(QueueRoute, "PUT", body);
                            // The matched guest can arrive before the publish response reaches the host.
                            if (!Connected() || !Matches() || !Verified()) yield break;
                        }
                        _progress = "Waiting for players...";
                    }
                    else _progress = "Checking the private lobby...";

                    if (Duo)
                    {
                        if (_duoRecovery) TournamentPlugin.I.StartCoroutine(DuoSignal(_duoParent, "arrived", lobby:Id));
                        while (Connected() && (!Ready() || ScoreManager.Instance == null || GameManager.Instance == null))
                            yield return pause;
                        if (!Connected() || !Ready() || (_host && !SteamMatchmaking.SetLobbyJoinable(_lobby, false))) yield break;
                        yield return ConfirmTeams();
                        if (!_verifiedTeams || !ObservedTeams()) yield break;
                    }
                    while (!Duo && Connected() && !Ready())
                    {
                        if (_host && _link != null && SteamMatchmaking.GetNumLobbyMembers(_lobby) == 1)
                        {
                            ReceivePeer();
                            Signal(Id);
                        }
                        string peer = PeerBuild;
                        if (!string.IsNullOrEmpty(peer) && peer != RoomBuild) { Trace("peer build differs"); yield break; }
                        yield return pause;
                    }
                    if (!Connected() || !Ready()) yield break;
                    if (_host && _link != null && !SteamMatchmaking.SetLobbyJoinable(_lobby, false)) yield break;
                    if (_link != null && _reporting)
                    {
                        yield return CheckRecovery("resume");
                        if (!Connected() || !Ready()) yield break;
                        if (!BeginRecoveredSetup(Now)) yield break;
                        Trace("recovery confirmed by both players, checking lobby rules");
                    }
                    _originalTransport = LobbyState.FishySteamworks(_menu);
                    _complete = true;
                    _setup = this;
                    if (Duo)
                    {
                        OpenTeamChat();
                        OpenTeamVoice();
                    }
                    Trace("all players and builds verified");
                    _progress = "Checking the " + MatchMode + " pool and rules.";
                }
                finally
                {
                    if (_handoff == this) _handoff = null;
                    if (!_complete)
                    {
                        Trace("handoff stopped before setup");
                        _progress = "Lobby unavailable. Check builds and wait for expiry.";
                        if (_link != null)
                        {
                            _reservedUntil = 0;
                            _progress = _status = "Private recovery ended. No search started.";
                        }
                        try { if (Duo) RestoreSettings(); }
                        finally { Leave(); }
                    }
                    Ranked.RefreshPanel();
                    if (_menu != null && _menu == SteamLobby.Instance && _account == LobbyState.Me &&
                        (_menu.CurrentLobbyID == 0 || _menu.CurrentLobbyID == Id))
                        Popup.Say("Ranked", Reserved || _link != null ? _progress : "Reservation ended.", topClose: true);
                }
            }
        }
    }
}
