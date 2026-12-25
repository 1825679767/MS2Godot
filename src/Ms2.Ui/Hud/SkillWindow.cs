namespace Ms2.Ui.Hud;

/// <summary>What lies under a point of the skill window.</summary>
public enum SkillPart { None, Panel, DragBar, Close, Tab, AddTab, Rank, Lapenshard, Point, Skill, Prev, Next, Apply, Reset, Distribute, UseTab }

/// <summary>A part of the window and which one of its kind (the tab, the rank button, the place in <see cref="SkillWindow.Skills"/>).</summary>
public readonly record struct SkillWindowHit(SkillPart Part, int Index = 0)
{
    // the record's own go through the enum's boxing comparer
    public bool Equals(SkillWindowHit o) => Part == o.Part && Index == o.Index;
    public override int GetHashCode() => (int)Part * 397 ^ Index;
}

/// <summary>What of the window has to be drawn again.</summary>
[Flags]
public enum SkillDirty { None = 0, Tabs = 1, Body = 2, Points = 4, Buttons = 8, Ranks = 16, Close = 32, Tree = 64, Motion = 128, All = 255 }

/// <summary>
/// The skill window's state and input, without the engine: what stands where (measured from the player's own window at its
/// authored size), which part is under the mouse, and what a press, a drag or a right click does. The content comes from
/// <see cref="SkillBookTreeController"/>; nothing here knows a rule of the skill tree.
/// </summary>
public sealed partial class SkillWindow : ISkillWindow, IDrawnWindow
{
    public const double Width = 940, Height = 932;
    /// <summary>What the window's frame takes, more than the panel the stage counts; the title's icon stands above it.</summary>
    public const double FrameWidth = 969, FrameHeight = 941;
    public const double BarWidth = 860, BarHeight = 56;
    public const double CloseX = 927, CloseY = 19, CloseWidth = 24, CloseHeight = 24;
    public const double TabX = 13, TabY = 60, TabStep = 171, TabWidth = 170, TabHeight = 32, AddWidth = 72;
    public const double RankX = 50, RankWidth = 68, RankHeight = 100, LapenshardY = 390;
    public const double PointX = 19, PointY = 886, PointWidth = 274, PointHeight = 39;
    /// <summary>What a skill's and the points' tooltip stand beside: the movie's parts with all that is in them.</summary>
    public const double SkillTipWidth = 199.9, SkillTipHeight = 208.7, PointTipHeight = 49;
    public const double TreeX = 290, TreeY = 119, ColumnStep = 180, RowStep = 128;
    public const double IconX = 7, IconY = 13, IconSize = 60, SlotWidth = 74, SlotHeight = 84;
    public const double PrevX = -17, NextX = 60, StepY = 76, StepWidth = 32, StepHeight = 37;
    public const double ButtonY = 885, ButtonHeight = 37;
    public const int MaxTabs = 3;
    /// <summary>The tree and its left column, that the slots stand on.</summary>
    static readonly double[] RankY = { 114, 251 };

    // plain arrays and no lists of own structs or tables of numbers: a release build does not hold their code and would compile it at the first open
    long[] tabIds = [];
    string[] tabNames = [];
    SkillSlotInfo[] skills = new SkillSlotInfo[32];
    string[] marks = new string[32];                                // a skill's needed-skill mark, null while it is off
    int[] effects = new int[32];                                    // how often its level change light played
    SkillDirty dirty;
    ulong dirtySkills;
    double mouseX, mouseY, pressX, pressY;
    bool barTaken;
    uint pressedSkill, hoverSkill;

    // ---- what the canvas and the host give

    /// <summary>Something has to be drawn again (told once until it is taken).</summary>
    public Action Changed { get; set; }
    public Func<UiHost, Ms2.Avm2.AsObject> Opening;
    /// <summary>A callback of the window, by the name the movie calls it with.</summary>
    public Action<string, object[]> Report;
    /// <summary>The mouse came to a skill (true) or left it: the controller marks the skills it still needs.</summary>
    public Action<uint, bool> NeedsOf;
    public Action<SkillWindowHit, SkillWindowHit> Hovered;
    public Action<uint> SkillDrag;
    public Action WindowDrag, WindowDrop, CloseAsked;
    /// <summary>The look of a book slot.</summary>
    public Func<int, SkillSlotLook> LookAt;

