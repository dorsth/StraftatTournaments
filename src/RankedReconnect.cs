using System;
using System.Collections;
using System.Runtime.InteropServices;
using System.Text;
using HeathenEngineering.SteamworksIntegration;
using Newtonsoft.Json.Linq;
using Steamworks;
using UnityEngine;

namespace StraftatTournaments
{
    internal static partial class RankedClient
    {
        internal sealed partial class Handoff
        {
            private const int RecoveryChannel = 0x52443137;
            private readonly RecoveryLink _link;
            private readonly IntPtr[] _messages;
            private double _sendAt;

            // Reuse the original result and find the same peer without a new queue search.
            private Handoff(RecoveryTicket ticket)
            {
                _mode = TestMode.Recover;
                _reporting = ticket.Binding.Length != 0;
                _resume = ticket;
                _peer = ticket.Opponent;
                _host = ticket.Host;
                _pair = MatchLog.Sha(ticket.Checkpoint);
                _link = new RecoveryLink(ticket, _pair);
                _messages = new IntPtr[1];
            }

            internal static bool WaitingForPeer => _handoff?._link != null && !_handoff._started;

            private static JObject MatchFields(string binding, bool second, int cycle)
            {
                var parts = binding.Split('|');
                if (parts.Length != 4) return null;
                var body = new JObject {
                    ["pair"] = parts[0], ["lobby"] = parts[1], ["search"] = parts[2], ["rules"] = parts[3]
                };
                if (second) body["game"] = 2;
                if (cycle > 0) body["cycle"] = cycle;
                return body;
            }

            // Never touches the score delivery queue, initiates login, or runs during ordinary play.
            private IEnumerator Presence(RankedReport game)
            {
                bool waiting = game == null;
                // A Steam signal can precede lobby entry. Stay available until
                // the handoff finishes, is cancelled or reaches its deadline.
                bool Open() => OwnsReport && (waiting ? Current :
                    _setup == this && _loaded && _seenStart && !_finished && _delivery == game);
                var body = waiting ? MatchFields(_resume.Binding, _resume.Second, _resume.Cycle)
                    : MatchFields(game.Binding, _second, game.Cycle);
                if (body == null) yield break;
                var pause = new WaitForSecondsRealtime(20);
                while (Open())
                {
                    if (SessionValid)
                    {
                        using var req = RequestFor(waiting ? "result/waiting" : "result/pulse", "POST", body);
                        req.timeout = 4;
                        UnityEngine.Networking.UnityWebRequestAsyncOperation op = null;
                        try { op = req.SendWebRequest(); }
                        catch (Exception) { /* Missed check-ins leave the match for review. */ }
                        if (op != null) yield return op;
                    }
                    yield return pause;
                }
            }

            private IEnumerator CheckRecovery(string action)
            {
                var body = MatchFields(_resume.Binding, _resume.Second, _resume.Cycle);
                if (body == null) { _failed = true; yield break; }
                body["hostWins"] = _host ? _resume.Mine : _resume.Theirs;
                body["guestWins"] = _host ? _resume.Theirs : _resume.Mine;
                if (action == "resume") body["replacement"] = Id.ToString();
                for (int i = 0; i < 3 && Current; i++)
                {
                    if (!SessionValid) yield return SignIn(Login.Report);
                    if (!Current || !SessionValid) break;
                    var token = _token;
                    using var req = RequestFor("result/" + action, "POST", body);
                    req.timeout = 4;
                    UnityEngine.Networking.UnityWebRequestAsyncOperation op;
                    try { op = req.SendWebRequest(); }
                    catch (Exception) { break; }
                    yield return op;
                    if (!Current) yield break;
                    if (req.responseCode == 401 && token == _token) _token = null;
                    if (req.responseCode == 200)
                    {
                        var state = ReadResult(req)?["state"]?.ToString();
                        if (state == "resumed" || (state == "returning" && action == "return")) yield break;
                    }
                    if (i < 2) yield return new WaitForSecondsRealtime(1 << i);
                }
                Trace("recovery checkpoint not confirmed");
                _failed = true;
            }

            internal static void CancelRecovery()
            {
                if (WaitingForPeer) _handoff._failed = true;
            }

