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
                button.onClick.AddListener(button.gameObject.AddComponent<QueuePanel>().Toggle);
                button.navigation = new Navigation { mode = Navigation.Mode.None };
                // Use the All tab's baseline. Refresh has a different anchor.
                var label = button.GetComponentInChildren<TextMeshProUGUI>(true);
                label.text = "Ranked";
                label.rectTransform.anchoredPosition = Vector2.zero;
                label.color = teams.GetComponentInChildren<TextMeshProUGUI>(true).color;

                var rect = (RectTransform)button.transform;
                rect.anchorMin = refresh.anchorMin;
                rect.anchorMax = refresh.anchorMax;
                rect.sizeDelta = new Vector2(128f, 41.3f);
                rect.anchoredPosition = refresh.anchoredPosition + new Vector2(104f, -1.1f);

                var artwork = browser.Find("LobbiesListDisplayTexture")?.GetComponent<RawImage>();
                if (artwork != null && artwork.texture != null)
                {
                    frame = UI.Node("DT_RankedFrame", browser);
                    SetupFrame(button, frame, artwork);
                }

                var colors = button.colors;
                colors.selectedColor = colors.normalColor;
                UI.SetColors(button, colors);
                // Keep the stock filters and their click targets. Only the fixed, inset
                // graphics take the hover tint, independent of button-scale animations.
                FitFilter(browser, "TeamsTab", 136f, 3f);
                FitFilter(browser, "FreeForAllTabg", 155f, 2.5f);
                FitFilter(browser, "1v1", 46f, 0f);
                FitFilter(browser, "All", 46f, 0f);
                var preview = __instance.GetComponent<RankedPreview>() ?? __instance.gameObject.AddComponent<RankedPreview>();
                preview.BindBrowserLabel(label);
            }
            catch (Exception e)
            {
                if (button != null) UnityEngine.Object.Destroy(button.gameObject);
                if (frame != null) UnityEngine.Object.Destroy(frame.gameObject);
                TournamentPlugin.WarnOnce("Ranked.AddButton", e);
            }
        }

        private static void FitFilter(Transform browser, string name, float width, float x)
        {
            var tab = browser.Find(name)?.GetComponent<Button>();
            if (tab == null || tab.targetGraphic == null) return;
            var rect = (RectTransform)tab.transform;
            var label = tab.GetComponentInChildren<TextMeshProUGUI>(true);
            if (label != null)
                label.rectTransform.anchoredPosition = new Vector2(x, 29.4f - rect.anchoredPosition.y);
            var tint = UI.Panel(browser, Color.white, UI.Round);
            var area = tint.rectTransform;
            area.name = "DT_Hover_" + name;
            area.SetSiblingIndex(rect.GetSiblingIndex());
            area.anchorMin = rect.anchorMin;
            area.anchorMax = rect.anchorMax;
            area.anchoredPosition = new Vector2(rect.anchoredPosition.x + x, 29.4f);
            area.sizeDelta = new Vector2(width, 39f);
            tint.raycastTarget = false;
            tab.targetGraphic.color = Color.clear;
            tab.targetGraphic = tint;
            UI.SetColors(tab, tab.colors);
        }

        private const float QueueHeight = 112f;
        private static int _topPanels;
        internal static float NoticeOffset => _topPanels > 0 ? QueueHeight + 12f : 0f;

        // Reserve space for notices until the last top panel closes.
        internal abstract class TopPanel : MonoBehaviour
        {
            protected virtual void OnEnable()
            {
                if (++_topPanels == 1) Popup.Position();
            }

            protected virtual void OnDisable()
            {
                if (--_topPanels == 0) Popup.Position();
            }
        }

        // Follow the canvas itself. The browser can close while a search stays visible.
        private sealed class QueueClock : TopPanel
        {
            internal QueuePanel Owner;
            protected override void OnEnable()
            {
                base.OnEnable();
                InvokeRepeating(nameof(Tick), 1f, 1f);
            }
            protected override void OnDisable()
            {
                CancelInvoke();
                base.OnDisable();
            }
            private void Tick()
            {
                // The canvas survives scene loads. Its tab can disappear without ever being enabled.
                if (Owner != null) Owner.Refresh();
                else Destroy(gameObject);
            }
        }
        private sealed class QueuePanel : MonoBehaviour
        {
            private Canvas _canvas;
            private RectTransform _root;
            private TextMeshProUGUI _state, _connection, _action;
            private Button _button;
            private RectTransform _chooser, _search, _modes, _rejoin;
            private Button _solo;
            private CanvasGroup _pulse;
            private TextMeshProUGUI _recoverTitle;
            private TextMeshProUGUI _recoverLabel;
            private bool _recoverDuo;
            private TextMeshProUGUI _queueWait;
            private Button _hostPreference;
            private bool _lobbyView;
            private ulong _countsOwner;
            private int _readVersion;
            private string _lastBlock;
            private bool _countingSearch;
            private string _waitingCount;
            private TextMeshProUGUI _soloCount, _duoCount;
            private double _nextCounts;
            private int _shownSeconds = -1;
            private Button _duo;
            private TextMeshProUGUI _modeTitle;
            private bool _choosing;
            private bool _fromHome;
            private bool HomeVisible => _fromHome &&
                (RankedClient.Returning || RankedClient.Handoff.WaitingForPeer || RankedPreview.MenuVisible(includeLobby: _lobbyView));

            internal void ToggleHome()
            {
                if (!RankedPreview.MenuVisible(includeLobby: true) || SteamLobby.Instance.findingQuickMatchLobby)
                {
                    RankedClient.Handoff.Trace("menu: shortcut ignored during menu transition or Quick Match");
                    return;
                }
                _fromHome = true;
                Toggle();
            }

            // A saved match may be discovered before the Play menu is ready.
            // Only wait while this account has an outstanding recovery.
            internal static System.Collections.IEnumerator PromptReconnect()
            {
                var pause = new WaitForSecondsRealtime(.5f);
                // Let an in-flight search release its panel before showing the recovery.
                yield return pause;
                while (RankedClient.Handoff.DuoRecoveryLeft > 0 || RankedClient.Handoff.SecondsLeft > 0)
                {
                    if (RankedClient.Active || RankedClient.Returning || RankedClient.Reserved ||
                        !RankedClient.Handoff.RoomClosed) yield break;
                    if (RankedPreview.MenuVisible() && RankedClient.ReadyPause == null && RankedLobby.Blocked() == null)
                    {
                        var browser = SteamLobby.Instance.LobbiesBrowser;
                        var panel = browser ? browser.GetComponentInChildren<QueuePanel>(true) : null;
                        if (panel)
                        {
                            panel._fromHome = !browser.activeInHierarchy;
                            panel._choosing = true;
                            panel.Show();
                            yield break;
                        }
                    }
                    yield return pause;
                }
            }

            private void Reconnect()
            {
                if (!Visible || !_choosing || !_rejoin.gameObject.activeInHierarchy || !Application.isFocused ||
                    RankedClient.Active || RankedClient.Returning || RankedClient.Reserved || RankedClient.Cancelling ||
                    !RankedClient.Handoff.RoomClosed || RankedClient.ReadyPause != null || RankedLobby.Blocked() != null ||
                    (_recoverDuo ? RankedClient.Handoff.DuoRecoveryLeft : RankedClient.Handoff.SecondsLeft) == 0)
                {
                    Refresh();
                    return;
                }
                if (_recoverDuo)
                {
                    RankedClient.Handoff.ReturnToDuo();
                    Hide();
                    return;
                }
                RankedClient.Handoff.Recover();
                Refresh();
            }

            private System.Collections.IEnumerator PulseReconnect()
            {
                // Two soft pulses, then stay solid. The button never disappears.
                float start = Time.unscaledTime;
                while (_pulse && _pulse.gameObject.activeInHierarchy && Time.unscaledTime - start < 3f)
                {
                    _pulse.alpha = 1f - .22f * Mathf.PingPong((Time.unscaledTime - start) / .75f, 1f);
                    yield return null;
                }
                if (_pulse) _pulse.alpha = 1f;
            }

            private void Build()
            {
                UI.Prepare();
                _canvas = UI.MakeCanvas("DT_RankedPanel", 1149);
                var window = UI.Window(_canvas.transform);
                _root = window.rectTransform;
                _root.anchorMin = _root.anchorMax = _root.pivot = new Vector2(0.5f, 1f);
                _root.anchoredPosition = new Vector2(0, -Popup.Top);
                _root.sizeDelta = new Vector2(600, QueueHeight);
                _search = UI.Fill(UI.Node("Search", _root));
                _modeTitle = UI.Label(_search, "", 24, UI.Txt, wrap: false);
                UI.At(_modeTitle.rectTransform, 20, 8, 222, 32);
                _state = UI.Label(_search, "", 18, UI.Txt);
                UI.At(_state.rectTransform, 20, 39, 384, 44);
                _connection = UI.Label(_search, "", 15, UI.Dim);
                UI.At(_connection.rectTransform, 20, 82, 384, 22);
                _button = UI.BtnAt(_search, "Cancel", 20, Click, 420, 34, 160, 44, true);

                _chooser = UI.Fill(UI.Node("Choose mode", _root));
                _modes = UI.Fill(UI.Node("Modes", _chooser));
                var title = UI.Label(_modes, "RANKED", 30, UI.Txt, TextAlignmentOptions.Center, false);
                UI.At(title.rectTransform, 8, 14, 184, 55);
                var host = TournamentPlugin.CanHostRanked;
                string HostLabel() => host.Value ? "Hosting on (preference)" : "Hosting off (preference)";
                var toggle = UI.BtnAt(_modes, HostLabel(), 13, null, 8, 77, 184, 25);
                _hostPreference = toggle;
                toggle.GetComponentInChildren<TextMeshProUGUI>().margin = Vector4.zero;
                toggle.onClick.AddListener(() =>
                {
                    host.Value = !host.Value;
                    toggle.GetComponentInChildren<TextMeshProUGUI>().text = HostLabel();
                });
                _solo = UI.BtnAt(_modes, "1v1", 24, () => Choose(RankedClient.Handoff.TestMode.Standard), 200, 14, 120, 55, true);
                _duo = UI.BtnAt(_modes, "2v2", 24, () => Choose(RankedClient.Handoff.TestMode.Duo), 332, 14, 120, 55, true);
                _soloCount = UI.Label(_modes, "", 15, UI.Dim, TextAlignmentOptions.Center, false);
                _duoCount = UI.Label(_modes, "", 15, UI.Dim, TextAlignmentOptions.Center, false);
                UI.At(_soloCount.rectTransform, 200, 77, 120, 25);
                UI.At(_duoCount.rectTransform, 332, 77, 120, 25);
                _queueWait = UI.Label(_modes, "", 14, UI.Dim, TextAlignmentOptions.Center);
                UI.At(_queueWait.rectTransform, 9, 60, 182, 45);
                _queueWait.gameObject.SetActive(false);
                _rejoin = UI.Fill(UI.Node("Reconnect", _chooser));
                _recoverTitle = UI.Label(_rejoin, "", 24, UI.Txt, wrap: false);
                UI.At(_recoverTitle.rectTransform, 20, 21, 216, 34);
                _recoverLabel = UI.Label(_rejoin, "", 16, UI.Dim, wrap: false);
                UI.At(_recoverLabel.rectTransform, 20, 55, 216, 26);
                var reconnect = UI.BtnAt(_rejoin, "Reconnect now", 20, Reconnect, 246, 30, 206, 47, true);
                _pulse = reconnect.gameObject.AddComponent<CanvasGroup>();
                _rejoin.gameObject.SetActive(false);
                _chooser.gameObject.SetActive(false);
                _action = _button.GetComponentInChildren<TextMeshProUGUI>();
                UI.Seal(window);
                _canvas.gameObject.AddComponent<QueueClock>().Owner = this;
            }

            internal void Toggle()
            {
                bool occupied = InLobby();
                if (occupied && (RankedClient.Active || RankedClient.Returning || RankedClient.Reserved ||
                    !RankedPreview.MenuVisible(includeLobby: true))) return;
                if (Visible && !RankedClient.Active && !RankedClient.Returning)
                {
                    RankedClient.Handoff.Trace("menu: selector toggled closed");
                    Hide();
                    return;
                }
                RankedClient.Handoff.Trace(_fromHome ? "menu: home click" : "menu: browser click");
                _lobbyView = occupied;
                _choosing = !RankedClient.Active && !RankedClient.Returning && !RankedClient.Reserved;
                if (!occupied) RankedClient.Handoff.CheckRelaunch();
                _shownSeconds = -1;
                Show();
            }

            internal void Show()
            {
                UI.EnsureEventSystem();
                if (_canvas == null) Build();
                if (!_canvas.gameObject.activeSelf) _canvas.gameObject.SetActive(true);
                Refresh();
            }

            private bool KeepSearchOpen()
            {
                if (HomeVisible) return true;
                if (!RankedClient.Active) return false;
                var lobby = SteamLobby.Instance;
                var menu = MenuController.Instance;
                return lobby != null && !lobby.inSteamLobby && lobby.CurrentLobbyID == 0 &&
                    lobby.LobbiesBrowser != null && transform.IsChildOf(lobby.LobbiesBrowser.transform) &&
                    menu != null && menu.playMenu != null && menu.playMenu.activeInHierarchy &&
                    PauseManager.Instance != null && PauseManager.Instance.inMainMenu;
            }

            internal void Dismiss() => Hide();
            internal bool Visible => (isActiveAndEnabled || HomeVisible) && _canvas != null && _canvas.gameObject.activeInHierarchy;

            private void Hide()
            {
                _choosing = false;
                _fromHome = false;
                _lobbyView = false;
                _lastBlock = null;
                if (RankedClient.Returning && _canvas != null && _canvas.gameObject.activeSelf) RankedClient.Cancel();
                if (_canvas != null) _canvas.gameObject.SetActive(false);
            }

            private void OnDisable()
            {
                if (KeepSearchOpen()) return;
                Hide();
            }
            private void OnDestroy() { if (_canvas != null) Destroy(_canvas.gameObject); }

            private void RefreshCounts(bool searching = false)
            {
                ulong owner = LobbyState.Me;
                if (_countsOwner != owner || _countingSearch != searching)
                {
                    _countingSearch = searching;
                    _waitingCount = null;
                    _countsOwner = owner;
                    _nextCounts = 0;
                    _readVersion++;
                    _soloCount.text = _duoCount.text = "";
                }
                if (owner == 0 || !Application.isFocused)
                {
                    if (owner == 0) _soloCount.text = _duoCount.text = "Offline";
                    return;
                }
                if (RankedClient.Now < _nextCounts) return;
                if (RankedClient.CardLoading && !RankedClient.CanReadQueues)
                {
                    _soloCount.text = _duoCount.text = "Loading...";
                    return;
                }
                _nextCounts = RankedClient.Now + 15;
                int version = ++_readVersion;
                if (string.IsNullOrEmpty(_soloCount.text)) _soloCount.text = _duoCount.text = "Loading...";
                bool Current() => this && _soloCount && _duoCount && version == _readVersion && owner == LobbyState.Me;
                // A browser-originated search stays on the independent top canvas after the browser closes.
                bool Viewing() => Current() && _canvas && _canvas.gameObject.activeInHierarchy && Application.isFocused &&
                    (searching ? RankedClient.WaitingInQueue && _search.gameObject.activeInHierarchy : _modes.gameObject.activeInHierarchy);
                bool duo = RankedClient.Handoff.SearchingDuos;
                TournamentPlugin.I.StartCoroutine(RankedClient.QueueCounts(owner, searching, Viewing, (solo, teams) =>
                {
                    if (!Current()) return;
                    if (searching)
                    {
                        if (!RankedClient.WaitingInQueue) return;
                        int total = duo ? teams : solo;
                        // These are waiting totals, not assigned seats. An offer can remove us mid-read.
                        int size = duo ? 4 : 2;
                        _waitingCount = total <= 0 ? null : total > size
                            ? $"Matchmaking... ({total} in queue)" : $"Matchmaking... ({total}/{size})";
                        if (Viewing()) _state.text = _waitingCount ?? "Matchmaking...";
                        return;
                    }
                    _soloCount.text = solo < 0 ? "Unavailable" : $"{solo} in queue";
                    _duoCount.text = teams < 0 ? "Unavailable" : $"{teams} in queue";
                }));
            }

            private void Choose(RankedClient.Handoff.TestMode mode)
            {
                if (!Visible || !_choosing || !_modes.gameObject.activeInHierarchy || _lobbyView ||
                    !_solo.interactable || InLobby() || RankedClient.Handoff.QueueWait > 0 ||
                    RankedClient.Active || RankedClient.Returning || RankedClient.Reserved) return;
                RankedClient.Find(mode: mode);
                if (RankedClient.Active) { _choosing = false; Popup.Hide(); }
                Refresh();
            }
            private void Click()
            {
                // Close must stay a close even if the transport stopped since the last UI tick.
                if (_choosing) { Hide(); return; }
                if (RankedClient.Handoff.WaitingForPeer) RankedClient.Handoff.CancelRecovery();
                else if (RankedClient.Returning || RankedClient.Active) RankedClient.Cancel();
                Hide();
            }

            internal void Refresh()
            {
                if (_canvas == null || !_canvas.gameObject.activeSelf) return;
                if (!isActiveAndEnabled && !KeepSearchOpen()) { Hide(); return; }
                if (RankedClient.OfferUntil > 0 || SteamLobby.Instance == null ||
                    !RankedClient.Returning && (InLobby() != _lobbyView ||
                        _lobbyView && !RankedPreview.MenuVisible(includeLobby: true)))
                {
                    Hide();
                    return;
                }
                bool reserved = RankedClient.Reserved && !RankedClient.Returning;
                string blocked = reserved || RankedClient.Returning ? null : RankedClient.ReadyPause ?? RankedLobby.Blocked();
                if (blocked != null && !_lobbyView) RankedClient.Cancel();
                if (reserved || RankedClient.Returning || RankedClient.Active) _choosing = false;
                if (_chooser.gameObject.activeSelf != _choosing)
                {
                    _chooser.gameObject.SetActive(_choosing);
                    _search.gameObject.SetActive(!_choosing);
                    _root.anchoredPosition = new Vector2(0, _choosing ? -6 : -Popup.Top);
                    _root.sizeDelta = _choosing ? new Vector2(472, 107) : new Vector2(600, QueueHeight);
                }
                if (_choosing)
                {
                    int duo = RankedClient.Handoff.DuoRecoveryLeft;
                    int left = _lobbyView ? 0 : duo > 0 ? duo : RankedClient.Handoff.SecondsLeft;
                    if (left == 0 && _shownSeconds > 0) { Hide(); return; }
                    if (left != _shownSeconds || _recoverDuo != (duo > 0))
                    {
                        _recoverDuo = duo > 0;
                        _modes.gameObject.SetActive(left == 0);
                        _rejoin.gameObject.SetActive(left > 0);
                        if (left > 0)
                        {
                            _recoverTitle.text = _recoverDuo ? "Ranked 2v2" : "Ranked 1v1";
                            _recoverLabel.text = !_recoverDuo && RankedClient.Handoff.NeedsPeerClock
                                ? "Match interrupted" : $"{left}s left to rejoin";
                            if (_shownSeconds <= 0) TournamentPlugin.I.StartCoroutine(PulseReconnect());
                        }
                        _shownSeconds = left;
                    }
                    if (left > 0) return;
                    int wait = RankedClient.Handoff.QueueWait;
                    string reason = _lobbyView ? "Return to main menu to queue" :
                        blocked == "Waiting for multiplayer to disconnect." ? "Disconnecting from lobby" :
                        blocked ?? (wait > 0 ? $"Wait {wait}s" : RankedClient.Cancelling ? "Cancelling..." : "");
                    bool enabled = reason.Length == 0;
                    _duo.interactable = _solo.interactable = enabled;
                    _hostPreference.gameObject.SetActive(enabled);
                    _queueWait.gameObject.SetActive(!enabled);
                    if (_lastBlock != reason)
                    {
                        if (_lastBlock == null || enabled || _lastBlock.Length == 0)
                            RankedClient.Handoff.Trace(enabled ? "menu: selector ready" : "menu: read-only, " + reason);
                        _queueWait.text = _lastBlock = reason;
                    }
                    RefreshCounts();
                    return;
                }
                if (blocked != null && _state.text != blocked) RankedClient.Handoff.Trace("menu: " + blocked);
                _modeTitle.text = RankedClient.Handoff.SearchingDuos ? "Ranked 2v2" : "Ranked 1v1";
                if (RankedClient.WaitingInQueue && blocked == null)
                {
                    RefreshCounts(searching: true);
                    _state.text = _waitingCount ?? "Matchmaking...";
                    _connection.text = RankedClient.Status;
                }
                else
                {
                    if (_countingSearch) { _countingSearch = false; _nextCounts = 0; _readVersion++; }
                    _state.text = blocked ?? RankedClient.Status;
                    _connection.text = RankedClient.Connection;
                }
                _action.text = RankedClient.Returning || RankedClient.Active || RankedClient.Handoff.WaitingForPeer ? "Cancel" : "Close";
                _button.interactable = !RankedClient.Cancelling;
            }
        }

        internal static void PromptReconnect() => TournamentPlugin.I.StartCoroutine(QueuePanel.PromptReconnect());

        private static bool InLobby()
        {
            var lobby = SteamLobby.Instance;
            return lobby && (lobby.inSteamLobby || lobby.CurrentLobbyID != 0);
        }

        // The Home button outlives the browser tab during some menu rebuilds.
        // Look up the current browser on demand. Never reuse a previous lobby's panel.
        internal static void ToggleHome()
        {
            var lobby = SteamLobby.Instance;
            var browser = lobby ? lobby.LobbiesBrowser : null;
            if (!browser || browser.activeInHierarchy)
            {
                RankedClient.Handoff.Trace("menu: shortcut unavailable during browser transition");
                return;
            }
            var panel = browser.GetComponentInChildren<QueuePanel>(true);
            if (!panel)
            {
                var tab = browser.transform.Find("DT_Ranked");
                var button = tab ? tab.GetComponent<Button>() : null;
                panel = (button ? button.gameObject : browser).AddComponent<QueuePanel>();
                if (button)
                {
                    button.onClick = new Button.ButtonClickedEvent();
                    button.onClick.AddListener(panel.Toggle);
                }
                RankedClient.Handoff.Trace("menu: restored missing queue panel");
            }
            panel.ToggleHome();
        }

        internal static bool OpenPanel(SteamLobby lobby)
        {
            var browser = lobby.LobbiesBrowser;
            var menu = MenuController.Instance;
            if (browser == null || menu == null || menu.playMenu == null) return false;
            if (!menu.playMenu.activeSelf)
            {
                if (menu.startMenu == null || !menu.startMenu.activeInHierarchy) return false;
                menu.OpenGame();
            }
            if (!menu.playMenu.activeInHierarchy) return false;
            var panel = browser.GetComponentInChildren<QueuePanel>(true);
            if (panel == null) return false;
            browser.SetActive(true);
            if (!panel.isActiveAndEnabled) return false;
            if (!panel.Visible) panel.Show();
            return panel.Visible;
        }

        internal static bool PanelOpen(SteamLobby lobby) =>
            lobby != null && lobby == SteamLobby.Instance && lobby.LobbiesBrowser != null &&
            lobby.LobbiesBrowser.activeInHierarchy && MenuController.Instance != null &&
            MenuController.Instance.playMenu != null && MenuController.Instance.playMenu.activeInHierarchy &&
            lobby.LobbiesBrowser.GetComponentInChildren<QueuePanel>()?.Visible == true;

        internal static void ClosePanel(SteamLobby lobby)
        {
            if (lobby != null && lobby.LobbiesBrowser != null)
                lobby.LobbiesBrowser.GetComponentInChildren<QueuePanel>(true)?.Dismiss();
        }

        internal static void RefreshPanel()
        {
            var lobby = SteamLobby.Instance;
            if (lobby != null && lobby.LobbiesBrowser != null)
                lobby.LobbiesBrowser.GetComponentInChildren<QueuePanel>(true)?.Refresh();
        }

        // Only pending offers have a tally. Older Workers send just the local player's vote.
        internal static (string tally, string waiting) OfferLabels(bool duo, bool accepted, int count)
        {
            int size = duo ? 4 : 2;
            if (count < (accepted ? 1 : 0) || count >= size)
                return ("", duo ? "Waiting for players..." : "Waiting for opponent...");
            int left = size - count;
            return ($"{count}/{size} accepted", left == 1 ? "Waiting for 1 player..." : $"Waiting for {left} players...");
        }

        // The browser can be closed while searching. The offer belongs to the search instead.
        internal sealed class Offer : MonoBehaviour
        {
            private double _duration;
            private bool _notify;
            private Button _button;
            private TextMeshProUGUI _timer, _status, _tally;
            private RectTransform _bar;
            private RectTransform _actions;
            private int _seconds = -1;
            private bool _accepted;

            internal static Offer Show(Action accept, bool notify)
            {
                UI.Prepare();
                UI.EnsureEventSystem();
                var canvas = UI.MakeCanvas("DT_RankedOffer", 1151);
                var offer = canvas.gameObject.AddComponent<Offer>();
                offer._duration = Math.Max(0.1, RankedClient.OfferUntil - RankedClient.Now);
                var shade = UI.Panel(canvas.transform, new Color(0, 0, 0, .34f));
                UI.Fill(shade.rectTransform);
                shade.raycastTarget = true;
                var window = UI.Window(canvas.transform);
                var root = window.rectTransform;
                root.anchorMin = root.anchorMax = root.pivot = new Vector2(.5f, .5f);
                root.anchoredPosition = Vector2.zero;
                root.sizeDelta = new Vector2(480, 248);
                string mode = RankedClient.Handoff.SearchingDuos ? "Ranked 2v2" : "Ranked 1v1";
                UI.At(UI.Label(root, mode, 20, UI.Dim).rectTransform, 30, 23, 128, 30);
                offer._tally = UI.Label(root, "", 18, Color.white, TextAlignmentOptions.Midline);
                UI.At(offer._tally.rectTransform, 160, 23, 160, 30);
                offer._timer = UI.Label(root, "", 20, Color.white, TextAlignmentOptions.MidlineRight);
                UI.At(offer._timer.rectTransform, 365, 23, 85, 30);
                UI.At(UI.Label(root, "MATCH FOUND", 40, Color.white, TextAlignmentOptions.Midline, false).rectTransform, 30, 60, 420, 60);
                UI.At(UI.Panel(root, UI.Tint(.2f)).rectTransform, 30, 134, 420, 4);
                offer._bar = UI.Panel(root, UI.Txt).rectTransform;
                offer._status = UI.Label(root, "", 20, UI.Txt, TextAlignmentOptions.Midline);
                UI.At(offer._status.rectTransform, 30, 162, 420, 56);
                offer._actions = UI.At(UI.Node("Actions", root), 30, 162, 420, 56);
                offer._button = UI.BtnAt(offer._actions, "Accept", 20, () =>
                {
                    if (!offer || !offer.CanRespond()) return;
                    accept();
                    offer.Refresh(false);
                }, 150, 0, 270, 56, true);
                UI.At(UI.Panel(offer._actions, UI.Tint(.16f), UI.RoundSmall).rectTransform, 0, 0, 137, 56);
                UI.BtnAt(offer._actions, "Decline", 20, () =>
                {
                    if (!offer || !offer.CanRespond()) return;
                    offer._button.interactable = false;
                    RankedClient.Cancel();
                    offer.gameObject.SetActive(false);
                }, 0, 0, 137, 56);
                Ranked.RefreshPanel();
                UI.Seal(window);
                offer.InvokeRepeating(nameof(Tick), 0.1f, 0.1f);
                offer._notify = notify;
                offer.Notify();
                return offer;
            }

            private bool CanRespond() => isActiveAndEnabled && _button.interactable && Application.isFocused &&
                RankedClient.Active && !RankedClient.Cancelling && RankedClient.Now < RankedClient.OfferUntil;

            private void Notify()
            {
                if (!_notify) return;
                if (!_button.interactable || RankedClient.Cancelling || RankedClient.OfferUntil <= RankedClient.Now)
                {
                    _notify = false;
                    RankedClient.Handoff.Trace("offer alert expired or dismissed");
                    return;
                }
                var pm = PauseManager.Instance;
                // The offer is time-sensitive even with another window in front.
                if (pm == null) return;
                _notify = false;
                try
                {
                    var clip = HarmonyLib.AccessTools.Field(typeof(PauseManager), "startMatchClip")?.GetValue(pm) as AudioClip;
                    if (clip == null) clip = pm.matchChatClip;
                    if (clip == null)
                    {
                        RankedClient.Handoff.Trace("offer alert clips unavailable");
                        return;
                    }
                    var effects = SoundManager.Instance?._effectsSource;
                    if (effects == null || !effects.isActiveAndEnabled || clip.loadState == AudioDataLoadState.Loading)
                    {
                        _notify = true;
                        return;
                    }
                    // A dedicated 2D voice survives menu sound changes and a quick Accept.
                    // Match the effects mixer and respect the player's volume and mute.
                    if (clip.loadState == AudioDataLoadState.Unloaded && clip.LoadAudioData() &&
                        clip.loadState == AudioDataLoadState.Loading)
                    {
                        _notify = true;
                        return;
                    }
                    if (clip.loadState != AudioDataLoadState.Loaded)
                    {
                        RankedClient.Handoff.Trace("offer clip unavailable, using menu fallback");
                        clip = pm.matchChatClip;
                        if (clip == null) return;
                    }
                    var cue = effects.gameObject.AddComponent<AudioSource>();
                    Destroy(cue, clip.length + 1f);
                    cue.playOnAwake = false;
                    cue.ignoreListenerPause = true;
                    cue.outputAudioMixerGroup = effects.outputAudioMixerGroup;
                    cue.volume = effects.volume;
                    cue.mute = effects.mute;
                    cue.spatialBlend = 0f;
                    cue.priority = 32;
                    cue.PlayOneShot(clip);
                }
                catch (Exception e) { TournamentPlugin.WarnOnce("Ranked.Offer", e); }
            }

            internal void Refresh(bool canAccept, string tally = null)
            {
                if (tally != null) _tally.text = tally;
                if (!canAccept) _accepted = true;
                _button.interactable = !_accepted;
                if (_accepted)
                {
                    _actions.gameObject.SetActive(false);
                    _status.text = RankedClient.Status;
                }
                Tick();
            }

            private void Tick()
            {
                Notify();
                double left = Math.Max(0, RankedClient.OfferUntil - RankedClient.Now);
                int seconds = (int)Math.Ceiling(left);
                if (seconds != _seconds)
                {
                    _seconds = seconds;
                    _timer.text = seconds + "s";
                }
                if (seconds == 0 || RankedClient.Cancelling)
                {
                    _tally.text = "";
                    _button.interactable = false;
                    _actions.gameObject.SetActive(false);
                    _status.text = RankedClient.Cancelling ? "Cancelling..." : "Checking match status...";
                }
                UI.At(_bar, 30, 134, 420f * Mathf.Clamp01((float)(left / _duration)), 4);
            }
        }

        private static void SetupFrame(Button button, RectTransform frame, RawImage artwork)
        {
            var rect = (RectTransform)button.transform;
            frame.SetSiblingIndex(rect.GetSiblingIndex());
            frame.anchorMin = rect.anchorMin;
            frame.anchorMax = rect.anchorMax;
            // A fixed anchor keeps the cutout still when the button scales on hover.
            frame.anchoredPosition = rect.anchoredPosition;
            frame.sizeDelta = rect.sizeDelta;
            var rail = artwork.GetComponent<RankedRail>() ?? artwork.gameObject.AddComponent<RankedRail>();
            rail.Bind(frame);
            var highlight = UI.Panel(frame, Color.white, UI.Round);
            UI.At(highlight.rectTransform, 2f, 1.15f, 124f, 39f);
            highlight.raycastTarget = false;
            button.targetGraphic.color = Color.clear;
            button.targetGraphic = highlight;
        }
    }
}
