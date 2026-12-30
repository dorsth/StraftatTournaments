// Straftat Tournaments - a STRAFTAT mod (BepInEx 5).

using System;
using System.Collections;
using Newtonsoft.Json.Linq;
using UnityEngine.Networking;

namespace StraftatTournaments
{
    internal static partial class RankedClient
    {
        // Share Steam login with My card. Never write a leaderboard response to
        // the matchmaking reply slot or start a search to get a session.
        internal static IEnumerator LoadBoard(ulong owner, Func<bool> open, Action<RankedStandings, string> done, bool teams = false)
        {
            bool Visible() => open() && LobbyState.Me == owner && !Reserved && !Returning && OfferUntil <= 0;
            bool SignedIn() => _account == owner && _token != null && _expires > Now;
            bool CanLogin() => !Active && !Cancelling && _handoff == null;
            const string login = "Sign in to Steam and retry.";
            const string unavailable = "Leaderboard unavailable. Try again in a moment.";
            if (!Visible()) yield break;
            if (owner == 0) { done(null, login); yield break; }
            bool canRenew = SignedIn();
            RankedStandings board = null;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (!SignedIn() && CanLogin() && !_signingIn)
                {
                    _token = null;
                    _account = owner;
                    yield return SignIn(Login.Profile);
                }
                while (Visible() && _signingIn) yield return null;
                if (!Visible()) yield break;
                if (!SignedIn()) { done(null, login); yield break; }

                var session = _token;
                using var request = RequestFor(teams ? "2v2/result/standings" : "result/standings", "GET", null);
                request.timeout = 8;
                UnityWebRequestAsyncOperation task = null;
                try { task = request.SendWebRequest(); }
                catch (Exception) { }
                if (task == null) { done(null, unavailable); yield break; }
                yield return task;
                if (!Visible()) yield break;
                if (_account != owner || session != _token) { done(null, login); yield break; }
                // Only replay a read that crossed expiry or had its existing token rejected.
                if (request.responseCode == 401 || (request.responseCode == 200 && _expires <= Now))
                {
                    if (CanLogin())
                    {
                        _token = null;
                        if (attempt == 0 && canRenew) continue;
                    }
                    done(null, login);
                    yield break;
                }
                if (request.result != UnityWebRequest.Result.Success)
                {
                    done(null, request.responseCode == 404 ? "Leaderboard unavailable." :
                        request.responseCode == 403 ? "This account does not have access." : unavailable);
                    yield break;
                }
                try { board = RankedStandings.Read(JObject.Parse(request.downloadHandler.text), teams); }
                catch (Newtonsoft.Json.JsonException) { }
                break;
            }
            if (board == null || board.Mine.Played < (teams ? DuoPlayed(owner) : TrialCard(owner)?.Played ?? 0))
            {
                done(null, unavailable);
                yield break;
            }
            if (!teams) Handoff.StoreCard(owner, board.Mine);
            else RememberDuo(owner, board.Mine.Tier);
            done(board, null);
        }
    }
}
