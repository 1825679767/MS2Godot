using Ms2.Avm2;
using Ms2.Formats.Options;

namespace Ms2.Ui.Hud;

/// <summary>What the mouse can be on in the character window. The buttons come first, then the open title list, then the rest.</summary>
public enum CharacterSpot
{
    None, Close, WebGuide, Screenshot, Picture, Motto, Symbol, News, Wedding, Closet, Detail, Reset,
    Title, TitleRow, TitleUp, TitleDown, TitleThumb, TitleTrack,
    Body, DragBar, Tab, Slot, Config, Avatar, StatPlus, StatPoint, PointsLeft, ItemLevel, Attack, Defense, Job, Level, Trophies, StatLine, StatThumb, StatTrack,
}

/// <summary>A part and which one of its kind (the tab, the slot's place, the stat's row, the row of the title list).</summary>
public readonly record struct CharacterHit(CharacterSpot Part, int Index = 0)
{
    public static readonly CharacterHit None = new(CharacterSpot.None);
    // the generated comparison goes through a comparer per type, which a release build compiles at the first open
    public bool Equals(CharacterHit o) => Part == o.Part && Index == o.Index;
    public override int GetHashCode() => (int)Part << 16 ^ Index;
}

/// <summary>The parts of the window whose picture changed since it was last drawn.</summary>
[Flags]
public enum CharacterDirty
{
    None = 0, Back = 1, Buttons = 2, Tabs = 4, Profile = 8, Title = 16, TitleList = 32, Scores = 64, Points = 128, Stats = 256, StatBar = 512,
    Avatar = 1024, Period = 2048, Motion = 4096, Clocks = 8192, Picture = 16384, Lit = 32768, All = 65535,
}

/// <summary>A text whose drawn width places something beside it.</summary>
public enum CharacterText { Name, Trophy, Symbol, Detail, Title }

/// <summary>A score line at the top of the stat column.</summary>
public struct CharacterScore { public string Value, Detail, Label, Tooltip; }

/// <summary>A row of the stat points.</summary>
public struct CharacterPoint { public string Name, Value; public bool Spent, CanAdd; }

/// <summary>What a slot shows: the item's marks as in the bag, and what only this window's slots have.</summary>
public sealed class CharacterSlotLook
{
    public readonly BagSlotLook Item = new();
    /// <summary>Drawn dark (the member "grayColor"): a two-handed weapon in the other hand's slot, a suit in the trousers' slot.</summary>
    public bool Dark;
    /// <summary>A badge slot that is locked, or that has settings of its own (a button on the slot opens them).</summary>
    public bool Lock, Config;
    /// <summary>The badge type its settings are for.</summary>
    public int Gem;
}

/// <summary>
/// The character window drawn without its movie, one's own and another player's: its state, where its parts are, and what the mouse
/// does to them. It holds no character logic: <see cref="MyInfoController"/> (UIMyInfoDialog, uimyinfodialog.cpp) fills it through
/// <see cref="ICharacterWindow"/> and gets the player's input back through <see cref="Report"/>, by the same callback names and
/// arguments as from the movie. It has no engine reference: the canvas reads it, <see cref="CharacterWindowHost"/> feeds it.
/// The numbers are the window's places at its layout's own size (the player's file, symbol myinfo_dialog_body) and those measured
/// on the running window where it places a part by its text's width.
/// </summary>
public sealed partial class CharacterWindow : ICharacterWindow, IDrawnWindow
{
    public const double NarrowWidth = 696, WideWidth = 1087, Height = 730, BarHeight = 54;
    /// <summary>What the wide window is wider by; its close and guide buttons stand that much further right.</summary>
    public const double Widening = WideWidth - NarrowWidth;
    public const double TabX = 12, TabY = 228, TabWidth = 80, TabStep = 81, TabHeight = 32;
    public const int MaxTabs = 4;
    public const double SlotX = 26, SlotY = 274, SlotRight = 334, SlotStep = 72, SlotSize = 66, IconInset = 3, IconSize = 60;
    public const int MaxSlots = 12;
    public const double ConfigX = 46, ConfigY = -6, ConfigWidth = 24, ConfigHeight = 29;
    public const double AvatarX = 19, AvatarY = 266, AvatarWidth = 412, AvatarHeight = 445;
    public const double PictureX = 19, PictureY = 71, PictureSize = 100;
    public const double NameX = 135, NameY = 66, TrophyRight = 565, TrophyIconGap = 23, NewsGap = 5, NewsWidth = 28;
    public const double SymbolRight = 574, SymbolPad = 67.5, SymbolWidth = 150, DetailRight = 683, DetailPad = 36, DetailWidth = 120;
    public const double TitleX = 134.3, TitleY = 98, TitlePad = 33, TitleWidth = 174, TitleHeight = 30;
    /// <summary>The rows and the scroll bar of the open title list; its box stands one unit out on every side.</summary>
    public const double ListX = TitleX + 1, ListY = TitleY + TitleHeight + 1, ListWidth = 172, ListRow = 26, ListBar = 24, ListArrow = 25, ListThumb = 40;
    public const double JobX = 584, JobY = 112, JobWidth = 100, LevelY = 134, TrophyY = 124;
    public const double ScoreX = 456, ScoreWidth = 218;
    public const int PointRows = 6;
    public const double PointX = 456, PointY = 439, PointStep = 30, PointWidth = 190, PlusX = 193.6, PlusWidth = 24, PlusHeight = 25;
    public const double LeftX = 453, LeftY = 671, LeftWidth = 224, LeftHeight = 30;
    /// <summary>The stat list's part that shows, its content's origin, a row's height, and the scroll bar at its right.</summary>
    public const double StatX = 704, StatY = 70, StatWidth = 352, StatHeight = 638, StatOriginX = 703, StatOriginY = 64, StatRow = 20;
    public const double StatBarX = 1061, StatBarY = 68, StatBarWidth = 10, StatBarHeight = 644, StatThumb = 30;
    const double StatTop = 8, StatGap = 12, StatFoot = 6;
    /// <summary>How far the pressed mouse goes on a slot, along either axis, before its item is picked up.</summary>
    public const double DragDistance = BagWindow.DragDistance;
    public const int ButtonCount = CharacterSpot.Reset - CharacterSpot.Close + 1;
    const int ScoreTooltipMs = 5000, TooltipMs = 60000;
    /// <summary>A held plus button adds the first further point after this many seconds and one more each interval (measured on the
    /// running window).</summary>
    const double PlusDelay = 0.7, PlusInterval = 0.05;
    const int TabTooltipAlign = 5, StatTooltipAlign = 4;

