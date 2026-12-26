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
            // When Tab is already held, Instantiate calls OnEnable before the row has an ID.
            h.Patch(AccessTools.Method(typeof(LobbyController), "CreateNewObjects"),
                postfix: new HarmonyMethod(typeof(RankedTab), nameof(Created)));
        }

        private static void Created(LobbyController __instance, ClientInstance __1)
        {
            if (__1 != null && __instance.Steamidtolistiem != null &&
                __instance.Steamidtolistiem.TryGetValue(__1.PlayerSteamID, out var pair) &&
                pair?.PlayerListItemTab != null && pair.PlayerListItemTab.isActiveAndEnabled)
                Enabled(pair.PlayerListItemTab);
        }

        private static void Enabled(PlayerListItem __instance)
        {
            try
            {
                var row = __instance;
                var lobby = LobbyController.Instance;
                row.TryGetComponent<Mark>(out var mark);
                if (row.PlayerSteamID == 0 || row.PlayerIcon == null || !row.PlayerNameText || lobby == null || lobby.Steamidtolistiem == null ||
                    !lobby.Steamidtolistiem.TryGetValue(row.PlayerSteamID, out var pair) ||
                    pair?.PlayerListItemTab != row || !new Steamworks.CSteamID(row.PlayerSteamID).IsValid() ||
                    !RankedEmblems.TryPlayer(row.PlayerSteamID, out int tier, out string label))
                {
                    if (mark != null) mark.Clear();
                    return;
                }
                if (mark == null) mark = row.gameObject.AddComponent<Mark>();
                mark.Bind(row.PlayerIcon.rectTransform, row.PlayerNameText.rectTransform, tier, label);
            }
            catch (Exception e) { TournamentPlugin.WarnOnce("Ranked.Tab", e); }
        }

        // A single local decoration per TAB row. It follows the avatar when the row moves.
        private sealed class Mark : MonoBehaviour
        {
            private void OnEnable() => RankedEmblems.Changed += Redraw;
            private void OnDisable() => RankedEmblems.Changed -= Redraw;
            private void Redraw() => Enabled(GetComponent<PlayerListItem>());
            private RectTransform _root;
            private int _tier;
            private string _label;

            internal void Clear()
            {
                if (_root == null) return;
                _root.gameObject.SetActive(false);
                Destroy(_root.gameObject);
                _root = null;
            }

            internal void Bind(RectTransform avatar, RectTransform nameText, int tier, string label)
            {
                // Steam flips and shrinks its portrait. Use its centre as an anchor,
                // the readable name for axis directions, and the portrait for scale.
                var rect = avatar.rect;
                if (rect.width <= 0 || rect.height <= 0) { Clear(); return; }
                float x = Mathf.Sign(Vector3.Dot(avatar.TransformVector(Vector3.right),
                    nameText.TransformVector(Vector3.right))) * rect.width / 40f;
                float y = Mathf.Sign(Vector3.Dot(avatar.TransformVector(Vector3.up),
                    nameText.TransformVector(Vector3.up))) * rect.height / 40f;
                if (_root != null && _root.parent == avatar && tier == _tier && label == _label)
                {
                    Place(x, y);
                    return;
                }
                Clear();
                _root = UI.Node("DT_RankedTab", avatar);
                _root.gameObject.SetActive(false);
                _root.anchorMin = _root.anchorMax = new Vector2(0.5f, 0.5f);
                _root.sizeDelta = Vector2.zero;
                Place(x, y);
                var rank = UI.Label(_root, RankedEmblems.Caption(tier, label), 19, RankedEmblems.Ink(tier), wrap: false);
                UI.At(rank.rectTransform, 22, -13, 254, 26);
                _label = label;
                _tier = tier;
                _root.gameObject.SetActive(true);
            }

            private void Place(float x, float y)
            {
                _root.localScale = new Vector3(x, y, 1f);
                // Leave a clear line for MONOLITH's kills, deaths and damage above the name.
                _root.anchoredPosition = new Vector2(0f, 58f * y);
            }
        }
    }
}
