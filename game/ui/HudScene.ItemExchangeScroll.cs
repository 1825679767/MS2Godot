using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2Godot.Ui;

/// <summary>
/// The exchange scroll window UIItemExchangeScrollDialog (0x4f14) as <see cref="ItemExchangeScrollDialogController"/>: the
/// ItemExchangeScroll item use opens it on the scroll (@0x140d21b90), the ItemExchange packets feed the loaded window.
/// </summary>
public partial class HudScene
{
    ItemExchangeScrollDialogController itemExchangeScroll;   // from open until the close
    MovieDialog itemExchangeScrollMovie;                     // the movie, from open until the unload
    Action unwatchItemExchangeScroll;

    bool ItemExchangeScrollOpen => itemExchangeScroll != null && !itemExchangeScroll.IsClosed;

    /// <summary>UIItemExchangeScrollDialog::vfunc_79 (@0x140f51360), the dialog's RecvOp entry: the loaded window only.</summary>
    void WatchItemExchangeScroll()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        void On(ItemExchangePacket p)
        {
            if (ItemExchangeScrollOpen) itemExchangeScroll.OnPacket(p);
        }
        live.ItemExchangeReceived += On;
        unwatchItemExchangeScroll = () =>
        {
            live.ItemExchangeReceived -= On;
            if (ItemExchangeScrollOpen) itemExchangeScroll.Close();
            itemExchangeScroll = null;
            UnloadItemExchangeScroll();
        };
    }

    void UnloadItemExchangeScroll()
    {
        if (itemExchangeScrollMovie == null) return;
        itemExchangeScrollMovie.Host.Unload();
        itemExchangeScrollMovie.QueueFree();
        itemExchangeScrollMovie = null;
    }

    /// <summary>The use handler's SetScrollItem and CUIService::OpenDialog(0x4f14): the movie loads, and its OnLoadComplete
    /// reads the scroll's row. Offline the window opens on the bag item with no sends.</summary>
    void OpenItemExchangeScroll(Item scroll)
    {
        if (scroll == null) return;
        UnloadItemExchangeScroll();
        var live = Ms2Godot.Net.LiveSession.Instance;
        var c = new ItemExchangeScrollDialogController
        {
            IsGms2 = live?.GameProfile.IsGms2 == true,
            ScrollUid = scroll.Uid,
            Send = p => live?.SendItemExchangeScroll(p),
            FindItem = uid => live != null ? ScrollItem(live, uid) : uid == scroll.Uid ? scroll : null,
            CountById = BagCountUnlocked,   // GetItemCountByFilter with m_extra 1 (uiitemexchangescrolldialog.cpp:266, :343, :400, :418)
            CountByTag = BagCountOfTag,
            Money = () => hudModel.HasLocalPlayer ? hudModel.Player.Mesos : 0,
            SaleRate = id => live?.ExchangeScrollSales.Rate(id) ?? 0,
            BuildLevel = () => ChatLog?.GmLevel() ?? 0,
            PlayerName = () => hudModel.ShownSelfName ?? "",
            ShiftHeld = () => Input.IsKeyPressed(Key.Shift),
        };
        c.NoticeText += SystemNoticeText;
        c.Unloaded += UnloadItemExchangeScroll;
        itemExchangeScroll = c;
        BindBoxAnswers();
        itemExchangeScrollMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        GD.Print($"item exchange scroll: load={itemExchangeScrollMovie.Loaded} row={c.Row?.Id ?? 0} type={c.Row?.Type ?? 0}");
        uiRoot.AddChild(itemExchangeScrollMovie);
    }

    // ---- the scripted live run's hooks ----------------------------------------------------------------------------------

    /// <summary>The window is open with its movie loaded.</summary>
    public bool ItemExchangeScrollOpenScripted() => ItemExchangeScrollOpen && itemExchangeScrollMovie?.Loaded == true;

    /// <summary>A movie command as the movie raises it (onOk with a count).</summary>
    public bool ItemExchangeScrollCallScripted(params object[] call)
    {
        if (!ItemExchangeScrollOpenScripted()) return false;
        itemExchangeScrollMovie.Player.External?.Invoke(itemExchangeScrollMovie.Host.Id, call);
        return true;
    }

    /// <summary>The window's state for the run's log: open, the row, its type, the target and the ok button.</summary>
    public (bool Open, int Row, int Type, long Target, bool Ok) ItemExchangeScrollStateScripted() =>
        ItemExchangeScrollOpen ? (true, itemExchangeScroll.Row?.Id ?? 0, itemExchangeScroll.Row?.Type ?? 0, itemExchangeScroll.TargetUid, itemExchangeScroll.OkEnabled) : default;

    /// <summary>The window closed as its close button closes it.</summary>
    public void ItemExchangeScrollCloseScripted() { if (ItemExchangeScrollOpen) itemExchangeScroll.RequestClose(); }
}
