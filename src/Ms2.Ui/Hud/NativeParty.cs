using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>
/// The party's frames drawn by the engine (ours): <see cref="PartyFrames"/> says what they show, a canvas draws them. Places and
/// times are measured on the running movie, frame by frame. A member that joins slides in, one that leaves goes in eight frames and
/// those below it then take their new places; the movie's own frames say how a row moves (<see cref="Row.Frame"/>). HP only cuts a
/// bar that is drawn already.
/// </summary>
public sealed partial class NativeParty : NativeDockPart
{
    public const double RowStep = 38, RowWidth = 256, NameX = 34, ButtonWidth = 212, ButtonHeight = 34, AnswerWidth = 148, AnswerHeight = 38;
    /// <summary>The frames of the row's clip: it comes in, comes up after another has left, goes.</summary>
    public const int ShownFrame = 14, UpFrame = 15, UpEnd = 29, HideFrame = 30, HideEnd = 37;
    const double FrameMs = 1000.0 / 60;
    /// <summary>What stands below the rows, by its own top: the buttons, the dungeon's name and the vote.</summary>
    const double BelowGap = 2, ButtonStep = 36, NameHigh = 33;
    /// <summary>What the original keeps on the screen while it is moved, however many members there are.</summary>
    const double KeptRoom = 366;

    static readonly RectD Body = new(34, 0, 212, 35), CameraBox = new(249, 5, 30, 28), ButtonBox = new(35, 0, ButtonWidth, ButtonHeight),
        VoteBox = new(0, 0, 330, 170), YesBox = new(17, 124, AnswerWidth, AnswerHeight), NoBox = new(165, 124, AnswerWidth, AnswerHeight);

    /// <summary>What has to be drawn again of the part as a whole; the rows keep their own.</summary>
    [Flags]
    public enum Marks { None = 0, Rows = 1, Below = 2, All = 3 }

    [Flags]
    public enum RowMarks { None = 0, Hp = 1, Body = 2, Place = 4, Camera = 8, All = 15 }

    /// <summary>A member's row. It stays a moment after the member has left.</summary>
    public sealed class Row
    {
        public PartyFrameMember Member { get; internal init; }
        public double X { get; internal set; }
        public double Y { get; internal set; }
        /// <summary>The frame of the row's clip, 1 to <see cref="HideEnd"/>.</summary>
        public int Frame { get; internal set; }
        public bool Leaving { get; internal set; }
        public RowMarks Marked { get; internal set; } = RowMarks.All;
        /// <summary>What the mouse finds on the camera.</summary>
        public object Camera { get; } = new();
        /// <summary>The bar was drawn with the name of a member who is low on health.</summary>
        internal bool Low;
        internal bool Rests => !Leaving && Frame is ShownFrame or UpEnd;

        public RowMarks TakeMarks() { var m = Marked; Marked = RowMarks.None; return m; }
    }

    /// <summary>A button below the rows, or one of the vote's.</summary>
    public sealed record Button(PartyButtons Which, bool? Answer = null)
    {
        public double X { get; internal set; }
        public double Y { get; internal set; }
        public double Wide { get; internal set; }
        public bool Shown { get; internal set; }
    }

    readonly PartyController party;
    readonly List<Row> rows = new();
    readonly object bar = new(), vote = new();
    double left;

    public PartyFrames Shows { get; }
    public IReadOnlyList<Row> Rows => rows;
    public Marks Marked { get; private set; } = Marks.All;

    /// <summary>In the order they stand in.</summary>
    public IReadOnlyList<Button> Buttons { get; } = new Button[]
    {
        new(PartyButtons.Recall), new(PartyButtons.EnterDungeon), new(PartyButtons.CreateClub), new(PartyButtons.GiveUpDungeon),
    };
    public Button Yes { get; } = new(PartyButtons.None, true);
    public Button No { get; } = new(PartyButtons.None, false);
    /// <summary>The tops of the dungeon's name and of the vote.</summary>
    public double NameY { get; private set; }
    public double VoteY { get; private set; }

    protected override int TooltipId => -5;
    protected override double SideX => 0;
    protected override double KeptHeight => KeptRoom;

    /// <summary>The party's frames without their movie: an empty clip where the movie has its own.</summary>
    public static NativePartHost NewHost(PartyController party)
    {
        var host = new NativePartHost(party, 1920, 1080);
        host.SetArea(new RectD(0, 0, RowWidth, RowStep));
        (host.Entity.x, host.Entity.y) = (4, 70);
        return host;
    }