    // what the window asks of its host
    /// <summary>A callback of the window to its controller, by the movie's callback name.</summary>
    public Action<string, object[]> Report;
    /// <summary>The part under the mouse changed: from, to. The host shows and takes down the tooltip.</summary>
    public Action<CharacterHit, CharacterHit> Hovered;
    /// <summary>A slot's item is picked up / the title bar is taken / it is let go.</summary>
    public Action<string> SlotDrag;
    public Action WindowDrag, WindowDrop, CloseAsked, GuideAsked, ClosetAsked, Resized;
    /// <summary>A slot's members from the controller; false = no item.</summary>
    public Func<string, List<(string, object)>, bool> SlotMembers;
    /// <summary>Which item a slot holds now (its uid, 0 = none). A press, a double click and a drag are for the item they began on.</summary>
    public Func<string, long> ItemAt = static _ => 0;
    /// <summary>The tooltip of a stat point's row (-1: of the points left), null for none.</summary>
    public Func<int, string> PointTooltip = static _ => null;
    /// <summary>The wedding mark's tooltip, null or empty for none.</summary>
    public Func<string> WeddingTooltip = static () => null;
    /// <summary>Makes the window's objects on its host's stage and gives the dialog's entity.</summary>
    public Func<UiHost, AsObject> Opening;
    /// <summary>The scroll speed option (<see cref="UiModel.EffectiveUiScrollSpeed"/>): how fast a held arrow repeats.</summary>
    public Func<int> ScrollSpeed;
    /// <summary>Gives the text of a "$key" in the player's language.</summary>
    public Func<string, string> Translate = static k => k;
    /// <summary>How wide a text is drawn. The canvas sets it; without one the parts keep their widest places.</summary>
    public Func<CharacterText, string, double> TextWidth;
    /// <summary>The clock of the clicks, in milliseconds.</summary>
    public Func<long> Clock = static () => Environment.TickCount64;
    public Action Changed { get; set; }

    // ---- what is dirty

    const ulong AllSlots = (1ul << MaxSlots) - 1;
    CharacterDirty dirty = CharacterDirty.All;
    ulong slotDirty = AllSlots;

    void Mark(CharacterDirty what) { if (what != 0) Mark(what, 0); }
    void Mark(CharacterDirty what, ulong slotBits)
    {
        bool first = dirty == CharacterDirty.None && slotDirty == 0;
        dirty |= what;
        slotDirty |= slotBits;
        if (first) Changed?.Invoke();
    }
    void MarkSlot(int i) { if (i >= 0) Mark(CharacterDirty.None, 1ul << i); }
    void Wake() => Changed?.Invoke();
    void INativeWindow.Wake() => Wake();
    public bool Dirty => dirty != CharacterDirty.None || slotDirty != 0;
    /// <summary>Everything is drawn again, and what stands beside a text is placed again: the text may have another size now.</summary>
    public void MarkAll() { placed = false; Mark(CharacterDirty.All, AllSlots); }
    public CharacterDirty TakeDirty() { var d = dirty; dirty = CharacterDirty.None; return d; }
    /// <summary>The slots to draw again, a bit for each place. A slot's members are read when it is asked for (<see cref="LookOf"/>).</summary>
    public ulong TakeSlots() { ulong s = slotDirty; slotDirty = 0; slotStale |= s; return s; }

    // ---- the profile

    public string Name { get; private set; } = "";
    public string JobName { get; private set; } = "";
    public int Job { get; private set; }
    public int Level { get; private set; }
    public uint Trophy { get; private set; }
    public int Prestige { get; private set; }
    public string Home { get; private set; } = "";
    public string Guild { get; private set; } = "";
    public bool HomeOn { get; private set; }
    public bool GuildOn { get; private set; }
    public WeddingMark Wedding { get; private set; }
    /// <summary>The mark beside the insignia button: the icon's small name tag mark. An icon without one shows nothing.</summary>
    public string SymbolMark { get; private set; } = "";
    public string PicturePath { get; private set; }
    public string Period { get; private set; } = "";
    string symbolName = "", pictureLabel = "$s_myInfo_menu_select_profile_disable";
    readonly bool[] parts = new bool[(int)CharacterPart.Count];
    readonly bool[] enabled = NewEnabled();
    static bool[] NewEnabled() { var a = new bool[ButtonCount + 1]; Array.Fill(a, true); return a; }

    void ICharacterWindow.SetPart(CharacterPart part, bool shown)
    {
        if (parts[(int)part] == shown) return;
        parts[(int)part] = shown;
        Mark(CharacterDirty.Buttons);
        Rehover();
    }

    void ICharacterWindow.ClearProfile()
    {
        Name = ""; Trophy = 0; titlesOn = false; CloseTitles();
        Placed(CharacterDirty.Profile | CharacterDirty.Title);
    }

    void ICharacterWindow.SetName(string name) { Name = name ?? ""; Placed(CharacterDirty.Profile); }
    void ICharacterWindow.SetJob(int job, string name) { Job = job; JobName = name ?? ""; Mark(CharacterDirty.Profile); }
    void ICharacterWindow.SetLevel(int level) { Level = level; Mark(CharacterDirty.Profile); }
    void ICharacterWindow.SetTrophy(uint trophy) { Trophy = trophy; Placed(CharacterDirty.Profile); }
    void ICharacterWindow.SetPrestige(int level) { Prestige = level; Mark(CharacterDirty.Profile); }
    void ICharacterWindow.SetHome(string address, bool on) { Home = address ?? ""; HomeOn = on; Mark(CharacterDirty.Profile); }
    void ICharacterWindow.SetGuild(string guild, bool on) { Guild = guild ?? ""; GuildOn = on; Mark(CharacterDirty.Profile); }
    void ICharacterWindow.SetWedding(WeddingMark mark) { Wedding = mark; Mark(CharacterDirty.Buttons); Rehover(); }
    void ICharacterWindow.SetPicture(string path, bool own, string label)
    {
        PicturePath = path;
        pictureLabel = label;
        enabled[(int)CharacterSpot.Picture] = own;
        Mark(CharacterDirty.Picture | CharacterDirty.Buttons);
    }

    void ICharacterWindow.SetSymbol(string name, string icon, bool disabled)
    {
        symbolName = name ?? ""; SymbolMark = "nametag_small_mark_" + icon;
        SymbolOff = disabled;
        parts[(int)CharacterPart.Symbol] = true;
        Placed(0);
    }
    /// <summary>The insignia's condition is not met: its mark is the gray one.</summary>
    public bool SymbolOff { get; private set; }

    void ICharacterWindow.SetMotto(bool own)
    {
        enabled[(int)CharacterSpot.Motto] = own;
        Mark(CharacterDirty.Buttons);
    }

    void ICharacterWindow.SetPeriod(string text) { Period = text ?? ""; Mark(CharacterDirty.Period); }

    // ---- places that follow a text's width

    double nameWidth, trophyWidth, symbolWidth, detailWidth, titleWidth;
    bool placed;

    /// <summary>A text that places other parts changed (or its size did).</summary>
    void Placed(CharacterDirty also) { placed = false; Mark(also | CharacterDirty.Buttons); Rehover(); }
    /// <summary>The text size or the font changed: everything beside a text stands elsewhere.</summary>
    public void TextChanged() { placed = false; MarkAll(); Rehover(); }

