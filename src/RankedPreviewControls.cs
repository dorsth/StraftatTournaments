using System;
using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StraftatTournaments
{
    internal sealed partial class RankedPreview
    {
        // Home uses WindowPositionTween.panel, independently of PauseManager.pause.
        private static GameObject _escapePanel;
        internal static void ObserveHomePanel(GameObject ___panel)
        {
            if (___panel && ___panel.activeInHierarchy) _escapePanel = ___panel;
        }

        private bool _cardTeams, _boardTeams;
        private const float BoardTop = 375f;
        private Vector2 _position = new Vector2(722 - 960, -BoardTop);
        private RectTransform _boardWindow;
        private RankedStandings.Entry _selected;
        private RectTransform _card;

        private sealed class MoveWindow : MonoBehaviour, IDragHandler, IPointerClickHandler
        {
            internal Action<Vector2> Move;
            internal Action ResetPosition, Click;
            public void OnPointerClick(PointerEventData data)
            {
                if (data.dragging) return;
                if (data.button == PointerEventData.InputButton.Right ||
                    (data.button == PointerEventData.InputButton.Left && data.clickCount == 2))
                    ResetPosition?.Invoke();
                else if (data.button == PointerEventData.InputButton.Left) Click?.Invoke();
            }
            public void OnDrag(PointerEventData data)
            {
                if (data.button == PointerEventData.InputButton.Left) Move(data.delta);
            }
        }

        private Vector2? _customCard;
        private RectTransform _frame, _grip;
        private static readonly Vector2 DefaultCardSize = new Vector2(304, 312);
        private Vector2 _cardSize = DefaultCardSize;
        private Coroutine _align;
        private Vector2 _cardScreen;
        private TMPro.TMP_Text _training, _lastPlayRow;

        private float _noticeHeight;
        private int _noticeCount;
        private bool _barExpanded;
        private RectTransform _header, _details, _modes, _links;
        private GameObject _bar;
        private CanvasGroup _detailGroup, _cardGroup;
        // FullHeight is the space shared with update notices, including the gap below them.
        private const float CardWidth = 292, LayoutHeight = 300, FullHeight = 306, BarHeight = 48;

        // Convert a top-left design rect into proportional anchors without stretching text.
        private static void Across(RectTransform rect, float left = 0, float right = 1)
        {
            rect.anchorMin = new Vector2(left, 1);
            rect.anchorMax = new Vector2(right, 1);
            rect.anchoredPosition -= new Vector2(left * CardWidth, 0);
            rect.sizeDelta -= new Vector2((right - left) * CardWidth, 0);
        }

        // Keep the card above the bottom menu. A stack of notices gets first use of the gap.
        private static float CardHeight(float reserved, int notices)
        {
            if (reserved <= 0) return FullHeight;
            if (notices < 2 && reserved + 148 <= FullHeight) return 148;
            return reserved + BarHeight <= FullHeight ? BarHeight : 0;
        }

        private bool CardAvatar(Transform parent, float x, float y, float size)
        {
            var avatar = _selected == null && _steam != 0 ? Panel.Avatar(_steam) : null;
            if (avatar == null) return false;
            var pic = UI.Node("Avatar", parent).gameObject.AddComponent<RawImage>();
            pic.raycastTarget = false;
            pic.texture = avatar;
            pic.uvRect = new Rect(0, 1, 1, -1);
            UI.At(pic.rectTransform, x, y, size, size);
            return true;
        }

        private GameObject BuildBar()
        {
            var bar = UI.BtnAt(_card, null, 1, () => { _barExpanded = true; PlaceCard(); }, 0, 0, 292, BarHeight);
            var root = bar.transform;
            root.SetSiblingIndex(_header.GetSiblingIndex());
            float start = CardAvatar(root, 12, 8, 32) ? 54 : 16;
            Text(root, "Ranked", 18, start, 10, 92);
            var shown = _selected?.Card ?? _trial;
            if (shown == null || shown == RankedCard.Pending)
                Text(root, _cardTeams ? "2v2" : "1v1", 15, 148, 11, 102, Right, true);
            else
                Text(root, RankedEmblems.Tiers[shown.Tier], 15, 148, 11, 102, Right).color = RankedEmblems.Ink(shown.Tier);
            Text(root, ">", 18, 258, 10, 24, Middle);
            return bar.gameObject;
        }

        private void CollapseBar()
        {
            if (!_barExpanded) return;
            _barExpanded = false;
            PlaceCard();
        }

        // Native menu animation and the canvas scaler can finish after the first card draw.
        private void AlignAfterLayout()
        {
            if (_align != null) StopCoroutine(_align);
            _canvas.GetComponent<CanvasScaler>().matchWidthOrHeight = Screen.width * 9 < Screen.height * 16 ? 0 : 1;
            if (_cardScreen != new Vector2(Screen.width, Screen.height)) LayoutPreview();
            _align = StartCoroutine(SettleCard());
        }

        private void LayoutPreview()
        {
            if (_cardLayer) PlaceCard();
            else LayoutLobbyShortcut();
        }

        private IEnumerator SettleCard()
        {
            yield return null;
            if (_canvas && MenuVisible()) LayoutPreview();
            yield return new WaitForSecondsRealtime(.5f);
            if (_canvas && MenuVisible()) LayoutPreview();
            _align = null;
        }

        private static bool LabelCenter(TMPro.TMP_Text label, out Vector2 center)
        {
            center = default;
            if (!label || !label.isActiveAndEnabled || !label.canvas || label.textBounds.size.x < 1) return false;
            var c = label.canvas.rootCanvas;
            var camera = c.renderMode == RenderMode.ScreenSpaceOverlay ? null : c.worldCamera;
            center = RectTransformUtility.WorldToScreenPoint(camera, label.transform.TransformPoint(label.textBounds.center));
            return center.x > 0 && center.x < Screen.width && center.y > 0 && center.y < Screen.height;
        }

        private Vector2 CardHome(float scale, out float native)
        {
            native = scale;
            var fallback = new Vector2(-435, -318 * (Screen.height / (1080f * scale)));
            if (_customCard.HasValue) return fallback;
            var menu = MenuController.Instance;
            if (!menu || !menu.playMenu) return fallback;
            if (!_training || !_training.isActiveAndEnabled || !_lastPlayRow || !_lastPlayRow.isActiveAndEnabled)
            {
                foreach (var label in menu.playMenu.GetComponentsInChildren<TMPro.TMP_Text>())
                {
                    if (label.text == "Training Ground") _training = label;
                    if (label.text == "BABBDI") _lastPlayRow = label;
                }
            }
            bool first = LabelCenter(_training, out var top);
            bool last = LabelCenter(_lastPlayRow, out var bottom);
            if (!first && !last) return fallback;
            native = (first ? _training : _lastPlayRow).canvas.rootCanvas.scaleFactor;
            // Use the measured bottom row, even when the play panel is far from its 16:9 reference.
            float x = (first ? top.x : bottom.x) + 49 * native;
            float y = last ? bottom.y - 46 * native : top.y - 133 * native;
            if (first) y = Mathf.Min(y, top.y - 133 * native);
            return new Vector2((x - Screen.width * .5f) / scale, (y - Screen.height) / scale);
        }

        private void PlaceCard()
        {
            _cardScreen = new Vector2(Screen.width, Screen.height);
            var bounds = ((RectTransform)_canvas.transform).rect;
            float scale = Mathf.Max(.01f, _canvas.scaleFactor);
            var home = CardHome(scale, out float native);
            _noticeHeight = ModUpdates.NoticeHeight;
            _noticeCount = ModUpdates.NoticeCount;
            float reserved = 0;
            if (!_customCard.HasValue && _noticeHeight > 0)
            {
                // Preserve the existing clearance for single and stacked notifications.
                home.y -= 21 * native / scale;
                reserved = (_noticeHeight + 9 * native) / scale;
            }
            float height = CardHeight(reserved, _noticeCount);
            // A deliberate click must still open the card when notices fill its slot.
            if (height == 0) _barExpanded = true;
            else if (height != BarHeight) _barExpanded = false;
            if (_barExpanded)
            {
                // Expand beside the notices without changing the player's saved drag position.
                home.x += (CardWidth + DefaultCardSize.x) / 2 + 12;
                reserved = 0;
                height = FullHeight;
                _cardLayer.transform.SetAsLastSibling();
            }
            else _cardLayer.transform.SetAsFirstSibling();
            PlaceShortcut(scale);
            if (_shortcutLayer && _shortcutLayer.transform.GetSiblingIndex() != 0)
                _shortcutLayer.transform.SetAsFirstSibling();
            _cardGroup.alpha = height > 0 ? 1 : 0;
            _cardGroup.blocksRaycasts = height > 0;
            if (height == 0) return;
            bool compact = height == BarHeight;
            if (compact && !_bar) _bar = BuildBar();
            if (_bar) _bar.SetActive(compact);
            _header.gameObject.SetActive(!compact);
            if (_compactTier) _compactTier.gameObject.SetActive(height != FullHeight);
            if (_peakLabel) _peakLabel.gameObject.SetActive(height == FullHeight);
            _links.gameObject.SetActive(!compact);
            _detailGroup.alpha = height == FullHeight ? 1 : 0;
            _detailGroup.blocksRaycasts = height == FullHeight;
            _modes.gameObject.SetActive(height >= 148);
            _grip.gameObject.SetActive(height == FullHeight);
            var size = height == FullHeight ? _cardSize : new Vector2(CardWidth, height);
            size = Vector2.Min(size, bounds.size - Vector2.one * 16);
            bool full = height == FullHeight;
            float zoom = full ? Mathf.Min(size.x / CardWidth, size.y / LayoutHeight) : 1;
            zoom = Mathf.Max(.01f, zoom);
            _frame.sizeDelta = _card.sizeDelta = size / zoom;
            _frame.localScale = new Vector3(zoom, zoom, 1);
            float extra = Mathf.Max(0, size.y / zoom - LayoutHeight);
            _header.anchoredPosition = new Vector2(0, -extra * .09f);
            _cardName.fontSizeMax = full ? 17 : 15;
            _cardName.rectTransform.sizeDelta = new Vector2((full ? _frame.sizeDelta.x - 16 : 186) - _nameStart, 26);
            _modes.anchoredPosition = new Vector2(0, full ? -33 - extra * .31f : 0);
            _details.anchoredPosition = new Vector2(0, -42 - extra * .61f);
            _links.anchoredPosition = new Vector2(0, 43 + extra * .12f - size.y / zoom);
            home.x -= size.x / 2;
            home.y -= reserved;
            var p = _customCard ?? home;
            _frame.anchoredPosition = new Vector2(
                Mathf.Clamp(p.x, 8 - bounds.width / 2, bounds.width / 2 - size.x - 8),
                Mathf.Clamp(p.y, size.y - bounds.height + 8, -8));
        }

        private void ResetCard()
        {
            _barExpanded = false;
            _customCard = null;
            _cardSize = DefaultCardSize;
            PlaceCard();
        }

        // Screen edges are in canvas units. Keep the opposite edge pinned during a drag.
        private static float ResizeAxis(float size, float edge, float delta, float room, float basis)
        {
            if (edge == 0) return size;
            float limit = Mathf.Min(basis * 2, room);
            return Mathf.Clamp(size + edge * delta, Mathf.Min(basis * .8f, limit), limit);
        }

        private void ResizeCard(Vector2 delta, int x, int y)
        {
            var bounds = ((RectTransform)_canvas.transform).rect;
            var pos = _frame.anchoredPosition;
            var size = _frame.sizeDelta * _frame.localScale.x;
            delta /= Mathf.Max(.01f, _canvas.scaleFactor);
            float roomX = bounds.width / 2 - 8 + (x < 0 ? pos.x + size.x : -pos.x);
            float roomY = (y > 0 ? size.y - pos.y : bounds.height + pos.y) - 8;
            _cardSize.x = ResizeAxis(size.x, x, delta.x, roomX, CardWidth);
            _cardSize.y = ResizeAxis(size.y, y, delta.y, roomY, LayoutHeight);
            if (x < 0) pos.x += size.x - _cardSize.x;
            if (y > 0) pos.y += _cardSize.y - size.y;
            _customCard = pos;
            PlaceCard();
        }

        private void DragCard(RectTransform card)
        {
            var header = UI.Panel(_header, Color.clear);
            header.raycastTarget = true;
            Across(UI.At(header.rectTransform, 0, 0, CardWidth, 92));
            var drag = header.gameObject.AddComponent<MoveWindow>();
            drag.Click = CollapseBar;
            drag.Move = delta =>
            {
                _customCard = _frame.anchoredPosition + delta / Mathf.Max(.01f, _canvas.scaleFactor);
                PlaceCard();
                _customCard = _frame.anchoredPosition;
            };
            drag.ResetPosition = ResetCard;
            _grip = UI.Fill(UI.Node("Resize", card));
            void Handle(int x, int y)
            {
                var hit = UI.Panel(_grip, Color.clear);
                hit.raycastTarget = true;
                var rt = hit.rectTransform;
                rt.anchorMin = new Vector2(x > 0 ? 1 : 0, y > 0 ? 1 : 0);
                rt.anchorMax = new Vector2(x < 0 ? 0 : 1, y < 0 ? 0 : 1);
                rt.pivot = rt.anchorMin;
                rt.anchoredPosition = Vector2.zero;
                rt.sizeDelta = x == 0 ? new Vector2(0, 7) : y == 0 ? new Vector2(7, 0) : new Vector2(16, 16);
                hit.gameObject.AddComponent<MoveWindow>().Move = delta => ResizeCard(delta, x, y);
                if (x != 1 || y != -1) return;
                UI.At(UI.Panel(rt, UI.Dim).rectTransform, 1, 9, 12, 1.5f).localRotation = Quaternion.Euler(0, 0, 45);
                UI.At(UI.Panel(rt, UI.Dim).rectTransform, 6, 10, 7, 1.5f).localRotation = Quaternion.Euler(0, 0, 45);
            }
            Handle(-1, 0); Handle(1, 0); Handle(0, -1); Handle(0, 1);
            Handle(-1, 1); Handle(1, 1); Handle(-1, -1); Handle(1, -1);
            PlaceCard();
        }

        // The board can go anywhere on the screen except over the Ranked button, so that can always be clicked.
        // Both are placed from the top center of the screen by their top left corner.
        private void MoveBoard(Vector2 delta)
        {
            var screen = ((RectTransform)_canvas.transform).rect;
            var size = _boardWindow.rect;
            var p = _position + delta / Mathf.Max(.01f, _canvas.scaleFactor);
            p.x = Mathf.Clamp(p.x, -screen.width / 2, screen.width / 2 - size.width);
            p.y = Mathf.Clamp(p.y, size.height - screen.height, 0);
            if (_shortcut)
            {
                var plate = _shortcut.rectTransform;
                var corner = plate.anchoredPosition;
                const float gap = 12f;
                float lowest = size.height - screen.height;
                float below = Mathf.Max(corner.y - plate.rect.height * plate.localScale.y - gap, lowest);
                float inside = p.x + size.width - (corner.x - gap);
                if (inside > 0 && p.y > below && p.x < corner.x + plate.rect.width * plate.localScale.x + gap)
                {
                    // Out by the shortest way, or a board dragged in from the left would drop down.
                    if (inside < p.y - below) p.x -= inside;
                    else p.y = below;
                }
            }
            _boardWindow.anchoredPosition = _position = p;
        }

        private void DragBar(RectTransform board)
        {
            _boardWindow = board;
            MoveBoard(Vector2.zero);
            var strip = UI.Panel(board,Color.clear);
            strip.raycastTarget = true;
            UI.At(strip.rectTransform, 0, 0, 876, 70);
            strip.gameObject.AddComponent<MoveWindow>().Move = MoveBoard;
        }

        private void BoardModes(RectTransform board)
        {
            Button button = null;
            button = UI.BtnAt(board, _boardTeams ? "2v2" : "1v1", 16,
                () => ShowPicker((RectTransform)button.transform), 215, 25, 86, 32);
            UI.Center(button);
            TintMode(button, .17f, .52f);
            Text(board, Season, 16, 312, 28, 126, Middle, true);
        }

        private static void TintMode(Button button, float tint, float alpha)
        {
            button.image.color = UI.Tint(tint);
            var colors = button.colors;
            colors.normalColor = new Color(1, 1, 1, alpha);
            UI.SetColors(button, colors);
        }

        private void CardModes(RectTransform card)
        {
            var solo = UI.BtnAt(card, "1v1", 15, () => SelectCardMode(false), 16, 69, 126, 30);
            var duo = UI.BtnAt(card, "2v2", 15, () => SelectCardMode(true), 150, 69, 126, 30);
            Across((RectTransform)solo.transform, 0, .5f);
            Across((RectTransform)duo.transform, .5f, 1);
            TintMode(_cardTeams ? duo : solo, .2f, .63f);
        }

        private void SelectCardMode(bool teams)
        {
            if (_cardTeams == teams) return;
            _cardTeams = teams;
            _selected = null;
            RefreshCard();
        }

        private void SelectBoardMode(bool teams)
        {
            ClosePicker();
            if (_boardTeams == teams || !_board) return;
            _boardTeams = teams;
            _standings = null;
            _tier = 0;
            _scroll = 1;
            if (_selected != null) { _selected = null; RefreshCard(); }
            _board.SetActive(false);
            UnityEngine.Object.Destroy(_board);
            _board = null;
            _loadingBoard = false;
            ToggleBoard();
        }

        private void ShowPicker(RectTransform button)
        {
            var list = Picker(button, 104, 82);
            UI.BtnAt(list, "1v1", 16, () => SelectBoardMode(false), 5, 5, 94, 34, !_boardTeams);
            UI.BtnAt(list, "2v2", 16, () => SelectBoardMode(true), 5, 41, 94, 34, _boardTeams);
        }

        private RectTransform Picker(RectTransform button, float width, float height)
        {
            ClosePicker();
            var scrim = UI.Panel(_canvas.transform, Color.clear);
            UI.Fill(scrim.rectTransform);
            scrim.raycastTarget = true;
            _picker = scrim.gameObject;
            var dismiss = _picker.AddComponent<Button>();
            dismiss.transition = Selectable.Transition.None;
            dismiss.onClick.AddListener(ClosePicker);

            // A second blurred window would sample the leaderboard underneath it.
            var panel = UI.Panel(scrim.transform, new Color(.105f, .125f, .085f, 1), UI.RoundSmall);
            panel.raycastTarget = true;
            var anchor = scrim.rectTransform.InverseTransformPoint(button.TransformPoint(
                new Vector3(button.rect.xMin, button.rect.yMin, 0)));
            var rect = scrim.rectTransform.rect;
            var list = UI.At(panel.rectTransform, Mathf.Clamp(anchor.x - rect.xMin, 0, rect.width - width),
                Mathf.Clamp(rect.yMax - anchor.y + 3, 0, rect.height - height), width, height);
            UI.Edge(panel, UI.Tint(.46f));
            return list;
        }

        private void CancelCardOpen()
        {
            if (!_openRequested) return;
            _openRequested = false;
            if (_cardHint) _cardHint.text = LoadHint;
        }

        // Read the completed profile directly. The canvas still holds the previous frame's card.
        private void FinishCardOpen()
        {
            CancelCardOpen();
            if (_steam == 0 || LobbyState.Me != _steam || RankedClient.OfferUntil > 0 ||
                RankedClient.Reserved || RankedClient.Returning || _selected != null) return;
            var profile = RankedClient.TrialCard(_steam);
            if (profile == null)
            {
                Popup.Say("My card", "Could not load your profile. Check Steam and click My card to retry.");
                return;
            }
            Application.OpenURL(CardUrl(false, _home?.Self));
        }

        // The link has the public id from the leaderboard, never a Steam ID or a sign-in.
        private void PersonalLink(RectTransform parent)
        {
            void OpenCard()
            {
                if (_openRequested || RankedClient.OfferUntil > 0 || RankedClient.Reserved ||
                    RankedClient.Returning || LobbyState.Me != _steam) return;
                if (_cardTeams || _selected != null)
                {
                    Application.OpenURL(CardUrl(_cardTeams, _selected ?? _duoHome?.Self));
                    return;
                }
                if (RankedClient.TrialCard(_steam) != null) { FinishCardOpen(); return; }
                _openRequested = true;
                if (_cardHint) _cardHint.text = "Loading profile...";
                RankedClient.RequestCard(_steam);
            }
            var link = UI.BtnAt(parent, null, 1, OpenCard, 16, 0, 126, 34);
            Across((RectTransform)link.transform, 0, .5f);
            ExternalLabel(link, _selected == null ? "My card" : "Profile", 15, 126);
        }

        private static void ExternalLabel(Button link, string title, int size, float width)
        {
            var rt = UI.At(UI.Node("External", link.transform), 0, 0, width, 34);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(.5f, .5f);
            rt.anchoredPosition = Vector2.zero;
            var label = Text(rt, title, size, 0, 4.5f, width - 22);
            label.color = Color.white;
            float textWidth = Mathf.Min(width - 22, Mathf.Ceil(label.preferredWidth));
            float left = (width - 22 - textWidth) / 2;
            UI.At(label.rectTransform, left, 4.5f, textWidth, 25);
            float iconX = left + textWidth + 8;
            void Line(float x,float y,float w,float h,float angle=0)
            {
                var s=UI.At(UI.Panel(rt,label.color).rectTransform,iconX+x,y+6,w,h);
                s.localRotation=Quaternion.Euler(0,0,angle);
            }
            Line(0,7,1.5f,10); Line(0,16,11,1.5f); Line(10,12,1.5f,5);
            Line(0,7,5,1.5f); Line(7,4,7,1.5f); Line(13,4,1.5f,7); Line(4,13,12,1.5f,45);
        }
    }
}
