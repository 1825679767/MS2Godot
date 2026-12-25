using System.Globalization;
using Ms2.Quest;
using Ms2.Ui.Phone;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The quest journal laid out for fingers: the shown quest left, the three states over the list in the middle, the four categories
/// right. What it shows and what a tap does is <see cref="QuestWindowState"/>'s, as for the window with a mouse.
/// </summary>
public sealed class PhoneQuestWindow : PhoneWindow
{
    const double DetailWidth = 904, CategoryWidth = 248, TrackWidth = 204, ListLeast = 1300;
    /// <summary>The width the layout needs at the reference height, between the safe edges.</summary>
    public const int LayoutWidth = (int)(DetailWidth + CategoryWidth + ListLeast) + 32;
    const uint Gold = PhoneKit.Gold, Good = 0x9be04a, Soft = 0xccd2da, Count = 0xffe14d, Money = 0xffe08a;

    // ---- the client's pictures

    const string Menu = "component_v1#export_common_mainmanu", Movie = "uiquestdialog#";
    public const string TitlePicture = Menu + "@30";
    static readonly string[] TabPictures = { Menu + "@530", Menu + "@550", Menu + "@20", Menu + "@50" };
    internal const string BoxOff = Movie + "export_checkbox@up:all", BoxOn = Movie + "export_checkbox@selected_up:all";
    const string ShutPicture = Movie + "qd_renderer_chapter/icon@0", OpenPicture = Movie + "qd_renderer_chapter/icon@10";
    static readonly string[] States = { "satisfied", "satisfied_epic", "satisfied_repeat", "satisfied_event", "complete" };
    /// <summary>The sign of a quest's state, as in the journal's list; null for a state without one.</summary>
    static string StatePicture(string state) => Array.IndexOf(States, state) is >= 0 and var i ? StatePictures[i] : null;
    static readonly string[] StatePictures = States.Select((_, i) => Movie + "qd_renderer_questList/m_stateIcon@" + 10 * i).ToArray();
    static string AmountPicture(RewardKind kind) => kind switch
    {
        RewardKind.Meso => "component_v1#export_icon_meso", RewardKind.Karma => "component_v1#export_icon_karma", RewardKind.Lu => "component_v1#export_icon_lu",
        _ => null,
    };
    /// <summary>All pictures the window shows, to be made before it opens.</summary>
    public static readonly string[] Pictures = new[] { TitlePicture, BoxOff, BoxOn, ShutPicture, OpenPicture }.Concat(TabPictures).Concat(StatePictures)
        .Concat(Enum.GetValues<RewardKind>().Select(AmountPicture).Where(p => p != null)).ToArray();

    // ---- the window's own words

    const string OwnKey = "$s_ms2godot_quest_";
    string Own(string name) => T(OwnKey + name);

    sealed class Journal(PhoneQuestWindow w) : QuestWindowState, IQuestWindow
    {
        public override (double Width, double Height) CentredSize => (w.M.Screen.Width, w.M.Screen.Height);
        public override bool CoversStage => true;
        protected override void Mark(QuestDirty what) => w.Changes(what);
        protected override void RowsChanged() { w.Resize(); w.Refresh(); w.Mark(w.detail); }     // its sign is the row's
        protected override void RowChanged(int row) => w.Refresh();
        protected override void ScrollTo(int row) => w.ToRow(row);
        protected override int ListPlace { get => w.list.List.Scroll.Offset; set { w.Resize(); w.list.List.Scroll.Jump(value); w.Mark(w.list); } }
        protected override void DetailChanged() { w.detail.List.Scroll.Jump(0); w.Mark(w.detail); w.LeaveItem(); }
        void IQuestWindow.Progressed(int quest) => w.Progressed(quest);
        public override bool LeaveSearch() => w.StepBack();
        public override bool EndSearch()
        {
            if (!base.EndSearch()) return false;
            if (SearchText.Length == 0) w.OpenSearch(false);
            return true;
        }
    }

    readonly PhoneArea detail, list, categories;
    public QuestWindowState Quests { get; }
    public PhoneArea Detail => detail;
    public PhoneArea List => list;

    /// <summary>What the list says of its quests in a few words; without it only their names stand there.</summary>
    public QuestNotes Notes;
    /// <summary>How many quests can be tracked.</summary>
    public Func<int> MostTracked = static () => 0;
    /// <summary>The tooltip of a goal's or reward's item, by its slot.</summary>
    public Func<string, IReadOnlyDictionary<string, object>> ItemTooltip = static _ => null;

    int pitch, firstRow, lastRow;
    bool moreRows;      // the rows are the same, only further ones are wanted

