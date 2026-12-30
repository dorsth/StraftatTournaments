using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StraftatTournaments
{
    internal sealed partial class RankedPreview
    {
        private GameObject _shortcutLayer;
        private RawImage _shortcut;
        private TMP_Text _quickMatch, _shortcutLabel, _browserLabel;
        private Color _browserColor;
        private bool _lobbyOnly;
        private bool _shortcutPlaced;
        private double _nextShortcutCheck;
        private float _shortcutScale;
        private static readonly Color LobbyGray = new Color32(174, 174, 174, 255);

        internal void BindBrowserLabel(TMP_Text label)
        {
            _browserLabel = label;
            _browserColor = label.color;
            if (_lobbyOnly) label.color = LobbyGray;
        }

        // Keep only the shortcut visible in a lobby. No profile reads or queue actions.
        private void SetLobbyMode(bool occupied)
        {
            _lobbyOnly = occupied;
            if (_browserLabel) _browserLabel.color = occupied ? LobbyGray : _browserColor;
            if (_canvas) _canvas.gameObject.SetActive(false);
            if (!occupied)
            {
                if (!_cardToggle) Clear();
                return;
            }
            CancelCardOpen();
            ClosePicker();
            CloseBoard();
            if (_align != null) { StopCoroutine(_align); _align = null; }
            FoldCard();
            if (!_canvas)
            {
                UI.Prepare();
                _canvas = UI.MakeCanvas("DT_SeasonPreview", 1147);
            }
            _canvas.gameObject.SetActive(true);
            LayoutLobbyShortcut();
        }

        private void LayoutLobbyShortcut()
        {
            _cardScreen = new Vector2(Screen.width, Screen.height);
            _canvas.GetComponent<CanvasScaler>().matchWidthOrHeight = Screen.width * 9 < Screen.height * 16 ? 0 : 1;
            PlaceShortcut(Mathf.Max(.01f, _canvas.scaleFactor));
        }

        // QuickJoinButton is a 228 x 65 invisible hit area. The actual plate
        // is part of the 1920 x 1080 menu artwork, rendered before its labels.
        private static readonly Rect QuickPlate = new Rect(1193, 99, 169, 97);

        // The Play menu can be rebuilt, after Explorer for one, and Quick Match with it. Then the button is placed again.
        private void UpdateShortcut(bool available)
        {
            if (!_canvas || !_canvas.gameObject.activeSelf) return;
            // A new canvas gets its real scale a frame late, and a new resolution changes it.
            if (!available || !Mathf.Approximately(_shortcutScale, _canvas.scaleFactor))
            {
                _shortcutPlaced = false;
                _nextShortcutCheck = 0;
            }
            if (available && (!_shortcutPlaced || !_shortcutLayer || !_quickMatch ||
                (!_lobbyOnly && !_quickMatch.isActiveAndEnabled)) &&
                Time.realtimeSinceStartupAsDouble >= _nextShortcutCheck)
            {
                PlaceShortcut(Mathf.Max(.01f, _canvas.scaleFactor));
            }
            bool show = available && _shortcutPlaced &&
                (_lobbyOnly || (_quickMatch && _quickMatch.isActiveAndEnabled));
            if (_shortcutLayer && _shortcutLayer.activeSelf != show) _shortcutLayer.SetActive(show);
        }

        private void PlaceShortcut(float scale)
        {
            _shortcutPlaced = false;
            _shortcutScale = scale;
            _nextShortcutCheck = Time.realtimeSinceStartupAsDouble + .25;
            var menu = MenuController.Instance;
            if (!menu || !menu.playMenu) return;
            var play = menu.playMenu.transform;
            var frame = play.Find("QuickJoinbuttonParent/QuickJoinButton");
            _quickMatch = frame ? frame.GetComponentInChildren<TMP_Text>(true) : null;
            if (!_quickMatch || (!_lobbyOnly && !_quickMatch.isActiveAndEnabled) || !play.parent) return;
            var native = _quickMatch.GetComponentInParent<Button>(true);
            var source = _quickMatch.GetComponentInParent<Canvas>(true);
            if (!native || !source) return;
            var surface = play.parent.Find("MenuHUDDisplayTexture");
            var hud = surface ? surface.GetComponent<RawImage>() : null;
            var canvas = source.rootCanvas;
            var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            var art = hud ? hud.rectTransform : (RectTransform)play.parent;
            Vector2 ScreenPoint(float x, float y) => RectTransformUtility.WorldToScreenPoint(camera,
                art.TransformPoint(art.rect.center + new Vector2(x - 960, 540 - y)));
            var plate = QuickPlate;
            var top = ScreenPoint(plate.x, plate.yMax + 10);
            var bottom = ScreenPoint(plate.xMax, plate.yMax + 10 + plate.height);
            if (bottom.x <= top.x || bottom.y >= top.y) return;
            if (!_shortcutLayer) BuildShortcut(native);
            var rect = _shortcut.rectTransform;
            rect.sizeDelta = plate.size;
            rect.localScale = new Vector3((bottom.x - top.x) / (rect.sizeDelta.x * scale),
                (top.y - bottom.y) / (rect.sizeDelta.y * scale), 1);
            rect.anchoredPosition = new Vector2((top.x - Screen.width * .5f) / scale,
                (top.y - Screen.height) / scale);
            if (_board && _boardWindow) MoveBoard(Vector2.zero);

            // Reference the existing HUD render directly. No capture or extra camera.
            _shortcutLabel.color = _lobbyOnly ? LobbyGray : _quickMatch.color;
            var texture = hud && !_lobbyOnly ? hud.texture : null;
            _shortcut.texture = texture;
            _shortcut.color = _lobbyOnly ? new Color(.15f, .15f, .15f, .92f) :
                texture ? hud.color : new Color(.19f, .21f, .15f, 1);
            _shortcutPlaced = true;
            if (!texture) return;
            var uv = hud.uvRect;
            // The upper edge of the HUD includes the grille behind Quick Match.
            // Inset the top and sides only. Keep the original bottom bevel and hit area.
            const float topInset = 4f, sideInset = 3f;
            _shortcut.uvRect = new Rect(uv.x + uv.width * ((plate.x + sideInset) / 1920f),
                uv.y + uv.height * (1 - plate.yMax / 1080f),
                uv.width * (plate.width - 2 * sideInset) / 1920f,
                uv.height * (plate.height - topInset) / 1080f);
        }

        private void BuildShortcut(Button native)
        {
            var rect = UI.Node("Ranked shortcut", _canvas.transform);
            _shortcutLayer = rect.gameObject;
            _shortcutLayer.SetActive(false);
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1);
            rect.pivot = new Vector2(0, 1);
            _shortcut = _shortcutLayer.AddComponent<RawImage>();

            // Restore the recessed left lip lost to the HUD crop, inside the plate.
            var lip = UI.Node("Left bevel", rect);
            lip.anchorMin = Vector2.zero;
            lip.anchorMax = Vector2.up;
            lip.pivot = new Vector2(0, .5f);
            lip.sizeDelta = new Vector2(4, -3);
            lip.anchoredPosition = new Vector2(0, 1.5f);
            var shade = lip.gameObject.AddComponent<Image>();
            shade.color = new Color(0, 0, 0, .32f);
            shade.raycastTarget = false;

            var text = UI.Fill(UI.Node("RANKED", rect)).gameObject.AddComponent<TextMeshProUGUI>();
            _shortcutLabel = text;
            text.font = _quickMatch.font;
            text.fontSharedMaterial = _quickMatch.fontSharedMaterial;
            text.fontStyle = _quickMatch.fontStyle;
            text.characterSpacing = _quickMatch.characterSpacing;
            text.color = _quickMatch.color;
            text.alignment = TextAlignmentOptions.Center;
            text.enableWordWrapping = false;
            text.raycastTarget = false;
            text.text = "RANKED";
            text.fontSize = text.fontSizeMax = _quickMatch.fontSize;
            text.fontSizeMin = 26;
            text.enableAutoSizing = true;
            text.margin = new Vector4(8, 0, 8, 0);

            // The plate stays untinted. Only the lettering responds to hover.
            var button = _shortcutLayer.AddComponent<Button>();
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.targetGraphic = text;
            UI.SetColors(button, native.colors);
            button.onClick.AddListener(Ranked.ToggleHome);
            _shortcutLayer.AddComponent<MenuSound>();
        }
    }
}
