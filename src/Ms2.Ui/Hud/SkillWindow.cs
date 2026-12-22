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
public sealed class SkillWindow : ISkillWindow, INativeWindow
{
    public const double Width = 940, Height = 932;
    public const double BarWidth = 860, BarHeight = 56;
    public const double CloseX = 927, CloseY = 19, CloseWidth = 24, CloseHeight = 24;
    public const double TabX = 13, TabY = 60, TabStep = 171, TabWidth = 170, TabHeight = 32, AddWidth = 72;
    public const double RankX = 50, RankWidth = 68, RankHeight = 100, LapenshardY = 390;
    public const double PointX = 19, PointY = 886, PointWidth = 274, PointHeight = 39;
    public const double TreeX = 290, TreeY = 119, ColumnStep = 180, RowStep = 128;
    public const double IconX = 7, IconY = 13, IconSize = 60, SlotWidth = 74, SlotHeight = 84;
    public const double PrevX = -17, NextX = 60, StepY = 76, StepWidth = 32, StepHeight = 37;
    public const double ButtonY = 885, ButtonHeight = 37;
    public const int MaxTabs = 3;
    /// <summary>The tree and its left column, that the slots stand on.</summary>
    static readonly double[] RankY = { 114, 251 };

    readonly List<(long Id, string Name)> tabs = new();
    readonly List<SkillSlotInfo> skills = new();
    readonly Dictionary<uint, (bool On, string Text)> marks = new();
    readonly Dictionary<uint, int> effects = new();
    SkillDirty dirty;
    ulong dirtySkills;
    double mouseX, mouseY, pressX, pressY;
    bool barTaken;
    long clickTime;
    int clickTab = -1;
    uint pressedSkill, hoverSkill;

    // ---- what the canvas and the host give

    /// <summary>Something has to be drawn again (told once until it is taken).</summary>
    public Action Changed;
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
    /// <summary>Milliseconds for the double click.</summary>
    public Func<long> Clock = () => Environment.TickCount64;

    // ---- what is shown

    public IReadOnlyList<(long Id, string Name)> Tabs => tabs;
    public int SelectedTab { get; private set; }
    /// <summary>The skills of the shown tree.</summary>
    public IReadOnlyList<SkillSlotInfo> Skills => skills;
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
    public bool CanAddTab => tabs.Count is > 0 and < MaxTabs;
    /// <summary>The skill whose picture hangs at the mouse, 0 for none.</summary>
    public uint Dragged { get; private set; }
    public SkillWindowHit Hover { get; private set; }
    public SkillWindowHit Pressed { get; private set; }

    public (double Width, double Height) CentredSize => (Width, Height);

    public Ms2.Avm2.AsObject Open(UiHost host) => Opening(host);

    public static (double X, double Y) SkillPlace(in SkillSlotInfo s) => (TreeX + s.X * ColumnStep, TreeY + s.Y * RowStep);
    public static double RankTop(int i) => RankY[i];
    public double AddTabX => TabX + TabStep * tabs.Count;
    public SkillSlotLook Look(int i) => LookAt?.Invoke(skills[i].Index) ?? default;
    /// <summary>The needed-skill mark's text, null without one.</summary>
    public string Mark(uint skill) => marks.TryGetValue(skill, out var m) && m.On ? m.Text : null;
    /// <summary>How often the level change light of a skill played.</summary>
    public int Effect(uint skill) => effects.GetValueOrDefault(skill);

    public int IndexOf(uint skill)
    {
        for (int i = 0; i < skills.Count; i++) if (skills[i].Id == skill) return i;
        return -1;
    }

    /// <summary>The skill can be put on the quick slots by the mouse.</summary>
    public bool CanDrag(int i) => i >= 0 && i < skills.Count && !skills[i].Disable && !skills[i].Passive && !skills[i].Change && Look(i) is { Learned: true, NoDrag: false, Icon: not null };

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
    public bool Counting => false;
    public void Advance(double dt) { }
    public bool Wheel(double x, double y, int notches) => false;
    public void Wake() => Mark(SkillDirty.Motion);
    public void MarkAll() { Mark(SkillDirty.All); for (int i = 0; i < skills.Count; i++) MarkSkill(i); }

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

    public void SetTabs(IReadOnlyList<(long Id, string Name)> list, int selected)
    {
        tabs.Clear();
        tabs.AddRange(list);
        if (selected >= 0) SelectedTab = selected;
        SelectedTab = Math.Clamp(SelectedTab, 0, Math.Max(0, tabs.Count - 1));
        clickTab = -1;
        if (Pressed.Part is SkillPart.Tab or SkillPart.AddTab) SetPressed(default);
        Mark(SkillDirty.Tabs);
        Rehover();
    }

    public void RenameTab(long id, string name)
    {
        for (int i = 0; i < tabs.Count; i++) if (tabs[i].Id == id) tabs[i] = (id, name);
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
        skills.Clear();
        marks.Clear();
        effects.Clear();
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
        skills.Add(Read(skill));
        Mark(SkillDirty.Tree);
        MarkSkill(skills.Count - 1);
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
        if (Hover.Index == i && Hover.Part is SkillPart.Prev or SkillPart.Next) Rehover();
    }

    public void SlotChanged(int slot)
    {
        for (int i = 0; i < skills.Count; i++) if (skills[i].Index == slot) { MarkSkill(i); return; }
    }

