// Straftat Tournaments - a STRAFTAT mod (BepInEx 5).

using System;

namespace StraftatTournaments
{
    // Keep the values received from the server separate from their display text.
    internal sealed class RankedCard
    {
        internal const int Placements = 5;
        private static readonly int[] Promotions = { 860, 1000, 1120, 1210, 1250 };

        // The game receives peak Elo, but no historical Crowned standings.
        internal static int PlacementTier(int elo)
        {
            int tier = 1;
            while (tier <= Promotions.Length && elo >= Promotions[tier - 1]) tier++;
            return tier;
        }

        // Use the awarded tier even in the demotion buffer. Crowned has no fixed Elo target.
        internal int? ProgressPercent()
        {
            if (Played < Placements || Tier < 1 || Tier > Promotions.Length) return null;
            int start = Tier == 1 ? 0 : Promotions[Tier - 2];
            int target = Promotions[Tier - 1];
            // Half-point 2v2 ratings can round up before promotion.
            if (Rating <= start) return 0;
            return Rating >= target ? 99 : (Rating - start) * 100 / (target - start);
        }

        internal static readonly RankedCard Pending = new();
        internal readonly int Tier, PeakTier, Played, Wins, Rating;
        internal readonly string Elo, Peak, Record, WinRate;

        private RankedCard()
        {
            Record = WinRate = "—";
        }

        internal RankedCard(int tier, int played, int wins, int elo, int peak)
        {
            Tier = tier;
            Played = played;
            Wins = wins;
            if (played >= Placements)
            {
                Rating = elo;
                PeakTier = peak == elo ? tier : Math.Max(tier, PlacementTier(peak));
                Elo = elo.ToString();
                Peak = peak.ToString();
            }
            Record = $"{wins}W {played - wins}L";
            WinRate = played == 0 ? "—" : Math.Round(100d * wins / played, MidpointRounding.AwayFromZero) + "%";
        }
    }
}
