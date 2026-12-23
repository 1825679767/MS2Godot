using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>
/// The quest tracker drawn by the engine (ours): <see cref="QuestFrames"/> says what it shows, a canvas draws it. Places and times are
/// measured on the running movie, frame by frame. On top stand the mission panel and the traced quest, below them the page bar, below
/// that the page's quests. A quest that comes slides in, one that goes takes 20 frames, and those whose place changes glide there.
/// </summary>
public sealed class NativeQuestGuide : NativeDockPart
{
    public const double Width = 294, BarHeight = 32, HeadHeight = 28, LabelGap = 3;
    /// <summary>The frames of a row's clip: it comes in, then goes.</summary>
    public const int ShownFrame = 11, HideFrame = 12, HideEnd = 31;
    /// <summary>The first line of a row below its top, the x of its lines, without and with the navigator's column.</summary>
    public const double LineTop = 38.3, LineX = 24, NavigatedLineX = 83;
    const double FrameMs = 1000.0 / 60, GlideMs = 300;
    const double RowGap = 5, ButtonGap = 5, ButtonStep = 125, ButtonMiddle = 147, GoalWidth = 270, BarGap = 5, ListGap = 34;
    const double MissionHead = 37, MissionTitleHeight = 24, MissionFoot = 12, PeriodHeight = 22;
    /// <summary>What stays on the screen while it is moved: this much, and the rows of the list with this gap.</summary>
    const double KeptRoom = 19, KeptGap = 3;

    static readonly RectD CloseBox = new(269, 4, 22, 23), TraceBox = new(0.3, 93, 122, 28), ButtonBox = new(0, 0, 120, 31),
        FoldBox = new(267, 6, 22, 23);

    [Flags]
    public enum Marks { None = 0, Rows = 1, Bar = 2, Mission = 4, All = 7 }

    [Flags]
    public enum RowMarks { None = 0, Body = 1, Place = 2, Arrow = 4, Looks = 8, All = 15 }

    /// <summary>A quest's row. It stays a moment after the quest has left the list.</summary>
    public sealed class Row
    {
        public QuestFrameItem Quest { get; internal init; }
        /// <summary>It stands above the page bar, traced; its <see cref="Y"/> is the part's then, else the list's.</summary>
        public bool Traced { get; internal set; }
        public double Y { get; internal set; }
        /// <summary>The frame of the row's clip, 1 to <see cref="HideEnd"/>.</summary>
        public int Frame { get; internal set; } = ShownFrame;
        public bool Leaving { get; internal set; }
        public RowMarks Marked { get; internal set; } = RowMarks.All;

        /// <summary>The height of its frame, and the tops of what it holds below its own top.</summary>
        public double Height { get; internal set; }
        public double[] GoalY { get; internal set; } = Array.Empty<double>();
        public double PeriodY { get; internal set; }
        /// <summary>The lines each goal takes, for the lines through a goal that is met.</summary>
        public int[] GoalLines { get; internal set; } = Array.Empty<int>();
        public double BodyX => Quest.Navigated ? NavigatedLineX : LineX;

        public Button Close { get; internal init; }
        public Button Trace { get; internal init; }
        public Button[] Goto { get; internal set; } = Array.Empty<Button>();

        internal double From, To, Gone = GlideMs;
        internal bool Rests => !Leaving && Frame == ShownFrame && Gone >= GlideMs;

        public RowMarks TakeMarks() { var m = Marked; Marked = RowMarks.None; return m; }
    }

    /// <summary>A button of a row: a go-to button has a name, its place is below the row's top.</summary>
    public sealed class Button
    {
        public Row Of { get; internal set; }
        public string Name { get; internal init; }
        public RectD Place { get; internal init; }
    }

    /// <summary>A line of the unfolded mission panel: a goal, or the title over a dungeon's goal and over its missions
    /// (<see cref="Title"/>, a key of the client's texts); <see cref="Lines"/> is how often its text breaks.</summary>
    public readonly record struct MissionLine(string Title, QuestGoal Goal, double Y, int Lines);

    /// <summary>A button of the page bar.</summary>
    public sealed record PageButton(string Name, double X, Func<QuestFrames, int> To)
    {
        public RectD Place => new(X, -2, 36, 36);
    }

    readonly QuestGuideController guide;
    readonly List<Row> rows = new();
    readonly object bar = new(), mission = new();
    readonly AsTextField ruler;
    Row traced;
    double left, laidOut;
    bool shifted;