    // ---- what is shown

    public int TabCount => tabIds.Length;
    public string TabName(int i) => tabNames[i];
    public int SelectedTab { get; private set; }
    /// <summary>The skills of the shown tree.</summary>
    public int SkillCount { get; private set; }
    public ref readonly SkillSlotInfo Skill(int i) => ref skills[i];
    public int Job { get; private set; }
    public int Rank { get; private set; } = 1;
    public bool RankButtons { get; private set; }
    public int Remain { get; private set; }
    public bool RemainChanged { get; private set; }
    public bool CanApply { get; private set; }
    public bool CanReset { get; private set; }
    public bool CanDistribute { get; private set; }
    /// <summary>The shown tab is the one in use.</summary>
    public bool Current { get; private set; } = true;
    public bool CanAddTab => TabCount is > 0 and < MaxTabs;
    /// <summary>The skill whose picture hangs at the mouse, 0 for none.</summary>
    public uint Dragged { get; private set; }
    public SkillWindowHit Hover { get; private set; }
    public SkillWindowHit Pressed { get; private set; }
    bool strayed;
    /// <summary>The part that looks pressed: until the held mouse has left it once; back on it, it looks as any part under the mouse.</summary>
    public SkillWindowHit Down => strayed ? default : Pressed;

    // the movie's window with its emblem and shadow, which stand out past the panel
    public (double Width, double Height) CentredSize => Whole ?? (972, 951);
    /// <summary>The size of a screen that another layout fills with what this window knows; null for the window itself.</summary>
    public (double Width, double Height)? Whole { get; init; }
    public bool CoversStage => Whole != null;
    /// <summary>The back key's step inside that layout.</summary>
    public Func<bool> Stepped;
    public bool StepBack() => Stepped?.Invoke() == true;

    public Ms2.Avm2.AsObject Open(UiHost host) => Opening(host);

    public static (double X, double Y) SkillPlace(in SkillSlotInfo s) => (TreeX + s.X * ColumnStep, TreeY + s.Y * RowStep);
    public static double RankTop(int i) => RankY[i];
    public double AddTabX => TabX + TabStep * TabCount;
    public SkillSlotLook Look(int i) => LookAt?.Invoke(skills[i].Index) ?? default;
    /// <summary>The needed-skill mark's text, null without one.</summary>
    public string Mark(uint skill) => IndexOf(skill) is >= 0 and var i ? marks[i] : null;
    /// <summary>How often the level change light of a skill played.</summary>
    public int Effect(uint skill) => IndexOf(skill) is >= 0 and var i ? effects[i] : 0;

    public int IndexOf(uint skill)
    {
        for (int i = 0; i < SkillCount; i++) if (skills[i].Id == skill) return i;
        return -1;
    }

    /// <summary>A right click puts the skill on the quick slots. Asks the tree and not the slot's look: after a tab change the slots
    /// still are the other tab's.</summary>
    public bool CanPutOnBar(int i) => i >= 0 && i < SkillCount && skills[i] is { Learn: true, Disable: false, Change: false, Passive: false };
    /// <summary>The skill can be dragged to the quick slots: every active one, learnt or not, as in the original window.</summary>
    public bool CanDrag(int i) => i >= 0 && i < SkillCount && Look(i) is { NoDrag: false, Icon: not null };

    // ---- drawing again

    public bool Dirty => dirty != 0 || dirtySkills != 0;
    public SkillDirty TakeDirty() { var d = dirty; dirty = 0; return d; }
    /// <summary>The skills to draw again, a bit for each of the first 64 (a tree has far fewer).</summary>
    public ulong TakeSkills() { var d = dirtySkills; dirtySkills = 0; return d; }

    void Mark(SkillDirty what)
    {
        if ((dirty & what) == what) return;
        bool first = !Dirty;
        dirty |= what;
        if (first) Changed?.Invoke();
    }

