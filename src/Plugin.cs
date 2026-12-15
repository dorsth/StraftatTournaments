// Straftat Tournaments - a STRAFTAT mod (BepInEx 5). Dorsth was here.
//
// Tools for tournament lobbies: the tournament's map pool (a map playlist and weapon swapper) kept up to date from strafth.com,
// map bans by the team captains, and spectator slots on top of the team slots. Everything is off until the host uses it, so normal lobbies
// play like the game's own. A match the host starts from the panel (with or without map bans) plays the map pool picked there,
// with enemy outlines on and friendly fire off; a match started with the game's own button is left as the host set it up.

using System;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using ComputerysModdingUtilities;
using HarmonyLib;
using UnityEngine;

[assembly: AssemblyTitle("StraftatTournaments")]
[assembly: AssemblyDescription("Tournament lobbies for STRAFTAT: the tournament map pool, captain map bans and spectator slots.")]
[assembly: AssemblyVersion("1.6.1.0")]
[assembly: AssemblyFileVersion("1.6.1.0")]

// Players without the mod can still join and play: only the host's game decides spawns, bans and the map pool.
[assembly: StraftatMod(isVanillaCompatible: true)]

namespace StraftatTournaments
{
    [BepInPlugin(Guid, Name, Version)]
    [BepInDependency(ModMenuBridge.Guid, BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class TournamentPlugin : BaseUnityPlugin
    {
        public const string Guid = "dorsth.straftat.straftattournaments";
        public const string Name = "Straftat Tournaments";
        public const string Version = "1.6.1";

        // A later build in the same profile must never retry logs meant for the other site.
#if RANKED_DEV
        internal const string Site = "https://strafth-ranked.ts1612002.workers.dev";
        internal const string SiteName = "the test server";
        internal const string UnsentFolder = "StraftatTournaments-dev-unsent";
#else
        internal const string SiteName = "strafth.com";
        internal const string Site = "https://" + SiteName;
        internal const string UnsentFolder = "StraftatTournaments-unsent";
#endif

        internal static ManualLogSource Log;
        internal static TournamentPlugin I;
        internal static ConfigEntry<KeyCode> PanelKey;
        internal static ConfigEntry<string> Pool;
        internal static ConfigEntry<int> SpectatorSlots;
        internal static ConfigEntry<Vector2> SpectatorBox;

        private static bool _errorLogged;

        private void Awake()
        {
            Log = Logger;
            Log.LogInfo(Name + " " + Version + " loaded. Dorsth was here.");
            I = this;
            // BepInEx's manager object (every plugin's home) is a plain object the game destroys on the way into a lobby, unless something hides it (Mod Menu does): hidden here too, so this works without Mod Menu.
            gameObject.hideFlags = HideFlags.HideAndDontSave;
#if RANKED_DEV
            Log.LogInfo("Ranked development build. Tournament requests use " + Site + ". Mod update checks are off.");
#else
            try { ModUpdates.Start(this); } catch (Exception e) { Log.LogInfo("Updates: " + e.Message); }
#endif

            Pool = Config.Bind("Map Pool", "Map Pool", "2v2",
                new ConfigDescription("Which of the tournament's map pools a match started from the panel plays.", new AcceptableValueList<string>("1v1", "2v2")));
            PanelKey = Config.Bind("Keys", "Panel Key", KeyCode.F6,
                "Opens the Straftat Tournaments panel: map pool, spectators and map bans.");
            SpectatorSlots = Config.Bind("Spectators", "Spectator Slots", 0,
                new ConfigDescription("Extra places in lobbies you host, for spectators only. They don't take a team slot.", new AcceptableValueRange<int>(0, 6)));
            SpectatorBox = Config.Bind("Spectators", "Spectator Box Spot", new Vector2(-1f, -1f),
                "Where the spectators box sits in the lobby. Drag it to move it, -1 puts it on the left.");

            if (BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey(ModMenuBridge.Guid))
            {
                try { ModMenuBridge.Register(Config); }
                catch (Exception e) { Log.LogWarning("Mod Menu page: " + e.Message); }
            }

            var harmony = new Harmony(Guid);
#if RANKED_DEV
            try
            {
                Patches.BlockLeaderboardUploads(harmony);
                Log.LogInfo("Ranked development build. Both Steam leaderboard upload blocks verified.");
            }
            catch (Exception e)
            {
                Log.LogFatal("Steam leaderboard protection failed. Do not test online. " + e);
            }
#endif
            try { Patches.Apply(harmony); }
            catch (Exception e) { Log.LogError("Some Straftat Tournaments hooks don't fit this game version: " + e.Message); }
            try { MatchLog.Apply(harmony); }
            catch (Exception e) { Log.LogError("The match log's hooks don't fit this game version: " + e.Message); }
            Updater.Start(this);
        }

        private void Update()
        {
            try
            {
                LobbyState.Tick();
                Updater.Tick();
                Lobby.Tick();
                Patches.SkipSpectatorsAtStart();
                Patches.HostStarts(this);
                MatchLog.Tick();
                if (Input.GetKeyDown(PanelKey.Value) && !Chatting()) Panel.Toggle();
                Panel.Tick();
                Popup.Tick();
            }
            catch (Exception e) { LogErrorOnce(e); }
        }

        // the panel needs the mouse, also in a match
        private void LateUpdate()
        {
            if (!Panel.IsOpen) return;
            if (Cursor.lockState != CursorLockMode.None) Cursor.lockState = CursorLockMode.None;
            if (!Cursor.visible) Cursor.visible = true;
        }

        internal static bool Chatting()
        {
            var pm = PauseManager.Instance;
            return pm != null && pm.chatting;
        }

        internal static void LogErrorOnce(Exception e)
        {
            if (_errorLogged) return;
            _errorLogged = true;
            Log.LogError("Error (further errors are not logged): " + e);
        }

        private static readonly System.Collections.Generic.HashSet<string> Said = new System.Collections.Generic.HashSet<string>();

        /// <summary>A failure the mod carries on from: one line per place, the first time it happens.</summary>
        internal static void WarnOnce(string where, Exception e)
        {
            if (Said.Count < 32 && Said.Add(where)) Log.LogWarning(where + ": " + e.Message);
        }
    }
}
