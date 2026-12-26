using FishNet.Object.Synchronizing;
using TMPro;
using UnityEngine;

namespace StraftatTournaments
{
    internal static partial class RankedClient
    {
        internal sealed partial class Handoff
        {
            // The choice survives leaving the lobby or playing the return leg.
            // It belongs only to this Steam account's next normal duel search.
            private static ulong _avoidOwner, _avoidPeer;
            private VictoryMenu _avoidButton;
            private TMP_Text _avoidLabel;

            internal static ulong TakeAvoid(ulong owner)
            {
                ulong peer = owner != 0 && owner == _avoidOwner ? _avoidPeer : 0;
                _avoidOwner = _avoidPeer = 0;
                return peer;
            }

            private bool Avoiding => _avoidOwner == _me && _avoidPeer == _peer;

            private static void ResultStarted(VictoryMenu __instance, bool ___sharePlaylist,
                bool ___restartGame, SyncList<int> ___VotedPlayers)
            {
                ResultButton(___restartGame, ___VotedPlayers);
                if (!___sharePlaylist || ___restartGame || _setup == null || _setup.Duo ||
                    _setup._mode == TestMode.Drill) return;
                BeforeSave();
                var room = _setup;
                if (room == null || !room.AtResult() || room._peer == 0 || room._me == room._peer) return;

                // The host playlist label lives on a separate world-space canvas.
                // If a game update moves it, leave the native button functional.
                var canvas = GameObject.Find("3D CANVAS");
                if (canvas == null || canvas.scene != __instance.gameObject.scene) return;
                foreach (var label in canvas.GetComponentsInChildren<TMP_Text>())
                {
                    if (label.text != "SAVE HOST PLAYLIST" && label.text != "COPY PLAYLIST") continue;
                    room._avoidButton = __instance;
                    room._avoidLabel = label;
                    if (!room.Avoiding) _avoidOwner = _avoidPeer = 0;
                    room.PaintAvoid(false);
                    break;
                }
            }

            private void PaintAvoid(bool focused)
            {
                _avoidLabel.text = Avoiding ? "AVOID: ON" : "AVOID: OFF";
                _avoidButton.popupText = Avoiding ? "avoid opponent: on" : "avoid opponent: off";
                var pause = PauseManager.Instance;
                if (focused && pause != null && pause.interactPopup != null)
                    pause.interactPopup.text = _avoidButton.popupText;
            }

            // Only intercept the playlist action. Rematch votes and exits remain native.
            private static bool ResultInteract(VictoryMenu __instance, bool ___focused, bool ___sharePlaylist,
                bool ___restartGame, bool ___returnMenu, bool ___scrambleTeams)
            {
                if (!___sharePlaylist || ___restartGame || ___returnMenu || ___scrambleTeams)
                    return Interact(___restartGame, ___returnMenu, ___scrambleTeams);
                var room = _setup;
                if (room == null || room.Duo || room._avoidButton != __instance) return true;
                if (!room.AtResult() || room._openingRematch || room._avoidLabel == null ||
                    !Application.isFocused || TournamentPlugin.Chatting()) return false;
                bool enable = !room.Avoiding;
                _avoidOwner = enable ? room._me : 0;
                _avoidPeer = enable ? room._peer : 0;
                room.PaintAvoid(___focused);
                return false;
            }
        }
    }
}
