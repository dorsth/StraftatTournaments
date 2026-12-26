using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using HarmonyLib;
using HeathenEngineering.DEMO;
using HeathenEngineering.SteamworksIntegration;
using Steamworks;
using TMPro;
using UnityEngine;

namespace StraftatTournaments
{
    internal static partial class RankedClient
    {
        internal sealed partial class Handoff
        {
            private const int ChatChannel = 0x52435431; // RCT1, separate from recovery
            private static bool _chatReady;
            private static Action<LobbyChatUILogic, LobbyChatMsg> _display;
            private static AccessTools.FieldRef<LobbyChatUILogic, TMP_InputField> _input;
            private static ulong _chatLobby;
            private static readonly Color TeamBlue = new Color(.41f, .76f, 1f);
            private byte[] _teamLine;
            private LobbyChatUILogic _chatUI;
            private TeamChannel _chat;
            private TMP_InputField _field;
            private TextMeshProUGUI _label;
            private TextMeshProUGUI _allHint;
            private Vector2 _inset;
            private RectTransform _viewport;
            private bool _all;
            private bool _bound;
            private Color _originalText;
            private bool _originalTags;
            private const int SwitchWidth = 140;
            private bool _openAll;

            private static KeyCode AllChatKey
            {
                get
                {
                    var key = TournamentPlugin.AllChatKey.Value;
                    // Never hijack submit, cancel, the menu or the tournament panel.
                    return key is KeyCode.Return or KeyCode.KeypadEnter or KeyCode.Escape or KeyCode.F2
                        or KeyCode.LeftControl or KeyCode.RightControl || key == TournamentPlugin.PanelKey.Value
                        ? KeyCode.None : key;
                }
            }

            private static string AllChatHelp => AllChatKey == KeyCode.None
                ? "Set an All chat key in Ranked." : $"Press {AllChatKey} for all chat.";

            // Keep MatchChat's network checks, focus timing, Enter submit and Escape.
            // Change only the single Return check that opens its own input box.
            private static IEnumerable<CodeInstruction> OpenKeys(IEnumerable<CodeInstruction> instructions)
            {
                var getKey = typeof(Input).GetMethod(nameof(Input.GetKeyDown), new[] { typeof(KeyCode) });
                bool enter = false;
                int found = 0;
                foreach (var op in instructions)
                {
                    if (enter && op.Calls(getKey))
                    {
                        yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Ldarg_0);
                        op.operand = typeof(Handoff).GetMethod(nameof(OpenChat), BindingFlags.Static | BindingFlags.NonPublic);
                        found++;
                    }
                    enter = op.LoadsConstant((int)KeyCode.Return);
                    yield return op;
                }
                if (found != 1) throw new InvalidOperationException("Unexpected chat open controls");
            }

            private static bool OpenChat(KeyCode key, MatchChat chat)
            {
                bool enter = Input.GetKeyDown(key);
                if (!enter)
                {
                    var shortcut = AllChatKey;
                    if (shortcut == KeyCode.None || !Input.GetKeyDown(shortcut)) return false;
                }
                var field = chat.inputLine;
                // A shortcut pressed while typing is just text. Enter submits to the chosen channel.
                if (field == null || field.gameObject.activeSelf || field.isFocused) return enter;
                var room = ChatRoom;
                if ((room == null || !room._bound) && !NeedsTeamChat()) return enter;
                if (room == null || field != room._field || !room.ChatActive())
                {
                    Popup.Say("Team chat", "Chat unavailable. Check team assignments.", topClose:true);
                    return false;
                }
                if (!enter && (!Application.isFocused || Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) ||
                    PauseManager.Instance == null || PauseManager.Instance.pause || Panel.IsOpen ||
                    UnityEngine.EventSystems.EventSystem.current?.currentSelectedGameObject?.GetComponent<TMP_InputField>()?.isFocused == true))
                    return false;
                // Choose once when opening. A private draft stays private across the final round.
                bool openAll = room._finished ? enter : !enter;
                if (!openAll && room._chat == null)
                {
                    string hint = AllChatHelp;
                    Popup.Say("No teammate", hint, topClose:true);
                    return false;
                }
                room.DeselectChannel(null);
                room._all = false;
                room._openAll = openAll;
                room.SelectChannel(null);
                return true;
            }

