using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net;
using Ms2.Net.Wire;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIWorldChampionRewardDialog (client/ms2/uiworldchampionrewarddialog.cpp, UI id 0x4f68, type name
/// "WorldChampionRewardDialog", movie uiworldchampionrewarddialog): the world champion season's steps, ten per page, and the
/// selected step's reward items, with the move to the season's field. The game menu's SendWorldChampionMode8 asks the season
/// (WorldChampion u8 8) or closes the open dialog; the inbound WorldChampion packet (its handler registered in the ctor, so it
/// is read while closed) fills it and opens it. Tween on.
/// </summary>
public sealed class WorldChampionRewardDialogController : UiController
{
    public override string Movie => "uiworldchampionrewarddialog";
    protected override bool TweenEnabled => true;   // UIWorldChampionRewardDialog ctor: SetTweenEnabled(1) (uiworldchampionrewarddialog.cpp:194)
    public override string TypeName => Name;
    public const string Name = "WorldChampionRewardDialog";
    public const int UiId = 0x4f68;
    public const int StepsPerPage = 10;
    /// <summary>EnsureItemSlots / FUN_140febc40: the reward slots' x step.</summary>
    public const int SlotStep = 70;

    protected override string EntityMethod => "alignment";   // Dialog's

    /// <summary>FUN_140710590 (the packet send).</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>FUN_141924680: the dialog's open (the HUD loads the movie).</summary>
    public Action Open = () => { };
    /// <summary>The local player's level (avatar vfunc_78), null without a local player.</summary>
    public Func<ushort?> LocalLevel = () => null;
    /// <summary>WorldService::GetFieldId.</summary>
    public Func<int> CurrentField = () => 0;
    /// <summary>CStringTable::FUN_141811980(3, id): the map name.</summary>
    public Func<int, string> MapName = _ => "";
    /// <summary>ShowSystemNotice(text, 1, 1).</summary>
    public Action<string> SystemNotice = _ => { };
    /// <summary>FUN_140d73ff0(key) / ShowMessageBoxWithCallback(text, 0, ...): an OK box.</summary>
    public Action<string> OkBox = _ => { };
    /// <summary>ShowYesNoMessageBox(callback, text): the callback gets the box's result, 0 for yes.</summary>
    public Action<string, Action<int>> YesNoBox = (_, _) => { };

    /// <summary>m_season, m_start, m_end (unix seconds), m_maxStep, m_step, m_field, m_selected, m_page, m_maxPage.</summary>
    public uint Season { get; private set; }
    public long Start { get; private set; }
    public long End { get; private set; }
    public byte MaxStep { get; private set; }
    public byte Step { get; private set; }
    public int Field { get; private set; }
    public byte Selected { get; private set; }
    public byte Page { get; private set; }
    public byte MaxPage { get; private set; }
    /// <summary>m_rewardVector: the reward id of each step.</summary>
    public IReadOnlyList<uint> Rewards => rewards;
    List<uint> rewards = new();

    readonly List<object> stepSlots = new(), stepButtons = new(), items = new();
    object prev, next, move, title, area;

    string Common(string key) => Host?.Model?.Tables?.Common(key) ?? Model?.Tables?.Common(key) ?? "";
    /// <summary>The tables before the movie loads (the packet reads them while closed).</summary>
    public UiModel Model;

    /// <summary>vfunc_26 @0x140feb0d0: UIDialog's, the reward ids, the slots, buttons and items dropped.</summary>
    protected internal override void OnUnload()
    {
        rewards.Clear();
        stepSlots.Clear();
        stepButtons.Clear();
        items.Clear();
        prev = next = move = title = area = null;
    }

    /// <summary>OnLoadComplete @0x140fea140: UIDialog's, the drag bar, the close button, the web guide button hidden
    /// (FUN_1419260d0(name, 0)); m_stepSlot0..9 with each one's m_levelButton (its click the 1-based slot index); m_prevPage,
    /// m_nextPage, m_moveFieldButton, the m_rewardTitle label and m_rewardItemArea with their clicks; then Refresh
    /// (FUN_140feb6b0).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        BindDragBar();   // BindDragBar("m_dragBar")
        if (Find("m_closeButton") is { } close) Click(close, Close);
        else Host.RT.NoteMissing("world champion reward dialog: m_closeButton");
        BindWebGuideButton("m_webGuideButton");   // FUN_1419260d0(name, 0)
        for (int i = 0; i < StepsPerPage; i++)
        {
            if (Find("m_stepSlot" + i) is not { } slot) break;   // FUN_140bc7a40: m_stepSlot0.. up to 10, stopping at the first missing
            if (Find("m_levelButton", slot) is not { } button) { Host.RT.NoteMissing("world champion reward dialog: m_levelButton"); return; }
            stepSlots.Add(slot);
            stepButtons.Add(button);
            byte n = (byte)stepButtons.Count;
            Click(button, () => OnStepClick(n));
        }
        prev = Find("m_prevPage");
        next = Find("m_nextPage");
        move = Find("m_moveFieldButton");
        title = Find("m_rewardTitle");
        area = Find("m_rewardItemArea");
        if (prev == null || next == null || move == null || title == null || area == null)
        {
            Host.RT.NoteMissing("world champion reward dialog: a page, move, title or area child");
            return;
        }
        Click(prev, OnPrevPageClick);
        Click(next, OnNextPageClick);
        Click(move, OnMoveFieldClick);
        Refresh();
    }

    /// <summary>FUN_140bc74a0 / FUN_140bc71c0: the named child (getChildByName; the movie's slots are stage instances, not class
    /// members), else the first match below it.</summary>
    object Find(string name, object parent = null)
    {
        var p = parent ?? Host.Entity;
        if (Host.Child(name, p) is { } c) return c;
        return Host.FindNamed(name, p as AsDisplayObject);
    }

    void Click(object button, Action a)
    {
        Func<object[], object> f = _ => { a(); return null; };
        Host.Invoke(button, "addEventListener", "buttonClick", f, false, 0, false);   // ASButton::AddClickHandler
    }

    /// <summary>OnPacket @0x140feb1b0: 8 the season, 10 the next season's box, 11 the no-season notice.</summary>
    public void OnPacket(WorldChampionMessage m)
    {
        switch (m)
        {
            case WorldChampionSeason s: OnSeasonReward(s); break;
            case WorldChampionNextSeason n:
                // OnNextSeasonPacket @0x140feb440: the date as FUN_14083bab0 with "/"
                OkBox(ClientFormat.Format(Common("s_world_champion_msg_next_season"), AchieveTexts.FormatDate(n.Begin)));
                break;
            case WorldChampionOther { Mode: WorldChampionMessage.NoSeasonMode }:
                SystemNotice(Common("s_world_champion_msg_not_found_season"));
                break;
        }
    }

    /// <summary>OnSeasonRewardPacket @0x140feb2c0: the season kept, the selected step the current one, the page from it; open,
    /// Refresh, else the open.</summary>
    public void OnSeasonReward(WorldChampionSeason s)
    {
        rewards = new List<uint>(s.Rewards);
        Season = s.Season;
        Start = s.Start;
        End = s.End;
        MaxStep = s.MaxStep;
        Step = s.Step;
        Field = s.Field;
        Selected = Step;
        UpdatePageFromStep();
        if (IsLoaded) Refresh();
        else Open();
    }

    /// <summary>FUN_141924630: the movie is loaded.</summary>
    public bool IsLoaded => Host?.Entity != null && !IsClosed;

    /// <summary>SendWorldChampionMode8 @0x140feb5b0: an open dialog closes (vfunc_67), else WorldChampion u8 8 is sent.</summary>
    public void SendMode8()
    {
        if (IsLoaded) { Close(); return; }
        Send(new WorldChampionRequest(WorldChampionRequest.Open));
    }

    /// <summary>UpdatePageFromStep @0x140feb630: with steps and the current step in range, the last page and the current
    /// step's page.</summary>
    void UpdatePageFromStep()
    {
        if (MaxStep < 1 || Step > MaxStep) return;
        MaxPage = (byte)((MaxStep - 1) / StepsPerPage);
        Page = (byte)((Step - 1) / StepsPerPage);
    }

    /// <summary>FUN_140feb6b0 @0x140feb6b0: the steps, the reward, then m_curSeason's html text s_world_champion_season_info
    /// (the season, its start and end as FormatMonthDayHourMinuteSecond).</summary>
    public void Refresh()
    {
        if (Host?.Entity == null) return;
        RefreshSteps();
        RefreshReward();
        string text = ClientFormat.Format(Common("s_world_champion_season_info"), Season, MonthDayHourMinuteSecond(Start), MonthDayHourMinuteSecond(End));
        if (Find("m_curSeason") is { } cur) Host.Set(cur, "htmlText", text);   // SetChildHtmlText
    }

    /// <summary>FormatMonthDayHourMinuteSecond @0x140b8ed80 (clientdatetimehelpers): s_common_month_date_hour_min_sec of the
    /// local time.</summary>
    string MonthDayHourMinuteSecond(long time)
    {
        var t = MsTime.LocalTm(time);
        return ClientFormat.Format(Common("s_common_month_date_hour_min_sec"), t.Month, t.Day, t.Hour, t.Minute, t.Second);
    }

    /// <summary>FUN_140feb870 @0x140feb870: slot i shows step page * 10 + i + 1; past the last step it hides, else it shows
    /// with the button's label s_world_champion_step_button, selected for the selected step, and the frame "finish" below
    /// the current step, "process" on it and "hold" above it.</summary>
    void RefreshSteps()
    {
        for (int i = 0; i < stepSlots.Count && i < stepButtons.Count; i++)
        {
            byte step = (byte)(Page * StepsPerPage + i + 1);
            var slot = stepSlots[i];
            if (step > MaxStep) { Host.SetVisible(slot, false); continue; }
            Host.SetVisible(slot, true);
            Host.Set(stepButtons[i], "label", ClientFormat.Format(Common("s_world_champion_step_button"), step));
            Host.Set(stepButtons[i], "selected", Selected == step);
            Host.Invoke(slot, "gotoAndStop", step < Step ? "finish" : step == Step ? "process" : "hold");
        }
    }

    /// <summary>The frame a step slot shows, for checks.</summary>
    public string StepFrame(byte step) => step < Step ? "finish" : step == Step ? "process" : "hold";

    /// <summary>FUN_140febc40 @0x140febc40: with the title, the area and a local player. A selected step past the reward ids
    /// shows s_world_champion_clear_title, hides the area and shows m_clearIcon; else the title s_world_champion_reward_title,
    /// the area shown, m_clearIcon hidden, and the step's reward items at the player's level in the area's slots (70 apart,
    /// spare slots hidden at 0,0), the area centred on the dialog's width.</summary>
    void RefreshReward()
    {
        if (title == null || area == null) return;
        if (LocalLevel() is not { } level) return;
        int index = Selected - 1;
        var clear = Find("m_clearIcon");
        if (index < 0 || index >= rewards.Count)
        {
            Host.Set(title, "text", Common("s_world_champion_clear_title"));
            Host.SetVisible(area, false);
            if (clear != null) Host.SetVisible(clear, true);
            return;
        }
        Host.Set(title, "text", ClientFormat.Format(Common("s_world_champion_reward_title"), Selected));
        Host.SetVisible(area, true);
        if (clear != null) Host.SetVisible(clear, false);
        var result = new QuestRewards.RewardResult();
        if (Host.Model?.Tables?.RewardContents is not { } table || !table.GetReward(rewards[index], level, result)) return;
        EnsureItemSlots(result.Items.Count);
        for (int i = 0; i < items.Count; i++)
        {
            var slot = items[i];
            if (i >= result.Items.Count)
            {
                Host.Set(slot, "x", 0);
                Host.Set(slot, "y", 0);
                Host.SetVisible(slot, false);
                continue;
            }
            Host.SetVisible(slot, true);
            var it = result.Items[i];
            var data = new List<(string, object)>();
            if (ItemSlot.BuildById(data, (int)it.ItemId, it.Rank, (uint)it.Count, Host.Model, Host.Model.ItemSlotSources))
                Host.Invoke(slot, "setSlotData", Host.Obj(data.ToArray()));
            Host.Set(slot, "x", i * SlotStep);
            Host.Set(slot, "y", 0);
        }
        int width = (int)Math.Ceiling(Rt.ToNumber(Host.Get(Host.Entity, "width")));
        int areaWidth = (int)Math.Ceiling(Rt.ToNumber(Host.Get(area, "width")));
        int y = (int)Rt.ToNumber(Host.Get(area, "y"));
        Host.Set(area, "x", (width - areaWidth) / 2);
        Host.Set(area, "y", y);
    }

    /// <summary>The reward slots made so far, for checks.</summary>
    public IReadOnlyList<object> ItemSlots => items;

    /// <summary>EnsureItemSlots @0x140fec540: export_slot item slots added to the area up to the count.</summary>
    void EnsureItemSlots(int count)
    {
        if (items.Count >= count || area == null) return;
        var cls = Host.RT.GetClass("export_slot");
        if (cls == null) { Host.RT.NoteMissing("world champion reward dialog: export_slot"); return; }
        while (items.Count < count)
        {
            object v = null;
            Host.RT.Guard("create export_slot", () => v = Host.RT.Construct(cls, Array.Empty<object>()));
            if (v is not AsObject) return;
            Host.Invoke(area, "addChild", v);
            items.Add(v);
        }
    }

    /// <summary>OnStepClick @0x140fec200: the selected step page * 10 + the slot's 1-based index, then Refresh.</summary>
    public void OnStepClick(byte n)
    {
        Selected = (byte)(Page * StepsPerPage + n);
        Refresh();
    }

    /// <summary>OnPrevPageClick @0x140fec260: the page before, the steps only.</summary>
    public void OnPrevPageClick()
    {
        if (Page <= 0) return;
        Page--;
        RefreshSteps();
    }

    /// <summary>OnNextPageClick @0x140fec2b0: the page after up to the last, the steps only.</summary>
    public void OnNextPageClick()
    {
        if (Page >= MaxPage) return;
        Page++;
        RefreshSteps();
    }

    /// <summary>FUN_140fec310 @0x140fec310: on the season's field the box s_world_champion_msg_current_field; else the yes/no
    /// box s_world_champion_msg_move_field with the field's name, yes sending WorldChampion u8 9 (SendWorldChampionMode9
    /// @0x140fec4c0).</summary>
    public void OnMoveFieldClick()
    {
        if (CurrentField() == Field)
        {
            OkBox(Common("s_world_champion_msg_current_field"));
            return;
        }
        YesNoBox(ClientFormat.Format(Common("s_world_champion_msg_move_field"), MapName(Field)), result =>
        {
            if (result != 0) return;
            Send(new WorldChampionRequest(WorldChampionRequest.Move));
        });
    }
}
