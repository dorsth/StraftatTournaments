// Straftat Tournaments - a STRAFTAT mod (BepInEx 5).

using System;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace StraftatTournaments
{
    internal static class RankedTab
    {
        // TabScreen formats its text using the saved lobby target again on VictoryScene.
        // Only change the visible text for this result. Never write to SceneMotor.
        private sealed class ResultTitle : ITextPreprocessor
        {
            private readonly string _suffix;
            private string _input, _output;
            internal ResultTitle(int target) => _suffix = "   First to " + target + " wins";
            public string PreprocessText(string text)
            {
                if (string.IsNullOrEmpty(text)) return text;
                if (text == _input) return _output;
                int split = text.IndexOf("   First to ", StringComparison.Ordinal);
                _input = text;
                _output = split > 0 && text.EndsWith(" wins", StringComparison.Ordinal)
                    ? text.Substring(0, split) + _suffix : text;
                return _output;
            }
        }

        private static TMP_Text _title;
        internal static void ResultTarget(int target)
        {
            try
            {
                var previous = _title;
                _title = null;
                if (previous && previous.textPreprocessor is ResultTitle)
                {
                    previous.textPreprocessor = null;
                    previous.SetAllDirty();
                }
                if (target <= 0 || !TabScreen.Instance) return;
                var label = Traverse.Create(TabScreen.Instance).Field("roundText").GetValue<TMP_Text>();
                if (!label || label.textPreprocessor != null) return;
                _title = label;
                label.textPreprocessor = new ResultTitle(target);
                label.SetAllDirty();
            }
            catch (Exception e) { TournamentPlugin.WarnOnce("Ranked.TabTitle", e); }
        }

        internal static void Apply(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(PlayerListItem), "OnEnable"),
                postfix: new HarmonyMethod(typeof(RankedTab), nameof(Enabled)));
            // Instantiation can enable both rows before the game registers their Steam ID.
            h.Patch(AccessTools.Method(typeof(LobbyController), "CreateNewObjects"),
                postfix: new HarmonyMethod(typeof(RankedTab), nameof(Created)));
        }

        private static void Created(LobbyController __instance, ClientInstance __1)
        {
            if (__1 == null || __instance.Steamidtolistiem == null ||
                !__instance.Steamidtolistiem.TryGetValue(__1.PlayerSteamID, out var pair) || pair == null) return;
            Enabled(pair.PlayerListItem);
            Enabled(pair.PlayerListItemTab);
        }

        private static void Enabled(PlayerListItem __instance)
        {
            if (!__instance || !__instance.isActiveAndEnabled) return;
            try
            {
                var row = __instance;
                var lobby = LobbyController.Instance;
                row.TryGetComponent<Mark>(out var mark);
                if (row.PlayerSteamID == 0 || !row.PlayerNameText || lobby == null || lobby.Steamidtolistiem == null ||
                    !lobby.Steamidtolistiem.TryGetValue(row.PlayerSteamID, out var pair) || pair == null ||
                    (pair.PlayerListItem != row && pair.PlayerListItemTab != row) ||
                    !new Steamworks.CSteamID(row.PlayerSteamID).IsValid())
                {
                    if (mark != null) mark.Clear();
                    return;
                }
                if (mark == null) mark = row.gameObject.AddComponent<Mark>();
                mark.Bind(row);
            }
            catch (Exception e) { TournamentPlugin.WarnOnce("Ranked.Tab", e); }
        }

        private sealed class Mark : MonoBehaviour
        {
            private TMP_Text _name;
            private RankedNameText _lines;
            private Vector4 _margin;
            private void OnEnable()
            {
                RankedEmblems.Changed += Redraw;
                RankedClient.MemberTiersChanged += MemberChanged;
            }
            private void MemberChanged(ulong id)
            {
                var row = GetComponent<PlayerListItem>();
                if (row && row.PlayerSteamID == id) Enabled(row);
            }
            private void OnDisable()
            {
                RankedEmblems.Changed -= Redraw;
                RankedClient.MemberTiersChanged -= MemberChanged;
                Clear();
            }
            private void Redraw() => Enabled(GetComponent<PlayerListItem>());

            internal void Clear()
            {
                if (_name && _lines != null)
                {
                    if (_name.textPreprocessor == _lines) _name.textPreprocessor = _lines.Previous;
                    _name.margin = _margin;
                    _name.SetAllDirty();
                }
                _name = null;
                _lines = null;
            }

            internal void Bind(PlayerListItem row)
            {
                var name = row.PlayerNameText;
                var ranks = RankedClient.Nameplate(row.PlayerSteamID);
                if (!name.richText || LobbyState.LobbyId == 0)
                {
                    Clear();
                    return;
                }
                if (_name == name && _lines != null && name.textPreprocessor == _lines &&
                    _lines.Ranks.Solo == ranks.Solo && _lines.Ranks.Duo == ranks.Duo) return;
                Clear();
                _name = name;
                _lines = new RankedNameText(name.textPreprocessor, ranks);
                name.textPreprocessor = _lines;
                // The box of the name is too low for two more lines. MONOLITH sizes names to their box on Tab,
                // so without this room a name with two ranks would be smaller than the others.
                _margin = name.margin;
                if (ranks.Both) name.margin = _margin - new Vector4(0, 10, 0, 10);
                name.SetAllDirty();
            }
        }
    }
}