    public void PlayChangeEffect(uint skill)
    {
        int i = IndexOf(skill);
        if (i < 0) return;
        effects[skill] = Effect(skill) + 1;
        MarkSkill(i);
    }

    public void RequireEffect(uint skill, bool on, string text)
    {
        int i = IndexOf(skill);
        if (i < 0 || !on && Mark(skill) == null) return;
        marks[skill] = (on, Ms2.Formats.Options.OptionSearch.PlainText(text) ?? "");
        MarkSkill(i);
    }

    // ---- the mouse

    public SkillWindowHit HitTest(double x, double y)
    {
        if (In(x, y, CloseX, CloseY, CloseWidth, CloseHeight)) return new(SkillPart.Close);
        for (int i = 0; i < tabs.Count; i++) if (In(x, y, TabX + i * TabStep, TabY, TabWidth, TabHeight)) return new(SkillPart.Tab, i);
        if (CanAddTab && In(x, y, AddTabX, TabY, AddWidth, TabHeight)) return new(SkillPart.AddTab);
        // a later skill lies over an earlier one, its buttons over its slot
        for (int i = skills.Count - 1; i >= 0; i--)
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
        if (In(x, y, PointX, PointY, PointWidth, PointHeight)) return new(SkillPart.Point);
        if (In(x, y, 0, 0, BarWidth, BarHeight)) return new(SkillPart.DragBar);
        return In(x, y, 0, 0, Width, Height) ? new(SkillPart.Panel) : default;
    }

    static bool In(double x, double y, double left, double top, double w, double h) => x >= left && y >= top && x < left + w && y < top + h;

    /// <summary>The part answers a press.</summary>
    public bool Enabled(SkillWindowHit h) => h.Part switch
    {
        SkillPart.Prev => h.Index < skills.Count && skills[h.Index].CanPrev,
        SkillPart.Next => h.Index < skills.Count && skills[h.Index].CanNext,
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
        MarkHit(from);
        MarkHit(to);
        if (to.Part == SkillPart.Skill && Pressed.Part == SkillPart.None) NeedsOf?.Invoke(skill, true);
        Hovered?.Invoke(from, to);
    }

    uint SkillOf(SkillWindowHit h) => h.Part is SkillPart.Skill or SkillPart.Prev or SkillPart.Next && h.Index < skills.Count ? skills[h.Index].Id : 0;

    void SetPressed(SkillWindowHit to)
    {
        pressedSkill = SkillOf(to);
        if (to == Pressed) return;
        var from = Pressed;
        Pressed = to;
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

    public void MouseDown(double x, double y)
    {
        MouseMove(x, y);
        (pressX, pressY) = (x, y);
        SetPressed(Enabled(Hover) ? Hover : default);
        if (Hover.Part != SkillPart.DragBar) return;
        barTaken = true;
        WindowDrag?.Invoke();
    }

    void DropBar()
    {
        if (!barTaken) return;
        barTaken = false;
        WindowDrop?.Invoke();
    }

    public void PressedOutside() { DropBar(); SetPressed(default); clickTab = -1; }

    public void MouseUp(double x, double y, bool shift = false)
    {
        var (from, skill) = (Pressed, pressedSkill);
        SetPressed(default);
        DropBar();
        MouseMove(x, y);
        // the tree may have been filled again since the press: the skill counts, not its place
        if (from.Part == SkillPart.None || Hover.Part != from.Part || SkillOf(Hover) != skill || skill == 0 && Hover != from || !Enabled(Hover)) return;
        switch (from.Part)
        {
            case SkillPart.Close: CloseAsked?.Invoke(); break;
            case SkillPart.Tab: ClickTab(from.Index); break;
            case SkillPart.AddTab: Send("onAddTab"); break;
            case SkillPart.Rank: Send("onChangeSubJob", from.Index); break;
            case SkillPart.Lapenshard: Send("onLapenshardBtn"); break;
            case SkillPart.Prev: Send("onSkillPointDown", skill); break;
            case SkillPart.Next: Send("onSkillPointUp", skill); break;
            case SkillPart.Apply: Send("onApplySkill"); break;
            case SkillPart.Reset: Send("onResetSkill"); break;
            case SkillPart.Distribute: Send("onAutoDistribute"); break;
            case SkillPart.UseTab: Send("onUseTab"); break;
        }
    }

    public const int DoubleClickTime = 500;

    void ClickTab(int i)
    {
        long now = Clock();
        bool twice = clickTab == i && now - clickTime < DoubleClickTime;
        (clickTab, clickTime) = (twice ? -1 : i, now);
        string id = ((ulong)tabs[i].Id).ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (twice) { Send("onRenameTab", id, tabs[i].Name); return; }
        if (i == SelectedTab) return;
        SelectedTab = i;
        Mark(SkillDirty.Tabs);
        Send("onChangeTab", id);
    }

    uint rightSkill;
    public void RightDown(double x, double y) { MouseMove(x, y); rightSkill = Hover.Part == SkillPart.Skill ? SkillOf(Hover) : 0; }
    public void RightUp(double x, double y)
    {
        uint skill = rightSkill;
        rightSkill = 0;
        MouseMove(x, y);
        if (skill != 0 && Hover.Part == SkillPart.Skill && SkillOf(Hover) == skill && CanDrag(Hover.Index)) Send("OnRegisterShortcutkey", skill);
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