    public PhoneQuestWindow(PhoneKit kit) : base(kit)
    {
        int right = M.S(CategoryWidth), left = M.S(DetailWidth), g = M.Gap;
        detail = AddArea("quest", Inside.X, left, true);
        list = AddArea("list", Inside.X + left + g, Inside.W - left - right - 2 * g, true);
        categories = AddArea("categories", Inside.Right - right, right, true);
        CloseEdges = categories.Box;
        OwnEdges = list.Box;
        SearchShuts = true;
        Quests = new Journal(this);
        pitch = M.Foot + g;
    }

    string T(string key) => Quests.Translate(key);

    /// <summary>The words that wait for the translator.</summary>
    public void Start() { SetTitle(T("$s_quest_information"), TitlePicture); SearchHint = T(QuestWindowState.SearchHint); MarkAll(); }

    /// <summary>The window is gone from its stage.</summary>
    public void Closed() => Rest();

    void Changes(QuestDirty what)
    {
        if ((what & (QuestDirty.Tabs | QuestDirty.Back)) != 0) Mark(categories);
        if ((what & (QuestDirty.SubTabs | QuestDirty.Filter)) != 0) Mark(list);
        if ((what & (QuestDirty.Head | QuestDirty.Detail | QuestDirty.Actions | QuestDirty.Paper)) != 0) Mark(detail);
        if ((what & (QuestDirty.Buttons | QuestDirty.Back)) != 0) Mark(Bar);
        if ((what & QuestDirty.Panel) != 0) ShowOptions();
        if ((what & QuestDirty.Search) != 0) SearchMoved();
    }

    /// <summary>The number of tracked quests, or a goal's count, changed.</summary>
    public void Refresh() { Mark(Bar); Mark(list); }

    /// <summary>A quest's goals moved on: its row and, when it is the shown one, its goals say so, where they stand.</summary>
    void Progressed(int quest)
    {
        Mark(list);
        if (quest == (int)Quests.Id) Mark(detail);
    }

    protected override void BeforeSettle()
    {
        // whatever closed the menu, a tap beside it or another popup, closed the options
        if (Quests.SettingsOpen && PopupName != Options) Quests.ToggleSettings();
    }

    protected override void Build(PhoneArea area)
    {
        if (area == detail) BuildDetail();
        else if (area == list) BuildList();
        else if (area == categories) BuildCategories();
    }

    void BuildCategories()
    {
        var cells = new PhoneKit.Cell[Quests.Tabs];
        for (int i = 0; i < cells.Length; i++)
        {
            int tab = i;
            cells[i] = new("category " + i, T(QuestWindowState.TabLabel(i)), () => Quests.PickTab(tab), null, TabPictures[i]);
        }
        var view = categories.Box.Less(M.S(3));
        Kit.Column(categories, "categories", view, (view.H + M.RowGap) / cells.Length, cells, Quests.Tab);
    }

    // ---- the list

    PhoneRect ListView
    {
        get
        {
            int top = ContentTop + pitch, high = FootTop - M.Gap - top;
            // only whole rows show, the room that is left over is under them
            if (Quests.RowCount * pitch - M.Gap > high) high = Math.Max(1, (high + M.Gap) / pitch) * pitch - M.Gap;
            return new(list.Box.X + M.Gap, top, list.Box.W - 2 * M.Gap, high);
        }
    }

    void Resize()
    {
        list.List.View = ListView;
        list.List.Row = pitch;
        list.List.Content = Math.Max(0, Quests.RowCount * pitch - M.Gap);
        list.List.Sized();
    }

    void ToRow(int row)
    {
        Resize();
        int y = row * pitch, at = list.List.Scroll.Offset;
        if (y < at || y + M.Foot > at + list.List.View.H) list.List.Scroll.Jump(y);
        else if (list.List.Scroll.Running) list.List.Scroll.Jump(at);     // it would glide away from the row
        Mark(list);
    }

    /// <summary>Only the rows in the view, and as many above and below it, have parts: the finished quests are hundreds.</summary>
    (int First, int Last) Near()
    {
        int at = list.List.Scroll.Offset, view = list.List.View.H;
        return (Math.Max(0, (at - view) / pitch), Math.Min(Quests.RowCount - 1, (at + 2 * view) / pitch));
    }

    public override void Advance(double dt)
    {
        base.Advance(dt);
        KeepNear();
    }

    /// <summary>Makes the rows further on before the list reaches them.</summary>
    void KeepNear()
    {
        if (list.Stale || Quests.RowCount == 0) return;
        int at = list.List.Scroll.Offset, half = list.List.View.H / 2;
        bool above = firstRow > 0 && at - half < firstRow * pitch, below = lastRow < Quests.RowCount - 1 && at + list.List.View.H + half > (lastRow + 1) * pitch;
        if (!above && !below) return;
        moreRows = true;
        Mark(list);
        Settle();
        moreRows = false;
    }

