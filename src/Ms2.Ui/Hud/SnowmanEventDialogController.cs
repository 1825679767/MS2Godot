using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The snowman event widget, UISnowmanEventDialog (client/ms2/uisnowmaneventdialog.cpp, 0x140e943b0-0x140e97670; UI id 0x4f5d, movie
/// uisnowmaneventdialog; always on, docked to the HUD) over <see cref="SnowmanBoard"/>. OnLoadComplete (@0x140e94870) registers the four user value
/// listeners (0x6a4 to 0x6a7, all answered by <see cref="UpdateInfo"/>, FUN_140e965e0) and, with an event, sends the movie its rows (init,
/// FUN_140e954b0: per snowman the counts and limits, the first reward item and the first bonus item) and the event's title (thema). The 1 s tick
/// (vfunc_72 @0x140e94f40) refreshes the counts when the day changed since the last update. The movie's OnDailyCompleteReward and
/// OnAccumCompleteReward (vfunc_28 @0x140e94cb0) are the two EventReward requests; its getTooltipItem answers an item tooltip (vfunc_45 @0x140e94ba0).
/// Not ported (not visible on our servers, which never send a snowman event): GameEventSnowmanCli::OnStart (gameeventcli.cpp:937) reads the
/// widget's alignment and offsets from the event's layout file (m_e0, FUN_140e96a90, uisnowmaneventdialog.cpp:512-535) and vfunc_43
/// (:207-213) places it through CAlignmentInfo; the HUD docks it at a fixed place.
/// </summary>
public sealed class SnowmanEventDialogController : UiController
{
    public const int UiId = 0x4f5d;

    public override string Movie => "uisnowmaneventdialog";
    protected override string EntityMethod => "init";
    /// <summary>GetTypeName (@0x140e94560).</summary>
    public override string TypeName => "SnowmanEventDialog";
    /// <summary>The ctor's SetFlag(0, 1).</summary>
    public override bool AlwaysOn => true;

    readonly SnowmanBoard board;
    bool listening;
    long lastUpdate;
    long lastTickMs = long.MinValue;

    public SnowmanEventDialogController(SnowmanBoard board) { this.board = board; }
    public SnowmanBoard Board => board;

    /// <summary>The rows the last init sent and the updateInfo calls since (scripted runs and tests).</summary>
    public int RowCount { get; private set; }
    public int UpdateCount { get; private set; }

    bool Ready => !IsClosed && Host?.Entity != null;

    /// <summary>OnLoadComplete (@0x140e94870): the listeners, then init when an event is held; the timer starts.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (board.Values != null && !listening)
        {
            foreach (int t in new[] { SnowmanBoard.SnowflakeType, SnowmanBoard.DailyType, SnowmanBoard.AccumType, SnowmanBoard.ReceivedType })
                board.Values.RegisterListener(t, OnVariableChanged);
            listening = true;
        }
        if (board.Event() is not { } e) return;
        lastTickMs = long.MinValue;
        Init(e);
    }

    /// <summary>vfunc_67 (@0x140e945e0): the listeners come off, then UIDialog's close.</summary>
    public override void Close()
    {
        if (listening)
        {
            foreach (int t in new[] { SnowmanBoard.SnowflakeType, SnowmanBoard.DailyType, SnowmanBoard.AccumType, SnowmanBoard.ReceivedType })
                board.Values.UnregisterListener(t, OnVariableChanged);
            listening = false;
        }
        base.Close();
    }

    string IconPath(int itemId) =>
        itemId == 0 || Model.Tables.Items.Get(itemId) is not { } d ? "" : d.IconPath ?? "";

    object RewardInfo(IReadOnlyList<GuildStorageItem> items)
    {
        // the first item of the list; an empty list is a zero reward
        var i = items.Count > 0 ? items[0] : default;
        return Host.Obj(("itemID", (uint)i.ItemId), ("itemRank", i.Rank), ("itemCount", (uint)i.Count), ("iconPath", IconPath(i.ItemId)));
    }

    /// <summary>FUN_140e954b0 (@0x140e954b0): init {snowmans, thema}; no local player check (uisnowmaneventdialog.cpp:270).</summary>
    void Init(SnowmanEvent e)
    {
        if (!Ready) return;
        var rows = new List<object>(e.Snowmen.Count);
        for (int i = 0; i < e.Snowmen.Count; i++)
        {
            var s = e.Snowmen[i];
            rows.Add(Host.Obj(
                ("index", i),
                ("curSnowflakeCount", board.CurSnowflake(i)), ("maxSnowflakeCount", s.MaxSnowflake),
                ("curDailyCompleteCount", board.CurDaily(i)), ("maxDailyCompleteCount", s.MaxDaily),
                ("curAccumCompleteCount", board.CurAccum(i)), ("maxAccumCompleteCount", s.MaxAccum),
                ("accumCompleteRewardReceived", board.AccumReceived(i)),
                ("dailyCompleteReward", RewardInfo(s.Items)), ("accumCompleteReward", RewardInfo(s.BonusItems))));
        }
        RowCount = rows.Count;
        Host.Invoke(Host.Entity, "init", Host.Obj(("snowmans", rows), ("thema", e.Title ?? "")));
        lastUpdate = board.ServerNow();
    }

    /// <summary>FUN_140e965e0 (@0x140e965e0): updateInfo {snowmans: index, curSnowflakeCount, curDailyCompleteCount, curAccumCompleteCount, accumCompleteRewardReceived}.</summary>
    public void UpdateInfo()
    {
        if (board.Event() is not { } e || !Ready) return;
        var rows = new List<object>(e.Snowmen.Count);
        for (int i = 0; i < e.Snowmen.Count; i++)
            rows.Add(Host.Obj(("index", i), ("curSnowflakeCount", board.CurSnowflake(i)), ("curDailyCompleteCount", board.CurDaily(i)),
                              ("curAccumCompleteCount", board.CurAccum(i)), ("accumCompleteRewardReceived", board.AccumReceived(i))));
        UpdateCount++;
        Host.Invoke(Host.Entity, "updateInfo", Host.Obj(("snowmans", rows)));
        lastUpdate = board.ServerNow();
    }

    void OnVariableChanged(GameEventVariable _) => UpdateInfo();

    /// <summary>vfunc_72 (@0x140e94f40, once per 1000 ms): the counts are sent again once the day changed since the last update.</summary>
    public void Tick(long nowMs)
    {
        if (!Ready) return;
        if (lastTickMs != long.MinValue && nowMs - lastTickMs < 1000) return;
        lastTickMs = nowMs;
        if (DtEventBoard.IsEarlierDay(lastUpdate, board.ServerNow())) UpdateInfo();
    }

    /// <summary>vfunc_28 (@0x140e94cb0): the two reward buttons, with an event (GetSnowman null answers nothing, uisnowmaneventdialog.cpp:166).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (base.OnCallback(name, args)) return true;
        if (board.Event() == null || args is not { Length: > 0 }) return false;
        if (name.Equals("OnDailyCompleteReward", StringComparison.OrdinalIgnoreCase))
        {
            board.SendDaily((int)Rt.ToUint32(args[0]));
            return true;
        }
        if (name.Equals("OnAccumCompleteReward", StringComparison.OrdinalIgnoreCase))
        {
            board.SendAccum((int)Rt.ToUint32(args[0]));
            return true;
        }
        return false;
    }

    /// <summary>vfunc_45 (@0x140e94ba0): getTooltipItem(id, rank) is the item tooltip by id, ASTooltip(player, 0x20, 2).</summary>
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
