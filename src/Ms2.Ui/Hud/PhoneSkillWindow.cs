using System.Globalization;
using Ms2.Formats.Options;
using Ms2.Ui.Phone;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>
/// The skill window laid out for fingers: the skill tree, what the chosen skill does, and the quick slots where the touch controls
/// have them. What it shows and what its buttons do are the desktop window's (<see cref="SkillWindow"/>), so the tree's rules and the
/// packets are those of <see cref="SkillBookTreeController"/>. A tap on a skill or a slot only chooses it.
/// </summary>
public sealed partial class PhoneSkillWindow : PhoneWindow
{
    /// <summary>The width it needs at the reference height between the safe edges: that of a 16:9 screen.</summary>
    public const int LayoutWidth = 2520;
    /// <summary>The least the tree and the details take, and the most the tree does.</summary>
    const int TreeLeast = 800, TreeMost = 1010, DetailLeast = 640;
    /// <summary>The game menu's picture of the skill entry.</summary>
    public const string TitlePicture = "commonresource#export_common_menu_skillbook";
    /// <summary>All pictures of the client the window shows, to be made before it opens.</summary>
    public static readonly string[] Pictures = { TitlePicture };

    const string OwnKey = "$s_ms2godot_skill_";
    string Own(string name) => T(OwnKey + name);
    string T(string key) => Translate(key);
    string T(string key, object with) => Ms2.Quest.ClientFormat.Format(T(key), with);

    readonly PhoneArea tree, detail, arc;
    public PhoneArea Tree => tree;
    public PhoneArea Detail => detail;
    public PhoneArea Arc => arc;
    public SkillWindow Skills { get; }

    // ---- what the host gives

    public Func<string, string> Translate = static key => key;
    /// <summary>The tooltip of a skill at the level it has (0), the next one (1) or the one before (-1); null without one.</summary>
    public Func<uint, int, IReadOnlyDictionary<string, object>> Tip = static (_, _) => null;
    public Func<uint, string> SkillName = static _ => "", SkillIcon = static _ => null;
    /// <summary>The saved book has the skill, so it can go to a quick slot.</summary>
    public Func<uint, bool> InBook = static _ => true;
    /// <summary>The server is asked and has not answered: no other build can be shown until it has.</summary>
    public Func<bool> Asks = static () => false;
    public Func<string> PointsText = static () => null;
    /// <summary>What a quick slot holds: a skill's id, less than 0 for an item, 0 for nothing.</summary>
    public Func<int, long> QuickId = static _ => 0;
    public Func<int, string> QuickIcon = static _ => null, QuickName = static _ => "";
    /// <summary>The slot can be changed.</summary>
    public Func<int, bool> QuickFree = static _ => false;
    /// <summary>Puts a skill of the tree into a slot, moves a slot's content into another one, and empties a slot.</summary>
    public Action<uint, int> PutQuick;
    public Action<int, int> MoveQuick;
    public Action<int> ClearQuick;
    /// <summary>The word of a button that has no quick slot, null for none.</summary>
    public Func<TouchButton, string> ButtonWord = static _ => null;

    // ---- what is chosen

    /// <summary>The skill whose details are shown, 0 for none, and the quick slot that was tapped, -1 for none.</summary>
    public uint Chosen { get; private set; }
    public int ChosenSlot { get; private set; } = -1;
    public int Page { get; private set; }
    uint needsOf;
    bool needsChanged, marking;
    readonly int perPage;      // of the arrangement it was made with: the controls' layout goes on to the next one
    bool chooseFirst = true;

    public PhoneSkillWindow(PhoneKit kit, TouchLayout touch) : base(kit)
    {
        this.touch = touch;
        perPage = touch.PagePlaces;
        int g = M.Gap, room = Inside.W - 2 * g;
        int slots = Math.Min(SlotsWidth(), room - M.S(TreeLeast) - M.S(DetailLeast));
        int skills = Math.Clamp((int)((room - slots) * 0.54), M.S(TreeLeast), Math.Max(M.S(TreeLeast), M.S(TreeMost)));
        int text = room - slots - skills;
        if (touch.Mirrored)
        {
            arc = AddArea("slots", Inside.X, slots);
            detail = AddArea("details", arc.Box.Right + g, text, true);
            tree = AddArea("tree", detail.Box.Right + g, skills, true);
        }
        else
        {
            tree = AddArea("tree", Inside.X, skills, true);
            detail = AddArea("details", tree.Box.Right + g, text, true);
            arc = AddArea("slots", detail.Box.Right + g, slots);
        }
        PlaceSlots();
        var last = touch.Mirrored ? tree.Box : arc.Box;
        int close = M.S(248);
        CloseEdges = new PhoneRect(last.Right - close, last.Y, close, last.H);
        OwnEdges = new PhoneRect(detail.Box.X, last.Y, CloseEdges.X - g - detail.Box.X, last.H);
        Skills = new SkillWindow { Whole = (M.Screen.Width, M.Screen.Height), Stepped = StepBack };
        Skills.Changed = Changes;
    }

