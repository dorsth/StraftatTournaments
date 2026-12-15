// Straftat Tournaments - a STRAFTAT mod (BepInEx 5). Dorsth was here.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using BepInEx;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace StraftatTournaments
{
    /// <summary>
    /// The tournament's map playlist and swapper, as set on strafth.com/tournamentadmin. Checked when the game starts and
    /// every few minutes outside a match. A new version overwrites the tournament playlist and swapper in
    /// the game's own lists (they're saved like any other), and a match started from the panel picks them.
    /// </summary>
    internal static class Updater
    {
        private const string Url = TournamentPlugin.Site + "/api/tournament";
        private const string Title = "Straftat Tournaments";
        private const string OldPrefix = "tournament:";
#if RANKED_DEV
        private const string SavedTitle = "Ranked Dev";
#else
        private const string SavedTitle = Title;
#endif

        /// <summary>The title in a white to light blue fade, followed by the map pool's name.</summary>
        internal static string Named(string name)
        {
            const string word = SavedTitle;
            Color from = new Color32(0xff, 0xff, 0xff, 0xff), to = new Color32(0x7f, 0xd4, 0xff, 0xff);
            var sb = new StringBuilder();
            for (int i = 0; i < word.Length; i++)
                sb.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(Color.Lerp(from, to, i / (word.Length - 1f)))).Append('>').Append(word[i]).Append("</color>");
            return sb.Append(": ").Append(Bare(name)).ToString();
        }

        /// <summary>A name without "Straftat Tournaments: " (or the older "tournament: ") in front, however many
        /// times, and without color tags.</summary>
        internal static string Bare(string name)
        {
            string s = Plain(name);
            while (true)
            {
                if (s.StartsWith(Title + ":", StringComparison.OrdinalIgnoreCase)) s = s.Substring(Title.Length + 1).TrimStart();
#if RANKED_DEV
                else if (s.StartsWith(SavedTitle + ":", StringComparison.OrdinalIgnoreCase)) s = s.Substring(SavedTitle.Length + 1).TrimStart();
#endif
                else if (s.StartsWith(OldPrefix, StringComparison.OrdinalIgnoreCase)) s = s.Substring(OldPrefix.Length).TrimStart();
                else return s;
            }
        }

        internal static bool IsOurs(string name)
        {
            string s = Plain(name);
            if (s.StartsWith(SavedTitle + ":", StringComparison.OrdinalIgnoreCase)) return true;
#if RANKED_DEV
            return false;
#else
            return s.StartsWith(OldPrefix, StringComparison.OrdinalIgnoreCase);
#endif
        }

        /// <summary>The map pool's name: the playlist and swapper are named the same on strafth.com.</summary>
        internal static string PoolName
        {
            get
            {
                if (PlaylistName != "") return PlaylistName;
                if (SwapperName != "") return SwapperName;
                // before strafth.com answers: the one already in the game's lists
                var mm = MapsManager.Instance;
                var p = mm != null && mm.Playlists != null ? mm.Playlists.Find(x => IsOurs(x.Name)) : null;
                return p != null ? Bare(p.Name) : "";
            }
        }
        private const float Every = 300f;

        private static readonly AccessTools.FieldRef<WeaponRemapper, List<WeaponRemapPreset>> Presets =
            AccessTools.FieldRefAccess<WeaponRemapper, List<WeaponRemapPreset>>("_weaponRemaps");

        private static string CachePath => Path.Combine(Paths.ConfigPath, TournamentPlugin.Guid + ".json");
        private static string OldCachePath => Path.Combine(Paths.ConfigPath, "dorsth.straftat.tournament.json");

        // what strafth.com has, and what's in the game's lists
        internal static string PlaylistCode = "", SwapperCode = "";
        internal static string PlaylistName = "", SwapperName = "";
        internal static int PlaylistMaps;
        internal static string Status = "checking " + TournamentPlugin.SiteName;
        // strafth.com answered at least once: only then does an empty map pool mean it was cleared
        private static bool _fetched;
        private static bool _playlistPending, _swapperPending;
        private static float _nextSwapperLook;

        // what was picked before the tournament playlist, to go back to after the match
        private static string _prevPlaylist = "";
        private static string[] _prevMaps = new string[0];
        private static bool _hasPrev;

        internal static void Start(MonoBehaviour host)
        {
            ReadCache();
            host.StartCoroutine(Loop());
        }

        private static IEnumerator Loop()
        {
            while (true)
            {
                var pm = PauseManager.Instance;
                if (pm == null || pm.inMainMenu) yield return Fetch();
                yield return new WaitForSecondsRealtime(Every);
            }
        }

        // The tournament playlist and swapper are kept up to date in the game's own lists. They are picked when the host
        // starts map bans or a match from the panel, not all the time.
        private static bool _pick;

        // The game saves which playlist and swapper are picked, so a tournament pick would come back in every new
        // lobby. They're only picked for a match started from the panel: what was
        // picked before is put back once that match is over (back in the lobby or the menu), when the lobby is left, or when
        // nothing was started a minute after the pick (start pressed without everyone ready, say). Once when the game starts,
        // a tournament pick left in the save from before is put back too.
        private static bool _held, _sawMatch, _startChecked, _swapBack, _swapperRemembered;
        private static float _heldAt, _nextHoldLook;
        private static string _prevSwapper;

        private static void Hold()
        {
            if (!_swapperRemembered)
            {
                _prevSwapper = WeaponRemapper.SelectedPreset != null && !IsOurs(WeaponRemapper.SelectedPreset.Name) ? WeaponRemapper.SelectedPreset.Name : null;
                _swapperRemembered = true;
            }
            _held = true; _sawMatch = false; _heldAt = Time.unscaledTime;
        }

        private static void Holding()
        {
            if (Time.unscaledTime < _nextHoldLook) return;
            _nextHoldLook = Time.unscaledTime + 0.5f;
            var mm = MapsManager.Instance;
            if (!_startChecked)
            {
                if (mm == null || mm.Playlists == null || mm.Playlists.Count == 0) return;
                _startChecked = true;
                if (!_held && Picked(mm)) PutBack("left picked from before");
                if (!_held && WeaponRemapper.SelectedPreset != null && IsOurs(WeaponRemapper.SelectedPreset.Name)) { _swapBack = true; _prevSwapper = null; }
            }
            if (!_held) return;
            if (!Lobby.InMenu()) { _sawMatch = true; return; }
            if (_sawMatch) PutBack("the match is over");
            else if (!LobbyState.InLobby) PutBack("the lobby was left");
            else if (LobbyState.Ban == null && Time.unscaledTime - _heldAt > 60f) PutBack("no match was started");
        }

        private static bool Picked(MapsManager mm)
        {
            int i = mm.activePlaylistIndex;
            return i >= 0 && i < mm.Playlists.Count && IsOurs(mm.Playlists[i].Name);
        }

        private static void PutBack(string why)
        {
            _held = false; _sawMatch = false;
            var mm = MapsManager.Instance;
            if (mm != null && mm.Playlists != null && Picked(mm)) { TournamentPlugin.Log.LogInfo("Map pool: " + why + ", the playlist picked before is back"); GoBack(mm); }
            if (_swapperRemembered || (WeaponRemapper.SelectedPreset != null && IsOurs(WeaponRemapper.SelectedPreset.Name))) _swapBack = true;
            _hasPrev = false; WriteCache();
        }

        private static void SwapperBack()
        {
            if (!Lobby.InMenu() || Time.unscaledTime < _nextSwapperLook) return;
            _nextSwapperLook = Time.unscaledTime + 1f;
            WeaponRemapper remapper = Remapper();
            if (remapper == null) return;
            _swapBack = false; _swapperRemembered = false;
            if (WeaponRemapper.SelectedPreset == null || !IsOurs(WeaponRemapper.SelectedPreset.Name)) return;
            var list = Presets(remapper);
            WeaponRemapper.SelectedPreset = _prevSwapper != null ? list?.Find(p => p != null && p.Name == _prevSwapper) : null;
            remapper.TriggerSave();
        }

        /// <summary>Picks the tournament playlist and swapper now (the host, starting from the panel).</summary>
        internal static void ApplyPool()
        {
            var mm = MapsManager.Instance;
            if (mm == null || mm.Playlists == null) return;
            _playlistPending = true;
            TryPlaylist();
            int at = mm.Playlists.FindIndex(p => IsOurs(p.Name));
            if (at < 0) return;
            Hold();
            if (mm.activePlaylistIndex != at)
            {
                Remember(mm);
                mm.activePlaylistIndex = at;
                try { mm.SetActivePlaylist(at); } catch (System.Exception ex) { TournamentPlugin.WarnOnce("Updater.ApplyPool", ex); }
                Save(mm);
            }
            if (SwapperCode != "")
            {
                _pick = true;
                try { TrySwapper(); }
                finally { _pick = false; }
            }
        }

        internal static void CheckNow()
        {
            if (TournamentPlugin.I != null) TournamentPlugin.I.StartCoroutine(Fetch());
        }

        private static IEnumerator Fetch()
        {
            using (var req = UnityWebRequest.Get(Url))
            {
#if RANKED_DEV
                req.redirectLimit = 0;
#endif
                req.timeout = 15;
                req.SetRequestHeader("User-Agent", "StraftatTournaments/" + TournamentPlugin.Version);
                yield return req.SendWebRequest();
#if RANKED_DEV
                // A failed refresh must not leave a previous local tournament enabled.
                Live = false;
#endif
                if (req.result != UnityWebRequest.Result.Success)
                {
                    Status = "couldn't reach " + TournamentPlugin.SiteName + ", try again later";
                    yield break;
                }
                try { Take(JObject.Parse(req.downloadHandler.text)); }
                catch (Exception e) { Status = TournamentPlugin.SiteName + " sent something unexpected"; TournamentPlugin.Log.LogWarning("Straftat Tournaments: " + e.Message); }
            }
        }

        private static JObject _last;

        /// <summary>A tournament is on (switched on strafth.com/tournamentadmin): only then are matches logged.</summary>
        internal static bool Live;

        private static void Take(JObject j)
        {
            _last = j;
            Live = (bool?)j["live"] ?? false;
            Status = "up to date";
            _fetched = true;
            Pick();
        }

        // the codes of the pool picked in the panel (1v1 or 2v2)
        private static void Pick()
        {
            if (_last == null) return;
            JToken pool = _last["pools"]?[TournamentPlugin.Pool.Value] ?? (TournamentPlugin.Pool.Value == "2v2" ? _last : null);
            string playlist = (string)(pool?["playlist"] as JObject)?["code"] ?? "";
            string swapper = (string)(pool?["swapper"] as JObject)?["code"] ?? "";
            if (playlist != PlaylistCode) { PlaylistCode = playlist; _playlistPending = true; }
            if (swapper != SwapperCode) { SwapperCode = swapper; _swapperPending = true; }
            Describe();
        }

        /// <summary>The 1v1 or 2v2 pool was picked (in the panel, or by the lobby's host): it overwrites the one in
        /// the game's lists.</summary>
        internal static void SetPool(string pool)
        {
            if (pool != "1v1" && pool != "2v2") return;
            if (TournamentPlugin.Pool.Value == pool) return;
            TournamentPlugin.Pool.Value = pool;
            if (_last != null) Pick(); else CheckNow();
        }

        /// <summary>The panel's arrows: the other pool, for the whole lobby when you're its host.</summary>
        internal static void SwapPool()
        {
            if (LobbyState.InLobby && !LobbyState.IsHost) return;
            SetPool(TournamentPlugin.Pool.Value == "1v1" ? "2v2" : "1v1");
            LobbyState.SharePool();
        }

        // names and map count for the panel
        private static void Describe()
        {
            JObject p = Decode(PlaylistCode), s = Decode(SwapperCode);
            PlaylistName = p != null ? Bare((string)p["name"]) : "";
            PlaylistMaps = p?["maps"] is JArray maps ? maps.Count : 0;
            SwapperName = s != null ? Bare((string)s["Preset"]?["Name"]) : "";
        }

        internal static string Plain(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            // only the game's text tags (color, b, size and the like): a name like "< blank >" stays as it is
            return System.Text.RegularExpressions.Regex.Replace(s,
                "</?(?:color|b|i|u|s|size|alpha|mark|sup|sub|font|material|sprite|link|nobr|noparse|lowercase|uppercase|smallcaps|cspace|mspace|voffset|width|indent|line-height|line-indent|pos|rotate|style|gradient)(?:=[^>]*)?>|<#[0-9a-fA-F]{3,8}>",
                "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
        }

        /// <summary>A share code (base64 of gzipped JSON), or null.</summary>
        internal static JObject Decode(string code)
        {
            if (string.IsNullOrEmpty(code)) return null;
            try
            {
                string b64 = code.Trim().Replace('-', '+').Replace('_', '/');
                while (b64.Length % 4 != 0) b64 += "=";
                using (var ms = new MemoryStream(Convert.FromBase64String(b64)))
                using (var gz = new GZipStream(ms, CompressionMode.Decompress))
                using (var sr = new StreamReader(gz, Encoding.UTF8))
                    return JObject.Parse(sr.ReadToEnd());
            }
            catch { return null; }
        }

        internal static void Tick()
        {
            if (_playlistPending) TryPlaylist();
            Holding();
            if (_swapBack) SwapperBack();
            // the swapper is only in the main menu, and looking for it is slow: not in a match, and not every frame
            if (_swapperPending && Lobby.InMenu() && Time.unscaledTime >= _nextSwapperLook)
            {
                _nextSwapperLook = Time.unscaledTime + 1f;
                TrySwapper();
            }
        }

        private static void TryPlaylist()
        {
            var mm = MapsManager.Instance;
            if (mm == null || mm.Playlists == null || mm.Playlists.Count == 0) return; // its save isn't loaded yet
            _playlistPending = false;
            int at = mm.Playlists.FindIndex(p => IsOurs(p.Name));
            // only one tournament playlist (older versions could leave more)
            for (int i = mm.Playlists.Count - 1; i > at && at >= 0; i--)
            {
                if (!IsOurs(mm.Playlists[i].Name)) continue;
                if (mm.activePlaylistIndex == i) mm.activePlaylistIndex = at;
                else if (mm.activePlaylistIndex > i) mm.activePlaylistIndex--;
                mm.Playlists.RemoveAt(i);
            }
            JObject j = Decode(PlaylistCode);
            if (j == null || !(j["maps"] is JArray arr) || arr.Count == 0)
            {
                // cleared on strafth.com: the tournament playlist goes
                if (at >= 0 && PlaylistCode == "" && _fetched)
                {
                    bool wasActive = mm.activePlaylistIndex == at;
                    if (mm.activePlaylistIndex > at) mm.activePlaylistIndex--;
                    mm.Playlists.RemoveAt(at);
                    if (wasActive) GoBack(mm); else Save(mm);
                }
                return;
            }
            var maps = new string[arr.Count];
            for (int i = 0; i < arr.Count; i++) maps[i] = (string)arr[i];
            string bare = Bare((string)j["name"]);
            string name = Named(bare != "" ? bare : "playlist");
            if (at >= 0) { mm.Playlists[at].Name = name; mm.Playlists[at].Maps = maps; }
            else mm.AddPlaylistWithoutUpdate(maps, name);
            Save(mm);
            TournamentPlugin.Log.LogInfo("Map pool: " + bare + ", " + maps.Length + " maps");
        }

        private static void Remember(MapsManager mm)
        {
            int i = mm.activePlaylistIndex;
            _prevPlaylist = i >= 0 && i < mm.Playlists.Count ? mm.Playlists[i].Name ?? "" : "";
            var motor = SceneMotor.Instance;
            _prevMaps = motor != null ? motor.PlayListMaps.ToArray() : new string[0];
            _hasPrev = true;
            WriteCache();
        }

        // back to the playlist (or the maps) picked before the tournament one
        private static void GoBack(MapsManager mm)
        {
            int i = _prevPlaylist != "" ? mm.Playlists.FindIndex(p => p.Name == _prevPlaylist) : -1;
            mm.activePlaylistIndex = i;
            try
            {
                mm.SetActivePlaylist(i);
                if (i < 0 && MapSelection.Instance != null)
                {
                    if (_hasPrev && _prevMaps.Length > 0) MapSelection.Instance.LoadScenes(_prevMaps);
                    else MapSelection.Instance.SelectAll();
                }
            }
            catch (Exception e) { TournamentPlugin.Log.LogWarning("Straftat Tournaments: couldn't pick the old playlist again: " + e.Message); }
            Save(mm);
            TournamentPlugin.Log.LogInfo("Map pool: back to " + (i >= 0 ? Plain(_prevPlaylist) : "all maps"));
        }

        private static void Save(MapsManager mm)
        {
            try { mm.UpdatePlaylists(false); }
            catch { try { SaveLoadSystem.Instance.Save(); } catch (System.Exception ex) { TournamentPlugin.WarnOnce("Updater.Save", ex); } }
        }

        // the swapper of a loaded scene (not a prefab's)
        private static WeaponRemapper Remapper()
        {
            foreach (var r in Resources.FindObjectsOfTypeAll<WeaponRemapper>())
                if (r != null && r.gameObject.scene.IsValid()) return r;
            return null;
        }

        private static void TrySwapper()
        {
            WeaponRemapper remapper = Remapper();
            if (remapper == null) return; // not in a menu with the swapper yet
            _swapperPending = false;
            List<WeaponRemapPreset> list = Presets(remapper);
            WeaponRemapPreset have = list?.Find(p => p != null && IsOurs(p.Name));
            if (have != null) list.RemoveAll(p => p != null && p != have && IsOurs(p.Name));
            JObject j = Decode(SwapperCode);
            WeaponRemapPreset fresh = null;
            try { fresh = j?["Preset"]?.ToObject<WeaponRemapPreset>(); } catch (System.Exception ex) { TournamentPlugin.WarnOnce("Updater.TrySwapper", ex); }
            if (fresh == null)
            {
                if (have != null && SwapperCode == "" && _fetched)
                {
                    list.Remove(have);
                    if (WeaponRemapper.SelectedPreset == have) WeaponRemapper.SelectedPreset = null;
                    remapper.TriggerSave();
                }
                return;
            }
            string sw = Bare(fresh.Name);
            fresh.Name = Named(sw != "" ? sw : "swapper");
            if (have != null) { have.Name = fresh.Name; have.Maps = fresh.Maps; }
            else { remapper.AddPreset(fresh); have = fresh; }
            if (_pick) WeaponRemapper.SelectedPreset = have;
            remapper.TriggerSave();
        }

        // Only what was picked before the map pool is kept here, to go back to after a match from the panel. The map pool
        // itself isn't kept: each update overwrites the one in the game's lists.
        private static void ReadCache()
        {
            try
            {
                if (File.Exists(OldCachePath)) File.Delete(OldCachePath);
                if (!File.Exists(CachePath)) return;
                var j = JObject.Parse(File.ReadAllText(CachePath));
                _prevPlaylist = (string)j["previousPlaylist"] ?? "";
                _prevMaps = j["previousMaps"] is JArray pm ? pm.Select(t => (string)t).ToArray() : new string[0];
                _hasPrev = j["previousPlaylist"] != null;
                _playlistPending = true;
            }
            catch (Exception e) { TournamentPlugin.Log.LogWarning("Couldn't read what was picked before the map pool: " + e.Message); }
        }

        private static void WriteCache()
        {
            try
            {
                var j = new JObject();
                if (_hasPrev) { j["previousPlaylist"] = _prevPlaylist; j["previousMaps"] = new JArray(_prevMaps); }
                File.WriteAllText(CachePath, j.ToString());
            }
            catch (Exception e) { TournamentPlugin.Log.LogWarning("Couldn't save what was picked before the map pool: " + e.Message); }
        }
    }
}
