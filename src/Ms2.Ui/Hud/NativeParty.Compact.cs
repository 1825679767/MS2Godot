using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>
/// The party's frames in the compact panel of a phone (<see cref="CompactPanel"/>): the members are the original's rows, or bars with
/// the job and the health. The block of members is one touch area, the nearest member is meant; a tap opens the member's menu, which
/// has the buttons for the whole party too. A finger that rests on a member shows the names of all and its tooltip.
/// </summary>
public sealed partial class NativeParty
{
    /// <summary>A bar's place in its row's space, and its member's medal, drawn at this share of its size.</summary>
    public const double BarX = 34, BarWidth = 212, BarHeight = 17, MedalScale = 0.5;
    /// <summary>The same when the members stand in two or three columns.</summary>
    const double NarrowBarX = 20, HalfBarWidth = 123, ThirdBarWidth = 74;
    /// <summary>The camera beside a bar, drawn at this share of its size.</summary>
    public const double BarCameraScale = 0.6;
    /// <summary>A member with less health than this keeps the name on its bar.</summary>
    public const double LowHp = 0.3;
    /// <summary>The dungeon's buttons: what is drawn, and how high the area for the finger is.</summary>
    public const double CompactButtonHeight = 48, TouchHigh = 69;
    const double CompactButtonGap = 4, CompactCameraWide = 60;
    /// <summary>The buttons that are in the member's menu instead.</summary>
    public const PartyButtons InMenu = PartyButtons.Recall | PartyButtons.CreateClub;

    CompactPanel compact;
    bool named;

    /// <summary>The panel the part stands in, null for the frames as on a computer.</summary>
    public CompactPanel Compact
    {
        get => compact;
        set
        {
            if (compact == value) return;
            if (compact != null) compact.Changed -= Arrange;
            compact = value;
            if (compact != null) compact.Changed += Arrange;
            Arrange();
        }
    }

    /// <summary>The members are bars, in one column or more.</summary>
    public bool Bars => compact is { Now.Members: CompactMembers.Bars };
    /// <summary>The members show at all: a vote may need their place.</summary>
    public bool MembersShown => compact is not { Now.Members: CompactMembers.None };
    public bool Narrow => Columns > 1;
    int Columns => Bars ? compact.Now.Columns : 1;
    /// <summary>Where a bar starts beside its medal, and how wide it is.</summary>
    public double BarLeft => Narrow ? NarrowBarX : BarX;
    public double BarWide => Columns switch { 1 => BarWidth, 2 => HalfBarWidth, _ => ThirdBarWidth };

    /// <summary>The name stands on a member's bar.</summary>
    public bool Named(Row r) => named || r.Member.Offline || r.Member.Tomb is 1 or 2 || r.Member.HpShare < LowHp;

    /// <summary>The buttons below the rows are there: an open list, or a vote without the room for both, takes their place.</summary>
    public bool BelowShown => compact is not { Now.Buttons: false };

    void Arrange()
    {
        for (int i = 0; i < rows.Count; i++) Put(rows[i], i);
        Below();
        MarkAll();
    }

    /// <summary>A row's place by its number from the top.</summary>
    void Put(Row row, int index)
    {
        (row.X, row.Y) = (0, index * RowStep);
        if (Bars && CompactPanel.BarOf(index, rows.Count, Columns) is var bar) (row.X, row.Y) = (bar.X, bar.Y);
        row.Marked |= RowMarks.Place;
    }

