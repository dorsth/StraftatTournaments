// Straftat Tournaments - a STRAFTAT mod (BepInEx 5). Dorsth was here.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace StraftatTournaments
{
    /// <summary>
    /// The lobby screen with spectator slots. The team slots show only the players: they fill the 4 places in the
    /// order they joined, with no gap where a spectator would be. Spectators get their own box instead, which can be
    /// dragged anywhere and remembers where it was put. In a lobby where nobody spectates the game places everything.
    /// </summary>
    internal static class Lobby
    {
        private static readonly AccessTools.FieldRef<LobbyController, Transform> HostPos =
            AccessTools.FieldRefAccess<LobbyController, Transform>("hostPosition");
        private static readonly AccessTools.FieldRef<LobbyController, Transform> TabHostPos =
            AccessTools.FieldRefAccess<LobbyController, Transform>("tabhostPosition");
        private static readonly AccessTools.FieldRef<AboubiPreviewLobby, Vector3> InitialPos =
            AccessTools.FieldRefAccess<AboubiPreviewLobby, Vector3>("initialPosition");
        private static readonly AccessTools.FieldRef<AboubiPreviewLobby, bool> Running =
            AccessTools.FieldRefAccess<AboubiPreviewLobby, bool>("isRunning");

        // a player's place among the team slots (0 is the first), by PlayerId
        private static readonly Dictionary<int, int> SlotOf = new Dictionary<int, int>();
        private static readonly List<int> _ids = new List<int>();

        // The game puts a row and a 3D preview by player id, which fits as long as every id is one of its 4 places.
        // The mod places them only when that can't work: someone spectates, or a player's id is past those places.
        internal static bool Active { get; private set; }
        private const int Places = 4;

        // STRAFTH (or More Strafts Players) lays out a lobby of more than 4 players itself, in a grid. Then the mod leaves
        // the places to it and only hides the spectators: placing them too put rows 5 to 8 on top of the 4th.
        internal static bool Grid { get; private set; }
        private static bool GridMod()
        {
            var mods = BepInEx.Bootstrap.Chainloader.PluginInfos;
            return mods.ContainsKey("dorsth.straftat.strafth") || mods.ContainsKey("com.nitrogenia.morestrafts");
        }
        private static bool _moved;

        // where the 3D previews stand in the game's own lobby
        private static LobbyController _lc;
        private static Vector3[] _homes;
        private static readonly Dictionary<AboubiPreviewLobby, Vector3> _scales = new Dictionary<AboubiPreviewLobby, Vector3>();

        internal static void Tick()
        {
            var lc = LobbyController.Instance;
            if (lc == null || !LobbyState.InLobby) { Active = false; SpecBox.Hide(); return; }
            Slots();
            // in a match too: the tab screen shows the same rows and previews
            if (lc.LocalPlayerController != null)
            {
                if (Active) Previews(lc);
                else if (Grid) GridPreviews(lc);
                else Release(lc);
            }
            SpecBox.Tick(lc);
        }

        internal static bool InMenu()
        {
            var pm = PauseManager.Instance;
            return pm == null || pm.inMainMenu;
        }

        private static void Slots()
        {
            SlotOf.Clear();
            _ids.Clear();
            bool needed = false;
            foreach (var c in ClientInstance.playerInstances.Values)
            {
                if (c == null) continue;
                if (LobbyState.IsSpectator(c.PlayerSteamID)) { needed = true; continue; }
                if (c.PlayerId >= Places) needed = true;
                _ids.Add(c.PlayerId);
            }
            // only more players than places: up to 4 players (with spectators past them) still fit the game's places
            Grid = _ids.Count > Places && GridMod();
            Active = needed && !Grid;
            if (!Active) return; // Native and grid layouts never read the slot map.
            _ids.Sort();
            for (int i = 0; i < _ids.Count; i++) SlotOf[_ids[i]] = i;
        }

        // ---------------------------------------------------------- the player list (PlayerListItem.Update)

        /// <summary>True when the mod places this row. The game's own code has no place for an id past its 4.</summary>
        internal static bool Takes(int playerId) { return Active || (!Grid && playerId >= Places); }

        /// <summary>A row the game (or the grid) places itself: hidden for a spectator in the grid, otherwise only shown
        /// again if the mod had hidden it.</summary>
        internal static void Leave(PlayerListItem item)
        {
            if (item == null) return;
            if (Grid && LobbyState.IsSpectator(item.PlayerSteamID)) item.transform.localScale = Vector3.zero;
            else if (item.transform.localScale == Vector3.zero) item.transform.localScale = Vector3.one;
        }

        /// <summary>Puts a row of the lobby list (or the tab screen) in its team slot, or hides it for a spectator.</summary>
        internal static void Place(PlayerListItem item, int playerId)
        {
            var lc = LobbyController.Instance;
            if (item == null || lc == null) return;
            if (LobbyState.IsSpectator(item.PlayerSteamID))
            {
                item.transform.localScale = Vector3.zero;
                return;
            }
            if (item.transform.localScale == Vector3.zero) item.transform.localScale = Vector3.one;
            bool tab = IsTab(item.transform.parent);
            int slot = SlotOf.TryGetValue(playerId, out int s) ? s : playerId;
            Transform at;
            if (slot <= 0) at = tab ? TabHostPos(lc) : HostPos(lc);
            else
            {
                var list = tab ? lc.tabclientPosition : lc.clientPosition;
                if (list == null || list.Length == 0) return;
                at = list[Mathf.Min(slot - 1, list.Length - 1)];
            }
            if (at != null) item.transform.position = at.position;
        }

        // Whether a row's parent is the tab screen: its name is read once per parent (reading a name makes a new string,
        // and this runs for every row every frame).
        private static Transform _tabParent, _listParent;
        private static bool IsTab(Transform parent)
        {
            if (parent == null) return false;
            if (parent == _tabParent) return true;
            if (parent == _listParent) return false;
            bool tab = parent.gameObject.name == "-- TAB SCREEN --";
            if (tab) _tabParent = parent; else _listParent = parent;
            return tab;
        }

        // ---------------------------------------------------------- the 3D previews

        private static void Remember(LobbyController lc)
        {
            if (_lc == lc && _homes != null) return;
            _lc = lc;
            _scales.Clear();
            int n = Mathf.Min(4, lc.previews.Length);
            _homes = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                var p = lc.previews[i];
                if (p == null) continue;
                Vector3 home = InitialPos(p);
                _homes[i] = home == Vector3.zero ? p.transform.position : home;
                _scales[p] = p.transform.localScale;
            }
        }

        /// <summary>Enough previews for every player id (the game has 4): copies of the first one.</summary>
        internal static bool HasPreview(int id)
        {
            var lc = LobbyController.Instance;
            if (lc == null || lc.previews == null || id < 0) return false;
            if (id >= lc.previews.Length)
            {
                Remember(lc);
                var model = lc.previews.FirstOrDefault(p => p != null);
                if (model == null || id >= 16) return false;
                var more = new AboubiPreviewLobby[id + 1];
                Array.Copy(lc.previews, more, lc.previews.Length);
                for (int i = lc.previews.Length; i < more.Length; i++)
                {
                    var go = UnityEngine.Object.Instantiate(model.gameObject, model.transform.parent);
                    go.name = "DT_Preview" + i;
                    var p = go.GetComponent<AboubiPreviewLobby>();
                    p.parentObj = null;
                    if (p.previewObject != null) p.previewObject.SetActive(false);
                    // The copy wears the first player's hat and cigarette: off, so they don't show next to this player's own
                    // (the game's dressing only swaps a hat or cigarette in, it never takes one off). They are found on the
                    // model itself: a copy starts without a "current hat" record.
                    foreach (HatPosition worn in go.GetComponentsInChildren<HatPosition>(true))
                        if (worn != null) UnityEngine.Object.Destroy(worn.gameObject);
                    _scales[p] = model.transform.localScale;
                    more[i] = p;
                }
                lc.previews = more;
            }
            return lc.previews[id] != null;
        }

        // each player's model stands at their team slot, a spectator's isn't shown
        private static void Previews(LobbyController lc)
        {
            if (lc.previews == null || lc.previews.Length == 0) return;
            Remember(lc);
            _moved = true;
            for (int i = 0; i < lc.previews.Length; i++)
            {
                var p = lc.previews[i];
                if (p == null || !ClientInstance.playerInstances.TryGetValue(i, out var c) || c == null) continue;
                if (!_scales.TryGetValue(p, out Vector3 scale)) _scales[p] = scale = p.transform.localScale;
                if (LobbyState.IsSpectator(c.PlayerSteamID))
                {
                    if (p.transform.localScale != Vector3.zero) p.transform.localScale = Vector3.zero;
                    continue;
                }
                if (p.transform.localScale == Vector3.zero) p.transform.localScale = scale;
                if (!SlotOf.TryGetValue(i, out int slot) || slot >= _homes.Length) continue;
                Vector3 home = _homes[slot];
                if (InitialPos(p) != home) InitialPos(p) = home;
                if (!Running(p) && (p.transform.position - home).sqrMagnitude > 0.0001f) p.transform.position = home;
            }
        }

        // In the grid: a spectator's model isn't shown, and one hidden before is shown again at the grid's size (the size
        // of the other players' models). The grid puts them all in their places itself.
        private static void GridPreviews(LobbyController lc)
        {
            if (lc.previews == null) return;
            _moved = false;
            Vector3 size = Vector3.zero;
            foreach (var c in ClientInstance.playerInstances.Values)
            {
                var p = PreviewOf(lc, c);
                if (p != null && !LobbyState.IsSpectator(c.PlayerSteamID) && p.transform.localScale != Vector3.zero) { size = p.transform.localScale; break; }
            }
            foreach (var c in ClientInstance.playerInstances.Values)
            {
                var p = PreviewOf(lc, c);
                if (p == null) continue;
                if (LobbyState.IsSpectator(c.PlayerSteamID)) { if (p.transform.localScale != Vector3.zero) p.transform.localScale = Vector3.zero; }
                else if (p.transform.localScale == Vector3.zero && size != Vector3.zero) p.transform.localScale = size;
            }
        }

        private static AboubiPreviewLobby PreviewOf(LobbyController lc, ClientInstance c)
        {
            return c != null && c.PlayerId >= 0 && c.PlayerId < lc.previews.Length ? lc.previews[c.PlayerId] : null;
        }

        // back to the game's own places, once, after the mod moved them (the previews outlive a lobby)
        private static void Release(LobbyController lc)
        {
            if (!_moved || _homes == null || lc.previews == null) return;
            bool done = true;
            for (int i = 0; i < lc.previews.Length; i++)
            {
                var p = lc.previews[i];
                if (p == null) continue;
                if (p.transform.localScale == Vector3.zero && _scales.TryGetValue(p, out Vector3 scale)) p.transform.localScale = scale;
                if (i >= _homes.Length) continue;
                Vector3 home = _homes[i];
                if (InitialPos(p) != home) InitialPos(p) = home;
                // a preview still running in lands on its old place: moved when it stands
                if (Running(p)) done = false;
                else if ((p.transform.position - home).sqrMagnitude > 0.0001f) p.transform.position = home;
            }
            _moved = !done;
        }
    }

    /// <summary>The spectators' own slots in the lobby: who's watching and how many places are left.</summary>
    internal static class SpecBox
    {
        private const float W = 320f, Pad = 20f, Row = 40f, Gap = 8f, Head = 36f;
        private static Canvas _canvas;
        private static RectTransform _root;
        private static string _shown = "";

        // not over a loading screen (the game's, or STRAFTH's cover while a map loads), and not once you're in a game
        private static GameObject _cover;
        private static float _coverLook;
        private static bool Busy()
        {
            try
            {
                if (Panel.Loading()) return true;
                var st = Settings.Instance;
                if (st != null && st.localPlayer != null) return true;
                if (_cover == null && Time.unscaledTime >= _coverLook) { _coverLook = Time.unscaledTime + 0.5f; _cover = GameObject.Find("ST_Cover"); }
                if (_cover != null && _cover.activeInHierarchy) return true;
            }
            catch (System.Exception ex) { TournamentPlugin.WarnOnce("SpecBox.Busy", ex); }
            return false;
        }

        internal static void Hide()
        {
            if (_canvas != null && _canvas.gameObject.activeSelf) _canvas.gameObject.SetActive(false);
        }

        internal static void Tick(LobbyController lc)
        {
            if (!Lobby.InMenu() || lc.PlayerListViewContent == null || !lc.PlayerListViewContent.activeInHierarchy || Busy()) { Hide(); return; }
            // the lobby and its players are read 5 times a second, not every frame; at once after a click
            if (Time.unscaledTime < _look)
            {
                if (_want && _canvas != null && !_canvas.gameObject.activeSelf) _canvas.gameObject.SetActive(true);
                return;
            }
            _look = Time.unscaledTime + 0.2f;
            int slots = LobbyState.SpectatorSlots;
            if (slots == 0 && LobbyState.Spectators.Count == 0) { _want = false; Hide(); return; }
            var specs = LobbyState.Members().Where(m => LobbyState.IsSpectator(m.Steam)).ToList();
            _want = slots > 0 || specs.Count > 0;
            if (!_want) { Hide(); return; }
            var sb = new StringBuilder().Append(slots).Append('|').Append(LobbyState.IsSpectator(LobbyState.Me) ? 'S' : 'P')
                .Append(LobbyState.TeamsFull ? 'F' : '-').Append(_note).Append('|');
            foreach (var m in specs) sb.Append(m.Name).Append(',');
            string now = sb.ToString();
            if (_canvas != null && !_canvas.gameObject.activeSelf) _canvas.gameObject.SetActive(true);
            if (now == _shown && _canvas != null) return;
            _shown = now;
            Build(specs.Select(m => m.Name).ToList(), slots);
        }

        private static float _look;
        private static bool _want;

        private static float Height(int rows) => Pad + Head + Gap + rows * (Row + Gap) - Gap + (_note != "" ? 28f : 0f) + Pad;

        // why the last seat change didn't happen
        private static string _note = "";

        private static void Build(List<string> names, int slots)
        {
            UI.Prepare();
            UI.EnsureEventSystem();
            if (_canvas == null) _canvas = UI.MakeCanvas("DT_Spectators", 1100);
            int rows = Mathf.Max(slots, names.Count);
            float h = Height(rows);
            Vector2 at = _root != null ? _root.anchoredPosition : Start();
            if (_root != null) UnityEngine.Object.Destroy(_root.gameObject);

            var window = UI.Window(_canvas.transform);
            _root = window.rectTransform;
            UI.At(_root, 0f, 0f, W, h);
            _root.anchoredPosition = Clamp(at, Screen.width * 1080f / Mathf.Max(1, Screen.height), h);
            window.gameObject.AddComponent<Drag>();

            var head = UI.Label(_root, "spectators", 22f, UI.Txt);
            UI.At(head.rectTransform, Pad, Pad, W - Pad * 2, Head);
            var count = UI.Label(_root, names.Count + " / " + slots, 16f, UI.Dim, TextAlignmentOptions.MidlineRight);
            UI.At(count.rectTransform, Pad, Pad, W - Pad * 2, Head);

            // join (or leave) next to the heading: takes a free seat, or gives yours back (only in the lobby, the seats
            // are locked in a match)
            bool watching = LobbyState.IsSpectator(LobbyState.Me);
            if (watching || names.Count < slots)
            {
                var join = UI.Btn(_root, watching ? "leave" : "join", 15f, () => { _note = LobbyState.AskSeat(!watching); _shown = ""; _look = 0f; }, filled: true);
                float cw = count.GetPreferredValues(count.text).x;
                UI.At((RectTransform)join.transform, W - Pad - cw - 12f - 70f, Pad + 4f, 70f, Head - 8f);
            }
            float y = Pad + Head + Gap;
            for (int i = 0; i < rows; i++)
            {
                bool taken = i < names.Count;
                var cell = UI.Panel(_root, UI.Tint(taken ? 0.1f : 0.04f), UI.RoundSmall);
                UI.At(cell.rectTransform, Pad, y, W - Pad * 2, Row);
                var t = UI.Label(cell.rectTransform, taken ? names[i] : "open", 18f, taken ? UI.Txt : UI.Mix(0.4f), wrap: false);
                UI.Fill(t.rectTransform);
                t.margin = new Vector4(16f, 0f, 16f, 0f);
                y += Row + Gap;
            }
            y -= Gap;
            if (_note != "")
            {
                var n = UI.Label(_root, _note, 15f, UI.Dim);
                UI.At(n.rectTransform, Pad, y + 4f, W - Pad * 2, 24f);
            }
            UI.Seal(window);
        }

        // where it goes first: where it was dragged to last time, or on the left under the game's play buttons
        private static Vector2 Start()
        {
            Vector2 saved = TournamentPlugin.SpectatorBox.Value;
            if (saved.x >= 0f && saved.y >= 0f) return new Vector2(saved.x, -saved.y);
            return new Vector2(64f, -360f);
        }

        internal static Vector2 Clamp(Vector2 p, float sw, float h)
        {
            p.x = Mathf.Clamp(p.x, 16f, Mathf.Max(16f, sw - W - 16f));
            p.y = Mathf.Clamp(p.y, -(1080f - h - 16f), -16f);
            return p;
        }

        private sealed class Drag : MonoBehaviour, IDragHandler, IEndDragHandler
        {
            public void OnDrag(PointerEventData e)
            {
                var rt = (RectTransform)transform;
                float k = _canvas != null && _canvas.scaleFactor > 0f ? _canvas.scaleFactor : 1f;
                rt.anchoredPosition += e.delta / k;
            }

            public void OnEndDrag(PointerEventData e)
            {
                var rt = (RectTransform)transform;
                rt.anchoredPosition = Clamp(rt.anchoredPosition, Screen.width * 1080f / Mathf.Max(1, Screen.height), rt.sizeDelta.y);
                TournamentPlugin.SpectatorBox.Value = new Vector2(rt.anchoredPosition.x, -rt.anchoredPosition.y);
            }
        }
    }
}