    /// <summary>The words that wait for the translator.</summary>
    public void Start() { SetTitle(T("$s_skill_title"), TitlePicture); MarkAll(); }

    /// <summary>Shows what the window showed that this one replaces on a changed screen.</summary>
    public void Follow(PhoneSkillWindow before)
    {
        (Chosen, ChosenSlot, chooseFirst) = (before.Chosen, before.ChosenSlot, before.chooseFirst);
        // the pages of the other arrangement hold another number of slots
        Page = Math.Clamp((ChosenSlot >= 0 ? ChosenSlot : before.Page * before.perPage) / perPage, 0, touch.PageCount - 1);
    }

    /// <summary>The window is gone from its stage.</summary>
    public void Closed() => Rest();

    void Changes()
    {
        var what = Skills.TakeDirty();
        ulong skills = Skills.TakeSkills();
        if ((what & (SkillDirty.Tabs | SkillDirty.Points | SkillDirty.Body | SkillDirty.Buttons)) != 0)
        {
            Mark(Bar);
            if (PopupName is BuildsPopup or PointsPopup) Mark(Popup);
        }
        if (skills != 0 || (what & ~(SkillDirty.Tabs | SkillDirty.Points | SkillDirty.Motion)) != 0) { Mark(tree); Mark(detail); }
        if (!marking && (skills != 0 || (what & SkillDirty.Tree) != 0)) needsChanged = true;
        if ((what & SkillDirty.Points) != 0) Mark(detail);      // whether a level can be raised
    }

    protected override void BeforeSettle()
    {
        if (Skills.SkillCount == 0) return;
        if (chooseFirst || Chosen == 0 && ChosenSlot < 0)
        {
            chooseFirst = false;
            if (Skills.IndexOf(Chosen) < 0) Take(First(), false);
        }
        // a level that changed, the chosen skill's or another's, changes what is still needed
        if (needsOf == Chosen && !needsChanged) return;
        (needsOf, needsChanged, marking) = (Chosen, false, true);
        Skills.ClearMarks();
        if (needsOf != 0 && Skills.IndexOf(needsOf) >= 0) Skills.NeedsOf?.Invoke(needsOf, true);
        marking = false;
    }

    uint First()
    {
        int best = 0;
        for (int i = 1; i < Skills.SkillCount; i++)
            if ((Skills.Skill(i).Y, Skills.Skill(i).X).CompareTo((Skills.Skill(best).Y, Skills.Skill(best).X)) < 0) best = i;
        return Skills.Skill(best).Id;
    }

    /// <summary>A tap on a skill: its details, and the page of the slots it is in.</summary>
    public void Choose(uint skill)
    {
        ChosenSlot = -1;
        Take(skill, true);
        if (SlotOf(skill) is >= 0 and var slot) Page = slot / touch.PagePlaces;
        Mark(arc);
    }

    void Take(uint skill, bool top)
    {
        if (top && skill != Chosen) detail.List.Scroll.Jump(0);
        Chosen = skill;
        Mark(tree);
        Mark(detail);
        Mark(arc);
    }

    /// <summary>The first tree of the other rank, or of another build, chooses its first skill.</summary>
    void PickRank(int rank)
    {
        if (rank + 1 == Skills.Rank) return;
        Skills.PickRank(rank);
        if (rank + 1 != Skills.Rank) return;      // not while the server is asked
        ChosenSlot = -1;
        chooseFirst = true;
        tree.List.Scroll.Jump(0);
        Mark(detail);
        Mark(arc);
    }