    void MarkSkill(int i)
    {
        if (i is < 0 or > 63 || (dirtySkills & 1UL << i) != 0) return;
        bool first = !Dirty;
        dirtySkills |= 1UL << i;
        if (first) Changed?.Invoke();
    }

    public bool Pressing => Pressed.Part != SkillPart.None;
    public bool TooltipWaits => Pressing && !(strayed && Hover == Pressed);
    public bool Counting => false;
    public void Advance(double dt) { }
    public bool Wheel(double x, double y, int notches) => false;
    public void Wake() => Mark(SkillDirty.Motion);
    public void MarkAll() { Mark(SkillDirty.All); for (int i = 0; i < SkillCount; i++) MarkSkill(i); }

    void MarkHit(SkillWindowHit h)
    {
        switch (h.Part)
        {
            case SkillPart.Close: Mark(SkillDirty.Close); break;
            case SkillPart.Tab or SkillPart.AddTab: Mark(SkillDirty.Tabs); break;
            case SkillPart.Rank or SkillPart.Lapenshard: Mark(SkillDirty.Ranks); break;
            case SkillPart.Skill or SkillPart.Prev or SkillPart.Next: MarkSkill(h.Index); break;
            case SkillPart.Apply or SkillPart.Reset or SkillPart.Distribute or SkillPart.UseTab: Mark(SkillDirty.Buttons); break;
        }
    }

    // ---- the controller's side

    public void SetTabs(long[] ids, string[] names, int selected)
    {
        (tabIds, tabNames) = (ids, names);
        SelectedTab = Math.Clamp(selected, 0, Math.Max(0, TabCount - 1));
        if (Pressed.Part is SkillPart.Tab or SkillPart.AddTab) SetPressed(default);
        Mark(SkillDirty.Tabs);
        Rehover();
    }

    public void RenameTab(long id, string name)
    {
        for (int i = 0; i < TabCount; i++) if (tabIds[i] == id) tabNames[i] = name;
        Mark(SkillDirty.Tabs);
    }

    public void SetJob(int job, int rank, bool rankButtons)
    {
        if ((job, rank, rankButtons) == (Job, Rank, RankButtons)) return;
        (Job, Rank, RankButtons) = (job, rank, rankButtons);
        Mark(SkillDirty.Body | SkillDirty.Ranks | SkillDirty.Points);
        Rehover();
    }

    public void SetRemainPoint(int remain, bool changed)
    {
        if ((remain, changed) == (Remain, RemainChanged)) return;
        (Remain, RemainChanged) = (remain, changed);
        Mark(SkillDirty.Points);
    }

    public void SetButtons(bool apply, bool reset, bool? current, bool distribute)
    {
        bool cur = current ?? Current;
        if ((apply, reset, cur, distribute) == (CanApply, CanReset, Current, CanDistribute)) return;
        (CanApply, CanReset, Current, CanDistribute) = (apply, reset, cur, distribute);
        Mark(SkillDirty.Buttons);
        Rehover();
    }

    public void ResetTree()
    {
        SkillCount = 0;
        Array.Clear(marks);
        Array.Clear(effects);
        dirtySkills = 0;
        Mark(SkillDirty.Tree);
        if (Pressed.Part is SkillPart.Skill or SkillPart.Prev or SkillPart.Next) SetPressed(default);
        // the skills come back one by one: the mouse finds what is under it again as they do (SetSkill)
        if (Hover.Part is SkillPart.Skill or SkillPart.Prev or SkillPart.Next) SetHover(new SkillWindowHit(SkillPart.Panel));
    }

    /// <summary>The skill with its level text read out of the markup.</summary>
    static SkillSlotInfo Read(in SkillSlotInfo skill)
    {
        if (skill.Level == null || skill.Level.IndexOf('<') < 0) return skill;
        int at = skill.Level.IndexOf('#'), color = -1;
        if (at >= 0 && at + 7 <= skill.Level.Length
            && int.TryParse(skill.Level.AsSpan(at + 1, 6), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out int c)) color = c;
        return skill with { Level = Ms2.Formats.Options.OptionSearch.PlainText(skill.Level), LevelColor = color };
    }