    void BuildList()
    {
        var states = new PhoneKit.Cell[Quests.SubTabs];
        for (int i = 0; i < states.Length; i++)
        {
            int sub = i;
            states[i] = new("state " + i, T(Quests.SubTabLabel(i)), () => Quests.PickSubTab(sub));
        }
        var content = ContentOf(list);
        Kit.TabRow(list.Parts, "state", new PhoneRect(content.X, content.Y, content.W, M.Foot), states, Quests.SubTab, M.Big);
        BuildFilters();
        Resize();
        var l = list.List;
        // the list goes on while a finger moves it: the rows that are there already stay as they are
        var made = moreRows ? l.Parts.ToArray() : Array.Empty<PhonePart>();
        int next = 0;
        l.Clear();
        l.Rim = M.Rim;
        (firstRow, lastRow) = Near();
        for (int i = firstRow; i <= lastRow; i++)
        {
            while (next < made.Length && made[next].Box.Y < i * pitch) next++;
            int from = next;
            while (next < made.Length && made[next].Box.Y < (i + 1) * pitch) l.Parts.Add(made[next++]);
            if (next == from) BuildRow(i, i * pitch, l.View.W);
        }
        if (Quests.NothingFound)
            l.Parts.Add(Kit.Text("nothing found", PhoneMarkup.Text(T(QuestWindowState.NothingFoundText)), M.S(46), Soft, l.View.W / 2, M.Foot / 2, PhoneAlign.Middle, l.View.W - 2 * M.Gap));
        l.Bar = l.Content > l.View.H ? new PhoneRect(list.Box.Right - M.S(11), l.View.Y, M.S(6), l.View.H) : default;
    }

    /// <summary>Both filters show; the one that does not count for the open list is off and says for which it does.</summary>
    void BuildFilters()
    {
        string level = T("$s_quest_list_proper_level"), done = T("$s_quest_list_progress_only");
        bool first = Quests.SubTab == 0, second = Quests.ProgressOnlyShown;
        Kit.ButtonRow(list.Parts, "foot", FootOf(list), new PhoneKit.Cell[]
        {
            new("low levels", level, Quests.PickFilter, first ? null : level + ": " + T(Quests.SubTabLabel(0)), Box(Quests.ProperLevel)),
            new("done ones", done, Quests.PickFilter, second ? null : done + ": " + T(Quests.SubTabLabel(1)), Box(Quests.ProgressOnly)),
        }, M.Big, M.S(52));
    }

    static string Box(bool on) => on ? BoxOn : BoxOff;

    void BuildRow(int row, int y, int width)
    {
        var n = Quests.Row(row);
        var into = list.List.Parts;
        int side = 2 * M.Gap;
        switch (n.Renderer)
        {
            case QuestWindowState.ContinentRow or QuestWindowState.RegionRow:
                string name = n.Renderer == QuestWindowState.ContinentRow ? n.Label : string.IsNullOrEmpty(n.Code) ? n.Field : n.Code + "  " + n.Field;
                into.Add(Kit.Text("heading " + row, name, M.S(46), PhoneKit.White, M.Gap, y + M.Foot / 2, width: width - 2 * M.Gap));
                return;
            case QuestWindowState.ChapterRow:
            {
                var p = Card("chapter " + n.Chapter, new PhoneRect(0, y, width, M.Foot), () => Quests.PickRow(row), PhoneLook.CardHead);
                int x = side + Picture(p, Quests.Opened(n) ? OpenPicture : ShutPicture, side, M.S(40), M.S(52)) + side;
                string right = n.Level ?? "";
                if (Notes?.Chapter(n.Chapter) is { All: > 0 } c) right = (right.Length > 0 ? right + Dot : "") + ClientFormat.Format(Own("chapter"), c.Done, c.All);
                int end = width - side;
                if (right.Length > 0) end -= (int)Math.Ceiling(Put(p, right, M.S(38), Soft, end, y + M.Foot / 2, width * 0.45, PhoneAlign.Right)) + side;
                Put(p, n.Label, M.S(46), Gold, x, y + M.Foot / 2, end - x);
                into.Add(p);
                return;
            }
            case QuestWindowState.QuestRow:
            {
                bool track = QuestWindowState.HasCheck(n), chosen = row == Quests.Selected;
                int button = M.S(TrackWidth), w = track ? width - button - M.Gap : width;
                var p = Card("quest " + n.Id, new PhoneRect(0, y, w, M.Foot), () => Quests.PickRow(row), chosen ? PhoneLook.CardOn : PhoneLook.Card);
                p.Clicks = true;      // a chapter does not: it opens and shuts with a sound of its own
                p.Chosen = chosen;
                p.Dot = QuestWindowState.HasNew(n);
                int x = side + Picture(p, StatePicture(SignOf(n)), side, M.S(90), M.S(90)) + side, room = w - side - x, middle = y + M.Foot / 2;
                var (note, count, ready) = NoteOf(n);
                // a long goal is cut, not its count
                if (count.Length > 0) note = note.Length == 0 ? count : Kit.Cut(note, M.S(38), room, Dot + count);
                Put(p, n.Label, M.S(46), PhoneKit.White, x, note.Length == 0 ? middle : middle - M.S(34), p.Dot ? room - M.S(24) : room);     // clear of the dot
                Put(p, note, M.S(38), ready ? Good : Soft, x, middle + M.S(32), room, cut: true);
                into.Add(p);
                if (!track) return;
                // one that is always tracked cannot be let go
                bool on = QuestWindowState.Checked(n);
                var check = Kit.Button("track " + n.Id, new PhoneRect(w + M.Gap, y, button, M.Foot), Own(on ? "tracked" : "track"), () => Quests.PickCheck(row),
                    on ? PhoneLook.CellOn : PhoneLook.Cell, QuestWindowState.CanCheck(n) ? null : Own("always_tracked"));
                check.Key = on ? "tracked" : "track";      // a finger held on it means what it said then
                into.Add(check);
                return;
            }
        }
    }

