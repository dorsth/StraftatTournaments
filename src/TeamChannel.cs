using System;
using System.Text;

namespace StraftatTournaments
{
    // Steam supplies the sender. The payload names only the room and contains plain text.
    internal sealed class TeamChannel
    {
        internal const int Header = 24, MaxBytes = Header + 500 * 3;
        private static readonly UTF8Encoding Utf8 = new(false, true);
        private readonly byte[] _header = new byte[Header];
        internal readonly ulong Peer;
        private readonly double[] _recent = new double[9];
        private int _next;

        internal TeamChannel(DuoRoster roster, ulong self, string pair, ulong lobby)
            : this(roster.Teammate(self),pair,lobby) { }

        private
        TeamChannel(ulong teammate, string pair, ulong lobby)
        {
            Peer = teammate;
            if (Peer == 0 || lobby == 0 || !Guid.TryParseExact(pair, "D", out Guid game) || game == Guid.Empty)
                throw new ArgumentException("Missing 2v2 teammate or room");
            game.ToByteArray().CopyTo(_header, 0);
            BitConverter.GetBytes(lobby).CopyTo(_header, 16);
            Array.Fill(_recent, double.NegativeInfinity);
        }

        private static bool Plain(string line)
        {
            if (string.IsNullOrWhiteSpace(line) || line.Length > 500) return false;
            foreach (char c in line)
                if (char.IsControl(c) || c is '<' or '>' or '\u2028' or '\u2029') return false;
            return true;
        }

        internal byte[] Pack(string text)
        {
            if (!Plain(text)) return null;
            try
            {
                var data = new byte[Header + Utf8.GetByteCount(text)];
                _header.CopyTo(data, 0);
                Utf8.GetBytes(text, 0, text.Length, data, Header);
                return data;
            }
            catch (EncoderFallbackException) { return null; }
        }

        internal string Read(ulong sender, byte[] data, int size, double now)
        {
            if (sender != Peer || size <= Header || size > MaxBytes || data == null || size > data.Length ||
                now - _recent[_next] < 5) return null;
            for (int i = 0; i < Header; i++)
                if (data[i] != _header[i]) return null;
            string text;
            try { text = Utf8.GetString(data, Header, size - Header); }
            catch (DecoderFallbackException) { return null; }
            if (!Plain(text)) return null;
            _recent[_next] = now;
            _next = (_next + 1) % _recent.Length;
            return text;
        }
    }
}
