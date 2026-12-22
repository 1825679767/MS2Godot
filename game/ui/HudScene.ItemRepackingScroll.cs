using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2Godot.Ui;

/// <summary>
/// The repacking scroll window UIItemRePackingScrollDialog (0x4f11) as <see cref="ItemRepackingScrollDialogController"/>, fed
/// by the ItemRepackage packets. Live only: the server opens it (type 0) after the scroll's item use.
/// </summary>
public partial class HudScene
{
    ItemRepackingScrollDialogController itemRepackingScroll;   // from open until the close
    MovieDialog itemRepackingScrollMovie;                      // the movie, from open until the unload
    Action unwatchItemRepackingScroll;

    bool ItemRepackingScrollOpen => itemRepackingScroll != null && !itemRepackingScroll.IsClosed;

    /// <summary>
    /// OnRePackingScrollPacket (@0x140f62020, uiitemrepackingscrolldialog.cpp), the dialog's RecvOp entry: type 0 opens the
    /// window while it is shut and the scroll is held (the scroll uid set first); types 2 and 3 go to the loaded window only.
    /// </summary>
    void WatchItemRepackingScroll()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        void On(ItemRepackPacket p, Maple2.PacketLib.Tools.ByteReader r)
        {
            if (ItemRepackingScrollOpen)
            {
                if (p.Type == 0) return;
                itemRepackingScroll.OnPacket(p, r, held => ItemReader.ReadBodyCopy(r, held, live.GameProfile));
                return;
            }
            if (p.Type == 0 && ScrollItem(live, p.ScrollUid) != null) OpenItemRepackingScroll(live, p.ScrollUid);
        }
        live.ItemRepackReceived += On;
        unwatchItemRepackingScroll = () =>
        {
            live.ItemRepackReceived -= On;
            if (ItemRepackingScrollOpen) itemRepackingScroll.Close();
            itemRepackingScroll = null;
            if (itemRepackingScrollMovie != null) { itemRepackingScrollMovie.Host.Unload(); itemRepackingScrollMovie.QueueFree(); itemRepackingScrollMovie = null; }
        };
    }

    /// <summary>CUIService::OpenDialog(0x4f11): the movie loads, and its OnLoadComplete reads the scroll's row.</summary>
    void OpenItemRepackingScroll(Ms2Godot.Net.LiveSession live, long scrollUid)
    {
        if (itemRepackingScrollMovie != null) { itemRepackingScrollMovie.Host.Unload(); itemRepackingScrollMovie.QueueFree(); itemRepackingScrollMovie = null; }
        var c = new ItemRepackingScrollDialogController
        {
            ScrollUid = scrollUid,
            Send = live.SendItemRepack,
            FindItem = uid => ScrollItem(live, uid),
            CountItem = BagCountOf,
            ServerTime = () => live.ServerTime,
            PlayerName = () => hudModel.ShownSelfName ?? "",
            // the client reads into the shared CItem; here the inventory's record is replaced and redraws (FUN_141999e00)
            Store = item => { if (item?.Record is { } record && live.Items.Get(item.Uid) != null) live.Items.Apply(new ItemMessage.Update(item.Uid, record)); },
            ShiftHeld = () => Input.IsKeyPressed(Key.Shift),
        };
        c.NoticeText += SystemNoticeText;
        c.ChatLine += (text, kind) => ChatLog.AddSystemLine(text, kind);
        c.Unloaded += () =>
        {
            itemRepackingScrollMovie?.Host.Unload(); itemRepackingScrollMovie?.QueueFree(); itemRepackingScrollMovie = null;
        };
        itemRepackingScroll = c;
        BindBoxAnswers();
        itemRepackingScrollMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        GD.Print($"item repacking scroll: load={itemRepackingScrollMovie.Loaded}");
        uiRoot.AddChild(itemRepackingScrollMovie);
    }

    // ---- the scripted live run's hooks ----------------------------------------------------------------------------------

    /// <summary>The window is open with its movie loaded.</summary>
    public bool ItemRepackingScrollOpenScripted() => ItemRepackingScrollOpen && itemRepackingScrollMovie?.Loaded == true;

    /// <summary>The bag item <paramref name="uid"/> dropped on the window's slot (FUN_140f62be0).</summary>
    public bool ItemRepackingScrollDropScripted(long uid)
    {
        if (!ItemRepackingScrollOpenScripted()) return false;
        itemRepackingScroll.Drop(uid);
        return true;
    }

    /// <summary>A movie command as the movie raises it (onRePacking, notifyslotuse).</summary>
    public bool ItemRepackingScrollCallScripted(params object[] call)
    {
        if (!ItemRepackingScrollOpenScripted()) return false;
        itemRepackingScrollMovie.Player.External?.Invoke(itemRepackingScrollMovie.Host.Id, call);
        return true;
    }

    /// <summary>The window's state for the run's log: open and the item.</summary>
    public (bool Open, long Target) ItemRepackingScrollStateScripted() =>
        ItemRepackingScrollOpen ? (true, itemRepackingScroll.Target?.Uid ?? 0) : default;

    /// <summary>The window closed as its close button closes it.</summary>
    public void ItemRepackingScrollCloseScripted() { if (ItemRepackingScrollOpen) itemRepackingScroll.RequestClose(); }
}
