using System;
using FishNet.Object.Synchronizing;
using Steamworks;
using UnityEngine.SceneManagement;

namespace StraftatTournaments
{
    internal static partial class RankedClient
    {
        internal sealed partial class Handoff
        {
            internal enum TestMode { Standard, Drill, Recover, Duo }
            internal static bool SearchingDuos => (_returning ?? _setup ?? _handoff)?.Duo ?? _requestMode == TestMode.Duo;
            private bool Duo => _mode == TestMode.Duo;
            private string QueueRoute => Duo ? "2v2/queue" : "queue";
            private int Size => Duo ? DuoRoster.Size : 2;
            private string MatchMode => Duo ? "2v2" : Mode;
            internal static bool InDuos => (_setup ?? _handoff)?.Duo == true;
            private const string ScoreKey = PairKey + "_points";
            private static TestMode _requestMode;
            private static RecoveryTicket _ticket;
            private static ulong _holdOwner;
            private static double _holdUntil;

            internal static int QueueWait => _holdOwner == LobbyState.Me
                ? Math.Max(0, (int)Math.Ceiling(_holdUntil - Now)) : 0;

            internal static void HoldQueue(double until)
            {
                _holdOwner = LobbyState.Me;
                _holdUntil = until;
            }
            private readonly TestMode _mode;
            private readonly RecoveryTicket _resume;
            private string _intent, _poolHash, _lastSent, _confirmed;
            private int _seedHost, _seedGuest, _observedHost, _observedGuest;
            private double _scoreDeadline;
            private bool _seenStart, _scoreInvalid, _applied, _second;
            private static CrashCheckpoint _disk;
            private static bool _checkedDisk;
            private SyncDictionary<int,int> _points;
            private bool _dirty;
            private string _gameTag;
            private string GameTag => _gameTag ??= MatchLog.Sha(Build + "|" + _rules + (_second ? "|2" : "|1")).Substring(0,16);
            private string _rounds = RankedRounds.Missing;
            private LocalMatchReport _localReport;

            internal static int SecondsLeft => _ticket == null || _ticket.Expires <= Now || _ticket.Owner != LobbyState.Me ? 0 :
                Math.Max(0, (int)Math.Ceiling(_ticket.Expires - Now));
            internal static bool NeedsPeerClock => _ticket?.SawDisconnect == false;

            internal static void CheckRelaunch()
            {
                if (_checkedDisk || Active || Returning || !RoomClosed || PauseManager.Instance == null ||
                    !PauseManager.Instance.inMainMenu || LobbyState.Me == 0 || !SteamUser.BLoggedOn()) return;
                _checkedDisk = true;
                try
                {
                    _disk = new CrashCheckpoint(BepInEx.Paths.ConfigPath);
                    _ticket = _disk.Take(LobbyState.Me, DateTime.UtcNow, Now);
                    if (_ticket == null) return;
                    HoldQueue(_ticket.Expires);
                    Trace("found a saved score, waiting for private recovery");
                    Ranked.PromptReconnect();
                }
                catch (Exception e) { TournamentPlugin.WarnOnce("Ranked.Recovery", e); }
            }

            private RecoveryTicket Point(bool witnessed) => new RecoveryTicket(_me, _peer, _poolHash, GameTag, TargetWins,
                _host ? _observedHost : _observedGuest, _host ? _observedGuest : _observedHost,
                _second, _host, Now + CrashCheckpoint.Window, witnessed, _rounds,
                _delivery?.Binding ?? "", _delivery?.Cycle ?? 0);

            private static void ForgetCheckpoint()
            {
                _ticket = null;
                _disk?.Store(null, DateTime.UtcNow);
            }

            private void ScoreChanged(SyncDictionaryOperation op, int team, int value, bool server) => _dirty = true;

            private void StopTracking()
            {
                if (_points != null) _points.OnChange -= ScoreChanged;
                _points = null;
            }

            internal static bool SelectMode(TestMode mode)
            {
                if (mode == TestMode.Recover || QueueWait > 0 || SecondsLeft > 0) return false;
                if (mode == TestMode.Duo && (!_chatReady || !_voiceReady))
                {
                    Popup.Say("Ranked 2v2", "Team chat unavailable. Check your mod version.", topClose:true);
                    return false;
                }
                _requestMode = mode;
                ForgetCheckpoint();
                return true;
            }

            // Both clients and the Worker confirmed this room before the return deadline.
            // Allow one pool request (15s) and a brief rules sync without renewing the ticket.
            private double? _rejoinedAt;
            private bool BeginRecoveredSetup(double now)
            {
                if (_rejoinedAt.HasValue || _resume == null || _resume != _ticket ||
                    !_resume.Valid(_me, _peer, _resume.Pool, now)) return false;
                _rejoinedAt = now;
                _reservedUntil = now + 25;
                return true;
            }

