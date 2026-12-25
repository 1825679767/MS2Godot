using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The character's half of the phone bag: what <see cref="MyInfoController"/> says to its window, kept for the areas that show it.
/// It lays nothing out itself: <see cref="Changed"/> says which part of it is new.
/// </summary>
public sealed class PhoneWorn : ICharacterWindow
{
    /// <summary>What a change touches: the slots of the shown tab, one slot (its place), or the page about the character.</summary>
    public enum Part { Slots, Slot, Page }

    public readonly record struct Point(string Name, string Value, bool Spent, bool CanAdd);
    public readonly record struct Score(string Value, string Label);

    public Action<Part, int> Changed;

    // set by the stage side
    public Func<UiHost, Ms2.Avm2.AsObject> Opening;
    public Action<string, object[]> Report;
    public Func<string, List<(string, object)>, bool> SlotMembers;
    public Func<string, long> ItemAt;
    public Func<string, Item> Item;
    public Func<string, IDictionary<string, object>> Tooltip;
    public Action ClosetAsked, GuideAsked, CloseAsked;
    public Func<string, string> Translate;

    static readonly object[] NoArguments = Array.Empty<object>();

    public IReadOnlyList<CharacterTab> Tabs { get; private set; } = Array.Empty<CharacterTab>();
    public int Tab { get; private set; } = -1;
    public bool Badges => (uint)Tab < (uint)Tabs.Count && Tabs[Tab].Badges;
    public IReadOnlyList<(string Binding, string Kind)> Slots { get; private set; } = Array.Empty<(string, string)>();

    readonly bool[] shown = Enumerable.Repeat(true, (int)CharacterPart.Count).ToArray();
    public bool Has(CharacterPart part) => shown[(int)part];

    public string Name { get; private set; } = "";
    public string Job { get; private set; } = "";
    public int Level { get; private set; }
    public int Prestige { get; private set; }
    public uint Trophy { get; private set; }
    public string Home { get; private set; } = "";
    public string Guild { get; private set; } = "";
    public WeddingMark Wedding { get; private set; }
    public string Symbol { get; private set; } = "";
    public bool SymbolOff { get; private set; }
    public IReadOnlyList<CharacterTitle> Titles { get; private set; } = Array.Empty<CharacterTitle>();
    public int Title { get; private set; } = -1;
    public bool TitlesOn { get; private set; }
    public bool OwnMotto { get; private set; }
    public bool OwnPicture { get; private set; }
    public string GearScore { get; private set; } = "";
    public Score Attack { get; private set; } = new("", null);
    public Score Defense { get; private set; } = new("", null);
    public IReadOnlyList<CharacterStat> Stats { get; private set; } = Array.Empty<CharacterStat>();
    public IReadOnlyList<Point> Points => points;
    readonly List<Point> points = new();
    /// <summary>The attribute points left; null for a character that is not the own one.</summary>
    public uint? Left { get; private set; }
    public bool CanReset { get; private set; }
    public string Period { get; private set; } = "";
    public bool FigureShown { get; private set; }

    void Page() => Changed?.Invoke(Part.Page, -1);

    // ---- what the window's buttons do

    public void SelectTab(int button)
    {
        if (button == Tab || (uint)button >= (uint)Tabs.Count) return;
        Tab = button;
        Changed?.Invoke(Part.Slots, -1);
        Report?.Invoke("onChangeTab", new object[] { Tabs[button].Tab });
    }

    /// <summary>What the right click on a worn thing does: it comes off.</summary>
    public void TakeOff(string binding) => Report?.Invoke("notifySlotUse", new object[] { binding, 1 });
    public void AddPoint(int row) { if ((uint)row < (uint)points.Count && points[row].CanAdd) Report?.Invoke("onAddStatPoint", new object[] { row + 1 }); }
    /// <summary>The held plus button: the controller counts the points and sends them together at <see cref="EndPoints"/>.</summary>
    public void HoldPoint(int row) { if ((uint)row < (uint)points.Count && points[row].CanAdd) Report?.Invoke("onAddStatPointRepeat", new object[] { row + 1 }); }
    public void EndPoints(int row) => Report?.Invoke("onAddStatPointStop", new object[] { row + 1 });
    public void ResetPoints() { if (CanReset) Report?.Invoke("onResetStatPoint", NoArguments); }
    /// <summary>The row of a title now: the list may have changed since it was shown.</summary>
    public int TitleRow(uint id) { for (int i = 0; i < Titles.Count; i++) if (Titles[i].Id == id) return i; return -1; }
    public void ChooseTitle(int row) { if ((uint)row < (uint)Titles.Count) Report?.Invoke("onTitleChange", new object[] { Titles[row].Id }); }
    public void Tell(string callback) => Report?.Invoke(callback, NoArguments);