    void Place()
    {
        if (placed) return;
        placed = true;
        double Width(CharacterText t, string s, double widest) => TextWidth?.Invoke(t, s) ?? widest;
        nameWidth = Width(CharacterText.Name, Name, 0);
        trophyWidth = Width(CharacterText.Trophy, TrophyText, 80);
        symbolWidth = Width(CharacterText.Symbol, SymbolText, SymbolWidth - SymbolPad);
        detailWidth = Width(CharacterText.Detail, DetailText, DetailWidth - DetailPad);
        titleWidth = Width(CharacterText.Title, TitleText, TitleWidth - TitlePad);
    }

    public string TrophyText => Trophy.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
    public string SymbolText => Translate(symbolName) ?? "";
    public string DetailText => Translate(Wide ? "$s_myInfo_detail_hide" : "$s_myInfo_detail_show") ?? "";
    /// <summary>The motto button names what it does; the original shows the motto itself nowhere in this window.</summary>
    public string MottoText => Translate("$s_myInfo_menu_input_memo") ?? "";
    public string PictureText => Translate(pictureLabel) ?? "";
    /// <summary>Where the trophy points' text begins; its icon stands <see cref="TrophyIconGap"/> left of it.</summary>
    public double TrophyX { get { Place(); return TrophyRight - trophyWidth; } }
    /// <summary>The width of the title's button, its arrow at the right end.</summary>
    public double TitleButtonWidth { get { Place(); return titleWidth + TitlePad; } }

    // ---- the buttons

    public bool Shown(CharacterSpot button) => button switch
    {
        CharacterSpot.WebGuide => parts[(int)CharacterPart.WebGuide],
        CharacterSpot.Screenshot => parts[(int)CharacterPart.Screenshot],
        CharacterSpot.Closet => parts[(int)CharacterPart.Closet],
        CharacterSpot.News => parts[(int)CharacterPart.News],
        CharacterSpot.Symbol => parts[(int)CharacterPart.Symbol],
        CharacterSpot.Wedding => parts[(int)CharacterPart.Wedding] && Wedding != WeddingMark.None,
        _ => true,
    };
    public bool Enabled(CharacterSpot button) => enabled[(int)button];

    /// <summary>A button's place in the window.</summary>
    public (double X, double Y, double Width, double Height) Box(CharacterSpot button)
    {
        Place();
        double wide = Wide ? Widening : 0;
        double news = NameX + nameWidth + NewsGap;
        return button switch
        {
            CharacterSpot.Close => (656 + wide, 16, 26, 27),
            CharacterSpot.WebGuide => (594 + (Wide ? 393 : 0), 16.5, 52, 29),
            CharacterSpot.Screenshot => (450, 16, 200, 29),
            CharacterSpot.Picture => (17, 177, 104, 29),
            CharacterSpot.Motto => (582, 177, 104, 29),
            CharacterSpot.Symbol => (SymbolRight - symbolWidth - SymbolPad, 64, symbolWidth + SymbolPad, 40),
            CharacterSpot.News => (news, 65, NewsWidth, 28),
            CharacterSpot.Wedding => Wedding == WeddingMark.Marriage ? (news + NewsWidth + NewsGap, 64, 43, 31) : (news + NewsWidth + NewsGap, 66, 31, 26),
            CharacterSpot.Closet => (412, 229, 28, 29),
            CharacterSpot.Detail => (DetailRight - detailWidth - DetailPad, 224, detailWidth + DetailPad, 31),
            CharacterSpot.Reset => (494.1, 621.5, 140, 31),
            _ => default,
        };
    }

    // ---- the tabs

    CharacterTab[] tabs = Array.Empty<CharacterTab>();
    public IReadOnlyList<CharacterTab> Tabs => tabs;
    public int SelectedTab { get; private set; } = -1;
    /// <summary>The open tab is the badges'.</summary>
    public bool Badges => SelectedTab >= 0 && tabs[SelectedTab].Badges;

    void ICharacterWindow.SetTabs(IReadOnlyList<CharacterTab> list)
    {
        tabs = list.Take(MaxTabs).ToArray();
        SelectedTab = tabs.Length > 0 ? 0 : -1;      // shown from the start, without a report
        Mark(CharacterDirty.Tabs | CharacterDirty.Period);
        Rehover();
    }

    void ICharacterWindow.SelectTab(int button) => PickTab(button);

    /// <summary>Shows a tab; the one that is open is not reported again.</summary>
    public void PickTab(int button)
    {
        if (button < 0 || button >= tabs.Length || button == SelectedTab) return;
        SelectedTab = button;
        Mark(CharacterDirty.Tabs | CharacterDirty.Period, AllSlots);
        Report?.Invoke("onChangeTab", new object[] { tabs[button].Tab });
    }

    // ---- the slots

    (string Binding, string Kind)[] slots = Array.Empty<(string, string)>();
    readonly CharacterSlotLook[] looks = Enumerable.Range(0, MaxSlots).Select(_ => new CharacterSlotLook()).ToArray();
    ulong slotStale = AllSlots;
    readonly List<(string, object)> members = new(48);
    /// <summary>One running cooldown. A class, so the dictionary is one the runtime already has compiled at the first open.</summary>
    sealed class Cooling(float remain, float total) { public float Remain = remain; public readonly float Total = total; }
    readonly Dictionary<int, Cooling> cooldowns = new();
    readonly List<int> ended = new();

    public int SlotCount => slots.Length;
    public string Binding(int slot) => slots[slot].Binding;
    /// <summary>What an empty slot shows the silhouette of.</summary>
    public string Kind(int slot) => slots[slot].Kind;

    void ICharacterWindow.SetSlots(IReadOnlyList<(string Binding, string Kind)> list)
    {
        slots = list.Take(MaxSlots).ToArray();
        cooldowns.Clear();
        dragged = null;
        Mark(CharacterDirty.Clocks, AllSlots);
        slotStale = AllSlots;
        Rehover();
        HoverAgain();
    }

    void ICharacterWindow.SlotChanged(string binding)
    {
        int slot = SlotOf(binding);
        if (slot < 0) return;
        cooldowns.Remove(slot);
        slotStale |= 1ul << slot;
        Mark(CharacterDirty.Clocks, 1ul << slot);
        if (hover == new CharacterHit(CharacterSpot.Slot, slot)) HoverAgain();
    }

    /// <summary>The place of a slot by its name, -1 when the open tab does not have it.</summary>
    public int SlotOf(string binding)
    {
        for (int i = 0; i < slots.Length; i++) if (slots[i].Binding == binding) return i;
        return -1;
    }

    /// <summary>What a slot shows, read from the controller again when it changed.</summary>
    public CharacterSlotLook LookOf(int slot)
    {
        var look = looks[slot];
        ulong bit = 1ul << slot;
        if ((slotStale & bit) == 0) return look;
        slotStale &= ~bit;
        members.Clear();
        bool item = slot < slots.Length && SlotMembers != null && SlotMembers(slots[slot].Binding, members);
        look.Lock = BagSlotLook.On(members, "lock");
        look.Config = item && BagSlotLook.On(members, "config");
        look.Gem = BagSlotLook.Int(members, "gemSystem");
        look.Dark = item && BagSlotLook.Int(members, "grayColor") != 0;
        look.Item.Read(item && BagSlotLook.Text(members, "iconPath") is { Length: > 0 } ? members : null);
        if (look.Item is { Total: > 0, Remain: > 0 } it) cooldowns[slot] = new(it.Remain, it.Total); else cooldowns.Remove(slot);
        return look;
    }

