// Straftat Tournaments - a STRAFTAT mod (BepInEx 5). Dorsth was here.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.LowLevel;

namespace StraftatTournaments
{
    /// <summary>
    /// What else is in the game, for the match log:
    ///
    /// - mods: every BepInEx mod loaded, its id, name, version, file (inside the plugins folder) and a fingerprint of
    ///   that file, so a changed copy of a known mod stands out
    /// - hooks: every mod that changes the game's aiming or shooting code (the player's look and movement, the guns,
    ///   the camera, raycasts, mouse input), with the code it changes. This mod's own hooks are left out.
    /// - code: every piece of code in the game that isn't the game's, Unity's, .NET's or BepInEx's own, with where it
    ///   was loaded from (the plugins folder, somewhere else, or no file at all). Code put into the game from outside
    ///   BepInEx shows up here (Harmony's own made-on-the-fly helpers, HarmonyDTFAssembly and the like, aren't that).
    ///   No full paths, nothing else from the computer.
    ///
    /// - outsideCode: for each piece of code from outside BepInEx, what's in it: its classes (the file name can be
    ///   made up, the names inside usually aren't), which of them are running in the game right now and how many
    ///   of each, and what of it the game calls every frame. Looked up once, when the match ends, and only when
    ///   there is code from outside.
    ///
    /// The fingerprints are worked out once per game, in the background when the game starts.
    /// </summary>
    internal static class MatchLogCode
    {
        private static readonly string[] AimTypes = { "FirstPersonController", "Weapon", "Gun", "Shotgun", "Minigun", "ChargeGun", "BeamGun",
            "LargeRaycastGun", "MeleeWeapon", "Crosshair", "Camera", "Physics", "Input", "Transform", "PlayerPickup", "Settings", "PlayerHealth" };
        private const int Max = 80;

        private static readonly Dictionary<string, string> Prints = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static bool _warmed;

        internal static void Warm()
        {
            if (_warmed) return;
            _warmed = true;
            var paths = new List<string>();
            try
            {
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                    try { if (!a.IsDynamic && !string.IsNullOrEmpty(a.Location)) paths.Add(a.Location); } catch (System.Exception ex) { TournamentPlugin.WarnOnce("MatchLogCode.Warm", ex); }
            }
            catch { return; }
            RankedClient.PrepareModPrints();
            WarmFiles(paths);
        }

        internal static JArray Mods()
        {
            var list = new JArray();
            string plugins = Norm(Paths.PluginPath);
            try
            {
                foreach (var kv in Chainloader.PluginInfos)
                {
                    if (list.Count >= Max) break;
                    var info = kv.Value;
                    string loc = info?.Location ?? "";
                    string l = Norm(loc);
                    list.Add(new JObject
                    {
                        ["id"] = kv.Key,
                        ["name"] = info?.Metadata?.Name ?? "",
                        ["version"] = info?.Metadata?.Version?.ToString() ?? "",
                        ["file"] = l.StartsWith(plugins, StringComparison.OrdinalIgnoreCase) ? l.Substring(plugins.Length).TrimStart('/') : Path.GetFileName(l),
                        ["fingerprint"] = Fingerprint(loc),
                    });
                }
            }
            catch (Exception e) { list.Add(new JObject { ["error"] = e.GetType().Name }); }
            return list;
        }

        internal static JArray Hooks()
        {
            var list = new JArray();
            try
            {
                foreach (MethodBase m in Harmony.GetAllPatchedMethods())
                {
                    if (list.Count >= Max) break;
                    Type t = m?.DeclaringType;
                    if (t == null || !IsAimType(t)) continue;
                    var info = Harmony.GetPatchInfo(m);
                    if (info == null) continue;
                    var owners = new SortedSet<string>(StringComparer.Ordinal);
                    var files = new SortedSet<string>(StringComparer.Ordinal);
                    Add(owners, files, info.Prefixes); Add(owners, files, info.Postfixes); Add(owners, files, info.Transpilers); Add(owners, files, info.Finalizers);
                    if (owners.Count == 0) continue;
                    // the fingerprints of the files the hooks are in ("no file" for code put in from outside), so
                    // strafth.com can tell a hook from a mod on Thunderstore from one that isn't
                    list.Add(new JObject { ["method"] = t.Name + "." + m.Name, ["mods"] = new JArray(owners), ["files"] = new JArray(files) });
                }
            }
            catch (Exception e) { list.Add(new JObject { ["error"] = e.GetType().Name }); }
            return list;
        }