    protected override void Build(PhoneArea area)
    {
        if (area == tree) BuildTree();
        else if (area == detail) BuildDetail();
        else BuildSlots();
    }

    // ---- the tree

    void BuildTree()
    {
        var c = ContentOf(tree);
        int y = c.Y;
        if (Skills.RankButtons)
        {
            Kit.TabRow(tree.Parts, "ranks", new PhoneRect(c.X, y, c.W, M.Button), new PhoneKit.Cell[]
            {
                new("rank 1", T("$s_skillbook_subjob_0"), () => PickRank(0)), new("rank 2", T("$s_skillbook_subjob_1"), () => PickRank(1)),
            }, Skills.Rank - 1, M.Big);
            y += M.Button + M.Gap;
        }
        Kit.ButtonRow(tree.Parts, "tree foot", FootOf(tree), new PhoneKit.Cell[]
        {
            new("reset", T("$s_skillbook_reset_skill"), Skills.Reset, Waits ?? (Skills.CanReset ? null : Own("no_reset"))),
            new("save", T("$s_skillbook_apply_skill"), Skills.Apply, Waits ?? (Skills.CanApply ? null : Own("no_save")), Look: PhoneLook.Yellow),
        }, M.Big);
        BuildSkills(new PhoneRect(c.X, y, c.W, FootTop - M.Gap - y));
    }

    int nameSize;
    string[][] names = [];

    void BuildSkills(PhoneRect room)
    {
        var list = tree.List;
        list.Clear();
        list.Bar = default;
        list.Rim = M.Rim;
        int count = Skills.SkillCount, columns = 4, rows = 0;
        for (int i = 0; i < count; i++) { columns = Math.Max(columns, Skills.Skill(i).X + 1); rows = Math.Max(rows, Skills.Skill(i).Y + 1); }
        list.View = room;
        list.Content = 0;
        if (count == 0) { list.Sized(); return; }
        int g = M.Gap, width = (room.W + g) / columns - g;
        // two digits beside the picture stay as far from the cell's edge as every text
        int icon = Math.Min(M.S(112), 2 * (width / 2 - g - M.S(10) - (int)Math.Ceiling(Kit.Advance("10", M.S(36)))));
        Names(width - 2 * (g + M.S(4)));       // clear of the chosen one's frame, and in line with the other texts at the area's edge
        int most = 1;
        for (int i = 0; i < count; i++) most = Math.Max(most, names[i].Length);
        int line = PhoneKit.LinePitch(nameSize), text = most * line, least = 2 * M.S(12) + icon + M.S(10) + text;
        // the rows fill the view, so a list that rests cuts none
        int whole = Math.Clamp((room.H + g) / (least + g), 1, Math.Max(1, rows)), pitch = (room.H + g) / whole;
        if (whole == rows) pitch = Math.Min(pitch, least + M.S(60) + g);
        int high = pitch - g;
        list.View = room with { H = Math.Min(room.H, whole * pitch - g) };
        list.Row = pitch;
        for (int i = 0; i < count; i++)
        {
            var s = Skills.Skill(i);
            uint id = s.Id;
            var look = Skills.Look(i);
            var box = new PhoneRect(s.X * (width + g), s.Y * pitch, width, high);
            var p = new PhonePart
            {
                Name = "skill " + id.ToString(CultureInfo.InvariantCulture), Kind = PhoneKind.Field, Look = id == Chosen ? PhoneLook.CardOn : PhoneLook.None, Box = box,
                Tap = () => Choose(id), Clicks = true, Chosen = id == Chosen, Marked = Skills.Mark(id) != null, Dot = s.New, Label = SkillName(id), LabelSize = nameSize,
            };
            int top = box.Y + (high - icon - M.S(10) - text) / 2, middle = box.X + width / 2;
            var at = new PhoneRect(middle - icon / 2, top, icon, icon);
            if (!string.IsNullOrEmpty(look.Icon)) p.Icons.Add(new PhoneIcon(look.Icon, at, s.Disable ? 0x5a5a5au : s.Learn ? PhoneKit.White : 0xa0a0a0u));
            uint color = s.LevelColor >= 0 ? (uint)s.LevelColor : s.Disable ? PhoneKit.OffInk : s.CanNext ? PhoneKit.Good : PhoneKit.Yellow;
            string level = Level(s.Level).Now;
            p.Texts.Add(new PhoneText(level, M.S(36), color, at.Right + M.S(6), at.Bottom - M.S(20), PhoneAlign.Left, M.S(6)));
            double first = top + icon + M.S(10) + (text - names[i].Length * line) / 2.0 + line / 2.0;
            for (int k = 0; k < names[i].Length; k++)
                p.Texts.Add(new PhoneText(names[i][k], nameSize, s.Disable ? PhoneKit.OffInk : PhoneKit.OnCell, middle, (int)Math.Round(first + k * line), PhoneAlign.Middle));
            list.Parts.Add(p);
        }
        list.Content = rows * pitch - g;
        list.Sized();
        if (list.Content > list.View.H) list.Bar = new PhoneRect(tree.Box.Right - M.S(11), list.View.Y, M.S(6), list.View.H);
    }