    /// <summary>A slot's place in the window: the equipment stands in two columns of six, the badges in one of six and one of four with
    /// the two special ones under it.</summary>
    public (double X, double Y) SlotPlace(int slot) => SlotPlace(slot, Badges);
    public static (double X, double Y) SlotPlace(int slot, bool badges)
    {
        if (!badges) return (SlotX + (slot & 1) * SlotRight, SlotY + (slot >> 1) * SlotStep);
        return slot switch
        {
            1 or 3 or 5 or 7 => (SlotX + SlotRight, SlotY + 0.5 + (slot >> 1) * SlotStep),
            0 or 2 or 4 or 6 or 8 => (SlotX, SlotY + (slot >> 1) * SlotStep),
            9 => (SlotX, SlotY + 5 * SlotStep),
            _ => (SlotX + SlotRight, SlotY + (slot - 6) * SlotStep),
        };
    }

    string dragged;
    /// <summary>The slot whose item is being dragged, by its name; its icon is left out of the slot meanwhile.</summary>
    public int DraggedSlot => dragged == null ? -1 : SlotOf(dragged);
    public void SetDragged(string binding)
    {
        if (binding == dragged) return;
        MarkSlot(DraggedSlot);
        dragged = binding;
        MarkSlot(DraggedSlot);
    }

    string dragKind;
    void ICharacterWindow.SetDragKind(string kind)
    {
        if (kind == dragKind) return;
        dragKind = kind;
        Mark(CharacterDirty.Lit);
    }

    /// <summary>The dragged bag item goes into this slot (onDragStart of the movie): the slots of its kind, and for a two-handed
    /// one both hands. A badge lights none, as in the original. The slot under the mouse shows its own light instead.</summary>
    public bool Lit(int slot)
    {
        if (string.IsNullOrEmpty(dragKind) || dragKind == "gem" || (uint)slot >= (uint)slots.Length) return false;
        string kind = slots[slot].Kind;
        return (kind == dragKind || dragKind == "OH" && (kind is "RH" or "LH")) && hover != new CharacterHit(CharacterSpot.Slot, slot);
    }

    /// <summary>The frames a lit slot grows and shrinks in, over and over (the slot symbol's "active" part).</summary>
    public const int LitFrames = 33;
    /// <summary>A lit slot's size in a frame, about its middle: up to 1.061 in 10 frames, down to 0.939 in 12 and back in 10. The
    /// slot and its picture change evenly, the light over them eases.</summary>
    public static (double Slot, double Light) LitSize(int frame)
    {
        const double by = 0.061;
        double t = frame <= 10 ? frame / 10.0 : frame <= 22 ? (frame - 10) / 12.0 : (frame - 22) / 10.0, soft = 1 - (1 - t) * (1 - t);
        return frame <= 10 ? (1 + by * t, 1 + by * soft) : frame <= 22 ? (1 + by - 2 * by * t, 1 + by - 2 * by * t * t) : (1 - by + by * t, 1 - by + by * soft);
    }

    /// <summary>The cooldown a slot shows, (0, 0) when none runs.</summary>
    public (float Remain, float Total) Cooldown(int slot) => cooldowns.TryGetValue(slot, out var c) ? (c.Remain, c.Total) : default;

    // ---- the scores and the stat points

    CharacterScore itemLevel, attack, defense;
    public CharacterScore ItemLevel => itemLevel;
    public CharacterScore Attack => attack;
    public CharacterScore Defense => defense;
    readonly CharacterPoint[] points = new CharacterPoint[PointRows];
    public CharacterPoint Point(int row) => points[row];
    /// <summary>The points left to give, null where they are not shown (another player).</summary>
    public uint? PointsLeft { get; private set; }

    void ICharacterWindow.SetItemLevel(string value, string detail, string tooltip)
    {
        itemLevel = new() { Value = value, Detail = detail, Tooltip = tooltip, Label = "$s_myInfo_label_item_level" };
        Mark(CharacterDirty.Scores);
    }

    void ICharacterWindow.SetScore(bool isAttack, string value, string label, string tooltip)
    {
        ref var s = ref isAttack ? ref attack : ref defense;
        s.Value = value ?? s.Value;
        s.Label = label;
        s.Tooltip = tooltip;
        Mark(CharacterDirty.Scores);
    }

    void ICharacterWindow.SetStatPoint(int row, string name, string value, bool spent, bool? canAdd)
    {
        if (row < 0 || row >= PointRows) return;
        points[row] = new() { Name = name, Value = value, Spent = spent, CanAdd = canAdd ?? points[row].CanAdd };
        Mark(CharacterDirty.Points);
    }

    void ICharacterWindow.SetStatPoints(uint? left, bool canReset)
    {
        PointsLeft = left;
        enabled[(int)CharacterSpot.Reset] = canReset;
        Mark(CharacterDirty.Points | CharacterDirty.Buttons);
    }

    // ---- the stat list

    CharacterStat[] stats = Array.Empty<CharacterStat>();
    /// <summary>A group of the stat list: its first stat, its rows, and where it begins in the list.</summary>
    public readonly record struct Group(int First, int Rows, double Y);
    readonly List<Group> groups = new();
    double statTotal;
    public IReadOnlyList<CharacterStat> Stats => stats;
    public IReadOnlyList<Group> Groups => groups;
    /// <summary>The window is wide and shows the stat list.</summary>
    public bool Wide { get; private set; }
    public double Width => Wide ? WideWidth : NarrowWidth;

    /// <summary>
    /// The movie's stat page has this many lines a group and shows no stat beyond them, named or not (seen by filling it with other rows).
    /// </summary>
    static readonly int[] StatLines = { 9, 24, 18 }, StatLinesCn = { 9, 25, 18 };
    /// <summary>The movie of the Chinese files has one line more in the second group.</summary>
    public Func<bool> ChineseStatPage = () => false;
    bool HasLine(CharacterStat s) => (ChineseStatPage() ? StatLinesCn : StatLines) is var lines && s.Group < lines.Length && s.Index < lines[s.Group];

    void ICharacterWindow.SetStats(IReadOnlyList<CharacterStat> list)
    {
        stats = list.Where(HasLine).ToArray();
        groups.Clear();
        double y = StatTop;
        for (int i = 0; i < stats.Length;)
        {
            int first = i;
            while (i < stats.Length && stats[i].Group == stats[first].Group) i++;
            groups.Add(new(first, i - first, y));
            y += (i - first) * StatRow + StatGap;
        }
        statTotal = groups.Count == 0 ? 0 : y - StatGap + StatFoot;
        StatScroll = Math.Min(StatScroll, LastStatScroll);
        Mark(CharacterDirty.Stats | CharacterDirty.StatBar);
        Rehover();
    }

