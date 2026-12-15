// Straftat Tournaments - a STRAFTAT mod (BepInEx 5).

#if RANKED_DEV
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

        private static bool Stopped(Transport transport) => transport != null &&
            transport.GetConnectionState(true) == LocalConnectionState.Stopped &&
            transport.GetConnectionState(false) == LocalConnectionState.Stopped;

        // A lobby can exist in the main menu. Either transport can still be stopping after the ID clears.
        internal static string Blocked()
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
                    manager == _leaving || !manager.IsOffline || !Stopped(transport) ||
                    (!ReferenceEquals(steam, transport) && !Stopped(steam)))
                    return "Waiting for multiplayer to disconnect.";
                if (!SteamUser.BLoggedOn() || LobbyState.Me == 0) return "Steam is offline.";
                if (lobby.lobbyManager.HasLobby && lobby.lobbyManager.Lobby.IsAMember(new CSteamID(LobbyState.Me)))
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
            _ready = true;
        }

        private static void Leaving(bool reloadMenu)
        {
            RankedClient.Cancel();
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

        private static void Joining(SteamAPICall_t __result) => Pending<LobbyEnter_t>(__result);
        private static void Creating(SteamAPICall_t __result) => Pending<LobbyCreated_t>(__result);

        private static void Pending<T>(SteamAPICall_t call)
        {
            RankedClient.Cancel();
            if (call == SteamAPICall_t.Invalid) return;
            try
            {
                CallResult<T>.Create((result, failed) => _pending--).Set(call);
                _pending++;
            }
            catch { _ready = false; }
        }
    }
}
#endif