    /// <summary>The names in as few lines as their words allow, all in one size: the largest that breaks no word. Words that no
    /// readable size keeps whole are broken at a syllable.</summary>
    void Names(int width)
    {
        names = new string[Skills.SkillCount][];
        for (nameSize = M.Small; nameSize >= M.Least; nameSize--)
            if (Lines(width, true)) return;
        nameSize = M.Least;       // as few of them as can be
        Lines(width, false);
    }

    /// <summary>The names' lines in the size set; false when one is higher than three or, with <paramref name="whole"/>, has a broken word.</summary>
    bool Lines(int width, bool whole)
    {
        bool fits = true;
        for (int i = 0; i < names.Length; i++)
        {
            var words = new List<string>();
            foreach (var word in (SkillName(Skills.Skill(i).Id) ?? "").Split(' '))
            {
                var pieces = WordBreak.Pieces(word, s => Kit.Advance(s, nameSize) <= width, s => Kit.Advance(s, nameSize));
                if (whole && (pieces.Count > 1 || Kit.Advance(word, nameSize) > width)) return false;
                words.AddRange(pieces);
            }
            names[i] = Kit.Wrap(new[] { new PhoneRun(string.Join(' ', words), PhoneKit.White) }, nameSize, width).Select(l => l[0].Text).ToArray();
            fits &= names[i].Length <= 3;
        }
        return fits;
    }

    /// <summary>"3/10" as its two numbers.</summary>
    static (string Now, string Most) Level(string text) => (text ?? "").IndexOf('/') is >= 0 and var at ? (text[..at].Trim(), text[(at + 1)..].Trim()) : (text ?? "", "");

    // ---- the details

    readonly PhoneSheet sheet = new();

    void BuildDetail()
    {
        sheet.Clear();
        var c = ContentOf(detail);
        detail.List.Clear();
        detail.List.Bar = default;
        bool item = ChosenSlot >= 0 && QuickId(ChosenSlot) < 0;
        if (Chosen == 0 && !item)
        {
            sheet.Nothing = true;
            sheet.Empty = Own("choose");
            BuildSheet(detail, sheet);
            return;
        }
        int bottom = FootTop - M.Gap, index = item ? -1 : Skills.IndexOf(Chosen);
        if (item) (sheet.Name, sheet.Binding) = (QuickName(ChosenSlot), SlotKey + ChosenSlot.ToString(CultureInfo.InvariantCulture));
        else ReadSkill(index);
        int high = M.Foot + M.S(30);      // three lines apart from one another
        SheetHead(detail, sheet, new PhoneRect(c.X, c.Y, c.W, high));
        if (index >= 0)
        {
            bottom -= M.Button;
            BuildLevel(index, new PhoneRect(c.X, bottom, c.W, M.Button));
            int head = M.S(44);
            detail.Parts.Add(Kit.Text("level name", Own("level"), head, PhoneKit.Gold, c.X + M.Gap, bottom - PhoneKit.LinePitch(head) / 2 - M.Gap / 2, width: c.W - 2 * M.Gap));
            bottom -= PhoneKit.LinePitch(head) + 2 * M.Gap;
        }
        int top = c.Y + high + M.Gap;
        detail.Parts.Add(Kit.Divider(c.X, top, c.W));
        top += M.S(3) + M.Gap;
        SheetLines(detail, sheet, new PhoneRect(c.X, top, c.W, bottom - top));
        Kit.ButtonRow(detail.Parts, "details foot", FootOf(detail), Feet(item, index), M.Big);
    }