    double StatRange => Math.Max(0, statTotal - StatHeight);
    /// <summary>The list's place in rows, and the last one: the list ends there, less than a whole row further.</summary>
    public int StatScroll { get; private set; }
    public int LastStatScroll => (int)Math.Ceiling(StatRange / StatRow);
    /// <summary>How far the list is moved up.</summary>
    public double StatOffset => Math.Min(StatRange, StatScroll * StatRow);
    public double StatThumbY => StatRange <= 0 ? 0 : Math.Round((StatBarHeight - StatThumb) * StatOffset / StatRange);

    void ScrollStats(int to)
    {
        to = Math.Clamp(to, 0, LastStatScroll);
        if (to == StatScroll) return;
        StatScroll = to;
        Mark(CharacterDirty.Stats | CharacterDirty.StatBar);
    }

    void ToggleWide()
    {
        Wide = !Wide;
        placed = false;
        StatScroll = 0;
        Mark(CharacterDirty.All & ~(CharacterDirty.Avatar | CharacterDirty.Profile | CharacterDirty.Period));
        Resized?.Invoke();
        if (Wide) Report?.Invoke("onDetailInfo", Array.Empty<object>());
        Rehover();
    }

    // ---- the titles

    CharacterTitle[] titles = Array.Empty<CharacterTitle>();
    bool titlesOn;
    int titleRows;
    public IReadOnlyList<CharacterTitle> Titles => titles;
    public int SelectedTitle { get; private set; } = -1;
    /// <summary>The title can be changed: its button has an arrow and opens the list.</summary>
    public bool TitlesEnabled => titlesOn;
    public bool TitlesOpen { get; private set; }
    public string TitleText => SelectedTitle >= 0 ? titles[SelectedTitle].Name ?? "" : Translate("$s_myinfo_empty_title") ?? "";
    /// <summary>The rows the open list shows at once, and the first of them.</summary>
    public int ShownTitles => Math.Min(titleRows, titles.Length);
    /// <summary>The open list's scroll bar.</summary>
    public readonly ListScroll TitleBar = new() { MinThumb = ListThumb, MaxThumb = ListThumb };
    public CharacterWindow()
    {
        TitleBar.ScrollSpeed = () => Speed;
        TitleBar.Moved = () => Mark(CharacterDirty.TitleList);
    }
    void PressTitleBar(ScrollPart part, double y) { TitleBar.Press(part, y); Wake(); }
    public int FirstTitle => TitleBar.First;
    public double TitleListHeight => ShownTitles * ListRow;

    void ICharacterWindow.SetTitles(IReadOnlyList<CharacterTitle> list, int selected, int rows, bool on)
    {
        bool same = TitlesOpen && on && titleRows == Math.Max(1, rows) && titles.SequenceEqual(list);
        titles = list.ToArray();
        SelectedTitle = selected >= 0 && selected < titles.Length ? selected : -1;
        titleRows = Math.Max(1, rows);
        titlesOn = on;
        if (same) { Mark(CharacterDirty.Title | CharacterDirty.TitleList); return; }     // the player is choosing: the list stays where it is
        CloseTitles();
        TitleBar.Place(ListX + ListWidth - ListBar, ListY, ListBar, ListArrow, TitleListHeight - 2 * ListArrow);
        TitleBar.SetRows(titles.Length, ShownTitles);
        Placed(CharacterDirty.Title);
    }

    void OpenTitles()
    {
        TitlesOpen = true;
        TitleBar.MoveTo(SelectedTitle - ShownTitles + 1);
        Mark(CharacterDirty.Title | CharacterDirty.TitleList);
    }

    void CloseTitles()
    {
        if (!TitlesOpen) return;
        TitlesOpen = false;
        TitleBar.Release();
        Mark(CharacterDirty.Title | CharacterDirty.TitleList);
    }

    // ---- the avatar

    /// <summary>The character's picture is there to be shown.</summary>
    public bool AvatarShown { get; private set; }
    /// <summary>The hints for turning and zooming show while the mouse is on the picture's field.</summary>
    public bool AvatarHints => AvatarShown && (turning || hover.Part == CharacterSpot.Avatar);
    void ICharacterWindow.ShowAvatar(bool on) { AvatarShown = on; turning = false; Mark(CharacterDirty.Avatar); }
    bool turning;

    // ---- the window

    bool canDrag = true;
    // the movie's window with its emblem, which stands out above the panel
    (double Width, double Height) ICharacterWindow.CentredSize => (NarrowWidth, 740.9);
    void ICharacterWindow.SetCanDrag(bool on) => canDrag = on;

    AsObject ICharacterWindow.Open(UiHost host)
    {
        Wide = false; StatScroll = 0; TitlesOpen = false; placed = false;
        MarkAll();
        return Opening?.Invoke(host);
    }

    // ---- time

    public bool Pressing => pressed.Part != CharacterSpot.None || turning;
    public bool Counting => cooldowns.Count > 0 || TitleBar.Repeating || repeatIn < double.PositiveInfinity;

    double repeatIn = double.PositiveInfinity;
    bool repeated;
    int Speed => Math.Max(1, ScrollSpeed?.Invoke() ?? UiScrollOptions.DefaultStep);
    bool Fast => Speed > UiScrollOptions.DefaultStep;

    void Hold()
    {
        repeated = false;
        // only the scroll bar follows the scroll speed option
        repeatIn = pressed.Part == CharacterSpot.StatPlus ? PlusDelay
            : (Fast ? UiScrollOptions.ScrollbarRepeatDelayMs : UiScrollOptions.RetailScrollbarRepeatDelayMs) / 1000.0;
        Wake();
    }

    void Repeat(double dt)
    {
        if (pressed.Part is not (CharacterSpot.StatTrack or CharacterSpot.StatPlus)) { repeatIn = double.PositiveInfinity; return; }
        repeatIn -= dt;
        bool plus = pressed.Part == CharacterSpot.StatPlus;
        while (repeatIn <= 0)
        {
            if (plus) repeatIn = 0;     // one point a frame at most: a standstill of the game adds none
            if (hover == pressed)
            {
                if (!plus) StepStats();
                else if (points[pressed.Index].CanAdd) { repeated = true; Report?.Invoke("onAddStatPointRepeat", new object[] { pressed.Index + 1 }); }
            }
            if (pressed.Part == CharacterSpot.None) { repeatIn = double.PositiveInfinity; return; }   // the report closed or reset the window
            repeatIn += plus ? PlusInterval : (Fast ? UiScrollOptions.ScrollbarRepeatIntervalMs : UiScrollOptions.RetailScrollbarRepeatIntervalMs) / 1000.0;
        }
    }

    /// <summary>The stat list goes a row towards the mouse, until the thumb is under it.</summary>
    void StepStats()
    {
        double at = mouseY - StatBarY;
        if (at < StatThumbY) ScrollStats(StatScroll - 1); else if (at >= StatThumbY + StatThumb) ScrollStats(StatScroll + 1);
    }

