using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StraftatTournaments
{
    internal sealed partial class RankedPreview : MonoBehaviour
    {
        private Canvas _canvas;
        private GameObject _cardLayer;
        private GameObject _cardToggle;
        private GameObject _board;
        private GameObject _picker;
        private const string Season = "Season 0";
        private ulong _steam;
        private double _nextOwnerCheck;
        private string _persona;
        private RankedCard _trial;
        private bool _failed;
        private RankedStandings _standings, _duoHome;
        private int _shownDuoCount;
        private bool _loadingBoard;
        private static string BoardUrl(bool teams) =>
            TournamentPlugin.Site + "/ranked" + (teams ? "?mode=2v2" : "");

        // Before the placements are done there is no public card. Without one the site shows who is signed in there.
        private static string CardUrl(bool teams, RankedStandings.Entry player) =>
            player != null && player.Card.Played >= RankedCard.Placements
                ? BoardUrl(teams) + (teams ? "&card=" : "?card=") + Uri.EscapeDataString(player.Id)
                : BoardUrl(teams);
        private const TextAlignmentOptions Left = TextAlignmentOptions.MidlineLeft;
        private const TextAlignmentOptions Right = TextAlignmentOptions.MidlineRight;
        private const TextAlignmentOptions Middle = TextAlignmentOptions.Midline;

        private bool _openRequested;
        private TMP_Text _cardHint;
        private TMP_Text _compactTier, _peakLabel, _cardName;
        private float _nameStart;
        private bool _loadingMenuCard;
        private const string LoadHint = "Click My card to retry";

        private void PrepareMenuCard()
        {
            RankedClient.PrepareMenuCard(_steam);
            _loadingMenuCard = RankedClient.CardLoading;
            if (_cardHint) _cardHint.text = _loadingMenuCard ? "Loading profile..." :
                _steam == 0 ? "Waiting for Steam..." : LoadHint;
        }

        private void OnDisable()
        {
            _selected = null;
            _standings = null;
            Clear();
        }

        private void OnApplicationFocus(bool focused)
        {
            if (focused) _nextOwnerCheck = 0;
        }

        private void LateUpdate()
        {
            if (_failed) return;
            if (!MenuVisible(includeLobby: true))
            {
                CancelCardOpen();
                ClosePicker();
                if (_canvas && _canvas.gameObject.activeSelf)
                {
                    _canvas.gameObject.SetActive(false);
                    CloseBoard();
                    FoldCard();
                }
                return;
            }
            var lobby = SteamLobby.Instance;
            bool occupied = lobby.inSteamLobby || lobby.CurrentLobbyID != 0;
            if (occupied != _lobbyOnly) SetLobbyMode(occupied);
            UpdateShortcut(!lobby.findingQuickMatchLobby && lobby.LobbiesBrowser &&
                !lobby.LobbiesBrowser.activeInHierarchy);
            if (_cardToggle)
            {
                bool show = !occupied && !_board && !lobby.findingQuickMatchLobby &&
                    (!lobby.LobbiesBrowser || !lobby.LobbiesBrowser.activeInHierarchy);
                if (_cardToggle.activeSelf != show) _cardToggle.SetActive(show);
            }
            if (occupied)
            {
                if (_canvas && !_canvas.gameObject.activeSelf) _canvas.gameObject.SetActive(true);
                if (_cardScreen != new Vector2(Screen.width, Screen.height)) LayoutLobbyShortcut();
                return;
            }
            // Cache only the displayed account. Queue and profile requests still
            // check the active Steam identity before sending or showing results.
            var owner = _steam;
            double now = Time.realtimeSinceStartupAsDouble;
            if (!_canvas || !_canvas.gameObject.activeSelf || now >= _nextOwnerCheck)
            {
                owner = LobbyState.Me;
                _nextOwnerCheck = now + (owner == 0 ? .25 : 1);
            }
            bool escape = Input.GetKeyDown(KeyCode.Escape);
            if (owner != _steam)
            {
                _selected = null;
                _standings = null;
                Clear();
            }
            if (_canvas && !_canvas.gameObject.activeSelf)
            {
                _canvas.gameObject.SetActive(true);
                AlignAfterLayout();
                if (_cardTeams && _cardLayer) { _duoHome = null; RefreshCard(); }
            }
            if (escape) CancelCardOpen();
            if (_openRequested && !RankedClient.CardLoading) FinishCardOpen();
            if (_cardLayer && !_loadingBoard && _selected == null &&
                (_cardTeams ? RankedClient.DuoPlayed(owner) != _shownDuoCount : RankedClient.TrialCard(owner) != _trial))
                RefreshCard();
            if (_loadingMenuCard && !RankedClient.CardLoading && !_openRequested) PrepareMenuCard();
            if (!_canvas)
            {
                try { Build(owner); }
                catch (Exception ex) { Clear(); _failed = true; TournamentPlugin.WarnOnce("Ranked.Preview", ex); }
                return;
            }
            if (!_cardLayer)
            {
                if (_cardScreen != new Vector2(Screen.width, Screen.height)) AlignAfterLayout();
                return;
            }
            if (_cardScreen != new Vector2(Screen.width, Screen.height)) AlignAfterLayout();
            else if (_noticeHeight != ModUpdates.NoticeHeight || _noticeCount != ModUpdates.NoticeCount)
                PlaceCard();
            if (escape)
            {
                if (_picker) ClosePicker();
                else if (_barExpanded) CollapseBar();
                else if (_board) CloseBoard();
                else FoldCard();
            }
        }

        // The swapper opens over the lobby without hiding playMenu. Track its
        // actual lifetime so closing it or unloading the scene restores Ranked.
        private static WeaponRemapper _swapper;
        internal static void ObserveSwapper(WeaponRemapper __instance) => _swapper = __instance;

        internal static bool MenuVisible(bool includeLobby = false)
        {
            var pause = PauseManager.Instance;
            if (!pause || !pause.inMainMenu || pause.pause) return false;
            if (_swapper && _swapper.isActiveAndEnabled) return false;
            var menu = MenuController.Instance;
            var lobby = SteamLobby.Instance;
            return (!_escapePanel || !_escapePanel.activeInHierarchy) && menu && menu.playMenu && menu.playMenu.activeInHierarchy &&
                lobby && (includeLobby || (!lobby.inSteamLobby && lobby.CurrentLobbyID == 0)) && !Panel.IsOpen &&
                RankedClient.OfferUntil <= 0 && !RankedClient.Returning && !RankedClient.Reserved;
        }

        private void Clear()
        {
            if (_align != null) { StopCoroutine(_align); _align = null; }
            CancelCardOpen();
            _loadingBoard = false;
            _loadingMenuCard = false;
            _cardHint = null;
            ClosePicker();
            if (_canvas) { _canvas.gameObject.SetActive(false); UnityEngine.Object.Destroy(_canvas.gameObject); }
            _canvas = null;
            _cardToggle = null;
            _shortcutLayer = null;
            _quickMatch = null;
            _shortcutPlaced = false;
            _nextShortcutCheck = 0;
            _home = _duoHome = null;
            _cardLayer = null;
            _barExpanded = false;
            _card = null;
            _board = null;
        }

        private RectTransform Window(string name, out GameObject layer, float x, float y, float w, float h)
        {
            // UI.Window inserts its blur as a sibling. Move and retire the pair together.
            var holder = UI.Fill(UI.Node(name, _canvas.transform));
            layer = holder.gameObject;
            var window = UI.Window(holder);
            var root = window.rectTransform;
            root.anchorMin = root.anchorMax = new Vector2(.5f, 1);
            root.pivot = new Vector2(0, 1);
            root.anchoredPosition = new Vector2(x - 960, -y);
            root.sizeDelta = new Vector2(w, h);
            return root;
        }

        private static TextMeshProUGUI Text(Transform root, string value, float size, float x, float y, float w,
            TextAlignmentOptions align = Left, bool dim = false)
        {
            var t = UI.Label(root, value, size, dim ? UI.Dim : UI.Txt, align, false);
            t.richText = false;
            UI.At(t.rectTransform, x, y, w, size + 10);
            return t;
        }

        private void ClosePicker()
        {
            if (!_picker) return;
            _picker.SetActive(false);
            UnityEngine.Object.Destroy(_picker);
            _picker = null;
        }

        private void Build(ulong owner)
        {
            UI.Prepare();
            _steam = owner;
            _canvas = UI.MakeCanvas("DT_SeasonPreview", 1147);
            // Keep the glass and its sibling blur together when hiding the button.
            var box = UI.Node("PlayerCardToggle", _canvas.transform);
            _cardToggle = box.gameObject;
            box.anchorMin = box.anchorMax = box.pivot = Vector2.zero;
            box.anchoredPosition = new Vector2(480, 90);
            box.sizeDelta = new Vector2(140, 36);
            var glass = UI.Window(box);
            UI.Fill(glass.rectTransform);
            var button = UI.Btn(glass.transform, "Player card", 17, ToggleCard);
            UI.Fill(button.image.rectTransform);
            button.image.sprite = UI.Round;
            UI.Center(button);
            UI.Seal(glass);
            AlignAfterLayout();
        }

        private void ToggleCard()
        {
            if (!MenuVisible() || _board || _lobbyOnly) return;
            if (_cardLayer) { FoldCard(); return; }
            _cardToggle.GetComponentInChildren<TMP_Text>().text = "Hide card";
            RefreshCard();
        }

        private void FoldCard()
        {
            if (!_cardLayer) return;
            CancelCardOpen();
            _selected = null;
            _loadingMenuCard = _barExpanded = false;
            _cardLayer.SetActive(false);
            UnityEngine.Object.Destroy(_cardLayer);
            _cardLayer = null;
            _card = null;
            _cardHint = null;
            if (_cardToggle) _cardToggle.GetComponentInChildren<TMP_Text>(true).text = "Player card";
        }

        // Leave the leaderboard, scroll position and any request in flight intact.
        private void RefreshCard()
        {
            CancelCardOpen();
            _loadingMenuCard = false;
            _cardHint = null;
            if (_cardLayer)
            {
                _cardLayer.SetActive(false);
                UnityEngine.Object.Destroy(_cardLayer);
            }
            try { BuildCard(); }
            catch (Exception ex) { Clear(); _failed = true; TournamentPlugin.WarnOnce("Ranked.Card", ex); }
        }

        private void BuildCard()
        {
            _shownDuoCount = RankedClient.DuoPlayed(_steam);
            if (_duoHome != null && _duoHome.Mine.Played < _shownDuoCount) _duoHome = null;
            _trial = _cardTeams ? _duoHome?.Mine : RankedClient.TrialCard(_steam);
            _persona = _steam == 0 ? "Player" : LobbyState.NameOf(_steam, null);
            bool personal = _selected == null;
            var shown = _selected?.Card ?? _trial ?? RankedCard.Pending;
            _frame = UI.Node("RankedCard", _canvas.transform);
            _cardLayer = _frame.gameObject;
            _frame.SetAsFirstSibling();
            _frame.anchorMin = _frame.anchorMax = new Vector2(.5f, 1);
            _frame.pivot = new Vector2(0, 1);
            int tier = shown.Tier;
            var surface = UI.Window(_frame);
            var card = _card = UI.At(surface.rectTransform, 0, 0, CardWidth, FullHeight);
            var snapshot = personal ? (_cardTeams ? _duoHome : _home) : _standings;
            if (personal && snapshot?.Mine.Played != shown.Played) snapshot = null;
            var player = personal ? snapshot?.Self : _selected;
            _bar = null;
            _header = UI.Fill(UI.Node("Header", card));
            _nameStart = CardAvatar(_header, 16, 14, 42) ? 70 : 16;
            Text(_header, "Ranked", 18, _nameStart, 8, 78);
            var season = Text(_header, Season, 15, 196, 10, 80, Right);
            season.color = new Color32(216, 215, 212, 255);
            Across(season.rectTransform, 1, 1);
            _cardName = Text(_header, DisplayName(player), 17, _nameStart, 36, 276 - _nameStart);
            _cardName.color = Color.white;
            _cardName.fontSizeMin = 12;
            _cardName.enableAutoSizing = true;
            _compactTier = _peakLabel = null;
            _cardGroup = _cardLayer.AddComponent<CanvasGroup>();
            _modes = UI.Fill(UI.Node("Modes", card));
            _details = UI.Fill(UI.Node("Stats", card));
            _detailGroup = _details.gameObject.AddComponent<CanvasGroup>();
            _links = UI.At(UI.Node("Links", card), 0, 0, CardWidth, 34);
            Across(_links);
            CardModes(_modes);
            if (_cardTeams && shown == RankedCard.Pending)
            {
                var details = _details;
                var hint = Text(details, "Loading 2v2...", 15, 16, 136, 260, Middle, true);
                Across(hint.rectTransform);
                bool Visible() => this && details && details == _details && details.gameObject.activeInHierarchy;
                StartCoroutine(RankedClient.LoadBoard(_steam, Visible, (board, error) =>
                {
                    if (!Visible()) return;
                    if (board == null) { hint.text = "Open leaderboard to retry"; return; }
                    _duoHome = board;
                    RefreshCard();
                }, true));
            }
            else if (shown == RankedCard.Pending)
            {
                _cardHint = Text(_details, "", 15, 16, 136, 260, Middle, true);
                Across(_cardHint.rectTransform);
                PrepareMenuCard();
            }
            else
            {
                _compactTier = Text(_header, RankedEmblems.Tiers[tier], 15, 192, 35, 84, Right);
                _compactTier.color = RankedEmblems.Ink(tier);
                if (player?.Position > 0)
                {
                    // Card podium only. The tier palette starts with Bronze, Silver, Gold after Unranked.
                    var position = Text(_header, "#" + player.Position, 16, _nameStart + 84, 9, 40);
                    position.fontSizeMin = 12;
                    position.fontSizeMax = 16;
                    position.enableAutoSizing = true;
                    position.color = player.Position <= 3 ? RankedEmblems.Ink(4 - player.Position) : Color.white;
                }
                if (shown.Played < RankedCard.Placements)
                {
                    _peakLabel = Text(_header, RankedEmblems.Tiers[tier], 15, _nameStart, 62, 190);
                    _peakLabel.color = RankedEmblems.Ink(tier);
                    Text(_details, "Placements", 18, 16, 121, 156);
                    Across(Text(_details, $"{shown.Played}/{RankedCard.Placements}", 18, 176, 121, 100, Right).rectTransform, 1, 1);
                    for (int i = 0; i < RankedCard.Placements; i++)
                        Across(UI.At(UI.Panel(_details, i < shown.Played ? UI.Txt : UI.Mix(.23f)).rectTransform,
                            16 + i * 53, 157, 48, 8), i / 5f, (i + 1) / 5f);
                }
                else
                {
                    _peakLabel = SeasonPeak(_header, shown, _nameStart);
                    var elo = Text(_details, shown.Elo + " Elo", 24, 16, 111, 260);
                    Across(elo.rectTransform);
                    elo.color = Color.white;
                    RankProgress(_details, shown);
                    if (personal && snapshot == null && !_cardTeams && !_loadingBoard && !_board)
                        LoadHome(_details, shown);
                }
            }

            if (_steam != 0) PersonalLink(_links);
            var link = UI.BtnAt(_links, personal ? "Leaderboard" : "My card", 15, () =>
            {
                if (personal)
                {
                    if (!_board) _boardTeams = _cardTeams;
                    ToggleBoard();
                }
                else SelectCard(null);
            }, 150, 0, 126, 34);
            Across((RectTransform)link.transform, .5f, 1);
            if (personal) NoHoverTint(link);
            link.GetComponentInChildren<TextMeshProUGUI>(true).color = Color.white;
            DragCard(card);
            UI.Seal(surface);
        }

        private static TMP_Text SeasonPeak(Transform root, RankedCard card, float start)
        {
            string caption = "At season peak";
            if (card.Peak != card.Elo)
            {
                string ink = ColorUtility.ToHtmlStringRGB(RankedEmblems.Ink(card.PeakTier));
                caption = $"Season peak <color=#{ink}>{RankedEmblems.Tiers[card.PeakTier]}</color>";
            }
            var value = Text(root, caption, 15, start, 62, 276 - start);
            value.color = new Color32(222, 221, 218, 255);
            value.richText = true;
            return value;
        }

        private static void RankProgress(Transform root, RankedCard card)
        {
            if (card.ProgressPercent() is not int percent)
            {
                var status = card.Tier == 7 ? "Highest rank" : "Crowned · Top 10% · 20+ matches";
                var message = Text(root, status, 15, 16, 151, 260);
                Across(message.rectTransform);
                message.color = RankedEmblems.Ink(7);
                return;
            }
            Across(Text(root, percent + "%", 16, 116, 158, 60, Middle).rectTransform, .5f, .5f);
            Across(UI.At(UI.Panel(root, new Color32(77, 84, 82, 255)).rectTransform, 16, 150, 260, 4));
            if (percent > 0) Across(UI.At(UI.Panel(root, UI.Txt).rectTransform, 16, 150, 260f * percent / 100f, 4), 0, percent / 100f);
            int tier = card.Tier;
            Text(root, RankedEmblems.Tiers[tier], 15, 16, 159, 100).color = RankedEmblems.Ink(tier);
            var next = Text(root, RankedEmblems.Tiers[tier + 1], 15, 176, 159, 100, Right);
            Across(next.rectTransform, 1, 1);
            next.color = RankedEmblems.Ink(tier + 1);
        }

        private void SelectCard(RankedStandings.Entry player)
        {
            if (player != null) _cardTeams = _boardTeams;
            if (_selected == player) return;
            _selected = player;
            RefreshCard();
            if (_board && _standings != null) Display();
        }

        private void CloseBoard()
        {
            ResetPage();
            _standings = null;
            _loadingBoard = false;
            if (_board)
            {
                _board.SetActive(false);
                UnityEngine.Object.Destroy(_board);
                _board = null;
            }
            if (_selected == null) return;
            _selected = null;
            if (_canvas && _canvas.gameObject.activeSelf) RefreshCard();
            else Clear();
        }

        // The menu card is present on every visit. Allocate the scroll view and rows only on demand.
        private void ToggleBoard()
        {
            if (_board) { CloseBoard(); return; }
            if (_barExpanded) CollapseBar();
            try { BuildBoard(); }
            catch (Exception ex)
            {
                if (_board) { _board.SetActive(false); UnityEngine.Object.Destroy(_board); }
                _board = null;
                TournamentPlugin.WarnOnce("Ranked.Board", ex);
            }
        }

        private void BuildBoard()
        {
            var board = Window("RankedBoard", out _board, 722, BoardTop, 876, 475);
            DragBar(board);
            Text(board, "Leaderboard", 26, 26, 23, 185);
            BoardModes(board);
            var full = UI.BtnAt(board, null, 1, () => Application.OpenURL(BoardUrl(_boardTeams)), 544, 24, 235, 35);
            ExternalLabel(full, "Open full leaderboard", 16, 235);
            UI.BtnAt(board, "x", 19, CloseBoard, 800, 22, 56, 38);
            _root = UI.At(UI.Node("Ranked pages", board), 24, 72, 828, 379);
            UI.Seal(board.GetComponent<Image>());
            if (_standings != null) Display();
            else RequestBoard(_root);
        }

        private void RequestBoard(RectTransform body)
        {
            var message = Text(body, "Loading standings...", 20, 0, 176, 822, Middle, true);
            var window = _board;
            bool teams = _boardTeams;
            bool Open() => this && window && _board == window && window.activeInHierarchy && _boardTeams == teams;
            _loadingBoard = true;
            TournamentPlugin.I.StartCoroutine(RankedClient.LoadBoard(_steam, Open, (result, error) =>
            {
                if (!Open()) return;
                _loadingBoard = false;
                if (result == null)
                {
                    message.text = error;
                    Button retry = null;
                    retry = UI.BtnAt(body, "Retry", 18, () =>
                    {
                        if (_loadingBoard || !Open()) return;
                        retry.gameObject.SetActive(false);
                        Destroy(retry.gameObject);
                        Destroy(message.gameObject);
                        RequestBoard(body);
                    }, 346, 224, 130, 36);
                    return;
                }
                _standings = result;
                if (teams) _duoHome = result;
                else _home = result;
                _selected = null;
                if (_requestedPlayer != null && result.Players.TryGetValue(_requestedPlayer, out var chosen) && !chosen.Mine)
                    _selected = chosen;
                _requestedPlayer = null;
                Destroy(message.gameObject);
                RefreshCard();
                Display();
            }, teams));
        }
    }
}