    public QuestFrames Shows { get; }
    /// <summary>The rows of the page, from the top; one that goes is among them until it is gone.</summary>
    public IReadOnlyList<Row> Rows => rows;
    public Row Traced => traced;
    public Marks Marked { get; private set; } = Marks.All;
    public IReadOnlyList<PageButton> PageButtons { get; } = new PageButton[]
    {
        new("first", -2, _ => 0), new("prev", 30, f => f.Page - 1), new("next", 228, f => f.Page + 1), new("last", 260, f => f.Pages - 1),
    };
    /// <summary>The button that folds the mission panel.</summary>
    public object Fold { get; } = new();

    /// <summary>The height of the mission panel, 0 without one; the tops of the page bar and of the list.</summary>
    public double MissionHeight { get; private set; }
    public double BarY { get; private set; }
    public double ListY { get; private set; }

    protected override int TooltipId => -6;
    protected override double KeptHeight
    {
        get
        {
            double room = KeptRoom;
            foreach (var r in rows) if (!r.Leaving) room += r.Height + KeptGap;
            return room;
        }
    }
    protected override double SideX => Host.Player.Stage.stageWidth - 296;

    /// <summary>The tracker without its movie: an empty clip where the movie has its own.</summary>
    public static NativePartHost NewHost(QuestGuideController guide)
    {
        var host = new NativePartHost(guide, 1920, 1080);
        host.SetArea(new RectD(0, 0, Width + 4, BarHeight));
        return host;
    }

    public NativeQuestGuide(UiHost host, QuestGuideController guide, QuestFrames shows) : base(host)
    {
        (this.guide, Shows) = (guide, shows);
        ruler = (AsTextField)host.RT.GetClass("flash.text.TextField").Construct();
        ruler.multiline = ruler.wordWrap = true;
        ruler.Box = new RectD(0, 0, 100, 24);
        var format = (AsTextFormat)host.RT.GetClass("flash.text.TextFormat").Construct();
        (format.font, format.size, format.leading) = ("$Font_SD_Neo_1", Rt.Num(16), Rt.Num(2));
        ruler.Format = format;
        shows.Rebuilt += Rebuild;
        shows.Added += Join;
        shows.Removed += Leave;
        shows.Updated += Update;
        shows.TracedChanged += Retrace;
        shows.MissionChanged += MissionChanged;
        shows.PageChanged += Turn;
        shows.Navigated += Navigate;
        Rebuild();
    }

    public override void Remove()
    {
        Shows.Rebuilt -= Rebuild;
        Shows.Added -= Join;
        Shows.Removed -= Leave;
        Shows.Updated -= Update;
        Shows.TracedChanged -= Retrace;
        Shows.MissionChanged -= MissionChanged;
        Shows.PageChanged -= Turn;
        Shows.Navigated -= Navigate;
        base.Remove();
    }

    void Mark(Marks what) { Marked |= what; Mark(); }

    void Mark(Row row, RowMarks what) { row.Marked |= what; Mark(Marks.Rows); }

    public Marks TakeMarks() { var m = Marked; Marked = Marks.None; return m; }

    public override void MarkAll()
    {
        foreach (var r in rows) r.Marked = RowMarks.All;
        if (traced != null) traced.Marked = RowMarks.All;
        Mark(Marks.All);
    }

    // ---- what the tracker does

    void Rebuild()
    {
        foreach (var r in rows) Forget(r, all: true);
        if (traced != null) Forget(traced, all: true);
        rows.Clear();
        traced = null;
        if (Shows.Traced is { } q) traced = NewRow(q, top: true);
        Arrange(null, glide: false);
        Mark(Marks.All);
    }

    void Join(QuestFrameItem q) => Arrange(q, glide: true);

    void Leave(QuestFrameItem q)
    {
        if (rows.Find(r => r.Quest == q && !r.Leaving) is not { } row) { Arrange(null, glide: false); return; }   // on another page
        (row.Leaving, row.Frame) = (true, HideFrame);
        Forget(row, all: true);
        Mark(row, RowMarks.Place);
        Mark(Marks.Bar);
        HitsChanged();
    }

    void Update(QuestFrameItem q)
    {
        if (RowOf(q) is not { } row) return;
        Measure(row);
        Mark(row, RowMarks.All);
        Arrange(null, glide: true);
    }

    void Retrace()
    {
        var old = traced;
        if (Shows.Traced == traced?.Quest) return;
        if (old != null) Forget(old, all: true);
        traced = null;
        if (Shows.Traced is { } q)
        {
            if (rows.Find(r => r.Quest == q) is { } was) { Forget(was, all: true); rows.Remove(was); }
            traced = NewRow(q, top: true);
        }
        Arrange(old?.Quest, glide: true);
        Mark(Marks.All);
    }