        internal static bool IsOutside(JObject o)
        {
            string from = (string)o["from"] ?? "";
            return from == "no file" || from.StartsWith("elsewhere/", StringComparison.Ordinal) || from.StartsWith("game/", StringComparison.Ordinal);
        }

        internal static JArray Code(out int madeOnTheFly)
        {
            madeOnTheFly = 0;
            var lines = new List<JObject>();
            try
            {
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    string where = Where(a, out string name, out string loc, out bool onTheFly);
                    // Harmony and MonoMod make code on the fly for every hook: expected, only counted
                    if (onTheFly) madeOnTheFly++;
                    if (where == null) continue;
                    string ver = "";
                    try { ver = a.GetName().Version.ToString(); } catch (System.Exception ex) { TournamentPlugin.WarnOnce("MatchLogCode.Code", ex); }
                    lines.Add(new JObject { ["name"] = name, ["version"] = ver, ["from"] = where, ["fingerprint"] = Fingerprint(loc) });
                }
            }
            catch (Exception e) { lines.Add(new JObject { ["error"] = e.GetType().Name }); }
            lines.Sort((x, y) => string.CompareOrdinal((string)x["name"], (string)y["name"]));
            var list = new JArray();
            foreach (var o in lines) { if (list.Count >= Max) break; list.Add(o); }
            return list;
        }

