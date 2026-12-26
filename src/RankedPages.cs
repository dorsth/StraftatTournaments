using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Entry = StraftatTournaments.RankedStandings.Entry;

namespace StraftatTournaments
{
    internal sealed partial class RankedPreview
    {
        private RankedStandings _home;
        private RectTransform _root, _page;
        private string _requestedPlayer;
        private int _tier;
        private float _scroll = 1;

        private void ResetPage()
        {
            _root = _page = null;
            _requestedPlayer = null;
            _tier = 0;
            _scroll = 1;
        }

        private void LoadHome(RectTransform card, RankedCard shown)
        {
            bool Open() => this && card && _details == card && !_board && card.gameObject.activeInHierarchy;
            StartCoroutine(RankedClient.LoadBoard(_steam, Open, (board, error) =>
            {
                if (!Open() || board?.Mine.Played != shown.Played) return;
                _home = board;
                if (board.Self != null && shown == RankedClient.TrialCard(_steam)) RefreshCard();
            }));
        }

        // Standings may use a private alias. Only substitute the local Steam name for our own row.
        private string DisplayName(Entry player) => player == null || player.Mine ? _persona : player.Name;

        private void ViewPlayer(Entry player, bool teams)
        {
            if (player == null) return;
            if (_board && _boardTeams == teams)
            {
                if (!_loadingBoard && _standings != null) SelectCard(player.Mine ? null : player);
                return;
            }
            _requestedPlayer = player.Id;
            if (_board) SelectBoardMode(teams);
            else { _boardTeams = teams; ToggleBoard(); }
        }

        private void Display()
        {
            if (_page) { _page.gameObject.SetActive(false); Destroy(_page.gameObject); }
            var page = _page = UI.Fill(UI.Node("Page", _root));
            Leaderboard(page);
        }

        // Recycle the visible player rows while scrolling.
        private static ScrollRect ListView(RectTransform parent, int x, int y, int width, int height)
        {
            var view = UI.At(UI.Node("List", parent), x, y, width, height);
            view.gameObject.AddComponent<RectMask2D>();
            var bg = UI.Panel(view, Color.clear);
            bg.raycastTarget = true;
            UI.Fill(bg.rectTransform);
            var scroll = view.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = view;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 50;
            scroll.content = UI.At(UI.Node("Rows", view), 0, 0, width, height);
            return scroll;
        }

        private static Action<float> Rows<T>(ScrollRect scroll, List<T> items, int height,
            Func<RectTransform, Action<T>> build, Action<float> remember = null)
        {
            var root = scroll.content;
            int count = Mathf.CeilToInt(scroll.viewport.rect.height / height) + 1;
            var slots = new RectTransform[count];
            var bind = new Action<T>[count];
            for (int i = 0; i < count; i++)
            {
                slots[i] = UI.At(UI.Node("Row", root), 0, 0, root.rect.width, height);
                bind[i] = build(slots[i]);
            }
            int first = -1;
            void Paint()
            {
                int start = Mathf.Clamp(Mathf.FloorToInt(root.anchoredPosition.y / height), 0, Math.Max(0, items.Count - count));
                if (start == first) return;
                first = start;
                for (int i = 0; i < count; i++)
                {
                    slots[i].gameObject.SetActive(start + i < items.Count);
                    if (start + i >= items.Count) continue;
                    slots[i].anchoredPosition = new Vector2(0, -(start + i) * height);
                    bind[i](items[start + i]);
                }
            }
            scroll.onValueChanged.AddListener(pos => { Paint(); remember?.Invoke(pos.y); });
            return offset =>
            {
                first = -1;
                scroll.StopMovement();
                float range = Mathf.Max(0, items.Count * height - scroll.viewport.rect.height);
                root.sizeDelta = new Vector2(root.rect.width, range + scroll.viewport.rect.height);
                root.anchoredPosition = new Vector2(0, range * (1 - Mathf.Clamp01(offset)));
                Paint();
            };
        }
    }
}