    /// <summary>The dungeon's buttons side by side, its name and the vote below; the panel is told how much room they take.</summary>
    double CompactBelow()
    {
        int count = 0;
        foreach (var b in Buttons) if ((Shows.Buttons & ~InMenu & b.Which) != 0) count++;
        compact.Members = rows.Count;
        compact.Buttons = (count > 0 ? TouchHigh : 0) + (Shows.DungeonName != null ? NameHigh : 0);
        compact.Vote = Shows.VoteShown ? VoteBox.H : 0;

        double y = compact.Now.BelowY, wide = (CompactPanel.Width - (count - 1) * CompactButtonGap) / Math.Max(1, count), x = 0;
        foreach (var b in Buttons)
        {
            bool on = BelowShown && (Shows.Buttons & ~InMenu & b.Which) != 0;
            if (!on && b.Shown) Forget(b);
            (b.Shown, b.X, b.Y, b.Wide) = (on, x, y, count > 1 ? wide : ButtonWidth);
            if (on) x += wide + CompactButtonGap;
        }
        return count > 0 && BelowShown ? y + TouchHigh : y;
    }

    RectD ButtonPlace(Button b) => compact == null
        ? new RectD(ButtonBox.X, b.Y, ButtonBox.W, ButtonBox.H)
        : new RectD(b.Wide < ButtonWidth ? b.X : ButtonBox.X, b.Y + (TouchHigh - CompactButtonHeight) / 2, b.Wide, CompactButtonHeight);

    RectD CameraPlaceOf(Row r)
    {
        if (!Bars) return new RectD(CameraBox.X, r.Y + CameraBox.Y, CameraBox.W, CameraBox.H);
        double wide = CameraBox.W * BarCameraScale, high = CameraBox.H * BarCameraScale;
        return new RectD(r.X + (Narrow ? BarLeft + BarWide - wide : CameraBox.X), r.Y + (BarHeight - high) / 2, wide, high);
    }

    /// <summary>What a finger finds: a member's row takes all of the block nearest to it, its right end is the camera's.</summary>
    object CompactAt(double x, double y)
    {
        var block = MembersBlock();
        if (rows.Count > 0 && In(block, x, y))
        {
            Row near = null;
            double least = double.MaxValue, wide = block.W / Columns, high = Bars ? CompactPanel.BarStep : RowStep;
            foreach (var r in rows)
            {
                if (r.Leaving) continue;
                double dx = Math.Max(0, Math.Max(r.X - x, x - r.X - wide)), dy = Math.Abs(y - r.Y - high / 2);
                if (dx + dy < least) (near, least) = (r, dx + dy);
            }
            if (near == null) return null;
            double camera = Bars ? wide / 3 : CompactCameraWide;
            return HasCamera(near) && x >= near.X + wide - camera ? near.Camera : near;
        }
        foreach (var b in Buttons)
            if (b.Shown && ButtonPlace(b) is var p && In(new RectD(p.X, b.Y, p.W, TouchHigh), x, y)) return b;
        if (!Shows.VoteShown) return null;
        if (Yes.Shown && In(AnswerTouch(Yes), x, y)) return Yes;
        if (No.Shown && In(AnswerTouch(No), x, y)) return No;
        return In(PlaceOf(vote), x, y) ? vote : null;
    }

    RectD MembersBlock() => new(0, 0, CompactPanel.Width, rows.Count == 0 ? 0 : CompactPanel.HeightOf(rows.Count, compact.Now.Members, Columns));

    /// <summary>The finger's area of an answer goes up from the vote's lower edge.</summary>
    RectD AnswerTouch(Button b) => PlaceOf(b) with { Y = VoteY + VoteBox.H - TouchHigh, H = TouchHigh };

    void AddCompactHits(AsGraphics g)
    {
        if (rows.Count > 0) Add(g, MembersBlock());
        foreach (var b in Buttons)
            if (b.Shown && ButtonPlace(b) is var p) Add(g, new RectD(p.X, b.Y, p.W, TouchHigh));
        if (Shows.VoteShown) Add(g, PlaceOf(vote));
    }

    protected override bool LongPress(object hit)
    {
        if (compact == null || hit is not Row) return false;
        named = true;
        MarkNames();
        return true;
    }

    protected override void LetGo()
    {
        if (!named) return;
        named = false;
        MarkNames();
    }

    void MarkNames() { foreach (var r in rows) Mark(r, RowMarks.Body); }
}
