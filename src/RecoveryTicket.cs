namespace StraftatTournaments
{
    // Preserve the original Steam roles and opponent across a relaunch.
    internal sealed class RecoveryTicket
    {
        internal readonly ulong Owner, Opponent;
        internal readonly string Pool, Tag, Rounds, Binding;
        internal readonly int Target, Mine, Theirs, Cycle;
        internal readonly bool Second, Host, SawDisconnect;
        internal readonly double Expires;

        internal string Checkpoint => $"D26|{Tag}|{Pool}|{Target}|{Second}|" +
            (Host ? $"{Owner}|{Opponent}|{Mine}|{Theirs}" : $"{Opponent}|{Owner}|{Theirs}|{Mine}");

        internal RecoveryTicket(ulong owner, ulong opponent, string pool, string tag, int target,
            int mine, int theirs, bool second, bool host, double expires, bool sawDisconnect, string rounds,
            string binding = "", int cycle = 0)
        {
            Owner=owner; Opponent=opponent; Pool=pool; Tag=tag; Target=target;
            Mine=mine; Theirs=theirs; Second=second; Host=host; Expires=expires;
            SawDisconnect = sawDisconnect; Rounds = rounds;
            Binding = binding;
            Cycle = cycle;
        }

        internal bool Valid(ulong me, ulong peer, string pool, double now) =>
            me != 0 && peer != 0 && me != peer && Owner == me && Opponent == peer &&
            Pool == pool && !string.IsNullOrEmpty(Pool) && !string.IsNullOrEmpty(Tag) &&
            now < Expires && Cycle >= 0 && Target == 6 && Mine >= 0 && Theirs >= 0 &&
            Mine < Target && Theirs < Target;
    }
}