    public NativeParty(UiHost host, PartyController party, PartyFrames shows) : base(host)
    {
        (this.party, Shows) = (party, shows);
        foreach (var m in shows.Members) rows.Add(NewRow(m, ShownFrame));
        shows.Added += Join;
        shows.Removed += Leave;
        shows.Updated += Update;
        shows.BelowChanged += Below;
        Below();
    }

    public override void Remove()
    {
        Shows.Added -= Join;
        Shows.Removed -= Leave;
        Shows.Updated -= Update;
        Shows.BelowChanged -= Below;
        if (compact != null) compact.Changed -= Arrange;
        base.Remove();
    }

    void Mark(Marks what) { Marked |= what; Mark(); }

    void Mark(Row row, RowMarks what) { row.Marked |= what; Mark(Marks.Rows); }

    public Marks TakeMarks() { var m = Marked; Marked = Marks.None; return m; }

    public override void MarkAll()
    {
        foreach (var r in rows) r.Marked = RowMarks.All;
        Mark(Marks.All);
    }

    Row NewRow(PartyFrameMember m, int frame) => new() { Member = m, Y = rows.Count * RowStep, Frame = frame, Low = m.HpShare < LowHp };

    // ---- what the party does

    void Join(PartyFrameMember m)
    {
        rows.Add(NewRow(m, 1));
        if (compact != null) { Arrange(); return; }
        Mark(Marks.Rows);
        Below();
    }

    void Leave(PartyFrameMember m)
    {
        if (RowOf(m.Id) is not { } row) return;
        (row.Leaving, row.Frame) = (true, HideFrame);
        Forget(row);
        Forget(row.Camera);
        Mark(row, RowMarks.Place);
        HitsChanged();
    }

    void Update(PartyFrameMember m, PartyFrames.Marks what)
    {
        if (RowOf(m.Id) is not { } row) return;
        bool body = (what & PartyFrames.Marks.Body) != 0;
        bool low = m.HpShare < LowHp;
        Mark(row, body || Bars && low != row.Low ? RowMarks.All : RowMarks.Hp);
        row.Low = low;
        if (body) HitsChanged();
    }

    void Below()
    {
        double y = compact != null ? CompactBelow() : rows.Count * RowStep + BelowGap;
        if (compact == null)
            foreach (var b in Buttons)
            {
                bool on = (Shows.Buttons & b.Which) != 0;
                if (!on && b.Shown) Forget(b);
                (b.Shown, b.Y) = (on, y);
                if (on) y += ButtonStep;
            }
        NameY = y;
        if (Shows.DungeonName != null && BelowShown) y += NameHigh;
        VoteY = y;
        if (!Shows.VoteShown) Forget(vote);
        foreach (var b in new[] { Yes, No })
        {
            bool on = Shows.VoteShown && !Shows.Voted;
            if (!on && b.Shown) Forget(b);
            (b.Shown, b.Y) = (on, y);
        }
        Mark(Marks.Below);
        HitsChanged();
    }

    /// <summary>The row of a member that is in the party.</summary>
    public Row RowOf(string id)
    {
        foreach (var r in rows) if (!r.Leaving && r.Member.Id == id) return r;
        return null;
    }

    // ---- time

    public bool Moving
    {
        get { foreach (var r in rows) if (!r.Rests) return true; return false; }
    }

    /// <summary>Time passes: the rows that move go on.</summary>
    public void Step(double ms)
    {
        Hold(ms);
        if (!Moving) { left = 0; return; }
        left += ms;
        int frames = (int)(left / FrameMs + 1e-6);
        if (frames <= 0) return;
        left = Math.Max(0, left - frames * FrameMs);
        for (frames = Math.Min(frames, HideEnd); frames > 0; frames--) NextFrame();
    }