            // Only the client that stayed in this running game gets an automatic
            // attempt. A relaunch or an explicit Leave still requires Recover.
            private IEnumerator WaitAfterDrop(RecoveryTicket point)
            {
                var pause = new WaitForSecondsRealtime(.5f);
                double cutoff = Now + 30;
                while (_ticket == point && Now < cutoff && OwnsReport && _delivery != null)
                {
                    yield return pause;
                    if (_ticket != point || !OwnsReport || Active || Cancelling || _setup != null ||
                        _handoff != null || _delivery == null || _failed) yield break;
                    var lobby = SteamLobby.Instance;
                    if (lobby == null) continue;
                    if (lobby.findingQuickMatchLobby || lobby.isInExplorationMap ||
                        lobby.CurrentLobbyID != 0 && lobby.CurrentLobbyID != Id) yield break;
                    if (Returning || Reserved || !RoomClosed || _delivery.State != "recovering" ||
                        ClientInstance.playerInstances.Count != 0 || RankedLobby.Blocked() != null) continue;
                    if (_originalTransport != null && !RankedLobby.Stopped(_originalTransport)) continue;
                    LobbyData old = _lobby;
                    if (old.IsAMember(new CSteamID(_me))) continue;
                    Recover();
                    if (_handoff?._resume == point)
                    {
                        Trace("automatic recovery after lobby exit");
                        Popup.Hide();
                        if (!Ranked.OpenPanel(lobby))
                            Popup.Say("Ranked 1v1", "Waiting for your opponent. Open Ranked for details.", topClose:true);
                        Ranked.RefreshPanel();
                    }
                    yield break;
                }
            }

            internal static void Recover()
            {
                if (_ticket == null || _handoff != null || Active || Returning || Reserved || !RoomClosed ||
                    RankedLobby.Blocked() != null || ReadyPause != null ||
                    !_ticket.Valid(LobbyState.Me, _ticket.Opponent, _ticket.Pool, Now)) return;
                // A cold start has no queue login. Never carry a token across accounts.
                if (_account != _ticket.Owner) _token = null;
                _account = _ticket.Owner;
                ForgetDeparture();
                _handoff = new Handoff(_ticket);
                _reservedUntil = _ticket.Expires;
                _progress = "Waiting for your previous opponent";
                TournamentPlugin.I.StartCoroutine(_handoff.Run());
            }

            // Both peers send directly to the original Steam identity. Never
            // accept arbitrary sessions, broadcast a lobby ID or touch FishNet.
            private unsafe void Signal(ulong lobby)
            {
                if (Now < _sendAt) return;
                _sendAt = Now + 2;
                var remote = new SteamNetworkingIdentity();
                remote.SetSteamID64(_peer);
                byte[] bytes = Encoding.ASCII.GetBytes(_link.Packet(lobby));
                fixed (byte* data = bytes)
                    SteamNetworkingMessages.SendMessageToUser(ref remote, (IntPtr)data, (uint)bytes.Length,
                        Constants.k_nSteamNetworkingSend_Reliable |
                        Constants.k_nSteamNetworkingSend_AutoRestartBrokenSession, RecoveryChannel);
            }

            private bool ReceivePeer()
            {
                for (int i = 0; i < 8 && SteamNetworkingMessages.ReceiveMessagesOnChannel(RecoveryChannel, _messages, 1) == 1; i++)
                {
                    try
                    {
                        var msg = SteamNetworkingMessage_t.FromIntPtr(_messages[0]);
                        if (msg.m_cbSize <= 0 || msg.m_cbSize > 180 || msg.m_identityPeer.GetSteamID64() != _peer) continue;
                        var packet = Marshal.PtrToStringAnsi(msg.m_pData, msg.m_cbSize);
                        var previous = _link.Challenge;
                        bool accepted = _link.Receive(_peer, packet, Now, out ulong id);
                        if (_link.Challenge != previous) _sendAt = 0;
                        if (!accepted) continue;
                        if (_host) return true;
                        if (!Valid(id) || Attempts.Contains(id)) continue;
                        _lobby = new CSteamID(id);
                        return true;
                    }
                    finally { SteamNetworkingMessage_t.Release(_messages[0]); }
                }
                return false;
            }

            private IEnumerator WaitForPeer()
            {
                if (_reporting) TournamentPlugin.I.StartCoroutine(Presence(null));
                // Match STRAFTH's menu-only session setup. The old lobby has
                // closed, so the saved opponent replaces its membership check.
                using var session = Callback<SteamNetworkingMessagesSessionRequest_t>.Create(request =>
                {
                    var remote = request.m_identityRemote;
                    if (remote.GetSteamID64() == _peer && Current && RankedLobby.Blocked() == null)
                        SteamNetworkingMessages.AcceptSessionWithUser(ref remote);
                });
                var tick = new WaitForSecondsRealtime(0.1f);
                int shown = -1;
                while (Current && RankedLobby.Blocked() == null)
                {
                    int seconds = (int)Math.Ceiling(_resume.Expires - Now);
                    if (shown != seconds)
                    {
                        shown = seconds;
                        _progress = NeedsPeerClock ? "Checking with previous opponent" :
                            $"Waiting for previous opponent   {seconds}s";
                    }
                    try
                    {
                        Signal(0);
                        _peerConfirmed = ReceivePeer();
                    }
                    catch (Exception error)
                    {
                        TournamentPlugin.LogErrorOnce(error);
                        _failed = true;
                    }
                    if (_failed || _peerConfirmed) yield break;
                    yield return tick;
                }
            }

            private bool _peerConfirmed;
        }
    }
}
