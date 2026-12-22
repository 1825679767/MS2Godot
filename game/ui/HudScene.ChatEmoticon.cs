using System;
using System.Linq;
using Godot;
using Ms2.Ui;
using Ms2.Ui.ChatEmoticons;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The chat emoticon dialog: UIChatEmoticonDialog (0x4f80, movie uichatemoticondialog) over the live session's
/// CChatEmoticonCli. The messenger's eventChatEmoticonOpen toggles it (uimessenger.cpp:4058); a pick is handed to the
/// messenger windows (NotifyChatEmoticonSelected); the messenger sends ChatSticker modes 3, 5 and 6 through the chat window's SendSticker (live session only; offline nothing is sent).
/// Offline the state is empty (no packs owned) and nothing is sent.
/// The group messenger windows use the same dialog, state and send: eventChatEmoticonOpen, ChatSticker 4/5/6, and the preview.
/// ChatStamp 4 (the answer to a group window's ChatSticker 4) reaches that window's SendEmoticonImage.
/// The shop button / shop tab (-2) opens UIMeratMarketDialog (0x4ec1) on tab 1, category 0x9dd0.
/// </summary>
public partial class HudScene
{
    ChatEmoticonDialogController chatEmoticon;
    MovieDialog chatEmoticonMovie;
    Action toggleChatEmoticon;
    ChatEmoticonLink chatEmoticonLink;
    ChatEmoticonState offlineChatEmoticons;
    bool chatEmoticonFixture;           // --chatemoticon-fixture: every pack owned, offline

    bool ChatEmoticonOpen => chatEmoticonMovie != null && chatEmoticon?.IsClosed == false;

    ChatEmoticonState ChatEmoticonStateOf()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live != null)
        {
            // the session's state lives on over a language switch: its table is the one of this scene's language
            live.ChatEmoticons.Table = hudModel.Tables.ChatEmoticonData;
            return live.ChatEmoticons;
        }
        if (offlineChatEmoticons != null) return offlineChatEmoticons;
        var s = offlineChatEmoticons = new ChatEmoticonState(hudModel.Tables.ChatEmoticonData);
        if (chatEmoticonFixture)
        {
            foreach (var e in s.Table.Emoticons) if (s.FindGroup(e.GroupId) == null) s.AddGroup(e.GroupId, long.MaxValue);
        }
        return s;
    }

    /// <summary>The messenger hooks (state, toggle, send) and the state's window events; the dialog itself is built on open.</summary>
    void HookChatEmoticon()
    {
        toggleChatEmoticon = ToggleChatEmoticon;
        ChatLog.ToggleEmoticonDialog = toggleChatEmoticon;
        ChatLog.ChatEmoticons = ChatEmoticonStateOf();
        ChatLog.IsEmoticonUsable = id => id > 0 && ChatLog.ChatEmoticons.IsEmoticonUsable((uint)id);   // CChatEmoticonCli::IsEmoticonUsable
        chatEmoticonLink?.Unhook();
        chatEmoticonLink = new ChatEmoticonLink(ChatLog.ChatEmoticons,
            key => MessageBoxQueue.ShowMessageBox(hudModel.Tables.Common(key) ?? "", 0, null, ""),
            (window, flag, id) =>
            {
                foreach (var (_, c) in messengers) if (c.Name == window) c.TypeEmoticon(flag, id);
            },
            ChatEmoticonAdded,
            (window, id) => groupBrowser?.FindWindowByName(window)?.SendEmoticonImage(id));   // OnEmoticonSentInGroupMessenger
        chatEmoticonLink.Hook();
        ChatEmoticon();
        chatEmoticon.Attach();     // the dialog is registered with the scene: packs added while closed are marked new
    }

    /// <summary>ChatStamp mode 2's notice (chatemoticoncli.cpp:221-239): the reward notify's icon notice
    /// (<see cref="RewardNotifyController.OnChatEmoticonAdded"/>), then ShowSystemNotice(text, 0, 1): the system text's
    /// type 0 line and the same text as a chat line of kind 0x14.</summary>
    void ChatEmoticonAdded(int itemId)
    {
        string msg = EnsureRewardNotify().OnChatEmoticonAdded(itemId);
        if (msg == null || SystemText == null) return;
        SystemText.ShowMessage(msg, 0, 0);
        ChatLog.AddSystemLine(msg, TalkKind.SystemNotice);
    }

    void UnhookChatEmoticon()
    {
        if (ReferenceEquals(ChatLog.ToggleEmoticonDialog, toggleChatEmoticon)) ChatLog.ToggleEmoticonDialog = null;
        chatEmoticonLink?.Unhook();   // the live state outlives this scene
        chatEmoticonLink = null;
        chatEmoticon?.Detach();
    }

    void ChatEmoticon()
    {
        if (chatEmoticon != null) return;
        var live = Ms2Godot.Net.LiveSession.Instance;
        var t = hudModel.Tables;
        var c = chatEmoticon = new ChatEmoticonDialogController(ChatEmoticonStateOf())
        {
            CurrentMessenger = () => ChatLog.GetCurrentName(),   // PostEmoticonSelected: GetState()->GetCurrentName() (uichatemoticondialog.cpp:504)
            CommonText = id => MessageBoxData.Common(id),
            QueueOccurrence = (kind, arg) => Ms2.Ui.Guide.GuideManager.Current?.QueueOccurrence(kind, arg),
            OpenShop = OpenMeratMarketCategory,
            Send = p =>
            {
                if (live != null) live.SendTalk(p);
                else GD.Print($"chat emoticon: {p.GetType().Name} not sent (offline)");
            },
        };
        c.Selected = (name, id) =>
        {
            foreach (var (_, m) in messengers) m.OnChatEmoticonSelected(name, id);
            foreach (var (_, g) in groupWindows) g.OnChatEmoticonSelected(name, id);
        };   // NotifyChatEmoticonSelected
        c.Unloaded += () =>
        {
            chatEmoticonMovie?.Host.Unload();
            chatEmoticonMovie?.QueueFree();
            chatEmoticonMovie = null;
        };
    }

    /// <summary>CUIService::ToggleDialog(0x4f80): the messenger's eventChatEmoticonOpen.</summary>
    void ToggleChatEmoticon()
    {
        if (ChatEmoticonOpen) chatEmoticon.Close();
        else OpenChatEmoticon();
    }

    void OpenChatEmoticon()
    {
        ChatEmoticon();
        if (chatEmoticonMovie != null) { chatEmoticonMovie.Host.Unload(); chatEmoticonMovie.QueueFree(); chatEmoticonMovie = null; }
        chatEmoticonMovie = new MovieDialog(assets, chatEmoticon, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(chatEmoticonMovie);
    }
}
