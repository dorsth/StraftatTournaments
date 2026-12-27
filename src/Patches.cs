// Straftat Tournaments - a STRAFTAT mod (BepInEx 5). Dorsth was here.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using FishNet;
using FishNet.Object;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace StraftatTournaments
{
    /// <summary>
    /// Spectators and bans in the game itself. The host's game decides the match: a spectator never gets a player
    /// spawned, doesn't count as a team that's alive or playing, and doesn't change the spawn points. Everyone's game
    /// with the mod keeps the room for spectators on top of the team slots, shows them apart, and leaves them out of
    /// the round's screens. A spectator gets the mod's spectator camera (Spectate.cs). With bans done, a match the
    /// host starts plays the maps that are left.
    /// </summary>
    internal static class Patches
    {
        private static readonly AccessTools.FieldRef<PlayerManager, ClientInstance> Client =
            AccessTools.FieldRefAccess<PlayerManager, ClientInstance>("ClientScript");
        private static readonly AccessTools.FieldRef<PlayerManager, SpawnPoint[]> Current = AccessTools.FieldRefAccess<PlayerManager, SpawnPoint[]>("CurrentSpawnPoints");
        private static readonly AccessTools.FieldRef<PlayerManager, SpawnPoint[]> Spawns1v1 = AccessTools.FieldRefAccess<PlayerManager, SpawnPoint[]>("SpawnPoint1v1");
        private static readonly AccessTools.FieldRef<PlayerManager, SpawnPoint[]> Spawns4v4 = AccessTools.FieldRefAccess<PlayerManager, SpawnPoint[]>("SpawnPoint4v4");
        private static MethodInfo _spawnAt;


        internal static bool LeaderboardsBlocked { get; private set; }

        internal static void BlockLeaderboardUploads(Harmony h)
        {
            LeaderboardsBlocked = false;
            var prefix = AccessTools.Method(typeof(Patches), nameof(SkipLeaderboardUpload));
            void Block(Type type, string name)
            {
                var upload = AccessTools.Method(type, name) ?? throw new MissingMethodException(type.FullName, name);
                h.Patch(upload, new HarmonyMethod(prefix));
                if (Harmony.GetPatchInfo(upload)?.Prefixes.Any(p => p.owner == h.Id && p.PatchMethod == prefix) != true)
                    throw new InvalidOperationException("Could not verify " + type.FullName + "." + name);
            }

            Block(typeof(Steamworks.SteamUserStats), nameof(Steamworks.SteamUserStats.UploadLeaderboardScore));
            // Heathen would wait for a callback that a blocked upload can never deliver.
            Block(typeof(HeathenEngineering.SteamworksIntegration.API.Leaderboards.Client), "UploadScore");
            LeaderboardsBlocked = true;
        }

        private static bool SkipLeaderboardUpload()
        {
            return !RankedClient.Handoff.SuppressSteamScore;
        }

        internal static void Apply(Harmony h)
        {
            var t = typeof(Patches);
            _spawnAt = AccessTools.Method(typeof(PlayerManager), "SpawnPlayer", new[] { typeof(int), typeof(int), typeof(Vector3), typeof(Quaternion) });
            h.Patch(_spawnAt, new HarmonyMethod(t, nameof(SpawnPrefix)));
            h.Patch(AccessTools.Method(typeof(PlayerManager), "SpawnPlayer", new[] { typeof(int), typeof(int) }), new HarmonyMethod(t, nameof(SpawnPointPrefix)));
            h.Patch(AccessTools.Method(typeof(PlayerManager), "SetActiveSpawnPoints"), new HarmonyMethod(t, nameof(SpawnSetPrefix)));
            h.Patch(AccessTools.Method(typeof(GameManager), "GetAliveTeams"), new HarmonyMethod(t, nameof(AlivePrefix)));
            // escape closes the panel: that press doesn't also open the game's menu (in a map) or its menu panel (home)
            h.Patch(AccessTools.Method(typeof(PauseManager), "Menu"), new HarmonyMethod(t, nameof(EscapePrefix)));
            // while the panel is open the game waits, the mouse is free and stays a cursor,
            // your view doesn't turn under it, and the pause script doesn't take the mouse back every frame
            h.Patch(AccessTools.Method(typeof(PauseManager), "Update"), new HarmonyMethod(t, nameof(PausePrefix)));
            h.Patch(AccessTools.Method(typeof(WindowPositionTween), "Update"), new HarmonyMethod(t, nameof(EscapePrefix)),
                new HarmonyMethod(typeof(RankedPreview), nameof(RankedPreview.ObserveHomePanel)));
            // spectators are on no team, on everyone's game (each works the take's winner out on its own)
            h.Patch(AccessTools.Method(typeof(ScoreManager), "GetPlayerIdsForTeam"), null, new HarmonyMethod(t, nameof(TeamPostfix)));
            // they never hold up a start, the ban phase or a rematch
            h.Patch(AccessTools.Method(typeof(LobbyController), "UpdatePlayerList"), null, new HarmonyMethod(t, nameof(ReadyPostfix)));
            h.Patch(AccessTools.Method(typeof(LobbyController), "ReadyPlayer"), new HarmonyMethod(t, nameof(UnreadyPrefix)));
            h.Patch(AccessTools.Method(typeof(VictoryMenu), "Start"), null, new HarmonyMethod(t, nameof(RematchPostfix)));
            // they see the take's countdown, and their own colored outlines
            h.Patch(AccessTools.Method(typeof(GameManager), "RpcLogic___SetStartTime_431000436"), null, new HarmonyMethod(t, nameof(StartTimePostfix)));
            h.Patch(AccessTools.Method(typeof(PlayerSetup), "RpcLogic___ChangeDress_1876325648"), null, new HarmonyMethod(t, nameof(DressPostfix)));
            h.Patch(AccessTools.Method(typeof(GameManager), "GetConnectedTeams"), null, new HarmonyMethod(t, nameof(ConnectedPostfix)));
            h.Patch(AccessTools.Method(typeof(SceneMotor), "ServerStartGameScene"), new HarmonyMethod(t, nameof(StartPrefix)), transpiler: new HarmonyMethod(t, nameof(TeamCheckTranspiler)));
            h.Patch(AccessTools.Method(typeof(SceneMotor), "ServerRestartGameScene"), new HarmonyMethod(t, nameof(RestartPrefix)));
            h.Patch(AccessTools.Method(typeof(KillCam), "Update"), new HarmonyMethod(t, nameof(KillCamPrefix)));

            // room for spectators on top of the team slots
            _addNew = AccessTools.Method(typeof(ClientInstance), "AddNewPlayer");
            _tell = AccessTools.Method(typeof(ClientInstance), "UpdateOnClients", new[] { typeof(int) });
            _runIn = AccessTools.Method(typeof(ClientInstance), "RunIntoLobby");
            _initiate = AccessTools.Method(typeof(ClientInstance), "InitiateClient");
            var slots = typeof(LobbySlots);
            h.Patch(AccessTools.Method(typeof(ClientInstance), "OnDisable"),
                prefix: new HarmonyMethod(slots, nameof(LobbySlots.Release)),
                transpiler: new HarmonyMethod(slots, nameof(LobbySlots.Disable)));
            h.Patch(AccessTools.Method(typeof(ClientInstance), "SetSyncValues"), new HarmonyMethod(t, nameof(JoinPrefix)),
                transpiler: new HarmonyMethod(slots, nameof(LobbySlots.Assign)));
            h.Patch(AccessTools.Method(typeof(ClientInstance), "RpcLogic___AddNewPlayer_2166193949"),
                prefix: new HarmonyMethod(slots, nameof(LobbySlots.Register)));
            h.Patch(AccessTools.Method(typeof(SteamLobby), "KickSelf"), new HarmonyMethod(t, nameof(KickSelfPrefix)));

            // the round's screens and the score: as if the spectators weren't there
            h.Patch(AccessTools.Method(typeof(RoundManager), "NextRoundCall"), prefix: new HarmonyMethod(t, nameof(EndRoundPrefix)), finalizer: new HarmonyMethod(t, nameof(Unhide)));
            _roundScreen = AccessTools.Method(typeof(RoundManager), "InterfaceSetup");
            if (_roundScreen != null) h.Patch(AccessTools.EnumeratorMoveNext(_roundScreen), prefix: new HarmonyMethod(t, nameof(StepPrefix)), finalizer: new HarmonyMethod(t, nameof(StepEnd)));
            h.Patch(AccessTools.Method(typeof(ScoreManager), "GetTeamId"), new HarmonyMethod(t, nameof(TeamIdPrefix)));
            h.Patch(AccessTools.Method(typeof(VictoryMenuUI), "Start"), prefix: new HarmonyMethod(t, nameof(HidePrefix)), postfix: new HarmonyMethod(t, nameof(VictoryPostfix)), finalizer: new HarmonyMethod(t, nameof(Unhide)));
            h.Patch(AccessTools.Method(typeof(MatchPoitnsHUD), "UpdateVisuals", new[] { typeof(int), typeof(Dictionary<int, int>) }), new HarmonyMethod(t, nameof(PointsPrefix)));

            // the lobby screen: team slots for players, the spectators apart
            h.Patch(AccessTools.Method(typeof(PlayerListItem), "Update"), prefix: new HarmonyMethod(t, nameof(ItemPrefix)), postfix: new HarmonyMethod(t, nameof(ItemPostfix)), finalizer: new HarmonyMethod(t, nameof(ItemFinalizer)));
            foreach (string rpc in new[] { "RpcLogic___RunIntoLobby_3316948804", "RpcLogic___MenuAnimationObservers_1692629761", "RpcLogic___DressAboubiObservers_2497120398" })
            {
                var m = AccessTools.Method(typeof(ClientInstance), rpc);
                if (m != null) h.Patch(m, new HarmonyMethod(t, nameof(PreviewPrefix)));
                else TournamentPlugin.Log.LogWarning("Straftat Tournaments: no " + rpc + " in this game version");
            }

            h.Patch(AccessTools.Method(typeof(SteamLobby), "Awake"), postfix: new HarmonyMethod(typeof(Ranked), nameof(Ranked.AddButton)));
            RankedLobby.Apply(h);
            h.Patch(AccessTools.Method(typeof(WeaponRemapper), "OnEnable"),
                postfix: new HarmonyMethod(typeof(RankedPreview), nameof(RankedPreview.ObserveSwapper)));
        }

        private static bool HostWithSpectators => LobbyState.Spectators.Count > 0 && InstanceFinder.IsServer;

        // a spectator's player is never made
        private static bool SpawnPrefix(PlayerManager __instance)
        {
            try
            {
                if (!HostWithSpectators) return true;
                var c = Client(__instance);
                return c == null || !LobbyState.IsSpectator(c.PlayerSteamID);
            }
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); return true; }
        }

        // the 1v1 or 2v2 spawn points go by the players, not by everyone in the lobby
        private static bool SpawnSetPrefix(PlayerManager __instance)
        {
            try
            {
                if (LobbyState.Spectators.Count == 0) return true;
                var c = Client(__instance);
                if (c == null || c.nonSteamworksTransport) return true;
                var big = Spawns4v4(__instance);
                Current(__instance) = LobbyState.Playing() > 2 && big != null && big.Length != 0 ? big : Spawns1v1(__instance);
                return false;
            }
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); return true; }
        }

        // the game's spawn pick, with the spectators left out (it counts places by player id and lobby size)
        private static bool SpawnPointPrefix(PlayerManager __instance, int suitIndex, int cigIndex)
        {
            try
            {
                if (!HostWithSpectators) return true;
                var c = Client(__instance);
                if (c == null) return true;
                if (LobbyState.IsSpectator(c.PlayerSteamID)) return false;
                __instance.SetActiveSpawnPoints();
                var points = Current(__instance);
                if (points == null || points.Length == 0) return true;
                var sm = ScoreManager.Instance;
                int take = sm.sync___get_value_TakeIndex();
                var players = ClientInstance.playerInstances.Values.Where(p => p != null && !LobbyState.IsSpectator(p.PlayerSteamID))
                    .OrderBy(p => p.PlayerId).ToList();
                int place = Math.Max(0, players.FindIndex(p => p.PlayerId == c.PlayerId));
                int at;
                if (players.Count <= 2) at = take + (place == 0 ? 0 : 1);
                else
                {
                    var teams = players.GroupBy(p => sm.GetTeamId(p.PlayerId)).OrderBy(g => g.Key).ToList();
                    if (players.Count == 4 && teams.Count == 2 && teams.All(g => g.Count() == 2))
                    {
                        int team = teams.FindIndex(g => g.Key == sm.GetTeamId(c.PlayerId));
                        var mates = sm.GetPlayerIdsForTeam(teams[team].Key).Where(id => players.Any(p => p.PlayerId == id)).ToList();
                        at = take + team + Math.Max(0, mates.IndexOf(c.PlayerId)) * 2;
                    }
                    else at = take + place;
                }
                var sp = points[((at % points.Length) + points.Length) % points.Length];
                _spawnAt.Invoke(__instance, new object[] { suitIndex, cigIndex, sp.transform.position, Quaternion.Euler(0f, sp.transform.eulerAngles.y, 0f) });
                return false;
            }
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); return true; }
        }

        private static readonly List<int> _spectatorIds = new List<int>();

        private static List<int> SpectatorIds()
        {
            _spectatorIds.Clear();
            foreach (var c in ClientInstance.playerInstances.Values)
                if (c != null && LobbyState.IsSpectator(c.PlayerSteamID)) _spectatorIds.Add(c.PlayerId);
            return _spectatorIds;
        }

        // the round ends when one team is left: spectators aren't a team that's alive (on everyone's game: each works
        // the take's winner out on its own, so they all have to leave the spectators out the same way)
        private static void AlivePrefix(GameManager __instance)
        {
            try
            {
                if (LobbyState.Spectators.Count == 0) return;
                foreach (int id in SpectatorIds()) __instance.alivePlayers.Remove(id);
            }
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); }
        }

        // nor a team that's playing (spawn points and the 2v2 check go by these)
        private static void ConnectedPostfix(ref int[] __result)
        {
            try
            {
                if (LobbyState.Spectators.Count == 0) return;
                var sm = ScoreManager.Instance;
                var teams = new List<int>();
                foreach (var c in ClientInstance.playerInstances.Values)
                {
                    if (c == null || LobbyState.IsSpectator(c.PlayerSteamID)) continue;
                    int team = sm.GetTeamId(c.PlayerId);
                    if (!teams.Contains(team)) teams.Add(team);
                }
                __result = teams.ToArray();
            }
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); }
        }

        private static bool StartPrefix(SceneMotor __instance)
        {
            if (RankedClient.Handoff.InRanked) return RankedClient.Handoff.Start(__instance);
            try { LobbyState.NewMatch(restart: false); LobbyState.ApplyBans(__instance); }
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); }
            return true;
        }

        // a rematch: a new match id, played the way the last match was (from the panel or not)
        private static bool RestartPrefix(SceneMotor __instance)
        {
            if (RankedClient.Handoff.InRanked) return RankedClient.Handoff.AllowRestart(__instance);
            try { LobbyState.NewMatch(restart: true); LobbyState.ApplyBans(__instance); }
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); }
            return true;
        }

        // The game's "All Players are in the same Team !" check only looks at player ids 0 to 3, and takes id 0's team
        // as the one to compare with. Someone who joined as a spectator keeps an id after those (4 and up) when they move
        // to a team, so the game didn't see them, and a host who spectates is id 0. The check is given the right answer:
        // whether the players, spectators left out, are on more than one team.
        private static IEnumerable<CodeInstruction> TeamCheckTranspiler(IEnumerable<CodeInstruction> code)
        {
            var list = code.ToList();
            var maps = AccessTools.Field(typeof(SceneMotor), "PlayListMaps");
            for (int i = 1; i < list.Count; i++)
            {
                if (!list[i].LoadsField(maps) || !(list[i - 1].opcode == System.Reflection.Emit.OpCodes.Ldsfld)) continue;
                // just before the map count is read: canStartTeams (local 0) = TeamsDiffer(canStartTeams)
                var first = new CodeInstruction(System.Reflection.Emit.OpCodes.Ldloc_0);
                first.labels.AddRange(list[i - 1].labels); list[i - 1].labels.Clear();
                list.InsertRange(i - 1, new[]
                {
                    first,
                    new CodeInstruction(System.Reflection.Emit.OpCodes.Call, AccessTools.Method(typeof(Patches), nameof(TeamsDiffer))),
                    new CodeInstruction(System.Reflection.Emit.OpCodes.Stloc_0),
                });
                return list;
            }
            TournamentPlugin.Log.LogWarning("Straftat Tournaments: the game's team check has changed, left as it is");
            return list;
        }

        private static bool TeamsDiffer(bool game)
        {
            try
            {
                var players = ClientInstance.playerInstances.Values.Where(c => c != null && !LobbyState.IsSpectator(c.PlayerSteamID)).ToList();
                // nothing the game's own check gets wrong: no spectators and nobody past id 3
                if (LobbyState.Spectators.Count == 0 && players.All(c => c.PlayerId < 4)) return game;
                var sm = ScoreManager.Instance;
                return sm != null && players.Select(c => sm.GetTeamId(c.PlayerId)).Distinct().Count() > 1;
            }
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); return game; }
        }

        // a spectator gets the mod's spectator camera instead of the game's mid match one
        private static bool KillCamPrefix(KillCam __instance)
        {
            try
            {
                var pm = PauseManager.Instance;
                if (!Spectating() || pm == null || pm.inMainMenu) return true;
                Spectate.Update(__instance);
                return false;
            }
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); return true; }
        }

        internal static bool Spectating() => LobbyState.Spectators.Count > 0 && LobbyState.IsSpectator(LobbyState.Me);

        /// <summary>Turns a camera by this frame's mouse movement at your in-game sensitivity (TrueSens' too).</summary>
        internal static void Look(Transform tr)
        {
            var pm = PauseManager.Instance;
            if (pm != null && pm.gamepad) return;
            var mouse = UnityEngine.InputSystem.Mouse.current;
            if (mouse == null) return;
            Vector2 d = mouse.delta.ReadValue();
            if (d == Vector2.zero) return;
            var s = Settings.Instance;
            Sens(out float sx, out float sy);
            float k = 0.1f;
            float yaw = d.x * sx * k * (s != null && s.invertMouseX ? -1f : 1f);
            float pitch = d.y * sy * k * (s != null && s.invertMouseY ? -1f : 1f);
            Vector3 e = tr.eulerAngles;
            float x = e.x > 180f ? e.x - 360f : e.x;
            tr.rotation = Quaternion.Euler(Mathf.Clamp(x - pitch, -89f, 89f), e.y + yaw, 0f);
        }

        private static bool _trueSensLooked;
        private static MethodInfo _trueSensHip;
        private static ConfigEntry<bool> _trueSensOn;

        private static void Sens(out float x, out float y)
        {
            if (!_trueSensLooked)
            {
                _trueSensLooked = true;
                foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var type = a.GetType("TrueSens.Plugin", false);
                    if (type == null) continue;
                    _trueSensHip = AccessTools.Method(type, "HipSens");
                    _trueSensOn = AccessTools.Field(type, "On")?.GetValue(null) as ConfigEntry<bool>;
                    break;
                }
            }
            if (_trueSensHip != null && _trueSensOn != null && _trueSensOn.Value)
            {
                x = y = (float)_trueSensHip.Invoke(null, null);
                return;
            }
            var s = Settings.Instance;
            if (s == null) { x = y = 2f; return; }
            x = s.toggleTwoAxis ? s.horizontalSensitivity : s.mouseSensitivity;
            y = s.toggleTwoAxis ? s.verticalSensitivity : s.mouseSensitivity;
        }

        // ---------------------------------------------------------- spectator slots

        private static MethodInfo _addNew, _tell, _runIn, _initiate;

        // The host lets someone in: the game's own steps, with room for the spectator slots. Someone who joins when
        // the team slots are taken spectates, and gets a player id after the 4 team places, so the game's 4 player
        // screens (end of round, scores) keep showing the players.
        private static bool JoinPrefix(ClientInstance __instance, NetworkObject newPlayer)
        {
            bool dispatched = false;
            try
            {
                var sl = SteamLobby.Instance;
                if (sl != null && !LobbySlots.Begin(sl, __instance)) return false;
                int extra = LobbyState.SpectatorSlots;
                if (extra <= 0 || sl == null || newPlayer == null || _addNew == null || _tell == null || _runIn == null || _initiate == null) return true;
                var owner = newPlayer.Owner;
                if (!ulong.TryParse(owner.GetAddress(), out ulong steam)) return true;
                var all = ClientInstance.playerInstances.Values.Where(c => c != null).ToList();
                int playing = all.Count(c => !LobbyState.IsSpectator(c.PlayerSteamID));
                int watching = all.Count - playing;
                LobbySlots.CountPending(ref playing, ref watching);
                bool spectator = LobbyState.IsSpectator(steam) || playing >= sl.maxPlayers;
                if (spectator && watching >= extra)
                {
                    GameManager.Instance.CmdKickPlayer(owner, "Lobby is full");
                    return false;
                }
                // a spectator seat needs the mod: without it their game doesn't know the seat and breaks the lobby. Their
                // lobby data is in by now (the mod writes it the moment they enter the lobby, before the game connects)
                if (spectator && LobbyState.ModOf(steam) == "")
                {
                    LobbyState.TurnAway(owner, steam);
                    return false;
                }
                if (spectator) LobbyState.MarkSpectator(steam);
                int id = LobbySlots.TournamentSlot(__instance, spectator);
                dispatched = true;
                _addNew.Invoke(__instance, new object[] { owner, newPlayer, id, steam });
                _tell.Invoke(__instance, new object[] { sl.maxPlayers });
                _runIn.Invoke(__instance, new object[] { id });
                _initiate.Invoke(__instance, new object[] { owner, id });
                return false;
            }
            // A later setup step can fail after the observer message has already gone out.
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); return !dispatched; }
        }

        // the game leaves a lobby that has more people than team slots: not while you're in a spectator slot
        private static bool KickSelfPrefix(SteamLobby __instance)
        {
            try
            {
                int extra = LobbyState.SpectatorSlots;
                if (extra <= 0) return true;
                var me = LobbyController.Instance != null ? LobbyController.Instance.LocalPlayerController : null;
                int at = me != null ? __instance.players.FindIndex(p => p != null && p.GetComponent<ClientInstance>() == me) : -1;
                return at < 0 || at >= __instance.maxPlayers + extra;
            }
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); return true; }
        }

        // the game puts each row by player id: with spectators the mod puts it instead (team slot, or hidden for a spectator)
        private static void ItemPrefix(PlayerListItem __instance, out int __state)
        {
            __state = __instance.PlayerIdNumber;
            if (Lobby.Takes(__state)) __instance.PlayerIdNumber = 0;
        }

        private static void ItemPostfix(PlayerListItem __instance, int __state)
        {
            try
            {
                if (Lobby.Active) Lobby.Place(__instance, __state);
                else Lobby.Leave(__instance);
            }
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); }
        }

        private static void ItemFinalizer(PlayerListItem __instance, int __state)
        {
            __instance.PlayerIdNumber = __state;
        }

        // the game has 3D previews for 4 players: more for the ones in spectator slots
        private static bool PreviewPrefix(int id)
        {
            try { return Lobby.HasPreview(id); }
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); return true; }
        }
    
        // ---------------------------------------------------------- the panel: escape and pause

        private static bool EscapePrefix() { return !Panel.IsOpen && !Panel.SwallowEscape; }

        private static bool PausePrefix(PauseManager __instance)
        {
            if (!Panel.IsOpen) return true;
            __instance.pause = true;
            if (Cursor.lockState != CursorLockMode.None) Cursor.lockState = CursorLockMode.None;
            if (!Cursor.visible) Cursor.visible = true;
            return false;
        }

        private static bool IsSpectatorId(int playerId)
        {
            return ClientInstance.playerInstances.TryGetValue(playerId, out var c) && c != null && LobbyState.IsSpectator(c.PlayerSteamID);
        }

        // a team's players without the spectators (a copy: the game's own list stays as it is)
        private static void TeamPostfix(ref List<int> __result)
        {
            try
            {
                if (LobbyState.Spectators.Count == 0 || __result == null) return;
                bool any = false;
                foreach (int id in __result) if (IsSpectatorId(id)) { any = true; break; }
                if (!any) return;
                var players = new List<int>(__result.Count);
                foreach (int id in __result) if (!IsSpectatorId(id)) players.Add(id);
                __result = players;
            }
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); }
        }

        private static readonly System.Reflection.FieldInfo StartButton = AccessTools.Field(typeof(LobbyController), "StartGameButton");

        // the host can start once every player is ready: the spectators aren't counted
        private static void ReadyPostfix(LobbyController __instance)
        {
            try
            {
                if (LobbyState.Spectators.Count == 0 || !InstanceFinder.IsServer) return;
                bool ready = LobbyState.PlayersReady();
                if (StartButton != null && StartButton.GetValue(__instance) is UnityEngine.UI.Selectable b) b.interactable = ready;
                if (SteamLobby.Instance != null) SteamLobby.Instance.AllReady = ready;
            }
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); }
        }

        // a spectator is always ready: their ready button doesn't unready them
        private static bool UnreadyPrefix()
        {
            if (RankedClient.Handoff.InRanked) return RankedClient.Handoff.LocalReady();
            try { return !LobbyState.IsSpectator(LobbyState.Me); }
            catch { return true; }
        }

        private static readonly System.Reflection.FieldInfo RematchVoters = AccessTools.Field(typeof(VictoryMenu), "playersThatCanRequestARestart");

        // the rematch is the players' vote: spectators don't count toward it
        private static void RematchPostfix(VictoryMenu __instance)
        {
            try
            {
                if (LobbyState.Spectators.Count == 0 || RematchVoters == null) return;
                // whatever the game keeps them as (network objects, clients, Steam ids or player ids)
                var voters = RematchVoters.GetValue(__instance) as System.Collections.IEnumerable;
                var remove = voters != null ? voters.GetType().GetMethod("Remove") : null;
                if (remove == null) return;
                var drop = new List<object>();
                foreach (var v in voters) if (IsSpectatorThing(v)) drop.Add(v);
                foreach (var v in drop) remove.Invoke(voters, new[] { v });
            }
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); }
        }

        private static bool IsSpectatorThing(object v)
        {
            switch (v)
            {
                case Component c:
                    var ci = c.GetComponent<ClientInstance>();
                    return ci != null && LobbyState.IsSpectator(ci.PlayerSteamID);
                case ulong steam: return LobbyState.IsSpectator(steam);
                case Steamworks.CSteamID sid: return LobbyState.IsSpectator(sid.m_SteamID);
                case int id: return IsSpectatorId(id);
                default: return false;
            }
        }

        // a spectator has no player to start the take's countdown (GET, READY, GO!): it starts with the time the host
        // sends to everyone
        private static void StartTimePostfix(GameManager __instance)
        {
            try
            {
                if (!Spectating()) return;
                var pm = PauseManager.Instance;
                if (pm == null || pm.inMainMenu) return;
                __instance.hasSetStartTime = false;
                pm.StartRoundDelay(__instance.timeTillStart);
            }
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); }
        }

        // what a spectator sees: every team in its own color, team 1 cyan, 2 red, 3 green, 4 yellow (their screen only)
        private static readonly Color[] TeamColors =
        {
            new Color(0f, 0.9f, 1f), new Color(1f, 0.15f, 0.15f), new Color(0.2f, 1f, 0.3f), new Color(1f, 0.9f, 0.1f)
        };
        private static readonly System.Reflection.FieldInfo Outlined = AccessTools.Field(typeof(PlayerSetup), "gameObjectsToDisableForMe");

        private static void DressPostfix(PlayerSetup __instance)
        {
            try
            {
                if (!Spectating()) return;
                var values = __instance.GetComponent<PlayerValues>();
                var client = values != null ? values.sync___get_value_playerClient() : null;
                if (client == null) return;
                int team = LobbyState.TeamOf(client.PlayerId);
                var color = TeamColors[((team % TeamColors.Length) + TeamColors.Length) % TeamColors.Length];
                if (Outlined == null || !(Outlined.GetValue(__instance) is GameObject[] parts)) return;
                foreach (var go in parts)
                {
                    var r = go != null ? go.GetComponent<SkinnedMeshRenderer>() : null;
                    if (r == null) continue;
                    var mats = r.materials;
                    if (mats.Length == 0) continue;
                    mats[0].SetFloat("_ASEOutlineWidth", (go.name == "SM_Aboubi_Head00" ? 0.02f : 0.04f) * OutlineHandler.OutlineWidthMultiplier);
                    mats[0].SetColor("_ASEOutlineColor", color);
                    r.materials = mats;
                }
            }
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); }
        }

        // A host who spectates has no player, and the host's player is what sends each take's start time once the
        // players are ready. So the host's game does it instead: the same wait (the players ready, or 7.5 s), then
        // the same start time.
        private static bool _starting;
        private static float _lastStart = -10f;

        internal static void HostStarts(MonoBehaviour runner)
        {
            if (_starting || LobbyState.Spectators.Count == 0 || Time.unscaledTime - _lastStart < 4f ||
                !InstanceFinder.IsServer || !Spectating()) return;
            var pm = PauseManager.Instance;
            var gm = GameManager.Instance;
            if (pm == null || pm.inMainMenu || gm == null || gm.NetworkConnectionsReady.Count == 0) return;
            runner.StartCoroutine(HostStart());
        }

        private static System.Collections.IEnumerator HostStart()
        {
            _starting = true;
            var gm = GameManager.Instance;
            float waited = 0f;
            while (gm != null && !gm.ConnectionsToStartGame.SetEquals(gm.NetworkConnectionsReady) && waited < 7.5f)
            {
                yield return null;
                waited += Time.deltaTime;
                gm.ConnectionsToStartGame.RemoveWhere(c => !c.IsActive);
                gm.NetworkConnectionsReady.RemoveWhere(c => !gm.ConnectionsToStartGame.Contains(c));
            }
            if (gm != null)
            {
                gm.ConnectionsToStartGame.Clear();
                gm.NetworkConnectionsReady.Clear();
                float t = (ScoreManager.Instance.sync___get_value_TakeIndex() == 0 ? 3f : 1.2f) + 0.25f;
                gm.SetStartTime(t);
                _lastStart = Time.unscaledTime;
            }
            _starting = false;
        }

        // ---------------------------------------------------------- the round's screens and the score

        // The game's end of round screen, match points and final standings go through the lobby's players: while they
        // run, the spectators are left out of that list (only on your own screen, nothing is sent).
        private static readonly Dictionary<int, ClientInstance> _hidden = new Dictionary<int, ClientInstance>();
        private static int _hideDepth;

        private static void HidePrefix()
        {
            try
            {
                _hideDepth++;
                if (_hideDepth > 1 || LobbyState.Spectators.Count == 0) return;
                foreach (var kv in ClientInstance.playerInstances.ToList())
                    if (kv.Value != null && LobbyState.IsSpectator(kv.Value.PlayerSteamID)) _hidden[kv.Key] = kv.Value;
                foreach (int id in _hidden.Keys) ClientInstance.playerInstances.Remove(id);
            }
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); }
        }

        private static void Unhide()
        {
            if (_hideDepth > 0) _hideDepth--;
            if (_hideDepth > 0) return;
            foreach (var kv in _hidden)
                if (!ClientInstance.playerInstances.ContainsKey(kv.Key)) ClientInstance.playerInstances[kv.Key] = kv.Value;
            _hidden.Clear();
        }

        // The end of round screen. The game's screen has 4 places and fills them by player id (0 to 3), but ids go by when
        // someone joined: with a spectator in early, a player can have id 4 or 5 and was left off the screen (and got no
        // screen of their own), while the spectator's empty place was drawn. With spectators in the lobby the players are
        // put in the 4 places in order of their ids, for the time the screen's steps run (_slots, StepPrefix), so everyone
        // sees the same screen as in a match without spectators. A spectator sees it from a player of the team that won,
        // with the winners' names on it (and nothing goes in their own stats).
        private static MethodInfo _roundScreen;
        private static readonly FieldInfo WinText = AccessTools.Field(typeof(RoundManager), "winText");
        private static int[] _slots;                 // place on the screen -> player id, or null without spectators
        private static bool _swapped;
        private static readonly Dictionary<int, ClientInstance> _real = new Dictionary<int, ClientInstance>();

        private static bool EndRoundPrefix(RoundManager __instance, int playerId, bool won, int winningTeamId)
        {
            HidePrefix();
            try
            {
                if (LobbyState.Spectators.Count == 0) { _slots = null; return playerId >= 0 && playerId < 4; }
                if (_roundScreen == null) return false;
                var sm = ScoreManager.Instance;
                var ids = ClientInstance.playerInstances.Where(kv => kv.Value != null && !LobbyState.IsSpectator(kv.Value.PlayerSteamID))
                    .Select(kv => kv.Key).OrderBy(i => i).Take(4).ToList();
                bool watching = Spectating();
                int seen = playerId;
                if (watching) { seen = -1; foreach (int id in sm.GetPlayerIdsForTeam(winningTeamId)) if (ids.Contains(id)) { seen = id; break; } }
                int place = ids.IndexOf(seen);
                if (place < 0) return false;
                _slots = ids.ToArray();
                // what the game's own call sets up, by place
                __instance.names = new string[4];
                __instance.scores = new int[4];
                for (int k = 0; k < 4; k++)
                {
                    ClientInstance c = k < ids.Count ? ClientInstance.playerInstances[ids[k]] : null;
                    __instance.names[k] = c != null ? c.PlayerName : "";
                    __instance.scores[k] = k < ids.Count ? sm.GetPoints(sm.GetTeamId(ids[k])) : 0;
                }
                if (!watching)
                {
                    Settings.Instance.RecordAchievementMap(won);
                    if (won) Settings.Instance.IncreaseRoundsWon(); else Settings.Instance.IncreaseRoundsLost();
                }
                var screen = (System.Collections.IEnumerator)_roundScreen.Invoke(__instance, new object[] { place, watching || won, winningTeamId });
                __instance.InterfaceSetupCoroutine = screen;
                __instance.StartCoroutine(screen);
                if (watching)
                {
                    var names = new List<string>();
                    foreach (int id in sm.GetPlayerIdsForTeam(winningTeamId))
                        if (ClientInstance.playerInstances.TryGetValue(id, out var w) && w != null) names.Add(Updater.Plain(w.PlayerName).ToLower());
                    __instance.StartCoroutine(Winners(__instance, string.Join(" & ", names)));
                }
                return false;
            }
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); return true; }
        }

        // each step of the screen: the players in the 4 places, put back right after
        private static void StepPrefix()
        {
            HidePrefix();
            try
            {
                if (_slots == null || _swapped) return;
                _real.Clear();
                foreach (var kv in ClientInstance.playerInstances) _real[kv.Key] = kv.Value;
                ClientInstance.playerInstances.Clear();
                for (int k = 0; k < _slots.Length; k++) if (_real.TryGetValue(_slots[k], out var c)) ClientInstance.playerInstances[k] = c;
                _swapped = true;
            }
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); }
        }

        private static void StepEnd()
        {
            if (_swapped)
            {
                _swapped = false;
                ClientInstance.playerInstances.Clear();
                foreach (var kv in _real) ClientInstance.playerInstances[kv.Key] = kv.Value;
                _real.Clear();
            }
            Unhide();
        }

        // while the places stand in for the ids, the screen asks a place's team
        private static void TeamIdPrefix(ref int playerId)
        {
            if (_swapped && _slots != null && playerId >= 0 && playerId < _slots.Length) playerId = _slots[playerId];
        }

        // the screen says "victory" a frame in: the winners' names instead
        private static System.Collections.IEnumerator Winners(RoundManager rm, string names)
        {
            for (int i = 0; i < 3; i++) yield return null;
            if (names != "" && WinText != null && WinText.GetValue(rm) is TMP_Text t)
            {
                // the box is made for one word: long names (with spaces) wrapped into a tower of big words, so they stay on
                // one line and shrink to fit
                float max = t.fontSize;
                t.enableWordWrapping = false;
                t.enableAutoSizing = true; t.fontSizeMax = max; t.fontSizeMin = Mathf.Max(8f, max * 0.2f);
                t.overflowMode = TextOverflowModes.Overflow;
                t.text = names;
            }
        }

        private static readonly AccessTools.FieldRef<VictoryMenuUI, TMP_Text> VictoryText = AccessTools.FieldRefAccess<VictoryMenuUI, TMP_Text>("victoryDefeatText");

        private static void VictoryPostfix(VictoryMenuUI __instance)
        {
            try
            {
                if (!Spectating()) return;
                var t = VictoryText(__instance);
                if (t != null) { t.text = "Match over"; t.color = UI.Txt; }
            }
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); }
        }

        private static readonly AccessTools.FieldRef<MatchPoitnsHUD, MeshRenderer> PrimaryPoints = AccessTools.FieldRefAccess<MatchPoitnsHUD, MeshRenderer>("primaryPointMesh");
        private static readonly AccessTools.FieldRef<MatchPoitnsHUD, MeshRenderer[]> SecondaryPoints = AccessTools.FieldRefAccess<MatchPoitnsHUD, MeshRenderer[]>("secondaryPointObjects");
        private static readonly AccessTools.FieldRef<MatchPoitnsHUD, TMP_Text[]> PointsTexts = AccessTools.FieldRefAccess<MatchPoitnsHUD, TMP_Text[]>("pointsTexts");

        // the match points at the top of the screen: one per team that has a player, the game's own drawing
        private static bool PointsPrefix(MatchPoitnsHUD __instance, int winnerTeamId, Dictionary<int, int> roundScores)
        {
            try
            {
                if (LobbyState.Spectators.Count == 0) return true;
                var sm = ScoreManager.Instance;
                var teams = new List<int>();
                foreach (int key in sm.TeamIdToPlayerIds.Keys)
                    foreach (int id in sm.TeamIdToPlayerIds[key])
                        if (ClientInstance.playerInstances.TryGetValue(id, out var c) && c != null && !LobbyState.IsSpectator(c.PlayerSteamID))
                        { teams.Add(key); break; }
                if (teams.Count <= 1) return false;
                var secondary = SecondaryPoints(__instance);
                for (int i = 0; i < secondary.Length; i++) secondary[i].gameObject.SetActive(i < teams.Count - 2);
                foreach (var t in PointsTexts(__instance)) t.text = "";
                var primary = PrimaryPoints(__instance);
                Material[] mats = primary.materials;
                for (int k = 0; k < teams.Count && k < secondary.Length + 2; k++)
                    __instance.UpdateVisuals(k, roundScores.GetValueOrDefault(teams[k], 0), teams[k] == winnerTeamId, mats);
                primary.materials = mats;
                return false;
            }
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); return true; }
        }

        /// <summary>The host waits for everyone to be ready before a round starts: a spectator never is, so they're
        /// left out of that wait (it would run into the game's 17 second timeout every round).</summary>
        internal static void SkipSpectatorsAtStart()
        {
            if (!HostWithSpectators) return;
            var gm = GameManager.Instance;
            if (gm == null || gm.ConnectionsToStartGame.Count == 0) return;
            foreach (var c in ClientInstance.playerInstances.Values)
            {
                if (c == null || !LobbyState.IsSpectator(c.PlayerSteamID) || c.Owner == null) continue;
                gm.ConnectionsToStartGame.Remove(c.Owner);
                gm.NetworkConnectionsReady.Remove(c.Owner);
            }
        }
    }
}
