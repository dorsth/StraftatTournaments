using System;
using System.Collections;
using System.Runtime.InteropServices;
using HarmonyLib;
using Steamworks;
using UnityEngine;

namespace StraftatTournaments
{
    internal static partial class RankedClient
    {
        internal sealed partial class Handoff
        {
            private const int VoiceChannel = 0x52564331; // RVC1, separate from text and recovery
            private static bool _voiceReady;
            private static ulong _lastVoiceLobby;
            private TeamVoiceBuffer _voice;
            private ClientInstance _speaker;
            private GameObject _voiceObject;
            private AudioSource _output;
            private AudioClip _clip;

            internal static void ApplyTeamVoice(Harmony h)
            {
                // Lobby and in-round recorders both call their own FishNet server writer.
                // Keep microphone capture and native push-to-talk/toggle settings as-is.
                foreach (var type in new[] { typeof(ClientInstance), typeof(FirstPersonController) })
                {
                    void Hook(string name, string handler)
                    {
                        var method = AccessTools.DeclaredMethod(type, name, new[] { typeof(byte[]) });
                        if (method == null || method.ReturnType != typeof(void) || method.IsStatic)
                            throw new MissingMethodException(type.Name, name);
                        h.Patch(method, prefix: new HarmonyMethod(typeof(Handoff), handler));
                    }
                    Hook("RpcWriter___Server_PlayVoiceChat_3345084894", nameof(SendRankedVoice));
                    Hook("RpcWriter___Observers_PlayVoiceChatObservers_3345084894", nameof(AllowNativeVoice));
                    Hook("RpcLogic___PlayVoiceChatObservers_3345084894", nameof(AllowNativeVoice));
                }
                _voiceReady = true;
                // The game's sidebar uses IsTalking separately from voice playback.
                h.Patch(AccessTools.DeclaredMethod(typeof(VoiceChatUIObject), "Update", Type.EmptyTypes),
                    prefix: new HarmonyMethod(typeof(Handoff), nameof(ShowRankedSpeaker)));
            }

            private static bool ShowRankedSpeaker(VoiceChatUIObject __instance)
            {
                var room = _setup ?? _handoff;
                if (room == null || !room.Duo || room._finished) return true;
                var player = __instance.playerClientInstance;
                if (!player) return true; // Native Update removes orphaned rows.
                ulong id = player.PlayerSteamID;
                // Reuse the verified voice peer instead of scanning the roster for every row every frame.
                if (id != 0 && (id == room._me || (room._verifiedTeams && room._voice != null &&
                    id == room._voice.Peer))) return true;
                var group = __instance.canvasGroup;
                if (group && group.alpha != 0f) group.alpha = 0f;
                return false;
            }

            // Also cover the gap between teardown and the old Steam lobby actually closing.
            private static bool AllowNativeVoice()
            {
                if (!InDuos) return _lastVoiceLobby == 0 || LobbyState.LobbyId != _lastVoiceLobby;
                // Only this room's results screen can restore the native send, relay and playback.
                var room = _setup;
                return room != null && room._finished && room.CurrentVoiceRoom();
            }

            private bool CurrentVoiceRoom() => _setup == this && Duo && _verifiedTeams && !_failed &&
                _menu != null && _menu == SteamLobby.Instance &&
                _menu.CurrentLobbyID == Id && _account == _me && LobbyState.Me == _me;

            private bool VoiceActive() => !_finished && _voice != null && CurrentVoiceRoom();

            private static unsafe bool SendRankedVoice(FishNet.Object.NetworkBehaviour __instance, byte[] __0)
            {
                if (AllowNativeVoice()) return true;
                try
                {
                    var room = _setup;
                    if (room == null || !__instance.IsOwner || !room.VoiceActive() || Settings.Instance == null ||
                        !Settings.Instance.enableVoiceChat) return false;
                    var stream = room._voice;
                    int length = stream.Pack(__0);
                    if (length == 0) return false;
                    var peer = new SteamNetworkingIdentity();
                    peer.SetSteamID64(stream.Peer);
                    fixed (byte* data = stream.Outgoing)
                    {
                        // Late audio is useless. Never retry via the game's lobby broadcast.
                        var result = SteamNetworkingMessages.SendMessageToUser(ref peer, (IntPtr)data, (uint)length,
                            Constants.k_nSteamNetworkingSend_UnreliableNoNagle |
                            Constants.k_nSteamNetworkingSend_AutoRestartBrokenSession, VoiceChannel);
                        if (result != EResult.k_EResultOK && !room._sendWarned)
                        {
                            room._sendWarned = true;
                            Trace("Team voice send unavailable: " + result);
                        }
                    }
                }
                catch (Exception e) { TournamentPlugin.WarnOnce("Ranked.VoiceSend", e); }
                return false;
            }

            private bool _sendWarned;

            private void OpenTeamVoice()
            {
                try
                {
                    if (!_voiceReady || !_verifiedTeams)
                        throw new InvalidOperationException("Team session unavailable");
                    _voice = new TeamVoiceBuffer(_roster, _me, DuoGame, Id);
                    ListenForTeammate();
                    TournamentPlugin.I.StartCoroutine(ReceiveVoice(_voice));
                }
                catch (Exception e)
                {
                    CloseTeamVoice();
                    TournamentPlugin.WarnOnce("Ranked.VoiceOpen", e);
                    Popup.Say("Ranked 2v2", "Team voice unavailable.", topClose:true);
                }
            }