    const string SkillKey = "skill ", SlotKey = "quick ";
    /// <summary>The picture of the details' head.</summary>
    public string PictureOf(string binding) =>
        binding == null ? null
        : binding.StartsWith(SkillKey, StringComparison.Ordinal) && uint.TryParse(binding.AsSpan(SkillKey.Length), out uint id) ? SkillIcon(id)
        : binding.StartsWith(SlotKey, StringComparison.Ordinal) && int.TryParse(binding.AsSpan(SlotKey.Length), out int slot) ? QuickIcon(slot) : null;

    void ReadSkill(int index)
    {
        sheet.Binding = SkillKey + Chosen.ToString(CultureInfo.InvariantCulture);
        sheet.Name = SkillName(Chosen);
        var now = Tip(Chosen, 0);
        if (now == null) return;
        var next = index >= 0 ? Tip(Chosen, 1) : null;
        bool learnt = index < 0 || Skills.Skill(index).Learn;
        var stat = Of(now, "statDescription");
        sheet.Under = learnt ? Plain(stat, "level") : Own("not_learnt");
        if (Plain(now, "itemEquip") is { Length: > 0 } worn && SlotOf(Chosen) >= 0) sheet.Limit = worn;
        // before the first point the level shown is the one that the point gives
        if (learnt) Effect(now, null);
        if (next != null)
        {
            var then = Of(next, "statDescription");
            sheet.Lines.Add(new PhoneLine(PhoneLineKind.Head, Plain(then, "level"), PhoneKit.Gold));
            Effect(next, learnt ? now : null);
        }
        Rows(next ?? now, "requireDescription", true);
        Rows(now, "extraDescription", false);
        if (Of(now, "skillElement") is { } element && Plain(element, "text") is { Length: > 0 } what) sheet.Lines.Add(new PhoneLine(PhoneLineKind.Small, what, PhoneKit.Quiet));
    }

    /// <summary>What a level does and costs; beside <paramref name="before"/> only what is not the same there.</summary>
    void Effect(IReadOnlyDictionary<string, object> tip, IReadOnlyDictionary<string, object> before)
    {
        string text = Plain(tip, "skillDescription"), old = Plain(before, "skillDescription");
        if (before == null || text != old)
            foreach (var line in text.Split('\n'))
                if (line.Trim() is { Length: > 0 } words) sheet.Lines.Add(new PhoneLine(PhoneLineKind.Main, words, PhoneKit.OnCell));
        var (stat, was) = (Of(tip, "statDescription"), Of(before, "statDescription"));
        foreach (string cost in Costs)
        {
            string value = Plain(stat, cost);
            if (value.Length == 0 || before != null && value == Plain(was, cost)) continue;
            // the name, then the number: "Spirit 15"
            int at = cost == "cooltime" ? -1 : value.LastIndexOf(' ');
            sheet.Lines.Add(at > 0 ? new PhoneLine(PhoneLineKind.Main, value[..at], PhoneKit.Quiet, value[(at + 1)..]) : new PhoneLine(PhoneLineKind.Main, value, PhoneKit.Quiet));
        }
    }

    static readonly string[] Costs = { "statSP", "statEP", "cooltime" };

    void Rows(IReadOnlyDictionary<string, object> tip, string name, bool parted)
    {
        if (!tip.TryGetValue(name, out var rows) || rows is not IEnumerable<object> list) return;
        bool first = true;
        foreach (var row in list)
        {
            if (row is not IReadOnlyDictionary<string, object> r || Plain(r, "text") is not { Length: > 0 } text) continue;
            sheet.Lines.Add(new PhoneLine(PhoneLineKind.Small, text, r.GetValueOrDefault("color") as string == Unmet ? PhoneKit.Bad : first && parted ? PhoneKit.Gold : PhoneKit.Quiet)
                { Parted = first });
            first = false;
        }
    }

    /// <summary>The colour of a requirement that is not met.</summary>
    const string Unmet = "ff4040";

    static IReadOnlyDictionary<string, object> Of(IReadOnlyDictionary<string, object> d, string name) =>
        d != null && d.TryGetValue(name, out var v) ? v as IReadOnlyDictionary<string, object> : null;
    static string Plain(IReadOnlyDictionary<string, object> d, string name) =>
        d != null && d.TryGetValue(name, out var v) && v is string s ? OptionSearch.PlainText(s) ?? "" : "";

