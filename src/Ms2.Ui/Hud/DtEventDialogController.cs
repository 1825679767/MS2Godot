using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The timed event reward list, UIDTEventDialog (client/ms2/uidteventdialog.cpp, 0x140f359b0-0x140f3a810; UI id 0x4f01, movie
/// uidteventdialog) over <see cref="DtEventBoard"/>. OnLoadComplete (@0x140f35cc0) empties the three maps and makes a reward item of each held
/// DTReward event (CreateRewardItem @0x140f38430): below the event's level it waits in the context map (ActivateWaitingContexts @0x140f38750
/// moves it on once the level is reached), else <see cref="AddItem"/> (vfunc_84) puts it in the active map and the movie's addItem. The 1 s tick
/// (vfunc_72 @0x140f36110) activates the waiting ones, moves the pending ones whose start day passed to active, and runs
/// <see cref="UpdateItem"/> (vfunc_85) on the active ones: a changed step is a new slot (vfunc_87, updateItem with change = 1), a past-the-end step
/// is removeItem (vfunc_86) and the item goes back to the pending map. The movie's createTooltip asks getTooltip(eventID), the item tooltip of the
/// event's current step (vfunc_49 @0x140f38160).
/// The align widgets (table/alignwidget.xml, top right) hold the dialog; addItem asks them for a layout. Not held, <see cref="Layout"/>
/// (vfunc_43) places it left of the minimap. No DTReward event row in either data set, so only injected events and the unit tests cover it.
/// </summary>
public sealed class DtEventDialogController : UiController
{
    public const int UiId = 0x4f01;

    public override string Movie => "uidteventdialog";
    protected override string EntityMethod => "addItem";
    /// <summary>GetTypeName (@0x140f35bb0).</summary>
    public override string TypeName => "DTEventDialog";
    /// <summary>The ctor's SetFlag(0, 1) (@0x140f359b0).</summary>
    public override bool AlwaysOn => true;
    /// <summary>No SetTweenEnabled in the ctor (@0x140f359b0): m_c4 stays 0, so UIDialog::OnLoadComplete (uidialog.cpp:701) never
    /// invokes startOpen and the align widget's place (table/alignwidget.xml, top right) is not tweened back to the movie's y.</summary>
    protected override bool TweenEnabled => false;

    /// <summary>RewardItem: the event and its current step, start and seconds done.</summary>
    sealed class Reward
    {
        public DtRewardEvent Ctx;
        public uint Step;
        public long Start;
        public uint Elapsed;
    }

    readonly DtEventBoard board;
    readonly Dictionary<int, Reward> active = new(), pending = new();
    readonly Dictionary<int, DtRewardEvent> waiting = new();      // m_ctx
    readonly List<DtRewardEvent> waitSnap = new();               // scratch: the walks below change their map
    readonly List<KeyValuePair<int, Reward>> snap = new();
    readonly List<int> done = new();
    readonly List<string> binds = new();                          // m_binds
    long lastTickMs = long.MinValue;

    public DtEventDialogController(DtEventBoard board) { this.board = board; }

    /// <summary>FindMinimapDialog(0x4e29): its load state and its clip's global x; null without a minimap.</summary>
    public Func<(bool Loaded, double? X)?> Minimap = () => null;
    public DtEventBoard Board => board;

    public int ActiveCount => active.Count;
    public int PendingCount => pending.Count;
    public int WaitingCount => waiting.Count;
    public bool IsActive(int id) => active.ContainsKey(id);
    public bool IsPending(int id) => pending.ContainsKey(id);
    public bool IsWaiting(int id) => waiting.ContainsKey(id);
    public IReadOnlyList<string> Binds => binds;

    /// <summary>vfunc_67 (@0x140f35c00): the destroyed binders (DestroyItemInfoSlot), then UIDialog's close.</summary>
    public override void Close()
    {
        foreach (var b in binds) Model.UnregisterItemSlot(b);
        binds.Clear();
        base.Close();
    }

    /// <summary>OnLoadComplete (@0x140f35cc0): the maps are emptied and every held event is made a reward item.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        lastTickMs = long.MinValue;
        active.Clear(); pending.Clear(); waiting.Clear();
        foreach (var e in board.Events().ToArray()) CreateRewardItem(e);
    }

    /// <summary>GameEventDTRewardCli::OnStart on the open dialog (gameeventcli.cpp:312): the new event's reward item; before the load the
    /// load's own pass over the board adds it.</summary>
    public void OnEventStarted(DtRewardEvent e)
    {
        if (Ready) CreateRewardItem(e);
    }

    /// <summary>CreateRewardItem (@0x140f38430): without a local player nothing; below the event's level it waits, else it is added (vfunc_84).</summary>
    void CreateRewardItem(DtRewardEvent e)
    {
        if (!Model.HasLocalPlayer) return;
        if (board.Level() < e.Level) { waiting[e.Id] = e; return; }
        var r = new Reward { Ctx = e };
        AddItem(r);
        active[e.Id] = r;       // the client keeps the reward active whether vfunc_84 added it or not (the tick's update then moves it to pending)
    }

    /// <summary>ActivateWaitingContexts (@0x140f38750): the waiting events whose level is reached are made reward items.</summary>
    void ActivateWaitingContexts()
    {
        if (!Model.HasLocalPlayer) return;
        waitSnap.Clear();
        foreach (var w in waiting.Values) waitSnap.Add(w);
        foreach (var e in waitSnap)
        {
            if (board.Level() < e.Level) continue;
            waiting.Remove(e.Id);
            CreateRewardItem(e);
        }
    }

    /// <summary>RemoveEvent (@0x140f38630): an active item is removed from the movie, the pending one dropped; no caller in the client's dialog.</summary>
    public void RemoveEvent(int id)
    {
        if (active.TryGetValue(id, out var r)) { RemoveItem(r); active.Remove(id); }
        pending.Remove(id);          // the waiting map's own removal only runs when its Lookup is null: a no-op, so waiting events stay
    }

    bool Ready => !IsClosed && Host?.Entity != null;

    /// <summary>The reward's step state: the step index, then the start and the seconds done as vfunc_84 computes them; null past the last step.</summary>
    DtRewardStep? LoadStep(Reward r)
    {
        if (r.Ctx.Rewards.Count <= r.Step) return null;
        return r.Ctx.Rewards[(int)r.Step];
    }

    /// <summary>The reward item made with the step's rank and count and bound as an item slot; the binding name, "" for an unknown item.</summary>
    string Bind(DtRewardStep step)
    {
        var made = Item.CreatePlain(Model.Tables.Items, (int)step.D, (int)step.F);
        if (made == null) return "";
        made.SetCountClamped((int)step.E);
        string bind = string.Create(CultureInfo.InvariantCulture, $"{TypeName}_{binds.Count + 1}");
        Model.ItemSlots[bind] = new ItemInfoSlot(bind, made, 0, 0x415, 0);
        binds.Add(bind);
        return bind;
    }

    /// <summary>vfunc_84 (@0x140f36620): the movie's addItem {eventID, bindID, itemCount, remainTime, gaugeRate, vibrate}; 1 when it was called.</summary>
    int AddItem(Reward r)
    {
        if (!Ready) return 0;
        r.Step = board.StepOf(r.Ctx);
        if (LoadStep(r) is not { } step) return 0;
        var p = board.ProgressOf(r.Ctx, step, DtEventBoard.NewVibrateLimit);
        r.Start = p.Start; r.Elapsed = p.Elapsed;
        string bind = Bind(step);
        Host.Invoke(Host.Entity, "addItem", Host.Obj(
            ("eventID", (uint)r.Ctx.Id), ("bindID", bind), ("itemCount", step.E),
            ("remainTime", DtEventBoard.FormatTimeSpan(p.Remain)), ("gaugeRate", p.Gauge), ("vibrate", p.Vibrate ? 1 : 0)));
        Host.Model?.AlignWidgets?.RequestLayout(false);   // (uidteventdialog.cpp:374) the row widens: lay it out again
        return 1;
    }

    /// <summary>
    /// vfunc_43 (@0x140f35e30, uidteventdialog.cpp:245), when the align widgets do not hold the dialog: one that keeps its place stays; else,
    /// with the minimap there, a minimap not loaded yet marks the dialog for re-alignment (m_60), a loaded one places it at y 0x1c with its
    /// right edge on the minimap clip's global x (not left of 0). No minimap: nothing.
    /// </summary>
    public override void Layout(double stageW, double stageH)
    {
        if (Host?.Entity == null) return;
        if (KeepsPlace(stageW, stageH)) return;
        if (Minimap() is not { } mm) return;
        if (!mm.Loaded) { MarkRealign(); return; }
        int x = 0;
        if (mm.X is { } gx) x = (int)(gx - Math.Ceiling(Rt.ToNumber(Host.Get(Host.Entity, "width"))));
        SetPositionInt(x > 0 ? x : 0, 0x1c);
    }

    /// <summary>vfunc_85 (@0x140f36fb0): 0 past the last step (removeItem), a changed step is vfunc_87, else updateItem {eventID, remainTime, gaugeRate, vibrate}.</summary>
    int UpdateItem(Reward r)
    {
        if (!Ready) return 0;
        uint step = board.StepOf(r.Ctx);
        if (r.Ctx.Rewards.Count <= step) { RemoveItem(r); return 0; }
        if (r.Step != step) return ChangeStep(r, step);
        var s = r.Ctx.Rewards[(int)step];
        var p = board.ProgressOf(r.Ctx, s, DtEventBoard.UpdateVibrateLimit);
        r.Start = p.Start; r.Elapsed = p.Elapsed;
        Host.Invoke(Host.Entity, "updateItem", Host.Obj(
            ("eventID", (uint)r.Ctx.Id), ("remainTime", DtEventBoard.FormatTimeSpan(p.Remain)), ("gaugeRate", p.Gauge), ("vibrate", p.Vibrate ? 1 : 0)));
        return 1;
    }

    /// <summary>vfunc_86 (@0x140f37700): removeItem {eventID}.</summary>
    int RemoveItem(Reward r)
    {
        if (!Ready) return 0;
        Host.Invoke(Host.Entity, "removeItem", Host.Obj(("eventID", (uint)r.Ctx.Id)));
        return 1;
    }

    /// <summary>vfunc_87 (@0x140f37870): the new step's slot, updateItem {change = 1, eventID, bindID, itemCount, remainTime, gaugeRate, vibrate}.</summary>
    int ChangeStep(Reward r, uint stepIndex)
    {
        r.Step = stepIndex;
        var s = r.Ctx.Rewards[(int)stepIndex];
        var p = board.ProgressOf(r.Ctx, s, DtEventBoard.UpdateVibrateLimit);
        r.Start = p.Start; r.Elapsed = p.Elapsed;
        string bind = Bind(s);
        Host.Invoke(Host.Entity, "updateItem", Host.Obj(
            ("change", 1), ("eventID", (uint)r.Ctx.Id), ("bindID", bind), ("itemCount", s.E),
            ("remainTime", DtEventBoard.FormatTimeSpan(p.Remain)), ("gaugeRate", p.Gauge), ("vibrate", p.Vibrate ? 1 : 0)));
        return 1;
    }

    /// <summary>vfunc_72 (@0x140f36110, once per 1000 ms; <paramref name="nowMs"/> a monotonic clock).</summary>
    public void Tick(long nowMs)
    {
        if (!Ready) return;
        if (lastTickMs != long.MinValue && nowMs - lastTickMs < 1000) return;
        lastTickMs = nowMs;
        ActivateWaitingContexts();
        long now = board.ServerNow();
        done.Clear();
        snap.Clear();
        foreach (var kv in pending) snap.Add(kv);
        foreach (var (id, r) in snap)
        {
            if (!DtEventBoard.IsEarlierDay(r.Start, now)) continue;
            if (AddItem(r) == 1) { done.Add(id); active[r.Ctx.Id] = r; }
        }
        foreach (int id in done) pending.Remove(id);
        done.Clear();
        snap.Clear();
        foreach (var kv in active) snap.Add(kv);
        foreach (var (id, r) in snap)
            if (UpdateItem(r) == 0) done.Add(id);
        foreach (int id in done)
            if (active.Remove(id, out var moved)) pending[id] = moved;
    }

    /// <summary>vfunc_49 (@0x140f38160): getTooltip(eventID) is the item tooltip, ASTooltip(player, 0x20, 2), of the active event's current step.</summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        if (!Model.HasLocalPlayer || args is not { Length: > 0 }) return null;
        if (!active.TryGetValue((int)Rt.ToUint32(args[0]), out var r) || LoadStep(r) is not { } step) return null;
        var item = Item.Create(Model.Tables.Items, (int)step.D, (int)step.F);
        if (item == null) return null;
        item.SetCountClamped((int)step.E);
        var tip = new ItemTooltip(Model, 0x20) { Localize = k => Host.Player.Translate?.Invoke(k) ?? k };
        return tip.Fill(item) ? tip.Data : null;
    }
}
