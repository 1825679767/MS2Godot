using Ms2.Ui.Items;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// The bingo event window, UIBingoEventDialog (client/ms2/uibingoeventdialog.cpp, 0x140bad0f0-0x140bb9600; UI id 0x4f83, movie uibingoeventdialog)
/// over <see cref="BingoBoard"/>. The window is driven by the C++ side: the server's state (EventReward 0x14: the stage that seeds the shuffle of
/// the 25 numbers, the checked numbers, the received rewards and the numbers called today; 0x15: the two lists again) builds the board
/// (BuildBoard FUN_140bb1580), the lines (UpdateCompletedLines), the item counts, today's numbers and the eight reward lists. A number is marked
/// by confirming a click (OnClickCell, OnMessage -&gt; EventReward 0x16) with the free item (state 1, only a called number) or the cash item
/// (state 2, any number); the animation of the mark runs from the 100 ms tick (vfunc_72 @0x140bafbc0). The receive buttons send EventReward
/// 0x17 (SendEventRewardMode23 @0x140bb0e20) and the open sends 0x14 (vfunc_65 @0x140bad460).
/// STILL-OPEN: no event row in either data set runs a bingo event, so the unit tests and an injected event cover it.
/// </summary>
public sealed class BingoEventDialogController : UiController, IMessageBoxListener
{
    public const int UiId = 0x4f83;
    public const string CheckSound = "System_Bingo_SpecialPopUp_01", NormalSound = "System_Bingo_RegPopUp_01",
        LineSound = "System_Bingo_LineComplete_01", SuccessSound = "System_Bingo_Success_01";

    public override string Movie => "uibingoeventdialog";
    protected override string EntityMethod => "alignment";
    /// <summary>GetTypeName.</summary>
    public override string TypeName => "BingoEventDialog";
    public override bool AlwaysOn => false;

    readonly BingoBoard board;

    /// <summary>FUN_140d73f20 and the confirm box: shown now (tests collect them).</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>The shown box is closed (vfunc_72's day change, with a box open).</summary>
    public Action CloseBox = () => MessageBoxQueue.Layer?.CloseBox();
    /// <summary>PlaySystemSound.</summary>
    public Action<string> PlaySound = _ => { };
    /// <summary>ShowSystemNotice(text, 3, 1).</summary>
    public Action<string> SystemNotice = _ => { };

    // the dialog's members (cleared by vfunc_26)
    int stage;                                                          // m_stage
    List<int> checkedNumbers = new(), received = new(), called = new(); // m_checked, m_received, m_called
    List<int> cardNumbers = new();                                      // m_board
    bool[] lineDone = new bool[BingoBoard.LineCount];
    int state;                                                          // 0 none, 1 free item, 2 cash item
    bool msgOpen;
    long time;                                                          // m_time
    long tickMs;                                                        // m_tick

    object board5, board4, fireworkEffect, description;
    readonly object[] cells = new object[BingoBoard.CellCount], checks = new object[BingoBoard.CellCount], lines = new object[BingoBoard.LineCount];
    readonly bool[] clickable = new bool[BingoBoard.CellCount];
    readonly object[] rewardLists = new object[BingoBoard.RewardCount], receiveButtons = new object[BingoBoard.RewardCount];
    readonly Panel[] panels = { new(), new() };                         // the free and the cash item panels
    readonly Queue<Step> steps = new();

    sealed class Panel
    {
        public object Use, Cancel, Text, Icon, Effect, Slot;
        public void Clear() => Use = Cancel = Text = Icon = Effect = Slot = null;
    }

    /// <summary>Unk_BingoStep: kind 0 the pen on a cell's check clip, 1 a line's clip, 2 a cell's flip; the clip, the cell index (or -1) and the plus (cash) pen.</summary>
    sealed class Step
    {
        public int Kind, Index; public object Clip; public bool Plus, Started;
    }

    public BingoEventDialogController(BingoBoard board)
    {
        this.board = board;
        Unloaded += Reset;
    }

