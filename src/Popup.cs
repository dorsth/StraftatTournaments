// Straftat Tournaments - a STRAFTAT mod (BepInEx 5). Dorsth was here.

using TMPro;
using UnityEngine;

namespace StraftatTournaments
{
    /// <summary>
    /// A small box at the top of the screen when the host starts the map bans (for everyone in the lobby), and when
    /// it's your turn as a captain: "open" opens the panel. Goes away when the panel opens, or after a while.
    /// </summary>
    internal static class Popup
    {
        private const float W = 520f, H = 112f, Pad = 20f;
        internal const float Top = 40f;
        private static Canvas _canvas;
        private static RectTransform _root;
        private static int _seenSeq;
        private static string _seenTurn = "";
        private static float _until;

        // a message for the host, apart from the bans (shown a few seconds)
        private static float _sayUntil;
        internal static bool Visible => _root != null;

        // Moving an existing notice must not restart its timer or change its buttons.
        internal static void Position()
        {
            if (_root == null) return;
            float y = Top;
            y += Ranked.NoticeOffset;
            _root.anchoredPosition = new Vector2(0f, -y);
        }

        internal static void Say(string title, string line, bool topClose = false)
        {
            Show(title, line, false, topClose);
            _until = _sayUntil = Time.unscaledTime + 8f;
        }

        internal static void Tick()
        {
            if (_root != null && Time.unscaledTime < _sayUntil) return;
            if (_sayUntil > 0f) { _sayUntil = 0f; Hide(); }
            var b = LobbyState.Ban;
            if (b == null || !LobbyState.InLobby) { Hide(); _seenTurn = ""; _seenSeq = 0; return; }
            if (b.Seq != _seenSeq)
            {
                _seenSeq = b.Seq;
                if (!b.Done && !Panel.IsOpen) Show("map bans started", b.CapNames[0] + "  vs  " + b.CapNames[1], true);
            }
            string turn = b.Seq + ":" + b.Banned.Count;
            if (!b.Done && b.Turn == LobbyState.Me && turn != _seenTurn)
            {
                _seenTurn = turn;
                if (!Panel.IsOpen) Show("your turn to ban", b.Left + " maps left", true);
            }
            if (_root != null && (Panel.IsOpen || b.Done || Time.unscaledTime > _until)) Hide();
        }

        // with "open" when there is a panel to open (the bans); a message only has the x, and its text the room up to it,
        // wrapped onto a second line instead of cut off
        private static void Show(string title, string line, bool open, bool topClose = false)
        {
            UI.Prepare();
            UI.EnsureEventSystem();
            if (_canvas == null) _canvas = UI.MakeCanvas("DT_TournamentPopup", 1150);
            _canvas.gameObject.SetActive(true);
            if (_root != null) Object.Destroy(_root.gameObject);
            var window = UI.Window(_canvas.transform);
            _root = window.rectTransform;
            _root.anchorMin = _root.anchorMax = new Vector2(0.5f, 1f);
            _root.pivot = new Vector2(0.5f, 1f);
            Position();
            _root.sizeDelta = new Vector2(W, H);

            float text = W - Pad * 2 - (open ? 200f : 56f);
            var t = UI.Label(_root, title, 24f, UI.Txt, wrap: false);
            UI.At(t.rectTransform, Pad, Pad, text, 36f);
            var l = UI.Label(_root, line, 16f, UI.Dim, wrap: !open);
            UI.At(l.rectTransform, Pad, Pad + 32f, text, 44f);   // room for two lines of 16
            if (open)
            {
                var o = UI.Btn(_root, "open", 20f, () => { Hide(); if (!Panel.IsOpen) Panel.Toggle(); }, true);
                UI.At((RectTransform)o.transform, W - Pad - 48f - 8f - 140f, (H - 48f) / 2f, 140f, 48f);
            }
            if (topClose) UI.BtnAt(_root, "x", 20f, Hide, W - 62f, 18f, 44f, 44f);
            else UI.BtnAt(_root, "x", 20f, Hide, W - Pad - 48f, (H - 48f) / 2f, 48f, 48f);
            _until = Time.unscaledTime + 15f;
            UI.Seal(window);
        }

        internal static void Hide()
        {
            if (_root == null) return;
            _canvas.gameObject.SetActive(false);
            Object.Destroy(_root.gameObject);
            _root = null;
        }
    }
}