    public int SlotOf(string binding)
    {
        for (int i = 0; i < Slots.Count; i++) if (Slots[i].Binding == binding) return i;
        return -1;
    }

    /// <summary>The shown slot that holds an item, null when none does.</summary>
    public string Holds(long uid)
    {
        if (uid == 0 || ItemAt == null) return null;
        foreach (var (binding, _) in Slots) if (ItemAt(binding) == uid) return binding;
        return null;
    }

    readonly List<(string, object)> members = new();
    /// <summary>Whether a place takes nothing in this version of the game (a kind of badge it does not have).</summary>
    public bool Closed(string binding)
    {
        members.Clear();
        return SlotMembers?.Invoke(binding, members) == true && BagSlotLook.On(members, "lock");
    }

    // ---- what the controller says

    Ms2.Avm2.AsObject ICharacterWindow.Open(UiHost host) => Opening?.Invoke(host);
    void ICharacterWindow.SetCanDrag(bool on) { }
    void ICharacterWindow.SetDragKind(string kind) { }       // no item is dragged here
    (double Width, double Height) ICharacterWindow.CentredSize => default;
    bool ICharacterWindow.CoversStage => true;

    void ICharacterWindow.SetTabs(IReadOnlyList<CharacterTab> tabs)
    {
        Tabs = tabs.ToArray();
        Tab = Tabs.Count > 0 ? 0 : -1;
        Changed?.Invoke(Part.Slots, -1);
    }

    void ICharacterWindow.SetSlots(IReadOnlyList<(string Binding, string Kind)> slots) { Slots = slots.ToArray(); Changed?.Invoke(Part.Slots, -1); }
    void ICharacterWindow.SlotChanged(string binding) { if (SlotOf(binding) is var i and >= 0) Changed?.Invoke(Part.Slot, i); }
    void ICharacterWindow.SetPart(CharacterPart part, bool on) { shown[(int)part] = on; Page(); }

    void ICharacterWindow.ClearProfile() { (Name, Trophy, TitlesOn) = ("", 0, false); Page(); }
    void ICharacterWindow.SetName(string name) { Name = name ?? ""; Page(); }
    void ICharacterWindow.SetJob(int job, string name) { Job = name ?? ""; Page(); }
    void ICharacterWindow.SetLevel(int level) { Level = level; Page(); }
    void ICharacterWindow.SetTrophy(uint trophy) { Trophy = trophy; Page(); }
    void ICharacterWindow.SetPrestige(int level) { Prestige = level; Page(); }
    void ICharacterWindow.SetHome(string address, bool enabled) { Home = enabled ? address ?? "" : ""; Page(); }
    void ICharacterWindow.SetGuild(string guild, bool enabled) { Guild = enabled ? guild ?? "" : ""; Page(); }
    void ICharacterWindow.SetWedding(WeddingMark mark) { Wedding = mark; Page(); }
    void ICharacterWindow.SetSymbol(string name, string icon, bool disabled) { (Symbol, SymbolOff) = (name ?? "", disabled); Page(); }
    void ICharacterWindow.SetTitles(IReadOnlyList<CharacterTitle> titles, int selected, int rows, bool enabled)
    {
        (Titles, Title, TitlesOn) = (titles.ToArray(), selected, enabled);
        Page();
    }
    void ICharacterWindow.SetMotto(bool own) { OwnMotto = own; Page(); }
    void ICharacterWindow.SetPicture(string path, bool own, string label) { OwnPicture = own; Page(); }
    void ICharacterWindow.SetItemLevel(string value, string detail, string tooltip)
    {
        if (GearScore == (value ?? "")) return;
        GearScore = value ?? "";
        Changed?.Invoke(Part.Slots, -1);
        Page();
    }
    void ICharacterWindow.SetScore(bool attack, string value, string label, string tooltip)
    {
        var was = attack ? Attack : Defense;
        var now = new Score(value ?? was.Value, label ?? was.Label);
        if (now == was) return;
        if (attack) Attack = now; else Defense = now;
        Page();
    }
    void ICharacterWindow.SetStats(IReadOnlyList<CharacterStat> stats) { Stats = stats.ToArray(); Page(); }
    void ICharacterWindow.SetStatPoint(int row, string name, string value, bool spent, bool? canAdd)
    {
        if (row < 0) return;
        while (points.Count <= row) points.Add(new Point("", "", false, false));
        points[row] = new Point(name ?? "", value ?? "", spent, canAdd ?? points[row].CanAdd);
        Page();
    }
    void ICharacterWindow.SetStatPoints(uint? left, bool canReset) { (Left, CanReset) = (left, canReset); Page(); }
    void ICharacterWindow.SetPeriod(string text) { Period = text ?? ""; Changed?.Invoke(Part.Slots, -1); }
    void ICharacterWindow.ShowAvatar(bool on) { FigureShown = on; Changed?.Invoke(Part.Slots, -1); }
}
