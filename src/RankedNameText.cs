// Straftat Tournaments - a STRAFTAT mod (BepInEx 5).

using System;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;

namespace StraftatTournaments
{
    // Cosmetic Steam member data only. Never use advertised tiers for ratings or matchmaking.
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
            if (tier < 0 || tier >= RankedEmblems.Tiers.Length) return "";
            string ink = ColorUtility.ToHtmlStringRGB(RankedEmblems.Ink(tier));
            return "\n" + mode + " <color=#" + ink + ">" + RankedEmblems.Tiers[tier] + "</color>";
        }

        internal string Lines() => Line("1v1", Solo) + Line("2v2", Duo);
    }

    // Only the rendered TMP string changes. The name used by Steam, chat and logs stays intact.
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

        // A stats plugin may append its own numeric ranks asynchronously after SetPlayerValues.
        // Only replace trailing rank lines. Keep the original styled name and any stat header.
        private static readonly Regex OldRanks = new(
            @"^\s*(?:(?:1v1|2v2)\s+(?:#\s*\d+|Unavailable)|[#~!]\d+\s*\(\d+\))\s*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Tags = new("<[^>\r\n]+>");
        private static readonly Regex TrailingSize = new(@"(?:<size=[^>]+>)+$", RegexOptions.IgnoreCase);

        public string PreprocessText(string text)
        {
            if (Previous != null) text = Previous.PreprocessText(text);
            if (string.IsNullOrEmpty(text)) return text;
            if (text == _input) return _output;
            _input = text;
            if (text.IndexOf('\n') >= 0 || text.Contains("<br>"))
            {
                // Ignore trailing blank lines only if a numeric suffix actually matches.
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
