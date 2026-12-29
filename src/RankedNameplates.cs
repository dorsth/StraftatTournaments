// Straftat Tournaments - a STRAFTAT mod (BepInEx 5).

using System;
using System.Collections;
using Newtonsoft.Json.Linq;
using Steamworks;
using UnityEngine.Networking;

namespace StraftatTournaments
{
    internal static partial class RankedClient
    {
        internal sealed partial class Handoff
        {
            internal static bool CanWarmNameplate => _setup == null;
        }

        private const string TierKey = "dorsth_t_tiers_s0";
        private static ulong _tierLobby, _tierOwner, _lastDuoOwner;
        private static int _lastDuoTier = -1, _duoRevision;
        private static double _duoReadAfter, _soloRetryAfter;
        private static int _duoReadsLeft;
        private static NameplateRanks _sent = NameplateRanks.Missing;
        private static Callback<LobbyDataUpdate_t> _tierUpdates;
        internal static event Action<ulong> MemberTiersChanged;

        private static NameplateRanks OwnRanks(ulong owner) =>
            new(TrialCard(owner)?.Tier ?? -1, _lastDuoOwner == owner ? _lastDuoTier : -1);

        internal static NameplateRanks Nameplate(ulong player)
        {
            ulong id = LobbyState.LobbyId;
            if (id == 0 || player == 0) return NameplateRanks.Missing;
            var ranks = player == LobbyState.Me ? OwnRanks(player) :
                NameplateRanks.Decode(SteamMatchmaking.GetLobbyMemberData(new CSteamID(id), new CSteamID(player), TierKey));
            // A verified report always wins over the cosmetic Steam value for this match.
            if (Handoff.DisplayRank(player, out int tier, out string label) && label != "—")
                ranks = ranks.WithMatch(Handoff.InDuos, tier);
            return ranks;
        }

        internal static void RememberDuo(ulong owner, int tier)
        {
            if (owner == 0 || owner != LobbyState.Me) return;
            _lastDuoTier = tier;
            _lastDuoOwner = owner;
            _duoReadAfter = Now + 300;
            _duoRevision++;
            _duoReadsLeft = 0;
        }

        // Publish only the two tier codes to this Steam lobby when they change.
        internal static void TickNameplates(ulong lobby)
        {
            try
            {
                ulong owner = lobby == 0 ? 0 : LobbyState.Me;
                if (lobby != _tierLobby || owner != _tierOwner)
                {
                    _tierUpdates?.Dispose();
                    _tierUpdates = null;
                    _tierLobby = lobby;
                    if (_lastDuoOwner != owner && owner != 0) _duoReadAfter = 0;
                    _tierOwner = owner;
                    _soloRetryAfter = Now + 3;
                    _duoReadsLeft = 2;
                    _duoRevision++;
                    _sent = NameplateRanks.Missing;
                    if (lobby != 0) _tierUpdates = Callback<LobbyDataUpdate_t>.Create(MemberChanged);
                    RankedEmblems.Refresh();
                }
                if (owner == 0 || lobby == 0) return;
                var ranks = OwnRanks(owner);
                if (ranks.Solo != _sent.Solo || ranks.Duo != _sent.Duo)
                {
                    SteamMatchmaking.SetLobbyMemberData(new CSteamID(lobby), TierKey, ranks.Encode());
                    _sent = ranks;
                    RankedEmblems.Refresh();
                }

                if (LobbyState.InMatch || Returning || Handoff.InPlay) return;
                // The card may never have been opened. Reuse its one startup attempt.
                if (ranks.Solo < 0 && !Reserved && _handoff == null && Handoff.CanWarmNameplate)
                    PrepareMenuCard(owner);

                // One cold read and at most one retry per lobby. Card and match reports
                // supersede an in-flight request. No per-player requests or in-game polling.
                if (_account != owner || _token == null || _expires <= Now + 10 || CardLoading) return;
                // A queue-count login can leave a valid session without a profile.
                // Retry the private read once, without renewing or changing the queue.
                if (ranks.Solo < 0 && Now >= _soloRetryAfter)
                {
                    _soloRetryAfter = double.PositiveInfinity;
                    TournamentPlugin.I.StartCoroutine(ReadCard(owner));
                    return;
                }
                if (_duoReadsLeft == 0 || Now < _duoReadAfter) return;
                _duoReadsLeft--;
                _duoReadAfter = Now + 30;
                TournamentPlugin.I.StartCoroutine(ReadDuoTier(owner, _token, _duoRevision));
            }
            catch (Exception e) { TournamentPlugin.WarnOnce("Ranked.Nameplates", e); }
        }

        private static void MemberChanged(LobbyDataUpdate_t change)
        {
            if (change.m_ulSteamIDLobby == _tierLobby && change.m_ulSteamIDMember != _tierLobby &&
                change.m_ulSteamIDMember != _tierOwner && change.m_bSuccess != 0)
                MemberTiersChanged?.Invoke(change.m_ulSteamIDMember);
        }

        private static IEnumerator ReadDuoTier(ulong owner, string session, int revision)
        {
            using var request = RequestFor("2v2/result/standings", "GET", null);
            request.timeout = 6;
            UnityWebRequestAsyncOperation op;
            try { op = request.SendWebRequest(); }
            catch (Exception) { yield break; }
            yield return op;
            // Steam can change rooms between the last nameplate tick and this completion.
            if (revision != _duoRevision || _tierLobby != LobbyState.LobbyId ||
                session != _token || owner != _account || owner != LobbyState.Me ||
                _expires <= Now || request.result != UnityWebRequest.Result.Success) yield break;
            try
            {
                var board = JObject.Parse(request.downloadHandler.text);
                if (!RankedStandings.SeasonZero(board, true) || board["entries"] is not JArray entries ||
                    board["me"]?.Type != JTokenType.String) yield break;
                foreach (var entry in entries)
                {
                    if (entry is not JObject row || row["name"]?.Type != JTokenType.String ||
                        (string)row["name"] != (string)board["me"]) continue;
                    var card = RankedStandings.ReadCard(row, true);
                    if (card != null && card.Played >= DuoPlayed(owner)) RememberDuo(owner, card.Tier);
                    break;
                }
            }
            catch (Newtonsoft.Json.JsonException) { }
        }
    }
}
