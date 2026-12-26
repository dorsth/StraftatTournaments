using Steamworks;

namespace StraftatTournaments
{
    internal static partial class RankedClient
    {
        internal sealed partial class Handoff
        {
            // Steam sessions are per peer. Either channel can outlive a scene change
            // or a failed UI binding. Do not close Steam's shared transport on exit.
            private Callback<SteamNetworkingMessagesSessionRequest_t> _requests;
            private void ListenForTeammate()
            {
                _requests ??= Callback<SteamNetworkingMessagesSessionRequest_t>.Create(request =>
                {
                    var peer = request.m_identityRemote;
                    ulong sender = peer.GetSteamID64();
                    if ((_voice != null && sender == _voice.Peer && VoiceActive()) ||
                        (_chat != null && sender == _chat.Peer && ChatActive()))
                        SteamNetworkingMessages.AcceptSessionWithUser(ref peer);
                });
            }

            private void ReleaseListener()
            {
                if (_voice != null || _chat != null) return;
                _requests?.Dispose();
                _requests = null;
            }
        }
    }
}