            private static Handoff ChatRoom => _setup;
            private static bool NeedsTeamChat() => InDuos;

            private void ToggleChannel()
            {
                if (!ChatActive() || _chat == null || !_field.isFocused || _label == null || !_label.gameObject.activeSelf) return;
                _all = !_all;
                DrawChannel();
            }

            private void DrawChannel()
            {
                _label.text = _all ? "All chat" : "Team";
                _label.color = _all ? Color.white : TeamBlue;
                bool showShortcut = _all == _finished;
                _allHint.gameObject.SetActive(showShortcut);
                float inset = 80;
                if (showShortcut)
                {
                    var key = AllChatKey;
                    _allHint.text = _finished
                        ? (key == KeyCode.None ? "Click for team" : $"[{key}] Team chat")
                        : (key == KeyCode.None ? "Click for all" : $"[{key}] All chat");
                    _allHint.color = _finished ? TeamBlue : Color.white;
                    float left = _finished ? 70f : 49f;
                    _allHint.rectTransform.offsetMin = new Vector2(left, 0);
                    inset = Mathf.Max(SwitchWidth, left + 7f + _allHint.preferredWidth);
                    _allHint.rectTransform.offsetMax = new Vector2(inset - 5, 0);
                }
                _label.rectTransform.offsetMax = new Vector2(inset, _viewport == null ? 22 : 0);
                if (_viewport != null) _viewport.offsetMin = _inset + new Vector2(inset, 0);
                if (_field.textComponent != null)
                {
                    _field.textComponent.overrideColorTags = true;
                    _field.textComponent.color = _label.color;
                }
            }

            internal static void ApplyTeamChat(Harmony h)
            {
                var ui = typeof(LobbyChatUILogic);
                _input = AccessTools.FieldRefAccess<LobbyChatUILogic, TMP_InputField>("inputField");
                _display = (Action<LobbyChatUILogic, LobbyChatMsg>)AccessTools.Method(ui, "HandleChatMessage")
                    .CreateDelegate(typeof(Action<LobbyChatUILogic, LobbyChatMsg>));
                h.Patch(AccessTools.Method(ui, "OnSendChatMessage"),
                    transpiler: new HarmonyMethod(typeof(Handoff), nameof(ChatTransport)));
                h.Patch(AccessTools.Method(typeof(MatchChat), "Update"),
                    transpiler: new HarmonyMethod(typeof(Handoff), nameof(OpenKeys)));
                h.Patch(AccessTools.Method(typeof(HeathenEngineering.SteamworksIntegration.UI.BasicChatMessage),
                    "Initialize", new[] { typeof(LobbyChatMsg) }),
                    postfix: new HarmonyMethod(typeof(Handoff), nameof(TintChat)));
                _chatReady = true;
            }

            // Only the locally delivered teammate packet is blue. Public text cannot claim a channel.
            private static void TintChat(LobbyChatMsg __0, TextMeshProUGUI ___message)
            {
                var room = ChatRoom;
                if (room == null || !room._bound || ___message == null || (ulong)__0.lobby != room.Id ||
                    __0.type != EChatEntryType.k_EChatEntryTypeChatMsg) return;
                ___message.overrideColorTags = true;
                ___message.color = room._teamLine != null && ReferenceEquals(__0.data, room._teamLine)
                    ? TeamBlue : Color.white;
            }

            // Change just the final delivery call. Keep native trimming, spam limits, filtering and input clearing.
            private static IEnumerable<CodeInstruction> ChatTransport(IEnumerable<CodeInstruction> instructions)
            {
                var send = typeof(LobbyData).GetMethod("SendChatMessage", new[] { typeof(string) });
                int found = 0;
                foreach (var op in instructions)
                {
                    if (op.Calls(send))
                    {
                        op.operand = typeof(Handoff).GetMethod(nameof(RouteChat), BindingFlags.Static | BindingFlags.NonPublic);
                        found++;
                    }
                    yield return op;
                }
                if (found != 1) throw new InvalidOperationException("Unexpected chat submission path");
            }

