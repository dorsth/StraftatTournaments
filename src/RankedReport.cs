// Straftat Tournaments - a STRAFTAT mod (BepInEx 5).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace StraftatTournaments
{
    // One object per match, including a rematch. The caller supplies a monotonic clock and
    // the current account. No Unity, Steam, session tokens or network I/O here.
    internal sealed class RankedReport
    {
        internal sealed class Attempt
        {
            internal readonly string Event;
            internal readonly IReadOnlyDictionary<string, object> Body;

            internal Attempt(string kind, Dictionary<string, object> fields)
            {
                Event = kind;
                Body = new System.Collections.ObjectModel.ReadOnlyDictionary<string, object>(fields);
            }
        }

        private readonly string account, pair, lobby, search, rules;
        private readonly int target;
        private readonly bool host, second;
        internal bool IsDuo { get; }
        private string teamRounds = "";
        private bool started, acknowledged, stopped, refreshed;
        private const int MaxAttempts = 5;
        private string terminal;
        private string departure;
        private int hostWins, guestWins, attempts;
        private readonly Queue<(int h,int g)> rounds = new Queue<(int,int)>();
        private int lastHost = -1, lastGuest = -1;
        private Attempt flight;
        private double retryAt, timeoutAt;
        internal string State { get; private set; } = "idle";
        // Match references only. A recovered game always uses the current Steam session.
        internal string Binding => string.Join("|", pair, lobby, search, rules);
        internal int Cycle { get; private set; }

        internal RankedReport(string account, bool host, string pair, string lobby, string search,
                              int target, string playlist, string swapper, bool second = false)
        {
            Guid id;
            ulong steamLobby;
            if (string.IsNullOrEmpty(account) || !Guid.TryParseExact(pair, "D", out id) ||
                !Guid.TryParseExact(search, "D", out id) || lobby == null || lobby.Length != 18 ||
                !ulong.TryParse(lobby, NumberStyles.None, CultureInfo.InvariantCulture, out steamLobby) ||
                (target != 2 && target != 6) || string.IsNullOrEmpty(playlist) || playlist.Contains("|") ||
                string.IsNullOrEmpty(swapper) || swapper.Contains("|"))
                throw new ArgumentException("Incomplete match binding");
            this.account = account;
            this.host = host;
            this.second = second;
            this.pair = pair;
            this.lobby = lobby;
            this.search = search;
            this.target = target;
            string input = pair + "|" + lobby + "|1v1|" + target + "|" + playlist + "|" + swapper;
            using (var digest = SHA256.Create())
                rules = BitConverter.ToString(digest.ComputeHash(Encoding.UTF8.GetBytes(input)))
                    .Replace("-", "").ToLowerInvariant();
        }

        // Team order belongs to the Worker roster, independent of the lobby owner.
        internal RankedReport(string account, string pair, string lobby, string search, string rules, string seed = "")
        {
            if (string.IsNullOrEmpty(account) || !Guid.TryParseExact(pair, "D", out _) ||
                !Guid.TryParseExact(search, "D", out _) || lobby?.Length != 18 ||
                !ulong.TryParse(lobby, NumberStyles.None, CultureInfo.InvariantCulture, out _) || rules?.Length != 64)
                throw new ArgumentException("Incomplete team match binding");
            IsDuo = true;
            if (seed == null || seed.Length > 10) throw new ArgumentException("Invalid team checkpoint");
            foreach (char winner in seed)
            {
                if (winner == '1') hostWins++;
                else if (winner == '2') guestWins++;
                else throw new ArgumentException("Invalid team round");
            }
            if (Math.Max(hostWins, guestWins) >= 6) throw new ArgumentException("Completed team checkpoint");
            teamRounds = seed;
            this.account = account;
            this.pair = pair;
            this.lobby = lobby;
            this.search = search;
            this.rules = rules;
            target = 6;
        }

        // Store at most eleven winners locally. Never fill a gap by guessing a round.
        internal bool ObserveTeams(int a, int b, bool final = false)
        {
            if (!IsDuo || !started || stopped || terminal != null || a < 0 || b < 0 ||
                Math.Max(a,b) > target || (final && Math.Max(a,b) != target)) return false;
            if (a != hostWins || b != guestWins)
            {
                if (Math.Max(hostWins,guestWins) == target || a < hostWins || b < guestWins ||
                    a+b != hostWins+guestWins+1) return false;
                teamRounds += a > hostWins ? "1" : "2";
                hostWins = a;
                guestWins = b;
            }
            if (final) terminal = "finish";
            return true;
        }

        private RankedReport(RankedReport first)
        {
            account = first.account;
            pair = first.pair;
            lobby = first.lobby;
            search = first.search;
            rules = first.rules;
            target = first.target;
            host = first.host;
            second = true;
        }

        internal RankedReport Rematch() => !IsDuo && !second && State == "agreed" ? new RankedReport(this) : null;

        internal bool Start(bool rulesAgreed, bool authorized)
        {
            if (started || stopped || terminal != null || !rulesAgreed || !authorized) return false;
            started = true;
            State = "starting";
            return true;
        }

        // Keep the original result after both users confirm the replacement
        // lobby and the game independently reads back the saved scoreboard.
        internal bool Resume(bool transferred, int savedHost, int savedGuest, int mine, int theirs, int cycle = 0)
        {
            if (IsDuo || started || stopped || terminal != null || !transferred ||
                Math.Min(savedHost,savedGuest) < 0 || Math.Max(savedHost,savedGuest) >= target ||
                (host ? mine : theirs) != savedHost || (host ? theirs : mine) != savedGuest) return false;
            lastHost = savedHost;
            lastGuest = savedGuest;
            Cycle = cycle + 1;
            started = acknowledged = true;
            State = "playing";
            return true;
        }

        // Queue only complete round changes, in order. At most eleven
        // snapshots can precede a first-to-six finish, including 0-0.
        internal bool Round(int mine, int theirs)
        {
            if (IsDuo || !started || stopped || terminal != null || Math.Min(mine,theirs)<0 ||
                Math.Max(mine,theirs)>=target) return false;
            int h = host ? mine : theirs, g = host ? theirs : mine;
            if (lastHost < 0 ? h+g != 0 : h < lastHost || g < lastGuest || h+g != lastHost+lastGuest+1)
                return false;
            rounds.Enqueue((h,g));
            lastHost = h;
            lastGuest = g;
            return true;
        }

        internal bool Suspend()
        {
            if (!started || stopped || terminal != null) return false;
            Stop("suspended");
            return true;
        }

        // A manual refresh can ask for a stored result without resending it.
        internal bool CheckReceipt()
        {
            bool lookup = State == "idle" && terminal == null;
            bool refresh = stopped && (terminal == "finish" || terminal == "receipt") &&
                           (State == "pending" || State == "unconfirmed");
            if (!lookup && !refresh) return false;
            ResetAttempts();
            stopped = false;
            terminal = "receipt";
            State = "checking";
            return true;
        }

        // Pass the verified final scoreboard only. Normalize by role once,
        // before a menu transition can change player ordering or the host.
        internal bool Finish(int mine, int theirs)
        {
            if (IsDuo || !started || stopped || terminal != null || Math.Max(mine, theirs) != target ||
                Math.Min(mine, theirs) < 0 || mine == theirs) return false;
            int h = host ? mine : theirs, g = host ? theirs : mine;
            if (lastHost >= 0 && (h < lastHost || g < lastGuest || h+g != lastHost+lastGuest+1))
                return false;
            hostWins = h;
            guestWins = g;
            terminal = "finish";
            return true;
        }

        internal void Disconnect(string evidence = null)
        {
            // Leaving after a final score is normal, including Queue Again.
            if (stopped || terminal != null) return;
            terminal = "interrupt";
            departure = evidence;
            if (!IsDuo) ResetAttempts();
        }

        private void ResetAttempts()
        {
            flight = null;
            attempts = 0;
            refreshed = false;
            retryAt = 0;
        }

        // Called only after the transport has established a fresh session.
        // The original account, attempt budget and scores stay bound.
        internal bool SessionRenewed(string currentAccount)
        {
            if (stopped || State != "sign-in required") return false;
            if (currentAccount != account) { Stop("account changed"); return false; }
            refreshed = true;
            State = "retrying";
            return true;
        }

        private void Stop(string state)
        {
            stopped = true;
            flight = null;
            State = state;
        }

        private void Retry(double now)
        {
            flight = null;
            if (attempts >= MaxAttempts) { Stop("unconfirmed"); return; }
            retryAt = now + (1 << (attempts - 1));
            State = "retrying";
        }

        internal Attempt Poll(double now, string currentAccount, bool sessionValid = true)
        {
            if (stopped) return null;
            if (currentAccount != account) { Stop("account changed"); return null; }
            if (flight != null)
            {
                if (now >= timeoutAt) Retry(now);
                return null;
            }
            if (State == "sign-in required" || now < retryAt) return null;
            string kind = (terminal == "interrupt" && !IsDuo) || terminal == "receipt" ? terminal :
                !started ? null : !acknowledged ? "start" : rounds.Count > 0 ? "round" : terminal;
            if (kind == null) return null;
            if (!sessionValid)
            {
                if (refreshed) Stop("unconfirmed");
                else State = "sign-in required";
                return null;
            }

            var fields = new Dictionary<string, object> {
                {"pair", pair}, {"lobby", lobby}, {"search", search}, {"rules", rules}
            };
            if (second) fields.Add("game", 2);
            if (kind == "interrupt" && Cycle > 0) fields.Add("cycle", Cycle);
            if (kind == "interrupt" && departure != null && lastHost >= 0)
            {
                fields.Add("departure", departure);
                fields.Add("hostWins", lastHost);
                fields.Add("guestWins", lastGuest);
            }
            if (IsDuo && (kind == "finish" || kind == "interrupt"))
            {
                fields.Add("rounds", teamRounds);
                if (kind == "finish")
                {
                    fields.Add("team1", hostWins);
                    fields.Add("team2", guestWins);
                }
                else fields.Add("departure", departure == "self" ? "self" : "unknown");
            }
            else if (kind == "round" || kind == "finish")
            {
                var (h,g) = kind == "round" ? rounds.Peek() : (hostWins,guestWins);
                fields.Add("hostWins", h);
                fields.Add("guestWins", g);
            }
            attempts++;
            timeoutAt = now + 5;
            flight = new Attempt(kind, fields);
            return flight;
        }

        internal void Reply(Attempt sent, double now, int status, string state)
        {
            // Each attempt has its own identity, even on retry of identical data.
            if (sent == null || !ReferenceEquals(flight, sent) || stopped) return;
            if (status == 401 && !refreshed && attempts < MaxAttempts)
            {
                flight = null;
                State = "sign-in required";
                return;
            }
            if (status == 0 || status == 408 || status == 429 || status >= 500 ||
                ((sent.Event == "finish" || sent.Event == "round") && status == 409 && state == "awaiting-start"))
            {
                Retry(now);
                return;
            }
            if (status != 200) { Stop("rejected"); return; }
            if (sent.Event == "interrupt" && state == "recovering") { Stop(state); return; }
            if (state == "incomplete" || state == "disputed") { Stop(state); return; }
            // A start retry can return pending if the opponent finished while
            // the first acknowledgement was lost. Our final score is still due.
            if (sent.Event == "start" && (state == "bound" || state == "playing" || state == "pending"))
            {
                acknowledged = true;
                ResetAttempts();
                State = state;
                return;
            }
            if (sent.Event == "round" && (state == "waiting" || state == "saved"))
            {
                rounds.Dequeue();
                ResetAttempts();
                State = state;
                return;
            }
            // Pending means the server has our score. Only a second independent
            // submission can settle it. The client never calculates an award.
            if ((sent.Event == "finish" || sent.Event == "receipt") && (state == "pending" || state == "agreed"))
                Stop(state);
            else Stop("unconfirmed");
        }
    }
}