            private void CloseTeamVoice()
            {
                _voice?.Clear();
                _voice = null;
                ReleaseListener();
                _speaker = null;
                ReleasePlayback();
            }

            private void ReleasePlayback()
            {
                if (_output != null && _output.isActiveAndEnabled) _output.Stop();
                if (_clip != null) UnityEngine.Object.Destroy(_clip);
                if (_voiceObject != null) UnityEngine.Object.Destroy(_voiceObject);
                _output = null;
                _clip = null;
                _voiceObject = null;
            }

            private bool Audible(TeamVoiceBuffer stream)
            {
                if (!VoiceActive() || Settings.Instance == null || !Settings.Instance.enableVoiceChat ||
                    Settings.Instance.voiceChatVolume <= 0 || ClientInstance.playerInstances == null) return false;
                if (_speaker == null || _speaker.PlayerSteamID != stream.Peer ||
                    !ClientInstance.playerInstances.TryGetValue(_speaker.PlayerId, out var active) || active != _speaker)
                {
                    _speaker = null;
                    foreach (var player in ClientInstance.playerInstances.Values)
                        if (player != null && player.PlayerSteamID == stream.Peer) { _speaker = player; break; }
                }
                // Native lobby mute is also what PlayerValues copies to the in-round player.
                return _speaker != null && _speaker.voiceChatSource != null && !_speaker.voiceChatSource.mute;
            }

            private void StartPlayback(TeamVoiceBuffer stream)
            {
                _voiceObject = new GameObject("Ranked teammate voice");
                UnityEngine.Object.DontDestroyOnLoad(_voiceObject);
                _output = _voiceObject.AddComponent<AudioSource>();
                _output.playOnAwake = false;
                _output.loop = true;
                _output.spatialBlend = 0f;
                _output.dopplerLevel = 0f;
                _output.volume = Settings.Instance.voiceChatVolume;
                _clip = AudioClip.Create("Team voice", TeamVoiceBuffer.Rate, 1, TeamVoiceBuffer.Rate, true, stream.Read);
                _output.clip = _clip;
            }

            private IEnumerator ReceiveVoice(TeamVoiceBuffer stream)
            {
                var handles = new IntPtr[8];
                double next = 0, playingUntil = 0;
                while (_setup == this && _voice == stream)
                {
                    double now = Time.realtimeSinceStartupAsDouble;
                    if (now >= next)
                    {
                        next = now + .01;
                        try { PollVoice(stream, handles, now, ref playingUntil); }
                        catch (Exception e)
                        {
                            CloseTeamVoice();
                            TournamentPlugin.WarnOnce("Ranked.VoiceReceive", e);
                        }
                    }
                    yield return null;
                }
            }

            private void PollVoice(TeamVoiceBuffer stream, IntPtr[] handles, double now, ref double playingUntil)
            {
                int count = SteamNetworkingMessages.ReceiveMessagesOnChannel(VoiceChannel, handles, handles.Length);
                if (count == 0 && playingUntil == 0) return;
                try
                {
                    // A disabled source stops playback. Drop buffered speech and let the
                    // next fresh packet restart it, without forcing the source back on.
                    bool ready = _output != null && _output.isActiveAndEnabled;
                    if (playingUntil > 0 && (!ready || now >= playingUntil))
                    {
                        if (ready) _output.Stop();
                        stream.Clear();
                        playingUntil = 0;
                    }
                    if (!ready && (_output != null || count == 0)) return;
                    bool audible = Audible(stream);
                    if (_output != null)
                    {
                        if (!audible && !_output.mute) stream.Clear();
                        if (_output.mute != !audible) _output.mute = !audible;
                        if (audible && _output.volume != Settings.Instance.voiceChatVolume)
                            _output.volume = Settings.Instance.voiceChatVolume;
                    }
                    if (!audible || count == 0) return;
                    long receivedAfter = (long)SteamNetworkingUtils.GetLocalTimestamp() - 500000L;
                    for (int i = 0; i < count; i++)
                    {
                        var msg = SteamNetworkingMessage_t.FromIntPtr(handles[i]);
                        ulong sender = msg.m_identityPeer.GetSteamID64();
                        if (sender != stream.Peer || (long)msg.m_usecTimeReceived < receivedAfter ||
                            msg.m_cbSize <= TeamVoiceBuffer.Header || msg.m_cbSize > stream.Incoming.Length ||
                            msg.m_pData == IntPtr.Zero) continue;
                        Marshal.Copy(msg.m_pData, stream.Incoming, 0, msg.m_cbSize);
                        int length = stream.Unpack(sender, msg.m_cbSize);
                        if (length == 0 || SteamUser.DecompressVoice(stream.Incoming, (uint)length,
                            stream.Decoded, (uint)stream.Decoded.Length, out uint bytes, TeamVoiceBuffer.Rate)
                            != EVoiceResult.k_EVoiceResultOK || bytes == 0 || (bytes & 1) != 0 ||
                            bytes > stream.Decoded.Length) continue;
                        if (_output == null)
                        {
                            if (_voiceObject != null || _clip != null) ReleasePlayback();
                            StartPlayback(stream);
                            if (!_output.isActiveAndEnabled) return;
                        }
                        stream.Enqueue((int)bytes);
                        if (playingUntil == 0) _output.Play();
                        playingUntil = now + 1;
                    }
                }
                finally
                {
                    for (int i = 0; i < count; i++) SteamNetworkingMessage_t.Release(handles[i]);
                }
            }
        }
    }
}
