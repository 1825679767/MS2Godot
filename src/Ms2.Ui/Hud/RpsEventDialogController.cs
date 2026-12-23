using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The rock paper scissors event window, UIRpsEventDialog (client/ms2/uirpseventdialog.cpp, 0x140e82350-0x140e84a60; UI id 0x4f5f, movie
/// uirpseventdialog) over <see cref="RpsBoard"/>. OnLoadComplete (@0x140e82740) listens to the user values 0x708 (plays) and 0x709 (received
/// rewards), the listeners come off in the close (vfunc_67 @0x140e825a0), and with the held event calls the movie's init (@0x140e83370):
/// rewardInfos {index, cond, received, items {itemID, itemRank, itemCount, itemPiece, iconPath}}, isOpenBanner, currentPlayCount. A value change
/// and the DailyReset packet (OnPacketRefresh) call updateInfo (@0x140e83a30) with {index, received} per row. The movie's callbacks:
/// onOpenBanner (three checks with the notices 0xcfd, 0xcff, 0xcfe, then Microgame u16 0), onCloseBanner (a box with the banner close text
/// while the banner is open), onReward(index) (RequestReward), getTooltipItem(item, rank) (an item tooltip by id).
/// The close request (vfunc_71 @0x140e82e40) asks the s_rpsevent_ask_close box while the banner is open; its "askClose" answer 0 closes.
/// <see cref="RpsBoard.BannerOpen"/> and the open banner checks are the owner's hooks over the own player (its banner state, its action key's
/// current action); the closing of the dialog by the event's end (GameEventRpsCli::vfunc_6 @0x140ce5990) is the held context's removal.
/// </summary>
public sealed class RpsEventDialogController : UiController
{
    public const int UiId = 0x4f5f;
    /// <summary>The string ids: the three open banner notices, the banner close text.</summary>
    public const int NoticeNotAvailable = 0xcfd, NoticeCannotStart = 0xcff, NoticeNotReady = 0xcfe, BannerCloseText = 0xd0c;

    public override string Movie => "uirpseventdialog";
    protected override bool TweenEnabled => true;   // UIRpsEventDialog ctor: SetTweenEnabled(1) (uirpseventdialog.cpp:172)
    protected override string EntityMethod => "init";
    /// <summary>GetTypeName.</summary>
    public override string TypeName => "RpsEventDialog";

    readonly RpsBoard board;
    bool bannerOpen;                    // m_178
    bool listening;

    public RpsEventDialogController(RpsBoard board) { this.board = board; }
    public RpsBoard Board => board;

    /// <summary>FUN_141275260(id, 1, 1): a system notice of a common string.</summary>
    public Action<string> Notice = _ => { };
    /// <summary>FUN_140d73c60 / ShowMessageBox: a box shown.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>UIRpsEventDialog::vfunc_67 (@0x140e825a0, uirpseventdialog.cpp:195): close while in StateBanner (0x3b) returns to StateIdle.</summary>
    public Action CloseInBannerState = () => { };
    /// <summary>Optional owner handler for the onCloseBanner confirmation box (tag "bannerClose"); when null, opens via ShowBox.</summary>
    public Action CloseBannerBox;

    /// <summary>The rows the last init sent and the updateInfo calls since (scripted runs and tests).</summary>
    public int RowCount { get; private set; }
    public int UpdateCount { get; private set; }

    /// <summary>m_178: whether the movie was last told the banner is open.</summary>
    public bool IsBannerOpen => bannerOpen;

    /// <summary>OnLoadComplete (@0x140e82740): the two user value listeners, then init with the held event.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (board.Values != null && !listening)
        {
            board.Values.RegisterListener(RpsBoard.PlayCountType, OnVariableChanged);
            board.Values.RegisterListener(RpsBoard.ReceivedType, OnVariableChanged);
            listening = true;
        }
        if (board.Event() is not { } e) return;
        bannerOpen = false;
        Init(e);
    }

    /// <summary>vfunc_67 (@0x140e825a0, uirpseventdialog.cpp:189-197): the listeners come off, banner state leaves to idle, then UIDialog's close.</summary>
    public override void Close()
    {
        Unlisten();
        CloseInBannerState();
        base.Close();
    }

    void Unlisten()
    {
        if (!listening) return;
        board.Values.UnregisterListener(RpsBoard.PlayCountType, OnVariableChanged);
        board.Values.UnregisterListener(RpsBoard.ReceivedType, OnVariableChanged);
        listening = false;
    }

    bool Ready => !IsClosed && Host?.Entity != null;

    /// <summary>GetItemIconPath (@0x140e83120): the item's icon path, "" without an id or data.</summary>
    string IconPath(int itemId) =>
        itemId == 0 || Model.Tables.Items.Get(itemId) is not { } d ? "" : d.IconPath ?? "";

    /// <summary>FUN_140e83370 (@0x140e83370): the movie's init.</summary>
    void Init(RpsEvent e)
    {
        if (!Model.HasLocalPlayer || !Ready) return;
        var received = board.Received();
        var rows = new List<object>(e.Rewards.Count);
        for (int i = 0; i < e.Rewards.Count; i++)
        {
            var reward = e.Rewards[i];
            var items = new List<object>(reward.Items.Count);
            foreach (var entry in reward.Items)
            {
                if (Model.Tables.Items.Get(entry.ItemId) is not { } data) break;     // MS2_ASSERT(210), the row keeps the items before it
                items.Add(Host.Obj(("itemID", (uint)entry.ItemId), ("itemRank", entry.Rank), ("itemCount", (uint)entry.Count),
                                   ("itemPiece", data.IsPieceItem), ("iconPath", IconPath(entry.ItemId))));
            }
            rows.Add(Host.Obj(("index", i), ("cond", reward.Count), ("received", received.Contains(i)), ("items", items)));
        }
        RowCount = rows.Count;
        Host.Invoke(Host.Entity, "init", Host.Obj(("rewardInfos", rows), ("isOpenBanner", bannerOpen), ("currentPlayCount", board.PlayCount())));
    }

    /// <summary>FUN_140e83a30 (@0x140e83a30): updateInfo, the rows' received flags and the play count.</summary>
    public void Refresh()
    {
        if (board.Event() is not { } e || !Model.HasLocalPlayer || !Ready) return;
        var received = board.Received();
        var rows = new List<object>(e.Rewards.Count);
        for (int i = 0; i < e.Rewards.Count; i++) rows.Add(Host.Obj(("index", i), ("received", received.Contains(i))));
        UpdateCount++;
        Host.Invoke(Host.Entity, "updateInfo", Host.Obj(("rewardInfos", rows), ("isOpenBanner", bannerOpen), ("currentPlayCount", board.PlayCount())));
    }

    /// <summary>OnGameEventVariableChanged (@0x140e84350).</summary>
    void OnVariableChanged(GameEventVariable _) => Refresh();

    /// <summary>OnPacketRefresh (@0x140e84380, the DailyReset packet): an open dialog refreshes.</summary>
    public void OnDailyReset()
    {
        if (!IsClosed) Refresh();
    }

    /// <summary>RefreshBannerButton (@0x140e83e40, from the tick vfunc_72): the movie is told when the banner's open state changed.</summary>
    public void RefreshBannerButton()
    {
        if (!Ready) return;
        bool open = board.BannerOpen();
        if (bannerOpen == open) return;
        bannerOpen = open;
        Host.Invoke(Host.Entity, "refreshBannerButton", open);
    }

    /// <summary>vfunc_71 (@0x140e82e40): the close request; while the banner is open the ask close box, whose answer 0 closes; true when asked.</summary>
    public bool RequestClose()
    {
        if (!Model.HasLocalPlayer || !board.BannerOpen()) return false;
        var box = MessageBoxQueue.CreateWithCallback(Model.Tables.Common("s_rpsevent_ask_close") ?? "", 1, (result, _) =>
        {
            if (result == 0) Close();
            return true;
        });
        box.Extra = "askClose";
        ShowBox(box);
        return true;
    }

    /// <summary>The Esc close and the window's close button (UIDialog vfunc_69 / vfunc_70, uidialog.cpp:637 / :645): vfunc_71
    /// first, vfunc_67 when it returns 0.</summary>
    public override void EscapeClose() { if (!RequestClose()) Close(); }

    public override bool OnCallbackBeforeDialog(string name, object[] args)
    {
        if (!string.Equals(name, "onCloseDialog", StringComparison.OrdinalIgnoreCase)) return false;
        if (!RequestClose()) Close();
        return true;
    }

    /// <summary>vfunc_28 (@0x140e82a30).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (base.OnCallback(name, args)) return true;
        if (!Model.HasLocalPlayer) return false;
        if (name.Equals("onOpenBanner", StringComparison.OrdinalIgnoreCase))
        {
            if (!board.MinigameAvailable()) { Notice(Model.Tables.Common(NoticeNotAvailable) ?? ""); return true; }
            if (!board.PlayerMayStart()) { Notice(Model.Tables.Common(NoticeCannotStart) ?? ""); return true; }
            if (!board.InReadyState()) { Notice(Model.Tables.Common(NoticeNotReady) ?? ""); return true; }
            board.Send(new RpsOpenBannerRequest());
            return true;
        }
        if (name.Equals("onCloseBanner", StringComparison.OrdinalIgnoreCase))
        {
            if (!board.BannerOpen()) return false;
            if (CloseBannerBox != null) { CloseBannerBox(); return true; }
            var box = MessageBoxQueue.Create(1, Model.Tables.Common(BannerCloseText) ?? "", null, "bannerClose");
            box.EnterAllowed = false;   // FUN_141a024a0(0), uirpseventdialog.cpp:246
            ShowBox(box);
            return true;
        }
        if (name.Equals("onReward", StringComparison.OrdinalIgnoreCase) && args is { Length: > 0 })
        {
            board.RequestReward((int)Rt.ToUint32(args[0]));
            return true;
        }
        return false;
    }

    /// <summary>vfunc_45 (@0x140e82920): getTooltipItem(item, rank) is the item tooltip by id, ASTooltip(player, 0x20, 2).</summary>
    public override IDictionary<string, object> GetUserData(string name, object[] args)
    {
        if (name.Equals("getTooltipItem", StringComparison.OrdinalIgnoreCase) && args is { Length: > 1 })
        {
            if (!Model.HasLocalPlayer) return null;
            var tip = new ItemTooltip(Model, 0x20) { Localize = k => Host.Player.Translate?.Invoke(k) ?? k };
            return tip.FillById((int)Rt.ToUint32(args[0]), (int)Rt.ToUint32(args[1])) ? tip.Data : null;
        }
        return base.GetUserData(name, args);
    }
}
