using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace StraftatTournaments
{
    // Encrypted score and original match references, never a session or Steam ticket.
    internal sealed class CrashCheckpoint
    {
        private static readonly byte[] Context = Encoding.ASCII.GetBytes("STRAFTAT Ranked D48 recovery");
        private readonly string path;
        private Task pending = Task.CompletedTask;
        private bool saved;
        internal const int Window = 90;

        internal CrashCheckpoint(string directory)
        {
            path = Path.Combine(directory, "ranked-d48.recover");
        }

        // Called from Unity only on a confirmed score, disconnect or clear.
        // Serialize work in event order without waiting on IO in the game.
        internal Task Store(RecoveryTicket ticket, DateTime utc)
        {
            if (!saved && ticket == null) return pending;
            saved = ticket != null;
            return pending = pending.ContinueWith(previous =>
            {
                if (previous.IsFaulted) _ = previous.Exception;
                if (ticket == null) Clear();
                else Write(ticket, utc);
            }, TaskScheduler.Default);
        }

        internal Exception Error => pending.Exception?.GetBaseException();

        private void Write(RecoveryTicket ticket, DateTime utc)
        {
            using var data = new MemoryStream();
            using var writer = new BinaryWriter(data);
            writer.Write(utc.Ticks);
            writer.Write(ticket.Owner);
            writer.Write(ticket.Opponent);
            writer.Write(ticket.Pool);
            writer.Write(ticket.Tag);
            writer.Write(ticket.Target);
            writer.Write(ticket.Mine);
            writer.Write(ticket.Theirs);
            writer.Write(ticket.Second);
            writer.Write(ticket.Host);
            writer.Write(ticket.SawDisconnect);
            writer.Write(ticket.Rounds);
            writer.Write(ticket.Binding);
            writer.Write(ticket.Cycle);
            writer.Flush();
            var bytes = ProtectedData.Protect(data.ToArray(), Context, DataProtectionScope.CurrentUser);
            string temp = path + ".tmp";
            File.WriteAllBytes(temp, bytes);
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }

        // Read once on relaunch. A score alone cannot date the crash. Only
        // the peer who saw the disconnect can authorize a return in that case.
        internal RecoveryTicket Take(ulong account, DateTime utc, double now)
        {
            if (account == 0 || !pending.IsCompleted || saved || !File.Exists(path)) return null;
            try
            {
                if (new FileInfo(path).Length > 4096) throw new InvalidDataException();
                var bytes = ProtectedData.Unprotect(File.ReadAllBytes(path), Context, DataProtectionScope.CurrentUser);
                using var data = new MemoryStream(bytes);
                using var reader = new BinaryReader(data);
                var saved = new DateTime(reader.ReadInt64(), DateTimeKind.Utc);
                double age = (utc - saved).TotalSeconds;
                ulong owner = reader.ReadUInt64(), opponent = reader.ReadUInt64();
                string pool = reader.ReadString(), tag = reader.ReadString();
                int target = reader.ReadInt32(), mine = reader.ReadInt32(), theirs = reader.ReadInt32();
                bool second = reader.ReadBoolean(), host = reader.ReadBoolean(), witnessed = reader.ReadBoolean();
                if (age < 0 || age >= (witnessed ? Window : 1800)) return null;
                string rounds = reader.ReadString();
                if (rounds.Length > 10) return null;
                string binding = reader.ReadString();
                int cycle = reader.ReadInt32();
                if (binding.Length > 160) return null;
                var t = new RecoveryTicket(owner, opponent, pool, tag, target, mine, theirs, second,
                    host, now + Window - (witnessed ? age : 0), witnessed, rounds, binding, cycle);
                if (data.Position != data.Length || t.Pool.Length != 64 || t.Tag.Length != 16 ||
                    !t.Valid(account, t.Opponent, t.Pool, now)) return null;
                return t;
            }
            finally { Clear(); }
        }

        private void Clear()
        {
            File.Delete(path);
            File.Delete(path + ".tmp");
        }
    }
}
