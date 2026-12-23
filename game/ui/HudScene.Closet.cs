using Godot;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// UIClosetDialog (0x4f76), the wardrobe of saved looks, with its C++ side as <see cref="ClosetDialogController"/>. The character
/// window's closet button toggles it (CUIService::ToggleDialog, shown with feature 0xe3); the live session holds its tabs
/// (<see cref="ClosetTabStore"/>, the server's Wardrobe tabs with the player's edits) and gives it the own item events, and it
/// sends the closet's requests.
/// </summary>
public partial class HudScene
{
    ClosetDialogController closet;                   // from open until the close
    MovieDialog closetMovie;                         // the movie, from open until the unload
    Action unwatchCloset;                            // live subscriptions, cleared on unload or HUD teardown

    bool ClosetOpen => closet != null && !closet.IsClosed;

    /// <summary>The session's closet tabs for this HUD, window open or not: their number is the table's MaxClosetMaxCount, and the
    /// key labels of the closet actions carry their names (UIClosetDialog::TabName, keytable.cpp:1404 and stringtable.cpp:820).</summary>
    void WireClosetTabs()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        live.ClosetTabs.Limit = hudModel.Tables.MaxClosetMaxCount;
        if (hudModel.Keys != null) hudModel.Keys.ClosetTabName = live.ClosetTabs.NameOf;
    }

    /// <summary>UIClosetDialog::RequestById (@0x140be1910) from the scene's shortcut row (uiscenegame.cpp:1590-1599), the window
    /// open or closed: the tab with the shortcut is put on.</summary>
    void ClosetShortcut(long keyId)
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live || !hudModel.HasLocalPlayer) return;
        live.ClosetTabs.RequestById(keyId, live.SelfInBattle,
            () => SystemNoticeText(hudModel.Tables.Common("s_closet_msg_cant_use_when_battle_state") ?? ""), live.SendWardrobe);
    }

    /// <summary>ToggleDialog(0x4f76): an open window closes, a closed one opens (not in the battle state: vfunc_73).</summary>
    void ToggleCloset()
    {
        if (ClosetOpen) { closet.Close(); return; }
        unwatchCloset?.Invoke(); unwatchCloset = null;
        if (closetMovie != null) { closetMovie.Host.Unload(); closetMovie.QueueFree(); closetMovie = null; }
        var live = Ms2Godot.Net.LiveSession.Instance;
        var c = new ClosetDialogController
        {
            Notice = SystemNoticeText,
            // AssignKey (uiclosetdialog.cpp:1338) binds in the same set the tab's key is read from
            KeyLayout = () => Ms2.Ui.KeyTable.PromptPriority,
            InBattle = () => live?.SelfInBattle ?? false,
            // UpdateTab (uiclosetdialog.cpp:827): FindKeyByActionAndPriority(id, FUN_1414319f0()), the pad's key with the pad option on
            KeyName = id => hudModel.Keys is { } k ? k.GetActionKeyName(id, Ms2.Ui.KeyTable.PromptPriority) ?? "" : "",
        };
        if (!c.CanOpen(hudModel)) return;
        Action unwatchLive = null;
        if (live != null)
        {
            c.Send = live.SendWardrobe;
            // UIClosetDialog::OnSave (uiclosetdialog.cpp:1000): CountItemsInLayer of the own worn items
            c.WornCount = layer => Ms2.Ui.Items.WornEquipment.CountInLayer(live.Me.ToPcInfo(live.GameSession?.ServerTime ?? 0), layer,
                hudModel.Tables.Items, hudModel.Tables.ItemModels);
            c.FindOwnedItem = uid =>
            {
                var e = live.Items.Get(uid) ?? live.Me.EquipByUid(uid);
                return e == null ? null : InventoryController.ToItem(e, hudModel.Tables.Items);
            };
            c.Store = live.ClosetTabs;
            Action<int> onTab = c.OnTabReceived;
            Action<long> invalidate = c.InvalidateItem;
            Action<EquipItem> put = e => c.InvalidateItem(e.Uid);
            live.ClosetTabReceived += onTab;
            live.OwnSkinChanged += invalidate;
            live.Me.OwnItemPutOn += put;
            live.Me.OwnItemPutOff += put;
            live.Me.OwnItemTakenOff += invalidate;
            unwatchLive = () =>
            {
                live.ClosetTabReceived -= onTab;
                live.OwnSkinChanged -= invalidate;
                live.Me.OwnItemPutOn -= put;
                live.Me.OwnItemPutOff -= put;
                live.Me.OwnItemTakenOff -= invalidate;
            };
        }
        Action unwatch = () => unwatchLive?.Invoke();
        unwatchCloset = unwatch;
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            unwatch();
            if (unwatchCloset == unwatch) unwatchCloset = null;
            m.Host.Unload(); m.QueueFree();
            if (closetMovie == m) closetMovie = null;
            if (closet == c) closet = null;
        };
        closet = c;
        closetMovie = m;
        uiRoot.AddChild(m);
    }

    /// <summary>The live run's closet step: opens the closet and answers a save or a put on of the open tab; false when it
    /// did not open. The send is the real one (the request packet goes to the server).</summary>
    internal bool ClosetScripted(string action)
    {
        if (!ClosetOpen) ToggleCloset();
        if (!ClosetOpen) return false;
        switch (action)
        {
            case "save": closet.OnSave(); return true;
            case "puton": closet.OnPutOn(); return true;
            case "rename": closet.OnTabMenu(); return true;
            case "inputkey": closet.OnInputKey(); return true;
            default: return true;
        }
    }
}
