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
                button.onClick.AddListener(() => Popup.Say("Ranked", "Ranked matchmaking is not available yet."));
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
