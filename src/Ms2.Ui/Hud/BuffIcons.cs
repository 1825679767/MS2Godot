using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>What of a buff icon has to be drawn again.</summary>
[Flags]
public enum BuffIconMark
{
    None = 0,
    /// <summary>Its place, its alpha or whether it shows.</summary>
    Place = 1,
    /// <summary>The step of its appearing.</summary>
    Appear = 2,
    /// <summary>The used time over the picture, and the border.</summary>
    Ring = 4,
    Picture = 8,
    /// <summary>The time left and the count.</summary>
    Texts = 16,
    All = Place | Appear | Ring | Picture | Texts,
}

/// <summary>The border of a buff icon.</summary>
public enum BuffBorder { None, Yellow, Red }

/// <summary>One icon of a <see cref="BuffStrip"/>, as values: what the movie's icon gets from <see cref="BuffEffect"/> through its
/// clips and text fields. Setting a value to what it is costs nothing.</summary>
public sealed class BuffIcon
{
    /// <summary>The icon's edge, and that of the rectangle its tooltip belongs to.</summary>
    public const int Size = 40;
    /// <summary>The first and the last frame of the used time: 3 degrees a frame, none on the first.</summary>
    public const int RingFirst = 30, RingLast = 150;

    readonly BuffIconRow row;
    internal readonly Func<AsTooltip> Tooltip;
    /// <summary>Its place in the row's list (a freed one is taken again) and its rank in it: a later icon is drawn over an earlier one.</summary>
    public readonly int Slot, Order;

    internal BuffIcon(BuffIconRow row, int slot, int order, Func<AsTooltip> tooltip)
    {
        this.row = row;
        Slot = slot;
        Order = order;
        Tooltip = tooltip;
    }

    public bool Debuff => row.Debuffs;

    int x, y, frame = 1;
    double alpha = 1;
    bool visible = true;
    string picture, text = "", count = "";
    BuffBorder border;

    public int X => x;
    public int Y => y;

    public void MoveTo(int nx, int ny)
    {
        if (nx == x && ny == y) return;
        x = nx;
        y = ny;
        if (visible) row.Placed(this);
        else row.Mark(this, BuffIconMark.Place);
    }

    public bool Visible
    {
        get => visible;
        set { if (visible != value) { visible = value; row.Placed(this); } }
    }

    public double Alpha
    {
        get => alpha;
        set { if (alpha != value) { alpha = value; row.Mark(this, BuffIconMark.Place); } }
    }

    /// <summary>The frame of the icon's timeline, from 1: below <see cref="RingFirst"/> it appears, from there the used time grows.</summary>
    public int Frame
    {
        get => frame;
        set
        {
            value = Math.Clamp(value, 1, RingLast);
            if (value == frame) return;
            var mark = BuffIconMark.None;
            if (value < RingFirst || frame < RingFirst) mark |= BuffIconMark.Appear;
            if (value >= RingFirst || frame >= RingFirst) mark |= BuffIconMark.Ring;
            frame = value;
            row.Mark(this, mark);
        }
    }

    /// <summary>The used part of the time in degrees, clockwise from the top.</summary>
    public int UsedDegrees => Math.Clamp(frame - RingFirst, 0, 120) * 3;

    public BuffBorder Border
    {
        get => border;
        set { if (border != value) { border = value; row.Mark(this, BuffIconMark.Ring); } }
    }

    public string Picture
    {
        get => picture;
        set { if (picture != value) { picture = value; row.Mark(this, BuffIconMark.Picture); } }
    }

    public string Text
    {
        get => text;
        set { if (text != value) { text = value; row.Mark(this, BuffIconMark.Texts); } }
    }

    public string Count
    {
        get => count;
        set { if (count != value) { count = value; row.Mark(this, BuffIconMark.Texts); } }
    }

    public void Remove() => row.Remove(this);
}

/// <summary>The buffs or the debuffs of a strip: the icons by slot, the place all of them count from, and the marks.</summary>
public sealed class BuffIconRow
{
    readonly BuffStrip strip;
    readonly List<BuffIcon> slots = new();
    readonly List<BuffIconMark> marks = new();
    int order;

    internal BuffIconRow(BuffStrip strip, bool debuffs) { this.strip = strip; Debuffs = debuffs; }

    public bool Debuffs { get; }
    public double X { get; private set; }
    public double Y { get; private set; }
    /// <summary>How large the icons and the steps between them are drawn (1: as in the movie), and the least size of their texts
    /// in stage units (0: the movie's).</summary>
    public double Scale { get; private set; } = 1;
    public float LeastText { get; private set; }
    /// <summary>The row's own place changed.</summary>
    public bool Moved { get; private set; } = true;
    /// <summary>How many slots there are, free ones too.</summary>
    public int Count => slots.Count;
    /// <summary>The icon of a slot, null for a free one.</summary>
    public BuffIcon this[int slot] => slots[slot];

    internal void MoveTo(double x, double y, double scale = 1, float leastText = 0)
    {
        if (X == x && Y == y && Scale == scale && LeastText == leastText) return;
        if (Scale != scale || LeastText != leastText)
            for (int i = 0; i < marks.Count; i++) marks[i] |= BuffIconMark.Texts;     // drawn at their own size, not stretched
        (X, Y, Scale, LeastText) = (x, y, scale, leastText);
        Moved = true;
        strip.Place();
    }