        // what's in the code from outside BepInEx
        internal static JArray Outside()
        {
            var list = new JArray();
            try
            {
                var outside = new Dictionary<Assembly, JObject>();
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    string where = Where(a, out string name, out _, out _);
                    // a patched game file is looked into too: kept below only if it runs scripts or frame callbacks of its
                    // own, which the game's own files don't, so code that only calls itself UnityEngine.CoreModule shows
                    if (where == null || !IsOutside(new JObject { ["from"] = where }) && where != "game, patched in memory") continue;
                    var types = new JArray();
                    int count = 0;
                    try
                    {
                        foreach (Type t in a.GetTypes())
                        {
                            if (t == null || t.Name.IndexOf('<') >= 0) continue;
                            count++;
                            if (types.Count < 60) types.Add(t.FullName);
                        }
                    }
                    catch (ReflectionTypeLoadException e)
                    {
                        foreach (Type t in e.Types) if (t != null && t.Name.IndexOf('<') < 0) { count++; if (types.Count < 60) types.Add(t.FullName); }
                    }
                    catch (System.Exception ex) { TournamentPlugin.WarnOnce("MatchLogCode.Outside", ex); }
                    var o = new JObject { ["name"] = name, ["from"] = where, ["classes"] = count, ["classNames"] = types, ["running"] = new JArray(), ["everyFrame"] = new JArray() };
                    outside[a] = o;
                    list.Add(o);
                    if (list.Count >= 10) break;
                }
                if (outside.Count == 0) return list;

                // its scripts that are on something in the game, hidden ones too
                var running = new Dictionary<Type, int>();
                foreach (MonoBehaviour b in Resources.FindObjectsOfTypeAll<MonoBehaviour>())
                {
                    if (b == null) continue;
                    Type t = b.GetType();
                    if (!outside.ContainsKey(t.Assembly)) continue;
                    running.TryGetValue(t, out int n);
                    running[t] = n + 1;
                }
                foreach (var kv in running)
                    ((JArray)outside[kv.Key.Assembly]["running"]).Add(new JObject { ["class"] = kv.Key.FullName, ["count"] = kv.Value });

                // what of it the game calls every frame without a script: Unity's frame loop and the camera's callbacks
                void Called(Delegate d, string by)
                {
                    if (d == null) return;
                    foreach (Delegate one in d.GetInvocationList())
                    {
                        MethodInfo m = one.Method;
                        if (m == null || m.DeclaringType == null || !outside.TryGetValue(m.DeclaringType.Assembly, out JObject o)) continue;
                        var arr = (JArray)o["everyFrame"];
                        if (arr.Count < 20) arr.Add(by + ": " + m.DeclaringType.FullName + "." + m.Name);
                    }
                }
                void Walk(PlayerLoopSystem s, string path)
                {
                    string here = path.Length == 0 ? (s.type != null ? s.type.Name : "") : path + "/" + (s.type != null ? s.type.Name : "?");
                    Called(s.updateDelegate, "frame loop " + here);
                    if (s.subSystemList != null) foreach (PlayerLoopSystem c in s.subSystemList) Walk(c, here);
                }
                try { Walk(PlayerLoop.GetCurrentPlayerLoop(), ""); } catch (System.Exception ex) { TournamentPlugin.WarnOnce("MatchLogCode.Outside", ex); }
                try { Called(Camera.onPreCull, "camera before culling"); Called(Camera.onPreRender, "camera before drawing"); Called(Camera.onPostRender, "camera after drawing"); } catch (System.Exception ex) { TournamentPlugin.WarnOnce("MatchLogCode.Outside", ex); }
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    var o = (JObject)list[i];
                    if ((string)o["from"] == "game, patched in memory" && ((JArray)o["running"]).Count == 0 && ((JArray)o["everyFrame"]).Count == 0) list.RemoveAt(i);
                }
            }
            catch (Exception e) { list.Add(new JObject { ["error"] = e.GetType().Name }); }
            return list;
        }

        // where a piece of code came from; null for the game's, Unity's, .NET's, BepInEx's own and Harmony's
        // made-on-the-fly code (onTheFly says which of those it was)
        private static string Where(Assembly a, out string name, out string loc, out bool onTheFly)
        {
            name = null; loc = ""; onTheFly = false;
            try { name = a.GetName().Name; } catch { return null; }
            if (name == null) return null;
            bool dyn = false;
            try { dyn = a.IsDynamic; if (!dyn) loc = a.Location ?? ""; } catch (System.Exception ex) { TournamentPlugin.WarnOnce("MatchLogCode.Where", ex); }
            if (dyn || name.StartsWith("DMD", StringComparison.Ordinal) || name.StartsWith("HarmonySharedState", StringComparison.Ordinal)
                || name.StartsWith("HarmonyDTFAssembly", StringComparison.Ordinal)
                || name.StartsWith("MonoMod.", StringComparison.Ordinal) && loc.Length == 0) { onTheFly = true; return null; }
            string managed = Norm(Paths.ManagedPath), core = Norm(Paths.BepInExAssemblyDirectory), plugins = Norm(Paths.PluginPath),
                patchers = Norm(Paths.PatcherPluginPath), game = Norm(Paths.GameRootPath);
            string l = Norm(loc);
            if (l.Length == 0) return PatchedGame(name) ? "game, patched in memory" : "no file";
            if (l.StartsWith(managed, StringComparison.OrdinalIgnoreCase) || l.StartsWith(core, StringComparison.OrdinalIgnoreCase)) return null;
            if (l.StartsWith(plugins, StringComparison.OrdinalIgnoreCase)) return "plugins/" + l.Substring(plugins.Length).TrimStart('/');
            if (l.StartsWith(patchers, StringComparison.OrdinalIgnoreCase)) return "patchers/" + l.Substring(patchers.Length).TrimStart('/');
            if (l.StartsWith(game, StringComparison.OrdinalIgnoreCase)) return "game/" + l.Substring(game.Length).TrimStart('/');
            if (IsSystem(name)) return null;
            return "elsewhere/" + Path.GetFileName(l);
        }

        // A game file a BepInEx patcher changed is loaded from memory, so it has no file of its own: one of the game's
        // own files (UnityEngine.CoreModule and the like) by name, the patched copy in place of the one on disk.
        // Normal, not code from outside. Code that only calls itself that still shows its scripts in outsideCode.
        private static bool PatchedGame(string name)
        {
            try { return File.Exists(Path.Combine(Paths.ManagedPath, name + ".dll")); }
            catch { return false; }
        }

        private static bool IsAimType(Type t)
        {
            for (Type x = t; x != null && x != typeof(object); x = x.BaseType)
                if (Array.IndexOf(AimTypes, x.Name) >= 0) return true;
            return false;
        }

        private static void Add(SortedSet<string> owners, SortedSet<string> files, IEnumerable<Patch> patches)
        {
            if (patches == null) return;
            var mine = typeof(MatchLogCode).Assembly;
            foreach (Patch p in patches)
            {
                if (p == null || string.IsNullOrEmpty(p.owner)) continue;
                Assembly a = null;
                try { a = p.PatchMethod?.DeclaringType?.Assembly; } catch (System.Exception ex) { TournamentPlugin.WarnOnce("MatchLogCode.Add", ex); }
                if (a == mine) continue;
                owners.Add(p.owner);
                string loc = "";
                try { if (a != null && !a.IsDynamic) loc = a.Location ?? ""; } catch (System.Exception ex) { TournamentPlugin.WarnOnce("MatchLogCode.Add", ex); }
                files.Add(loc == "" ? "no file" : Fingerprint(loc));
            }
        }

        private static bool IsSystem(string name)
        {
            return name == "mscorlib" || name == "netstandard" || name.StartsWith("System", StringComparison.Ordinal) || name.StartsWith("Mono.", StringComparison.Ordinal)
                || name.StartsWith("Microsoft.", StringComparison.Ordinal);
        }

        // the first 8 bytes of the file's SHA-256, as hex
        // Share a single background reader with tournament warm-up. A queue
        // request can add newly loaded plugins without rescanning assemblies.
        private static readonly Queue<string> Waiting = new Queue<string>();
        private static readonly HashSet<string> Pending = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static bool _reading;

        internal static void WarmFiles(IEnumerable<string> paths)
        {
            foreach (string path in paths)
            {
                if (string.IsNullOrEmpty(path)) continue;
                string key = Norm(path);
                lock (Prints)
                {
                    if (Prints.TryGetValue(key, out var fp) && fp.Length != 0 || !Pending.Add(key)) continue;
                    Waiting.Enqueue(key);
                }
            }
            lock (Prints)
            {
                if (_reading || Waiting.Count == 0) return;
                _reading = System.Threading.ThreadPool.QueueUserWorkItem(ReadFiles);
            }
        }

        private static void ReadFiles(object state)
        {
            while (true)
            {
                string path;
                lock (Prints)
                {
                    if (Waiting.Count == 0) { _reading = false; return; }
                    path = Waiting.Dequeue();
                    // Only a subsequent warm-up retries a failed read.
                    if (Prints.TryGetValue(path, out var fp) && fp.Length == 0) Prints.Remove(path);
                }
                Fingerprint(path);
                lock (Prints) Pending.Remove(path);
            }
        }

        // Match starts only read memory. No disk access under the cache lock.
        internal static string CachedPrint(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            path = Norm(path);
            lock (Prints) return Prints.TryGetValue(path, out string fp) ? fp : null;
        }
        private static string Fingerprint(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            path = Norm(path);
            lock (Prints) { if (Prints.TryGetValue(path, out string known)) return known; }
            string h = "";
            try
            {
                if (File.Exists(path))
                    using (var sha = SHA256.Create())
                    using (var f = File.OpenRead(path))
                        h = MatchLog.Hex(sha.ComputeHash(f), 8);
            }
            catch { h = ""; }
            lock (Prints)
            {
                if (h.Length==0 && Prints.TryGetValue(path, out var prior)) return prior;
                Prints[path] = h;
            }
            return h;
        }

        private static string Norm(string p) => string.IsNullOrEmpty(p) ? "" : p.Replace('\\', '/').TrimEnd('/');
    }
}
