namespace Ms2.Ui.Hud;

/// <summary>A message laid out by the canvas: its text and the size of the text's field.</summary>
public readonly record struct LaidTalk(ILaidText Text, double W, double H);

/// <summary>One message of a group chat as it stands in the list, places from the list's top left.</summary>
public sealed class GroupTalkEntry
{
    public GroupChatLine Line { get; internal set; }
    /// <summary>The sender's name for a text that reads markup: it is shown as it is written.</summary>
    public string NameHtml => PlayerText.Attribute(Line.Name);
    /// <summary>Null until the canvas gave its text.</summary>
    public ILaidText Text { get; internal set; }
    public double Top { get; internal set; }
    public double Height { get; internal set; }
    /// <summary>The balloon behind the text; a line without a ground has the same place.</summary>
    public ChatRect Balloon { get; internal set; }
    /// <summary>The text's field, its gutter within.</summary>
    public ChatRect Field { get; internal set; }
    public ChatRect Icon { get; internal set; }
    public ChatRect Name { get; internal set; }
    public bool Mine => Line.Frame == "me";
    public bool Notice => Line.Frame == "notify";
}

/// <summary>
/// The messages of a group chat window: every one is a balloon as high as its text, another's with the picture and the name
/// before it. The list scrolls by steps of <see cref="Step"/> units, and its last position shows the end exactly.
/// </summary>
public sealed class GroupTalkLog
{
    /// <summary>One position of the scroll bar.</summary>
    public const double Step = 9;
    const double Gap = 6, IconSize = 44, NameX = 50, NameTop = 5, NameWidth = 218, NameHeight = 20.8, OtherX = 48, OtherTop = 27, MineRight = 268;
    const double PadX = 18, PadY = 9, TextTop = 4.5, OtherTextX = 10, MineTextX = 4, MinWidth = 90, MinHeight = 32;
    const double NoticeWidth = 268, NoticeTextX = 9, NoticeTextTop = 6.5, NoticeHeight = 38;
    /// <summary>The field a message breaks its lines in, and a notice's.</summary>
    public const double TalkRoom = 200, NoticeRoom = 250;
    /// <summary>
    /// How much wider than its longest line a message's field becomes, gutters included. Measured on the movie: a line of 196 is
    /// kept whole, and the space a line broke at counts.
    /// </summary>
    public const double FieldPad = 12;

    readonly List<GroupTalkEntry> entries = [];
    double room;
    int? waitingPosition, waitingEntry;   // asked for before the canvas gave the text's heights

    public GroupTalkLog() => Scroll.Moved = () => Changed?.Invoke();

    public Action Changed;
    /// <summary>Lays a message out within a field's width; set by the canvas.</summary>
    public Func<string, double, LaidTalk> Lay { get; private set; }
    public ListScroll Scroll { get; } = new();
    public IReadOnlyList<GroupTalkEntry> Entries => entries;
    public double Length { get; private set; }
    double Over => Math.Max(0, Length - room);

    /// <summary>What of the list lies above the window's edge.</summary>
    public double Offset => Scroll.First == Scroll.Last ? Over : Scroll.First * Step;

    /// <summary>How high the list's window is.</summary>
    public double Room { get => room; set { if (room != value) { room = value; Measure(Scroll.First == Scroll.Last); } } }

    /// <summary>The canvas's text; a new one lays every message again.</summary>
    public void LayWith(Func<string, double, LaidTalk> lay)
    {
        bool end = Scroll.First == Scroll.Last;
        Lay = lay;
        Length = 0;
        foreach (var e in entries) Place(e);
        var (position, entry) = (waitingPosition, waitingEntry);
        Measure(end);
        if (position is { } p) MoveTo(p);
        if (entry is { } i) ScrollToEntry(i);
        waitingPosition = waitingEntry = null;
    }

    /// <summary>A position of the scroll bar; one asked for before the text is laid is taken then.</summary>
    public void MoveTo(int position)
    {
        if (Lay == null) (waitingPosition, waitingEntry) = (position, null);
        else Scroll.MoveTo(position);
    }