    /// <summary>Lets <paramref name="dt"/> seconds pass: the clocks are drawn again only when one of them or its text moves a step.</summary>
    public void Advance(double dt)
    {
        if (repeatIn < double.PositiveInfinity) Repeat(dt);
        TitleBar.Advance(dt, hover == pressed);
        if (cooldowns.Count == 0) return;
        ended.Clear();
        foreach (var (slot, c) in cooldowns)
        {
            float before = c.Remain, remain = before - (float)dt;
            if (remain <= 0) { ended.Add(slot); continue; }
            c.Remain = remain;
            if (BagWindow.CooldownStep(remain, c.Total) != BagWindow.CooldownStep(before, c.Total) || BagWindow.TextStep(remain) != BagWindow.TextStep(before)) Mark(CharacterDirty.Clocks);
        }
        foreach (int slot in ended) { cooldowns.Remove(slot); slotStale |= 1ul << slot; Mark(CharacterDirty.Clocks, 1ul << slot); }
    }

    // ---- where the mouse is

    CharacterHit hover = CharacterHit.None, pressed = CharacterHit.None;
    double mouseX, mouseY, pressX, pressY, thumbGrab;
    public CharacterHit Hover => hover;
    public CharacterHit Pressed => pressed;

    static bool In(double x, double y, double left, double top, double width, double height) => x >= left && y >= top && x < left + width && y < top + height;

    static CharacterSpot SpotOf(ScrollPart part) => part switch
    {
        ScrollPart.Up => CharacterSpot.TitleUp,
        ScrollPart.Down => CharacterSpot.TitleDown,
        ScrollPart.Thumb => CharacterSpot.TitleThumb,
        _ => CharacterSpot.TitleTrack,
    };

    public CharacterHit HitTest(double x, double y)
    {
        if (TitlesOpen && In(x, y, ListX, ListY, ListWidth, TitleListHeight))
            return TitleBar.PartAt(x, y) is not ScrollPart.None and var part ? new(SpotOf(part)) : new(CharacterSpot.TitleRow, FirstTitle + (int)((y - ListY) / ListRow));
        if (!In(x, y, 0, 0, Width, Height)) return CharacterHit.None;
        for (var b = CharacterSpot.Close; b <= CharacterSpot.Reset; b++)
        {
            if (!Shown(b)) continue;
            var (bx, by, bw, bh) = Box(b);
            if (In(x, y, bx, by, bw, bh)) return new(b);
        }
        if (y < BarHeight) return new(CharacterSpot.DragBar);
        if (In(x, y, TitleX, TitleY, TitleButtonWidth, TitleHeight)) return new(CharacterSpot.Title);
        if (In(x, y, JobX, JobY, JobWidth, LevelY - JobY)) return new(CharacterSpot.Job);
        if (In(x, y, JobX, LevelY, JobWidth, 30)) return new(CharacterSpot.Level);
        if (In(x, y, TrophyX, TrophyY, TrophyRight - TrophyX, 26)) return new(CharacterSpot.Trophies);
        if (y >= TabY && y < TabY + TabHeight && x >= TabX)
        {
            int tab = (int)((x - TabX) / TabStep);
            if (tab < tabs.Length && x - TabX - tab * TabStep < TabWidth) return new(CharacterSpot.Tab, tab);
        }
        for (int i = 0; i < slots.Length; i++)
        {
            var (sx, sy) = SlotPlace(i);
            if (looks[i].Config && In(x, y, sx + ConfigX, sy + ConfigY, ConfigWidth, ConfigHeight)) return new(CharacterSpot.Config, i);
            if (In(x, y, sx, sy, SlotSize, SlotSize)) return new(CharacterSpot.Slot, i);
        }
        if (In(x, y, AvatarX, AvatarY, AvatarWidth, AvatarHeight)) return new(CharacterSpot.Avatar);
        if (In(x, y, ScoreX, 270, ScoreWidth, 50)) return new(CharacterSpot.ItemLevel);
        if (In(x, y, ScoreX, 329, ScoreWidth, 50)) return new(CharacterSpot.Attack);
        if (In(x, y, ScoreX, 386, ScoreWidth, 50)) return new(CharacterSpot.Defense);
        if (y >= PointY && y < PointY + PointRows * PointStep && x >= PointX)
        {
            int row = (int)((y - PointY) / PointStep);
            if (In(x, y, PointX + PlusX, PointY + row * PointStep, PlusWidth, PlusHeight)) return new(CharacterSpot.StatPlus, row);
            if (x < PointX + PointWidth) return new(CharacterSpot.StatPoint, row);
        }
        if (In(x, y, LeftX, LeftY, LeftWidth, LeftHeight)) return new(CharacterSpot.PointsLeft);
        if (Wide)
        {
            if (In(x, y, StatBarX, StatBarY, StatBarWidth, StatBarHeight))
                return new(StatRange > 0 && y >= StatBarY + StatThumbY && y < StatBarY + StatThumbY + StatThumb ? CharacterSpot.StatThumb : CharacterSpot.StatTrack);
            if (In(x, y, StatX, StatY, StatWidth, StatHeight))
            {
                double at = y - StatOriginY + StatOffset;
                foreach (var g in groups)
                    if (at >= g.Y && at < g.Y + g.Rows * StatRow) return new(CharacterSpot.StatLine, g.First + (int)((at - g.Y) / StatRow));
            }
        }
        return new(CharacterSpot.Body);
    }

    static bool OnTitles(CharacterHit h) => h.Part is >= CharacterSpot.TitleRow and <= CharacterSpot.TitleTrack;
    static bool OnStats(CharacterHit h) => h.Part is >= CharacterSpot.StatLine and <= CharacterSpot.StatTrack;

    static CharacterDirty PartDirty(CharacterHit h) => h.Part switch
    {
        >= CharacterSpot.Close and <= CharacterSpot.Reset => CharacterDirty.Buttons,
        CharacterSpot.Title => CharacterDirty.Title,
        >= CharacterSpot.TitleRow and <= CharacterSpot.TitleTrack => CharacterDirty.TitleList,
        CharacterSpot.Tab => CharacterDirty.Tabs,
        CharacterSpot.Slot or CharacterSpot.Config => CharacterDirty.Motion,
        CharacterSpot.Avatar => CharacterDirty.Avatar,
        CharacterSpot.StatPlus => CharacterDirty.Points,
        CharacterSpot.StatThumb => CharacterDirty.StatBar,
        _ => CharacterDirty.None,
    };

    /// <summary>What lies under the mouse moved: the hover follows it.</summary>
    void Rehover() { if (hover.Part != CharacterSpot.None) SetHover(HitTest(mouseX, mouseY)); }
    /// <summary>What the hovered part says changed: its tooltip is made again.</summary>
    void HoverAgain() { if (hover.Part != CharacterSpot.None) Hovered?.Invoke(hover, hover); }

    void SetHover(CharacterHit to)
    {
        if (to == hover) return;
        var from = hover;
        hover = to;
        Mark(PartDirty(from) | PartDirty(to));
        Hovered?.Invoke(from, to);
    }

    void SetPressed(CharacterHit to)
    {
        if (to == pressed) return;
        Mark(PartDirty(pressed) | PartDirty(to));
        pressed = to;
    }

