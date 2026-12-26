// Straftat Tournaments - a STRAFTAT mod (BepInEx 5).

using Steamworks;

namespace StraftatTournaments
{
    internal static partial class RankedClient
    {
        internal sealed partial class Handoff
        {
            // SteamLobby also displays unsolicited data updates for the room
            // we're playing in. Only intercept the browser's row creation.
            private static bool ShowBrowserRow(LobbiesListManager __instance, CSteamID __0)
            {
                if (Attempts.Contains(__0.m_SteamID)) return false;
                if (string.IsNullOrEmpty(SteamMatchmaking.GetLobbyData(__0, PairKey))) return true;
                RemoveRows(__instance, __0.m_SteamID);
                return false;
            }

            // A data update can arrive before the host's create callback or
            // before the guest receives the private ID. Clear any early rows.
            private static bool RememberRoom(ulong id)
            {
                if (!Attempts.Add(id)) return false;
                RemoveRows(LobbiesListManager.Instance, id);
                return true;
            }

            private static void RemoveRows(LobbiesListManager browser, ulong id)
            {
                if (browser == null || browser.listOfLobbies == null) return;
                var rows = browser.listOfLobbies;
                for (int i = rows.Count - 1; i >= 0; --i)
                {
                    var row = rows[i];
                    if (row == null || !row.TryGetComponent<LobbyDataEntry>(out var entry) ||
                        entry.lobbyID.m_SteamID != id) continue;
                    rows.RemoveAt(i);
                    row.SetActive(false);
                    UnityEngine.Object.Destroy(row);
                }
            }
        }
    }
}
