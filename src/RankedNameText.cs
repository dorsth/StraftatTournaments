// Straftat Tournaments - a STRAFTAT mod (BepInEx 5).

using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;

namespace StraftatTournaments
{
    // The ranks a player shows under their name. Another player writes theirs into the Steam lobby and can fake it,
    // so ratings and matchmaking never read this.
    internal readonly struct NameplateRanks
    {
        internal readonly int Solo, Duo;
        internal NameplateRanks(int solo, int duo) { Solo = solo; Duo = duo; }
        internal static readonly NameplateRanks Missing = new(-1, -1);

        private static char Code(int tier) => tier >= 0 && tier < RankedEmblems.Tiers.Length ? (char)('0' + tier) : '-';
        private static int Tier(char c) => c >= '0' && c < '0' + RankedEmblems.Tiers.Length ? c - '0' : -1;
        internal string Encode() => new string(new[] { Code(Solo), Code(Duo) });
        internal static NameplateRanks Decode(string data) => data?.Length == 2
            ? new NameplateRanks(Tier(data[0]), Tier(data[1])) : Missing;

        internal NameplateRanks WithMatch(bool duo, int tier) =>
            duo ? new NameplateRanks(Solo, tier) : new NameplateRanks(tier, Duo);

        private static string Line(string mode, int tier)
        {
            // Most players in an ordinary lobby have no rank, so Unranked (0) gets no line.
            if (tier <= 0 || tier >= RankedEmblems.Tiers.Length) return "";
            string ink = ColorUtility.ToHtmlStringRGB(RankedEmblems.Ink(tier));
            return "\n" + mode + " <color=#" + ink + ">" + RankedEmblems.Tiers[tier] + "</color>";
        }

        internal bool Both => Solo > 0 && Duo > 0;
        internal string Lines() => Line("1v1", Solo) + Line("2v2", Duo);
    }

    // Changes only what is drawn: the text of the row stays the plain name.
    internal sealed class RankedNameText : ITextPreprocessor
    {
        internal readonly ITextPreprocessor Previous;
        internal readonly NameplateRanks Ranks;
        private readonly string _suffix;
        private string _input, _output;

        internal RankedNameText(ITextPreprocessor previous, NameplateRanks ranks)
        {
            Previous = previous;
            Ranks = ranks;
            string lines = ranks.Lines();
            _suffix = lines.Length == 0 ? "" : "<size=62%><nobr>" + lines + "</nobr></size>";
        }

        // Mods like LobbyRank write a line such as "#125 (4321)" under the name. With both there is no room,
        // so ours takes its place, but only for a player who has a rank here.
        private static readonly Regex OldRanks = new(
            @"^\s*(?:(?:1v1|2v2)\s+(?:#\s*\d+|Unavailable)|[#~!]\d+\s*\(\d+\))\s*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Tags = new("<[^>\r\n]+>");
        private static readonly Regex TrailingSize = new(@"(?:<size=[^>]+>)+$", RegexOptions.IgnoreCase);

        public string PreprocessText(string text)
        {
            if (Previous != null) text = Previous.PreprocessText(text);
            if (string.IsNullOrEmpty(text) || _suffix.Length == 0) return text;
            if (text == _input) return _output;
            _input = text;
            if (text.IndexOf('\n') >= 0 || text.Contains("<br>"))
            {
                string formatted = text.Replace("<br>", "\n").TrimEnd();
                int split = formatted.LastIndexOf('\n');
                for (int i = 0; i < 2 && split > 0; i++)
                {
                    if (!OldRanks.IsMatch(Tags.Replace(formatted.Substring(split + 1), ""))) break;
                    formatted = TrailingSize.Replace(formatted.Substring(0, split).TrimEnd('\r'), "");
                    text = formatted;
                    split = formatted.LastIndexOf('\n');
                }
            }
            return _output = text + _suffix;
        }
    }
}