            private static bool RouteChat(ref LobbyData lobby, string text)
            {
                var room = ChatRoom;
                // A late submit in a disconnected ranked room must never become ordinary lobby chat.
                try
                {
                    if (!NeedsTeamChat() && (room == null || !room._bound) &&
                        (_chatLobby == 0 || (ulong)lobby != _chatLobby)) return lobby.SendChatMessage(text);
                    if (room == null || (ulong)lobby != room.Id || !room.ChatActive()) return false;
                    bool all = room._all;
                    room._all = false;
                    room.DeselectChannel(null);
                    if (all) return lobby.SendChatMessage(text);
                    return room._chat != null && room.SendTeam(text);
                }
                catch (Exception e) { TournamentPlugin.WarnOnce("Ranked.ChatSend", e); return false; }
            }

            private bool ChatActive() => ChatRoom == this && _verifiedTeams && !_failed &&
                _bound && LobbyState.LobbyId == Id && LobbyState.Me == _me &&
                _chatUI != null && _field != null && _input(_chatUI) == _field;

            private void OpenTeamChat()
            {
                _chatLobby = Id;
                try
                {
                    // A duplicate UI destroyed on lobby rebuild can clear the game's static Instance.
                    // Resolve the surviving component once at setup, never in the receive loop.
                    _chatUI = _menu != null && _menu.lobbyManager != null
                        ? _menu.lobbyManager.GetComponent<LobbyChatUILogic>() : null;
                    if (_chatUI == null) _chatUI = LobbyChatUILogic.Instance;
                    if (!_chatReady || !_verifiedTeams || _chatUI == null || _input(_chatUI) == null)
                        throw new InvalidOperationException("Chat unavailable");
                    _field = _input(_chatUI);
                    _chat = new TeamChannel(_roster, _me, DuoGame, Id);
                    if (_chat != null) ListenForTeammate();
                    _field.onSelect.AddListener(SelectChannel);
                    _field.onDeselect.AddListener(DeselectChannel);
                    _bound = true;
                    if (_field.isFocused) SelectChannel(null);
                    if (_chat != null) TournamentPlugin.I.StartCoroutine(ReceiveTeam());
                }
                catch (Exception e)
                {
                    CloseTeamChat();
                    TournamentPlugin.WarnOnce("Ranked.ChatOpen", e);
                    Popup.Say("Ranked 2v2", "Team chat unavailable.", topClose:true);
                }
            }

            private void CloseTeamChat()
            {
                _bound = false;
                _openAll = _all = false;
                _chat = null;
                try
                {
                    ReleaseListener();
                    if (_field != null)
                    {
                        _field.onSelect.RemoveListener(SelectChannel);
                        _field.onDeselect.RemoveListener(DeselectChannel);
                        _field.SetTextWithoutNotify("");
                        DeselectChannel(null);
                    }
                    if (_label != null) UnityEngine.Object.Destroy(_label.gameObject);
                    _label = null;
                }
                catch (Exception e) { TournamentPlugin.WarnOnce("Ranked.ChatClose", e); }
            }

            private void SelectChannel(string draft)
            {
                if (!ChatActive()) return;
                if (_label == null)
                {
                    _label = UI.Label(_field.transform, "", Mathf.Clamp(_field.pointSize, 12, 14), TeamBlue,
                        TextAlignmentOptions.MidlineLeft, false);
                    _label.raycastTarget = true;
                    _label.gameObject.AddComponent<ChatSwitch>().Toggle = ToggleChannel;
                    _allHint = UI.Label(_label.rectTransform, "", 13, Color.white,
                        TextAlignmentOptions.MidlineLeft, false);
                    _allHint.raycastTarget = true;
                    var hint = _allHint.rectTransform;
                    hint.anchorMin = Vector2.zero;
                    hint.anchorMax = Vector2.up;
                    _label.gameObject.SetActive(false);
                }
                if (!_label.gameObject.activeSelf)
                {
                    if (_field.textComponent != null)
                    {
                        _originalText = _field.textComponent.color;
                        _originalTags = _field.textComponent.overrideColorTags;
                    }
                    _all = _openAll;
                    _openAll = false;
                    _viewport = _field.textViewport == _field.transform ? null : _field.textViewport;
                    var rt = _label.rectTransform;
                    rt.anchorMin = _viewport == null ? Vector2.up : Vector2.zero;
                    rt.anchorMax = Vector2.up;
                    rt.offsetMin = new Vector2(3, 0);
                    if (_viewport != null) _inset = _viewport.offsetMin;
                }
                DrawChannel();
                _label.gameObject.SetActive(true);
            }

