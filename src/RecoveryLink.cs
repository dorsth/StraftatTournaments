using System;
using System.Globalization;

namespace StraftatTournaments
{
    // Both players must actively ask to recover the same checkpoint. Echoing
    // a fresh challenge keeps delayed packets from consenting on either side.
    internal sealed class RecoveryLink
    {
        private readonly RecoveryTicket ticket;
        private readonly string fingerprint;
        private readonly Guid challenge = Guid.NewGuid();
        private Guid peer;
        internal Guid Challenge => peer;

        internal RecoveryLink(RecoveryTicket ticket, string fingerprint)
        {
            this.ticket = ticket;
            this.fingerprint = fingerprint;
        }

        internal string Packet(ulong lobby) =>
            $"{fingerprint}|{challenge:N}|{peer:N}|{(ticket.Host ? lobby : 0)}|{(ticket.SawDisconnect ? 1 : 0)}";

        internal bool Receive(ulong sender, string packet, double now, out ulong lobby)
        {
            lobby = 0;
            if (!ticket.Valid(ticket.Owner, sender, ticket.Pool, now) ||
                packet == null || packet.Length > 180) return false;
            var parts = packet.Split('|');
            // At least one client must have timed the interruption. Two old
            // pre-crash files alone cannot establish a recovery window.
            if (parts.Length != 5 || parts[0] != fingerprint ||
                (parts[4] != "1" && (parts[4] != "0" || !ticket.SawDisconnect)) ||
                !Guid.TryParseExact(parts[1], "N", out var other) || other == Guid.Empty ||
                !Guid.TryParseExact(parts[2], "N", out var echo) ||
                !ulong.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out ulong id) ||
                (ticket.Host && id != 0) || (echo != Guid.Empty && echo != challenge)) return false;
            peer = other;
            if (echo != challenge || !ticket.Host && id == 0) return false;
            lobby = id;
            return true;
        }
    }
}