    void MissionChanged()
    {
        Arrange(null, glide: false);
        Mark(Marks.Mission);
    }

    void Turn() => Arrange(null, glide: false);

    void Navigate(QuestFrameItem q) { if (RowOf(q) is { } row) Mark(row, RowMarks.Arrow); }

    /// <summary>A new field: the page bar and the list are back where they start (<see cref="QuestGuideController.FieldEntered"/>).</summary>
    public void PutBack() => shifted = false;

    public Row RowOf(QuestFrameItem q)
    {
        if (traced?.Quest == q) return traced;
        foreach (var r in rows) if (r.Quest == q && !r.Leaving) return r;
        return null;
    }

    /// <summary>What a quest's row takes in the list, with the gap below it.</summary>
    public double RoomOf(QuestFrameItem q)
    {
        if (RowOf(q) is { } row) return row.Height + RowGap;
        if (!rooms.TryGetValue(q, out double room)) rooms.Add(q, room = NewRow(q, top: false).Height + RowGap);
        return room;
    }
    readonly Dictionary<QuestFrameItem, double> rooms = new();

    // ---- places

    /// <summary>The lines a text takes in a label of this width.</summary>
    int Lines(string html, double width, out double height)
    {
        ruler.width = width;
        ruler.htmlText = html ?? "";
        height = ruler.textHeight + 5;
        return ruler.numLines;
    }

    Row NewRow(QuestFrameItem q, bool top)
    {
        var row = new Row { Quest = q, Traced = top, Close = new Button { Place = CloseBox }, Trace = new Button { Place = TraceBox } };
        row.Close.Of = row.Trace.Of = row;
        Measure(row);
        return row;
    }

    void Measure(Row row)
    {
        var q = row.Quest;
        rooms.Remove(q);
        double y = LineTop;
        Lines(q.Title, q.Navigated ? 180 : 240, out double high);
        y += high + LabelGap;
        (row.GoalY, row.GoalLines) = (new double[q.Goals.Count], new int[q.Goals.Count]);
        for (int i = 0; i < q.Goals.Count; i++)
        {
            row.GoalY[i] = y;
            row.GoalLines[i] = Lines(q.Goals[i].Text, q.Navigated ? 210 : GoalWidth, out high);
            y += high + LabelGap;
        }
        row.PeriodY = y;
        if (q.Period != null) y += PeriodHeight + LabelGap;
        double bottom = y - LabelGap;
        foreach (var b in row.Goto) Forget(b);
        row.Goto = new Button[q.Buttons.Count];
        double x = ButtonMiddle - ((q.Buttons.Count - 1) * ButtonStep + ButtonBox.W) / 2;
        for (int i = 0; i < row.Goto.Length; i++)
            row.Goto[i] = new Button { Of = row, Name = q.Buttons[i], Place = ButtonBox with { X = x + i * ButtonStep, Y = bottom + ButtonGap } };
        if (row.Goto.Length > 0) bottom += ButtonGap + ButtonBox.H;
        double back = bottom - LineTop + 40;
        row.Height = (q.Navigated ? Math.Max(120, back) : back) + 2;
    }

    /// <summary>The page's quests take their places. <paramref name="come"/> slides in; the others glide when
    /// <paramref name="glide"/>. A row that goes keeps its place, and with it the room of one quest.</summary>
    void Arrange(QuestFrameItem come, bool glide)
    {
        var m = Shows.Mission;
        MissionHeight = m == null ? 0 : m.Folded ? MissionHead : LayOut(m) + MissionFoot;
        if (traced != null) traced.Y = MissionHeight;
        double top = MissionHeight + (traced?.Height ?? 0);
        shifted |= top > 0;
        BarY = shifted ? top + BarGap : 0;
        ListY = BarY + ListGap;

        var old = rows.ToArray();
        int going = old.Count(r => r.Leaving);
        rows.Clear();
        if (!Shows.ListFolded)
            foreach (var q in Shows.OnPage.Take(Math.Max(0, Shows.PageSize - going)))
                rows.Add(Array.Find(old, r => r.Quest == q && !r.Leaving) ?? (NewRow(q, top: false) is var made && q == come ? Coming(made) : made));
        for (int i = 0; i < old.Length; i++)
        {
            if (old[i].Leaving) { if (!Shows.ListFolded) rows.Insert(Math.Min(i, rows.Count), old[i]); }
            else if (!rows.Contains(old[i])) Forget(old[i], all: true);
        }
        double y = 0;
        foreach (var r in rows)
        {
            bool stood = Array.IndexOf(old, r) >= 0;
            if (!stood || !glide) (r.Y, r.To, r.Gone) = (y, y, GlideMs);
            else if (r.To != y) (r.From, r.To, r.Gone) = (r.Y, y, 0);
            r.Marked |= RowMarks.Place;
            y += r.Height + RowGap;
        }
        laidOut = ListY + y;
        if (traced != null) traced.Marked |= RowMarks.Place;
        Mark(Marks.Rows | Marks.Bar);
        HitsChanged();
    }