            private void DeselectChannel(string _)
            {
                if (_label == null || !_label.gameObject.activeSelf) return;
                if (_field != null && _field.textComponent != null)
                {
                    _field.textComponent.color = _originalText;
                    _field.textComponent.overrideColorTags = _originalTags;
                }
                if (_viewport != null) _viewport.offsetMin = _inset;
                _viewport = null;
                _label.gameObject.SetActive(false);
            }

            private unsafe bool SendTeam(string text)
            {
                var data = _chat.Pack(text);
                if (data == null) { _chatUI.FakeChatMessage("Use plain text for team chat."); return false; }
                var peer = new SteamNetworkingIdentity();
                peer.SetSteamID64(_chat.Peer);
                fixed (byte* bytes = data)
                {
                    var result = SteamNetworkingMessages.SendMessageToUser(ref peer, (IntPtr)bytes, (uint)data.Length,
                        Constants.k_nSteamNetworkingSend_Reliable | Constants.k_nSteamNetworkingSend_AutoRestartBrokenSession,
                        ChatChannel);
                    if (result != EResult.k_EResultOK)
                    {
                        _chatUI.FakeChatMessage("Team message not sent.");
                        return false;
                    }
                }
                ShowTeam(_me, text);
                return true;
            }

            private void ShowTeam(ulong sender, string text)
            {
                _teamLine = Encoding.UTF8.GetBytes(text);
                try
                {
                    _display(_chatUI, new LobbyChatMsg
                    {
                        lobby = _lobby, sender = UserData.Get(sender), type = EChatEntryType.k_EChatEntryTypeChatMsg,
                        receivedTime = DateTime.Now, data = _teamLine
                    });
                }
                finally { _teamLine = null; }
            }

            private IEnumerator ReceiveTeam()
            {
                var handles = new IntPtr[4];
                var buffer = new byte[TeamChannel.MaxBytes];
                var tick = new WaitForSecondsRealtime(.1f);
                var channel = _chat;
                while (ChatRoom == this && channel != null && _chat == channel)
                {
                    try
                    {
                        if (LobbyState.LobbyId == Id)
                        {
                            int count = SteamNetworkingMessages.ReceiveMessagesOnChannel(ChatChannel, handles, handles.Length);
                            for (int i = 0; i < count; i++)
                            {
                                try
                                {
                                    var msg = SteamNetworkingMessage_t.FromIntPtr(handles[i]);
                                    ulong sender = msg.m_identityPeer.GetSteamID64();
                                    if (sender != _chat.Peer || msg.m_cbSize <= TeamChannel.Header ||
                                        msg.m_cbSize > buffer.Length || !ChatActive()) continue;
                                    Marshal.Copy(msg.m_pData, buffer, 0, msg.m_cbSize);
                                    var text = _chat.Read(sender, buffer, msg.m_cbSize, Time.realtimeSinceStartupAsDouble);
                                    if (text != null) ShowTeam(sender, FilterSystem.FilterString(text, true, 500));
                                }
                                catch (Exception e) { TournamentPlugin.WarnOnce("Ranked.ChatLine", e); }
                                finally { SteamNetworkingMessage_t.Release(handles[i]); }
                            }
                        }
                    }
                    catch (Exception e) { CloseTeamChat(); TournamentPlugin.WarnOnce("Ranked.ChatReceive", e); }
                    yield return tick;
                }
            }
        }
    }

    // Keep focus on the native input. A Selectable button would deselect it before the click.
    internal sealed class ChatSwitch : MonoBehaviour, UnityEngine.EventSystems.IPointerDownHandler
    {
        internal Action Toggle;
        public void OnPointerDown(UnityEngine.EventSystems.PointerEventData e)
        {
            if (e.button == UnityEngine.EventSystems.PointerEventData.InputButton.Left) Toggle?.Invoke();
        }
    }
}