    public void MouseMove(double x, double y)
    {
        mouseX = x; mouseY = y;
        if (turning)
        {
            Report?.Invoke("onAvatarMouseMove", new object[] { x - turnX, y - turnY, 1 });
            return;
        }
        switch (pressed.Part)
        {
            case CharacterSpot.StatThumb:
                ScrollStats((int)Math.Round((y - thumbGrab - StatBarY) / (StatBarHeight - StatThumb) * LastStatScroll));
                return;
            case CharacterSpot.TitleThumb:
                TitleBar.Drag(y);
                return;
            case CharacterSpot.Slot when Math.Max(Math.Abs(x - pressX), Math.Abs(y - pressY)) >= DragDistance:
                int slot = pressed.Index;
                SetPressed(CharacterHit.None);
                if (HoldsPressed(slot) && LookOf(slot).Item is { Empty: false, NoDrag: false }) SlotDrag?.Invoke(slots[slot].Binding);
                break;
        }
        SetHover(HitTest(x, y));
    }

    bool HoldsPressed(int slot) => slot < slots.Length && slots[slot].Binding == pressedSlot && ItemAt(pressedSlot) == pressedItem;

    bool barTaken;
    void DropBar() { if (!barTaken) return; barTaken = false; WindowDrop?.Invoke(); }

    /// <summary>The plus button is let go: the points added while it was held go out.</summary>
    void StopRepeat(CharacterHit from)
    {
        TitleBar.Release();
        repeatIn = double.PositiveInfinity;
        if (!repeated) return;
        repeated = false;
        Report?.Invoke("onAddStatPointStop", new object[] { from.Index + 1 });
    }

    /// <summary>The mouse left the window, or something else took it: nothing stays lit or held.</summary>
    public void MouseGone()
    {
        var from = pressed;
        turning = false;
        SetHover(CharacterHit.None);
        Mark(CharacterDirty.Avatar);
        DropBar();
        SetPressed(CharacterHit.None);
        StopRepeat(from);
        rightPressed = lastClick = lastRight = null;
    }

    public void PressedOutside() => CloseTitles();

    static readonly PressSounds PartSounds = PressSounds.Of(
        (CharacterSpot.None, "no part"), (CharacterSpot.Body, "the window's picture"), (CharacterSpot.DragBar, "the title bar"),
        (CharacterSpot.News, "a clip, not a button"), (CharacterSpot.Wedding, "a clip, not a button"),
        (CharacterSpot.Slot, "a slot"), (CharacterSpot.Avatar, "the character's picture"),
        (CharacterSpot.TitleTrack, "a scroll bar's track"), (CharacterSpot.StatTrack, "a scroll bar's track"),
        (CharacterSpot.StatPoint, "a text"), (CharacterSpot.PointsLeft, "a text"), (CharacterSpot.StatLine, "a text"),
        (CharacterSpot.ItemLevel, "a text"), (CharacterSpot.Attack, "a text"), (CharacterSpot.Defense, "a text"),
        (CharacterSpot.Job, "a text"), (CharacterSpot.Level, "a text"), (CharacterSpot.Trophies, "a text"));
    public PressSounds Sounds => PartSounds;
    public string PressSound(double x, double y) => !turning && HitTest(x, y) is var h && Takes(h) ? PartSounds[(int)h.Part] : null;
    /// <summary>A button that is off takes no press.</summary>
    bool Takes(CharacterHit h) => h.Part switch
    {
        CharacterSpot.Title => titlesOn,
        CharacterSpot.StatPlus => points[h.Index].CanAdd,
        >= CharacterSpot.Close and <= CharacterSpot.Reset => Enabled(h.Part),
        _ => true,
    };

    string pressedSlot;
    public void MouseDown(double x, double y)
    {
        MouseMove(x, y);
        if (turning) return;
        pressX = x; pressY = y;
        if (TitlesOpen && !OnTitles(hover) && hover.Part != CharacterSpot.Title) { CloseTitles(); Rehover(); }
        SetPressed(hover);
        pressedSlot = hover.Part is CharacterSpot.Slot or CharacterSpot.Config ? slots[hover.Index].Binding : null;
        pressedItem = pressedSlot != null ? ItemAt(pressedSlot) : 0;
        switch (hover.Part)
        {
            case CharacterSpot.DragBar when canDrag: barTaken = true; WindowDrag?.Invoke(); break;
            case CharacterSpot.Avatar: Report?.Invoke("onAvatarMouseDown", new object[] { 0 }); break;
            case CharacterSpot.StatPlus when points[hover.Index].CanAdd: Hold(); break;
            case CharacterSpot.StatTrack: StepStats(); Hold(); break;
            case CharacterSpot.StatThumb: thumbGrab = y - StatBarY - StatThumbY; break;
            case CharacterSpot.TitleUp: PressTitleBar(ScrollPart.Up, y); break;
            case CharacterSpot.TitleDown: PressTitleBar(ScrollPart.Down, y); break;
            case CharacterSpot.TitleThumb: PressTitleBar(ScrollPart.Thumb, y); break;
            case CharacterSpot.TitleTrack: PressTitleBar(ScrollPart.Track, y); break;
        }
    }

    public void MouseUp(double x, double y, bool shift)
    {
        var from = pressed;
        bool held = repeated;
        SetPressed(CharacterHit.None);
        StopRepeat(from);
        DropBar();
        MouseMove(x, y);
        if (from.Part == CharacterSpot.None || hover != from) return;
        switch (from.Part)
        {
            case <= CharacterSpot.Title: Press(from.Part); break;
            case CharacterSpot.Tab: PickTab(from.Index); break;
            case CharacterSpot.TitleRow: PickTitle(from.Index); break;
            case CharacterSpot.StatPlus when !held: AddPoint(from.Index); break;
            case CharacterSpot.Config when HoldsPressed(from.Index): Configure(from.Index); break;
            case CharacterSpot.Slot when HoldsPressed(from.Index):
                if (Second(ref lastClick, ref lastClickItem, ref clickAt, pressedSlot, pressedItem)) Use(pressedSlot, 0);
                break;
        }
    }

    // ---- what a click does, also without a mouse: each checks for itself whether it may

    /// <summary>A press of one of the window's buttons, or of the title's, which opens and closes its list.</summary>
    public void Press(CharacterSpot button)
    {
        if (button is < CharacterSpot.Close or > CharacterSpot.Title) return;
        if (button != CharacterSpot.Title && !(Shown(button) && Enabled(button))) return;
        switch (button)
        {
            case CharacterSpot.Close: CloseAsked?.Invoke(); break;
            case CharacterSpot.WebGuide: GuideAsked?.Invoke(); break;
            case CharacterSpot.Closet: ClosetAsked?.Invoke(); break;
            case CharacterSpot.Screenshot: Tell("onScreenshot"); break;
            case CharacterSpot.Picture: Tell("onChangeProfile"); break;
            case CharacterSpot.Motto: Tell("onChangeTodayMemo"); break;
            case CharacterSpot.Symbol: Tell("onSymbolClick"); break;
            case CharacterSpot.News: Tell("OnClickMyNews"); break;
            case CharacterSpot.Wedding: Tell("onWedding"); break;
            case CharacterSpot.Reset: Tell("onResetStatPoint"); break;
            case CharacterSpot.Detail: ToggleWide(); break;
            case CharacterSpot.Title when titlesOn: if (TitlesOpen) CloseTitles(); else OpenTitles(); break;
        }
    }