            private bool ResumeValid() => _resume != null && _ticket == _resume &&
                Reserved && _resume.Valid(_me, _peer, _poolHash, _rejoinedAt ?? Now);

            // Intent is part of both clients' existing rule digest. A normal
            // search can never be seeded by a tester choosing a different mode.
            private bool BindTest(string playlist, string swapper)
            {
                _poolHash = MatchLog.Sha(playlist + "|" + swapper);
                _intent = "standard";
                if (_mode == TestMode.Drill)
                {
                    _rounds = RankedRounds.Drill;
                    _intent = "drill-4-2";
                    _seedHost = 4;
                    _seedGuest = 2;
                }
                if (_mode != TestMode.Recover) return true;
                if (!ResumeValid()) return false;
                _seedHost = _host ? _resume.Mine : _resume.Theirs;
                _seedGuest = _host ? _resume.Theirs : _resume.Mine;
                _second = _resume.Second;
                _rounds = _resume.Rounds;
                // A replacement room continues one result. Only a rematch gets a new tag.
                _gameTag = _resume.Tag;
                _intent = $"resume|{_resume.Tag}|{_seedHost}|{_seedGuest}|{_second}";
                return true;
            }

            private void ConfirmIntent()
            {
                if (_mode == TestMode.Recover)
                {
                    Trace($"recovery agreed {GameTag} target {TargetWins} host {_seedHost} guest {_seedGuest}");
                    ForgetCheckpoint();
                    HoldQueue(0);
                    // Both clients have rejoined. Give the replacement room its own Ready period.
                    _reservedUntil = Now + 96;
                }
                Trace($"{(_reporting ? "ranked" : "unrated")} {_mode}, opening score host {_seedHost} guest {_seedGuest}");
            }

            private bool Teams(out int host, out int guest)
            {
                host = guest = -1;
                var score = ScoreManager.Instance;
                if (score == null || ClientInstance.playerInstances.Count != 2) return false;
                foreach (var entry in ClientInstance.playerInstances)
                {
                    var p = entry.Value;
                    if (p == null || !score.PlayerIdToTeamId.TryGetValue(entry.Key, out int team)) return false;
                    if (p.PlayerSteamID == Host) host = team;
                    else if (p.PlayerSteamID == (_host ? _peer : _me)) guest = team;
                }
                return host >= 0 && guest >= 0 && host != guest;
            }

            // Native StartGame resets the score before the map loads. Never
            // seed from a scene callback, a regular lobby or a rematch.
            private static void RestoreAfterReset(GameManager __instance)
            {
                var room = _setup;
                if (room == null || !room._host || !room._launching || !room._playing ||
                    room._finished || room._loaded || room._applied || room._mode == TestMode.Standard ||
                    room._seedHost + room._seedGuest == 0 || room._scoreInvalid) return;
                try
                {
                    int host = 0, guest = 1;
                    if (__instance == GameManager.Instance && room._me == _account &&
                        room.CanContinue() && (room.Duo ? room._duoRecovery && room._verifiedTeams && room.ObservedTeams()
                            : room.Teams(out host, out guest)))
                    {
                        var scores = ScoreManager.Instance;
                        var id = new Guid(MatchLog.Sha("match|" + room.GameTag).Substring(0,32));
                        var restore = new ScoreRestore(id, room.TargetWins, room._seedHost, room._seedGuest);
                        room._applied = restore.Apply(id, FishNet.InstanceFinder.NetworkManager.IsServer,
                            host,guest,scores.GetPoints,scores.AddPoints);
                        if (room._applied)
                        {
                            Trace($"host restored {room._seedHost}-{room._seedGuest} after native reset");
                            return;
                        }
                    }
                }
                catch (Exception e) { TournamentPlugin.LogErrorOnce(e); }
                room._scoreInvalid = true;
                Trace("score restore failed, aborting test");
            }

