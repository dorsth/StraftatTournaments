// Straftat Tournaments - a STRAFTAT mod (BepInEx 5).

using System;
using System.Collections;
using System.Collections.Generic;
using FishNet;
using FishNet.Transporting;
using HarmonyLib;
using Steamworks;

namespace StraftatTournaments
{
    internal static class RankedLobby
    {
        private static bool _ready;
        private static int _pending;
        private static readonly List<SteamLobby> Delays = new List<SteamLobby>();
        private static FishNet.Managing.NetworkManager _leaving;

        internal static bool Reloading => _leaving != null && _leaving == InstanceFinder.NetworkManager;
        internal static bool Stopped(Transport transport) => transport != null &&
            transport.GetConnectionState(true) == LocalConnectionState.Stopped &&
            transport.GetConnectionState(false) == LocalConnectionState.Stopped;

        // A lobby can exist in the main menu. Either transport can still be stopping after the ID clears.
        internal static string Blocked(ulong entering = 0)
        {
            if (!Patches.LeaderboardsBlocked) return "Steam leaderboard protection failed.";
            var lobby = SteamLobby.Instance;
            var menu = PauseManager.Instance;
            var manager = InstanceFinder.NetworkManager;
            if (!_ready) return "Ranked is unavailable.";
            if (lobby == null || lobby.lobbyManager == null || menu == null || manager == null)
                return "Waiting for the main menu.";
            if (lobby.inSteamLobby || lobby.CurrentLobbyID != 0)
                return "Leave your current lobby before searching.";
            if (lobby.findingQuickMatchLobby) return "Cancel Quick Match before searching.";
            try
            {
                var transport = manager.TransportManager?.Transport;
                var steam = LobbyState.FishySteamworks(lobby);
                if (!menu.inMainMenu || lobby.isInExplorationMap || menu.serverStarted || _pending != 0 || Delays.Contains(lobby) ||
                    Reloading || !manager.IsOffline || !Stopped(transport) ||
                    (!ReferenceEquals(steam, transport) && !Stopped(steam)))
                    return "Waiting for multiplayer to disconnect.";
                if (!SteamUser.BLoggedOn() || LobbyState.Me == 0) return "Steam is offline.";
                if (lobby.lobbyManager.HasLobby && lobby.lobbyManager.Lobby != entering &&
                    lobby.lobbyManager.Lobby.IsAMember(new CSteamID(LobbyState.Me)))
                    return "Leave your current lobby before searching.";
                return null;
            }
            catch { return "Waiting for multiplayer to be ready."; }
        }

        internal static void Apply(Harmony h)
        {
            var t = typeof(RankedLobby);
            foreach (string method in new[] { "RunQuickMatch", "EnterExplorationMap" })
                h.Patch(AccessTools.Method(typeof(SteamLobby), method), prefix: new HarmonyMethod(typeof(RankedClient), nameof(RankedClient.Cancel)));
            foreach (string method in new[] { "CreateLobbyWithDelay", "JoinLobbyWithDelay", "JoinRichPresenceLobbyWithDelayyyyy" })
                h.Patch(AccessTools.Method(typeof(SteamLobby), method), postfix: new HarmonyMethod(t, nameof(Delay)));
            h.Patch(AccessTools.Method(typeof(SteamLobby), "LeaveSteamLobby"), prefix: new HarmonyMethod(t, nameof(Leaving)));
            // Direct invites, joins by ID and the browser all reach these two Steam calls.
            h.Patch(AccessTools.Method(typeof(SteamMatchmaking), "JoinLobby"), postfix: new HarmonyMethod(t, nameof(Joining)));
            h.Patch(AccessTools.Method(typeof(SteamMatchmaking), "CreateLobby"), postfix: new HarmonyMethod(t, nameof(Creating)));
            RankedClient.Handoff.Apply(h);
            try { RankedClient.Handoff.ApplyTeamVoice(h); }
            catch (Exception e) { TournamentPlugin.WarnOnce("Ranked.TeamVoice", e); }
            try { RankedClient.Handoff.ApplyTeamChat(h); }
            catch (Exception e) { TournamentPlugin.WarnOnce("Ranked.TeamChat", e); }
            _ready = true;
            // A changed game UI must never prevent matchmaking from starting.
            try { RankedTab.Apply(h); }
            catch (Exception e) { TournamentPlugin.WarnOnce("Ranked.TabPreview", e); }
            try { RankedVictory.Apply(h); }
            catch (Exception e) { TournamentPlugin.WarnOnce("Ranked.VictoryPreview", e); }
        }

        private static void Leaving(SteamLobby __instance, bool reloadMenu)
        {
            if (!ReferenceEquals(__instance, SteamLobby.Instance)) return;
            LobbySlots.Reset();
            if (!RankedClient.Returning) RankedClient.Cancel();
            RankedClient.Handoff.BeforeExit(__instance);
            if (reloadMenu) _leaving = InstanceFinder.NetworkManager;
        }

        // Reloading the menu can destroy the coroutine owner before it ever asks Steam.
        private static void Delay(SteamLobby __instance, ref IEnumerator __result) => __result = WaitForRequest(__instance, __result);

        private static IEnumerator WaitForRequest(SteamLobby owner, IEnumerator native)
        {
            RankedClient.Cancel();
            Delays.RemoveAll(lobby => lobby == null);
            Delays.Add(owner);
            try { while (native.MoveNext()) yield return native.Current; }
            finally { Delays.Remove(owner); }
        }

        private static void Joining(CSteamID __0, SteamAPICall_t __result)
        {
            if (!RankedClient.Handoff.AllowedLobby(__0)) return;
            if (!RankedClient.Handoff.Issuing) RankedClient.Handoff.OrdinaryJoin(__0.m_SteamID);
            Pending<LobbyEnter_t>(__result);
        }
        private static void Creating(SteamAPICall_t __result) => Pending<LobbyCreated_t>(__result);

        private static void Pending<T>(SteamAPICall_t call)
        {
            if (RankedClient.Handoff.Issuing) return;
            RankedClient.Cancel();
            if (call == SteamAPICall_t.Invalid) return;
            try
            {
                CallResult<T>.Create((result, failed) =>
                {
                    _pending--;
                    if (!failed && result is LobbyCreated_t created) RankedClient.Handoff.OrdinaryCreated(created);
                }).Set(call);
                _pending++;
            }
            catch { _ready = false; }
        }
    }
}