    const string Dot = " \u00b7 ";

    /// <summary>The sign of a quest's state as it is now: the row is as old as the list.</summary>
    string SignOf(QuestLogNode n) => n.Progress && Notes?.Sign((int)n.Id) is { } sign ? sign : QuestWindowState.StateOf(n);

    /// <summary>What stands under a quest's name: its level, unless the name ends with it, and the goal it is at with its count.</summary>
    (string Text, string Count, bool Ready) NoteOf(QuestLogNode n)
    {
        if (Notes == null) return ("", "", false);
        int id = (int)n.Id;
        var (level, ready, next) = Notes.Of(id);
        string text = level > 0 && !Says(n.Label, level) ? PhoneMarkup.Text(Notes.LevelText(level)) : "";
        if (ready) return (Join(text, Own("ready")), "", true);
        if (next < 0) return (text, "", false);
        var g = Notes.Goal(id, next);
        text = Join(text, PhoneMarkup.Text(g.Text).Replace('\n', ' '));
        return (text, g.Counted ? Share(g.Count, g.Goal) : "", false);
    }
    /// <summary>Whether a name has the level in brackets at its end, as the client writes it.</summary>
    static bool Says(string name, int level) =>
        name.EndsWith(')') && name.LastIndexOf('(') is >= 0 and var at && name.AsSpan(at).IndexOf(level.ToString(System.Globalization.CultureInfo.InvariantCulture)) > 0;
    static string Join(string a, string b) => a.Length == 0 ? b : b.Length == 0 ? a : a + Dot + b;
    string Share(long count, long of) => ClientFormat.Format(Own("of"), count, of);

    static PhonePart Card(string name, PhoneRect box, Action tap, PhoneLook look) => new() { Name = name, Kind = PhoneKind.Field, Look = look, Box = box, Tap = tap };

    /// <summary>A picture in the middle of a column at a part's left; the column's width.</summary>
    int Picture(PhonePart p, string icon, int x, int height, int column)
    {
        double shape = icon == null ? 0 : Kit.Font.Shape(icon);
        if (shape <= 0) return column;
        int w = Math.Max(1, (int)Math.Round(height * shape));
        if (w > column) (height, w) = (Math.Max(1, height * column / w), column);
        p.Icons.Add(new PhoneIcon(icon, new PhoneRect(p.Box.X + x + (column - w) / 2, p.Box.Y + (p.Box.H - height) / 2, w, height)));
        return column;
    }

