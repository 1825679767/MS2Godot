using Ms2.Avm2.Flash;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Phone;

/// <summary>What a phone's screen leaves the notice lines, in pixels: the pixels of a stage unit, the middle they are centred on, the
/// top of their movie, the lowest pixel a line may cover, and how far a line reaches to each side: between the parts of the HUD at the
/// upper edge, and at most.</summary>
public readonly record struct NoticeRoom(float Scale, float Middle, float Top, float Bottom, float Half, float Widest)
{
    /// <summary>The pixels of a unit on a screen of the reference height: the movie's smallest letters (18, a quest's line) become the
    /// size of the phone chat's lines, the red line's (24) larger than the open chat's.</summary>
    const double UnitAtReference = 1.89;
    /// <summary>The units the older quest lines stand above the movie's top.</summary>
    internal const double Above = 54;

    /// <param name="pcScale">The client's own scale: the lines never get smaller than on a PC.</param>
    /// <param name="over">The lowest pixel of what hangs from the upper edge (a boss's bar, a banner), 0 for nothing.</param>
    /// <param name="floor">The highest pixel of what the lines must stay above: the buttons, the keyboard.</param>
    /// <param name="left">The right edge of what stands at the left of the upper half, <paramref name="right"/> the other side's left edge.</param>
    public static NoticeRoom Of(PhoneScreen screen, double textScale, float pcScale, float over, float floor, float left, float right)
    {
        double k = PhoneMetrics.ScaleFor(screen, 0);
        float scale = (float)Math.Max(pcScale, UnitAtReference * k * Math.Clamp(textScale, 1, 2));
        float gap = (float)(16 * k), middle = screen.Width * .5f, top = (float)(Above * scale + screen.Top + gap * .5);
        float widest = middle - Math.Max(screen.Left, screen.Right) - (float)(PhoneMetrics.ReferenceEdge * k);
        float half = Math.Min(middle - left, right - middle) - gap;
        return new(scale, middle, over > 0f ? Math.Max(top, over + gap + (float)(Above * scale)) : top,
            Math.Min(floor, screen.Height - screen.Bottom) - gap, Math.Clamp(half, widest * .4f, widest), widest);
    }
}

/// <summary>
/// Port extension, not in the client: the lines of the notice movie (uisystemtext) on a phone. The movie is drawn larger, and each text
/// gets the width the screen has for it and two lines of height; a text too long for that is made smaller, not cut. The look, the
/// movements and the times stay the movie's. <see cref="Restore"/> puts everything back. Runs each frame: nothing is set or
/// allocated while no text and no size changes.
/// </summary>
public sealed class PhoneNotices
{
    /// <summary>A line's clip; how far it is off the screen's middle; the units from the movie's top to the first text line's; the lines
    /// a text may take before it goes over the parts beside it. <c>Middle</c>: the text is centred on its art, so it grows both ways.
    /// <c>Small</c>: the letters of a text of two lines, where the art leaves the height of one.
    /// <c>Swell</c>: how much larger the line's own movement draws it at its widest.
    /// Measured in the movie; the client's own offsets show as crooked once the lines are this large.</summary>
    readonly record struct Kind(string Clip, double Off, double Top, int Lines = 2, bool Middle = false, bool Fixed = false, double Small = 1, float Swell = 1);

    static readonly Kind[] Kinds =
    [
        new("m_gameWarnMessage", 0, 129),
        new("m_gameWarnMessage2", 24, 173, Middle: true),
        new("m_gameInfoMessage", 0, 39),
        new("m_gameInfoMessage2", 24, 173, Middle: true),
        new("m_questMessage", -10, -3, Lines: 1),
        new("m_gmMessage", -10, 163),
        new("m_letterMessage", 0, 95, Swell: 1.09f),
        new("m_interactMessage", 0, 42, Small: .78),
        new("m_guildMegaphoneMessage", 0, 230),
        new("m_aiWarningMessage", 0, 260),
        new("m_fieldMessage", -5, 14, Fixed: true),
        new(Emergency, 0, 0, Fixed: true),
    ];
    const string Emergency = "m_emergency";
    /// <summary>The lines that give way to each other, from the lowest on the screen to the highest.</summary>
    static readonly int[] FromBelow = Enumerable.Range(0, Kinds.Length).Where(i => !Kinds[i].Fixed).OrderByDescending(i => Kinds[i].Top).ToArray();
    /// <summary>The units between two of them.</summary>
    const double Between = 4;
    /// <summary>The movie's width, and what the emergency line's art covers of it.</summary>
    const double MovieWidth = 1920, EmergencyWidth = 1900;
    const int Rows = 2;
    /// <summary>The smallest a text's letters get so that its words fill two lines anew.</summary>
    const double Smallest = .7;

