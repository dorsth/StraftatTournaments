// Straftat Tournaments - a STRAFTAT mod (BepInEx 5). Dorsth was here.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using BepInEx;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Steamworks;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;

namespace StraftatTournaments
{
    /// <summary>
    /// While a tournament is on (switched on strafth.com/tournamentadmin), a log of every match you play in a lobby,
    /// sent to strafth.com when the match ends, for the tournament's admins
    /// (it isn't shown anywhere public). Spectators don't make one. One JSON file per player per match, laid out so a
    /// person can read it and a script can go through it:
    ///
    /// - match: its id (the same for everyone in it), the lobby, the host, the map pool, the maps played and how each
    ///   ended, when it started and ended, and whether it was played to the end
    /// - player: you (Steam id and name), an id for this game install and one for this PC (both one-way hashes, to
    ///   tell when two accounts play from the same computer), and the Steam account that owns the game when it's
    ///   played through Steam family sharing
    /// - players: everyone in the lobby with their team, captains and spectators; the map bans
    /// - clock: game time against real time (a sped up game), frame rate, the game's speed setting, time paused
    /// - settings: your sensitivities and field of view
    /// - mods: every mod loaded with its version and a fingerprint of its file; hooks: mods that change the game's
    ///   aiming and shooting code; code: anything loaded into the game that isn't the game's or a mod's own
    /// - summary and events: your hits (weapon, who, damage, where, and how long your crosshair was on them before),
    ///   kills, deaths (and by whom), spawns, takes and maps won
    /// - aim: 25 times a second while you're alive, how far your view turned from your mouse and how far from
    ///   anything else (an aim bot turns the view without the mouse), whether you fired and whether your crosshair
    ///   was on another player
    /// - clicks: every press and release of the left and right mouse button while you're alive, to a tenth of a
    ///   millisecond, with what stands out in them (Clicks.cs: auto clickers and cancel macros)
    ///
    /// Nothing else from the computer: no files, no paths, no hardware details beyond the one-way PC id.
    /// </summary>
    internal static class MatchLog
    {
        private const string Url = TournamentPlugin.Site + "/api/tlog";
        private const float Rate = 0.04f;
        private const int MaxRows = 90000, MaxEvents = 6000;

        private static bool _on, _done;
        private static float _t0;
        private static long _startedAt;
        private static string _match = "", _scene = "";
        private static JObject _head;
        private static readonly List<string> _events = new List<string>();
        private static readonly StringBuilder _rows = new StringBuilder(1 << 16);
        private static int _rowCount;
        private static readonly List<JObject> _maps = new List<JObject>();
        private static readonly Dictionary<ulong, JObject> _seen = new Dictionary<ulong, JObject>();

        // clock
        private static double _real, _game, _paused;
        private static int _frames;
        private static float _worst, _minScale = 1f, _maxScale = 1f;

        // aim
        private static float _mouseYaw, _mousePitch, _lastYaw, _lastPitch, _bucketEnd;
        private static bool _haveLast, _bFired, _bOn;
        private static float _bMy, _bMp, _bOy, _bOp;
        private static double _sumMouse, _sumOther;
        private static ulong _onTarget;
        private static float _onSince = -1f;

        // you
        private static FirstPersonController _me;
        private static PlayerHealth _meHealth;
        private static bool _dead;
        private static readonly Dictionary<Weapon, int> _ammo = new Dictionary<Weapon, int>();
        // the guns gone through each frame (a copy: a gun no longer yours is taken out on the way)
        private static readonly List<Weapon> _ammoNow = new List<Weapon>();
        private static float _nextWeapons;
        private static int _shots, _hits, _heads, _kills, _deaths;
        private static float _damage;

        // ---------------------------------------------------------- hooks