            // Compare a digest of each client's own reading of the native scoreboard.
            private void TrackScore()
            {
                if (_disk?.Error is Exception error)
                {
                    TournamentPlugin.WarnOnce("Ranked.Checkpoint", error);
                    _disk = null;
                    Popup.Say("Ranked", "Could not save for restart. Keep the game open.", topClose:true);
                }
                var points = ScoreManager.Instance?.Points;
                if (_points != points)
                {
                    StopTracking();
                    _points = points;
                    if (points != null) points.OnChange += ScoreChanged;
                    _dirty = true;
                }
                // Reuse LobbyState.Tick only until the peer confirms a change.
                if (!_dirty && _confirmed != null) return;
                if (_scoreDeadline == 0) _scoreDeadline = Now + 5;
                if (_scoreInvalid || !_seenStart && Now >= _scoreDeadline)
                {
                    _scoreInvalid = true;
                    Interrupt(_menu, "Opening score could not be verified. Test stopped.");
                    return;
                }
                if (!Teams(out int host, out int guest)) return;
                _dirty = false;
                var scores = ScoreManager.Instance;
                int h = scores.GetPoints(host), g = scores.GetPoints(guest);
                if (!_seenStart)
                {
                    if (h != _seedHost || g != _seedGuest) return;
                    _seenStart = true;
                    Trace($"opening score confirmed {GameTag} host {h} guest {g}");
                    // A return game starts fresh, even after a recovered opener.
                    bool resumed = _mode == TestMode.Recover && _resume.Tag == GameTag;
                    if (resumed && _reporting && (_delivery == null ||
                        !_delivery.Resume(true, h, g, _host ? h : g, _host ? g : h, _resume.Cycle)))
                    {
                        _scoreInvalid = true;
                        Interrupt(_menu, "Ranked score could not be restored.");
                        return;
                    }
                    if (_delivery != null) TournamentPlugin.I.StartCoroutine(Presence(_delivery));
                    _localReport = _mode == TestMode.Drill || _rounds == RankedRounds.Drill || TargetWins != 6
                        ? null : LocalMatchReport.Begin(Build, GameTag, _host, _second, resumed, h, g, _rounds);
                }
                if (h < _observedHost || g < _observedGuest || h >= TargetWins || g >= TargetWins)
                {
                    if (_confirmed != null) ForgetCheckpoint();
                    _confirmed = null;
                    _lastSent = null;
                    return;
                }
                if (_lastSent == null || h != _observedHost || g != _observedGuest)
                {
                    _observedHost = h;
                    _observedGuest = g;
                    _confirmed = null;
                    _lastSent = MatchLog.Sha($"{GameTag}|{h}|{g}");
                    SteamMatchmaking.SetLobbyMemberData(_lobby, ScoreKey, _lastSent);
                }
                if (_confirmed != _lastSent &&
                    SteamMatchmaking.GetLobbyMemberData(_lobby, new CSteamID(_peer), ScoreKey) == _lastSent)
                {
                    _confirmed = _lastSent;
                    if (h == 0 && g == 0 && _rounds != RankedRounds.Drill) _rounds = "";
                    _rounds = RankedRounds.Advance(_rounds, h, g);
                    _localReport?.Checkpoint(h, g);
                    SendScore(h, g, false);
                    _disk?.Store(Point(false), DateTime.UtcNow);
                    Trace($"checkpoint {GameTag} host {h} guest {g}");
                    if (!_reporting && _mode != TestMode.Standard)
                        Popup.Say("Ranked test", $"Both scores confirmed. Host {h}–{g} guest. First to {TargetWins}.", topClose:true);
                }
            }

            private void CloseSession(string reason)
            {
                HideMatchup();
                StopTracking();
                if (!_playing) return;
                bool recoverable = CanSaveInterruption(reason);
                // A lost score checkpoint prevents recovery, not the queue hold.
                if (!_finished && _seenStart && _me == LobbyState.Me &&
                    SceneManager.GetActiveScene().name != "VictoryScene")
                {
                    HoldQueue(Now + CrashCheckpoint.Window);
                    if (_delivery != null && OwnsReport)
                    {
                        _delivery.Disconnect(recoverable ? _departure : null);
                        Drain();
                    }
                }
                if (!recoverable) { ForgetCheckpoint(); return; }
                _ticket = Point(true);
                _disk?.Store(_ticket, DateTime.UtcNow);
                Trace("private recovery available for 90s with the original opponent only");
                if (_delivery != null && _ticket.Binding.Length != 0 && _departure != "self")
                    TournamentPlugin.I.StartCoroutine(WaitAfterDrop(_ticket));
            }

            private bool CanSaveInterruption(string reason)
            {
                if (_finished || !_loaded || !_seenStart || _scoreInvalid || _confirmed == null ||
                    _confirmed != _lastSent || _me != LobbyState.Me || _account != _me ||
                    SceneManager.GetActiveScene().name == "VictoryScene" ||
                    reason != null && reason != "The ranked lobby changed. Leave this lobby." &&
                    reason != "Opponent setup ended. Leave this lobby.") return false;
                // If a point landed between ticks, never fall back to an older score.
                if (Teams(out int host,out int guest) &&
                    (ScoreManager.Instance.GetPoints(host) != _observedHost ||
                     ScoreManager.Instance.GetPoints(guest) != _observedGuest)) return false;
                return true;
            }
        }
    }
}
