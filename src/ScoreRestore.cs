using System;

namespace StraftatTournaments
{
    // One instance per authorized recovery attempt. No Harmony hooks.
    // Resolve team IDs from the original accounts after teams have initialized.
    internal sealed class ScoreRestore
    {
        private readonly Guid match;
        private readonly int hostWins, guestWins;
        private bool consumed;

        internal ScoreRestore(Guid match, int target, int hostWins, int guestWins)
        {
            if (match == Guid.Empty || (target != 2 && target != 6) ||
                Math.Min(hostWins, guestWins) < 0 || Math.Max(hostWins, guestWins) >= target)
                throw new ArgumentException("Expected an unfinished ranked match");
            this.match = match;
            this.hostWins = hostWins;
            this.guestWins = guestWins;
        }

        // Run once on the verified host after the native reset and before play.
        // Abort on partial write or unexpected points. Never clear a live score.
        internal bool Apply(Guid id, bool authorizedHost, int hostTeam, int guestTeam,
                            Func<int,int> read, Action<int,int> add)
        {
            if (!authorizedHost || consumed || match != id || hostTeam < 0 || guestTeam < 0 ||
                hostTeam == guestTeam || read(hostTeam) != 0 || read(guestTeam) != 0) return false;
            consumed = true;
            if (hostWins > 0) add(hostTeam, hostWins);
            if (guestWins > 0) add(guestTeam, guestWins);
            return read(hostTeam) == hostWins && read(guestTeam) == guestWins;
        }

    }
}
