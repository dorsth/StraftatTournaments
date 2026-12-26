// Straftat Tournaments - a STRAFTAT mod (BepInEx 5). Dorsth was here.

using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Steamworks;
using UnityEngine;

namespace StraftatTournaments
{
    /// <summary>
    /// What the lobby agreed on, kept in the Steam lobby's own data so everyone with the mod sees the same thing:
    /// the spectators (the host picks them) and the map bans (the host starts them, the two captains take turns).
    /// A captain's ban goes in their own lobby member data, the host checks it's their turn and writes it down.
    /// </summary>
    internal static class LobbyState
    {
        private const string SpecKey = "dorsth_t_spec", BanKey = "dorsth_t_ban", ReqKey = "dorsth_t_req", SlotsKey = "dorsth_t_slots", SeatKey = "dorsth_t_seat", ModKey = "dorsth_t_mod", PoolKey = "dorsth_t_pool", CapsKey = "dorsth_t_caps", MatchKey = "dorsth_t_match", PanelKey = "dorsth_t_panel", LiveKey = "dorsth_t_live";

        internal sealed class Bans
        {
            public int Seq, Per;
            public List<string> Pool = new List<string>();
            public List<string> Banned = new List<string>();
            public ulong[] Caps = new ulong[2];
            public string[] CapNames = new string[2];

            // A captain can ban nothing on a turn ("none"). It is written down like a ban, as this entry, so the
            // turns and the count go on; it takes no map out.
            public const string None = "-";
            public int Left => Pool.Count - Banned.Count(m => m != None);
            public bool Done => Banned.Count >= Per * 2 || Left <= 1;
            public ulong Turn => Caps[Banned.Count % 2];
            public IEnumerable<string> Remaining => Pool.Where(m => !Banned.Contains(m));
        }

        internal static readonly HashSet<ulong> Spectators = new HashSet<ulong>();
        internal static Bans Ban;
        private static string _specRaw = "", _banRaw = "", _capsRaw = "";
        // the captains the host picked (at most one per team), otherwise each team's first player is its captain
        internal static readonly HashSet<ulong> Captains = new HashSet<ulong>();
        private static float _next;
        private static ulong _lobby;
        internal static string Note = "";

        // the match's map list before the bans cut it down, to put back when the bans are gone
        private static List<string> _mapsBefore, _mapsAfter;

        internal static bool InLobby
        {
            get { var s = SteamLobby.Instance; return s != null && s.inSteamLobby && s.CurrentLobbyID != 0; }
        }

        private static CSteamID Lobby => new CSteamID(SteamLobby.Instance.CurrentLobbyID);

        internal static ulong Me
        {
            get { try { return SteamUser.GetSteamID().m_SteamID; } catch { return 0; } }
        }

        internal static bool IsHost
        {
            get { try { return InLobby && SteamMatchmaking.GetLobbyOwner(Lobby).m_SteamID == Me; } catch { return false; } }
        }

        internal static bool HostLive;
        private const string RankedKey = "dorsth_t_ranked_s0";

        internal static bool IsSpectator(ulong steam) { return steam != 0 && Spectators.Contains(steam); }

        /// <summary>A player's name to show: the one given, or their Steam name when that's empty.</summary>
        internal static string NameOf(ulong steam, string name)
        {
            if (!string.IsNullOrWhiteSpace(name)) return name;
            try
            {
                string s = steam == Me ? SteamFriends.GetPersonaName() : SteamFriends.GetFriendPersonaName(new CSteamID(steam));
                if (!string.IsNullOrWhiteSpace(s)) return s;
            }
            catch (System.Exception ex) { TournamentPlugin.WarnOnce("Bans.NameOf", ex); }
            return "a player";
        }

        /// <summary>A match is on (the seats are locked until it's back to the lobby).</summary>
        internal static bool InMatch
        {
            get { var pm = PauseManager.Instance; return InLobby && pm != null && !pm.inMainMenu; }
        }

        internal static ulong LobbyId => InLobby ? SteamLobby.Instance.CurrentLobbyID : 0;

        internal static ulong HostId
        {
            get { try { return InLobby ? SteamMatchmaking.GetLobbyOwner(Lobby).m_SteamID : 0; } catch { return 0; } }
        }

        /// <summary>The match being played: the host makes a new id each time a match starts, the same for everyone.</summary>
        internal static string MatchId
        {
            get { try { return InLobby ? SteamMatchmaking.GetLobbyData(Lobby, MatchKey) ?? "" : ""; } catch { return ""; } }
        }