    /// <summary>Takes off what the slot holds (the movie's right click); the controller says what may come off.</summary>
    public void TakeOff(int slot)
    {
        if ((uint)slot < (uint)slots.Length) Use(slots[slot].Binding, 1);
    }

    /// <summary>The settings of the badge in the slot, where it has some.</summary>
    public void Configure(int slot)
    {
        if ((uint)slot < (uint)slots.Length && LookOf(slot) is { Config: true } look) Report?.Invoke("onConfig", new object[] { look.Gem });
    }

    /// <summary>Gives the stat of this row one point.</summary>
    public void AddPoint(int row)
    {
        if ((uint)row < PointRows && points[row].CanAdd) Report?.Invoke("onAddStatPoint", new object[] { row + 1 });
    }

    static readonly object[] NoArguments = Array.Empty<object>();
    void Tell(string callback) => Report?.Invoke(callback, NoArguments);
    void Use(string slot, int button) => Report?.Invoke("notifySlotUse", new object[] { slot, button });

    /// <summary>Wears the title of this row of the list.</summary>
    public void PickTitle(int row)
    {
        if (!titlesOn || (uint)row >= (uint)titles.Length) return;
        CloseTitles();
        Rehover();
        if (row == SelectedTitle) return;
        SelectedTitle = row;
        Placed(CharacterDirty.Title);
        Report?.Invoke("onTitleChange", new object[] { titles[row].Id });
    }

    string lastClick, lastRight, rightPressed;
    long clickAt, rightAt, pressedItem, rightPressedItem, lastClickItem, lastRightItem;

    /// <summary>A click is the second of two on the same item in the same slot (the third one starts a new pair).</summary>
    bool Second(ref string last, ref long lastItem, ref long at, string slot, long item)
    {
        long now = Clock();
        bool second = last == slot && lastItem == item && now - at <= BagWindow.DoubleClickMs;
        last = second ? null : slot;
        lastItem = item;
        at = now;
        return second;
    }

    double turnX, turnY;

    /// <summary>The right button on the character's picture turns it until it is let go, also outside of the field.</summary>
    public void RightDown(double x, double y)
    {
        MouseMove(x, y);
        var at = HitTest(x, y);
        rightPressed = at.Part == CharacterSpot.Slot ? slots[at.Index].Binding : null;
        rightPressedItem = rightPressed != null ? ItemAt(rightPressed) : 0;
        if (at.Part != CharacterSpot.Avatar || !AvatarShown) return;
        turning = true; turnX = x; turnY = y;
        Hovered?.Invoke(hover, hover);
        Report?.Invoke("onAvatarMouseDown", new object[] { 1 });
    }

    /// <summary>A right click uses the slot at once; the second one of a double click does nothing.</summary>
    public void RightUp(double x, double y)
    {
        string slot = rightPressed;
        rightPressed = null;
        if (turning)
        {
            turning = false;   // it stays as the last mouse move left it, also when let go beside the window
            MouseMove(x, y);
            Mark(CharacterDirty.Avatar);
            return;
        }
        if (slot == null || HitTest(x, y) is not { Part: CharacterSpot.Slot } h || slots[h.Index].Binding != slot || ItemAt(slot) != rightPressedItem) return;
        if (!Second(ref lastRight, ref lastRightItem, ref rightAt, slot, rightPressedItem)) TakeOff(h.Index);
    }

    /// <summary>The wheel moves the open title list or the stat list a row for each step (a notch already comes as so many as the
    /// scroll speed option says), and zooms the character over its picture.</summary>
    public bool Wheel(double x, double y, int notches)
    {
        var over = HitTest(x, y);
        if (OnTitles(over)) TitleBar.Wheel(notches);
        else if (OnStats(over) || Wide && In(x, y, StatX, StatY, StatWidth, StatHeight)) ScrollStats(StatScroll - notches);
        else if (over.Part == CharacterSpot.Avatar && AvatarShown) { Report?.Invoke("onAvatarMouseWheel", new object[] { notches }); return true; }
        else return false;
        MouseMove(x, y);
        return true;
    }

    // ---- tooltips

    /// <summary>The text a part explains itself with; null for a part without one (a slot's comes from the controller).</summary>
    public string TooltipText(CharacterHit h) => h.Part switch
    {
        CharacterSpot.Tab => tabs[h.Index].Tooltip,
        CharacterSpot.Picture => "$s_tooltip_myinfo_profile",
        CharacterSpot.News => "$s_myinfo_my_news_tooltip",
        CharacterSpot.Closet => "$s_tooltip_myinfo_closet",
        CharacterSpot.Job => "$s_tooltip_myinfo_job",
        CharacterSpot.Level => "$s_tooltip_myinfo_level",
        CharacterSpot.Trophies => "$s_tooltip_myinfo_trophyPoint",
        CharacterSpot.ItemLevel => itemLevel.Tooltip,
        CharacterSpot.Attack => attack.Tooltip,
        CharacterSpot.Defense => defense.Tooltip,
        CharacterSpot.StatPoint or CharacterSpot.StatPlus => PointTooltip(h.Index),
        CharacterSpot.PointsLeft => PointTooltip(-1),
        CharacterSpot.Wedding => WeddingTooltip(),
        _ => null,
    };

    /// <summary>The part a text tooltip stands at, on which side of it, and how long it stays.</summary>
    public (double X, double Y, double Width, double Height, int Align, int StayMs) TooltipPlace(CharacterHit h)
    {
        switch (h.Part)
        {
            case CharacterSpot.Tab: return (TabX + h.Index * TabStep, TabY, TabWidth, TabHeight, TabTooltipAlign, TooltipMs);
            case CharacterSpot.Job: return (JobX, JobY, JobWidth, LevelY - JobY, StatTooltipAlign, TooltipMs);
            case CharacterSpot.Level: return (JobX, LevelY, JobWidth, 30, StatTooltipAlign, TooltipMs);
            case CharacterSpot.Trophies: return (TrophyX, TrophyY, TrophyRight - TrophyX, 26, TabTooltipAlign, TooltipMs);
            case CharacterSpot.ItemLevel: return (ScoreX, 270, ScoreWidth, 50, StatTooltipAlign, ScoreTooltipMs);
            case CharacterSpot.Attack: return (ScoreX, 329, ScoreWidth, 50, StatTooltipAlign, ScoreTooltipMs);
            case CharacterSpot.Defense: return (ScoreX, 386, ScoreWidth, 50, StatTooltipAlign, ScoreTooltipMs);
            case CharacterSpot.StatPoint or CharacterSpot.StatPlus: return (PointX, PointY + h.Index * PointStep, ScoreWidth, PlusHeight, StatTooltipAlign, TooltipMs);
            case CharacterSpot.PointsLeft: return (LeftX, LeftY, LeftWidth, LeftHeight, StatTooltipAlign, TooltipMs);
            default:
                var (x, y, width, height) = Box(h.Part);
                return (x, y, width, height, TabTooltipAlign, TooltipMs);
        }
    }
}