    sealed class Clip
    {
        public AsMovieClip At;
        public double X, Y;
        public readonly List<Line> Lines = new(3);
        /// <summary>In units under the movie's top: where its letters begin and end, and how far it is raised, in the room of that number.</summary>
        public double First, Last, Up;
        public int UpRoom;
    }

    /// <summary>A text field with what the client gave it.</summary>
    sealed class Line
    {
        public AsTextField Field;
        public AsDisplayObject Icon;
        public RectD Home, Box;
        public bool Wrap, Multiline;
        public string Fit, Text;
        public double IconX, IconLead;
        public int Room, Below, Extra;
        public bool Older;
        /// <summary>In units: the height of the letters' rows, 0 without a text; how far under the line's place they begin.</summary>
        public double High, Down;
    }

    readonly Clip[] clips = new Clip[Kinds.Length];
    AsContainer movie;
    NoticeRoom room;
    int rooms;

    /// <summary>A line with a text is on the screen.</summary>
    public bool Showing { get; private set; }

    /// <summary>No line is on the screen: there is nothing to fit, and the screen need not be asked for its room.</summary>
    public bool Idle(AsContainer entity)
    {
        if (entity != movie) Take(entity);
        Showing = false;
        bool idle = true;
        foreach (var c in clips) if (c != null && Seen(c)) idle = false;
        return idle;
    }

    /// <summary>The clip shows letters. One that has ended goes back to its first frame, or stays at its last with all of it faded out.</summary>
    static bool Seen(Clip c)
    {
        if (c.At.Frame > 0 && Letters(c.At)) return true;
        c.First = c.Last = c.Up = 0;
        return false;
    }

    static bool Letters(AsDisplayObject of)
    {
        if (!of.IsVisible || of.alpha <= 0) return false;
        if (of is AsTextField f) return f.Text.Length > 0;
        if (of is AsContainer c)
            for (int i = 0; i < c.Children.Count; i++) if (Letters(c.Children[i])) return true;
        return false;
    }

    /// <summary>Fits the lines that show into <paramref name="now"/> and tells where the movie is drawn.</summary>
    public FitPlace Place(AsContainer entity, in NoticeRoom now)
    {
        if (entity != movie) Take(entity);
        if (room != now) { room = now; rooms++; }
        Showing = false;
        // lines of two rows, or raised from the buttons, would stand in the line above: each ends where the one under it begins
        double free = double.MaxValue, spare = (room.Bottom - room.Top) / room.Scale + NoticeRoom.Above;
        for (int i = 0; i < clips.Length; i++)
        {
            if (clips[i] is not { } c || !Seen(c)) continue;
            Showing = true;
            OwnSize(c.At, true);
            if (Kinds[i].Fixed) { Put(c, Kinds[i], free, 0); continue; }
            Texts(c.At, c, Kinds[i], false, 0);
            Reach(c, Kinds[i]);
            if (c.Last > c.First) spare -= c.Last - c.First + Between;
        }
        foreach (int i in FromBelow)
            if (clips[i] is { } c && Seen(c)) free = Put(c, Kinds[i], free, Math.Max(0, spare));
        return new(room.Scale, (float)(room.Middle - (entity.x + MovieWidth / 2) * room.Scale), (float)(room.Top - entity.y * room.Scale));
    }