    /// <summary>A step down, the level, a step up.</summary>
    void BuildLevel(int index, PhoneRect row)
    {
        var s = Skills.Skill(index);
        uint id = s.Id;
        int g = M.Gap, step = (row.W - 2 * g) / 3;
        var (now, most) = Level(s.Level);
        PhonePart Step(string name, string label, int x, Action tap, string why)
        {
            var p = Kit.Button(name, new PhoneRect(x, row.Y, step, row.H), label, tap, why: why, size: M.Big, row: "level");
            (p.Again, p.Key) = (true, id.ToString(CultureInfo.InvariantCulture));
            return p;
        }
        detail.Parts.Add(Step("lower", "-1", row.X, () => Skills.LowerSkill(id), Waits ?? (s.CanPrev ? null : Own("no_lower"))));
        var field = new PhonePart { Name = "level", Kind = PhoneKind.Field, Look = PhoneLook.Field, Box = new PhoneRect(row.X + step + g, row.Y, row.W - 2 * (step + g), row.H), Row = "level" };
        detail.Parts.Add(Kit.Face(field, now + " / " + most, M.Big, s.LevelColor >= 0 ? (uint)s.LevelColor : PhoneKit.White));
        detail.Parts.Add(Step("raise", "+1", row.Right - step, () => Skills.RaiseSkill(id), Waits ?? (s.CanNext ? null : NoRaise(s, now == most))));
    }

    string NoRaise(in SkillSlotInfo s, bool most)
    {
        if (most) return Own("no_raise");
        if (Skills.Remain <= 0) return Own("no_points");
        if ((Tip(s.Id, 1) ?? Tip(s.Id, 0)) is { } tip && tip.TryGetValue("requireDescription", out var rows) && rows is IEnumerable<object> list)
            foreach (var row in list)
                if (row is IReadOnlyDictionary<string, object> r && r.GetValueOrDefault("color") as string == Unmet && Plain(r, "text") is { Length: > 0 } text) return text;
        return Own("not_now");
    }

    // ---- the title bar

    public const string BuildsPopup = "builds", PointsPopup = "points";

    protected override void BuildOwn(PhoneRect box)
    {
        // the field stands over the details, the build's button from there to the close button
        var field = new PhonePart { Name = "points", Kind = PhoneKind.Field, Look = PhoneLook.Field, Box = box with { W = detail.Box.W }, Row = "title bar", Tap = ShowPoints, Clicks = true };
        string number = Skills.Remain.ToString(CultureInfo.InvariantCulture), words = T(Skills.Rank == 2 ? "$s_skillbook_remain_point_subjob_1" : "$s_skillbook_remain_point");
        int size = M.S(44), middle = box.Y + box.H / 2, room = field.Box.W - 4 * M.Gap;
        double after = Kit.Width(number, M.Big) + M.Gap;
        var (lines, small) = Kit.Fit(words, size, room - after, box.H, 1);
        double wide = Kit.Width(lines[0], small);
        int x = field.Box.X + (int)Math.Round((field.Box.W - wide - after) / 2);
        field.Texts.Add(new PhoneText(lines[0], small, PhoneKit.Gold, x, middle));
        field.Texts.Add(new PhoneText(number, M.Big, Skills.RemainChanged ? PhoneKit.Good : PhoneKit.White, (int)Math.Round(x + wide + M.Gap), middle));
        field.Label = words;
        Bar.Parts.Add(field);
        int left = detail.Box.Right + M.Gap;
        string build = Skills.TabCount > 0 ? Skills.TabName(Skills.SelectedTab) : "";
        // the name, and beside it the sign that a list opens
        var pick = Kit.Button("build", new PhoneRect(left, box.Y, box.Right - left, box.H), null, Skills.TabCount > 0 ? ShowBuilds : null, why: Waits, row: "title bar");
        int signH = M.S(40), signW = (int)Math.Round(signH * Kit.Font.Shape(PhoneKit.Next));
        uint ink = pick.Off ? PhoneKit.OffInk : PhoneKit.Ink;
        Kit.Face(pick, build, M.Big, ink, within: pick.Box with { W = pick.Box.W - signW - M.Gap });
        double named = pick.Texts.Count == 0 ? 0 : pick.Texts.Max(t => Kit.Width(t.Text, t.Size));
        int signX = (int)Math.Round(pick.Box.X + (pick.Box.W - signW - M.Gap + named) / 2) + M.Gap;
        pick.Icons.Add(new PhoneIcon(PhoneKit.Next, new PhoneRect(signX, middle - signH / 2, signW, signH), ink));
        Bar.Parts.Add(pick);
    }

