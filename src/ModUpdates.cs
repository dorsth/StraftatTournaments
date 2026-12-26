// Straftat Tournaments - says in the game's main menu when a newer Straftat Tournaments is on Thunderstore. Dorsth was here.
//
// Thunderstore's rules: a package leaves updating to the mod manager and never downloads code itself. So this only
// asks Thunderstore for the newest version number, once at start, and when there is a newer one a notice in the main
// menu says so, under the game's play box. A click on it opens the package's page; installed with a mod manager, the
// notice says to update there. Nothing of it runs during a match, and it shows nowhere but the main menu. The x beside
// it hides it until the game starts again.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;

namespace StraftatTournaments
{
    internal static class ModUpdates
    {
        private const string Me = "Straftat Tournaments";

        private const string Package = "Dorsth/Straftat_Tournaments";
        private const string Api = "https://thunderstore.io/api/experimental/package/" + Package + "/";
        private const string Page = "https://thunderstore.io/c/straftat/p/" + Package + "/";

        private static string _latest, _manager;

        internal static void Start(MonoBehaviour host)
        {
            _manager = Manager(typeof(TournamentPlugin).Assembly.Location);
            host.StartCoroutine(Ask(host));
        }

        private static bool Newer { get { return _latest != null && new Version(_latest) > new Version(TournamentPlugin.Version); } }

        // What Dorsth's mods share without knowing each other, kept with the program under a name: the height of each
        // notice that shows, so they stand under each other, and the menus that are open, so no notice is drawn over a
        // menu and a click in a menu is not a click on a notice.
        private static readonly SortedList<string, float> Heights = Kept<SortedList<string, float>>("dorsth.update.notices");
        private static readonly HashSet<string> Menus = Kept<HashSet<string>>("dorsth.menus.open");

        private static T Kept<T>(string name) where T : class, new()
        {
            T v = AppDomain.CurrentDomain.GetData(name) as T;
            if (v == null) AppDomain.CurrentDomain.SetData(name, v = new T());
            return v;
        }

        internal static int NoticeCount => Heights.Count;

        // Other mods publish their occupied screen pixels, including the gap below each notice.
        internal static float NoticeHeight
        {
            get
            {
                float height = 0;
                for (int i = 0; i < Heights.Count; i++) height += Heights.Values[i];
                return height;
            }
        }

        /// <summary>This mod's menu opened or shut.</summary>
        internal static void Covers(bool open) { if (open) Menus.Add(Me); else Menus.Remove(Me); }

        // What is out, in white. Under it the link, underlined, in the green of Dorsth's menus, and in gray what to
        // do first. Under the mouse it is lit and makes the sound of the game's buttons. With a mod manager there is
        // no link: the second line says where to update. An x beside the first line hides it until the game restarts.
        private sealed class Notice : MonoBehaviour
        {
            private static bool _closed;
            private static readonly Color Link = new Color32(0xB4, 0xF6, 0xB7, 0xFF), Note = new Color32(0xAD, 0xB3, 0xAC, 0xFF), Lit = new Color(0.71f, 0.96f, 0.72f, 0.16f);
            private GUIStyle _big, _link, _small, _x, _xLit;
            private GUIContent _head, _go, _note, _close = new GUIContent("x");
            private Vector2 _headSize, _goSize, _noteSize, _closeSize;
            private int _madeFor = -1;
            private TMP_Text _box; private int _looks; private float _lookAt;
            private bool _over, _down, _overX, _downX;

            private void Awake() { SceneManager.activeSceneChanged += (a, b) => Check(); Check(); }
            private void Check() { _looks = 0; enabled = !_closed && Newer && SceneManager.GetActiveScene().name == "MainMenu"; }
            private void OnDisable() { Heights.Remove(Me); _over = _down = _overX = _downX = false; }

            // Under the game's play box (Training Ground, Tutorial, BABBDI): nothing else is there, with or without a
            // lobby. Measured from the words Training Ground as they stand on screen, so the notice goes when they go
            // (another tab of the main menu). False when they are not on screen. Should the game no longer have those
            // words, it is where they are on a 16:9 screen today.
            private bool Corner(float k, out Vector2 at)
            {
                at = new Vector2(378f * k, 352f * k);
                if (_box == null && _looks < 5 && Time.unscaledTime >= _lookAt)
                {
                    _looks++; _lookAt = Time.unscaledTime + 2f;
                    foreach (TMP_Text t in Resources.FindObjectsOfTypeAll<TMP_Text>())
                        if (t.text == "Training Ground" && t.gameObject.scene.IsValid()) { _box = t; break; }
                }
                if (_box == null) return _looks >= 5;
                Canvas c = _box.canvas; Bounds b = _box.textBounds;
                if (!_box.isActiveAndEnabled || c == null || b.size.x < 1f) return false;
                Camera cam = c.renderMode == RenderMode.ScreenSpaceOverlay ? null : c.worldCamera;
                Vector2 lo = RectTransformUtility.WorldToScreenPoint(cam, _box.transform.TransformPoint(b.min)), hi = RectTransformUtility.WorldToScreenPoint(cam, _box.transform.TransformPoint(b.max));
                // the way from the words to under the box is the game's, so it goes by the scale of the game's canvas
                float s = c.rootCanvas.scaleFactor;
                at = new Vector2(lo.x - 20f * s, Screen.height - (lo.y + hi.y) * 0.5f + 167f * s);
                return true;
            }