    void NextFrame()
    {
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            if (r.Rests) continue;
            r.Frame++;
            if (r.Leaving && r.Frame >= HideEnd)
            {
                rows.RemoveAt(i);
                for (int below = i; below < rows.Count; below++)
                {
                    Put(rows[below], below);
                    if (!rows[below].Leaving) rows[below].Frame = UpFrame;
                }
                if (compact != null) { Arrange(); return; }
                Below();
                Mark(Marks.Rows);
                return;
            }
            Mark(r, RowMarks.Place);
        }
    }

    // ---- the mouse

    protected override void AddHits(AsGraphics g)
    {
        if (compact != null) { AddCompactHits(g); return; }
        if (rows.Count > 0) g.drawRect(0, 0, RowWidth, rows.Count * RowStep);
        foreach (var r in rows)
            if (HasCamera(r)) g.drawRect(RowWidth, r.Y + CameraBox.Y, CameraBox.X + CameraBox.W - RowWidth, CameraBox.H);
        foreach (var b in Buttons) if (b.Shown) Add(g, PlaceOf(b));
        if (Shows.VoteShown) Add(g, PlaceOf(vote));
    }

    static void Add(AsGraphics g, RectD r) => g.drawRect(r.X, r.Y, r.W, r.H);

    static bool HasCamera(Row r) => !r.Leaving && r.Member.Observe is 1 or 2;

    static bool In(RectD r, double x, double y) => x >= r.X && x < r.X + r.W && y >= r.Y && y < r.Y + r.H;

    public override object At(double x, double y)
    {
        if (compact != null) return CompactAt(x, y);
        foreach (var r in rows)
        {
            if (r.Leaving) continue;
            if (HasCamera(r) && In(PlaceOf(r.Camera), x, y)) return r.Camera;
            if (In(new RectD(0, r.Y, Body.X + Body.W, Body.H), x, y)) return r;   // the medal beside the frame too
        }
        foreach (var b in Buttons) if (b.Shown && In(PlaceOf(b), x, y)) return b;
        if (Yes.Shown && In(PlaceOf(Yes), x, y)) return Yes;
        if (No.Shown && In(PlaceOf(No), x, y)) return No;
        if (Shows.VoteShown && In(PlaceOf(vote), x, y)) return vote;
        return In(PlaceOf(bar), x, y) ? bar : null;
    }

    public override RectD PlaceOf(object hit)
    {
        switch (hit)
        {
            case Row r when Bars: return new RectD(r.X, r.Y, BarLeft + BarWide, BarHeight);
            case Row r: return Body with { Y = r.Y };
            case Button { Answer: null } b: return ButtonPlace(b);
            case Button b:
                var box = b.Answer == true ? YesBox : NoBox;
                return box with { Y = b.Y + box.Y };
        }
        if (ReferenceEquals(hit, vote)) return VoteBox with { Y = VoteY };
        return CameraOf(hit) is { } row ? CameraPlaceOf(row) : new RectD(0, 0, RowWidth, rows.Count * RowStep);
    }

    /// <summary>A member's tooltip stands beside the whole row, the camera's place counted.</summary>
    protected override RectD TooltipPlaceOf(object hit) =>
        TipOwnerOf(hit) is Row r && !Bars ? new RectD(0, r.Y, 284.3, RowStep) : PlaceOf(hit);

    /// <summary>The camera has its member's tooltip.</summary>
    protected override object TipOwnerOf(object hit) => CameraOf(hit) ?? hit;

    Row CameraOf(object hit)
    {
        foreach (var r in rows) if (ReferenceEquals(r.Camera, hit)) return r;
        return null;
    }

    protected override bool Drags(object hit) => compact == null && (hit is Row || ReferenceEquals(hit, bar) || ReferenceEquals(hit, vote));

    protected override bool DragFirst(object hit) => ReferenceEquals(hit, bar);

    protected override void LooksChanged(object hit)
    {
        if (hit is Button) Mark(Marks.Below);
        else if (CameraOf(hit) is { } row) Mark(row, RowMarks.Camera);
    }

    public override void Press(object hit)
    {
        switch (hit)
        {
            case Button { Answer: { } yes }: party.AnswerVote(yes); return;
            case Button { Which: PartyButtons.Recall }: Tell("onPartyRecall"); return;
            case Button b: party.PressButton(b.Which); return;
            case Row when compact != null: RightClick(hit); return;   // a finger has no other button
        }
        if (CameraOf(hit) is { } row) Tell("onCameraClick", row.Member.Id);
    }

    protected override void RightClick(object hit)
    {
        if (hit is Row r) Tell("onPopupMenu", Host.Player.MouseX, Host.Player.MouseY, r.Member.Id);
    }

    public override AsTooltip TooltipOf(object hit) =>
        TipOwnerOf(hit) is Row r && (compact == null || named) ? party.GetUserData("getTooltip", new object[] { r.Member.Id }) as AsTooltip : null;

    // ---- what others ask the movie

    /// <summary>The place of a member's camera button in the clip (getCameraButtonPos), null without one.</summary>
    public (double X, double Y)? CameraPlace(string id) =>
        RowOf(id) is { } r && HasCamera(r) && CameraPlaceOf(r) is var at ? (at.X, at.Y) : null;

    /// <summary>A member can be watched (isCanObserveMode).</summary>
    public bool CanObserve
    {
        get { foreach (var r in rows) if (HasCamera(r)) return true; return false; }
    }
}