    PhoneRect Below => new(0, Inside.Y, M.Screen.Width, M.Screen.Height - Inside.Y);

    /// <summary>Where the points come from.</summary>
    void ShowPoints()
    {
        if (OptionSearch.PlainText(PointsText() ?? "") is not { Length: > 0 }) return;
        OpenPopup(PointsPopup, Below, () =>
        {
            int g = M.Gap, size = M.Text(40), pitch = PhoneKit.LinePitch(size) + M.S(12), w = Math.Min(M.S(1100), Inside.W);
            var lines = new List<string>();
            foreach (var given in (OptionSearch.PlainText(PointsText() ?? "") ?? "").Split('\n'))
                foreach (var l in Kit.Wrap(new[] { new PhoneRun(given, PhoneKit.OnCell) }, size, w - 6 * g)) lines.Add(l.Length > 0 ? l[0].Text : "");
            int most = (Inside.H - 6 * g) / pitch, x = Math.Clamp(detail.Box.X + (detail.Box.W - w) / 2, Inside.X, Inside.Right - w);
            var inside = PopupPanel(x, Inside.Y, w, Math.Min(lines.Count, most) * pitch + 6 * g);
            for (int i = 0; i < lines.Count && i < most; i++)
                if (lines[i].Length > 0) Popup.Parts.Add(Kit.Text("points " + i, lines[i], size, PhoneKit.OnCell, inside.X + 2 * g, inside.Y + 2 * g + i * pitch + pitch / 2));
        });
    }

    /// <summary>The builds and what is done with the shown one.</summary>
    void ShowBuilds() => OpenPopup(BuildsPopup, Below, () =>
    {
        int g = M.Gap, w = Math.Min(M.S(1240), Inside.W), n = Skills.TabCount, half = (w - 3 * g) / 2, y = Inside.Y + g;
        var cells = new List<PhoneKit.Cell>
        {
            new("use", T(Skills.Current ? "$s_skillbook_current_tab" : "$s_skillbook_use_current_tab"), () => { ClosePopup(); Skills.UseTab(); }, Skills.Current ? T("$s_skillbook_current_tab") : null),
            new("name", T("$s_skillbook_tab_default_rclick_menu_setting_tab"), () => { ClosePopup(); Skills.NameTab(); }),
            new("presets", T("$s_skillbook_auto_distribute"), () => { ClosePopup(); Skills.Distribute(); }, Skills.CanDistribute ? null : Own("no_points")),
            new("lapenshards", T("$s_skillbook_lapenshard"), () => { ClosePopup(); Skills.OpenLapenshard(); }),
        };
        if (Skills.CanAddTab) cells.Add(new("add", Own("add_build"), () => { ClosePopup(); Skills.AddTab(); }));
        int rows = (cells.Count + 1) / 2;
        var inside = PopupPanel(CloseEdges.Right - w, Inside.Y, w, (rows + 1) * (M.Button + g) + g);
        var tabs = new PhoneKit.Cell[n];
        for (int i = 0; i < n; i++) { int tab = i; tabs[i] = new("build " + (i + 1).ToString(CultureInfo.InvariantCulture), Skills.TabName(i), () => PickBuild(tab)); }
        if (n > 0) Kit.TabRow(Popup.Parts, "builds", new PhoneRect(inside.X, y, inside.W, M.Button), tabs, Skills.SelectedTab, M.Big);
        y += M.Button + g;
        for (int i = 0; i < cells.Count; i += 2, y += M.Button + g)
        {
            var pair = cells.GetRange(i, Math.Min(2, cells.Count - i));
            Kit.ButtonRow(Popup.Parts, "build row " + i, new PhoneRect(inside.X, y, inside.W, M.Button), pair, M.Big);
        }
    });

    void PickBuild(int tab)
    {
        if (tab == Skills.SelectedTab || Asks()) return;
        Skills.PickTab(tab);
        Mark(detail);
    }
}
