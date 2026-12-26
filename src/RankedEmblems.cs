// Straftat Tournaments - a STRAFTAT mod (BepInEx 5).

using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace StraftatTournaments
{
    internal static partial class RankedClient
    {
        internal sealed partial class Handoff
        {
            private int _peerTier;
            private string _peerRank = "—";

            private Dictionary<ulong, (int tier, string label)> _duoRanks;

            private static (int tier, string label)? ReadRank(JObject profile)
            {
                if (profile == null) return null;
                int tier = Array.IndexOf(RankedEmblems.Tiers, profile["rank"]?.ToString());
                if (tier == 0) return (0, "Unranked");
                if (tier < 0 || !int.TryParse(profile["elo"]?.ToString(), out int elo)) return null;
                return (tier, elo + " Elo");
            }

            private void SetOpponentRank(JObject profile)
            {
                if (ReadRank(profile) is not { } rank) return;
                (_peerTier, _peerRank) = rank;
                if (_setup == this) RankedEmblems.Refresh();
            }

            private void SetDuoRanks(JObject ranks)
            {
                if (ranks == null || ranks.Count != DuoRoster.Size || _roster == null) return;
                var next = new Dictionary<ulong, (int, string)>(DuoRoster.Size);
                int seen = 0;
                foreach (var item in ranks)
                {
                    if (!ulong.TryParse(item.Key, out var id) || !_roster.AddMember(id, ref seen) ||
                        ReadRank(item.Value as JObject) is not { } rank) return;
                    next.Add(id, rank);
                }
                _duoRanks = next;
                if (_setup == this) RankedEmblems.Refresh();
            }

            internal static bool DisplayRank(ulong player, out int tier, out string label)
            {
                tier = 0;
                label = "—";
                var room = _setup;
                if (room == null || player == 0 || !room.HasMember(player) ||
                    room._menu == null || room._menu != SteamLobby.Instance ||
                    room.Id == 0 || room._menu.CurrentLobbyID != room.Id) return false;
                if (room.Duo)
                {
                    if (room._duoRanks == null || !room._duoRanks.TryGetValue(player, out var rank)) return false;
                    (tier, label) = rank;
                }
                else if (player == room._peer)
                {
                    tier = room._peerTier;
                    label = room._peerRank;
                }
                else if (TrialCard(player) is RankedCard card)
                {
                    tier = card.Tier;
                    label = tier == 0 ? "Unranked" : card.Elo + " Elo";
                }
                return true;
            }

            internal static bool InPlay => _setup != null && _setup._playing;
            internal static int ActivePlayerCount => InPlay ? _setup.Size : 0;
            private GameObject _matchup;

            // Called once, after both sides accept and agree on the lobby settings.
            private void ShowMatchup()
            {
                if (_matchup || _playing || !_prompted || _setup != this) return;
                try
                {
                    var ping = UnityEngine.Object.FindObjectOfType<EasyPingThing>();
                    UI.Prepare();
                    RectTransform root;
                    if (ping && ping.TryGetComponent<TMPro.TextMeshProUGUI>(out var text) &&
                        text.isActiveAndEnabled && text.textBounds.size.y > 0)
                    {
                        root = UI.Node("DT_RankedMatchup", text.rectTransform);
                        _matchup = root.gameObject;
                        float scale = text.fontSize / 24f;
                        root.localScale = Vector3.one * scale;
                        root.pivot = new Vector2(0, 1);
                        var start = text.textBounds.min;
                        root.localPosition = new Vector3(start.x, start.y - 24f * scale, 0);
                    }
                    else
                    {
                        // Some host layouts hide the ping label. Reserve the same left column.
                        var canvas = UI.MakeCanvas("DT_RankedMatchup", 1148);
                        _matchup = canvas.gameObject;
                        root = UI.Node("Players", canvas.transform);
                        root.anchorMin = root.anchorMax = new Vector2(0.198f, 1);
                        root.pivot = new Vector2(0, 1);
                        root.anchoredPosition = new Vector2(0, -354);
                    }
                    root.sizeDelta = new Vector2(295, 140);
                    RankedEmblems.AddRow(root, _me, 0);
                    RankedEmblems.AddRow(root, _peer, 80);
                }
                catch (Exception e)
                {
                    HideMatchup();
                    TournamentPlugin.WarnOnce("Ranked.Matchup", e);
                }
            }

            private void HideMatchup()
            {
                if (!_matchup) return;
                _matchup.SetActive(false);
                UnityEngine.Object.Destroy(_matchup);
                _matchup = null;
            }
        }
    }

    internal static class RankedEmblems
    {
        internal static readonly string[] Tiers = { "Unranked", "Bronze", "Silver", "Gold", "Platinum", "Diamond", "Master", "Crowned" };
        private static readonly Color[] Palette =
        {
            new Color32(194, 192, 186, 255), // Unranked
            new Color32(234, 156, 108, 255), // Bronze
            new Color32(222, 223, 227, 255), // Silver
            new Color32(255, 195, 77, 255), // Gold
            new Color32(164, 191, 255, 255), // Platinum
            new Color32(68, 237, 255, 255), // Diamond
            new Color32(229, 152, 255, 255), // Master
            new Color32(255, 242, 154, 255), // Crowned
        };
        internal static Color Ink(int tier) => Palette[tier];
        internal static string Caption(int tier, string elo) =>
            tier == 0 ? elo : $"{Tiers[tier]} <color=#{ColorUtility.ToHtmlStringRGB(UI.Txt)}>{elo}</color>";

        internal static bool TryPlayer(ulong player, out int tier, out string label)
        {
            tier = 0;
            label = null;
            return RankedClient.Handoff.InPlay && RankedClient.Handoff.DisplayRank(player, out tier, out label);
        }

        internal static event Action Changed;
        internal static void Refresh()
        {
            try { Changed?.Invoke(); }
            catch (Exception e) { TournamentPlugin.WarnOnce("Ranked.Display", e); }
        }

        // Repaint existing rows when a result is credited after the board opens.
        internal static void Watch(TMPro.TMP_Text rank, ulong player, Action<int, string> paint)
        {
            rank.gameObject.AddComponent<Binding>().Connect(player, paint);
        }

        private sealed class Binding : MonoBehaviour
        {
            private Action _redraw;
            internal void Connect(ulong player, Action<int, string> paint)
            {
                _redraw = () =>
                {
                    if (!this || !RankedClient.Handoff.DisplayRank(player, out int tier, out string label)) return;
                    paint(tier, label);
                };
                Changed += _redraw;
            }
            private void OnDestroy() { Changed -= _redraw; }
        }

        internal static void AddRow(RectTransform root, ulong player, float y)
        {
            if (!RankedClient.Handoff.DisplayRank(player, out int tier, out string label)) return;
            var name = UI.Label(root, "", 25, UI.Txt, wrap: false);
            name.richText = false;
            name.text = Updater.Plain(LobbyState.NameOf(player, null));
            name.overflowMode = TMPro.TextOverflowModes.Ellipsis;
            UI.At(name.rectTransform, 0, y, 295, 33);
            var value = UI.Label(root, "", 20, UI.Txt, wrap: false);
            UI.At(value.rectTransform, 0, y + 33, 295, 27);
            void Paint(int rank, string elo)
            {
                value.color = Ink(rank);
                value.text = Caption(rank, elo);
            }
            Paint(tier, label);
            Watch(value, player, Paint);
        }
    }
}
