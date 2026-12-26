using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace StraftatTournaments
{
    // SetSyncValues runs on the host. FishNet adds the player to both local
    // collections later, when the host receives its own observer message.
    internal static class LobbySlots
    {
        private static readonly Dictionary<int, ClientInstance> Pending = new Dictionary<int, ClientInstance>();
        private static SteamLobby _room;
        private static ulong _id;

        internal static void Reset()
        {
            Pending.Clear();
            _room = null;
            _id = 0;
        }

        internal static bool Begin(SteamLobby room, ClientInstance player)
        {
            if (!ReferenceEquals(_room, room) || _id != room.CurrentLobbyID)
            {
                Pending.Clear();
                _room = room;
                _id = room.CurrentLobbyID;
            }
            foreach (var p in Pending.Values)
                if (ReferenceEquals(player, p)) return false;
            foreach (var p in ClientInstance.playerInstances.Values)
                if (ReferenceEquals(player, p)) return false;
            return true;
        }

        internal static void CountPending(ref int playing, ref int watching)
        {
            foreach (int id in Pending.Keys)
                if (id >= 4) watching++; else playing++;
        }

        // The native loop still owns address validation, the capacity check,
        // rejection and every subsequent use of the chosen ID.
        internal static bool Busy(Dictionary<int, ClientInstance> live, int id, ClientInstance player)
        {
            if (live.ContainsKey(id) || Pending.ContainsKey(id)) return true;
            if (_room != null && id < _room.maxPlayers) Pending.Add(id, player);
            return false;
        }

        internal static int TournamentSlot(ClientInstance player, bool spectator)
        {
            int id = spectator ? 4 : 0;
            while (ClientInstance.playerInstances.ContainsKey(id) || Pending.ContainsKey(id)) id++;
            Pending.Add(id, player);
            return id;
        }

        // Check at Ranked handoff and start. A stale entry in either collection must
        // not count toward the required two or four ready players.
        internal static bool Complete(SteamLobby room, int size)
        {
            var live = ClientInstance.playerInstances;
            if (room == null || room.players == null || room.players.Count != size || live.Count != size) return false;
            if (Pending.Count != 0 && ReferenceEquals(_room, room) && _id == room.CurrentLobbyID) return false;
            for (int id = 0; id < size; ++id)
            {
                if (!live.TryGetValue(id, out var p) || p == null || p.PlayerId != id) return false;
                var obj = p.NetworkObject;
                if (obj == null || !room.players.Contains(obj)) return false;
            }
            return true;
        }

        // Run before either List.Add or Dictionary.Add. Never renumber a player
        // on a guest. All peers must use the ID chosen by the host.
        internal static bool Register(ClientInstance __instance, int __2)
        {
            int id = __2;
            var live = ClientInstance.playerInstances;
            if (__instance == null || id < 0) return false;
            if (__instance.IsServer)
            {
                if (!ReferenceEquals(_room, SteamLobby.Instance) || _room == null || _id != _room.CurrentLobbyID ||
                    !Pending.TryGetValue(id, out var expected) || !ReferenceEquals(expected, __instance))
                    return false;
                Pending.Remove(id);
            }
            if (live.TryGetValue(id, out var other))
            {
                if (!ReferenceEquals(other, __instance))
                    TournamentPlugin.Log.LogWarning($"Lobby slot {id} already occupied. Ignored conflicting registration.");
                return false;
            }
            foreach (var p in live.Values)
                if (ReferenceEquals(p, __instance)) return false;
            return true;
        }

        internal static void Release(ClientInstance __instance)
        {
            foreach (var pair in Pending)
                if (ReferenceEquals(__instance, pair.Value))
                {
                    Pending.Remove(pair.Key);
                    return;
                }
        }

        internal static bool RemoveOwner(Dictionary<int, ClientInstance> live, int id, ClientInstance player) =>
            live.TryGetValue(id, out var current) && ReferenceEquals(player, current) && live.Remove(id);

        internal static void DisconnectOwner(GameManager game, int id, ClientInstance player)
        {
            if (ClientInstance.playerInstances.TryGetValue(id, out var current) && ReferenceEquals(player, current))
                game.PlayerDisconnected(id);
        }

        // Keep the rest of OnDisable intact (voice, lobby UI, transport and local exit).
        private static void Wrap(List<CodeInstruction> code, MethodInfo original, string replacement)
        {
            var call = code.Single(i => i.Calls(original));
            var self = new CodeInstruction(OpCodes.Ldarg_0);
            self.labels.AddRange(call.labels);
            call.labels.Clear();
            code.Insert(code.IndexOf(call), self);
            call.opcode = OpCodes.Call;
            call.operand = typeof(LobbySlots).GetMethod(replacement, BindingFlags.Static | BindingFlags.NonPublic);
        }

        internal static IEnumerable<CodeInstruction> Assign(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            Wrap(code, Pending.GetType().GetMethod("ContainsKey"), nameof(Busy));
            return code;
        }

        internal static IEnumerable<CodeInstruction> Disable(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            Wrap(code, typeof(GameManager).GetMethod("PlayerDisconnected", new[] { typeof(int) }), nameof(DisconnectOwner));
            Wrap(code, Pending.GetType().GetMethod("Remove", new[] { typeof(int) }), nameof(RemoveOwner));
            return code;
        }
    }
}