    public void SetSkill(in SkillSlotInfo skill)
    {
        int i = IndexOf(skill.Id);
        if (i >= 0) { UpdateSkill(skill); return; }
        if (SkillCount == skills.Length)
        {
            var more = new SkillSlotInfo[SkillCount * 2];
            for (int n = 0; n < SkillCount; n++) more[n] = skills[n];
            skills = more;
            Array.Resize(ref marks, more.Length);
            Array.Resize(ref effects, more.Length);
        }
        skills[SkillCount++] = Read(skill);
        Mark(SkillDirty.Tree);
        MarkSkill(SkillCount - 1);
        Rehover();
    }

    public void UpdateSkill(in SkillSlotInfo skill)
    {
        int i = IndexOf(skill.Id);
        if (i < 0) return;
        var s = Read(skill);
        if (skills[i] == s) return;
        skills[i] = s;
        MarkSkill(i);
    }

    public void SlotChanged(int slot)
    {
        for (int i = 0; i < SkillCount; i++) if (skills[i].Index == slot) { MarkSkill(i); return; }
    }

    public void PlayChangeEffect(uint skill)
    {
        int i = IndexOf(skill);
        if (i < 0) return;
        effects[i]++;
        MarkSkill(i);
    }

    public void RequireEffect(uint skill, bool on, string text)
    {
        int i = IndexOf(skill);
        if (i < 0 || !on && marks[i] == null) return;
        marks[i] = on ? Ms2.Formats.Options.OptionSearch.PlainText(text) ?? "" : null;
        MarkSkill(i);
    }

    /// <summary>No skill is marked as needed any more.</summary>
    public void ClearMarks()
    {
        for (int i = 0; i < SkillCount; i++)
            if (marks[i] != null) { marks[i] = null; MarkSkill(i); }
    }

    // ---- the mouse

    public SkillWindowHit HitTest(double x, double y)
    {
        if (In(x, y, CloseX, CloseY, CloseWidth, CloseHeight)) return new(SkillPart.Close);
        for (int i = 0; i < TabCount; i++) if (In(x, y, TabX + i * TabStep, TabY, TabWidth, TabHeight)) return new(SkillPart.Tab, i);
        if (CanAddTab && In(x, y, AddTabX, TabY, AddWidth, TabHeight)) return new(SkillPart.AddTab);
        // a later skill lies over an earlier one, its buttons over its slot
        for (int i = SkillCount - 1; i >= 0; i--)
        {
            var (sx, sy) = SkillPlace(skills[i]);
            double lx = x - sx, ly = y - sy;
            if (In(lx, ly, NextX, StepY, StepWidth, StepHeight)) return new(SkillPart.Next, i);
            if (In(lx, ly, PrevX, StepY, StepWidth, StepHeight)) return new(SkillPart.Prev, i);
            if (In(lx, ly, 0, 0, SlotWidth, SlotHeight)) return new(SkillPart.Skill, i);
        }
        if (RankButtons)
            for (int i = 0; i < 2; i++) if (In(x, y, RankX, RankY[i], RankWidth, RankHeight)) return new(SkillPart.Rank, i);
        if (In(x, y, RankX, LapenshardY, RankWidth, RankHeight)) return new(SkillPart.Lapenshard);
        if (In(x, y, 506, ButtonY, 156, ButtonHeight)) return new(SkillPart.Apply);
        if (In(x, y, 400, ButtonY, 106, ButtonHeight)) return new(SkillPart.Reset);
        if (In(x, y, 294, ButtonY, 106, ButtonHeight)) return new(SkillPart.Distribute);
        if (In(x, y, 825, ButtonY, 125, ButtonHeight) && x < Width) return new(SkillPart.UseTab);
        if (In(x, y, PointX, PointY, PointWidth, PointTipHeight)) return new(SkillPart.Point);
        if (In(x, y, 0, 0, BarWidth, BarHeight)) return new(SkillPart.DragBar);
        return In(x, y, 0, 0, Width, Height) ? new(SkillPart.Panel) : default;
    }

    static bool In(double x, double y, double left, double top, double w, double h) => x >= left && y >= top && x < left + w && y < top + h;