    /// <summary>The client's sizes and places again.</summary>
    public void Restore()
    {
        foreach (var c in clips)
        {
            if (c == null) continue;
            (c.At.x, c.At.y, c.At.scaleX, c.At.scaleY) = (c.X, c.Y, 1, 1);
            foreach (var l in c.Lines)
            {
                l.Field.scaleX = l.Field.scaleY = 1;
                (l.Field.Box, l.Field.wordWrap, l.Field.multiline, l.Field.TextAutoSize) = (l.Home, l.Wrap, l.Multiline, l.Fit);
                if (l.Icon != null) l.Icon.x = l.IconLead + l.Home.X + 2 + l.Field.getLineMetrics(0).x;
            }
        }
        if (movie != null) OwnSize(movie, false);
        Array.Clear(clips);
        movie = null;
        Showing = false;
    }

    void Take(AsContainer entity)
    {
        if (movie != null) Array.Clear(clips);
        movie = entity;
        for (int i = 0; i < Kinds.Length; i++)
            if (Child(entity, Kinds[i].Clip) is AsMovieClip at) clips[i] = new Clip { At = at, X = at.x, Y = at.y };
    }

    static AsDisplayObject Child(AsContainer of, string name)
    {
        for (int i = 0; i < of.Children.Count; i++) if (of.Children[i].InstanceName == name) return of.Children[i];
        return null;
    }

    /// <summary>The movie as a whole grows with the text size option, so the view does not enlarge its letters once more
    /// (<paramref name="on"/>).</summary>
    static void OwnSize(AsContainer of, bool on)
    {
        for (int i = 0; i < of.Children.Count; i++)
        {
            if (of.Children[i] is AsTextField f) f.HasChosenSize = on;
            else if (of.Children[i] is AsContainer c) OwnSize(c, on);
        }
    }

    /// <summary>Where a clip's letters begin and end under the movie's top while it stands still, its older lines with them. A line that
    /// leaves goes over to the field of an older one: its place stays the one it had.</summary>
    static void Reach(Clip c, in Kind kind)
    {
        double first = double.MaxValue, last = double.MinValue, older = 0;
        foreach (var l in c.Lines)
        {
            if (l.High <= 0 || l.Field.Parent == null || l.Field.Text.Length == 0) continue;
            if (l.Older) { older += l.High; continue; }
            double begins = kind.Middle ? kind.Top + (l.Home.H - l.High) / 2 : kind.Top + l.Down;
            (first, last) = (Math.Min(first, begins), Math.Max(last, begins + l.High));
        }
        if (last > first) (c.First, c.Last) = (first - older, last);
    }

    /// <summary>The clip off the client's place where the screen has less room: up from the buttons, and the emergency line's art
    /// between the edges. It ends above <paramref name="free"/>, where the line under it begins; returns where it begins itself. Raised
    /// once, it stays there until it is gone, also when the line under it goes first.</summary>
    /// <param name="spare">The units the lines leave free: as much of its box's height a line keeps from the buttons, as it rises from there.</param>
    double Put(Clip c, in Kind kind, double free, double spare)
    {
        double x = c.X - kind.Off, y = c.Y, size = 1;
        if (kind.Clip == Emergency)
        {
            size = Math.Min(1, room.Widest * 2 / room.Scale / EmergencyWidth);
            x = MovieWidth / 2 - (MovieWidth / 2 - c.X) * size;
        }
        else if (!kind.Fixed && c.Last > c.First)
        {
            double foot = c.Last;
            foreach (var l in c.Lines) foot = Math.Max(foot, kind.Middle ? kind.Top + (l.Home.H + l.Box.H) / 2 : kind.Top + l.Box.H);
            double up = Math.Max(0, c.Last + Math.Min(foot - c.Last, spare) - (room.Bottom - room.Top) / room.Scale);
            // not over the upper edge: with more lines than the screen holds the uppermost overlap
            up = Math.Max(up, Math.Min(c.Last - free, c.First + NoticeRoom.Above));
            if (c.UpRoom == rooms) up = Math.Max(up, c.Up);
            (c.Up, c.UpRoom) = (up, rooms);
            free = Math.Min(free, c.First - up - Between);
            y -= up;
        }
        if (c.At.x != x) c.At.x = x;
        if (c.At.y != y) c.At.y = y;
        if (Math.Abs(c.At.scaleX - size) > 1e-6) c.At.scaleX = c.At.scaleY = size;
        return free;
    }

