using System;

namespace StraftatTournaments
{
    // One speaker per room. Steam authenticates the sender. The match and Steam lobby
    // together distinguish recovery, rematches and delayed packets from earlier games.
    internal sealed class TeamVoiceBuffer
    {
        internal const int Rate = 24000, Header = 28, MaxPayload = 8192;
        internal readonly ulong Peer;
        internal readonly byte[] Outgoing = new byte[Header + MaxPayload];
        internal readonly byte[] Incoming = new byte[Header + MaxPayload];
        // Only a valid teammate packet needs decoder storage. The mixer callback is
        // registered after the first enqueue, so it never creates either buffer.
        private byte[] _decoded;
        private float[] _audio;
        internal byte[] Decoded => _decoded ??= new byte[Rate];
        private int _sent, _received, _head, _count;

        internal TeamVoiceBuffer(DuoRoster roster, ulong me, string pair, ulong lobby)
        {
            Peer = roster.Teammate(me);
            if (Peer == 0 || Peer == me || lobby == 0 || !Guid.TryParseExact(pair, "D", out var id) || id == Guid.Empty)
                throw new ArgumentException("Missing teammate or match");
            id.ToByteArray().CopyTo(Outgoing, 0);
            BitConverter.GetBytes(lobby).CopyTo(Outgoing, 16);
        }

        internal int Pack(byte[] data)
        {
            if (data == null || data.Length == 0 || data.Length > MaxPayload) return 0;
            int n = ++_sent;
            for (int i = 0; i < 4; i++) Outgoing[24 + i] = (byte)(n >> (8 * i));
            Buffer.BlockCopy(data, 0, Outgoing, Header, data.Length);
            return Header + data.Length;
        }

        internal int Unpack(ulong sender, int size)
        {
            if (sender != Peer || size <= Header || size > Incoming.Length) return 0;
            for (int i = 0; i < 24; i++)
                if (Incoming[i] != Outgoing[i]) return 0;
            int n = Incoming[24] | Incoming[25] << 8 | Incoming[26] << 16 | Incoming[27] << 24;
            if (n <= _received) return 0;
            _received = n;
            Buffer.BlockCopy(Incoming, Header, Incoming, 0, size - Header);
            return size - Header;
        }

        // Unity reads on its mixer thread. No Steam/Unity calls, logging or allocation inside the lock.
        internal void Enqueue(int bytes)
        {
            if (bytes <= 0 || bytes > Decoded.Length || (bytes & 1) != 0) return;
            _audio ??= new float[Rate / 2];
            lock (_audio)
            {
                // After a hitch discard old speech instead of building up playback latency.
                if (_count + bytes / 2 > _audio.Length) _count = 0;
                int tail = (_head + _count) % _audio.Length;
                for (int i = 0; i < bytes; i += 2)
                {
                    _audio[tail] = (short)(_decoded[i] | _decoded[i + 1] << 8) / 32768f;
                    if (++tail == _audio.Length) tail = 0;
                }
                _count += bytes / 2;
            }
        }

        internal void Read(float[] samples)
        {
            if (_audio == null) { Array.Clear(samples, 0, samples.Length); return; }
            lock (_audio)
            {
                int take = Math.Min(_count, samples.Length);
                int first = Math.Min(take, _audio.Length - _head);
                Array.Copy(_audio, _head, samples, 0, first);
                if (first < take) Array.Copy(_audio, 0, samples, first, take - first);
                _head = (_head + take) % _audio.Length;
                _count -= take;
                if (take < samples.Length) Array.Clear(samples, take, samples.Length - take);
            }
        }

        internal void Clear()
        {
            if (_audio == null) return;
            lock (_audio) _count = 0;
        }
    }
}
