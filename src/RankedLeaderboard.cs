using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Entry = StraftatTournaments.RankedStandings.Entry;

namespace StraftatTournaments
{
    internal sealed partial class RankedPreview
    {
        private void Leaderboard(RectTransform page)
        {
            var board = _standings;
            var filtered = new List<Entry>();
            var active = new Image[RankedEmblems.Tiers.Length];
            var empty = Text(page, "", 16, 216, 193, 612, Middle, true);
            var list = ListView(page, 216, 35, 612, 343);
            var paint = Rows(list, filtered, 49, Standing, value => _scroll = value);
            void Filter(float offset)
            {
                _scroll = offset;
                filtered.Clear();
                // Show our personal placement stats without counting this row in the distribution.
                if (_tier == 0 && board.Mine.Played > 0 && board.Mine.Played < RankedCard.Placements)
                    filtered.Add(board.Self);
                foreach (var p in board.Rows)
                    if (_tier == 0 || p.Card.Tier == _tier) filtered.Add(p);
                empty.text = filtered.Count > 0 ? "" : board.Rows.Count > 0 ? "No matching players" :
                    board.Mine.Played == 0 ? "Play a ranked match to unlock standings" : "No placements completed yet";
                for (int i = 1; i < active.Length; i++) active[i].enabled = _tier == i;
                paint(offset);
            }
            UI.Center(UI.BtnAt(page, "Refresh", 16, () =>
            {
                page.gameObject.SetActive(false);
                Destroy(page.gameObject);
                _requestedPlayer = _selected?.Id;
                _standings = null;
                RequestBoard(_root);
            }, 425, -48, 94, 34));

            Text(page, "Rank distribution", 19, 0, 1, 210);
            var counts = new int[active.Length];
            foreach (var p in board.Rows) counts[p.Card.Tier]++;
            int total = board.Rows.Count;
            float x = 0;
            for (int i = active.Length - 1; i > 0; i--)
            {
                int tier = i;
                int y = 70 + (active.Length - i - 1) * 40;
                float share = total == 0 ? 0 : counts[i] / (float)total;
                if (share > 0)
                {
                    UI.At(UI.Panel(page, RankedEmblems.Ink(i)).rectTransform, x, 36, 192 * share, 6);
                    x += 192 * share;
                }
                active[i] = UI.Panel(page, UI.Tint(.14f));
                UI.At(active[i].rectTransform, 0, y, 196, 32);
                Text(page, RankedEmblems.Tiers[i], 16, 0, y + 3, 105).color = RankedEmblems.Ink(i);
                Text(page, counts[i].ToString(), 14, 107, y + 4, 30, Right, true);
                Text(page, (100 * share).ToString("0.#") + "%", 14, 137, y + 4, 59, Right);
                UI.BtnAt(page, null, 1, () =>
                {
                    _tier = _tier == tier ? 0 : tier;
                    Filter(1);
                }, 0, y, 196, 32);
            }
            Text(page, total + (total == 1 ? " player" : " players"), 13, 0, 46, 110, Left, true);
            Text(page, "Share", 13, 120, 46, 76, Right, true);
            UI.At(UI.Panel(page, UI.Tint(.08f)).rectTransform, 216, 0, 612, 34);
            Text(page, "Rank", 15, 223, 4, 56, Left, true);
            Text(page, "Player", 15, 278, 4, 174, Left, true);
            Text(page, "Elo", 15, 458, 4, 62, Right, true);
            Text(page, "Record", 15, 528, 4, 117, Right, true);
            Text(page, "Win rate", 15, 653, 4, 82, Right, true);
            Text(page, "Matches", 15, 743, 4, 73, Right, true);
            Filter(_scroll);
        }

        private static void NoHoverTint(Button button)
        {
            var colors = button.colors;
            colors.highlightedColor = colors.normalColor;
            UI.SetColors(button, colors);
        }

        private Action<Entry> Standing(RectTransform row)
        {
            var tint = UI.Panel(row, UI.Tint(.14f));
            UI.Fill(tint.rectTransform);
            var position = Text(row, "", 17, 7, 11, 53);
            var player = Text(row, "", 18, 62, 0, 174);
            var tier = Text(row, "", 14, 62, 24, 174);
            var elo = Text(row, "", 17, 242, 11, 62, Right);
            var record = Text(row, "", 17, 312, 11, 117, Right);
            record.fontSizeMin = 13;
            record.fontSizeMax = 17;
            record.enableAutoSizing = true;
            var rate = Text(row, "", 17, 437, 11, 82, Right);
            var matches = Text(row, "", 17, 527, 11, 73, Right);
            Entry entry = null;
            NoHoverTint(UI.BtnAt(row, null, 1, () => ViewPlayer(entry, _boardTeams), 0, 0, 612, 49));
            return p =>
            {
                entry = p;
                var card = p.Card;
                tint.enabled = p == (_selected ?? _standings?.Self);
                position.text = p.Position > 0 ? p.Position.ToString() : "—";
                player.text = DisplayName(p);
                tier.color = RankedEmblems.Ink(card.Tier);
                tier.text = RankedEmblems.Tiers[card.Tier];
                elo.text = card.Elo ?? "—";
                record.text = card.Record;
                rate.text = card.WinRate;
                matches.text = card.Played.ToString();
            };
        }
    }
}