    /// <summary>Every text of a clip. A clip with older lines above the new one has them in step2 and, above that, step3:
    /// <paramref name="below"/> is what the line under it takes beyond one.</summary>
    void Texts(AsContainer of, Clip c, in Kind kind, bool older, int below)
    {
        for (int i = 0; i < of.Children.Count; i++)
        {
            if (of.Children[i] is AsTextField f) Fit(f, of, c, kind, older, below);
            else if (of.Children[i] is AsContainer inner) Texts(inner, c, kind, older || inner.InstanceName is "step2" or "step3", inner.InstanceName == "step3" ? Extra(of, c, kind) : below);
        }
    }

    int Extra(AsContainer of, Clip c, in Kind kind)
    {
        if (Child(of, "step2") is not AsContainer next) return 0;
        Texts(next, c, kind, true, 0);
        for (int i = 0; i < c.Lines.Count; i++) if (c.Lines[i].Field.Parent == next) return c.Lines[i].Extra;
        return 0;
    }

    void Fit(AsTextField f, AsContainer beside, Clip c, in Kind kind, bool older, int below)
    {
        Line l = null;
        for (int i = 0; i < c.Lines.Count && l == null; i++) if (c.Lines[i].Field == f) l = c.Lines[i];
        if (l == null)
        {
            // the timeline made the field again: the one before is gone
            for (int i = c.Lines.Count - 1; i >= 0; i--) if (c.Lines[i].Field.Parent == null) c.Lines.RemoveAt(i);
            c.Lines.Add(l = new Line { Field = f, Home = f.Box, Box = f.Box, Wrap = f.wordWrap, Multiline = f.multiline, Fit = f.TextAutoSize, Icon = Child(beside, "icon"), IconX = double.NaN });
        }
        bool icon = l.Icon != null && l.Icon.x != l.IconX;
        if (l.Room == rooms && l.Text == f.Text && l.Below == below && !icon) return;
        // the movie put the icon beside the first line as if the field began at its home
        if (icon) l.IconLead = l.Icon.x - l.Home.X - 2 - f.getLineMetrics(0).x;
        (l.Room, l.Text, l.Below) = (rooms, f.Text, below);
        (f.wordWrap, f.multiline, f.TextAutoSize) = (true, true, "shrink");
        // the movie hands a line on as html, whose paragraph leaves an empty line at the end
        int tail = f.Text.Length > 0 && f.Text[^1] is '\n' or '\r' ? 1 : 0;
        double line = TextMeasure.LineHeight(f.FontClass, f.FontSize, f.Leading), size = 1, high = 0;
        float widest = room.Widest / kind.Swell, half = Math.Min(room.Half, widest);
        At(0);
        if (f.numLines - tail > kind.Lines) { half = widest; At(0); }
        // one line needs letters less small than two: the first size that makes one
        while (f.numLines - tail > 1 && size > kind.Small) { size = Math.Max(kind.Small, size - .02); At(0); }
        while (f.numLines - tail > Rows && size > Smallest) { size -= .05; At(0); }
        l.Extra = Math.Clamp(f.numLines - tail, 1, Rows) - 1;
        l.Older = older;
        l.High = f.Text.Length > tail ? (l.Extra + 1) * line * size : 0;
        l.Down = kind.Middle || kind.Small == 1 ? 0 : (line - l.High) / 2;
        // an older line ends where the new one begins, so one of two lines goes up
        if (kind.Middle) At((l.Home.H - high * size) / 2);
        else if (kind.Small < 1) At((line - Math.Min(f.numLines - tail, Rows) * line * size) / 2);
        else if (older) At(-(l.Extra + below) * line * size);
        if (l.Icon != null) l.Icon.x = l.IconX = l.IconLead + l.Box.X + (2 + f.getLineMetrics(0).x) * size;

        void At(double down)
        {
            double wide = half * 2 / room.Scale;
            high = Math.Max(l.Home.H, (Rows + tail) * line + 4);
            l.Box = new RectD(l.Home.X + (l.Home.W - wide) / 2, l.Home.Y + down, wide, high * size);
            // the field's own scale turns about its corner, not about its box
            f.scaleX = f.scaleY = size;
            f.Box = new RectD(l.Box.X / size, l.Box.Y / size, wide / size, high);
        }
    }
}
