using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2Godot.Ui;

/// <summary>
/// The limit break window UIUnlimitedEnchantDialog (0x4f97) as <see cref="UnlimitedEnchantDialogController"/>, fed by the
/// LimitBreak packets (OnLimitBreak @0x14173f1a0). The inventory's onClickUnlimitedEnchant (uiinventorydialog.cpp:910) begins
/// the talk script 10 of npc 0xa7eb82 without the npc, then opens it; the NPC talk's open-dialog action opens it too. Live only.
/// </summary>
public partial class HudScene
{
    UnlimitedEnchantDialogController unlimitedEnchant;   // from open until the close
    MovieDialog unlimitedEnchantMovie;                   // the movie, from open until the unload
    Action unwatchUnlimitedEnchant;

    bool UnlimitedEnchantOpen => unlimitedEnchant != null && !unlimitedEnchant.IsClosed;

    /// <summary>OnLimitBreak: the loaded window only (FUN_141b1ea70(0x4f97)).</summary>
    void WatchUnlimitedEnchant()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        void On(LimitBreakPacket p, Maple2.PacketLib.Tools.ByteReader r)
        {
            if (UnlimitedEnchantOpen) unlimitedEnchant.OnPacket(p, r);
        }
        live.LimitBreakReceived += On;
        unwatchUnlimitedEnchant = () =>
        {
            live.LimitBreakReceived -= On;
            if (UnlimitedEnchantOpen) unlimitedEnchant.Close();
            unlimitedEnchant = null;
            UnloadUnlimitedEnchant();
        };
    }

    void UnloadUnlimitedEnchant()
    {
        if (unlimitedEnchantMovie == null) return;
        unlimitedEnchantMovie.Host.Unload();
        unlimitedEnchantMovie.QueueFree();
        unlimitedEnchantMovie = null;
    }

    void OpenUnlimitedEnchant()
    {
        if (UnlimitedEnchantOpen) return;
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) { GD.Print("unlimited enchant: needs the live session"); return; }
        UnloadUnlimitedEnchant();
        var table = hudModel.Tables.Items;
        var c = new UnlimitedEnchantDialogController
        {
            FirstItem = TakeItemToChange(),
            Send = live.SendLimitBreak,
            FindItem = uid => ItemEnchantDialogController.FindHeld(uid, live.Items.Get, live.Me.Equips, table),
            BagItems = cat => BagItemsOf(live, cat, table),
            WornItems = () => ItemEnchantDialogController.WornLayerItems(live.Me.Equips, table, hudModel.Tables.ItemModels),
            CountByTag = tag => (int)Ms2.Ui.Shop.ShopController.CountItemsByTag(live.Items.All, table, tag, itemUse.Error, 0),
            Profile = live.GameProfile,
            Store = item => StoreRemade(live, item),
            LowerCutGlobalY = () => World.NpcTalk.Current?.LowerCutGlobalY ?? -1,
            IllustGlobalX = () => World.NpcTalk.Current?.IllustGlobalX ?? -1,
        };
        c.NoticeText += SystemNoticeText;
        c.InventoryRefresh += InventoryButtonsAndFlags;
        c.TalkEnd += live.EndTalkMode0;   // vfunc_67: SendNpcTalkMode0
        c.Unloaded += UnloadUnlimitedEnchant;
        unlimitedEnchant = c;
        BindBoxAnswers();
        unlimitedEnchantMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        GD.Print($"unlimited enchant: load={unlimitedEnchantMovie.Loaded}");
        uiRoot.AddChild(unlimitedEnchantMovie);
    }

    /// <summary>onClickUnlimitedEnchant (uiinventorydialog.cpp:910-918): the script 10 of npc 0xa7eb82 begins without the npc and
    /// the window opens; with no script nothing opens. (FUN_140856820(npc, kind): the client's locals there name the two the
    /// other way round.)</summary>
    void InventoryUnlimitedEnchant()
    {
        if (GivesItem(unlimitedEnchant, uid => unlimitedEnchant.Pick(uid))) return;
        long item = ChangeItem;
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live?.BeginScriptTalk?.Invoke(0xa7eb82, 10) == true) OpenChange(UnlimitedEnchantDialogController.Name, "", item);
        else GD.Print("inventory: onclickunlimitedenchant has no talk script");
    }

    // ---- the scripted live run's hooks ----------------------------------------------------------------------------------

    /// <summary>The window is open with its movie loaded.</summary>
    public bool UnlimitedEnchantOpenScripted() => UnlimitedEnchantOpen && unlimitedEnchantMovie?.Loaded == true;

    /// <summary>The inventory's button as the player clicks it.</summary>
    public void UnlimitedEnchantInventoryScripted() => InventoryUnlimitedEnchant();

    /// <summary>A movie command as the movie raises it (onSelect uid, onEnchant uid, onRetry uid).</summary>
    public bool UnlimitedEnchantCallScripted(params object[] call)
    {
        if (!UnlimitedEnchantOpenScripted()) return false;
        unlimitedEnchantMovie.Player.External?.Invoke(unlimitedEnchantMovie.Host.Id, call);
        return true;
    }

    /// <summary>The window's state for the run's log: open, the bag's count, the target, the preview's limit break level, the fee.</summary>
    public (bool Open, int Items, long Target, int PreviewLevel, long Fee) UnlimitedEnchantStateScripted() =>
        UnlimitedEnchantOpen ? (true, unlimitedEnchant.Items.Count, unlimitedEnchant.Target?.Uid ?? 0, unlimitedEnchant.Preview?.UnlimitedEnchantLevel ?? 0, unlimitedEnchant.Fee) : default;

    /// <summary>The window closed as its close button closes it.</summary>
    public void UnlimitedEnchantCloseScripted() { if (UnlimitedEnchantOpen) unlimitedEnchant.Close(); }
}