    static Row Coming(Row r) { r.Frame = 1; return r; }

    /// <summary>The lines of the unfolded mission panel, from the top.</summary>
    public IReadOnlyList<MissionLine> MissionLines => missionLines;
    readonly List<MissionLine> missionLines = new();

    /// <summary>Puts the mission's lines below each other; the lower end of the last.</summary>
    double LayOut(QuestMission m)
    {
        double y = MissionHead;
        missionLines.Clear();
        if (m.Dungeon && m.Goal != null) { Title("s_questguide_dungeon_goal"); Goal(new QuestGoal(m.Goal, false)); }
        if (m.Dungeon) Title("s_questguide_mission_dungeon");
        foreach (var g in m.Goals) Goal(g);
        return y;

        void Title(string key) { missionLines.Add(new(key, default, y, 1)); y += MissionTitleHeight; }
        void Goal(QuestGoal g)
        {
            int lines = Lines(g.Text, GoalWidth, out double high);
            missionLines.Add(new(null, g, y, lines));
            y += high;
        }
    }

    /// <summary>The lower end of what stands there.</summary>
    public double Bottom => laidOut;

    // ---- time

    public bool Moving
    {
        get { foreach (var r in rows) if (!r.Rests) return true; return false; }
    }

    /// <summary>Time passes: the rows that move go on.</summary>
    public void Step(double ms)
    {
        if (!Moving) { left = 0; return; }
        foreach (var r in rows)
        {
            if (r.Gone >= GlideMs) continue;
            r.Gone = Math.Min(GlideMs, r.Gone + ms);
            double rest = 1 - r.Gone / GlideMs;
            r.Y = r.To + (r.From - r.To) * rest * rest * rest * rest * rest;
            Mark(r, RowMarks.Place);
        }
        left += ms;
        int frames = (int)(left / FrameMs + 1e-6);
        if (frames <= 0) return;
        left = Math.Max(0, left - frames * FrameMs);
        for (frames = Math.Min(frames, HideEnd); frames > 0; frames--) NextFrame();
        if (!Moving) HitsChanged();   // the mouse finds the rows where they rest
    }

    void NextFrame()
    {
        bool gone = false;
        foreach (var r in rows)
        {
            if (!r.Leaving && r.Frame == ShownFrame) continue;
            r.Frame++;
            gone |= r.Leaving && r.Frame > HideEnd;
            Mark(r, RowMarks.Place);
        }
        if (!gone) return;
        rows.RemoveAll(static r => r.Leaving && r.Frame > HideEnd);
        Arrange(null, glide: true);
    }

    // ---- the mouse

    /// <summary>The top of a row in the part's own space.</summary>
    public double TopOf(Row r) => r.Traced ? r.Y : ListY + r.Y;

    /// <summary>The first and the previous page, or the next and the last, are there to go to.</summary>
    public bool Enabled(PageButton b) => b.To(Shows) is var to && to >= 0 && to < Shows.Pages && to != Shows.Page;

    protected override void AddHits(AsGraphics g)
    {
        if (MissionHeight > 0) Add(g, PlaceOf(mission));
        if (traced != null) AddRow(g, traced);
        if (!Shows.ListFolded) Add(g, PlaceOf(bar));
        foreach (var r in rows) if (!r.Leaving) AddRow(g, r);
    }

    void AddRow(AsGraphics g, Row r)
    {
        Add(g, PlaceOf(r));
        // three buttons are wider than the row; what two boxes both cover would be a hole
        foreach (var b in r.Goto)
        {
            var (at, row) = (PlaceOf(b), PlaceOf(r));
            if (at.X < row.X) Add(g, at with { W = Math.Min(at.W, row.X - at.X) });
            if (at.X + at.W > row.X + row.W && Math.Max(at.X, row.X + row.W) is var from) Add(g, at with { X = from, W = at.X + at.W - from });
        }
    }

