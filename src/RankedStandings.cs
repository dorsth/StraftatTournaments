// Straftat Tournaments - a STRAFTAT mod (BepInEx 5).

using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace StraftatTournaments
{
    internal sealed class RankedStandings
    {
        internal sealed class Entry
        {
            internal readonly string Id, Name;
            internal readonly RankedCard Card;
            internal readonly bool Mine;
            internal int Position;

            internal Entry(string id, string name, RankedCard card, bool mine)
            {
                Id = id;
                Name = name;
                Card = card;
                Mine = mine;
            }
        }

        internal Entry Self { get; private set; }
        internal readonly Dictionary<string, Entry> Players = new(StringComparer.Ordinal);
        internal readonly List<Entry> Rows = new();
        internal RankedCard Mine => Self?.Card;

        // The local D54 build changes this constant only in its isolated test source.
        private const bool Simulated = false;
        internal static bool SeasonZero(JObject data, bool teams) =>
            data?["simulated"]?.Type == JTokenType.Boolean && (bool)data["simulated"] == Simulated &&
            data["season"]?.Type == JTokenType.Integer && data["season"].ToString() == "0" &&
            data["mode"]?.ToString() == (teams ? "2v2" : "1v1");

        private static bool Number(JObject data, string field, out int value)
        {
            value = 0;
            return data[field]?.Type == JTokenType.Integer && int.TryParse(data[field].ToString(), out value);
        }

        internal static RankedCard ReadCard(JObject data, bool teams = false)
        {
            if (!SeasonZero(data, teams) || !Number(data, "played", out int played) || played < 0 ||
                !Number(data, "wins", out int wins) || wins < 0 || wins > played ||
                !Number(data, "remaining", out int left) || left != Math.Max(0, RankedCard.Placements - played))
                return null;
            int tier = Array.IndexOf(RankedEmblems.Tiers, data["rank"]?.ToString());
            int elo = 0, peak = 0;
            if (left > 0)
            {
                if (tier != 0 || data["elo"]?.Type != JTokenType.Null || data["peak"]?.Type != JTokenType.Null)
                    return null;
            }
            else if (tier <= 0 || !Number(data, "elo", out elo) || !Number(data, "peak", out peak) || peak < elo)
                return null;
            return new RankedCard(tier, played, wins, elo, peak);
        }

        internal static RankedStandings Read(JObject data, bool teams = false)
        {
            if (!SeasonZero(data, teams) || data["entries"] is not JArray entries ||
                data["me"]?.Type != JTokenType.String) return null;
            string me = (string)data["me"];
            if (!Number(data, "through", out int through) || through < 0) return null;
            var board = new RankedStandings();
            foreach (var token in entries)
            {
                if (token is not JObject row || row["name"]?.Type != JTokenType.String ||
                    row["label"]?.Type != JTokenType.String) return null;
                string id = (string)row["name"];
                if (id.Length < 3 || (teams ? id[0] != 'd' : id[0] != 'w' && id[0] != 'l') || id[1] != '_' ||
                    !ulong.TryParse(id.Substring(2), out _) || board.Players.ContainsKey(id)) return null;
                var card = ReadCard(row, teams);
                if (card == null) return null;
                bool mine = id == me;
                if (!mine && card.Played < RankedCard.Placements) continue;
                var label = ((string)row["label"]).Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();
                var entry = new Entry(id, label.Length == 0 ? "Player " + id : label, card, mine);
                if (teams)
                {
                    int expected = card.Rating, number = card.Played;
                    if (row["recent"] is not JArray recent ||
                        recent.Count != Math.Min(6, Math.Max(0, card.Played - RankedCard.Placements + 1))) return null;
                    foreach (var point in recent)
                    {
                        if (point is not JArray pair || pair.Count != 2 || pair[0].Type != JTokenType.Integer ||
                            pair[1].Type != JTokenType.Integer || !int.TryParse(pair[0].ToString(), out int rating) ||
                            rating != expected || !int.TryParse(pair[1].ToString(), out int change)) return null;
                        if (number == RankedCard.Placements && change != 0) return null;
                        number--;
                        expected -= change;
                    }
                }
                board.Players.Add(id, entry);
                if (mine) board.Self = entry;
                if (card.Played >= RankedCard.Placements) board.Rows.Add(entry);
            }
            if (board.Mine == null) return null;
            // Keep the exact 2v2 order from the server before rounding half points.
            if (!teams) board.Rows.Sort((a, b) =>
            {
                int order = b.Card.Rating.CompareTo(a.Card.Rating);
                return order != 0 ? order : string.CompareOrdinal(a.Id, b.Id);
            });
            for (int i = 0; i < board.Rows.Count; i++) board.Rows[i].Position = i + 1;
            return board;
        }
    }
}