    public void Add(in GroupChatLine line)
    {
        var e = new GroupTalkEntry { Line = line };
        entries.Add(e);
        Place(e);
        waitingPosition = waitingEntry = null;   // the new line is the one to see
        Measure(true);
    }

    public void Clear()
    {
        entries.Clear();
        waitingPosition = waitingEntry = null;
        Length = 0;
        Measure(true);
    }

    public void SetIcon(string name, string icon)
    {
        bool any = false;
        foreach (var e in entries)
        {
            if (e.Line.Name != name || e.Line.Icon == icon) continue;
            e.Line = e.Line with { Icon = icon };
            any = true;
        }
        if (any) Changed?.Invoke();
    }

    /// <summary>The message under this index is wholly in sight, at the lower edge when it was below it.</summary>
    public void ScrollToEntry(int index)
    {
        if (entries.Count == 0) return;
        if (Lay == null) { waitingEntry = index; return; }
        var e = entries[Math.Clamp(index, 0, entries.Count - 1)];
        if (e.Top < Offset) Scroll.MoveTo((int)(e.Top / Step));
        else if (e.Top + e.Height > Offset + room) Scroll.MoveTo((int)Math.Ceiling((e.Top + e.Height - room) / Step));
    }

    void Measure(bool toEnd)
    {
        int last = (int)Math.Ceiling(Over / Step);
        int shown = Math.Max(1, (int)(room / Step));
        Scroll.SetRows(last + shown, shown);
        if (toEnd) Scroll.MoveTo(last);
        Changed?.Invoke();
    }

    void Place(GroupTalkEntry e)
    {
        double top = Length == 0 ? 0 : Length + Gap;
        double field = e.Notice ? NoticeRoom : TalkRoom;
        var laid = Lay?.Invoke(e.Line.Text, field) ?? default;
        (e.Text, e.Top) = (laid.Text, top);
        double w = Math.Max(MinWidth, laid.W + PadX), h = Math.Max(MinHeight, laid.H + PadY);
        if (e.Notice)
        {
            h = Math.Max(NoticeHeight, laid.H + 2 * NoticeTextTop);
            e.Balloon = new(0, top, NoticeWidth, h);
            e.Field = new(NoticeTextX, top + NoticeTextTop, NoticeRoom, laid.H);
        }
        else if (e.Mine)
        {
            e.Balloon = new(MineRight - w, top, w, h);
            e.Field = new(e.Balloon.X + MineTextX, top + TextTop, laid.W, laid.H);
        }
        else
        {
            e.Icon = new(0, top, IconSize, IconSize);
            e.Name = new(NameX, top + NameTop, NameWidth, NameHeight);
            e.Balloon = new(OtherX, top + OtherTop, w, h);
            e.Field = new(OtherX + OtherTextX, top + OtherTop + TextTop, laid.W, laid.H);
            h += OtherTop;
        }
        e.Height = h;
        Length = top + h;
    }

    /// <summary>The first message that reaches below the window's upper edge.</summary>
    public int FirstSeen
    {
        get
        {
            int lo = 0, hi = entries.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (entries[mid].Top + entries[mid].Height <= Offset) lo = mid + 1; else hi = mid;
            }
            return lo;
        }
    }

    /// <summary>The link under a point of the list's window, null beside every link.</summary>
    public string LinkAt(double x, double y)
    {
        if (y < 0 || y >= room) return null;
        y += Offset;
        int i = FirstSeen;
        while (i < entries.Count && entries[i].Top + entries[i].Height <= y) i++;
        if (i == entries.Count || entries[i].Text == null) return null;
        var f = entries[i].Field;
        string link = f.Has(x, y) ? entries[i].Text.LinkAt((float)(x - f.X - 2), (float)(y - f.Y - 2)) : null;
        return link != null && link.StartsWith("event:", StringComparison.Ordinal) ? link["event:".Length..] : link;
    }
}