    public BingoBoard Board => board;
    public int Stage => stage;
    /// <summary>m_state: 0 no item picked, 1 the free item, 2 the cash item.</summary>
    public int State => state;
    public bool MessageOpen => msgOpen;
    public IReadOnlyList<int> Checked => checkedNumbers;
    public IReadOnlyList<int> Received => received;
    public IReadOnlyList<int> Called => called;
    /// <summary>m_board: the shuffled numbers of the cells.</summary>
    public IReadOnlyList<int> Numbers => cardNumbers;
    public IReadOnlyList<bool> LineDone => lineDone;
    /// <summary>The animation steps still to run.</summary>
    public int PendingSteps => steps.Count;
    /// <summary>The cells a click is taken on.</summary>
    public bool CellClickable(int index) => index >= 0 && index < BingoBoard.CellCount && clickable[index];
    /// <summary>The sounds the dialog played since it was made (tests).</summary>
    public List<string> Played { get; } = new();

    bool Loaded => !IsClosed && Host?.Entity != null && board5 != null;

    string Localize(string key) => Host?.Player?.Translate?.Invoke(key) ?? key;
    string ItemName(int id) => Model.Tables.ItemName(id) ?? "";

    void Play(string name) { Played.Add(name); PlaySound(name); }

    /// <summary>vfunc_65 (@0x140bad460): the state is cleared, the time taken and the request sent.</summary>
    public void Open()
    {
        state = 0;
        msgOpen = false;
        time = board.ServerNow();
        tickMs = Environment.TickCount64;
        board.SendOpen();
    }

    /// <summary>vfunc_43 (@0x140bb0660, uibingoeventdialog.cpp:591-597): UIDialog's layout, then the dialog's vfunc_2(0, 0, 0),
    /// the stage centre on every layout, a saved place included.</summary>
    public override void Layout(double stageW, double stageH)
    {
        base.Layout(stageW, stageH);
        if (Host?.Entity is { } e) Host.Align(e, 0, 0, 0);
    }