    /// <summary>A line of a part, smaller or cut when it is longer than its room; the width it takes.</summary>
    double Put(PhonePart p, string s, int size, uint color, int x, int middle, double room, PhoneAlign align = PhoneAlign.Left, bool cut = false)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        if (Kit.Width(s, size) > room)
        {
            int small = Math.Min(size, M.Small);
            if (!cut) while (size > small && Kit.Width(s, size) > room) size = Math.Max(small, size - Math.Max(1, size / 16));
            if (Kit.Width(s, size) > room) s = Kit.Cut(s, size, room);
        }
        p.Texts.Add(new PhoneText(s, size, color, p.Box.X + x, middle, align));
        return Kit.Width(s, size);
    }

    // ---- the shown quest

    readonly PhoneSheet empty = new() { Nothing = true };

    void BuildDetail()
    {
        var l = detail.List;
        l.Clear();
        l.Bar = default;
        if (Quests.Id == 0)
        {
            empty.Empty = Quests.Hint ? PhoneMarkup.Text(T(Quests.HintText)) : "";
            BuildSheet(detail, empty);
            return;
        }
        var content = ContentOf(detail);
        BuildHead(new PhoneRect(content.X, content.Y, content.W, M.Foot));
        int top = content.Y + M.Foot + M.Gap;
        detail.Parts.Add(Kit.Divider(content.X, top, content.W));
        top += M.S(3) + M.Gap;
        bool buttons = Quests.Actions.Count > 0;
        int bottom = buttons ? FootTop - M.Gap : content.Bottom + M.Gap + M.Foot;
        if (buttons)
        {
            // what brings the quest on stands first and is the yellow one; giving it up is last
            var cells = Quests.Actions.Select((a, i) => (Index: i, Action: a)).OrderBy(a => a.Action.Name == "giveup")
                .Select((a, i) => new PhoneKit.Cell(a.Action.Name, T(a.Action.Label), () => Quests.PickAction(a.Index),
                    Look: i == 0 && a.Action.Name != "giveup" ? PhoneLook.Yellow : PhoneLook.Grey, Hold: Tells(a.Action.Tooltip))).ToList();
            Kit.ButtonRow(detail.Parts, "quest foot", FootOf(detail), cells, M.Big);
        }
        l.View = new PhoneRect(content.X, top, content.W, bottom - top);
        BuildText(l);
        // a finger held on one of them means the quest it was put on
        string quest = Quests.Id.ToString(CultureInfo.InvariantCulture);
        foreach (var p in detail.Parts) p.Key = quest;
        foreach (var p in l.Parts) p.Key = quest;
    }

    void BuildHead(PhoneRect box)
    {
        int middle = box.Y + box.H / 2, picture = M.S(112), x = box.X + box.H + M.Gap, w = box.Right - M.Gap - x;
        var p = new PhonePart { Name = "state picture", Kind = PhoneKind.Picture, Box = new PhoneRect(box.X, box.Y, box.H, box.H) };
        var shown = Shown;
        string sign = SignOf(shown);
        bool ready = shown.Progress && sign != null && sign.StartsWith("satisfied", StringComparison.Ordinal);
        string icon = StatePicture(sign) ?? TabPictures[Quests.Tab];
        double shape = Kit.Font.Shape(icon);
        if (shape > 0)
        {
            int wide = (int)Math.Round(picture * shape);
            p.Box = new PhoneRect(box.X + (box.H - wide) / 2, middle - picture / 2, wide, picture);
            p.Icons.Add(new PhoneIcon(icon, p.Box));
            detail.Parts.Add(p);
        }
        string kind = Join(T(QuestWindowState.TabLabel(Quests.Tab)), Quests.Level);
        string state = Quests.Date.Length > 0 ? Quests.Date : ready ? Own("ready") : T(Quests.SubTabLabel(Quests.InProgress ? 1 : Quests.SubTab));
        if (LongTitle(w) is var (first, second, size))
        {
            // a long name has two of the three lines, kind and state share the last one
            string last = Join(kind, state);
            if (Kit.Width(last, M.S(36)) > w) last = Kit.Cut(kind, M.S(36), w, Dot + state);
            int third = box.H / 3;
            detail.Parts.Add(Kit.Text("head 0", first, size, PhoneKit.White, x, box.Y + third / 2));
            detail.Parts.Add(Kit.Text("head 1", second, size, PhoneKit.White, x, box.Y + third + third / 2));
            detail.Parts.Add(Kit.Line("head 2", new PhoneRun[] { new(last[..^state.Length], Soft), new(state, Good) }, M.S(36), x, box.Y + 2 * third, third));
            return;
        }
        (string Text, int Size, uint Color)[] lines = { (Quests.Title, M.Big, PhoneKit.White), (kind, M.S(36), Soft), (state, M.S(36), Good) };
        for (int i = 0; i < lines.Length; i++)
            detail.Parts.Add(Kit.Text("head " + i, lines[i].Text, lines[i].Size, lines[i].Color, x, box.Y + (int)Math.Round((i + 0.5) * box.H / 3), width: w));
    }

    /// <summary>The two lines of a name that is too long for one, as large as they can be; none when one line holds it.</summary>
    (string First, string Second, int Size)? LongTitle(int width)
    {
        string title = Quests.Title ?? "";
        if (Kit.Width(title, M.S(42)) <= width) return null;
        for (int size = M.S(42); ; size = Math.Max(M.Small, size - 2))
        {
            var lines = Kit.Wrap(new PhoneRun[] { new(title, PhoneKit.White) }, size, width);
            if (lines.Count > 2 && size > M.Small) continue;
            string first = string.Concat(lines[0].Select(t => t.Text)), second = lines.Count > 1 ? title[first.Length..].Trim() : "";
            if (second.Length == 0) return null;
            return (first, Kit.Width(second, size) > width ? Kit.Cut(second, size, width) : second, size);
        }
    }

    const string DoneLabel = "$s_quest_tab_complete";
    static readonly QuestLogNode None = new() { Icon = "", Progress = true };
    QuestLogNode lastShown = None;
    /// <summary>The row of the shown quest; the one it had when a filter or a shut chapter hides it.</summary>
    QuestLogNode Shown
    {
        get
        {
            if (Quests.RowOf((int)Quests.Id) is >= 0 and var row) lastShown = Quests.Row(row);
            return lastShown.Id == Quests.Id ? lastShown : None;
        }
    }

    /// <summary>What a held finger is told: the tooltip the mouse gets.</summary>
    Action Tells(string key) => string.IsNullOrEmpty(key) ? null : () => Say(PhoneMarkup.Text(T(key)));

    /// <summary>The story with its links as buttons, the goals, the rewards; all of it swipes when it is more than fits.</summary>
    void BuildText(PhoneList l)
    {
        int g = M.Gap, line = M.Text(58), head = M.S(62), size = M.Text(40), width = l.View.W, y = 0, n = 0;
        l.Row = 0;
        void Lines(string html, uint color, int x, int w)
        {
            foreach (var part in PhoneMarkup.Plain(html, color))
                foreach (var runs in Kit.Wrap(part.Runs, size, w))
                {
                    l.Parts.Add(Kit.Line("line " + n++, runs, size, x, y, line));
                    y += line;
                }
        }
        void Head(string key)
        {
            if (y > 0) { y += g; l.Parts.Add(Kit.Divider(0, y, width)); y += M.S(3) + g; }
            l.Parts.Add(Kit.Text("title " + key, T(key), M.S(42), Gold, g, y + head / 2, width: width - 2 * g));
            y += head;
        }
        Lines(Quests.Story, Soft, g, width - 2 * g);
        foreach (var (address, name) in Links(Quests.Story))
        {
            y += g;
            string to = address;
            l.Parts.Add(Kit.Button("link " + n++, new PhoneRect(0, y, width, M.Button), name, () => Quests.LinkAsked?.Invoke(to)));
            y += M.Button;
        }
        if (Quests.Goals.Count > 0)
        {
            Head("$s_quest_condition");
            for (int i = 0; i < Quests.Goals.Count; i++)
            {
                var goal = Quests.Goals[i];
                bool slot = goal.Binding.Length > 0;
                int from = y, x = slot ? M.Foot + 2 * g : 2 * g, end = width - g;
                string html = goal.Text;
                uint color = PhoneKit.White;
                if (Notes?.Goal((int)Quests.Id, i) is { Text.Length: > 0 } note)
                {
                    (html, color) = (note.Text, note.Done ? PhoneKit.OffInk : PhoneKit.White);
                    string at = note.Done ? T(DoneLabel) : note.Counted ? note.Count + "/" + note.Goal : "";
                    if (at.Length > 0)
                    {
                        var value = Kit.Text("count " + i, at, size, note.Done ? PhoneKit.Good : Count, end, y + line / 2, PhoneAlign.Right, width / 3);
                        l.Parts.Add(value);
                        end = value.Box.X - 2 * g;
                    }
                }
                Lines(html, color, x, end - x);
                if (!slot) { y = Math.Max(y, from + M.Text(62)); continue; }
                int tall = y - from;
                if (tall < M.Foot)
                {
                    int down = (M.Foot - tall) / 2;
                    for (int k = l.Parts.Count - 1; k >= 0 && l.Parts[k].Box.Y >= from; k--) Drop(l.Parts[k], down);
                }
                l.Parts.Add(Slot("goal " + i, i, goal.Binding, new PhoneRect(0, from, M.Foot, M.Foot)));
                y = from + Math.Max(tall, M.Foot) + g;
            }
        }
        if (!Quests.Rewards.Empty)
        {
            Head("$s_quest_reward");
            y = BuildAmounts(l, y - head, head, width);
            int cell = M.Foot, step = cell + g, columns = Math.Max(1, (width + g) / step), count = Quests.Rewards.Slots.Count;
            if (count > 0)
            {
                y += g;
                int rows = (count + columns - 1) / columns, tall = rows * step - g;
                // they stand at the bottom when there is room
                y = Math.Max(y, l.View.H - tall);
                for (int i = 0; i < count; i++)
                    l.Parts.Add(Slot("reward " + i, Quests.Goals.Count + i, Quests.Rewards.Slots[i], new PhoneRect(i % columns * step, y + i / columns * step, cell, cell), "rewards " + i / columns));
                y += tall;
            }
        }
        l.Content = y;
        l.Sized();
        if (y > l.View.H) l.Bar = new PhoneRect(detail.Box.Right - M.S(13), l.View.Y, M.S(6), l.View.H);
    }

    PhonePart Slot(string name, int slot, string binding, PhoneRect box, string row = null)
    {
        var p = Kit.SlotAt(name, slot, box, () => ShowItem(binding), row);
        p.Binding = binding;
        return p;
    }

    readonly PhoneSheet item = new();
    uint itemQuest;
    /// <summary>The details of an item go with the quest they were opened from.</summary>
    void LeaveItem() { if (PopupName == ItemPopup && Quests.Id != itemQuest) ClosePopup(); }
    /// <summary>A tap on a goal's or a reward's item: its details, over the list.</summary>
    void ShowItem(string binding)
    {
        if (ItemTooltip(binding) is not { Count: > 0 } tip) return;
        item.Clear();
        ItemSheet.Fill(item, tip, "", "");
        (item.Slot, item.Binding) = (0, binding);
        item.Main = new PhoneKit.Cell("item ok", T(OkLabel), ClosePopup, Look: PhoneLook.Yellow);
        itemQuest = Quests.Id;
        OpenPopup(ItemPopup, list.Box, () => { PopupPanel(list.Box.X, list.Box.Y, list.Box.W, list.Box.H); BuildSheet(Popup, item); });
    }
    const string OkLabel = "$s_worldmap_setting_ok", ItemPopup = "item";

    static void Drop(PhonePart p, int down)
    {
        p.Box = p.Box.Moved(0, down);
        for (int i = 0; i < p.Texts.Count; i++) p.Texts[i] = p.Texts[i] with { Y = p.Texts[i].Y + down };
        for (int i = 0; i < p.Icons.Count; i++) p.Icons[i] = p.Icons[i] with { Box = p.Icons[i].Box.Moved(0, down) };
    }

    /// <summary>An amount as it is written. The client's files have no picture for the guild's funds: they are named.</summary>
    string AmountText(RewardLine r) => r.Kind == RewardKind.GuildFund ? $"{T("$s_guild_info_fund_name")} {r.Text}" : PhoneMarkup.Text(r.Text);

    /// <summary>The money and experience of a reward: at the right of its title when all of it fits there, else in lines under it.
    /// The place under the last line.</summary>
    int BuildAmounts(PhoneList l, int y, int head, int width)
    {
        int g = M.Gap, size = M.S(42), icon = M.S(48), between = 3 * g;
        var rewards = Quests.Rewards.Lines;
        if (rewards.Count == 0) return y + head;
        int Wide(RewardLine r) => (int)Math.Ceiling(Kit.Width(AmountText(r), size)) + (Kit.Font.Shape(AmountPicture(r.Kind) ?? "") > 0 ? icon + g : 0);
        int sum = (rewards.Count - 1) * between, title = l.Parts[^1].Box.Right;
        foreach (var r in rewards) sum += Wide(r);
        int x = width - g - sum, row = y + head / 2;
        bool under = x < title + between;
        if (under) (x, row) = (2 * g, y + head + M.S(58) / 2);
        for (int i = 0; i < rewards.Count; i++)
        {
            int w = Wide(rewards[i]);
            if (under && x > 2 * g && x + w > width - g) (x, row) = (2 * g, row + M.S(58));
            int at = x;
            string name = AmountPicture(rewards[i].Kind) ?? "";
            if (Kit.Font.Shape(name) is > 0 and var shape)
            {
                int wide = (int)Math.Round(icon * Math.Min(shape, 1)), tall = (int)Math.Round(wide / shape);
                var p = new PhonePart { Name = "amount picture " + i, Kind = PhoneKind.Picture, Box = new PhoneRect(at + (icon - wide) / 2, row - tall / 2, wide, tall) };
                p.Icons.Add(new PhoneIcon(name, p.Box));
                l.Parts.Add(p);
                at += icon + g;
            }
            l.Parts.Add(Kit.Text("amount " + i, AmountText(rewards[i]), size, rewards[i].Kind == RewardKind.Meso ? Money : PhoneKit.White, at, row, width: Math.Min(w, width - g - at)));
            x += w + between;
        }
        return under ? row + M.S(58) / 2 : y + head;
    }

    /// <summary>The links of a text, each once, with the words they stand on.</summary>
    public static List<(string Address, string Name)> Links(string html)
    {
        var found = new List<(string Address, string Name)>();
        if (html.Length == 0) return found;
        var (text, formats) = Ms2.Avm2.Flash.HtmlText.Parse(html, literalNewLines: true, perChar: true);
        for (int i = 0; i < text.Length;)
        {
            string url = formats[i].Url;
            int from = i;
            while (i < text.Length && formats[i].Url == url) i++;
            if (!string.IsNullOrEmpty(url) && !found.Exists(l => l.Address == url) && text[from..i].Trim() is { Length: > 0 } name) found.Add((url, name));
        }
        return found;
    }

    // ---- the indicator options

    /// <summary>The three options as boxes in a menu that stays open until they are saved; a tap beside it closes
    /// it, and they stay as they are in the window, unsaved.</summary>
    void ShowOptions()
    {
        if (!Quests.SettingsOpen) { if (PopupName == Options) ClosePopup(); return; }
        var cells = new List<PhoneKit.Cell>();
        for (int i = 0; i < QuestWindowState.Settings; i++)
        {
            int box = i;
            cells.Add(new("option " + i, PhoneMarkup.Text(T(QuestWindowState.SettingLabel(i))), () => Quests.PickSetting(box), Icon: Box(Quests.Setting(i)), Lined: true,
                Hold: Tells(QuestWindowState.SettingTooltip(i))));
        }
        if (Quests.Guide) cells.Add(new("guide", T("$s_common_web_guide"), () => { Quests.GuideAsked?.Invoke(); ShowOptions(); }));
        cells.Add(new("save options", T(OkLabel), Quests.SaveSettings, Look: PhoneLook.Yellow));
        ShowMenu(Options, list, cells, list.Box.W / 2);
    }
    const string Options = "options";

    // ---- the search

    /// <summary>The size of the typed text.</summary>
    public int SearchTextSize => M.S(42);
    /// <summary>The search field stands over the list, in place of the bar's buttons.</summary>
    public bool SearchOpen => !SearchEdges.Empty;

    /// <summary>Opens the field or shuts it. Only its cross, Enter in an empty field and the back gesture shut it: under a finger that taps
    /// elsewhere the bar stays as it is.</summary>
    public void OpenSearch(bool on)
    {
        if (on == SearchOpen) return;
        SearchEdges = on ? list.Box : default;
        Mark(Bar);
    }

    /// <summary>The search as it stands, for the same window laid out again: its text, whether the field is open, and whether somebody types.</summary>
    public (string Text, bool Open, bool Typing) Search
    {
        get => (Quests.SearchText, SearchOpen, Quests.SearchFocused);
        set
        {
            OpenSearch(value.Open);
            if (value.Text.Length > 0) Quests.SetSearch(value.Text);
            if (value.Typing) Quests.SearchFocus?.Invoke(true);
        }
    }

    void SearchMoved()
    {
        if (Quests.SearchText.Length > 0 || Quests.SearchFocused) OpenSearch(true);
        ShowSearch(Quests.SearchText, Quests.SearchFocused);
    }

    protected override void SearchTapped()
    {
        OpenSearch(true);
        Quests.SearchFocus?.Invoke(true);
    }

    protected override void SearchCleared()
    {
        Quests.ClearSearch();
        if (Quests.SearchFocused) Quests.SearchFocus?.Invoke(false);
        OpenSearch(false);
    }

    /// <summary>The way back: an empty field, then the bar as it was.</summary>
    protected override bool LeaveSearch()
    {
        if (!SearchOpen) return false;
        if (Quests.SearchText.Length > 0) Quests.ClearSearch(); else SearchCleared();
        return true;
    }

    // ---- the title bar

    protected override void BuildOwn(PhoneRect box)
    {
        if (SearchOpen) return;
        var find = new PhoneRect(box.Right - M.Button, box.Y, M.Button, box.H);
        Bar.Parts.Add(Kit.Button("open search", find, null, SearchTapped, icon: "search", iconHeight: M.S(56), row: "title bar"));
        box = box with { W = box.W - find.W - M.Gap };
        int half = (box.W - M.Gap) / 2, middle = box.Y + box.H / 2, size = M.S(40), most = MostTracked();
        var field = new PhonePart { Name = "tracked", Kind = PhoneKind.Field, Look = PhoneLook.Field, Box = box with { W = box.W - M.Gap - half }, Row = "title bar" };     // the odd pixel is here, not in the gap
        Bar.Parts.Add(field);
        if (Notes != null && most > 0)
        {
            // the words and the number stand in the middle as one group
            string words = Own("tracked_quests"), number = Share(Notes.Tracked(), most);
            double room = field.Box.W - 4 * M.Gap, share = Kit.Width(number, M.Big);
            var (lines, s) = Kit.Fit(words, size, room - share - 2 * M.Gap, box.H, 1);
            double wide = Kit.Width(lines[0], s), x = field.Box.X + (field.Box.W - wide - 2 * M.Gap - share) / 2;
            field.Texts.Add(new PhoneText(lines[0], s, Gold, (int)Math.Round(x), middle));
            field.Texts.Add(new PhoneText(number, M.Big, PhoneKit.White, (int)Math.Round(x + wide + 2 * M.Gap), middle));
        }
        Bar.Parts.Add(Kit.Button("options", new PhoneRect(box.Right - half, box.Y, half, box.H), T("$s_quest_setting"), Quests.ToggleSettings, size: M.Big, row: "title bar"));
    }
}