        internal static void Apply(Harmony h)
        {
            var t = typeof(MatchLog);
            h.Patch(AccessTools.Method(typeof(FirstPersonController), "HandleMouseLook"), new HarmonyMethod(t, nameof(LookPrefix)), new HarmonyMethod(t, nameof(LookPostfix)));
            // a map's teleporters turn you to where they face: the game's own turn, not "without the mouse"
            h.Patch(AccessTools.Method(typeof(FirstPersonController), "Teleport"), new HarmonyMethod(t, nameof(TeleportPrefix)), new HarmonyMethod(t, nameof(TeleportPostfix)));
            foreach (string w in new[] { "Gun", "Shotgun", "Minigun", "ChargeGun", "BeamGun", "LargeRaycastGun", "MeleeWeapon", "RepulsiveGun" })
            {
                var type = AccessTools.TypeByName(w);
                var m = type != null ? AccessTools.Method(type, "GiveDamage", new[] { typeof(float), typeof(PlayerHealth), typeof(string) }) : null;
                if (m != null) h.Patch(m, new HarmonyMethod(t, nameof(HitPrefix)));
            }
            // kills: another player's health reaching 0 with you as their killer (HealthPostfix, then Kills)
            var hp = AccessTools.Method(typeof(PlayerHealth), "sync___set_value_health");
            if (hp != null) h.Patch(hp, null, new HarmonyMethod(t, nameof(HealthPostfix)));
            else TournamentPlugin.Log.LogWarning("Straftat Tournaments: no sync___set_value_health in this game version, kills are not counted");
            var take = AccessTools.Method(typeof(GameManager), "RpcLogic___AchievementTakeResult_451821701");
            if (take != null) h.Patch(take, null, new HarmonyMethod(t, nameof(TakePostfix)));
            h.Patch(AccessTools.Method(typeof(RoundManager), "NextRoundCall"), new HarmonyMethod(t, nameof(MapWonPrefix)));
            h.Patch(AccessTools.Method(typeof(VictoryMenuUI), "Start"), null, new HarmonyMethod(t, nameof(VictoryPostfix)));
            MatchLogCode.Warm();
            Clicks.Alive = () => _on && _me != null && !_dead;
            Clicks.Hook();
            FrameSpots.Who = () => _on && !_dead ? _me : null;
            FrameSpots.Install(TournamentPlugin.I.gameObject);
            TournamentPlugin.I.StartCoroutine(SendSaved());
        }

        private static float _yawBefore, _pitchBefore;
        private const float RecoilBack = 1.6f;
        private static float _lastFired = -10f;
        // degrees turned without the mouse while not firing, by when in the frame (FrameSpots)
        private static readonly double[] _when = new double[4];

        private static void LookPrefix(FirstPersonController __instance)
        {
            if (!_on || !__instance.IsOwner) return;
            _yawBefore = __instance.transform.eulerAngles.y;
            _pitchBefore = __instance.rotationX;
            FrameSpots.BeforeMouseLook();
        }

        private static void LookPostfix(FirstPersonController __instance)
        {
            if (!_on || !__instance.IsOwner) return;
            _mouseYaw += Mathf.DeltaAngle(_yawBefore, __instance.transform.eulerAngles.y);
            _mousePitch += __instance.rotationX - _pitchBefore;
            FrameSpots.AfterMouseLook();
        }

        private static float _tpYaw, _teleported;
        private static int _teleports;

        private static void TeleportPrefix(FirstPersonController __instance)
        {
            if (_on && __instance.IsOwner) _tpYaw = __instance.transform.eulerAngles.y;
        }

        private static void TeleportPostfix(FirstPersonController __instance)
        {
            if (!_on || !__instance.IsOwner) return;
            _teleported += Mathf.DeltaAngle(_tpYaw, __instance.transform.eulerAngles.y);
            _teleports++;
            FrameSpots.Skip();
        }

        // your hit on another player (the game sends it from your side)
        private static void HitPrefix(Weapon __instance, float damageToGive, PlayerHealth enemyHealth, string name)
        {
            try
            {
                if (!_on || enemyHealth == null || __instance.playerController == null || !__instance.playerController.IsOwner) return;
                var victim = ClientOf(enemyHealth);
                bool head = name != null && name.IndexOf("head", StringComparison.OrdinalIgnoreCase) >= 0;
                _hits++;
                if (head) _heads++;
                _damage += damageToGive;
                ulong steam = victim != null ? victim.PlayerSteamID : 0;
                int? onMs = _onTarget == steam && _onSince >= 0f ? Ms(Now() - _onSince) : (int?)null;
                Event("hit", ("weapon", WeaponName(__instance)), ("victim", steam.ToString()), ("damage", Round(damageToGive)),
                    ("part", name ?? ""), ("head", head), ("crosshairOnMs", onMs));
            }
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); }
        }

        // Kills, from the game's own record: a player's health reaches 0 and their killer is you. Not counted from your
        // own hits: the health your side has runs behind and damage is not sent in the same units.
        // The killer can arrive just after the health, so it is read a frame later.
        private struct Fallen { public PlayerHealth Who; public int Frame; }
        private static readonly List<Fallen> _fallen = new List<Fallen>();
        private static readonly HashSet<int> _down = new HashSet<int>();

        private static void HealthPostfix(PlayerHealth __instance, float value)
        {
            try
            {
                if (!_on || __instance == null) return;
                int key = __instance.GetInstanceID();
                if (value > 0f) { _down.Remove(key); return; }
                if (!_down.Add(key) || __instance == _meHealth) return;
                _fallen.Add(new Fallen { Who = __instance, Frame = Time.frameCount });
            }
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); }
        }

        private static void Kills()
        {
            for (int i = _fallen.Count - 1; i >= 0; i--)
            {
                Fallen f = _fallen[i];
                if (f.Frame >= Time.frameCount) continue;
                _fallen.RemoveAt(i);
                if (f.Who == null) continue;
                Transform k = f.Who.sync___get_value_killer();
                var pv = k != null ? k.GetComponentInParent<PlayerValues>() : null;
                var kc = pv != null ? pv.playerClient : null;
                var victim = ClientOf(f.Who);
                if (kc == null || kc.PlayerSteamID != LobbyState.Me || victim == null || victim.PlayerSteamID == LobbyState.Me) continue;
                _kills++;
                Event("kill", ("victim", victim.PlayerSteamID.ToString()));
            }
        }

        private static void TakePostfix(int winningTeamId, int[] drawPlayers)
        {
            if (_on) Event("takeEnd", ("winnerTeam", winningTeamId >= 0 ? winningTeamId + 1 : (int?)null), ("draw", drawPlayers != null && drawPlayers.Length > 0));
        }

        private static void MapWonPrefix(int winningTeamId)
        {
            if (!_on) return;
            var points = Points();
            Event("mapEnd", ("map", _scene), ("winnerTeam", winningTeamId + 1), ("points", points));
            var last = _maps.LastOrDefault();
            if (last != null) { last["endMs"] = Ms(Now()); last["winnerTeam"] = winningTeamId + 1; }
        }

        private static void VictoryPostfix()
        {
            if (_on) Finish("finished");
        }

        // ---------------------------------------------------------- the match

        internal static void Tick()
        {
            var pm = PauseManager.Instance;
            bool menu = pm == null || pm.inMainMenu;
            if (menu)
            {
                if (_on) Finish("left");
                _done = false;
                return;
            }
            if (!_on)
            {
#if RANKED_DEV
                if (!Updater.Live || !LobbyState.InLobby || Patches.Spectating()) return;
                // A rejected match can last several maps. Don't poll Steam every frame for a rematch.
                if (_done && Time.frameCount % 60 != 0) return;
#else
                // a rematch from the end screen is a new match
                if (_done && LobbyState.MatchId != "" && LobbyState.MatchId != _match) _done = false;
                if (_done || !(Updater.Live || LobbyState.HostLive) || !LobbyState.InLobby || Patches.Spectating()) return;
#endif
                var motor = SceneMotor.Instance;
                if (motor == null || motor.testMap) return;
#if RANKED_DEV
                if (!CheckDevMatch()) return;
#endif
                Begin();
            }
            Frame(pm);
        }

