// Straftat Tournaments - a STRAFTAT mod (BepInEx 5). Dorsth was here.

using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StraftatTournaments
{
    internal static class Ranked
    {
        internal static void AddButton(SteamLobby __instance)
        {
            if (__instance.LobbiesBrowser == null) return;
            var browser = __instance.LobbiesBrowser.transform;
            if (browser.Find("DT_Ranked") != null) return;

            var teams = browser.Find("TeamsTab")?.GetComponent<Button>();
            var refresh = browser.Find("RefreshLobbies") as RectTransform;
            if (teams == null || refresh == null) return;

            Button button = null;
            RectTransform frame = null;
            try
            {
                button = UnityEngine.Object.Instantiate(teams, browser);
                button.name = "DT_Ranked";
                // The Teams filter is a persistent Unity listener. RemoveAllListeners would leave it in place.
                button.onClick = new Button.ButtonClickedEvent();
                button.onClick.AddListener(() => Toggle(browser));
                button.navigation = new Navigation { mode = Navigation.Mode.None };
                button.GetComponentInChildren<TextMeshProUGUI>(true).text = "Ranked";

                var rect = (RectTransform)button.transform;
                rect.anchorMin = refresh.anchorMin;
                rect.anchorMax = refresh.anchorMax;
                float offset = (refresh.rect.width + rect.rect.width) * 0.5f + 12f;
                rect.anchoredPosition = refresh.anchoredPosition + Vector2.right * offset;

                var artwork = browser.Find("LobbiesListDisplayTexture")?.GetComponent<RawImage>();
                if (artwork != null && artwork.texture != null)
                {
                    frame = UI.Node("DT_RankedFrame", browser);
                    SetupFrame(button, frame, artwork.texture);
                }

                var colors = button.colors;
                colors.selectedColor = colors.normalColor;
                UI.SetColors(button, colors);
            }
            catch (Exception e)
            {
                if (button != null) UnityEngine.Object.Destroy(button.gameObject);
                if (frame != null) UnityEngine.Object.Destroy(frame.gameObject);
                TournamentPlugin.WarnOnce("Ranked.AddButton", e);
            }
        }

        private static void Toggle(Transform browser)
        {
            var panel = browser.GetComponentInChildren<QueuePanel>(true);
            if (panel != null)
            {
                panel.gameObject.SetActive(!panel.gameObject.activeSelf);
                return;
            }

            // A sibling of the scrolling content survives lobby refreshes without changing the list.
            var list = LobbiesListManager.Instance;
            var content = list != null ? list.lobbyListContent : null;
            var parent = content != null && content.transform.IsChildOf(browser) ? content.transform.parent : browser;
            UI.Prepare();
            var window = UI.Panel(parent, UI.Bg, UI.Round);
            window.name = "DT_RankedPanel";
            window.raycastTarget = true;
            window.rectTransform.sizeDelta = new Vector2(540f, 240f);
            UI.Edge(window, UI.Tint(0.45f), false);
            window.gameObject.AddComponent<QueuePanel>();
        }

        private sealed class QueuePanel : MonoBehaviour
        {
            private TextMeshProUGUI _state, _connection, _action;
            private Button _button;

            private void Awake()
            {
                UI.At(UI.Label(transform, "Ranked 1v1", 32f, UI.Txt).rectTransform, 26, 18, 260, 44);
                UI.At(UI.Label(transform, "Unranked", 22f, UI.Dim, TextAlignmentOptions.MidlineRight).rectTransform, 284, 18, 176, 44);
                UI.BtnAt(transform, "x", 24f, () => gameObject.SetActive(false), 478, 18, 44, 44);
                _state = UI.Label(transform, "", 21f, UI.Txt);
                UI.At(_state.rectTransform, 26, 68, 488, 54);
                _connection = UI.Label(transform, "", 17f, UI.Dim);
                UI.At(_connection.rectTransform, 26, 122, 488, 30);
                _button = UI.BtnAt(transform, "Find Match", 24f, Click, 26, 166, 488, 48, true);
                _action = _button.GetComponentInChildren<TextMeshProUGUI>();
            }

            private void OnEnable()
            {
                Refresh();
#if RANKED_DEV
                InvokeRepeating(nameof(Refresh), 1f, 1f);
#endif
            }

            private void OnDisable() => CancelInvoke();

            private void Click()
            {
#if RANKED_DEV
                if (RankedClient.Active) RankedClient.Cancel();
                else RankedClient.Find();
                Refresh();
#endif
            }

            private void Refresh()
            {
#if RANKED_DEV
                string blocked = RankedLobby.Blocked();
                if (blocked != null) RankedClient.Cancel();
                _state.text = blocked ?? RankedClient.Status;
                _connection.text = RankedClient.Connection;
                _action.text = RankedClient.Reserved ? "Reserved" : RankedClient.Active ? "Cancel" : "Find Match";
                _button.interactable = !RankedClient.Reserved && !RankedClient.Cancelling && (RankedClient.Active || blocked == null);
#else
                _state.text = "Ranked matchmaking is not available yet.";
                _connection.text = "Not connected";
                _button.interactable = false;
#endif
            }
        }

#if RANKED_DEV
        // The browser can be closed while searching. The offer belongs to the search instead.
        internal sealed class Offer : MonoBehaviour
        {
            private double _duration;
            private Button _button;
            private TextMeshProUGUI _line;
            private RectTransform _bar;

            internal static Offer Show(Action accept)
            {
                UI.Prepare();
                UI.EnsureEventSystem();
                var canvas = UI.MakeCanvas("DT_RankedOffer", 1151);
                var offer = canvas.gameObject.AddComponent<Offer>();
                offer._duration = Math.Max(0.1, RankedClient.OfferUntil - RankedClient.Now);
                var window = UI.Window(canvas.transform);
                var root = window.rectTransform;
                root.anchorMin = root.anchorMax = root.pivot = new Vector2(0.5f, 1f);
                root.anchoredPosition = new Vector2(0, -40);
                root.sizeDelta = new Vector2(520, 112);
                UI.At(UI.Label(root, "Match Found", 26, UI.Txt).rectTransform, 20, 12, 300, 36);
                offer._line = UI.Label(root, "", 18, UI.Dim);
                UI.At(offer._line.rectTransform, 20, 48, 308, 30);
                offer._button = UI.BtnAt(root, "Accept", 22, () =>
                {
                    if (offer == null || !offer.isActiveAndEnabled || !offer._button.interactable ||
                        RankedClient.Cancelling || RankedClient.OfferUntil <= RankedClient.Now) return;
                    accept();
                    offer.Refresh(false);
                }, 340, 20, 160, 52, true);
                UI.At(UI.Panel(root, UI.Tint(0.2f)).rectTransform, 20, 88, 480, 6);
                offer._bar = UI.Panel(root, UI.Txt).rectTransform;
                UI.Seal(window);
                offer.InvokeRepeating(nameof(Tick), 0.1f, 0.1f);
                return offer;
            }

            internal void Refresh(bool canAccept)
            {
                _button.interactable = canAccept;
                Tick();
            }

            private void Tick()
            {
                double left = Math.Max(0, RankedClient.OfferUntil - RankedClient.Now);
                int seconds = (int)Math.Ceiling(left);
                if (seconds == 0 || RankedClient.Cancelling) _button.interactable = false;
                _line.text = seconds == 0 ? "Checking match status..." :
                    _button.interactable ? $"Accept within {seconds}s" : $"{RankedClient.Status}  {seconds}s";
                UI.At(_bar, 20, 88, 480f * (float)(left / _duration), 6);
            }
        }
#endif

        private static void SetupFrame(Button button, RectTransform frame, Texture artwork)
        {
            // The frame stays still while the button grows on hover.
            var rect = (RectTransform)button.transform;
            frame.SetSiblingIndex(rect.GetSiblingIndex());
            frame.anchorMin = rect.anchorMin;
            frame.anchorMax = rect.anchorMax;
            frame.anchoredPosition = rect.anchoredPosition + Vector2.down * 1.5f;
            frame.sizeDelta = new Vector2(152f, 54f);

            var image = frame.gameObject.AddComponent<RawImage>();
            image.raycastTarget = false;
            image.texture = artwork;
            // The Teams frame starts at (904, 741) from the bottom left of the 1920 x 1080 browser artwork.
            image.uvRect = new Rect(904f / 1920f, 741f / 1080f, frame.sizeDelta.x / 1920f, frame.sizeDelta.y / 1080f);

            // Keep the native hit area, but tint only the fixed opening inside the metal frame.
            var highlight = UI.Panel(frame, Color.white, UI.Round);
            UI.At(highlight.rectTransform, 8f, 7f, 136f, 40f);
            button.targetGraphic.color = Color.clear;
            button.targetGraphic = highlight;
        }
    }
}