    /// <summary>The part answers a press.</summary>
    public bool Enabled(SkillWindowHit h) => h.Part switch
    {
        SkillPart.Prev => h.Index < SkillCount && skills[h.Index].CanPrev,
        SkillPart.Next => h.Index < SkillCount && skills[h.Index].CanNext,
        SkillPart.Apply => CanApply,
        SkillPart.Reset => CanReset,
        SkillPart.Distribute => CanDistribute,
        SkillPart.UseTab => !Current,
        _ => true,
    };

    void Rehover() { if (Hover.Part != SkillPart.None) SetHover(HitTest(mouseX, mouseY)); }

    void SetHover(SkillWindowHit to)
    {
        uint skill = SkillOf(to);
        if (to == Hover && skill == hoverSkill) return;
        var from = Hover;
        // the skill the mouse left may not be in the tree any more
        if (hoverSkill != 0 && from.Part == SkillPart.Skill && (to.Part != SkillPart.Skill || skill != hoverSkill)) NeedsOf?.Invoke(hoverSkill, false);
        (Hover, hoverSkill) = (to, skill);
        if (from == Pressed && to != from) strayed = true;
        MarkHit(from);
        MarkHit(to);
        if (to.Part == SkillPart.Skill && Pressed.Part == SkillPart.None) NeedsOf?.Invoke(skill, true);
        Hovered?.Invoke(from, to);
    }

    uint SkillOf(SkillWindowHit h) => h.Part is SkillPart.Skill or SkillPart.Prev or SkillPart.Next && h.Index < SkillCount ? skills[h.Index].Id : 0;

    void SetPressed(SkillWindowHit to)
    {
        pressedSkill = SkillOf(to);
        if (to == Pressed) return;
        var from = Pressed;
        (Pressed, strayed) = (to, false);
        MarkHit(from);
        MarkHit(to);
    }

    public void MouseMove(double x, double y)
    {
        (mouseX, mouseY) = (x, y);
        SetHover(HitTest(x, y));
        if (Pressed.Part != SkillPart.Skill || Math.Abs(x - pressX) < DragStart && Math.Abs(y - pressY) < DragStart) return;
        uint skill = pressedSkill;
        SetPressed(default);
        if (CanDrag(IndexOf(skill))) SkillDrag?.Invoke(skill);
    }

    const double DragStart = 4;

    public void MouseGone()
    {
        SetHover(default);
        DropBar();
        SetPressed(default);
    }

    static readonly PressSounds PartSounds = PressSounds.Of(
        (SkillPart.None, "no part"), (SkillPart.Panel, "the window's picture"), (SkillPart.DragBar, "the title bar"),
        (SkillPart.Point, "a text")).With("System_Skillbook_Point_Use_01", SkillPart.Prev, SkillPart.Next);
    public PressSounds Sounds => PartSounds;
    /// <summary>A press on a button that still rests from its last click does nothing, and clicks as the movie's does.</summary>
    public string PressSound(double x, double y) => HitTest(x, y) is var h && Enabled(h) ? PartSounds[(int)h.Part] : null;
    bool Takes(SkillWindowHit h) => Enabled(h) && !Resting(h.Part);

    public void MouseDown(double x, double y)
    {
        MouseMove(x, y);
        (pressX, pressY) = (x, y);
        SetPressed(Takes(Hover) ? Hover : default);
        if (Hover.Part != SkillPart.DragBar) return;
        barTaken = true;
        WindowDrag?.Invoke();
    }

    /// <summary>The buttons in the bottom row take no press for this long after a click, as long as the movie's play their click.</summary>
    public const long ButtonRestMs = 500;
    /// <summary>The clock of the clicks, in milliseconds.</summary>
    public Func<long> Clock = static () => Environment.TickCount64;
    const int RestingParts = SkillPart.UseTab - SkillPart.Apply + 1;
    readonly long[] restUntil = new long[RestingParts];

    static bool Rests(SkillPart p) => p is >= SkillPart.Apply and <= SkillPart.UseTab;
    bool Resting(SkillPart p) => Rests(p) && Clock() < restUntil[p - SkillPart.Apply];

