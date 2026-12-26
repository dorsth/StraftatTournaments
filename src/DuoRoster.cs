using System;
using Newtonsoft.Json.Linq;

namespace StraftatTournaments
{
    // Server team numbers are one-based. FishNet uses zero-based team IDs.
    internal sealed class DuoRoster
    {
        internal const int Size = 4;
        private readonly ulong[] _players = new ulong[Size];
        private readonly int[] _teams = new int[Size];
        internal readonly ulong Host;

        private DuoRoster(ulong host) => Host = host;

        internal int Team(ulong steam)
        {
            int slot = Array.IndexOf(_players, steam);
            return slot < 0 ? -1 : _teams[slot];
        }

        internal ulong Teammate(ulong self)
        {
            int team = Team(self);
            for (int i = 0; i < Size; i++)
                if (team >= 0 && _teams[i] == team && _players[i] != self) return _players[i];
            return 0;
        }

        internal bool AddMember(ulong steam, ref int seen)
        {
            int slot = Array.IndexOf(_players, steam);
            if (slot < 0 || (seen & (1 << slot)) != 0) return false;
            seen |= 1 << slot;
            return true;
        }

        internal bool Observe(ulong steam, int nativeTeam, ref int seen, JArray report)
        {
            if (nativeTeam != Team(steam) || !AddMember(steam, ref seen)) return false;
            report?.Add(new JObject { ["steam"] = steam.ToString(), ["team"] = nativeTeam + 1 });
            return true;
        }

        internal static string FinalScore(int a, int b, int target) =>
            target > 0 && Math.Max(a, b) == target && Math.Min(a, b) >= 0 && Math.Min(a, b) < target
                ? $"team 1 {a}, team 2 {b}" : null;

        internal static JObject ReadyBody(string search, string pair, string lobby, JArray members) =>
            new JObject { ["search"] = search, ["pair"] = pair, ["lobby"] = lobby, ["members"] = members };

        private static bool Account(JToken token, out ulong id)
        {
            id = 0;
            return token?.Type == JTokenType.String && ulong.TryParse((string)token, out id) &&
                id.ToString() == (string)token && (id >> 32) == 0x01100001 && (uint)id != 0;
        }

        internal static DuoRoster Read(JObject reply, ulong self)
        {
            if (reply == null || !Account(reply["host"], out ulong host) ||
                !(reply["members"] is JArray rows) || rows.Count != Size ||
                !JToken.DeepEquals(reply["role"], new JValue(host == self ? "host" : "guest"))) return null;
            var roster = new DuoRoster(host);
            int second = 0;
            for (int i = 0; i < Size; i++)
            {
                if (!(rows[i] is JObject member) || !Account(member["steam"], out ulong id) ||
                    roster.Team(id) >= 0 || member["team"]?.Type != JTokenType.Integer) return null;
                string number = member["team"].ToString();
                if (number != "1" && number != "2") return null;
                roster._players[i] = id;
                roster._teams[i] = number == "1" ? 0 : 1;
                second += roster._teams[i];
            }
            return second == 2 && roster.Team(self) >= 0 && roster.Team(host) >= 0 ? roster : null;
        }

        internal bool Same(DuoRoster other)
        {
            if (other == null || other.Host != Host) return false;
            for (int i = 0; i < Size; i++)
                if (other.Team(_players[i]) != _teams[i]) return false;
            return true;
        }

        internal static bool Pool(JObject data, out string playlist, out string swapper)
        {
            var pool = (data?["pools"] as JObject)?["2v2"] as JObject;
            playlist = ((pool?["playlist"] as JObject)?["code"] as JValue)?.Value as string;
            swapper = ((pool?["swapper"] as JObject)?["code"] as JValue)?.Value as string;
            return !string.IsNullOrWhiteSpace(playlist) && !string.IsNullOrWhiteSpace(swapper);
        }
    }
}