        internal static void NewMatch(bool restart)
        {
            if (!IsHost) return;
            var b = new byte[8];
            using (var r = System.Security.Cryptography.RandomNumberGenerator.Create()) r.GetBytes(b);
            SteamMatchmaking.SetLobbyData(Lobby, MatchKey, MatchLog.Hex(b));
            // whether this match was started from the panel (the map pool, outlines on, friendly fire off), for everyone's
            // match log. A rematch keeps what the last match had.
            if (!restart) SteamMatchmaking.SetLobbyData(Lobby, PanelKey, _panelStart ? "1" : "");
            _panelStart = false;
        }

        private static bool _panelStart;

        /// <summary>Was the match being played started from the panel, with the tournament's rules.</summary>
        internal static bool PanelMatch
        {
            get { try { return InLobby && SteamMatchmaking.GetLobbyData(Lobby, PanelKey) == "1"; } catch { return false; } }
        }

        // A match started from the panel plays by the tournament's rules: the map pool picked in the panel (its playlist and
        // swapper), enemy outlines on, friendly fire off, first to 6. The game's own lobby boxes are set, so it reads and shows them itself.
        private static void TournamentRules()
        {
            Updater.ApplyPool();
            try
            {
                var sl = SteamLobby.Instance;
                if (sl == null) return;
                if (sl.enemyOutlineToggle != null && !sl.enemyOutlineToggle.isOn) sl.enemyOutlineToggle.isOn = true;
                if (sl.friendlyFireToggle != null && sl.friendlyFireToggle.isOn) sl.friendlyFireToggle.isOn = false;
                // first to 6: the lobby's rounds dropdown counts from 2, so 4 is 6. Set on the dropdown, so the lobby shows it
                // too, and passed on with the game's own call (its change handler finds the dropdown by name, which only works
                // while the lobby window is open)
                var sm = SceneMotor.Instance;
                var rounds = sm != null ? HarmonyLib.Traverse.Create(sm).Field("roundAmountDropdown").GetValue() as TMPro.TMP_Dropdown : null;
                if (rounds != null)
                {
                    if (rounds.value != 4) rounds.value = 4;
                    if (sm.roundAmount != 6) sm.CmdChangeRoundAmount();
                }
            }
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); }
        }

        // a list of steam ids the host keeps on the lobby, read again only when its text changed
        private static void ReadIds(string key, ref string was, HashSet<ulong> ids)
        {
            string raw = SteamMatchmaking.GetLobbyData(Lobby, key) ?? "";
            if (raw == was) return;
            was = raw;
            ids.Clear();
            foreach (string s in raw.Split(',')) if (ulong.TryParse(s, out ulong id)) ids.Add(id);
        }

        internal static void Tick()
        {
            if (Time.unscaledTime < _next) return;
            // 5 times a second in the lobby, once a second in a match (each read of Steam's lobby data makes garbage)
            _next = Time.unscaledTime + (InMatch ? 1f : 0.2f);
            ulong lobby = LobbyId;
            if (lobby != _lobby)
            {
                // another lobby (or none): nothing from the last one carries over
                _lobby = lobby;
                Spectators.Clear();
                Ban = null;
                _specRaw = _banRaw = _capsRaw = "";
                Captains.Clear();
                _seatDone.Clear();
                _firstSeen.Clear(); _over.Clear();
                _told.Clear();
                Note = "";
                RestoreMaps(SceneMotor.Instance);
                if (!RankedClient.Handoff.InRanked)
                if (lobby != 0)
                {
                    try { SteamMatchmaking.SetLobbyMemberData(Lobby, ReqKey, ""); SteamMatchmaking.SetLobbyMemberData(Lobby, SeatKey, ""); } catch (System.Exception ex) { TournamentPlugin.WarnOnce("Bans.Tick", ex); }
                    // A new ordinary lobby starts with no spectator slots.
                    if (IsHost) TournamentPlugin.SpectatorSlots.Value = 0;
                }
            }
            RankedClient.Handoff.SetupTick();
            // The ranked tick can close the lobby. Never process its stale metadata.
            if (lobby == 0 || lobby != LobbyId || RankedClient.Returning) { HostLive = false; return; }
            bool ranked = RankedClient.Handoff.InRanked;
            string live = !ranked && Updater.Live ? "1" : "";
            if (IsHost && (SteamMatchmaking.GetLobbyData(Lobby, LiveKey) ?? "") != live) SteamMatchmaking.SetLobbyData(Lobby, LiveKey, live);
            HostLive = !ranked && (IsHost ? Updater.Live : SteamMatchmaking.GetLobbyData(Lobby, LiveKey) == "1");
            if (SteamMatchmaking.GetLobbyMemberData(Lobby, SteamUser.GetSteamID(), RankedKey) != "1")
                SteamMatchmaking.SetLobbyMemberData(Lobby, RankedKey, "1");
            // the host says its version too, or everyone sees "no mod" at the host
            if ((SteamMatchmaking.GetLobbyMemberData(Lobby, SteamUser.GetSteamID(), ModKey) ?? "") != TournamentPlugin.Version)
                SteamMatchmaking.SetLobbyMemberData(Lobby, ModKey, TournamentPlugin.Version);
            if (RankedClient.Handoff.InRanked)
            {
                if (RankedClient.Handoff.InDuos) TeamBoxes();
                return;
            }
            ReadIds(SpecKey, ref _specRaw, Spectators);
            ReadIds(CapsKey, ref _capsRaw, Captains);
            string ban = SteamMatchmaking.GetLobbyData(Lobby, BanKey) ?? "";
            if (ban != _banRaw)
            {
                _banRaw = ban;
                Ban = ParseBans(ban);
                if (Ban == null || !Ban.Done) RestoreMaps(SceneMotor.Instance);
            }
            // the host's map pool (1v1 or 2v2) is everyone's in the lobby
            string pool = SteamMatchmaking.GetLobbyData(Lobby, PoolKey) ?? "";
            if (!IsHost && pool != "" && pool != TournamentPlugin.Pool.Value) Updater.SetPool(pool);
            if (IsHost)
            {
                if (pool != TournamentPlugin.Pool.Value) SharePool();
                KeepSlots();
                FillSpectatorSlots();
                if (Ban != null && !Ban.Done) { NewCaptainIfGone(); TakeRequest(); }
                if (!InMatch) TakeSeats();
                CheckJoiners();
            }
            StayReady();
            TeamBoxes();
        }

        // The team boxes under the players in the lobby can show a team the game no longer has for that player: the game
        // changes its team list without telling the boxes (switching the gamemode to Teams puts everyone back on the default
        // teams, for one). The match is played with the game's list, which is what the panel shows, so the panel and the lobby
        // could disagree. Once a second in the lobby, a box that shows something else is set to the
        // game's team for that player. Only what the box shows is changed: nothing is sent, and picking a team in a box works as before.
        private static float _boxCheck;
        private static readonly HarmonyLib.AccessTools.FieldRef<PlayerListItem, TMPro.TMP_Dropdown> TeamBox =
            HarmonyLib.AccessTools.FieldRefAccess<PlayerListItem, TMPro.TMP_Dropdown>("teamIdDropdown");

        private static void TeamBoxes()
        {
            if (InMatch || !PlayingTeams || Time.unscaledTime < _boxCheck) return;
            _boxCheck = Time.unscaledTime + 1f;
            try
            {
                var lc = LobbyController.Instance;
                var sm = ScoreManager.Instance;
                if (lc == null || sm == null || lc.Steamidtolistiem == null) return;
                foreach (var c in ClientInstance.playerInstances.Values)
                {
                    if (c == null || !sm.PlayerIdToTeamId.TryGetValue(c.PlayerId, out int team)) continue;
                    if (!lc.Steamidtolistiem.TryGetValue(c.PlayerSteamID, out var rows) || rows == null) continue;
                    Box(rows.PlayerListItem, team);
                    Box(rows.PlayerListItemTab, team);
                }
            }
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); }
        }

        private static void Box(PlayerListItem row, int team)
        {
            if (row == null) return;
            var box = TeamBox(row);
            if (box != null && box.value != team && team >= 0 && team < box.options.Count) box.SetValueWithoutNotify(team);
        }

        // ---------------------------------------------------------- the lobby's players

        /// <summary>The Straftat Tournaments version someone in the lobby runs: "" without the mod (or before their data is in).</summary>
        internal static string ModOf(ulong steam)
        {
            if (steam == Me) return TournamentPlugin.Version;
            return InLobby ? SteamMatchmaking.GetLobbyMemberData(Lobby, new CSteamID(steam), ModKey) ?? "" : "";
        }

        internal static bool RankedMember(CSteamID lobby, CSteamID player) =>
            SteamMatchmaking.GetLobbyMemberData(lobby, player, ModKey) == TournamentPlugin.Version &&
            SteamMatchmaking.GetLobbyMemberData(lobby, player, RankedKey) == "1";

        internal static bool RankedLobbyVerified()
        {
            if (!InLobby) return false;
            var verified = new HashSet<ulong>();
            int n = SteamMatchmaking.GetNumLobbyMembers(Lobby);
            for (int i = 0; i < n; i++)
            {
                var id = SteamMatchmaking.GetLobbyMemberByIndex(Lobby, i);
                if (id.m_SteamID == 0 || ModOf(id.m_SteamID) != TournamentPlugin.Version ||
                    SteamMatchmaking.GetLobbyMemberData(Lobby, id, RankedKey) != "1") return false;
                verified.Add(id.m_SteamID);
            }
            // The game and Steam can see a join or departure at different times.
            return verified.Contains(Me) && ClientInstance.playerInstances.Values.All(c => c != null && verified.Contains(c.PlayerSteamID));
        }

        /// <summary>Below 0 when a is the older version, above 0 when it is newer.</summary>
        internal static int CompareVersions(string a, string b)
        {
            System.Version va, vb;
            if (!System.Version.TryParse(a, out va) || !System.Version.TryParse(b, out vb)) return string.CompareOrdinal(a, b);
            return va.CompareTo(vb);
        }

        internal sealed class Member
        {
            public ulong Steam;
            public int PlayerId, Team;
            public string Name;
        }

        private static readonly HarmonyLib.AccessTools.FieldRef<GameManager, bool> PlayingTeamsField =
            HarmonyLib.AccessTools.FieldRefAccess<GameManager, bool>("playingTeams");

        /// <summary>Teams mode in the lobby settings (otherwise everyone plays for themselves).</summary>
        internal static bool PlayingTeams
        {
            get { try { var gm = GameManager.Instance; return gm != null && PlayingTeamsField(gm); } catch { return false; } }
        }

        /// <summary>The team someone picked in the lobby, as the game keeps it. Only reads: the game's own lookup
        /// makes up a team when there's none yet, which a client mustn't do.</summary>
        internal static int TeamOf(int playerId)
        {
            var sm = ScoreManager.Instance;
            return sm != null && sm.PlayerIdToTeamId.TryGetValue(playerId, out int team) ? team : playerId;
        }

        internal static List<Member> Members()
        {
            var list = new List<Member>();
            foreach (var c in ClientInstance.playerInstances.Values)
            {
                if (c == null) continue;
                list.Add(new Member { Steam = c.PlayerSteamID, PlayerId = c.PlayerId, Team = TeamOf(c.PlayerId), Name = Updater.Plain(c.PlayerName) });
            }
            // the lobby's own order: the players by when they joined, then the spectators
            list.Sort((a, b) =>
            {
                int sa = IsSpectator(a.Steam) ? 1 : 0, sb = IsSpectator(b.Steam) ? 1 : 0;
                return sa != sb ? sa.CompareTo(sb) : a.PlayerId.CompareTo(b.PlayerId);
            });
            return list;
        }

        // ---------------------------------------------------------- spectators (host)

        /// <summary>Team slots: the game's own player count for the lobby.</summary>
        internal static int TeamSlots
        {
            get { var sl = SteamLobby.Instance; return sl != null ? sl.maxPlayers : 4; }
        }

        /// <summary>Spectator slots on top of the team slots: the host's setting, which everyone reads from the lobby.</summary>
        internal static int SpectatorSlots
        {
            get
            {
                if (!InLobby) return 0;
                if (RankedClient.Handoff.InRanked) return 0;
                if (IsHost) return Mathf.Clamp(TournamentPlugin.SpectatorSlots.Value, 0, 6);
                int.TryParse(SteamMatchmaking.GetLobbyData(Lobby, SlotsKey) ?? "", out int n);
                return Mathf.Clamp(n, 0, 6);
            }
        }

        /// <summary>Every player is ready (the spectators always count as ready).</summary>
        internal static bool PlayersReady()
        {
            var sl = SteamLobby.Instance;
            if (sl == null) return false;
            int n = 0;
            foreach (var no in sl.players)
            {
                var c = no != null ? no.GetComponent<ClientInstance>() : null;
                if (c == null || IsSpectator(c.PlayerSteamID)) continue;
                if (!c.Ready) return false;
                n++;
            }
            return n > 0;
        }

        /// <summary>How many players are in the match, spectators left out.</summary>
        internal static int Playing()
        {
            int n = 0;
            var sl = SteamLobby.Instance;
            if (sl == null) return 0;
            foreach (var no in sl.players)
            {
                var c = no != null ? no.GetComponent<ClientInstance>() : null;
                if (c != null && !IsSpectator(c.PlayerSteamID)) n++;
            }
            return n;
        }

        internal static bool TeamsFull => Playing() >= TeamSlots;

        /// <summary>How many in the lobby spectate (the spectator slots can't go below that).</summary>
        internal static int Watching => Members().Count(m => IsSpectator(m.Steam));

        /// <summary>The host moves someone between playing and spectating. Says why not, or "" when it's done.</summary>
        internal static string ToggleSpectator(ulong steam)
        {
            if (!IsHost || steam == 0) return "";
            if (InMatch) return "the seats are locked during a match";
            var set = new HashSet<ulong>(Spectators);
            if (set.Remove(steam))
            {
                if (TeamsFull) return "the teams are full";
            }
            else
            {
                // a spectator takes one of the spectator slots: there has to be a free one
                if (Watching >= SpectatorSlots) return SpectatorSlots == 0 ? "open a spectator slot first" : "open another spectator slot first";
                set.Add(steam);
            }
            WriteSpectators(set);
            return "";
        }

        // A player picks their own seat in the lobby: the host's game does it, so it asks there (the ask is numbered,
        // each one is done once). The host just takes the seat.
        private static int _seatAsk;
        private static readonly Dictionary<ulong, string> _seatDone = new Dictionary<ulong, string>();

        internal static string AskSeat(bool spectate)
        {
            if (!InLobby) return "";
            if (InMatch) return "the seats are locked during a match";
            if (IsSpectator(Me) == spectate) return "";
            if (IsHost) return ToggleSpectator(Me);
            if (spectate && Watching >= SpectatorSlots) return SpectatorSlots == 0 ? "the host hasn't opened a spectator slot" : "the spectator slots are full";
            if (!spectate && TeamsFull) return "the teams are full";
            _seatAsk++;
            SteamMatchmaking.SetLobbyMemberData(Lobby, SeatKey, _seatAsk + ":" + (spectate ? "spec" : "play"));
            return "";
        }

        private static void TakeSeats()
        {
            foreach (var m in Members())
            {
                if (m.Steam == Me) continue;
                string ask = SteamMatchmaking.GetLobbyMemberData(Lobby, new CSteamID(m.Steam), SeatKey) ?? "";
                if (ask == "" || (_seatDone.TryGetValue(m.Steam, out var done) && done == ask)) continue;
                _seatDone[m.Steam] = ask;
                bool spectate = ask.EndsWith(":spec");
                if (IsSpectator(m.Steam) != spectate) ToggleSpectator(m.Steam);
            }
        }

        // Joining into a spectator seat needs the mod (without it the game sees a full lobby and leaves again). The
        // host is told who that was, once per player.
        private static readonly Dictionary<ulong, float> _firstSeen = new Dictionary<ulong, float>();
        private static readonly HashSet<ulong> _told = new HashSet<ulong>();

        // Someone past the team slots without the mod: their game leaves the lobby by itself within a second ("Lobby is
        // full"), so the host is told also when they are already gone.
        private static readonly HashSet<ulong> _over = new HashSet<ulong>();
        private static readonly List<ulong> _gone = new List<ulong>();
        private static void CheckJoiners()
        {
            var sl = SteamLobby.Instance;
            int n = SteamMatchmaking.GetNumLobbyMembers(Lobby);
            var here = new HashSet<ulong>();
            for (int i = 0; i < n; i++)
            {
                var id = SteamMatchmaking.GetLobbyMemberByIndex(Lobby, i);
                ulong steam = id.m_SteamID;
                here.Add(steam);
                if (steam == Me) continue;
                if (!_firstSeen.ContainsKey(steam)) _firstSeen[steam] = Time.unscaledTime;
                if (n > sl.maxPlayers) _over.Add(steam);
                // only past the game's own player limit, after a moment for their data to come in
                if (n <= sl.maxPlayers || Time.unscaledTime - _firstSeen[steam] < 1.5f || _told.Contains(steam)) continue;
                if ((SteamMatchmaking.GetLobbyMemberData(Lobby, id, ModKey) ?? "") != "") { _over.Remove(steam); continue; }
                Tell(steam);
            }
            _gone.Clear();
            foreach (ulong steam in _over) if (!here.Contains(steam)) _gone.Add(steam);
            foreach (ulong steam in _gone)
            {
                _over.Remove(steam);
                if (!_told.Contains(steam) && _firstSeen.TryGetValue(steam, out float at) && Time.unscaledTime - at < 3f) Tell(steam);
                _firstSeen.Remove(steam);
            }
        }

        /// <summary>The host turns someone away from a spectator seat (no mod): kicked, and told once.</summary>
        internal static void TurnAway(FishNet.Connection.NetworkConnection owner, ulong steam)
        {
            GameManager.Instance.CmdKickPlayer(owner, "Spectating this lobby needs the Straftat Tournaments mod");
            if (!_told.Contains(steam)) Tell(steam);
        }

        private static void Tell(ulong steam)
        {
            _told.Add(steam);
            string name = Updater.Plain(SteamFriends.GetFriendPersonaName(new CSteamID(steam)));
            Note = name + " was sent away from a spectator seat: no Straftat Tournaments";
            Popup.Say(name + " can't spectate", "They don't have Straftat Tournaments, so they were sent away from the spectator seat.");
        }

        // a spectator is always ready, so they never hold up the start or the bans
        private static float _readyCheck;
        private static void StayReady()
        {
            if (InMatch || !IsSpectator(Me) || Time.unscaledTime < _readyCheck) return;
            _readyCheck = Time.unscaledTime + 1f;
            var c = ClientInstance.Instance;
            if (c != null && !c.Ready) c.ServerSetPlayerReadyState(true);
        }

        /// <summary>The host starts the match from the panel once every player is ready: after the bans, or without any.</summary>
        internal static void StartMatch()
        {
            if (!IsHost || InMatch) return;
            if (Ban != null && !Ban.Done) { Note = "the map bans aren't done yet"; return; }
            if (!PlayersReady()) { Note = "everyone has to be ready first"; return; }
            var pm = PauseManager.Instance;
            if (pm == null) return;
            TournamentRules();
            _panelStart = true;
            if (Panel.IsOpen) Panel.Toggle();
            pm.StartGameSteam();
        }

        /// <summary>The host tells the lobby which map pool it plays.</summary>
        internal static void SharePool()
        {
            if (!IsHost) return;
            SteamMatchmaking.SetLobbyData(Lobby, PoolKey, TournamentPlugin.Pool.Value);
            _next = 0f;
        }

        /// <summary>The host puts someone in a spectator slot as they join.</summary>
        internal static void MarkSpectator(ulong steam)
        {
            if (!IsHost || steam == 0 || !Spectators.Add(steam)) return;
            SaveSpectators();
        }

        /// <summary>The host takes someone out of the spectators (gone from the lobby).</summary>
        internal static void UnmarkSpectator(ulong steam)
        {
            if (!IsHost || !Spectators.Remove(steam)) return;
            SaveSpectators();
        }

        private static void SaveSpectators()
        {
            WriteSpectators(new HashSet<ulong>(Spectators));
            _specRaw = SteamMatchmaking.GetLobbyData(Lobby, SpecKey) ?? "";
        }

        // A spectator who left is a spectator no more: back in the lobby they'd be kept out of the match. Still here is
        // in the Steam lobby or in the game (a player the game has without Steam, like a test stand-in).
        private static readonly HashSet<ulong> _here = new HashSet<ulong>();
        private static readonly List<ulong> _left = new List<ulong>();
        private static void DropLeftSpectators()
        {
            if (Spectators.Count == 0) return;
            _here.Clear();
            int n = SteamMatchmaking.GetNumLobbyMembers(Lobby);
            for (int i = 0; i < n; i++) _here.Add(SteamMatchmaking.GetLobbyMemberByIndex(Lobby, i).m_SteamID);
            foreach (var c in ClientInstance.playerInstances.Values) if (c != null) _here.Add(c.PlayerSteamID);
            _left.Clear();
            foreach (ulong s in Spectators) if (!_here.Contains(s)) _left.Add(s);
            if (_left.Count == 0) return;
            foreach (ulong s in _left) Spectators.Remove(s);
            SaveSpectators();
        }

        private static void WriteSpectators(HashSet<ulong> set)
        {
            SteamMatchmaking.SetLobbyData(Lobby, SpecKey, string.Join(",", set.Select(s => s.ToString())));
            _next = 0f;
        }

        // the host keeps room in the lobby for the spectators: Steam's member limit and the connection limit
        private static float _slotsCheck;
        private static void KeepSlots()
        {
            if (Time.unscaledTime < _slotsCheck) return;
            _slotsCheck = Time.unscaledTime + 1f;
            var sl = SteamLobby.Instance;
            DropLeftSpectators();
            // never fewer spectator slots than there are spectators
            if (Watching > TournamentPlugin.SpectatorSlots.Value) TournamentPlugin.SpectatorSlots.Value = Mathf.Min(6, Watching);
            int extra = SpectatorSlots, total = sl.maxPlayers + extra;
            if ((SteamMatchmaking.GetLobbyData(Lobby, SlotsKey) ?? "") != extra.ToString())
                SteamMatchmaking.SetLobbyData(Lobby, SlotsKey, extra.ToString());
            if (SteamMatchmaking.GetLobbyMemberLimit(Lobby) != total) SteamMatchmaking.SetLobbyMemberLimit(Lobby, total);
            try
            {
                var tr = FishNet.InstanceFinder.TransportManager?.Transport;
                if (tr != null && tr.GetMaximumClients() != total - 1)
                {
                    tr.SetMaximumClients(total - 1);
                    var fs = FishySteamworks(sl);
                    if (fs != null && !ReferenceEquals(fs, tr)) fs.SetMaximumClients(total - 1);
                }
            }
            catch (Exception e) { TournamentPlugin.LogErrorOnce(e); }
        }

        internal static readonly HarmonyLib.AccessTools.FieldRef<SteamLobby, global::FishySteamworks.FishySteamworks> FishySteamworks =
            HarmonyLib.AccessTools.FieldRefAccess<SteamLobby, global::FishySteamworks.FishySteamworks>("_fishySteamworks");

        // whoever joins once the team slots are taken gets a spectator slot
        private static void FillSpectatorSlots()
        {
            var sl = SteamLobby.Instance;
            int team = 0;
            HashSet<ulong> set = null;
            foreach (var no in sl.players)
            {
                var c = no != null ? no.GetComponent<ClientInstance>() : null;
                if (c == null || c.PlayerSteamID == 0 || IsSpectator(c.PlayerSteamID)) continue;
                if (++team <= sl.maxPlayers) continue;
                // past the team slots without the mod: no seat, they are sent away (once their lobby data had a moment to come in)
                if (ModOf(c.PlayerSteamID) == "")
                {
                    if (_firstSeen.TryGetValue(c.PlayerSteamID, out float seen) && Time.unscaledTime - seen > 1.5f && c.Owner != null && GameManager.Instance != null)
                    {
                        TurnAway(c.Owner, c.PlayerSteamID);
                    }
                    continue;
                }
                if (set == null) set = new HashSet<ulong>(Spectators);
                set.Add(c.PlayerSteamID);
            }
            if (set != null) WriteSpectators(set);
        }

        // ---------------------------------------------------------- map bans

        /// <summary>Starts the bans (host): the pool is the playlist the match would use, a captain per team.</summary>
        internal static void StartBans(int per)
        {
            if (!IsHost) return;
            Updater.ApplyPool();
            var pool = CurrentPool();
            pool.Sort(StringComparer.OrdinalIgnoreCase);       // The maps in the ban window by name
            if (pool.Count < 2) { Note = "pick a playlist with at least 2 maps first"; return; }
            var teams = Members().Where(m => !IsSpectator(m.Steam)).GroupBy(m => m.Team).ToList();
            if (teams.Count != 2) { Note = "map bans need two teams (1v1 or 2v2), there are " + teams.Count; return; }
            if (!PlayersReady()) { Note = "everyone has to be ready first"; return; }
            var b = new Bans { Seq = (Ban?.Seq ?? 0) + 1, Per = Mathf.Clamp(per, 1, 20), Pool = pool };
            for (int i = 0; i < 2; i++)
            {
                // The picked captain, else the first player with the mod (only they can ban), else the first player.
                var cap = teams[i].FirstOrDefault(m => Captains.Contains(m.Steam))
                    ?? teams[i].OrderBy(m => m.PlayerId).FirstOrDefault(m => ModOf(m.Steam) != "")
                    ?? teams[i].OrderBy(m => m.PlayerId).First();
                b.Caps[i] = cap.Steam;
                b.CapNames[i] = cap.Name;
            }
            Note = "";
            Write(b);
        }

        /// <summary>Is this player a captain: in the bans going on, or picked by the host for the next ones.</summary>
        internal static bool IsCaptain(ulong steam)
        {
            return Ban != null ? Ban.Caps.Contains(steam) : Captains.Contains(steam);
        }

        /// <summary>The host makes someone their team's captain (bans going on change over to them too).</summary>
        internal static void MakeCaptain(ulong steam)
        {
            if (!IsHost || steam == 0 || IsSpectator(steam)) return;
            var all = Members();
            var me = all.FirstOrDefault(m => m.Steam == steam);
            if (me == null) return;
            var mates = new HashSet<ulong>(all.Where(m => m.Team == me.Team).Select(m => m.Steam));
            var set = new HashSet<ulong>(Captains.Where(c => !mates.Contains(c))) { steam };
            SteamMatchmaking.SetLobbyData(Lobby, CapsKey, string.Join(",", set.Select(c => c.ToString())));
            if (Ban != null)
            {
                int i = Array.FindIndex(Ban.Caps, c => mates.Contains(c));
                // (their team's captain left: the one who's gone, unless the other team's is still here)
                if (i < 0)
                {
                    var here = new HashSet<ulong>(all.Select(m => m.Steam));
                    i = Array.FindIndex(Ban.Caps, c => !here.Contains(c));
                }
                if (i >= 0)
                {
                    Ban.Caps[i] = steam;
                    Ban.CapNames[i] = me.Name;
                    Write(Ban);
                }
            }
            Note = "";
            _next = 0f;
        }

        // The captain whose turn it is left the lobby: the turn goes to the first player of their team still here.
        // Their team is the one the other captain isn't on.
        private static void NewCaptainIfGone()
        {
            int i = Ban.Banned.Count % 2;
            var all = Members();
            if (all.Any(m => m.Steam == Ban.Caps[i])) return;
            var teams = all.Where(m => !IsSpectator(m.Steam)).GroupBy(m => m.Team).ToList();
            var other = all.FirstOrDefault(m => m.Steam == Ban.Caps[1 - i]);
            var theirs = teams.FirstOrDefault(t => other == null ? teams.Count == 2 && t == teams[i] : t.Key != other.Team);
            var next = theirs?.OrderBy(m => m.PlayerId).FirstOrDefault();
            if (next == null || next.Steam == Ban.Caps[1 - i]) return;
            Ban.Caps[i] = next.Steam;
            Ban.CapNames[i] = next.Name;
            Write(Ban);
        }

        internal static void ResetBans()
        {
            if (!IsHost) return;
            SteamMatchmaking.SetLobbyData(Lobby, BanKey, "");
            Note = "";
            RestoreMaps(SceneMotor.Instance);
            _next = 0f;
        }

        /// <summary>A captain bans a map on their turn, or none (Bans.None); the host writes it down.</summary>
        internal static void RequestBan(string map)
        {
            if (Ban == null || Ban.Done || Ban.Turn != Me) return;
            SteamMatchmaking.SetLobbyMemberData(Lobby, ReqKey, Ban.Seq + ":" + Ban.Banned.Count + ":" + map);
            _next = 0f;
        }

        private static void TakeRequest()
        {
            ulong turn = Ban.Turn;
            string req = SteamMatchmaking.GetLobbyMemberData(Lobby, new CSteamID(turn), ReqKey) ?? "";
            string[] parts = req.Split(new[] { ':' }, 3);
            if (parts.Length != 3) return;
            if (parts[0] != Ban.Seq.ToString() || parts[1] != Ban.Banned.Count.ToString()) return;
            string map = parts[2];
            if (map != Bans.None && (!Ban.Pool.Contains(map) || Ban.Banned.Contains(map))) return;
            Ban.Banned.Add(map);
            Write(Ban);
        }

        private static List<string> CurrentPool()
        {
            var mm = MapsManager.Instance;
            if (mm != null && mm.activePlaylistIndex >= 0 && mm.activePlaylistIndex < mm.Playlists.Count)
                return mm.Playlists[mm.activePlaylistIndex].Maps.Distinct().Where(m => mm.allMapsDict.ContainsKey(m)).ToList();
            var motor = SceneMotor.Instance;
            return motor != null ? motor.PlayListMaps.Distinct().ToList() : new List<string>();
        }

        private static void Write(Bans b)
        {
            var j = new JObject
            {
                ["s"] = b.Seq,
                ["per"] = b.Per,
                ["pool"] = new JArray(b.Pool),
                ["out"] = new JArray(b.Banned),
                ["caps"] = new JArray(b.Caps.Select(c => c.ToString())),
                ["names"] = new JArray(b.CapNames.Select(n => n ?? "")),
            };
            string raw = j.ToString(Newtonsoft.Json.Formatting.None);
            if (raw.Length > 8000) { Note = "that playlist is too big to ban from"; return; }
            SteamMatchmaking.SetLobbyData(Lobby, BanKey, raw);
            _next = 0f;
        }

        private static Bans ParseBans(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            try
            {
                var j = JObject.Parse(raw);
                var b = new Bans { Seq = (int)j["s"], Per = (int)j["per"] };
                b.Pool = j["pool"].Select(t => (string)t).ToList();
                b.Banned = j["out"].Select(t => (string)t).ToList();
                var caps = j["caps"].Select(t => ulong.Parse((string)t)).ToArray();
                var names = j["names"].Select(t => (string)t).ToArray();
                if (caps.Length != 2) return null;
                b.Caps = caps;
                b.CapNames = names.Length == 2 ? names : new[] { "", "" };
                return b;
            }
            catch { return null; }
        }

        /// <summary>The host starts a match: with the bans done, its maps are the ones left. Without, the maps the
        /// bans took out come back.</summary>
        internal static void ApplyBans(SceneMotor motor)
        {
            if (motor == null) return;
            if (Ban == null || !Ban.Done || !IsHost) { RestoreMaps(motor); return; }
            var left = Ban.Remaining.ToList();
            if (left.Count == 0) return;
            // already playing these (a rematch): the game goes on through its queue, the maps not played yet first,
            // like its own playlists. Shuffling again here made every rematch start over
            if (_mapsAfter != null && motor.PlayListMaps.SequenceEqual(_mapsAfter) && motor.PlayListMapsQueue.Count == left.Count) return;
            if (_mapsAfter == null || !motor.PlayListMaps.SequenceEqual(_mapsAfter)) _mapsBefore = new List<string>(motor.PlayListMaps);
            SetMaps(motor, left);
            _mapsAfter = left;
            TournamentPlugin.Log.LogInfo("Straftat Tournaments: playing the maps left after bans: " + string.Join(", ", left));
        }

        private static void RestoreMaps(SceneMotor motor)
        {
            if (_mapsAfter == null) return;
            // only if it's still the banned list: a map list picked since then stays
            if (motor != null && _mapsBefore != null && motor.PlayListMaps.SequenceEqual(_mapsAfter)) SetMaps(motor, _mapsBefore);
            _mapsBefore = _mapsAfter = null;
        }

        internal static void SetMaps(SceneMotor motor, List<string> maps)
        {
            var copy = new List<string>(maps);
            motor.PlayListMaps.Clear();
            motor.PlayListMaps.AddRange(copy);
            var shuffled = new List<string>(copy);
            motor.Shuffle(shuffled);
            motor.PlayListMapsQueue.Clear();
            foreach (string m in shuffled) motor.PlayListMapsQueue.Enqueue(m);
        }
    }
}