    void DropBar()
    {
        if (!barTaken) return;
        barTaken = false;
        WindowDrop?.Invoke();
    }

    public void PressedOutside() { DropBar(); SetPressed(default); }

    public void MouseUp(double x, double y, bool shift = false)
    {
        var (from, skill) = (Pressed, pressedSkill);
        SetPressed(default);
        DropBar();
        MouseMove(x, y);
        // the tree may have been filled again since the press: the skill counts, not its place
        if (from.Part == SkillPart.None || Hover.Part != from.Part || SkillOf(Hover) != skill || skill == 0 && Hover != from || !Enabled(Hover)) return;
        if (Rests(from.Part)) restUntil[from.Part - SkillPart.Apply] = Clock() + ButtonRestMs;
        Click(from.Part, from.Index, skill);
    }

    void Click(SkillPart part, int index, uint skill)
    {
        switch (part)
        {
            case SkillPart.Close: Close(); break;
            case SkillPart.Tab: PickTab(index); break;
            case SkillPart.AddTab: AddTab(); break;
            case SkillPart.Rank: PickRank(index); break;
            case SkillPart.Lapenshard: OpenLapenshard(); break;
            case SkillPart.Prev: LowerSkill(skill); break;
            case SkillPart.Next: RaiseSkill(skill); break;
            case SkillPart.Apply: Apply(); break;
            case SkillPart.Reset: Reset(); break;
            case SkillPart.Distribute: Distribute(); break;
            case SkillPart.UseTab: UseTab(); break;
        }
    }

    // ---- what a click does, for a window without a mouse too: each looks itself whether it may

    public void Close() => CloseAsked?.Invoke();
    public void AddTab() { if (CanAddTab) Send("onAddTab"); }
    /// <summary>The other skill tree of the job, 0 or 1.</summary>
    public void PickRank(int i) { if (RankButtons && i is 0 or 1) Send("onChangeSubJob", i); }
    public void OpenLapenshard() => Send("onLapenshardBtn");
    public void LowerSkill(uint skill) { if (IndexOf(skill) is >= 0 and var i && Enabled(new(SkillPart.Prev, i))) Send("onSkillPointDown", skill); }
    public void RaiseSkill(uint skill) { if (IndexOf(skill) is >= 0 and var i && Enabled(new(SkillPart.Next, i))) Send("onSkillPointUp", skill); }
    /// <summary>The skill goes to the first free quick slot.</summary>
    public void PutOnBar(uint skill) { if (CanPutOnBar(IndexOf(skill))) Send("OnRegisterShortcutkey", skill); }
    public void Apply() { if (CanApply) Send("onApplySkill"); }
    public void Reset() { if (CanReset) Send("onResetSkill"); }
    public void Distribute() { if (CanDistribute) Send("onAutoDistribute"); }
    public void UseTab() { if (!Current) Send("onUseTab"); }

    /// <summary>Asks for another name of the shown tab.</summary>
    public void NameTab()
    {
        if (TabCount > 0) Send("onRenameTab", ((ulong)tabIds[SelectedTab]).ToString(System.Globalization.CultureInfo.InvariantCulture), tabNames[SelectedTab]);
    }

    public void PickTab(int i)
    {
        if (i == SelectedTab || i < 0 || i >= TabCount) return;
        SelectedTab = i;
        Mark(SkillDirty.Tabs);
        Send("onChangeTab", ((ulong)tabIds[i]).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    uint rightSkill;
    public void RightDown(double x, double y) { MouseMove(x, y); rightSkill = Hover.Part == SkillPart.Skill ? SkillOf(Hover) : 0; }
    public void RightUp(double x, double y)
    {
        uint skill = rightSkill;
        rightSkill = 0;
        MouseMove(x, y);
        if (skill != 0 && Hover.Part == SkillPart.Skill && SkillOf(Hover) == skill) PutOnBar(skill);
    }

    public void SetDragged(uint skill)
    {
        if (skill == Dragged) return;
        uint old = Dragged;
        Dragged = skill;
        MarkSkill(IndexOf(old));
        MarkSkill(IndexOf(skill));
    }

    void Send(string name, params object[] args) => Report?.Invoke(name, args);
}