            private void OnGUI()
            {
                float k = Screen.height / 1080f;
                Vector2 at;
                if (Menus.Count > 0 || !Corner(k, out at)) { Heights.Remove(Me); _over = _down = _overX = _downX = false; return; }
                if (_madeFor != Screen.height)
                {
                    _madeFor = Screen.height;
                    _big = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(20f * k), fontStyle = FontStyle.BoldAndItalic, alignment = TextAnchor.UpperLeft, richText = false, wordWrap = false, padding = new RectOffset(), margin = new RectOffset() };
                    _big.normal.textColor = Color.white;
                    _link = new GUIStyle(_big); _link.normal.textColor = Link;
                    _small = new GUIStyle(_big) { fontSize = Mathf.RoundToInt(15f * k), fontStyle = FontStyle.Italic }; _small.normal.textColor = Note;
                    _x = new GUIStyle(_big) { fontStyle = FontStyle.Bold }; _x.normal.textColor = Note;
                    _xLit = new GUIStyle(_x); _xLit.normal.textColor = Color.white;
                    _head = new GUIContent(Me + " " + _latest + " is out");
                    _go = new GUIContent(_manager != null ? "Update it in " + _manager : "Click to get it on Thunderstore");
                    _note = new GUIContent("(close the game before you install)");
                    _headSize = _big.CalcSize(_head); _goSize = _big.CalcSize(_go); _noteSize = _small.CalcSize(_note); _closeSize = _x.CalcSize(_close);
                }
                // lead: above the link, as much as the game's own announcement has between its lines.
                // gap: under the link, so the note stands clear of the underline.
                float lead = Mathf.Round(3f * k), gap = Mathf.Round(4f * k), pad = Mathf.Round(6f * k), line = Mathf.Max(1f, Mathf.Round(2f * k));
                float h = _headSize.y + lead + _goSize.y + gap + _noteSize.y;
                // below the notices before this one in the list
                Heights[Me] = h + Mathf.Round(24f * k);
                float above = 0f;
                for (int i = Heights.IndexOfKey(Me) - 1; i >= 0; i--) above += Heights.Values[i];
                var r = new Rect(Mathf.Round(at.x), Mathf.Round(at.y + above), Mathf.Max(_headSize.x, Mathf.Max(_goSize.x, _noteSize.x)), h);
                // the x, right of the notice on its first line, inside the one box that lights
                var x = new Rect(r.xMax + 2f * pad, r.y, _closeSize.x, _closeSize.y);
                var lit = new Rect(r.x - pad, r.y - pad, x.xMax - r.x + 2f * pad, r.height + 2f * pad);
                Event ev = Event.current;
                bool overX = new Rect(x.x - pad, x.y - pad, x.width + 2f * pad, x.height + 2f * pad).Contains(ev.mousePosition);
                bool over = !overX && _manager == null && lit.Contains(ev.mousePosition);
                // a left click that began on the notice: not a button let go over it that was pressed elsewhere
                if (ev.type == EventType.MouseDown) { _down = over && ev.button == 0; _downX = overX && ev.button == 0; }
                else if (ev.type == EventType.MouseUp)
                {
                    bool click = _down && over && ev.button == 0, close = _downX && overX && ev.button == 0;
                    _down = _downX = false;
                    if (click) { ev.Use(); Application.OpenURL(Page); return; }
                    if (close) { ev.Use(); _closed = true; enabled = false; return; }
                }
                if (ev.type != EventType.Repaint) return;
                if (over != _over || overX != _overX)
                {
                    bool lights = (over || overX) && !(_over || _overX);
                    _over = over; _overX = overX;
                    PauseManager pm = PauseManager.Instance;
                    // a sound that cannot play is no reason to lose the notice
                    if (lights && pm != null && Application.isFocused) try { pm.PlayMenuClip(pm.genericMenuClip); } catch (Exception) { }
                }
                Color was = GUI.color;
                if (over || overX) { GUI.color = Lit; GUI.DrawTexture(lit, Texture2D.whiteTexture); GUI.color = was; }
                GUI.Label(x, _close, overX ? _xLit : _x);
                GUI.Label(new Rect(r.x, r.y, _headSize.x, _headSize.y), _head, _big);
                var go = new Rect(r.x, r.y + _headSize.y + lead, _goSize.x, _goSize.y);
                GUI.Label(go, _go, _manager == null ? _link : _big);
                if (_manager == null) { GUI.color = Link; GUI.DrawTexture(new Rect(go.x, go.yMax - line, go.width, line), Texture2D.whiteTexture); GUI.color = was; }
                GUI.Label(new Rect(r.x, go.yMax + gap, _noteSize.x, _noteSize.y), _note, _small);
            }
        }

        // the files of a mod manager's profile sit under its own folder, in a "profiles" folder
        private static string Manager(string path)
        {
            string p = (path ?? "").Replace('/', '\\').ToLowerInvariant();
            if (p.Contains("r2modman")) return "r2modman";
            if (p.Contains("thunderstore mod manager")) return "Thunderstore Mod Manager";
            if (p.Contains("gale") && p.Contains("\\profiles\\")) return "Gale";
            if (p.Contains("\\profiles\\")) return "your mod manager";
            return null;
        }

        private static IEnumerator Ask(MonoBehaviour host)
        {
            using (UnityWebRequest req = UnityWebRequest.Get(Api))
            {
                req.timeout = 10;
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success) { TournamentPlugin.Log.LogInfo("Updates: Thunderstore did not answer: " + req.error); yield break; }
                Match m = Regex.Match(req.downloadHandler.text, "\"latest\"\\s*:\\s*\\{[^{}]*?\"version_number\"\\s*:\\s*\"(\\d+\\.\\d+\\.\\d+)\"");
                if (m.Success) _latest = m.Groups[1].Value;
            }
            if (!Newer) yield break;
            TournamentPlugin.Log.LogMessage(Me + " " + _latest + " is out (you have " + TournamentPlugin.Version + ").");
            host.gameObject.AddComponent<Notice>();
        }
    }
}
