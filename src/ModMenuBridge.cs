// Straftat Tournaments - a STRAFTAT mod (BepInEx 5). Dorsth was here.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;

namespace StraftatTournaments
{
    /// <summary>Expose keybinds in Mod Menu. The in-game panels own the other settings.</summary>
    internal static class ModMenuBridge
    {
        public const string Guid = "kestrel.straftat.modmenu";

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Register(ConfigFile config)
        {
            var hide = new List<ConfigEntryBase>();
            foreach (var kv in config)
            {
                if (kv.Value == TournamentPlugin.PanelKey) continue;
                if (kv.Value == TournamentPlugin.AllChatKey) continue;
                hide.Add(kv.Value);
            }
            ModMenu.Api.ModMenuCustomisation.HideEntries(hide);
        }
    }
}
