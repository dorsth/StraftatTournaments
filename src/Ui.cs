// Straftat Tournaments - a STRAFTAT mod (BepInEx 5). Dorsth was here.
// The panel's look: glass windows over a live blur, rounded corners, one color system.

using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace StraftatTournaments
{
    internal static class UI
    {
        public static TMP_FontAsset Font;
        public static FontStyles Style = FontStyles.Bold | FontStyles.Italic;
        private static Sprite _round;
        public static Sprite Round => _round != null ? _round : (_round = RoundSprite(10));
        public static Sprite RoundSmall,RoundRing,RoundSmallRing;
        // The colors: the windows (glass) are the background color, everything on them the text color: text as is,
        // dimmer text mixed toward the background (Mix, Dim), every fill the text color see-through (Tint). STRAFTH's
        // menu colors when it's installed (read again each time a panel is built, so a change there shows here too),
        // otherwise STRAFTH's default mint on dark olive.
        public static readonly Color MintTxt = new Color32(0xb5, 0xf7, 0xb7, 0xff), MintBg = new Color32(0x15, 0x16, 0x10, 0xff),
            MintGlass = new Color32(0x0c, 0x0d, 0x09, 0xff);
        public static Color Txt = MintTxt, Bg = MintBg, GlassColor = MintGlass;
        private const string StrafthConfig = "dorsth.straftat.strafth.cfg";

        public static void LoadColors()
        {
            string text = "B5F7B7", back = "151610";
            try
            {
                string path = System.IO.Path.Combine(BepInEx.Paths.ConfigPath, StrafthConfig);
                if (System.IO.File.Exists(path))
                {
                    foreach (string line in System.IO.File.ReadAllLines(path))
                    {
                        int eq = line.IndexOf('=');
                        if (eq < 0 || line.TrimStart().StartsWith("#")) continue;
                        string key = line.Substring(0, eq).Trim(), val = line.Substring(eq + 1).Trim().TrimStart('#');
                        if (val.Length != 6) continue;
                        if (key == "Menu color") text = val;
                        else if (key == "Menu background") back = val;
                    }
                }
            }
            catch (System.Exception ex) { TournamentPlugin.WarnOnce("UI.LoadColors", ex); }
            Color t, b;
            if (!ColorUtility.TryParseHtmlString("#" + text, out t)) t = MintTxt;
            if (!ColorUtility.TryParseHtmlString("#" + back, out b)) b = MintBg;
            t.a = b.a = 1f;
            Txt = t;
            Bg = b;
            bool mint = Mathf.Abs(b.r - MintBg.r) + Mathf.Abs(b.g - MintBg.g) + Mathf.Abs(b.b - MintBg.b) < 0.01f;
            GlassColor = mint ? MintGlass : new Color(b.r * 0.6f, b.g * 0.6f, b.b * 0.6f, 1f);
        }

        // the text on a filled button: the background color, unless the two colors are too close to tell apart
        public static Color OnFill
        {
            get
            {
                if (Mathf.Abs(Txt.grayscale - Bg.grayscale) >= 0.35f) return Bg;
                return Txt.grayscale < 0.5f ? Color.white : Color.black;
            }
        }
        public const float GlassAlpha = 0.66f;
        public static Color Mix(float k) { return Color.Lerp(Bg, Txt, k); }
        public static Color A(Color c, float a) { c.a = a; return c; }
        public static Color Tint(float k) { return A(Txt, k); }
        public static Color Dim { get { return Mix(0.66f); } }

        // the camera a piece of UI is drawn with, for screen positions
        public static Camera CamOf(Component c)
        {
            var canvas = c != null ? c.GetComponentInParent<Canvas>() : null;
            if (canvas == null) return null;
            canvas = canvas.rootCanvas;
            return canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        }
        public const float SmallText = 18f,SmallSpacing = 5f;

        public static void MainFont(TextMeshProUGUI t) { t.characterSpacing = 0f; }

        public static void Prepare()
        {
            LoadColors();
            if (RoundSmall == null) RoundSmall = RoundSprite(5);
            if (RoundRing == null) RoundRing = RoundSprite(10, 1.5f);
            if (RoundSmallRing == null) RoundSmallRing = RoundSprite(5, 1.25f);
            FindFonts();
        }

        // The menu font has no ∞ (instagib's "no time limit"): a loaded font that has it is added as a fallback.
        private static void AddFallbackFor(TMP_FontAsset font, char c, TMP_FontAsset[] all)
        {
            try
            {
                if (font.HasCharacter(c, true)) return;
                foreach (var f in all)
                {
                    if (f == null || f == font || !f.HasCharacter(c)) continue;
                    if (font.fallbackFontAssetTable == null) font.fallbackFontAssetTable = new System.Collections.Generic.List<TMP_FontAsset>();
                    font.fallbackFontAssetTable.Add(f);
                    return;
                }
            }
            catch (System.Exception ex) { TournamentPlugin.WarnOnce("UI.AddFallbackFor", ex); }
        }

        private static void FindFonts()
        {
            // searching every font asset is slow, only until it's found
            if (Font != null) return;
            TMP_FontAsset[] all;
            try { all = Resources.FindObjectsOfTypeAll<TMP_FontAsset>(); } catch { all = new TMP_FontAsset[0]; }
            int best = 0;
            foreach (var f in all)
            {
                if (f == null) continue;
                string n = f.name.ToLowerInvariant();
                int s = 0;
                if (n.Contains("gothic") || n.Contains("century")) s = 2;
                if (n.Contains("gothicbi")) s = 5;
                else if (s > 0 && n.Contains("bold") && n.Contains("italic")) s = 4;
                else if (s > 0 && (n.Contains("bold") || n.Contains("italic"))) s = 3;
                if (s > best) { best = s; Font = f; }
            }
            if (Font != null)
            {
                // GOTHICBI is already bold italic.
                string n = Font.name.ToLowerInvariant();
                Style = FontStyles.Normal;
                if (!n.Contains("gothicbi"))
                {
                    if (!n.Contains("italic")) Style |= FontStyles.Italic;
                    if (!n.Contains("bold")) Style |= FontStyles.Bold;
                }
                TournamentPlugin.Log.LogInfo("Menu font: " + Font.name);
                AddFallbackFor(Font, '\u221E', all);
            }
            if (Font == null)
            {
                try
                {
                    var pm = PauseManager.Instance;
                    var t = pm != null ? pm.GetComponentInChildren<TMP_Text>(true) : null;
                    if (t != null) Font = t.font;
                }
                catch (System.Exception ex) { TournamentPlugin.WarnOnce("UI.FindFonts", ex); }
            }
            if (Font == null) Font = TMP_Settings.defaultFontAsset;
        }

        // a rounded rectangle, or only its edge (ring: how thick the edge is, 0 for filled)
        // Rounded corners, a little uneven like they were shaped by hand (the same shape as the website's panels):
        // each corner its own width and height around r. The rings use the same shape so edges sit on their fills.
        private static readonly float[] CornerW = { 1.14f, 0.86f, 1.21f, 0.93f }; // top left, top right, bottom right, bottom left
        private static readonly float[] CornerH = { 0.93f, 1.14f, 0.86f, 1.07f };

        private static Sprite RoundSprite(int r, float ring = 0f)
        {
            float tlw = r * CornerW[0], trw = r * CornerW[1], brw = r * CornerW[2], blw = r * CornerW[3];
            float tlh = r * CornerH[0], trh = r * CornerH[1], brh = r * CornerH[2], blh = r * CornerH[3];
            int left = Mathf.CeilToInt(Mathf.Max(tlw, blw)), right = Mathf.CeilToInt(Mathf.Max(trw, brw));
            int top = Mathf.CeilToInt(Mathf.Max(tlh, trh)), bottom = Mathf.CeilToInt(Mathf.Max(blh, brh));
            int w = left + right + 4, h = top + bottom + 4;
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float fx = x + 0.5f, fy = y + 0.5f;
                    // how far inside the shape this pixel is (texture y runs up, so the top corners are at h)
                    float inside;
                    if (fx < tlw && fy > h - tlh) inside = InEllipse(fx - tlw, fy - (h - tlh), tlw, tlh);
                    else if (fx > w - trw && fy > h - trh) inside = InEllipse(fx - (w - trw), fy - (h - trh), trw, trh);
                    else if (fx > w - brw && fy < brh) inside = InEllipse(fx - (w - brw), fy - brh, brw, brh);
                    else if (fx < blw && fy < blh) inside = InEllipse(fx - blw, fy - blh, blw, blh);
                    else inside = Mathf.Min(Mathf.Min(fx, w - fx), Mathf.Min(fy, h - fy));
                    float a = Mathf.Clamp01(inside + 0.5f);
                    if (ring > 0f) a *= Mathf.Clamp01(ring - inside + 0.5f);
                    px[y * w + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            }
            t.SetPixels32(px);
            t.Apply();
            Object.DontDestroyOnLoad(t);
            var s = Sprite.Create(t, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(left, bottom, right, top));
            Object.DontDestroyOnLoad(s);
            return s;
        }

        // Distance in pixels from a point (relative to the ellipse's center) to the ellipse's edge, positive inside.
        private static float InEllipse(float dx, float dy, float rx, float ry)
        {
            float u = dx / rx, v = dy / ry;
            float f = Mathf.Sqrt(u * u + v * v);
            if (f < 1e-4f) return Mathf.Min(rx, ry);
            float g = Mathf.Sqrt(u * u / (rx * rx) + v * v / (ry * ry)) / f;
            return (1f - f) / g;
        }

        public static RectTransform Node(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            if (parent != null) go.layer = parent.gameObject.layer;
            return (RectTransform)go.transform;
        }

        // Places a rect from the parent's top-left corner.
        public static RectTransform At(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
            return rt;
        }

        public static RectTransform Fill(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            return rt;
        }

        public static Image Panel(Transform parent, Color c, Sprite s = null)
        {
            var rt = Node("panel", parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = c;
            img.raycastTarget = false;
            if (s != null) { img.sprite = s; img.type = Image.Type.Sliced; }
            return img;
        }

        public static TextMeshProUGUI Label(Transform parent, string text, float size, Color c, TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft, bool wrap = true)
        {
            var rt = Node("text", parent);
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            if (Font != null) t.font = Font;
            // the game's font materials carry a soft outline and shadow for its own hud: ours are drawn plain
            var clean = CleanMaterial(t.font);
            if (clean != null) t.fontSharedMaterial = clean;
            t.extraPadding = false;
            // small text (captions, labels, values, pills) gets a little air between the letters
            if (size <= SmallText) t.characterSpacing = SmallSpacing;
            t.fontStyle = Style;
            t.text = text;
            t.fontSize = size;
            t.color = c;
            t.alignment = align;
            t.enableWordWrapping = wrap;
            t.overflowMode = TextOverflowModes.Ellipsis;
            t.raycastTarget = false;
            return t;
        }

        private static readonly Dictionary<TMP_FontAsset, Material> cleanMats = new Dictionary<TMP_FontAsset, Material>();

        // A copy of the font's material without outline, shadow (underlay), glow or thickening.
        private static Material CleanMaterial(TMP_FontAsset font)
        {
            if (font == null || font.material == null) return null;
            Material m;
            if (cleanMats.TryGetValue(font, out m) && m != null) return m;
            try
            {
                m = new Material(font.material) { name = font.material.name + " (tournament clean)" };
                foreach (var k in new[] { "OUTLINE_ON", "UNDERLAY_ON", "UNDERLAY_INNER", "GLOW_ON" }) m.DisableKeyword(k);
                foreach (var p in new[] { "_OutlineWidth", "_OutlineSoftness", "_FaceDilate", "_UnderlayOffsetX", "_UnderlayOffsetY", "_UnderlayDilate", "_UnderlaySoftness", "_GlowPower", "_GlowOuter", "_GlowInner", "_GlowOffset" })
                    if (m.HasProperty(p)) m.SetFloat(p, 0f);
                foreach (var p in new[] { "_UnderlayColor", "_OutlineColor" }) if (m.HasProperty(p)) m.SetColor(p, new Color(0f, 0f, 0f, 0f));
                // a slightly sharper edge than the default
                if (m.HasProperty("_Sharpness")) m.SetFloat("_Sharpness", 0.35f);
                // the edge softness is worked out from the outline and shadow sizes: with those gone, work it out again
                // (left as it was, the letters keep the soft edge the outline needed)
                ShaderUtilities.GetShaderPropertyIDs();
                ShaderUtilities.UpdateShaderRatios(m);
                Object.DontDestroyOnLoad(m);
            }
            catch { m = null; }
            cleanMats[font] = m;
            return m;
        }

        /// <summary>A window: see-through over a live blur, with a soft ring around it. Call
        /// Seal on it once its contents are built.</summary>
        public static Image Window(Transform parent)
        {
            // a light tint hides the game like fog at the same opacity a dark one lets it through: the lighter the
            // background, the less of it is laid over
            float alpha = GlassAlpha * Mathf.Lerp(1f, 0.45f, Mathf.Clamp01(GlassColor.grayscale * 1.6f));
            var img = Panel(parent, A(GlassColor, alpha), Round);
            img.raycastTarget = true;
            Edge(img, Tint(0.2f), false);
            Blur.Behind(img);
            return img;
        }

        /// <summary>Last on a window: makes it solid in the windows' picture, so the screen under it doesn't show
        /// through when that's laid over (see Blur.AlphaOnly).</summary>
        public static void Seal(Image window)
        {
            if (window == null) return;
            var seal = Panel(window.transform, Color.white, Round);
            seal.material = Blur.AlphaOnly();
            Fill(seal.rectTransform);
        }

        public static Image Edge(Image host, Color c, bool small = true)
        {
            var img = Panel(host.transform, c, small ? RoundSmallRing : RoundRing);
            Fill(img.rectTransform);
            return img;
        }

        /// <summary>The picked one of a set: a lighter box with a ring.</summary>
        public static Image Accent(Transform parent)
        {
            var img = Panel(parent, Tint(0.15f), RoundSmall);
            Edge(img, Tint(0.5f));
            return img;
        }

        public static void Center(Button b)
        {
            var t = b.GetComponentInChildren<TextMeshProUGUI>();
            if (t == null) return;
            t.alignment = TextAlignmentOptions.Center;
            t.margin = Vector4.zero;
        }

        // a button at its place from the parent's top-left corner, its text in the middle
        public static Button BtnAt(Transform parent, string text, float size, UnityAction onClick, float x, float y, float w, float h, bool filled = false)
        {
            var b = Btn(parent, text, size, onClick, filled);
            At((RectTransform)b.transform, x, y, w, h);
            Center(b);
            return b;
        }

        public static Button Btn(Transform parent, string text, float size, UnityAction onClick, bool filled = false)
        {
            var img = Panel(parent, filled ? Txt : Tint(0.14f), RoundSmall);
            img.raycastTarget = true;
            var b = img.gameObject.AddComponent<Button>();
            var cb = b.colors;
            cb.normalColor = new Color(1f, 1f, 1f, filled ? 0.85f : 0f);
            cb.highlightedColor = Color.white;
            cb.pressedColor = new Color(1f, 1f, 1f, filled ? 0.65f : 0.6f);
            cb.selectedColor = cb.normalColor;
            cb.fadeDuration = 0.06f;
            b.navigation = new Navigation { mode = Navigation.Mode.None };
            b.targetGraphic = img;
            SetColors(b, cb);
            if (onClick != null) b.onClick.AddListener(onClick);
            img.gameObject.AddComponent<MenuSound>();
            if (text != null)
            {
                var t = Label(img.transform, text, size, filled ? OnFill : Txt, filled ? TextAlignmentOptions.Center : TextAlignmentOptions.MidlineLeft);
                // a button says what it does: main font at any size
                MainFont(t);
                Fill(t.rectTransform);
                t.margin = filled ? Vector4.zero : new Vector4(16f, 0f, 16f, 0f);
            }
            return b;
        }

        // Assigning colors makes a selectable fade from its old tint, which flashes every new button. Snap instead.
        public static void SetColors(Selectable sel, ColorBlock cb)
        {
            sel.colors = cb;
            if (sel.targetGraphic != null) sel.targetGraphic.CrossFadeColor(cb.normalColor, 0f, true, true);
        }

        // A canvas for windows: drawn by the windows' camera over a live blur (Blur), its clicks before the game's.
        public static Canvas MakeCanvas(string name, int order)
        {
            var go = new GameObject(name);
            Object.DontDestroyOnLoad(go);
            go.layer = Blur.MenuLayer;
            var c = go.AddComponent<Canvas>();
            c.renderMode = RenderMode.ScreenSpaceCamera;
            c.worldCamera = Blur.MenuCamera();
            c.planeDistance = 10f;
            c.sortingOrder = order;
            var sc = go.AddComponent<CanvasScaler>();
            sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            sc.referenceResolution = new Vector2(1920f, 1080f);
            sc.matchWidthOrHeight = 1f;
            go.AddComponent<TopRaycaster>();
            Blur.Add(c);
            return c;
        }

        public static void EnsureEventSystem()
        {
            if (EventSystem.current != null || Object.FindObjectOfType<EventSystem>() != null) return;
            var go = new GameObject("DT_EventSystem");
            Object.DontDestroyOnLoad(go);
            go.AddComponent<EventSystem>();
            go.AddComponent<StandaloneInputModule>();
        }

    }

    // The windows' raycaster: their clicks come before the game's own menus under them.
    internal sealed class TopRaycaster : GraphicRaycaster
    {
        public override int sortOrderPriority { get { return int.MaxValue; } }
        public override int renderOrderPriority { get { return int.MaxValue; } }
    }

    /// <summary>The game's own menu sounds on a button: one when the mouse comes onto it, one when it's pressed.</summary>
    internal sealed class MenuSound : MonoBehaviour, UnityEngine.EventSystems.IPointerEnterHandler, UnityEngine.EventSystems.IPointerDownHandler
    {
        // the panel is built again after a click: a new button under the mouse isn't a new hover
        private float _made;
        private void Awake() { _made = Time.unscaledTime; }

        public void OnPointerEnter(UnityEngine.EventSystems.PointerEventData e)
        {
            var pm = PauseManager.Instance;
            if (pm == null || !Application.isFocused || Time.unscaledTime - _made < 0.2f) return;
            try { pm.PlayMenuClip(pm.genericMenuClip); } catch (System.Exception ex) { TournamentPlugin.WarnOnce("MenuSound.OnPointerEnter", ex); }
        }

        public void OnPointerDown(UnityEngine.EventSystems.PointerEventData e)
        {
            var pm = PauseManager.Instance;
            if (pm == null) return;
            try { pm.PlayMenuClip(pm.pressMenuClip); } catch (System.Exception ex) { TournamentPlugin.WarnOnce("MenuSound.OnPointerDown", ex); }
        }
    }
}
