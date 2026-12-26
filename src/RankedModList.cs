using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace StraftatTournaments
{
    // Only the in-memory BepInEx registry. Never enumerate files or send install paths.
    internal static class RankedModList
    {
        internal static string Encode(IEnumerable<KeyValuePair<string, string>> plugins, Func<string, string> cachedPrint)
        {
            var entries = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            bool partial = false;
            foreach (var plugin in plugins)
            {
                string file = Path.GetFileNameWithoutExtension(plugin.Key)?.Trim();
                string name = plugin.Value?.Trim();
                if (!Valid(file))
                {
                    partial = true;
                    if (!Valid(name)) continue;
                    file = name;
                }
                if (!string.IsNullOrEmpty(name) && !Valid(name)) partial = true;
                string label = Valid(name) && !string.Equals(file, name, StringComparison.OrdinalIgnoreCase)
                    ? file + "|" + name : file;
                string fp = cachedPrint(plugin.Key);
                entries.Add(fp?.Length == 16 ? label + "@" + fp : label);
            }
            var result = new StringBuilder("1");
            int count = 0;
            foreach (string entry in entries)
            {
                if (++count > 64 || result.Length + 1 + entry.Length > 2048) { partial = true; break; }
                result.Append(';').Append(entry);
            }
            if (partial) result[0] = 'P';
            return result.ToString();
        }

        private static bool Valid(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length > 64) return false;
            foreach (char c in value)
                if (!(c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z' || c >= '0' && c <= '9'
                    || " ._+-()".IndexOf(c) >= 0)) return false;
            return true;
        }
    }
}