    static void Add(AsGraphics g, RectD r) => g.drawRect(r.X, r.Y, r.W, r.H);

    static bool In(RectD r, double x, double y) => x >= r.X && x < r.X + r.W && y >= r.Y && y < r.Y + r.H;

    public override object At(double x, double y)
    {
        if (MissionHeight > 0 && In(PlaceOf(mission), x, y)) return In(PlaceOf(Fold), x, y) ? Fold : mission;
        if (traced != null && InRow(traced, x, y) is { } top) return top;
        if (!Shows.ListFolded && In(PlaceOf(bar), x, y))
        {
            foreach (var b in PageButtons) if (In(PlaceOf(b), x, y)) return b;
            return bar;
        }
        foreach (var r in rows) if (!r.Leaving && InRow(r, x, y) is { } hit) return hit;
        return null;
    }

    object InRow(Row r, double x, double y)
    {
        foreach (var b in r.Goto) if (In(PlaceOf(b), x, y)) return b;
        if (!In(PlaceOf(r), x, y)) return null;
        if (In(PlaceOf(r.Close), x, y)) return r.Close;
        return r.Quest.Navigated && In(PlaceOf(r.Trace), x, y) ? r.Trace : r;
    }

    public override RectD PlaceOf(object hit) => hit switch
    {
        Row r => new RectD(-1, TopOf(r), Width + 2, r.Height),
        Button b => b.Place with { Y = TopOf(b.Of) + b.Place.Y },
        PageButton p => p.Place with { Y = BarY + p.Place.Y },
        _ when ReferenceEquals(hit, Fold) => FoldBox,
        _ when ReferenceEquals(hit, mission) => new RectD(-2, 0, 298, MissionHeight),
        _ => new RectD(0, BarY, Width, BarHeight),
    };

    /// <summary>The row of what the mouse is over or holds.</summary>
    static Row RowUnder(object hit) => hit as Row ?? (hit as Button)?.Of;

    /// <summary>The mouse is over the row or one of its buttons: its close button shows.</summary>
    public bool Hovered(Row r) => RowUnder(Hover) == r;

    /// <summary>How the row's frame looks: 0 up, 1 under the mouse, 2 held down.</summary>
    public int FrameLook(Row r) => !Hovered(r) ? 0 : ReferenceEquals(Held, r) || Held is Button { Name: not null } b && b.Of == r ? 2 : 1;

    /// <summary>The page bar, the close and the trace button do not move the tracker.</summary>
    protected override bool Drags(object hit) => hit is not PageButton && !ReferenceEquals(hit, bar) && (hit is not Button b || b.Name != null);

    protected override bool DragFirst(object hit) => true;

    protected override void LooksChanged(object hit)
    {
        if (RowUnder(hit) is { } row) Mark(row, RowMarks.Looks);
        else if (hit is PageButton) Mark(Marks.Bar);
        else if (ReferenceEquals(hit, Fold)) Mark(Marks.Mission);
    }

    void Forget(Row r, bool all)
    {
        Forget(r);
        if (!all) return;
        Forget(r.Close);
        Forget(r.Trace);
        foreach (var b in r.Goto) Forget(b);
    }

    public override void Press(object hit)
    {
        switch (hit)
        {
            case Row r: Tell("onLinkQuestDialog", r.Quest.Id); return;
            case Button { Name: { } name } b: if (CallOf(name) is { } call) Tell(call, b.Of.Quest.Id); return;
            case Button b when b == b.Of.Close: Tell("onClose", b.Of.Quest.Id); return;
            case Button b: Tell("onTrace", b.Of.Quest.Id, !b.Of.Traced); return;
            case PageButton p: if (Enabled(p)) Shows.Turn(p.To(Shows)); return;
        }
        if (ReferenceEquals(hit, Fold))
        {
            Shows.FoldMission(!Shows.Mission.Folded);
            Tell("onFieldMissionToggle", Shows.Mission.Folded);
        }
        else if (ReferenceEquals(hit, mission)) Tell("onLinkFieldMission");
    }

    /// <summary>What a go-to button tells the client.</summary>
    static string CallOf(string button) => button switch
    {
        "gotoNpc" => "onMoveField",
        "gotoDungeon" => "onMoveDungeon",
        "gotoReEntry" => "onMoveReEntry",
        "gotoDispatch" => "onClickDispatch",
        "partyFind" => "onClickPartyFind",
        "partyFindCancel" => "onClickPartyFindCancel",
        _ => null,
    };

    public override AsTooltip TooltipOf(object hit) => null;
}
