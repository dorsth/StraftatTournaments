using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace StraftatTournaments
{
    // A single client's observations, never a rating or a receipt. Keep only
    // confirmed score changes. A recovery has a saved prefix and a new suffix.
    internal sealed class LocalMatchReport
    {
        private readonly string tag, role, prefix;
        private readonly int game;
        private string trail;
        private int h, g;
        private bool confirmed, closed;
        private readonly StringBuilder lines = new StringBuilder(1024);

        private LocalMatchReport(string build, string tag, bool host, bool second,
            bool resumed, int h, int g, string trail)
        {
            this.tag = tag;
            this.trail = trail;
            this.h = h;
            this.g = g;
            role = host ? "host" : "guest";
            game = second ? 2 : 1;
            prefix = "[Info   :Straftat Tournaments] Ranked " + build + ": ";
            if (resumed) Add("recovery agreed " + tag + " target 6");
            Add("opening score confirmed " + tag);
        }

        private void Add(string kind) => lines.Append(prefix).Append(kind)
            .AppendFormat(CultureInfo.InvariantCulture, " host {0} guest {1}\n", h, g);

        internal static LocalMatchReport Begin(string build, string tag, bool host, bool second,
            bool resumed, int h, int g, string saved)
        {
            if (tag == null || tag.Length != 16 || h < 0 || g < 0 || h >= 6 || g >= 6 ||
                (!resumed && (h != 0 || g != 0))) return null;
            foreach (char c in tag)
                if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f')) return null;
            string trail = resumed ? saved : "";
            if (trail == null || trail.Length != h + g) return null;
            int wins = 0;
            foreach (char c in trail)
                if (c == 'H') wins++;
                else if (c != 'G') return null;
            if (wins != h) return null;
            return new LocalMatchReport(build, tag, host, second, resumed, h, g, trail);
        }

        internal void Checkpoint(int host, int guest)
        {
            if (closed || (confirmed && h == host && g == guest)) return;
            if ((!confirmed && (h != host || g != guest)) || Math.Max(host, guest) >= 6 ||
                (trail = RankedRounds.Advance(trail, host, guest)) == RankedRounds.Missing)
            {
                closed = true;
                return;
            }
            h = host;
            g = guest;
            confirmed = true;
            Add("checkpoint " + tag);
        }

        internal bool WriteCompleted(string root, string currentTag, int host, int guest, string rounds)
        {
            if (closed || !confirmed || tag != currentTag) return false;
            closed = true;
            if (Math.Max(host,guest) != 6 || Math.Min(host,guest) < 0 || host == guest ||
                rounds == RankedRounds.Missing || RankedRounds.Advance(trail, host, guest) != rounds)
                return false;
            h = host;
            g = guest;
            Add("local result " + tag + " role " + role + " target 6");
            lines.Append(prefix).Append("rounds ").Append(tag).Append(" role ").Append(role)
                 .Append(" game ").Append(game).Append(' ').Append(rounds).Append('\n');

            // Never overwrite an earlier observation. A partial write cannot be imported.
            Directory.CreateDirectory(root);
            string dest = Path.Combine(root, tag + "-" + role + ".txt");
            if (File.Exists(dest)) return false;
            string temp = dest + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, lines.ToString(), new UTF8Encoding(false));
                File.Move(temp, dest);
                return true;
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
