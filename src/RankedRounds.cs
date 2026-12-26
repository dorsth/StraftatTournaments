namespace StraftatTournaments
{
    // One character per confirmed round, in host/guest order. This local
    // evidence never changes a score or authorizes an award.
    internal static class RankedRounds
    {
        internal const string Drill = "drill", Missing = "incomplete";

        internal static string Advance(string prior, int host, int guest)
        {
            if (prior == Drill || prior == Missing) return prior;
            if (prior == null || prior.Length > 10 || host < 0 || guest < 0 ||
                host > 6 || guest > 6 || (host == 6 && guest == 6)) return Missing;
            int h = 0, g = 0;
            foreach (char winner in prior)
            {
                if (winner == 'H') h++;
                else if (winner == 'G') g++;
                else return Missing;
            }
            if (h >= 6 || g >= 6) return Missing;
            if (host == h && guest == g) return prior;
            if (host == h + 1 && guest == g) return prior + "H";
            if (host == h && guest == g + 1) return prior + "G";
            return Missing;
        }
    }
}