#if RANKED_DEV
        // Once a match fails verification, don't start a partial log if someone leaves.
        private static bool CheckDevMatch()
        {
            string id = LobbyState.MatchId;
            if (_done && (id == "" || id == _match)) return false;
            if (!_on) _match = id;
            try
            {
                if (Updater.Live && id != "" && id == _match && LobbyState.PanelMatch && LobbyState.DevLobby())
                    return true;
            }
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); }
            _on = false;
            _done = true;
            Clicks.Stop();
            return false;
        }
#endif

        private static void Begin()
        {
            _on = true;
            _done = false;
            _t0 = Time.unscaledTime;
            _startedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
#if !RANKED_DEV
            _match = LobbyState.MatchId;
            if (_match == "") _match = LobbyState.LobbyId + "-" + _startedAt;
#endif
            _events.Clear();
            _rows.Length = 0;
            _rowCount = 0;
            _maps.Clear();
            _seen.Clear();
            _real = _game = _paused = 0;
            _frames = 0;
            _worst = 0f;
            _minScale = _maxScale = Time.timeScale;
            _haveLast = false;
            _bucketEnd = 0f;
            _bMy = _bMp = _bOy = _bOp = 0f;
            _bFired = _bOn = false;
            _sumMouse = _sumOther = 0;
            _lastFired = -10f;
            _teleported = 0f;
            _teleports = 0;
            for (int i = 0; i < _when.Length; i++) _when[i] = 0;
            FrameSpots.Clear();
            _mouseYaw = _mousePitch = 0f;
            _onTarget = 0;
            _onSince = -1f;
            _me = null;
            _meHealth = null;
            _dead = false;
            _ammo.Clear();
            _shots = _hits = _heads = _kills = _deaths = 0;
            _fallen.Clear(); _down.Clear();
            Clicks.Begin();
            _damage = 0f;
            _scene = "";
            _head = Head();
            SeePlayers();
        }

        private static float Now() => Time.unscaledTime - _t0;

        private static bool _sceneHooked; private static string _active = "";

        private static void Frame(PauseManager pm)
        {
            float t = Now();
            // The scene's name is read when the scene changes, not every frame (reading it makes a new string each
            // time: 63 bytes of garbage a frame in a profile)
            if (!_sceneHooked) { _sceneHooked = true; _active = SceneManager.GetActiveScene().name; SceneManager.activeSceneChanged += (a, b) => _active = b.name; }
            string scene = _active;
            if (scene != _scene)
            {
                _scene = scene;
                // the game's in-between scene while it loads the next map isn't a map
                if (scene != "VictoryScene" && scene != "MovedObjectsHolder")
                {
                    _maps.Add(new JObject { ["map"] = scene, ["startMs"] = Ms(t), ["endMs"] = null, ["winnerTeam"] = null });
                    Event("mapStart", ("map", scene));
                }
            }
            _real += Time.unscaledDeltaTime;
            _game += Time.deltaTime;
            _frames++;
            _worst = Mathf.Max(_worst, Time.unscaledDeltaTime);
            _minScale = Mathf.Min(_minScale, Time.timeScale);
            _maxScale = Mathf.Max(_maxScale, Time.timeScale);
            if (pm.pause) _paused += Time.unscaledDeltaTime;
            if (_frames % 60 == 0)
            {
#if RANKED_DEV
                if (!CheckDevMatch()) return;
#endif
                SeePlayers();
            }

            if (_fallen.Count > 0) Kills();
            FindMe();
            if (_me == null || _meHealth == null) { _haveLast = false; return; }
            bool dead = _meHealth.health <= 0f || _meHealth.isKilled;
            if (dead != _dead)
            {
                _dead = dead;
                if (dead)
                {
                    _deaths++;
                    var killer = _meHealth.killer != null ? _meHealth.killer.GetComponentInParent<PlayerValues>() : null;
                    var kc = killer != null ? killer.playerClient : null;
                    Event("death", ("killer", kc != null ? kc.PlayerSteamID.ToString() : null), ("suicide", kc != null && kc.PlayerSteamID == LobbyState.Me));
                }
            }
            if (dead) { _haveLast = false; return; }
            Shots();
            Aim(t);
        }

        private static float _nextFind;

        private static void FindMe()
        {
            if (_me != null && _me.gameObject.activeInHierarchy) return;
            _me = null;
            if (Time.unscaledTime < _nextFind) return;
            _nextFind = Time.unscaledTime + 0.25f;
            _meHealth = null;
            foreach (var p in UnityEngine.Object.FindObjectsOfType<FirstPersonController>())
            {
                if (p == null || !p.IsOwner) continue;
                _me = p;
                _meHealth = p.GetComponent<PlayerHealth>();
                _dead = false;
                _haveLast = false;
                _ammo.Clear();
                Event("spawn");
                break;
            }
        }

        // shots: the ammo of the guns in your hands going down (one per shotgun blast)
        private static void Shots()
        {
            if (Time.unscaledTime >= _nextWeapons)
            {
                _nextWeapons = Time.unscaledTime + 0.5f;
                foreach (var w in UnityEngine.Object.FindObjectsOfType<Weapon>())
                    if (w != null && w.playerController == _me && !_ammo.ContainsKey(w)) _ammo[w] = w.currentAmmo;
            }
            _ammoNow.Clear();
            _ammoNow.AddRange(_ammo.Keys);
            foreach (var w in _ammoNow)
            {
                if (w == null || w.playerController != _me) { _ammo.Remove(w); continue; }
                int now = w.currentAmmo, before = _ammo[w];
                if (now < before && before - now <= 10 && now >= 0)
                {
                    _shots += before - now;
                    _bFired = true;
                }
                _ammo[w] = now;
            }
        }

        private static readonly RaycastHit[] _ray = new RaycastHit[16];

        private static void Aim(float t)
        {
            // what the crosshair is on: the nearest thing straight ahead that isn't you
            ulong on = 0;
            var cam = _me.playerCamera;
            if (cam != null)
            {
                int n = Physics.RaycastNonAlloc(cam.transform.position, cam.transform.forward, _ray, 400f, ~0, QueryTriggerInteraction.Ignore);
                float best = float.MaxValue;
                Transform hit = null;
                for (int i = 0; i < n; i++)
                {
                    var c = _ray[i].collider;
                    if (c == null || c.transform.IsChildOf(_me.transform)) continue;
                    if (_ray[i].distance < best) { best = _ray[i].distance; hit = c.transform; }
                }
                var ph = hit != null ? hit.GetComponentInParent<PlayerHealth>() : null;
                var client = ph != null ? ClientOf(ph) : null;
                if (client != null && client.PlayerSteamID != LobbyState.Me) on = client.PlayerSteamID;
            }
            if (on != _onTarget) { _onTarget = on; _onSince = on != 0 ? t : -1f; }
            _bOn |= on != 0;

            float yaw = _me.transform.eulerAngles.y, pitch = _me.rotationX;
            if (_haveLast)
            {
                float dy = Mathf.DeltaAngle(_lastYaw, yaw), dp = pitch - _lastPitch;
                _bMy += _mouseYaw;
                _bMp += _mousePitch;
                // The rest, brought back to within half a turn. Each of the three is an angle within half a turn of its
                // own, so when a teleporter turns you about 180 degrees the frame's turn can read +180 and the teleporter's
                // -180: the rest comes out as a full 360, which is no turn at all and must not be logged as turning
                // without the mouse.
                _bOy += Mathf.DeltaAngle(0f, dy - _mouseYaw - _teleported);
                _bOp += dp - _mousePitch;
            }
            _haveLast = true;
            _lastYaw = yaw;
            _lastPitch = pitch;
            _mouseYaw = _mousePitch = 0f;
            _teleported = 0f;
            if (t < _bucketEnd) return;
            if (_rowCount < MaxRows)
            {
                if (_rowCount > 0) _rows.Append(",\n");
                _rows.Append("    [").Append(Ms(t)).Append(',').Append(C(_bMy)).Append(',').Append(C(_bMp)).Append(',')
                     .Append(C(_bOy)).Append(',').Append(C(_bOp)).Append(',').Append(_bFired ? 1 : 0).Append(',').Append(_bOn ? 1 : 0)
                     .Append(',').Append(When()).Append(']');
                _rowCount++;
            }
            // recoil turns the view too, while firing and for a moment after (BetterRecoil in CameraTweaks eases the
            // kick back down for up to about 1.5 s): the other turning that counts is the rest
            if (_bFired) _lastFired = t;
            if (t - _lastFired > RecoilBack)
            {
                for (int i = 0; i < _when.Length; i++) _when[i] += FrameSpots.Bucket[i];
                _sumMouse += Mathf.Abs(_bMy) + Mathf.Abs(_bMp);
                _sumOther += Mathf.Abs(_bOy) + Mathf.Abs(_bOp);
            }
            _bMy = _bMp = _bOy = _bOp = 0f;
            for (int i = 0; i < FrameSpots.Bucket.Length; i++) FrameSpots.Bucket[i] = 0f;
            _bFired = _bOn = false;
            _bucketEnd = t + Rate;
        }

        private static JObject WhenTotals()
        {
            var o = new JObject();
            for (int i = 0; i < _when.Length; i++) o[FrameSpots.Names[i]] = Math.Round(_when[i], 1);
            return o;
        }

        // which part of the frame most of this sample's turning without the mouse happened in: 0 none (under half a
        // degree), else 1 to 4 (FrameSpots' parts 0 to 3)
        private static int When()
        {
            float[] b = FrameSpots.Bucket;
            int best = 0;
            for (int i = 1; i < b.Length; i++) if (b[i] > b[best]) best = i;
            return b[best] >= 0.5f ? best + 1 : 0;
        }

        // ---------------------------------------------------------- writing it

        private static void Event(string type, params (string key, object value)[] fields)
        {
            if (!_on || _events.Count >= MaxEvents) return;
            var o = new JObject { ["ms"] = Ms(Now()), ["type"] = type };
            foreach (var (key, value) in fields) o[key] = value == null ? JValue.CreateNull() : JToken.FromObject(value);
            _events.Add(o.ToString(Formatting.None));
        }

        private static void SeePlayers()
        {
            foreach (var m in LobbyState.Members())
            {
                if (!_seen.TryGetValue(m.Steam, out var o)) _seen[m.Steam] = o = new JObject { ["steam"] = m.Steam.ToString() };
                o["name"] = m.Name;
                o["team"] = m.Team + 1;
                o["spectator"] = LobbyState.IsSpectator(m.Steam);
                o["captain"] = LobbyState.IsCaptain(m.Steam);
            }
        }

        private static JObject Head()
        {
            var sl = SteamLobby.Instance;
            var b = LobbyState.Ban;
            var me = LobbyState.Me;
            ulong owner = 0;
            try { owner = SteamApps.GetAppOwner().m_SteamID; } catch (System.Exception ex) { TournamentPlugin.WarnOnce("Fallen.Head", ex); }
            return new JObject
            {
                ["format"] = "straftat-tournaments-match-log",
                ["formatVersion"] = 1,
                ["mod"] = TournamentPlugin.Version,
                ["game"] = Application.version,
                ["match"] = new JObject
                {
                    ["id"] = _match,
                    ["lobby"] = LobbyState.LobbyId.ToString(),
                    ["host"] = LobbyState.HostId.ToString(),
                    ["result"] = null,
                    ["startedAt"] = _startedAt,
                    ["endedAt"] = null,
                    ["durationMs"] = null,
                    ["mapPool"] = new JObject { ["size"] = TournamentPlugin.Pool.Value, ["name"] = Updater.PoolName, ["used"] = LobbyState.PanelMatch },
                    ["teamsMode"] = LobbyState.PlayingTeams,
                    ["teamSlots"] = sl != null ? sl.maxPlayers : 0,
                    ["spectatorSlots"] = LobbyState.SpectatorSlots,
                    ["takesToWinMap"] = ScoreManager.Instance != null ? ScoreManager.Instance.RoundScoreRequiredToWin : 0,
                },
                ["player"] = new JObject
                {
                    ["steam"] = me.ToString(),
                    ["name"] = Updater.Plain(SteamFriends.GetPersonaName()),
                    ["pc"] = Ids.Pc,
                    // set only when the game is borrowed through Steam family sharing
                    ["gameOwner"] = owner != 0 && owner != me ? owner.ToString() : null,
                },
                ["bans"] = b == null ? null : new JObject
                {
                    ["perCaptain"] = b.Per,
                    ["captains"] = new JArray(b.Caps.Select(c => c.ToString())),
                    ["pool"] = new JArray(b.Pool),
                    ["banned"] = new JArray(b.Banned),
                    ["done"] = b.Done,
                },
            };
        }

        private static void Finish(string result)
        {
            if (!_on) return;
#if RANKED_DEV
            if (!CheckDevMatch()) return;
#endif
            SeePlayers();
            _on = false;
            _done = true;
            var ic = CultureInfo.InvariantCulture;
            var head = _head ?? new JObject();
            var match = (JObject)head["match"];
            match["result"] = result;
            match["endedAt"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            match["durationMs"] = Ms(Now());
            match["maps"] = new JArray(_maps);
            match["points"] = Points();
            var present = new HashSet<ulong>(LobbyState.Members().Select(m => m.Steam));
            foreach (var kv in _seen) kv.Value["leftEarly"] = !present.Contains(kv.Key);
            var summary = new JObject
            {
                ["shots"] = _shots,
                ["hits"] = _hits,
                ["headHits"] = _heads,
                ["kills"] = _kills,
                ["deaths"] = _deaths,
                ["damage"] = Round(_damage),
                ["accuracy"] = _shots > 0 ? Math.Round((double)_hits / _shots, 3) : 0,
                // how far the view turned without the mouse against with it, while not firing (people: close to 0)
                ["turningWithoutMouse"] = _sumMouse > 0 ? Math.Round(_sumOther / _sumMouse, 4) : 0,
                // the same in degrees (the share alone is big on a short log with little mouse movement)
                ["turningWithoutMouseDeg"] = Math.Round(_sumOther, 1),
                // times a teleporter turned you (left out of the turning above)
                ["teleports"] = _teleports,
                // the same turning in degrees, by when in the frame it happened (people: almost none after LateUpdate)
                ["turningWithoutMouseWhen"] = WhenTotals(),
                ["clicks"] = Clicks.Summary(),
            };
            Clicks.Stop();
            var s = Settings.Instance;
            var fpc = _me;
            var software = new JObject
            {
                ["mods"] = MatchLogCode.Mods(),
                ["aimHooks"] = MatchLogCode.Hooks(),
                ["loadedCode"] = MatchLogCode.Code(out int dyn),
                ["harmonyGenerated"] = dyn,
                ["outsideCode"] = MatchLogCode.Outside(),
            };
            // read top to bottom: what the match was, who you are, how you did, then the details
            var doc = new JObject
            {
                ["format"] = head["format"],
                ["formatVersion"] = 4,
                ["mod"] = head["mod"],
                ["game"] = head["game"],
                ["units"] = new JObject
                {
                    ["time"] = "milliseconds from the start of the match; keys ending in At are Unix seconds",
                    ["angles"] = "hundredths of a degree",
                    ["teams"] = "numbered from 1, as in the lobby",
                },
                ["match"] = match,
                ["player"] = head["player"],
                ["summary"] = summary,
                ["players"] = new JArray(_seen.Values),
                ["bans"] = head["bans"],
                ["clock"] = new JObject
                {
                    ["gameToReal"] = _real > 0 ? Math.Round(_game / _real, 4) : 0,
                    ["timeScale"] = new JObject { ["min"] = Round(_minScale), ["max"] = Round(_maxScale) },
                    ["averageFps"] = _real > 0 ? Math.Round(_frames / _real, 1) : 0,
                    ["worstFrameMs"] = Ms(_worst),
                    ["frames"] = _frames,
                    ["pausedMs"] = Ms((float)_paused),
                },
                ["settings"] = new JObject
                {
                    ["sensitivity"] = fpc == null ? null : new JObject
                    {
                        ["x"] = Round(fpc.lookSpeedX), ["y"] = Round(fpc.lookSpeedY), ["aim"] = Round(fpc.lookSpeedAimNoScope), ["scope"] = Round(fpc.lookSpeedAim),
                    },
                    ["fov"] = s != null ? Round(s.normalFovValue) : 0,
                    ["invertX"] = s != null && s.invertMouseX,
                    ["invertY"] = s != null && s.invertMouseY,
                },
                ["software"] = software,
            };
            head = doc;

            // the header readable, then one event and one aim sample per line
            var sb = new StringBuilder(_rows.Length + _events.Count * 120 + 8192);
            string top = head.ToString(Formatting.Indented);
            sb.Append(top.Substring(0, top.LastIndexOf('}')).TrimEnd()).Append(",\n");
            sb.Append("  \"events\": [\n");
            for (int i = 0; i < _events.Count; i++) sb.Append("    ").Append(_events[i]).Append(i + 1 < _events.Count ? ",\n" : "\n");
            sb.Append("  ],\n");
            sb.Append("  \"aim\": {\n");
            sb.Append("    \"samplesPerSecond\": ").Append((1f / Rate).ToString("0", ic)).Append(",\n");
            sb.Append("    \"columns\": [\"ms\", \"mouseYaw\", \"mousePitch\", \"nonMouseYaw\", \"nonMousePitch\", \"fired\", \"onPlayer\", \"nonMouseWhen\"],\n");
            sb.Append("    \"nonMouseWhen\": \"when most of the turning without the mouse happened: 0 none, 1 before Update, 2 in Update before the mouse look, 3 after the mouse look, 4 after LateUpdate\",\n");
            sb.Append("    \"rows\": [\n").Append(_rows).Append("\n    ]\n  },\n");
            Clicks.Append(sb);
            sb.Append("\n}\n");

            var meta = new JObject
            {
                ["match"] = _match,
                ["lobby"] = match["lobby"],
                ["host"] = match["host"],
                ["pool"] = match["mapPool"]?["size"],
                ["poolName"] = match["mapPool"]?["name"],
                ["result"] = result,
                ["seconds"] = Math.Round(Now(), 1),
                ["maps"] = _maps.Count,
                ["name"] = head["player"]?["name"],
                ["pc"] = Ids.Pc,
                ["gameOwner"] = head["player"]?["gameOwner"],
                ["players"] = new JArray(_seen.Values.Select(p => p["steam"] + ":" + p["name"])),
                ["summary"] = summary,
                ["mods"] = ((JArray)software["mods"]).Count,
                // for strafth.com's check against the mods on Thunderstore
                ["modPrints"] = new JArray(((JArray)software["mods"]).OfType<JObject>().Select(m => new JObject
                {
                    ["id"] = m["id"], ["version"] = m["version"], ["fp"] = m["fingerprint"],
                })),
                ["formatVersion"] = 4,
                ["hooks"] = ((JArray)software["aimHooks"]).Count,
                // each hook with the files it's in, for strafth.com's Thunderstore check
                ["hookFiles"] = software["aimHooks"],
                // code that didn't come from the plugins or patchers folder
                ["code"] = ((JArray)software["loadedCode"]).OfType<JObject>().Count(MatchLogCode.IsOutside),
                // turning without the mouse just before the frame is drawn, after all of the game's own code
                ["lateTurn"] = Math.Round(_when[3], 1),
                // scripts from outside BepInEx running in the game
                ["outsideRunning"] = ((JArray)software["outsideCode"]).OfType<JObject>().Sum(o => o["running"] is JArray r ? r.Count : 0),
                ["timeScaleMax"] = Round(_maxScale),
                ["gameToReal"] = head["clock"]?["gameToReal"],
            };
            string packed = Gzip(sb.ToString());
            TournamentPlugin.Log.LogInfo("Match log: " + _match + ", " + _events.Count + " events, " + _rowCount + " aim samples, " + packed.Length / 1024 + " KB packed");
            TournamentPlugin.I.StartCoroutine(Send(_match, meta, packed));
        }

        // ---------------------------------------------------------- sending

        private static string SavedDir => Path.Combine(Paths.ConfigPath, TournamentPlugin.UnsentFolder);

        // A log is written to disk first and deleted once strafth.com has it: closing the game right after a match
        // does not lose the log.
        private static IEnumerator Send(string match, JObject meta, string packed)
        {
            string me = LobbyState.Me.ToString();
            string signed = me + "|" + match + "|" + Sha(packed);
            var body = new JObject
            {
                ["steam"] = me,
                ["pc"] = Ids.Pc,
                ["meta"] = meta,
                ["logz"] = packed,
                ["sig"] = Sign(signed),
                ["v"] = TournamentPlugin.Version,
            };
            string file = null;
            try
            {
                Directory.CreateDirectory(SavedDir);
                file = Path.Combine(SavedDir, Safe(match) + ".json");
                File.WriteAllText(file, body.ToString(Formatting.None));
            }
            catch (Exception e) { TournamentPlugin.Log.LogWarning("Couldn't keep the match log: " + e.Message); yield break; }
            yield return Post(file);
        }

        private static readonly HashSet<string> _posting = new HashSet<string>();

        // sends one kept log; it stays on disk unless strafth.com took it or turned it away for good
        private static IEnumerator Post(string file)
        {
            if (!_posting.Add(file)) yield break;
            string json = null;
            try { json = File.ReadAllText(file); } catch (System.Exception ex) { TournamentPlugin.WarnOnce("Fallen.Post", ex); }
            if (json != null)
                using (var req = new UnityWebRequest(Url, "POST"))
                {
#if RANKED_DEV
                    req.redirectLimit = 0;
#endif
                    req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
                    req.downloadHandler = new DownloadHandlerBuffer();
                    req.SetRequestHeader("content-type", "application/json");
                    req.timeout = 30;
                    yield return req.SendWebRequest();
                    bool taken = req.result == UnityWebRequest.Result.Success;
                    // turned away (not a network problem, not "too many, try later"): keeping it won't help
                    bool refused = req.responseCode >= 400 && req.responseCode < 500 && req.responseCode != 429 && req.responseCode != 408;
                    if (refused) TournamentPlugin.Log.LogWarning("Match log not taken: " + req.downloadHandler.text);
                    else if (!taken) TournamentPlugin.Log.LogInfo("Match log not sent yet (" + (req.responseCode > 0 ? req.responseCode.ToString() : req.error) + "), trying again in a few minutes");
                    if (taken || refused) try { File.Delete(file); } catch (System.Exception ex) { TournamentPlugin.WarnOnce("Fallen.Post", ex); }
                }
            _posting.Remove(file);
        }

        // kept logs: tried 20 seconds after the game starts, then every 3 minutes while there are any
        private static IEnumerator SendSaved()
        {
            yield return new WaitForSecondsRealtime(20f);
            while (true)
            {
                string[] files;
                try { files = Directory.Exists(SavedDir) ? Directory.GetFiles(SavedDir, "*.json") : new string[0]; }
                catch { files = new string[0]; }
                foreach (string f in files) yield return Post(f);
                yield return new WaitForSecondsRealtime(180f);
            }
        }

        // ---------------------------------------------------------- bits

        private static JObject Points()
        {
            var o = new JObject();
            var sm = ScoreManager.Instance;
            if (sm == null) return o;
            try { foreach (var kv in sm.Points) o[(kv.Key + 1).ToString()] = kv.Value; } catch (System.Exception ex) { TournamentPlugin.WarnOnce("Fallen.Points", ex); }
            return o;
        }

        internal static ClientInstance ClientOf(PlayerHealth p)
        {
            var v = p != null ? p.GetComponent<PlayerValues>() : null;
            return v != null ? v.playerClient : null;
        }

        private static string WeaponName(Weapon w)
        {
            try { return w.behaviour != null && !string.IsNullOrEmpty(w.behaviour.weaponName) ? w.behaviour.weaponName : w.GetType().Name; }
            catch { return w.GetType().Name; }
        }

        private static int Ms(float s) => Mathf.RoundToInt(s * 1000f);
        private static int C(float deg) => Mathf.RoundToInt(deg * 100f);
        private static double Round(float v) => Math.Round(v, 3);
        private static string Safe(string s) => new string((s ?? "").Where(char.IsLetterOrDigit).ToArray());

        private static string Gzip(string text)
        {
            using (var ms = new MemoryStream())
            {
                using (var gz = new GZipStream(ms, System.IO.Compression.CompressionLevel.Optimal, true))
                {
                    byte[] b = Encoding.UTF8.GetBytes(text);
                    gz.Write(b, 0, b.Length);
                }
                return Convert.ToBase64String(ms.ToArray());
            }
        }

        internal static string Sha(string s)
        {
            using (var h = SHA256.Create()) return Hex(h.ComputeHash(Encoding.UTF8.GetBytes(s)));
        }

        // Signed so strafth.com can tell the log came from the mod as it is. Not unbreakable (the key is in the dll),
        // but nothing typed into a request passes.
        private static string Sign(string what)
        {
            var parts = new[] { "a91c", "straftat", "4e07", "tournaments", "d2b8", "matchlog", "7f3e" };
            var key = new StringBuilder();
            for (int i = parts.Length - 1; i >= 0; i--) key.Append(parts[i]).Append(i * 3 % 7);
            using (var h = new HMACSHA256(Encoding.UTF8.GetBytes(key + Ids.Pc)))
                return Hex(h.ComputeHash(Encoding.UTF8.GetBytes(what)));
        }

        // lowercase hex of the first count bytes, or of all of them
        internal static string Hex(byte[] b, int count = -1) { return BitConverter.ToString(b, 0, count < 0 ? b.Length : count).Replace("-", "").ToLowerInvariant(); }
    }

    /// <summary>The PC's id in a match log: a one-way hash of the id every Dorsth mod keeps in the game's own saved
    /// settings (made here when none is there yet). The same for every Steam account on the PC and kept through a
    /// reinstall, which is what the alt check needs.</summary>
    internal static class Ids
    {
        private const string Key = "dorsth.id";
        private static string _pc;

        internal static string Pc
        {
            get
            {
                if (_pc != null) return _pc;
                try
                {
                    string id = PlayerPrefs.GetString(Key, "").Trim().ToLowerInvariant();
                    if (!System.Text.RegularExpressions.Regex.IsMatch(id, "^[0-9a-f]{32,64}$"))
                    {
                        id = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
                        PlayerPrefs.SetString(Key, id);
                        PlayerPrefs.Save();
                    }
                    _pc = MatchLog.Sha("straftat-tournaments|pc|" + id).Substring(0, 24);
                }
                catch { _pc = ""; }
                return _pc;
            }
        }
    }
}
