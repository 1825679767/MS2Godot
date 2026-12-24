using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIBlueMarbleGameDialog (client/ms2/uibluemarblegamedialog.cpp, UI id 0x4f15, type name "BlueMarbleGameDialog", movie
/// uibluemarblegamedialog): the Mapleopoly board. OnLoadInit (@0x140f217f0, :118) sends Mapleopoly 0; the server answers with the
/// board (kind 0: position, free dice, the consume item, the cells), a roll (kind 2), a move result (kind 4) and an error (kind 6)
/// (vfunc_79 @0x140f21850, :128). The movie reports the dice button (onDice: Mapleopoly 1, the button off and not idle),
/// the dice movie (onDiceMovieComplete), the end of its queue (onEndQueue) and the debug dice (onClickDebugDice: Mapleopoly 5,
/// both dice 1..6). While a roll is out (idle 0) the close asks first (vfunc_71 @0x140f22640, s_bluemarble_close).
/// The board message (kind 0) enters the mini game sub scene and takes the move and attack keys; the unload (vfunc_67 @0x140f21790,
/// :166-173) leaves it for the field's (<see cref="MiniGameScene"/>). The debug dice need
/// CInputKeyHandler::IsDebugMode, which is on only for a GM level 50 and up (<see cref="IsDebugMode"/>).
/// </summary>
public sealed class BlueMarbleGameDialogController : UiController
{
    public const int UiId = 0x4f15;
    /// <summary>The board has 0x1c (28) cells: a lap is position / 28 (:360, :497).</summary>
    public const int LapCells = 0x1c;

    public override string Movie => "uibluemarblegamedialog";
    /// <summary>The ctor's m_2c = 12 (uibluemarblegamedialog.cpp:133): the Scene layer, which the mini game sub scene keeps shown.</summary>
    public override int LoadLayer => CommonDepth.Scene;
    protected override string EntityMethod => "onDice";
    public override string TypeName => "BlueMarbleGameDialog";
    /// <summary>The ctor: SetTweenEnabled(1), SetFlag(0, 1).</summary>
    protected override bool TweenEnabled => true;
    public override bool AlwaysOn => true;
    /// <summary>The ctor's m_58 = 0 (uibluemarblegamedialog.cpp:140; GMS2 @0x14083596d): the movie stays hidden until the board
    /// message has filled it (vfunc_8(1), :209).</summary>
    public override bool VisibleOnLoad => false;
    protected override bool ShownByDialogLoad => false;
    /// <summary>
    /// The movie is one 1920 x 1200 dialog (its cover m_bg is all of it) that alignment() centers on the stage, with the lap
    /// reward panel 20 units from its left edge and the exit button at its right edge. The client draws it at UI scale option 1
    /// (FUN_141276490 outside the sub scene 0x620001d), a 1922 x 1082 stage in a 1920 x 1080 window; every window gets that
    /// view here (<see cref="UiController.StageScale"/>), and the cover is made as large as the stage (<see cref="Layout"/>).
    /// </summary>
    public override (float W, float H) MinStage => (1920f, 1080f);
    public override bool FillsStage => true;
    /// <summary>The cover hides the whole field, the sides of an ultrawide window too.</summary>
    public override bool FullViewportOverlay => true;

    int position, freeDice, consumeItemId, consumeItemCount;   // m_nPosition, m_nFreeDice, m_nConsumeItemId, m_nConsumeItemCount
    bool idle = true;                                           // m_bIdle
    readonly List<string> boundIds = new();                     // m_boundIds

    /// <summary>FUN_140710590: sends a packet; false when it did not go out.</summary>
    public Func<IOutPacket, bool> Send = _ => false;
    /// <summary>The message box (the close question).</summary>
    public Action<MessageBoxData> ShowBox = _ => { };
    /// <summary>ShowSystemNotice(text, 1, 1).</summary>
    public Action<string> SystemNotice = _ => { };
    /// <summary>CReservedWordTable::ReplaceObjectAndValueWords (@0x1416fb300).</summary>
    public Func<string, string> ReplaceObjectAndValueWords = s => s;
    /// <summary>g_143ab2a90.FUN_140a5f180(id, 0): how many of the item the inventory holds.</summary>
    public Func<int, int> ItemCountOf = _ => 0;
    /// <summary>CGameRule::GetBlueMarbleEvent()->m_rewards, in round order; empty without an event.</summary>
    public Func<IReadOnlyList<BlueMarbleReward>> Rewards = () => Array.Empty<BlueMarbleReward>();
    /// <summary>CInputKeyHandler::IsDebugMode.</summary>
    public Func<bool> IsDebugMode = () => InputKeyHandler.DebugMode;
    /// <summary>The GMS2 client's dialog: a reward has the rank the server or the event gives it (GMS2 items have no rank of their
    /// own), and every result shows its reward.</summary>
    public bool IsGms2;
    /// <summary>The mini game sub scene: true for SetSubScene(0x6200022) + CUIService FUN_141ad9e50 / FUN_141ada6f0(0x6200022),
    /// false for vfunc_67's FUN_141ada610 / FUN_141adad20(0x6200022) + SetSubScene(0x620001d) (the HUD drives MovieLayers).</summary>
    public Action<bool> MiniGameScene = _ => { };

    public int Position => position;
    public int FreeDice => freeDice;
    public int ConsumeItemId => consumeItemId;
    public int ConsumeItemCount => consumeItemCount;
    public bool Idle => idle;
    public IReadOnlyList<string> BoundIds => boundIds;

    bool Loaded => Host?.Entity != null && !IsClosed;

    /// <summary>The own pc's move and attack keys: the board's load message takes them (vfunc_79, kind 0: FUN_141901470(0, 0x4f15)),
    /// the unload and the close give them back (vfunc_26 @0x140f216f0: FUN_141901470(1, 0x4f15)).</summary>
    readonly KeyLayerHold keys = new(KeyLayerHold.MoveAndAttack, UiId);
    protected override KeyLayerHold KeyHold => keys;

    public bool KeysHeld => keys.Held;

    public BlueMarbleGameDialogController() { Unloaded += keys.Give; Unloaded += LeaveMiniGameScene; }

    /// <summary>The mini game sub scene is held (entered and not yet left): the close leaves it once, an unload without a close too.</summary>
    public bool InMiniGameScene { get; private set; }
    void EnterMiniGameScene() { InMiniGameScene = true; MiniGameScene(true); }
    void LeaveMiniGameScene() { if (!InMiniGameScene) return; InMiniGameScene = false; MiniGameScene(false); }
    /// <summary>The HUD leaves the tree with the dialog still open (a logout, back to character select): the dialog goes with the
    /// scene without its close or an Unloaded, so the sub scene it holds is left here. The mini game scene's layers (0xb/0x24/0x25,
    /// FUN_141ada6f0 uiservice.cpp:847-850) are the client's per game scene state, and the next login starts in the field's
    /// 0x620001d.</summary>
    public void LeaveSceneAtHudExit() => LeaveMiniGameScene();

    string T(string key) => Model.Tables.Common(key) ?? "";
    string Loc(string key) => Host.Player.Translate?.Invoke("$" + key) ?? key;

    /// <summary>OnLoadInit (@0x140f217f0): Mapleopoly 0.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        Send(new MapleopolyRequest(MapleopolyRequest.LoadCommand));
    }

    /// <summary>The load message has filled the board.</summary>
    public bool Filled { get; private set; }

    /// <summary>
    /// The dialog is opened again while it is up: a board still without its message asks for it again. A server without the event
    /// answers nothing, and the board then stays hidden, where neither Esc nor its exit button reaches it. The client leaves it so
    /// (CUIService::OpenDialog keeps an open dialog), and the board does not come up before the next map even when the event has
    /// begun since (deviation).
    /// </summary>
    public void OpenAgain()
    {
        if (Loaded && !Filled) Send(new MapleopolyRequest(MapleopolyRequest.LoadCommand));
    }

    /// <summary>vfunc_26 (@0x140f216f0): every bound slot is destroyed (it runs on the unload; the close reaches it as well).</summary>
    public override void Close()
    {
        keys.Give();
        ReleaseBinds();
        base.Close();
        LeaveMiniGameScene();   // vfunc_67's FUN_141ada610 / FUN_141adad20(0x6200022) + SetSubScene(0x620001d), after UIDialog::vfunc_67
    }

    void ReleaseBinds()
    {
        foreach (var n in boundIds) Model?.UnregisterItemSlot(n);
        boundIds.Clear();
    }

    /// <summary>Name_140218290 (@0x140218290, commonenum.cpp:296; GMS2 @0x14020c1c0): the name of a cell kind and of a result's
    /// action. The movie's frame labels and the string keys use it; "" for any other number.</summary>
    public static string KindName(int kind) => kind switch
    {
        1 => "fail",
        2 => "backward",
        3 => "forward",
        4 => "gotostarting",
        5 => "dicemore",
        6 => "starting",
        7 => "trap",
        8 => "worldtour",
        9 => "paradise",
        MapleopolyCell.ItemKind => "item",
        _ => "",
    };

    object cover;                       // m_bg, once laid out
    double coverX, coverY, coverW, coverH;

    /// <summary>
    /// The cover (m_bg, a scale9 clip of one plain fill) is made as large as the stage where the stage is larger than the authored
    /// 1920 x 1200: the sides of an ultrawide window, the top and bottom of a 4:3 one. The client leaves the field bright there.
    /// alignment() centers by the dialog's size, so the cover has its authored size while the dialog is placed.
    /// </summary>
    public override void Layout(double stageW, double stageH)
    {
        if (cover == null && Host.Child("m_bg") is { } bg)
        {
            cover = bg;
            coverX = Rt.ToNumber(Host.Get(bg, "x"));
            coverY = Rt.ToNumber(Host.Get(bg, "y"));
            coverW = Rt.ToNumber(Host.Get(bg, "width"));
            coverH = Rt.ToNumber(Host.Get(bg, "height"));
        }
        PlaceCover(coverX, coverY, coverW, coverH);
        base.Layout(stageW, stageH);
        var (x, y) = Position();
        double left = Math.Min(coverX, -x), top = Math.Min(coverY, -y);
        PlaceCover(left, top, Math.Max(coverX + coverW, stageW + 1 - x) - left, Math.Max(coverY + coverH, stageH + 1 - y) - top);
    }

    void PlaceCover(double x, double y, double w, double h)
    {
        if (cover == null) return;
        Host.Set(cover, "x", x);
        Host.Set(cover, "y", y);
        Host.Set(cover, "width", w);
        Host.Set(cover, "height", h);
    }

    /// <summary>BindRewardItem (@0x140f23f10, :526): the slot "{TypeName}_{count}" of the item at its data's rank and the count;
    /// "" for an unknown item. GMS2 (@0x1408385f0) gets the rank as a third argument.</summary>
    string BindRewardItem(ItemData data, int count, int rank)
    {
        string key = $"{TypeName}_{boundIds.Count}";
        if (Item.CreatePlain(data, RankOf(data, rank)) is not { } item) return "";
        item.SetCountClamped(count);
        Model.ItemSlots[key] = new ItemInfoSlot(key, item, 0, 0, 0);
        boundIds.Add(key);
        return key;
    }

    /// <summary>GMS2 shows the rank the server or the event gives; a message in the KMS layout has none (0), then the data's.</summary>
    int RankOf(ItemData data, int rank) => IsGms2 && rank > 0 ? rank : data.Rank;

    ItemData DataOf(int itemId) => Model.Tables.Items.Get(itemId);

    // ---- the server's messages -------------------------------------------------------------------------------------

    /// <summary>vfunc_79 (@0x140f21850, opcode 0xe5).</summary>
    public void OnMessage(MapleopolyMessage m)
    {
        switch (m.Kind)
        {
            case MapleopolyMessage.Load: OnLoad(m); break;
            case MapleopolyMessage.Roll: OnRoll(m); break;
            case MapleopolyMessage.ResultKind: OnResult(m); break;
            case MapleopolyMessage.Error: OnError(m); break;
        }
    }

    void OnLoad(MapleopolyMessage m)
    {
        EnterMiniGameScene();   // vfunc_79 kind 0 (uibluemarblegamedialog.cpp:192-194), before FUN_141901470(0, 0x4f15)
        keys.Take();
        position = m.Position;
        freeDice = m.FreeDice;
        consumeItemId = m.ConsumeItemId;
        consumeItemCount = m.ConsumeItemCount;
        if (!Loaded) return;
        Filled = true;
        string name = Model.Tables.StringTableText(1, consumeItemId) ?? "";
        // a Flash key: FUN_140f24320("$s_bluemarble_warning", ...) (uibluemarblegamedialog.cpp:201)
        Host.SetChildText("m_warning", ClientFormat.Format(Loc("s_bluemarble_warning"), name, consumeItemCount));
        SetBoard(m.Cells);
        SendRewards(position);
        UpdateCoinCount();
        UpdateFinishCount();
        UpdateDiceButton();
        Host.Invoke("moveImmediately", position);
        Host.Invoke("enableDebugDice", IsDebugMode());
        Host.SetVisible(Host.Entity, true);   // vfunc_8(1)
        idle = true;
    }

    void OnRoll(MapleopolyMessage m)
    {
        position = m.Position;
        freeDice = m.FreeDice;
        if (!Loaded) return;
        SendDice(m.Dice1, m.Dice2, m.Action);
        LapRewards(position - (m.Dice1 + m.Dice2), position);
        if (m.Action == 2)
        {
            Host.Invoke("onResetDice");
            idle = true;
        }
        Host.Invoke("playQueue");
        Send(new MapleopolyRequest(MapleopolyRequest.ShownCommand));
    }

    /// <summary>
    /// vfunc_79 kind 4 (uibluemarblegamedialog.cpp:228). A move back or forward asks for the next result (kind 3), the one of the
    /// cell it ends on. A server that has not kept the move answers with the same one again: the walk is then from a cell to
    /// itself, and the movie's onActionWalk never ends one (move() with no steps calls nothing back), so the client's queue stands,
    /// the dice button stays off and the two sides send to each other without end. Here such a result ends the turn (deviation).
    /// </summary>
    void OnResult(MapleopolyMessage m)
    {
        int prev = position;
        int action = m.Action & 0xffff;
        position = m.Position;
        freeDice = m.FreeDice;
        bool walk = action == 2 || action == 3, stands = walk && position == prev;
        bool reset = !walk || stands;
        if (!Loaded) return;
        if (!stands) ActionNotify(action, m.Arg, prev);
        LapRewards(prev, position);
        if (IsGms2) RewardNotify(m.ItemId, m.Rarity, false);   // @0x140836034: always; an unknown item shows nothing
        else if (action == 10 || action == 9) RewardNotify(m.Arg, m.Arg2, false);
        if (reset)
        {
            Host.Invoke("onResetDice");
            idle = true;
        }
        Host.Invoke("playQueue");
        UpdateDiceButton();
        if (!reset) Send(new MapleopolyRequest(MapleopolyRequest.ShownCommand));
    }

    void OnError(MapleopolyMessage m)
    {
        if (m.Result == 1)
            SystemNotice(ReplaceObjectAndValueWords(ClientFormat.Format(T("s_bluemarble_result_consume_fail"), (uint)consumeItemId)));
        else if (m.Result == 4) SystemNotice(T("s_bluemarble_result_dice_complete"));
        else if (m.Result == 5) SystemNotice(T("s_bluemarble_result_dice_not_complete"));
        SetDiceButtonEnabled(true);
        idle = true;
    }

    // ---- the movie calls -------------------------------------------------------------------------------------------

    /// <summary>FUN_140f227a0 (@0x140f227a0, :228): one setBoard row per cell; a kind 10 cell binds its reward item, any other
    /// non-zero kind carries its action name (the cell's frame), its text and its tooltip text. A GMS2 cell (@0x140836760) has its
    /// reward apart from the kind, so it can have both.</summary>
    void SetBoard(IReadOnlyList<MapleopolyCell> cells)
    {
        uint i = 0;
        foreach (var c in cells ?? Array.Empty<MapleopolyCell>())
        {
            var row = new List<(string, object)> { ("idx", i) };
            int itemId = c.Kind == MapleopolyCell.ItemKind ? c.Arg : c.ItemId;
            if (itemId != 0 && DataOf(itemId) is { } data) row.Add(("binding", BindRewardItem(data, c.Count, c.Rarity)));
            if (c.Kind != 0 && c.Kind != MapleopolyCell.ItemKind)
            {
                string kind = KindName(c.Kind);
                row.Add(("action", kind));
                row.Add(("actionStr", ClientFormat.Format(T("s_bluemarble_action_" + kind), c.Arg)));
                row.Add(("tooltipStr", T("s_bluemarble_action_tooltip_" + kind)));
            }
            Host.Invoke("setBoard", Host.Obj(row.ToArray()));
            i++;
        }
    }

    /// <summary>FUN_140f22bb0 (@0x140f22bb0, :269): "onReward" with a row per reward of the event: its bound item, whether the
    /// position has reached the round (round 0 never), and the round text.</summary>
    void SendRewards(int pos)
    {
        var rows = new List<object>();
        foreach (var r in Rewards())
        {
            if (DataOf(r.ItemId) is not { } data) continue;
            string binding = BindRewardItem(data, r.Count, r.Rank);
            bool receive = pos >= r.Round * LapCells && r.Round != 0;
            string round = r.Round == 0 ? T("s_bluemarble_reward_default") : ClientFormat.Format(T("s_bluemarble_reward_repeat"), r.Round);
            rows.Add(Host.Obj(("binding", binding), ("receive", receive), ("round", round)));
        }
        Host.Invoke("onReward", new AsArray(Host.RT, rows));   // InvokeWithArray
    }

    /// <summary>FUN_140f22fe0 (@0x140f22fe0, :307): "onDice"(cells left, both dice, the trap text, whether it goes on).</summary>
    void SendDice(int dice1, int dice2, int kind)
    {
        string message = kind == 2 ? T("s_bluemarble_result_trap_escape_fail")
            : kind == 3 ? T("s_bluemarble_result_trap_escape_success") : "";
        Host.Invoke("onDice", position - (dice1 + dice2), dice1, dice2, message, (uint)(kind != 2 ? 1 : 0));
    }

    /// <summary>FUN_140f23200 (@0x140f23200, :389).</summary>
    void ActionNotify(int action, int arg, int prevPosition)
    {
        switch (action)
        {
            case 1: Host.Invoke("onActionNotifyFail"); break;
            case 7: Host.Invoke("onActionNotifyTrap", arg); break;
            case 8: Host.Invoke("onActionNotifyTour", arg); break;
            case 9: Host.Invoke("onActionNotifyParadise", arg); break;
            default:
                string text = ClientFormat.Format(T("s_bluemarble_action_" + KindName(action)), arg);
                if (text.Length > 0) Host.Invoke(Host.Entity, "onActionNotify", text);
                break;
        }
        switch (action)
        {
            case 2:
            case 3: Host.Invoke("onActionWalk", position, prevPosition, 1); break;
            case 4:
            case 8: Host.Invoke("onActionFly", position, 0); break;
        }
    }

    /// <summary>FUN_140f23590 (@0x140f23590, :402): "onRewardNotify"(text, icon path, the data's rank, whether it is a lap reward: the
    /// movie's jackpot effect). GMS2 (@0x140837af0) shows the given rank.</summary>
    void RewardNotify(int itemId, int rank, bool lap)
    {
        if (!Loaded || DataOf(itemId) is not { } data) return;
        string text = ClientFormat.Format(T("s_bluemarble_get_item"), Model.Tables.StringTableText(1, itemId) ?? "");
        Host.Invoke(Host.Entity, "onRewardNotify", text, data.IconPath ?? "", RankOf(data, rank), lap ? 1 : 0);
    }

    /// <summary>FUN_140f237e0 (@0x140f237e0, :451): a move over a lap line shows the default reward (round 0) and the reward of the
    /// new lap.</summary>
    void LapRewards(int prevPosition, int pos)
    {
        int prevLap = prevPosition / LapCells, lap = pos / LapCells;
        if (prevLap == lap) return;
        foreach (var round in new[] { 0, lap })
            foreach (var r in Rewards())
                if (r.Round == round)
                {
                    RewardNotify(r.ItemId, r.Rank, true);
                    break;
                }
    }

    /// <summary>UpdateDiceButton (@0x140f23940, :468).</summary>
    void UpdateDiceButton()
    {
        string text = freeDice > 0 ? ClientFormat.Format(T("s_bluemarble_free_dice"), freeDice) : T("s_bluemarble_dice");
        if (Loaded) Host.Invoke(Host.Entity, "updateDiceButton", text, freeDice);
    }

    /// <summary>UpdateCoinCount (@0x140f23b90, :477).</summary>
    void UpdateCoinCount()
    {
        if (Loaded) Host.SetChildText("m_coinCount", ClientFormat.Format(T("s_bluemarble_coin_count"), ItemCountOf(consumeItemId)));
    }

    /// <summary>UpdateFinishCount (@0x140f23ca0, :487).</summary>
    void UpdateFinishCount()
    {
        if (Loaded) Host.SetChildText("m_finishCount", ClientFormat.Format(T("s_bluemarble_finish_count"), position / LapCells));
    }

    /// <summary>FUN_140f23da0 (@0x140f23da0, :497): "updateReward" with whether each round's reward is reached.</summary>
    void UpdateReward()
    {
        if (!Loaded) return;
        var flags = new List<object>();
        foreach (var r in Rewards()) flags.Add(position >= r.Round * LapCells && r.Round != 0);
        Host.Invoke("updateReward", new AsArray(Host.RT, flags));   // InvokeWithArray
    }

    /// <summary>SetDiceButtonEnabled (@0x140f24140, :512).</summary>
    void SetDiceButtonEnabled(bool enabled)
    {
        if (Loaded && Host.Child("m_dice") is { } button) Host.Set(button, "enabled", enabled);
    }

    // ---- the movie's commands --------------------------------------------------------------------------------------

    /// <summary>vfunc_28 (@0x140f22350, :269), compared without case; the rest is UIDialog's.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (string.Equals(name, "onDice", StringComparison.OrdinalIgnoreCase))
        {
            Send(new MapleopolyRequest(MapleopolyRequest.RollCommand));
            SetDiceButtonEnabled(false);
            idle = false;
            return true;
        }
        if (string.Equals(name, "onDiceMovieComplete", StringComparison.OrdinalIgnoreCase))
        {
            UpdateDiceButton();
            UpdateCoinCount();
            return true;
        }
        if (string.Equals(name, "onEndQueue", StringComparison.OrdinalIgnoreCase))
        {
            SetDiceButtonEnabled(idle);
            UpdateFinishCount();
            UpdateReward();
            return true;
        }
        if (string.Equals(name, "onClickDebugDice", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 1 })
            {
                int d1 = (int)Rt.ToUint32(args[0]), d2 = (int)Rt.ToUint32(args[1]);
                if (d1 < 1 || d1 > 6 || d2 < 1 || d2 > 6) return true;
                Send(new MapleopolyRequest(MapleopolyRequest.DebugRollCommand, d1, d2));
            }
            return true;
        }
        return false;
    }

    /// <summary>The close button (UIDialog vfunc_69 / vfunc_70: vfunc_71 first, vfunc_67 when it returns 0).</summary>
    public void RequestClose()
    {
        if (!CloseGuard()) Close();
    }

    public override void EscapeClose() => RequestClose();

    public override bool OnCallbackBeforeDialog(string name, object[] args)
    {
        if (!string.Equals(name, "onCloseDialog", StringComparison.OrdinalIgnoreCase)) return false;
        RequestClose();
        return true;
    }

    /// <summary>vfunc_71 (@0x140f22640, :307): with a roll out (not idle) the close is asked (s_bluemarble_close); a yes closes
    /// (OnCloseConfirm @0x140f22760).</summary>
    bool CloseGuard()
    {
        if (idle) return false;
        var box = MessageBoxQueue.Create(1, T("s_bluemarble_close"), null, "");
        if (box == null) return false;
        box.Callback = (result, b) => { if (result == 0) Close(); return true; };
        ShowBox(box);
        return true;
    }

    /// <summary>The bound slots' tooltip (ItemInfoSlot flags 0).</summary>
    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (!boundIds.Contains(name) || !Model.ItemSlots.TryGetValue(name, out var slot)) return base.GetSlotTooltip(name);
        return slot.Tooltip(Model);
    }
}