    /// <summary>OnLoadComplete (@0x140bad530): the board, the lines, the reward lists and the two item panels are bound, then Refresh.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        var root = Host.Child("m_board");
        board5 = Host.Child("m_board5", root);
        board4 = Host.Child("m_board4", root);
        if (board4 != null) Host.SetVisible(board4, false);
        for (int i = 0; i < BingoBoard.CellCount; i++)
        {
            int index = i;
            cells[i] = Host.Child("m_cell" + i, board5);
            checks[i] = Host.Child("m_check" + i, board5);
            if (checks[i] != null) Host.SetVisible(checks[i], false);
            if (Host.Child("m_blind", cells[i]) is { } blind) Host.SetVisible(blind, false);
            if (cells[i] != null) Listen(cells[i], () => { if (clickable[index]) OnClickCell(index); });
        }
        for (int i = 0; i < BingoBoard.LineCount; i++)
        {
            lines[i] = Host.Child("m_line" + i, board5);
            if (lines[i] != null) Host.SetVisible(lines[i], false);
        }
        fireworkEffect = Host.Child("m_fireworkEffect");
        if (fireworkEffect != null) Host.SetVisible(fireworkEffect, false);
        var ev = board.Event();
        for (int i = 0; i < BingoBoard.RewardCount; i++)
        {
            int index = i;
            rewardLists[i] = Host.Child("m_rewardsList" + i);
            if (rewardLists[i] == null) continue;
            if (Host.Child("m_textField", rewardLists[i]) is { } tf)
                Host.Set(tf, "text", ClientFormat.Format(Localize(i == BingoBoard.RewardCount - 1 ? "$s_bingo_event_dialog_reward_condition_last" : "$s_bingo_event_dialog_reward_condition"), i + 1));
            receiveButtons[i] = Host.Child("m_receiveButton", rewardLists[i]);
            if (receiveButtons[i] != null) Listen(receiveButtons[i], () => board.SendReward(index));
            ShowRewardSlots(rewardLists[i], ev != null && i < ev.Rewards.Count ? ev.Rewards[i] : Array.Empty<GuildStorageItem>());
        }
        BindPanel(panels[0], "m_useFreeItem", "m_cancelFreeItem", "m_freeItemText", "m_freeItemIcon", "m_freeItemEffect", "m_freeItemSlot", 0, ev?.FreeItemId ?? 0);
        BindPanel(panels[1], "m_useCashItem", "m_cancelCashItem", "m_cashItemText", "m_cashItemIcon", "m_cashItemEffect", "m_cashItemSlot", 1, ev?.CashItemId ?? 0);
        description = Host.Child("m_description");
        if (description != null && ev != null)
            Host.Set(description, "htmlText", ClientFormat.Format(Localize("$s_bingo_event_description"), ItemName(ev.FreeItemId), ItemName(ev.CashItemId)));
        Refresh();
    }

    void Listen(object target, Action action)
    {
        Func<object[], object> f = _ => { Host.RT.Guard("bingo click", action); return null; };
        Host.Invoke(target, "addEventListener", "buttonClick", f, false, 0, false);
    }

    void BindPanel(Panel p, string use, string cancel, string text, string icon, string effect, string slot, int which, int itemId)
    {
        p.Use = Host.Child(use); p.Cancel = Host.Child(cancel); p.Text = Host.Child(text);
        p.Icon = Host.Child(icon); p.Effect = Host.Child(effect); p.Slot = Host.Child(slot);
        if (p.Use != null) Listen(p.Use, () => OnClickUseItem(which));
        if (p.Cancel != null) Listen(p.Cancel, () => OnClickCancelItem(which));
        if (p.Slot != null && itemId != 0) SetItem(p.Slot, new GuildStorageItem(itemId, board.ItemRank(itemId), 1, false, false, false, false));
        SetPanel(p, false);
    }

    /// <summary>FUN_140bb7fd0 (normal) and FUN_140bb8100 (selected): the icon label, the use and cancel buttons and the effect.</summary>
    void SetPanel(Panel p, bool selected)
    {
        if (p.Icon != null) Host.Invoke(p.Icon, "gotoAndPlay", selected ? "selected" : "nor");
        if (p.Use != null) Host.SetVisible(p.Use, !selected);
        if (p.Cancel != null) Host.SetVisible(p.Cancel, selected);
        if (p.Effect != null) Host.SetVisible(p.Effect, selected);
    }

    /// <summary>ASItemSlot::SetItem(id, rank, count).</summary>
    void SetItem(object slot, GuildStorageItem item)
    {
        var data = new List<(string, object)>();
        if (!ItemSlot.BuildById(data, item.ItemId, item.Rank, (uint)item.Count, Model, Model.ItemSlotSources))
        {
            if (item.ItemId != 0) return;
            data.Add(("itemID", 0u));
        }
        Host.Invoke(slot, "setSlotData", Host.Obj(data.ToArray()));
    }

    /// <summary>The slot groups m_slots0 and m_slots1 of a reward list: the group whose index + 1 is the item count is kept and filled, the other hidden.</summary>
    void ShowRewardSlots(object list, IReadOnlyList<GuildStorageItem> items)
    {
        for (int g = 0; g < 2; g++)
        {
            var group = Host.Child("m_slots" + g, list);
            if (group == null) continue;
            bool keep = g + 1 == items.Count;
            Host.SetVisible(group, keep);
            if (!keep) continue;
            for (int k = 0; k < items.Count; k++)
                if (Host.Child("m_slot" + k, group) is { } slot) SetItem(slot, items[k]);
        }
    }

    // ---- the server's state ----

    /// <summary>vfunc_79 (@0x140baf3a0): mode 0x14 sets the stage, the lists and today's numbers and refreshes the window; 0x15 takes the lists and updates the counts and rewards.</summary>
    public void OnState(BingoStateMessage m)
    {
        if (m == null) return;
        if (m.Mode == BingoStateMessage.Open)
        {
            time = board.ServerNow();
            stage = m.Stage;
            checkedNumbers = BingoBoard.ParseIntArray(m.Checked);
            received = BingoBoard.ParseIntArray(m.Received);
            called = new List<int>(m.Called);
            if (Loaded) Refresh();
        }
        else if (m.Mode == BingoStateMessage.Update)
        {
            checkedNumbers = BingoBoard.ParseIntArray(m.Checked);
            received = BingoBoard.ParseIntArray(m.Received);
            if (!Loaded) return;
            UpdateItemCounts();
            UpdateRewards();
        }
    }

    /// <summary>FUN_140bb14d0: the board, the item counts, today's numbers and the rewards (the window loaded only).</summary>
    public void Refresh()
    {
        if (!Loaded) return;
        BuildBoard();
        UpdateItemCounts();
        UpdateDailyNumbers();
        UpdateRewards();
    }

    int CompletedLines => BingoBoard.CountLines(stage, checkedNumbers);

    /// <summary>FUN_140bb1580: the numbers shuffled by the stage, each cell's text (today's numbers in the other clip), its label and the lines.</summary>
    void BuildBoard()
    {
        if (stage == 0) return;                     // m_cells always holds 25 slots (:749); a missing cell clip is skipped below (:760)
        cardNumbers = BingoBoard.MakeBoard(stage);
        for (int i = 0; i < cardNumbers.Count; i++)
        {
            if (cells[i] == null) continue;
            int v = cardNumbers[i];
            bool today = called.Contains(v);
            var shown = Host.Child(today ? "m_textFieldToday" : "m_textField", cells[i]);
            var hidden = Host.Child(today ? "m_textField" : "m_textFieldToday", cells[i]);
            if (hidden != null) Host.SetVisible(hidden, false);
            if (shown != null)
            {
                Host.SetVisible(shown, true);
                if (Host.Child("textField", shown) is { } tf) Host.Set(tf, "text", v.ToString());
            }
            bool isChecked = checkedNumbers.Contains(v);
            Host.Invoke(cells[i], "gotoAndPlay", isChecked ? "checked" : "nor");
            clickable[i] = !isChecked;
        }
        UpdateCompletedLines();
        SetCellsEnabled();
    }

    /// <summary>UpdateCompletedLines: each completed line's clip shown at "checked" and its five cells at "bingo".</summary>
    void UpdateCompletedLines()
    {
        lineDone = BingoBoard.CalcLines(cardNumbers, checkedNumbers);
        for (int i = 0; i < BingoBoard.LineCount; i++)
        {
            if (!lineDone[i]) continue;
            if (lines[i] != null)
            {
                Host.SetVisible(lines[i], true);
                Host.Invoke(lines[i], "gotoAndPlay", "checked");
            }
            foreach (int c in BingoBoard.LineCells(i))
                if (cells[c] != null) Host.Invoke(cells[c], "gotoAndPlay", "bingo");
        }
    }

    /// <summary>FUN_140bb3bd0: per cell the click is allowed by the state (0 none; 1 a called number not checked; 2 any number not checked) and its blind shows when not.</summary>
    void SetCellsEnabled()
    {
        if (cardNumbers.Count != cells.Length) return;
        for (int i = 0; i < cells.Length; i++)
        {
            if (cells[i] == null) continue;
            int v = cardNumbers[i];
            bool enabled = state switch
            {
                1 => called.Contains(v) && !checkedNumbers.Contains(v),
                2 => !checkedNumbers.Contains(v),
                _ => false,
            };
            Host.Set(cells[i], "enabled", enabled);
            if (Host.Child("m_blind", cells[i]) is { } blind) Host.SetVisible(blind, state != 0 && !enabled);
        }
    }

    /// <summary>UpdateItemCounts: the two panels' texts "X n" and the use buttons (enabled with a count; at all twelve lines the panels are normal and disabled);
    /// with no item left the panel of the state goes normal, the state is cleared and the cells disabled.</summary>
    void UpdateItemCounts()
    {
        int[] counts = { board.FreeCount(), board.CashCount() };
        bool full = CompletedLines == BingoBoard.LineCount;
        for (int w = 0; w < 2; w++)
        {
            var p = panels[w];
            if (p.Text != null) Host.Set(p.Text, "text", "X " + counts[w]);
            if (counts[w] > 0)
            {
                if (p.Use != null) Host.Set(p.Use, "enabled", !full);
                if (full) SetPanel(p, false);
            }
            else
            {
                if (p.Use != null) Host.Set(p.Use, "enabled", false);
                if (state == w + 1)
                {
                    SetPanel(p, false);
                    state = 0;
                    SetCellsEnabled();
                }
            }
        }
    }

    /// <summary>UpdateDailyNumbers (called.Count &lt;= 5): the list m_dailyList(count - 1) is shown, the others hidden, its cards carry the numbers.</summary>
    void UpdateDailyNumbers()
    {
        if (called.Count > 5) return;
        var daily = Host.Child("m_dailyNumber");
        if (daily == null) return;
        for (int i = 0; i < 5; i++)
        {
            var list = Host.Child("m_dailyList" + i, daily);
            if (list == null) continue;
            bool keep = i + 1 == called.Count;
            Host.SetVisible(list, keep);
            if (!keep) continue;
            for (int k = 0; k < called.Count; k++)
                if (Host.Child("m_numberCard" + k, list) is { } card && Host.Child("textField", card) is { } tf) Host.Set(tf, "text", called[k].ToString());
        }
    }

    /// <summary>FUN_140bb2720: per reward list received / normal / complete (the receive button is enabled and the effect of its item count shown only when complete).</summary>
    void UpdateRewards()
    {
        if (board.Event() is not { } ev || ev.Rewards.Count != BingoBoard.RewardCount) return;
        int lineCount = CompletedLines;
        for (int i = 0; i < BingoBoard.RewardCount; i++)
        {
            var list = rewardLists[i];
            if (list == null) continue;
            var button = receiveButtons[i];
            if (received.Contains(i)) { Host.Invoke(list, "gotoAndPlay", "received"); continue; }
            if (lineCount < i + 1 || (i == BingoBoard.RewardCount - 1 && lineCount != BingoBoard.LineCount))
            {
                Host.Invoke(list, "gotoAndPlay", "normal");
                if (button != null) Host.Set(button, "enabled", false);
                continue;
            }
            Host.Invoke(list, "gotoAndPlay", "complete");
            if (button != null) Host.Set(button, "enabled", true);
            for (int j = 0; j < 2; j++)
            {
                if (Host.Child("m_effect" + j, list) is not { } effect) continue;
                bool show = j == ev.Rewards[i].Count - 1;
                Host.SetVisible(effect, show);
                if (!show) continue;
                Host.Set(effect, "mouseChildren", false);
                Host.Set(effect, "mouseEnabled", false);
            }
        }
    }

    // ---- the clicks ----

    /// <summary>OnClickUseItem (data 0 free, 1 cash): the state, the picked panel selected and the other normal, the box that says how the item is used, then the board.</summary>
    public void OnClickUseItem(int which)
    {
        if (which is < 0 or > 1) return;
        state = which + 1;
        var ev = board.Event();
        if (state == 1)
        {
            ShowInfo(Localize("$s_bingo_event_click_normal"), NormalSound);
            SetPanel(panels[1], false);
            SetPanel(panels[0], true);
        }
        else
        {
            // uibingoeventdialog.cpp:684: ReplaceObjectAndValueWords on rare click info box
            ShowInfo(ReplaceWords(ClientFormat.Format(Localize("$s_bingo_event_click_rare"), ItemName(ev?.CashItemId ?? 0))), NormalSound);
            SetPanel(panels[1], true);
            SetPanel(panels[0], false);
        }
        CancelAnimation();
        BuildBoard();
    }

    /// <summary>OnClickCancelItem: that panel normal, no state, the board again.</summary>
    public void OnClickCancelItem(int which)
    {
        if (which is < 0 or > 1) return;
        SetPanel(panels[which], false);
        state = 0;
        CancelAnimation();
        BuildBoard();
    }

    void ShowInfo(string text, string sound)
    {
        var box = MessageBoxQueue.CreateWithCallback(text, 0, (_, _) => { msgOpen = false; return true; });
        Play(sound);
        msgOpen = true;
        ShowBox(box);
    }

    /// <summary>OnClickCell (data i): with the free item the number must be called and the item in the bag; with the cash item only the item; then the confirm box.</summary>
    public void OnClickCell(int index)
    {
        if (board.Event() is not { } ev || index < 0 || index >= cardNumbers.Count) return;
        int number = cardNumbers[index];
        int itemId;
        if (state == 1)
        {
            if (!called.Contains(number) || board.FreeCount() <= 0) return;
            itemId = ev.FreeItemId;
        }
        else if (state == 2)
        {
            if (board.CashCount() <= 0) return;
            itemId = ev.CashItemId;
        }
        else return;
        // uibingoeventdialog.cpp:622, :641: ReplaceObjectAndValueWords before CreateMessageBox
        string text = ReplaceWords(ClientFormat.Format(Localize("$s_bingo_event_check"), ItemName(itemId), number));
        var box = MessageBoxQueue.Create(1, text, this, index.ToString());
        Play(CheckSound);
        msgOpen = true;
        ShowBox(box);
    }

    string ReplaceWords(string text) => Model?.Tables.ReplaceObjectAndValueWords(text, Model.ShownSelfName) ?? text;

    /// <summary>OnMessage (@0x140baf990): yes (button 0) on a number not yet checked sends EventReward 0x16 and starts the mark's animation.
    /// It answers 0 either way (:476-494), so the box closes and the next one shows.</summary>
    public bool OnMessageBox(MessageBoxController sender, int button, string tag)
    {
        msgOpen = false;
        int index = Ms2.Formats.World.ReservedWords.Atoi(tag ?? "");
        if (button != 0 || state == 0 || index < 0 || index >= cardNumbers.Count || checkedNumbers.Contains(cardNumbers[index])) return false;
        if (!board.SendCheck(state, cardNumbers[index])) return false;
        if (cells[index] != null) Host.Set(cells[index], "enabled", false);
        clickable[index] = false;
        StartMarkAnimation(index);
        return false;
    }

    // ---- the animation ----

    /// <summary>FUN_140bb3050: the pen on the cell's check clip, then for every line the mark completes its five cells' flips and the line's clip; the lists take the new numbers.
    /// The cell flips are queued only for cells with a blind, whose blind is hidden then (uibingoeventdialog.cpp:1029-1035); each line that
    /// changed is announced with the count before the mark plus the lines changed so far (:1081). No check clip: nothing happens (:1008).</summary>
    void StartMarkAnimation(int index)
    {
        if (checks[index] == null) return;
        bool plus = state == 2;
        steps.Enqueue(new Step { Kind = 0, Clip = checks[index], Index = index, Plus = plus });
        var next = new List<int>(checkedNumbers) { cardNumbers[index] };
        var done = BingoBoard.CalcLines(cardNumbers, next);
        int before = CompletedLines, changed = 0;
        for (int i = 0; i < BingoBoard.LineCount; i++)
        {
            if (done[i] == lineDone[i]) continue;
            changed++;
            foreach (int c in BingoBoard.LineCells(i))
            {
                if (cells[c] == null || Host.Child("m_blind", cells[c]) is not { } blind) continue;
                steps.Enqueue(new Step { Kind = 2, Clip = cells[c], Index = c, Plus = plus });
                Host.SetVisible(blind, false);
            }
            steps.Enqueue(new Step { Kind = 1, Clip = lines[i], Index = i, Plus = plus });
            AnnounceLines(before + changed);
        }
        checkedNumbers = next;
        lineDone = done;
    }

    /// <summary>FUN_140bb4150: all twelve lines are announced, else a line count below the reward count (the loop's i == nLines).</summary>
    void AnnounceLines(int count)
    {
        if (count == BingoBoard.LineCount) SystemNotice(Localize("$s_bingo_event_complete_all_bingo"));
        else if (board.Event() is { } ev && count < ev.Rewards.Count)
            SystemNotice(ClientFormat.Format(Localize("$s_bingo_event_complete_bingo"), count));
    }

    /// <summary>FUN_140bb46e0: the steps are dropped (the pen clips hidden); at all twelve lines the firework plays.</summary>
    void CancelAnimation()
    {
        while (steps.Count > 0)
        {
            var s = steps.Dequeue();
            if (s.Kind == 0 && s.Clip != null) Host.SetVisible(s.Clip, false);
        }
        if (CompletedLines == BingoBoard.LineCount) PlayFirework();
    }

    void PlayFirework()
    {
        if (fireworkEffect == null) return;
        Host.SetVisible(fireworkEffect, true);
        Host.Invoke(fireworkEffect, "gotoAndPlay", 0);
        Play(SuccessSound);
    }

    string Label(object clip) => clip == null ? "" : Rt.ToString(Host.Get(clip, "currentLabel"));

    /// <summary>vfunc_72 (@0x140bafbc0): a new day closes the window with a box; the step queue runs no more often than every 100 ms.</summary>
    public void Tick(long nowMs)
    {
        if (!Loaded) return;
        long now = board.ServerNow();
        if (time != 0 && DtEventBoard.IsEarlierDay(time, now))
        {
            time = now;
            if (msgOpen) { CloseBox(); msgOpen = false; }
            ShowBox(MessageBoxQueue.CreateWithCallback(Localize("$s_bingo_event_change_day"), 0, (_, _) => { msgOpen = false; Close(); return true; }));
        }
        if (steps.Count == 0 || nowMs - tickMs < 100) return;
        var s = steps.Peek();
        if (s.Clip == null) { steps.Dequeue(); return; }
        switch (s.Kind)
        {
            case 0:
            case 1:
                if (!s.Started)
                {
                    s.Started = true;
                    Host.SetVisible(s.Clip, true);
                    Host.Invoke(s.Clip, "gotoAndPlay", "appear");
                    if (Host.Child("m_penIcon", s.Clip) is not { } pen) { steps.Dequeue(); return; }
                    Host.Invoke(pen, "gotoAndPlay", s.Plus ? "magicpencil_plus" : "magicpencil");
                }
                else if (s.Kind == 0 && Label(s.Clip) == "end" && s.Index != -1)
                {
                    Host.SetVisible(s.Clip, false);
                    if (cells[s.Index] != null) Host.Invoke(cells[s.Index], "gotoAndPlay", "checked");
                    steps.Dequeue();
                }
                else if (s.Kind == 1 && Label(s.Clip) == "checked") steps.Dequeue();
                break;
            default:
                if (Label(s.Clip) == "checked")      // a cell already flipped by an earlier line is popped as it is
                {
                    Host.Invoke(s.Clip, "gotoAndPlay", "flip");
                    tickMs = nowMs;
                }
                steps.Dequeue();
                break;
        }
        if (steps.Count == 0)                       // the same tick as the last pop (:584-590)
        {
            SetCellsEnabled();
            Play(LineSound);
            if (CompletedLines == BingoBoard.LineCount) PlayFirework();
        }
    }

    /// <summary>vfunc_26: the members and lists are dropped; the stage, state, message flag and times cleared.</summary>
    void Reset()
    {
        stage = 0;
        checkedNumbers = new(); received = new(); called = new(); cardNumbers = new();
        lineDone = new bool[BingoBoard.LineCount];
        Array.Clear(cells); Array.Clear(checks); Array.Clear(lines); Array.Clear(clickable);
        Array.Clear(rewardLists); Array.Clear(receiveButtons);
        foreach (var p in panels) p.Clear();
        steps.Clear();
        board5 = board4 = fireworkEffect = description = null;
        state = 0;
        msgOpen = false;
        time = 0;
        tickMs = 0;
    }
}
