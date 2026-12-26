// Straftat Tournaments - a STRAFTAT mod (BepInEx 5). Dorsth was here.

using System;
using System.Linq;
using System.Text;
using TMPro;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StraftatTournaments
{
    /// <summary>
    /// The Straftat Tournaments panel (F6): the map pool (playlist and swapper), the lobby's players with spectator slots, and
    /// the map bans. Built again whenever what it shows changes, which is a few times a match at most.
    /// </summary>
    internal static class Panel
    {
        private const float W = 748f, Pad = 28f, Inner = W - Pad * 2, Row = 48f, Gap = 8f, Section = 24f;
        private static Canvas _canvas;
        private static RectTransform _root, _window;
        private const float Top = 84f, MaxH = 1000f;
        private static float _mainOffset;
        private static bool _open, _pauseBefore, _openedInMatch;
        private static string _shown = "";
        private static int _per = 2;

        internal static bool IsOpen => _open;
        private static bool RemovalLocked => !RankedClient.Handoff.AllowPlayerRemoval(LobbyState.LobbyId);

        internal static void Toggle()
        {
            if (!_open && RankedClient.Handoff.InRanked) return;
            _open = !_open; ModUpdates.Covers(_open);
            var pm = PauseManager.Instance;
            if (_open)
            {
                _openedInMatch = LobbyState.InMatch;
                _pauseBefore = pm != null && pm.pause;
                if (pm != null) pm.pause = true;
                if (LobbyState.InLobby) Updater.CheckNow();
            }
            // (in a match it's never left paused by the panel: a paused game holds its timer back)
            else if (pm != null) pm.pause = LobbyState.InMatch ? false : _pauseBefore;
            _shown = "";
            if (_canvas != null) _canvas.gameObject.SetActive(_open);
        }

        // The escape press that closed the panel doesn't also open the game's menu under it: only that press, once
        // the key is up the next escape opens it right away.
        private static int _escFrame = -10;
        private static bool _escHeld;

        internal static bool SwallowEscape
        {
            get
            {
                if (!_escHeld) return false;
                if (Time.frameCount - _escFrame <= 1) return true;
                if (!Input.GetKey(KeyCode.Escape)) _escHeld = false;
                return _escHeld;
            }
        }

        // new map bans open the panel for everyone in the lobby
        private static int _seenSeq = -1;

        internal static void Tick()
        {
            if (_escHeld) _ = SwallowEscape;
            // a match starting closes the panel for everyone (it pauses the game while it's open): the map loads and
            // the take's countdown runs like always
            // (checked every frame, not only the moment it starts: a panel opened in the lobby never stays over a
            // match or its loading screen, on the host or anyone else; one opened during the match stays)
            bool inMatch = LobbyState.InMatch;
            if (_open && (Loading() || (inMatch && !_openedInMatch))) Toggle();
            var bans = LobbyState.InLobby ? LobbyState.Ban : null;
            int seq = bans != null ? bans.Seq : 0;
            if (seq != _seenSeq)
            {
                bool fresh = _seenSeq >= 0 && bans != null && !bans.Done;
                _seenSeq = seq;
                if (fresh && !_open && !LobbyState.InMatch && !Loading()) Toggle();
            }
            if (!_open) return;
            if (Input.GetKeyDown(KeyCode.Escape) && !TournamentPlugin.Chatting())
            {
                _escFrame = Time.frameCount;
                _escHeld = true;
                Toggle();
                return;
            }
            FollowMouse();
            if (_dragging) return;
            // looked at 7 times a second, not every frame (it reads the lobby and every player); at once after a click
            if (_shown != "" && _canvas != null && Time.unscaledTime < _signAt) return;
            _signAt = Time.unscaledTime + 0.15f;
            string now = Signature();
            if (now == _shown && _canvas != null) return;
            _shown = now;
            Build();
        }

        private static float _signAt;

        // a map loading (the game's loading screen): the match is starting
        internal static bool Loading()
        {
            try { var sm = SceneMotor.Instance; return sm != null && (sm.inLoadingScreen || (sm._loaderCanvas != null && sm._loaderCanvas.activeSelf)); }
            catch { return false; }
        }

        // everything the panel shows, to know when to build it again
        private static string Signature()
        {
            var sb = new StringBuilder();
            sb.Append(Updater.Status).Append('|').Append(Updater.PlaylistName).Append('|').Append(Updater.SwapperName).Append('|')
              .Append(TournamentPlugin.Pool.Value).Append('|').Append(LobbyState.InLobby).Append(LobbyState.IsHost).Append('|')
              .Append(LobbyState.Note).Append('|').Append(_per).Append('|').Append(_avatars.Count(kv => kv.Value != null)).Append('|')
              .Append(_banSure != 0 && Time.unscaledTime < _banUntil ? _banSure : 0UL).Append('|')
              .Append(_sayTo != 0 && Time.unscaledTime < _sayUntil ? _sayTo : 0UL).Append('|').Append(LobbyState.SpectatorSlots).Append('|').Append(LobbyState.TeamSlots).Append('|').Append(LobbyState.PlayingTeams).Append(LobbyState.PlayersReady() ? 'R' : '-');
            foreach (var m in LobbyState.Members()) sb.Append(m.Steam).Append(m.Team).Append(LobbyState.IsSpectator(m.Steam) ? "s" : "").Append(m.Name).Append(Avatar(m.Steam) != null ? "a" : "").Append(',');
            var b = LobbyState.Ban;
            if (b != null) sb.Append('|').Append(b.Seq).Append(':').Append(b.Banned.Count).Append(':').Append(b.Per).Append(':').Append(b.Caps[0]).Append(b.Caps[1]);
            sb.Append('|').Append(string.Join(",", LobbyState.Captains));
            return sb.ToString();
        }

        private static void Build()
        {
            UI.Prepare();
            UI.EnsureEventSystem();
            if (_canvas == null)
            {
                _canvas = UI.MakeCanvas("DT_Tournament", 1200);
                _canvas.gameObject.SetActive(_open);
            }
            // the scroll spots stay where they were when the panel is built again
            if (_root != null) _mainOffset = _root.anchoredPosition.y;
            if (_window != null) UnityEngine.Object.Destroy(_window.gameObject);
            _window = _root = null;
            HideMap(null);

            var window = UI.Window(_canvas.transform);
            _window = window.rectTransform;
            _window.anchorMin = _window.anchorMax = new Vector2(0.5f, 0.5f);

            // the bans in one wide window of their own: who's against who, whose turn, the maps (and the start once done)
            if (LobbyState.InLobby && LobbyState.Ban != null) { BanWindow(window, LobbyState.Ban); return; }
            // the top bar moves the panel (the close button sits on it)
            DragBar(_window, W, Top - 12f, MoveWindow);
            var title = UI.Label(_window, "Straftat Tournaments", 28f, UI.Txt);
            UI.At(title.rectTransform, Pad, 22f, 400f, 40f);   // the same box as the close button, centered on its middle
            // the version right after the name, dim and smaller: centered in the same box, then down by the difference in
            // size so it sits on the name's baseline
            float tw = title.GetPreferredValues(title.text).x;
            var ver = UI.Label(_window, TournamentPlugin.Version, 18f, UI.Dim);
            UI.At(ver.rectTransform, Pad + tw + 10f, 22f + (28f - 18f) * 0.3f, 120f, 40f);
            UI.BtnAt(_window, "x", 20f, Toggle, W - Pad - 40f, 22f, 40f, 40f);

            var scroll = Scroll(_window);
            _root = scroll.content;
            float y = 0f;
            Tournament(ref y);
            if (!LobbyState.InLobby)
            {
                Caption("lobby", ref y);
                Line(ref y, "join or host a lobby for spectators and map bans", UI.Dim);
            }
            else
            {
                Players(ref y);
                Bans(ref y);
            }
            if (LobbyState.Note != "") Line(ref y, LobbyState.Note, UI.Txt);
            Finish(scroll, window, W, y - Gap);
        }

        // ---------------------------------------------------------- moving the panel by its top bar, kept on screen

        private static Vector2 _moved;

        internal static Vector2 ClampMove(Vector2 m, Vector2 size)
        {
            float sw = Screen.width * 1080f / Mathf.Max(1, Screen.height), sh = 1080f;
            float x = Mathf.Max(0f, (sw - size.x) / 2f - 16f), y = Mathf.Max(0f, (sh - size.y) / 2f - 16f);
            return new Vector2(Mathf.Clamp(m.x, -x, x), Mathf.Clamp(m.y, -y, y));
        }

        private static void MoveWindow(Vector2? delta)
        {
            if (_window == null) return;
            var next = delta.HasValue ? ClampMove(_moved + delta.Value, _window.sizeDelta) : Vector2.zero;
            _window.anchoredPosition += next - _moved;
            _moved = next;
        }

        internal static void DragBar(RectTransform window, float width, float height, Action<Vector2?> move)
        {
            var bar = UI.Panel(window, Color.clear);
            bar.raycastTarget = true;
            UI.At(bar.rectTransform, 0f, 0f, width, height);
            bar.gameObject.AddComponent<Mover>().Move = move;
        }

        private sealed class Mover : MonoBehaviour, IDragHandler, IPointerClickHandler, IBeginDragHandler, IEndDragHandler
        {
            internal Action<Vector2?> Move;
            private float _lastDrag = -10f;
            private bool _dragged;

            public void OnBeginDrag(PointerEventData e) { _dragged = true; }

            public void OnDrag(PointerEventData e)
            {
                var canvas = GetComponentInParent<Canvas>();
                float k = canvas != null && canvas.scaleFactor > 0f ? canvas.scaleFactor : 1f;
                Move(e.delta / k);
            }

            public void OnEndDrag(PointerEventData e) { _lastDrag = Time.unscaledTime; }

            // a double-click on the bar puts it back in the middle (not the end of a drag)
            public void OnPointerClick(PointerEventData e)
            {
                bool wasDrag = _dragged;
                _dragged = false;
                if (e.clickCount < 2 || wasDrag || Time.unscaledTime - _lastDrag < 0.5f) return;
                Move(null);
            }
        }

        // ---------------------------------------------------------- sections

        private static void Tournament(ref float y)
        {
            Caption("map pool", ref y);
            string pool = Updater.PoolName;
            var p = RowBox(ref y, pool != "" ? pool : "none set", 22f, pool != "" ? (Color?)null : UI.Dim, true);
            if (Updater.PlaylistMaps > 0) RightText(p, Updater.PlaylistMaps + " maps" + (Updater.SwapperName != "" ? ", swapper" : ""));
            // < 2v2 > in front of the name: the arrows swap between the 1v1 and 2v2 pool. In a lobby the host picks
            // it for everyone.
            bool canSwap = !LobbyState.InLobby || LobbyState.IsHost;
            float px = 8f;
            if (canSwap)
            {
                UI.BtnAt(p, "<", 20f, () => Click(Updater.SwapPool), px, 4f, 40f, 40f);
                px += 40f + 4f;
            }
            var tag = UI.Accent(p);
            UI.At(tag.rectTransform, px, 4f, 64f, 40f);
            var tagText = UI.Label(tag.transform, TournamentPlugin.Pool.Value, 18f, UI.Txt, TextAlignmentOptions.Center);
            UI.Fill(tagText.rectTransform);
            px += 64f + 4f;
            if (canSwap)
            {
                UI.BtnAt(p, ">", 20f, () => Click(Updater.SwapPool), px, 4f, 40f, 40f);
                px += 40f;
            }
            var nameText = p.GetChild(0) as RectTransform;
            if (nameText != null) UI.At(nameText, px + 16f, 0f, Inner - px - 16f - 200f, Row);
            var status = RowBox(ref y, Updater.Status, 18f, UI.Dim, false);
            UI.BtnAt(status, "check now", 18f, Updater.CheckNow, Inner - 8f - 180f, 4f, 180f, 40f);
            y += Section;
        }

        // where a dragged player can be dropped: the players list and the spectator slots
        private static RectTransform _playersZone, _specZone;
        private static bool _dragging;

        private static void Players(ref float y)
        {
            bool host = LobbyState.IsHost;
            var all = LobbyState.Members();
            var playing = all.Where(m => !LobbyState.IsSpectator(m.Steam)).ToList();
            var watching = all.Where(m => LobbyState.IsSpectator(m.Steam)).ToList();

            Caption("players", ref y);
            float top = y;
            foreach (var m in playing) PlayerRow(m, false, host, ref y);
            if (playing.Count == 0) Line(ref y, "no players", UI.Dim);
            _playersZone = Zone(top, y - Gap);

            // the spectator slots: who's in them, then the open ones. The host drags players in and out.
            int slots = LobbyState.SpectatorSlots;
            Caption("spectators", ref y, watching.Count + " / " + slots);
            top = y;
            foreach (var m in watching) PlayerRow(m, true, host, ref y);
            for (int i = watching.Count; i < slots; i++)
            {
                var open = UI.Panel(_root, UI.Tint(0.03f), UI.RoundSmall);
                UI.At(open.rectTransform, Pad, y, Inner, Row);
                UI.Edge(open, UI.Tint(0.12f));
                var l = UI.Label(open.transform, "open", 18f, UI.Mix(0.4f));
                UI.At(l.rectTransform, 16f, 0f, Inner - 32f, Row);
                y += Row + Gap;
            }
            _specZone = Zone(top, y - Gap);

            var s = RowBox(ref y, "spectator slots");
            if (host) Stepper(s, slots, () => TournamentPlugin.SpectatorSlots.Value = Mathf.Max(LobbyState.Watching, TournamentPlugin.SpectatorSlots.Value - 1),
                                     () => TournamentPlugin.SpectatorSlots.Value = Mathf.Min(6, TournamentPlugin.SpectatorSlots.Value + 1));
            else RightText(s, slots.ToString());
            y += Section;
        }

        // an invisible box over a list, to find where a dragged player was let go
        private static RectTransform Zone(float top, float bottom)
        {
            var z = UI.Node("zone", _root);
            UI.At(z, Pad, top, Inner, Mathf.Max(Row, bottom - top));
            return z;
        }

        private static void PlayerRow(LobbyState.Member m, bool spec, bool host, ref float y)
        {
            bool cap = LobbyState.IsCaptain(m.Steam);
            var r = RowBox(ref y, m.Name, 20f, spec ? UI.Dim : UI.Txt);
            // their Steam picture on the left, the name moves over for it
            var name = r.GetChild(0) as RectTransform;
            var pic = UI.Node("avatar", r).gameObject.AddComponent<RawImage>();
            pic.raycastTarget = false;
            UI.At(pic.rectTransform, 8f, 8f, 32f, 32f);
            var tex = Avatar(m.Steam);
            if (tex != null) { pic.texture = tex; pic.uvRect = new Rect(0f, 1f, 1f, -1f); }
            else pic.color = UI.Tint(0.14f);

            string team = LobbyState.PlayingTeams ? "team " + (m.Team + 1) : "";
            string tag = spec ? "" : team + (cap ? (team != "" ? ", captain" : "captain") : "");
            // only a version that differs from yours shows, brighter, so an old or missing mod stands out
            string ver = LobbyState.ModOf(m.Steam), mod = "";
            if (ver == "") mod = "no mod";
            else if (ver != TournamentPlugin.Version) mod = (LobbyState.CompareVersions(ver, TournamentPlugin.Version) < 0 ? "old " : "newer ") + ver;
            if (mod != "") tag = tag != "" ? tag + ", " + mod : mod;
            var t = UI.Label(r, tag, 16f, mod != "" ? UI.Txt : UI.Dim, TextAlignmentOptions.MidlineRight);
            UI.At(t.rectTransform, Inner - 16f - 200f, 0f, 200f, Row);
            float wide = Inner * 0.6f - 52f;
            if (name != null) UI.At(name, 52f, 0f, wide, Row);
            if (!host) return;

            ulong steam = m.Steam;
            var drag = r.gameObject.AddComponent<RowDrag>();
            drag.Steam = steam;
            drag.Name = m.Name;
            drag.Spec = spec;
            r.GetComponent<Image>().raycastTarget = true;

            // why the drag didn't work, for a few seconds where the team is
            if (_sayTo == steam && Time.unscaledTime < _sayUntil)
            {
                var say = UI.Accent(r);
                var st = UI.Label(say.transform, _say, 16f, UI.Txt, TextAlignmentOptions.Center, wrap: false);
                float sw = st.GetPreferredValues(_say).x + 32f;
                UI.At(say.rectTransform, Inner - 8f - sw, 4f, sw, 40f);
                UI.Fill(st.rectTransform);
                t.gameObject.SetActive(false);
                return;
            }

            // captain, kick and ban show while the mouse is on the row, in place of the team (your own row: captain)
            bool self = steam == LobbyState.Me;
            var buttons = new System.Collections.Generic.List<(string text, Action act, bool filled, float w)>();
            if (!spec) buttons.Add((cap ? "captain" : "make captain", () => LobbyState.MakeCaptain(steam), cap, 140f));
            bool sure = _banSure == steam && Time.unscaledTime < _banUntil;
            if (!self && !RemovalLocked)
            {
                buttons.Add(("kick", () => Kick(steam, false), false, 64f));
                buttons.Add((sure ? "sure?" : "ban", () => Ban(steam), sure, 64f));
            }
            if (buttons.Count == 0) return;
            float total = buttons.Sum(x => x.w) + Gap * (buttons.Count - 1);
            float ax = Inner - 8f - total;
            float narrow = Mathf.Min(52f + wide, ax) - 52f - Gap;
            var actions = UI.Node("actions", r);
            UI.At(actions, ax, 4f, total, 40f);
            float bx = 0f;
            foreach (var bt in buttons)
            {
                var act = bt.act;
                UI.BtnAt(actions, bt.text, 18f, () => Click(act), bx, 0f, bt.w, 40f, bt.filled);
                bx += bt.w + Gap;
            }
            var hover = r.gameObject.AddComponent<RowHover>();
            hover.Show = actions.gameObject;
            hover.Hide = t.gameObject;
            hover.Steam = steam;
            hover.Name = name;
            hover.Wide = wide;
            hover.Narrow = narrow;
            hover.Set(sure || _hoverSteam == steam);
        }

        // the host drags a player row into the spectator slots, or a spectator back to the players
        private sealed class RowDrag : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
        {
            public ulong Steam;
            public string Name;
            public bool Spec;
            private RectTransform _ghost;

            public void OnBeginDrag(PointerEventData e)
            {
                if (_canvas == null) return;
                _dragging = true;
                var g = UI.Accent(_canvas.transform);
                g.raycastTarget = false;
                _ghost = g.rectTransform;
                _ghost.anchorMin = _ghost.anchorMax = Vector2.zero;
                _ghost.pivot = new Vector2(0.5f, 0.5f);
                _ghost.sizeDelta = new Vector2(320f, Row);
                var l = UI.Label(_ghost, Name, 20f, UI.Txt, TextAlignmentOptions.Center, wrap: false);
                UI.Fill(l.rectTransform);
                _ghost.SetAsLastSibling();
                OnDrag(e);
            }

            public void OnDrag(PointerEventData e)
            {
                if (_ghost == null) return;
                float k = _canvas.scaleFactor > 0f ? _canvas.scaleFactor : 1f;
                _ghost.anchoredPosition = e.position / k;
            }

            public void OnEndDrag(PointerEventData e)
            {
                _dragging = false;
                if (_ghost != null) Destroy(_ghost.gameObject);
                _ghost = null;
                bool toSpec = _specZone != null && RectTransformUtility.RectangleContainsScreenPoint(_specZone, e.position, UI.CamOf(_specZone));
                bool toPlay = _playersZone != null && RectTransformUtility.RectangleContainsScreenPoint(_playersZone, e.position, UI.CamOf(_playersZone));
                if ((toSpec && !Spec) || (toPlay && Spec)) Say(Steam, LobbyState.ToggleSpectator(Steam));
                _shown = "";
            }

            private void OnDisable()
            {
                if (_ghost != null) Destroy(_ghost.gameObject);
                _ghost = null;
                _dragging = false;
            }
        }

        // before the bans start (once they run they have their own window, BanWindow)
        private static void Bans(ref float y)
        {
            Caption("map bans", ref y);
            if (!LobbyState.IsHost) { Line(ref y, "the host starts the map bans or the match", UI.Dim); return; }
            var per = RowBox(ref y, "bans per captain");
            // 0 bans = no ban phase, the one button starts the match
            Stepper(per, _per, () => _per = Mathf.Max(0, _per - 1), () => _per = Mathf.Min(20, _per + 1));
            Button start;
            if (_per > 0) start = UI.Btn(_root, "start map bans", 22f, () => Click(() => LobbyState.StartBans(_per)), true);
            else
            {
                bool all = LobbyState.PlayersReady();
                start = UI.Btn(_root, all ? "start match" : "start match (not everyone is ready)", 22f, () => Click(LobbyState.StartMatch), true);
                Able(start, all);
            }
            UI.At((RectTransform)start.transform, Pad, y, Inner, Row);
            y += Row + Gap;
        }

        // ---------------------------------------------------------- the map bans window

        private const float BanW = 1040f;

        private static void BanWindow(Image window, LobbyState.Bans bans)
        {
            bool host = LobbyState.IsHost;
            bool myTurn = !bans.Done && bans.Turn == LobbyState.Me;
            float inner = BanW - Pad * 2;
            string cap0 = LobbyState.NameOf(bans.Caps[0], bans.CapNames[0]), cap1 = LobbyState.NameOf(bans.Caps[1], bans.CapNames[1]);

            // the top bar: the title, the match and how many are left, close; it moves the window
            DragBar(_window, BanW, Top - 12f, MoveWindow);
            var title = UI.Label(_window, "map bans", 26f, UI.Txt, wrap: false);
            UI.At(title.rectTransform, Pad, 16f, 200f, 40f);
            var vs = UI.Label(_window, cap0 + "  vs  " + cap1 + ", " + bans.Per + (bans.Per == 1 ? " ban" : " bans") + " each, "
                + bans.Left + " of " + bans.Pool.Count + " left", 18f, UI.Dim, TextAlignmentOptions.MidlineRight, wrap: false);
            UI.At(vs.rectTransform, Pad + 200f, 16f, inner - 200f - 56f, 40f);
            UI.BtnAt(_window, "x", 20f, Toggle, BanW - Pad - 40f, 16f, 40f, 40f);

            var scroll = Scroll(_window);
            _root = scroll.content;
            float y = 0f;

            // whose turn, or the start once they're done
            string turn = bans.Done ? "done, " + bans.Left + " maps left"
                : myTurn ? "your turn, click a map to ban it" : "waiting for " + (bans.Banned.Count % 2 == 0 ? cap0 : cap1);
            var status = UI.Panel(_root, UI.Tint(myTurn ? 0.12f : 0.06f), UI.RoundSmall);
            UI.At(status.rectTransform, Pad, y, inner, 40f);
            if (myTurn) UI.Edge(status, UI.Tint(0.5f));
            var st = UI.Label(status.transform, turn, 18f, myTurn ? UI.Txt : UI.Dim, wrap: false);
            UI.At(st.rectTransform, 16f, 0f, inner * 0.6f, 40f);
            if (bans.Done)
            {
                bool ready = LobbyState.PlayersReady();
                if (host)
                {
                    var go = UI.Btn(status.transform, ready ? "start match" : "start match (not everyone is ready)", 18f, () => Click(LobbyState.StartMatch), true);
                    Able(go, ready);
                    UI.At((RectTransform)go.transform, inner - 4f - 340f, 4f, 340f, 32f);
                    UI.Center(go);
                }
                else
                {
                    var w8 = UI.Label(status.transform, ready ? "waiting for the host to start" : "waiting for everyone to be ready", 16f, UI.Dim, TextAlignmentOptions.MidlineRight);
                    UI.At(w8.rectTransform, inner * 0.4f, 0f, inner * 0.6f - 16f, 40f);
                }
            }
            else
            {
                // The captain on turn can ban nothing this turn: a filled button, so it stands out from the maps
                float right = inner - 4f;
                if (myTurn)
                {
                    UI.BtnAt(status.transform, "none", 18f, () => Click(() => LobbyState.RequestBan(LobbyState.Bans.None)), right - 120f, 4f, 120f, 32f, true);
                    right -= 120f + 8f;
                }
                if (host)
                {
                    UI.BtnAt(status.transform, "reset", 16f, () => Click(LobbyState.ResetBans), right - 100f, 4f, 100f, 32f);
                }
            }
            y += 40f + Gap + 4f;

            // the maps: the captain on turn clicks one to ban it
            const int cols = 6;
            const float tileH = 34f, g = 6f;
            float cw = (inner - (cols - 1) * g) / cols;
            for (int i = 0; i < bans.Pool.Count; i++)
            {
                string map = bans.Pool[i];
                bool gone = bans.Banned.Contains(map);
                float x = Pad + (i % cols) * (cw + g), yy = y + (i / cols) * (tileH + g);
                MapTile(_root, map, gone, myTurn, x, yy, cw, tileH, 15f, 6f);
            }
            y += Mathf.CeilToInt(bans.Pool.Count / (float)cols) * (tileH + g);
            if (LobbyState.Note != "")
            {
                var n = UI.Label(_root, LobbyState.Note, 16f, UI.Txt);
                UI.At(n.rectTransform, Pad, y + 4f, inner, 28f);
                y += 36f;
            }

            Finish(scroll, window, BanW, y - g);
        }

        // ---------------------------------------------------------- scrolling: a window's body scrolls when it's taller than the screen

        private struct ScrollParts
        {
            public RectTransform content;
            public ScrollRect rect;
        }

        private static ScrollParts Scroll(RectTransform window)
        {
            var view = UI.Node("viewport", window);
            view.anchorMin = Vector2.zero;
            view.anchorMax = Vector2.one;
            view.offsetMin = new Vector2(0f, Pad);
            view.offsetMax = new Vector2(0f, -Top);
            var catcher = view.gameObject.AddComponent<Image>();
            catcher.color = new Color(0f, 0f, 0f, 0f);
            view.gameObject.AddComponent<RectMask2D>();
            var content = UI.Node("content", view);
            content.anchorMin = content.anchorMax = new Vector2(0f, 1f);
            content.pivot = new Vector2(0f, 1f);
            var sr = view.gameObject.AddComponent<ScrollRect>();
            sr.viewport = view;
            sr.content = content;
            sr.horizontal = false;
            sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Clamped;
            sr.inertia = false;
            sr.scrollSensitivity = 32f;
            return new ScrollParts { content = content, rect = sr };
        }

        // the end of a window's build: its size, its edge on top of what's in it, and the place it was dragged to
        private static void Finish(ScrollParts s, Image frame, float width, float bodyH)
        {
            float h = Sized(s, _window, width, bodyH, _mainOffset);
            UI.Seal(frame);
            _window.pivot = new Vector2(0f, 1f);
            _moved = ClampMove(_moved, _window.sizeDelta);
            _window.anchoredPosition = new Vector2(-width / 2f, h / 2f) + _moved;
            if (_tip != null) _tip.SetAsLastSibling();
        }

        // sizes the window to its body, up to the screen's height, with a thin bar on the right when it scrolls
        private static float Sized(ScrollParts s, RectTransform window, float width, float bodyH, float offset)
        {
            bodyH = Mathf.Max(0f, bodyH);
            float h = Mathf.Min(Top + bodyH + Pad, MaxH), view = h - Top - Pad;
            window.sizeDelta = new Vector2(width, h);
            s.content.sizeDelta = new Vector2(width, bodyH);
            s.content.anchoredPosition = new Vector2(0f, Mathf.Clamp(offset, 0f, Mathf.Max(0f, bodyH - view)));
            if (bodyH <= view + 0.5f) { s.rect.enabled = false; return h; }

            var bar = UI.Panel(window, UI.Tint(0.06f), UI.RoundSmall);
            bar.raycastTarget = true;
            var br = bar.rectTransform;
            br.anchorMin = new Vector2(1f, 0f);
            br.anchorMax = new Vector2(1f, 1f);
            br.pivot = new Vector2(1f, 1f);
            br.offsetMin = new Vector2(-14f, Pad);
            br.offsetMax = new Vector2(-8f, -Top);
            var area = UI.Node("area", br);
            UI.Fill(area);
            var handle = UI.Panel(area, UI.Tint(0.4f), UI.RoundSmall);
            handle.raycastTarget = true;
            UI.Fill(handle.rectTransform);
            var sb = bar.gameObject.AddComponent<Scrollbar>();
            sb.direction = Scrollbar.Direction.BottomToTop;
            sb.handleRect = handle.rectTransform;
            sb.targetGraphic = handle;
            sb.navigation = new Navigation { mode = Navigation.Mode.None };
            s.rect.verticalScrollbar = sb;
            s.rect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
            return h;
        }

        // One map of the ban pool: every map the same tile, its name on one line, smaller when it's long (no cut off
        // names). The captain on turn clicks it to ban it.
        private static void MapTile(Transform parent, string map, bool gone, bool myTurn, float x, float y, float w, float h, float font, float margin)
        {
            Image cell;
            if (myTurn && !gone)
            {
                var b = UI.Btn(parent, null, 16f, () => Click(() => LobbyState.RequestBan(map)));
                cell = (Image)b.targetGraphic;
                var cb = b.colors;
                cb.normalColor = new Color(1f, 1f, 1f, 0.55f);
                UI.SetColors(b, cb);
            }
            else
            {
                cell = UI.Panel(parent, UI.Tint(gone ? 0.03f : 0.08f), UI.RoundSmall);
                cell.raycastTarget = true;
            }
            UI.At(cell.rectTransform, x, y, w, h);
            cell.gameObject.AddComponent<MapHover>().Map = map;
            var l = UI.Label(cell.transform, gone ? "<s>" + map + "</s>" : map, font, gone ? UI.Mix(0.35f) : UI.Txt, TextAlignmentOptions.Center, wrap: false);
            l.enableAutoSizing = true;
            l.fontSizeMin = font - 5f;
            l.fontSizeMax = font;
            UI.Fill(l.rectTransform);
            l.margin = new Vector4(margin, 0f, margin, 0f);
        }


        // ---------------------------------------------------------- players: picture, kick and ban

        private static readonly System.Collections.Generic.Dictionary<ulong, Texture2D> _avatars = new System.Collections.Generic.Dictionary<ulong, Texture2D>();
        private static readonly System.Collections.Generic.Dictionary<ulong, float> _avatarTry = new System.Collections.Generic.Dictionary<ulong, float>();
        private static ulong _banSure, _hoverSteam, _sayTo;
        private static string _say = "";
        private static float _sayUntil;

        private static void Say(ulong steam, string text)
        {
            if (string.IsNullOrEmpty(text)) { _sayTo = 0; return; }
            _sayTo = steam;
            _say = text;
            _sayUntil = Time.unscaledTime + 2.5f;
        }
        private static float _banUntil;

        private sealed class RowHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            public GameObject Show, Hide;
            public RectTransform Name;
            public float Wide, Narrow;
            public ulong Steam;
            public void OnPointerEnter(PointerEventData e) { _hoverSteam = Steam; Set(true); }
            public void OnPointerExit(PointerEventData e) { if (_hoverSteam == Steam) _hoverSteam = 0; Set(_banSure == Steam && Time.unscaledTime < _banUntil); }
            // the buttons take the team's place, and the name gets shorter for them
            public void Set(bool on)
            {
                if (Show != null) Show.SetActive(on);
                if (Hide != null) Hide.SetActive(!on);
                if (Name != null) Name.sizeDelta = new Vector2(on ? Narrow : Wide, Name.sizeDelta.y);
            }
        }

        // their Steam picture (asked for again every few seconds until Steam has it)
        internal static Texture2D Avatar(ulong steam)
        {
            if (_avatars.TryGetValue(steam, out var tex) && tex != null) return tex;
            if (_avatarTry.TryGetValue(steam, out float next) && Time.unscaledTime < next) return null;
            _avatarTry[steam] = Time.unscaledTime + 2f;
            try
            {
                var id = new Steamworks.CSteamID(steam);
                int img = Steamworks.SteamFriends.GetMediumFriendAvatar(id);
                if (img <= 0) { Steamworks.SteamFriends.RequestUserInformation(id, false); return null; }
                if (!Steamworks.SteamUtils.GetImageSize(img, out uint w, out uint h) || w == 0 || h == 0) return null;
                var rgba = new byte[w * h * 4];
                if (!Steamworks.SteamUtils.GetImageRGBA(img, rgba, rgba.Length)) return null;
                tex = new Texture2D((int)w, (int)h, TextureFormat.RGBA32, false, false);
                tex.LoadRawTextureData(rgba);
                tex.Apply();
                _avatars[steam] = tex;
                return tex;
            }
            catch { return null; }
        }

        private static ClientInstance ClientOf(ulong steam)
        {
            foreach (var c in ClientInstance.playerInstances.Values)
                if (c != null && c.PlayerSteamID == steam) return c;
            return null;
        }

        // the game's own kick (the host only)
        private static void Kick(ulong steam, bool banned)
        {
            if (RemovalLocked || !LobbyState.IsHost || GameManager.Instance == null) return;
            var c = ClientOf(steam);
            if (c == null || c.Owner == null) return;
            PauseManager.Instance.WriteLog("{PLAYER_NAME}:{" + c.PlayerId + "} was " + (banned ? "banned" : "kicked") + " by the host");
            GameManager.Instance.CmdKickPlayer(c.Owner, banned ? "You've been banned from that lobby" : "You got kicked");
            if (!banned) SteamLobby.Instance.RecordHostKick();
        }

        // the game's own lobby ban, after a second click to be sure
        private static void Ban(ulong steam)
        {
            if (RemovalLocked) return;
            if (_banSure != steam || Time.unscaledTime >= _banUntil)
            {
                _banSure = steam;
                _banUntil = Time.unscaledTime + 3f;
                return;
            }
            _banSure = 0;
            if (!LobbyState.IsHost) return;
            SteamLobby.Instance.AddLobbyBan(steam);
            Kick(steam, true);
        }

        // ---------------------------------------------------------- map picture on hover

        private const float TipW = 360f, TipPad = 8f;
        private static RectTransform _tip;
        private static RawImage _tipImg;
        private static string _tipMap;
        private static readonly Dictionary<string, Texture2D> _pictures = new Dictionary<string, Texture2D>();

        private sealed class MapHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            public string Map;
            public void OnPointerEnter(PointerEventData e) { ShowMap(Map); }
            public void OnPointerExit(PointerEventData e) { HideMap(Map); }
            private void OnDisable() { HideMap(Map); }
        }

        // the game's own map picture (the one in its map list)
        internal static Texture2D Picture(string map)
        {
            if (_pictures.TryGetValue(map, out var tex)) return tex;
            try { tex = Resources.Load<Texture2D>("MapSprites/" + map); } catch { tex = null; }
            _pictures[map] = tex;
            return tex;
        }

        private static void ShowMap(string map)
        {
            var tex = map != null ? Picture(map) : null;
            if (tex == null || _canvas == null) { HideMap(null); return; }
            if (_tip == null)
            {
                var box = UI.Window(_canvas.transform);
                box.raycastTarget = false;
                _tip = box.rectTransform;
                _tip.anchorMin = _tip.anchorMax = Vector2.zero;
                _tip.pivot = Vector2.zero;
                _tipImg = UI.Node("picture", _tip).gameObject.AddComponent<RawImage>();
                _tipImg.raycastTarget = false;
                UI.Fill(_tipImg.rectTransform);
                _tipImg.rectTransform.offsetMin = new Vector2(TipPad, TipPad);
                _tipImg.rectTransform.offsetMax = new Vector2(-TipPad, -TipPad);
                UI.Seal(box);
            }
            _tipMap = map;
            _tipImg.texture = tex;
            float h = (TipW - TipPad * 2) * tex.height / Mathf.Max(1f, tex.width) + TipPad * 2;
            _tip.sizeDelta = new Vector2(TipW, h);
            _tip.SetAsLastSibling();
            _tip.gameObject.SetActive(true);
            FollowMouse();
        }

        private static void HideMap(string map)
        {
            if (_tip == null || (map != null && map != _tipMap)) return;
            _tipMap = null;
            _tip.gameObject.SetActive(false);
        }

        // next to the mouse, kept on screen
        private static void FollowMouse()
        {
            if (_tip == null || !_tip.gameObject.activeSelf) return;
            float k = _canvas.scaleFactor > 0f ? _canvas.scaleFactor : 1f;
            Vector2 m = (Vector2)Input.mousePosition / k;
            Vector2 size = _tip.sizeDelta, screen = new Vector2(Screen.width, Screen.height) / k;
            float x = m.x + 24f, y = m.y + 24f;
            if (x + size.x > screen.x - 16f) x = m.x - 24f - size.x;
            if (y + size.y > screen.y - 16f) y = m.y - 24f - size.y;
            _tip.anchoredPosition = new Vector2(Mathf.Max(16f, x), Mathf.Max(16f, y));
        }

        // ---------------------------------------------------------- pieces

        private static void Caption(string text, ref float y, string right = null)
        {
            UI.At(UI.Label(_root, text, 14f, UI.Dim).rectTransform, Pad, y, Inner, 20f);
            if (right != null) UI.At(UI.Label(_root, right, 14f, UI.Dim, TextAlignmentOptions.MidlineRight).rectTransform, Pad, y, Inner, 20f);
            y += 24f;
        }

        /// <summary>A row: a box with a label on the left, controls go on the right.</summary>
        private static RectTransform RowBox(ref float y, string label, float size = 22f, Color? color = null, bool wide = false)
        {
            var box = UI.Panel(_root, UI.Tint(0.06f), UI.RoundSmall);
            UI.At(box.rectTransform, Pad, y, Inner, Row);
            var t = UI.Label(box.transform, label, size, color ?? UI.Txt, wrap: false);
            UI.At(t.rectTransform, 16f, 0f, wide ? Inner - 32f : Inner * 0.5f - 16f, Row);
            y += Row + Gap;
            return box.rectTransform;
        }

        private static void Line(ref float y, string text, Color c)
        {
            RowBox(ref y, text, 18f, c, true);
        }

        private static void RightText(RectTransform r, string value)
        {
            var t = UI.Label(r, value, 18f, UI.Dim, TextAlignmentOptions.MidlineRight, wrap: false);
            UI.At(t.rectTransform, Inner * 0.35f, 0f, Inner * 0.65f - 16f, Row);
        }

        // A button that can't be pressed, shown that way at once. Unity fades a button to its greyed color, and the panel is
        // built again whenever something on it changes (the ban count, say), so the fade ran again each time: a flicker.
        private static void Able(Button b, bool on)
        {
            b.interactable = on;
            if (!on && b.targetGraphic != null) b.targetGraphic.CrossFadeColor(b.colors.disabledColor, 0f, true, true);
        }

        // - value +
        private static void Stepper(RectTransform r, int value, Action down, Action up)
        {
            UI.BtnAt(r, "-", 22f, () => Click(down), Inner - 8f - 40f - 8f - 72f - 8f - 40f, 4f, 40f, 40f);
            var box = UI.Panel(r, UI.Tint(0.14f), UI.RoundSmall);
            UI.At(box.rectTransform, Inner - 8f - 40f - 8f - 72f, 4f, 72f, 40f);
            var n = UI.Label(box.transform, value.ToString(), 18f, UI.Txt, TextAlignmentOptions.Center);
            UI.Fill(n.rectTransform);
            UI.BtnAt(r, "+", 22f, () => Click(up), Inner - 8f - 40f, 4f, 40f, 40f);
        }

        private static void Click(Action a)
        {
            try { a(); } catch (Exception e) { TournamentPlugin.LogErrorOnce(e); }
            _shown = "";
        }
    }
}