    internal BuffIcon Add(Func<AsTooltip> tooltip)
    {
        int slot = slots.IndexOf(null);
        if (slot < 0) { slot = slots.Count; slots.Add(null); marks.Add(BuffIconMark.None); }
        if (order == int.MaxValue) order = 0;
        var icon = new BuffIcon(this, slot, ++order, tooltip);
        slots[slot] = icon;
        marks[slot] = BuffIconMark.All;
        strip.Place();
        return icon;
    }

    internal void Remove(BuffIcon icon)
    {
        if (slots[icon.Slot] != icon) return;
        slots[icon.Slot] = null;
        marks[icon.Slot] = BuffIconMark.All;
        strip.Gone(icon);
    }

    internal void Placed(BuffIcon icon)
    {
        marks[icon.Slot] |= BuffIconMark.Place;
        strip.Place();
    }

    /// <summary>A hidden icon (one past the rows' end, one filtered out) runs on: its marks wait until it shows.</summary>
    internal void Mark(BuffIcon icon, BuffIconMark mark)
    {
        marks[icon.Slot] |= mark;
        if (icon.Visible) strip.MarkIcons();
    }

    internal void MarkAll()
    {
        Moved = true;
        for (int i = 0; i < marks.Count; i++) marks[i] = BuffIconMark.All;
    }

    /// <summary>The marks of a slot; they are off after it. A hidden icon gives its place alone and keeps the rest.</summary>
    public BuffIconMark Take(int slot)
    {
        var m = marks[slot];
        if (slots[slot] is { Visible: false }) m &= BuffIconMark.Place;
        marks[slot] &= ~m;
        return m;
    }

    /// <summary>Whether the row moved; the mark is off after it.</summary>
    public bool TakeMoved()
    {
        bool m = Moved;
        Moved = false;
        return m;
    }

    /// <summary>The shown icon at a point of the strip, the one drawn last when two are.</summary>
    internal BuffIcon At(double x, double y)
    {
        x = (x - X) / Scale;
        y = (y - Y) / Scale;
        BuffIcon best = null;
        for (int i = 0; i < slots.Count; i++)
            if (slots[i] is { Visible: true } c && x >= c.X && y >= c.Y && x < c.X + BuffIcon.Size && y < c.Y + BuffIcon.Size
                && (best == null || c.Order > best.Order)) best = c;
        return best;
    }
}

/// <summary>
/// The buff and debuff icons over the quick bar without the movie's icons (ours): <see cref="BuffEffectManager"/> puts the same
/// values here that it puts on the movie's clips. The debuffs lie over the buffs, as the movie's two containers do.
/// </summary>
public sealed class BuffStrip : NativeHudPart
{
    protected override int TooltipId { get; }

    public BuffIconRow Buffs { get; }
    public BuffIconRow Debuffs { get; }
    /// <summary>Icons moved, came or went since the hit area was drawn.</summary>
    bool placed;

    /// <param name="tooltipId">Its tooltip's number, another one for every strip that is shown beside others.</param>
    public BuffStrip(UiHost host, object clip, int tooltipId = -1) : base(host, clip)
    {
        TooltipId = tooltipId;
        Buffs = new BuffIconRow(this, debuffs: false);
        Debuffs = new BuffIconRow(this, debuffs: true);
    }

    /// <summary>A new icon, over those there are.</summary>
    public BuffIcon Add(bool debuff, Func<AsTooltip> tooltip) => (debuff ? Debuffs : Buffs).Add(tooltip);

    /// <summary>The place of a row, how large it is drawn and the least size of its texts (<see cref="BuffIconRow.Scale"/>).</summary>
    public void MoveRow(bool debuffs, double x, double y, double scale = 1, float leastText = 0)
    {
        (debuffs ? Debuffs : Buffs).MoveTo(x, y, scale, leastText);
        Settle();
    }

    internal void Place() { placed = true; Mark(); }

    internal void MarkIcons() => Mark();

    internal void Gone(BuffIcon icon)
    {
        HideTip(icon);
        Place();
    }

    /// <summary>The hit area after a layout: once for all icons that moved in it.</summary>
    public void Settle()
    {
        if (!placed) return;
        placed = false;
        HitsChanged();
    }

    public override void MarkAll()
    {
        Buffs.MarkAll();
        Debuffs.MarkAll();
        Mark();
    }

    protected override void AddHits(AsGraphics g)
    {
        AddHits(g, Buffs);
        AddHits(g, Debuffs);
    }

    static void AddHits(AsGraphics g, BuffIconRow row)
    {
        for (int i = 0; i < row.Count; i++)
            if (row[i] is { Visible: true } c) g.drawRect(row.X + c.X * row.Scale, row.Y + c.Y * row.Scale, BuffIcon.Size * row.Scale, BuffIcon.Size * row.Scale);
    }

    public override object At(double x, double y) => Debuffs.At(x, y) ?? Buffs.At(x, y);

    public override AsTooltip TooltipOf(object hit) => ((BuffIcon)hit).Tooltip();

    public override RectD PlaceOf(object hit)
    {
        var c = (BuffIcon)hit;
        var row = c.Debuff ? Debuffs : Buffs;
        return new RectD(row.X + c.X * row.Scale, row.Y + c.Y * row.Scale, BuffIcon.Size * row.Scale, BuffIcon.Size * row.Scale);
    }
}
