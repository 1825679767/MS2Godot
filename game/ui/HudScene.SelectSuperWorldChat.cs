using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// UISelectSuperWorldChatDialog (0x4f58, <see cref="SelectSuperWorldChatController"/>): the super world chat item pick the chat window opens
/// (CUIService::OpenDialog(0x4f58) from UIMessenger, uimessenger.cpp:3984 / :4386), and the chat log's view of the selected super chat item
/// (MyPC FUN_1416639e0) that the SuperWorldChat packet sets (networkservice.cpp:1204).
/// </summary>
public partial class HudScene
{
    SelectSuperWorldChatController selectSuperChat;
    MovieDialog selectSuperChatMovie;

    bool SelectSuperChatOpen => selectSuperChat != null && !selectSuperChat.IsClosed;

    /// <summary>The chat log's super chat hooks over the live session and the bag; undone by the returned action.</summary>
    Action WireSuperChat(Ms2Godot.Net.LiveSession live)
    {
        var items = hudModel.Tables.Items;
        ChatLog.SuperChatItemId = () => live.OwnSuperChatId;
        // Unk_Inventory::FUN_140a5e2e0(MyPC FUN_1416639e0): the bag holds the selected item (the bag itself, with the
        // inventory window closed too)
        ChatLog.HasSuperChatItem = () => live.OwnSuperChatId != 0 && live.FirstItemUid(live.OwnSuperChatId) != 0;
        ChatLog.SuperChatItemFunction = () => items.Get(live.OwnSuperChatId)?.FunctionName ?? "";
        ChatLog.OpenSuperChatDialog = () => OpenSelectSuperWorldChat(live);
        // FUN_141a12380's boxes: the account's confirm switches, SaveGameSettings, the box queue and the bag's selected item
        ChatLog.Community = () => GameOptions.AccountCommunity;
        ChatLog.SaveCommunity = () => GameOptions.Save();
        ChatLog.RegionJp = () => GameOptions.RegionIndex == 1;
        ChatLog.ShowBox = MessageBoxQueue.Show;
        ChatLog.SuperChatBagItem = () => live.OwnSuperChatId is var id and not 0 && live.FirstItemUid(id) is var uid and not 0 ? OwnItemByUid(uid) : null;
        Action changed = ChatLog.SelectDefaultSubjects;     // UIMessengerBrowser::FUN_141a23a70
        live.SuperChatChanged += changed;
        return () =>
        {
            live.SuperChatChanged -= changed;
            ChatLog.SuperChatItemId = () => 0;
            ChatLog.HasSuperChatItem = () => false;
            ChatLog.SuperChatItemFunction = () => "";
            ChatLog.OpenSuperChatDialog = null;
            ChatLog.Community = () => null;
            ChatLog.SaveCommunity = null;
            ChatLog.RegionJp = () => false;
            ChatLog.ShowBox = null;
            ChatLog.SuperChatBagItem = () => null;
        };
    }

    /// <summary>CUIService::OpenDialog(0x4f58): an open dialog stays as it is.</summary>
    void OpenSelectSuperWorldChat(Ms2Godot.Net.LiveSession live)
    {
        if (SelectSuperChatOpen) return;
        if (selectSuperChatMovie != null) { selectSuperChatMovie.Host.Unload(); selectSuperChatMovie.QueueFree(); selectSuperChatMovie = null; }
        var c = new SelectSuperWorldChatController
        {
            // the client's one bag (Unk_Inventory), read with the inventory window closed too
            CategoryItems = () => BagCategory(7),
            HaveCount = (id, rarity) => live?.ItemCount(id, rarity) ?? 0,
            SelectedItemId = () => live?.OwnSuperChatId ?? 0,
            Send = r => live?.SendSuperWorldChat(r),
        };
        c.Unloaded += () => { selectSuperChatMovie?.Host.Unload(); selectSuperChatMovie?.QueueFree(); selectSuperChatMovie = null; };
        selectSuperChat = c;
        selectSuperChatMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        GD.Print($"select super world chat: load={selectSuperChatMovie.Loaded} rows={c.Rows.Count} items={c.SlotItems.Count}");
        uiRoot.AddChild(selectSuperChatMovie);
    }
}
