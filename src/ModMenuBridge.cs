// Straftat Tournaments - a STRAFTAT mod (BepInEx 5). Dorsth was here.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;

namespace StraftatTournaments
{
    /// <summary>Kestrel's Mod Menu only shows the key that opens the panel: everything else is set in the panel.
    /// Only touched when Mod Menu is installed.</summary>
    internal static class ModMenuBridge
    {
        public const string Guid = "kestrel.straftat.modmenu";

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Register(ConfigFile config)
        {
            var hide = new List<ConfigEntryBase>();
            foreach (var kv in config) if (kv.Value != TournamentPlugin.PanelKey) hide.Add(kv.Value);
            ModMenu.Api.ModMenuCustomisation.HideEntries(hide);
        }
    }
}
