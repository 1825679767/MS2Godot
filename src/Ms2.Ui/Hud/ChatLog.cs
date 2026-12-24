namespace Ms2.Ui.Hud;

/// <summary>One line of a chat log as it is laid out at the log's width, a block of one or more rows. Every place is counted from
/// the corner of its text.</summary>
public interface ILaidText
{
    int LineCount { get; }
    /// <summary>How far under this block's top the next one starts.</summary>
    float Advance { get; }
    float TopOf(int line);
    /// <summary>A row's height without the room under it.</summary>
    float HeightOf(int line);
    /// <summary>The text without its markup; paragraphs are parted by '\n' or '\r'.</summary>
    string Text { get; }
    int FirstChar(int line);
    int LineAt(float y);
    /// <summary>The link under a point as the markup has it, null beside every link.</summary>
    string LinkAt(float x, float y);
}

/// <summary>
/// The lines a chat window shows and how far they are scrolled, without drawing them. A line is laid out once
/// (<see cref="Lay"/>, the canvas's text) and kept: the rows in sight at once, the rows above a few at each
/// <see cref="Advance"/>, so filling a window with its whole log costs no more than what is seen of it.
/// <para>A desktop window scrolls by whole rows as the movie's text field does: the row on top stands at the edge, and the last
/// position is the one that has the last row whole (<see cref="Scroll"/>). With <see cref="ByPixel"/> the lines follow a finger.
/// Either way the place is counted from the end, so rows laid out later above it do not move what is seen.</para>
/// </summary>
public sealed class ChatLog
{
    sealed class Entry
    {
        public string Html;
        public int Kind;
        public ILaidText Laid;
    }

    /// <summary>How many lines above the seen ones are laid out at one <see cref="Advance"/>.</summary>
    public const int LaidPerAdvance = 8;
    /// <summary>A row may stand this much over the edge and still be drawn.</summary>
    const double RowSlack = 1;

    Entry[] entries = new Entry[64];
    int count;
    int unlaid;             // entries below this index count as one row each, laid out or not
    int rows;               // of the entries from `unlaid` on
    int fromEnd;            // rows from the one on top to the end
    bool atEnd = true, syncing;
    uint size;
    double room, up;
    Entry held;             // the line on top, with ByPixel, that stays where it is when the lines are placed next
    double heldAt;

    /// <summary>Lays one line out at the log's width.</summary>
    public Func<string, ILaidText> Lay { get; set; }
    /// <summary>Something else is to be drawn.</summary>
    public Action Changed { get; set; }
    /// <summary>Only the scroll bar is to be drawn again, as lines out of sight were laid out. <see cref="Changed"/> without it.</summary>
    public Action BarChanged { get; set; }
    /// <summary>The scroll bar's state, in rows.</summary>
    public ListScroll Scroll { get; } = new();
    /// <summary>The lines follow a finger by the pixel instead of standing on rows.</summary>
    public bool ByPixel { get; init; }
    /// <summary>A few lines stand at the lower end, not at the top (with <see cref="ByPixel"/>).</summary>
    public bool FromBottom { get; init; }
    /// <summary>The height of all lines (with <see cref="ByPixel"/>); those that were never in sight count as the others do.</summary>
    public double Extent { get; private set; }
    /// <summary>How far the lines are scrolled away from the end, in pixels.</summary>
    public double FromEnd => up;

    public ChatLog() => Scroll.Moved = () => { if (!syncing) ToRow(Scroll.First); };

    public int Count => count;
    public int KindOf(int index) => entries[index].Kind;
    public ILaidText this[int index] => entries[index].Laid;

    /// <summary>The first line with a part in sight; the ones after it follow at <see cref="ILaidText.Advance"/>.</summary>
    public int FirstEntry { get; private set; }
    /// <summary>Where that line starts, 0 or above the log's top.</summary>
    public double FirstOffset { get; private set; }

    /// <summary>Nothing newer is below.</summary>
    public bool AtEnd => ByPixel ? up <= 0 : atEnd;
    /// <summary>Lines wait to be laid out: <see cref="Advance"/> is wanted.</summary>
    public bool Pending => !ByPixel && unlaid > 0 && Lay != null;

    /// <summary>The height the rows show in.</summary>
    public double Room
    {
        get => room;
        set { if (room != value) { room = value; Place(); } }
    }

    /// <summary>The letters have another height.</summary>
    public void Again(uint fontSize)
    {
        size = fontSize;
        Again();
    }

    /// <summary>The width or the text's scale changed: every line is laid out again and the view stays on its line.</summary>
    public void Again()
    {
        var (entry, _) = Top();
        HoldTop();
        for (int i = 0; i < count; i++) entries[i].Laid = null;
        (unlaid, rows) = (count, 0);
        if (!AtEnd && !ByPixel) Show(entry, 0);
        Place();
    }

    /// <summary>Adds lines at a text size, or shows only them (<paramref name="clear"/>). A view at the end stays there; another
    /// one stays on its line, or on the next one that is still in the log. A line without text is none.</summary>
    public void Set(IReadOnlyList<ChatViewLine> lines, uint fontSize, bool clear)
    {
        HoldTop();
        if (clear) Replace(lines, fontSize);
        else
        {
            size = fontSize;
            for (int i = 0; i < lines.Count; i++) Append(lines[i]);
        }
        Place();
    }

    // a view by the pixel that is not at the end stays on its line, whatever is added, taken away or laid out again
    void HoldTop()
    {
        if (ByPixel && up > 0 && held == null && FirstEntry < count) (held, heldAt) = (entries[FirstEntry], FirstOffset);
    }

    void Append(in ChatViewLine line)
    {
        if (string.IsNullOrEmpty(line.Html)) return;
        if (count == entries.Length) Array.Resize(ref entries, count * 2);
        var e = entries[count++] = new Entry { Html = line.Html, Kind = line.Kind };
        if (Lay == null || unlaid == count - 1 && unlaid > 0) { (unlaid, rows) = (count, 0); if (!atEnd) fromEnd++; return; }
        LayOut(e);
        rows += e.Laid.LineCount;
        if (!atEnd) fromEnd += e.Laid.LineCount;
    }

    void Replace(IReadOnlyList<ChatViewLine> lines, uint fontSize)
    {
        var (top, line) = Top();
        var old = entries;
        int oldCount = count, from = 0, kept = -1, keptOld = -1;
        if (ByPixel) top = held == null ? -1 : Array.IndexOf(old, held, 0, oldCount);
        bool same = size == fontSize;
        size = fontSize;
        entries = new Entry[Math.Max(64, lines.Count + 16)];
        count = 0;
        for (int i = 0; i < lines.Count; i++)
        {
            if (string.IsNullOrEmpty(lines[i].Html)) continue;
            int k = from;
            while (k < oldCount && (old[k].Kind != lines[i].Kind || old[k].Html != lines[i].Html)) k++;
            if (k == oldCount) { entries[count++] = new Entry { Html = lines[i].Html, Kind = lines[i].Kind }; continue; }
            if (!same) old[k].Laid = null;
            if (k >= top && kept < 0) (kept, keptOld) = (count, k);
            entries[count++] = old[k];
            from = k + 1;
        }
        (unlaid, rows) = (count, 0);
        if (ByPixel)
        {
            if (held == null) return;
            if (kept < 0) (held, up) = (null, 0);
            else if (keptOld != top) (held, heldAt) = (entries[kept], 0);
        }
        else if (kept < 0) atEnd = true;
        else if (!atEnd) Show(kept, same && keptOld == top ? line : 0);
    }

    void LayOut(Entry e)
    {
        if (e.Laid != null) return;
        string html = MessengerBrowser.ReplaceFontSize(size, e.Html);
        // a line ends with a break, which is where the next one starts and no row of its own
        if (html.EndsWith("<br>", StringComparison.OrdinalIgnoreCase)) html = html[..^4];
        e.Laid = Lay(html);
    }

    void LayNext()
    {
        var e = entries[--unlaid];
        LayOut(e);
        rows += e.Laid.LineCount;
    }

    /// <summary>Where the last row that is whole in sight ends.</summary>
    public double RowsEnd
    {
        get
        {
            double y = FirstOffset, end = 0;
            for (int i = FirstEntry; i < count && entries[i].Laid is { } laid; y += laid.Advance, i++)
                for (int line = 0; line < laid.LineCount; line++)
                {
                    double at = y + laid.TopOf(line) + laid.HeightOf(line);
                    if (at > room + RowSlack) return end;
                    end = at;
                }
            return room;
        }
    }

    // ---- the place

    int Rows => unlaid + rows;

    // the entry on top and its row there
    (int Entry, int Line) Top()
    {
        if (ByPixel) return (FirstEntry, 0);
        int left = fromEnd;
        for (int i = count - 1; i >= unlaid; i--)
        {
            int n = entries[i].Laid.LineCount;
            if (left <= n) return (i, n - left);
            left -= n;
        }
        return (Math.Max(0, unlaid - left), 0);
    }

    // the entry comes on top
    void Show(int entry, int line)
    {
        while (unlaid > entry && Lay != null) LayNext();
        int n = 0;
        for (int i = entry; i < count; i++) n += entries[i].Laid?.LineCount ?? 1;
        (fromEnd, atEnd) = (n - line, false);
    }

    // A line above that is not laid out yet counts as one row until it is. The thumb goes to a place in the list, so such a line
    // comes on top whole; the wheel and the arrows go up by rows, which are counted from the end.
    void ToRow(int row)
    {
        if (row < unlaid && Scroll.Dragging) Show(row, 0);
        else fromEnd = Rows - row;
        atEnd = false;
        Place();
    }

    public void ScrollToEnd()
    {
        if (AtEnd) return;
        (atEnd, up, held) = (true, 0, null);
        Place();
    }

    /// <summary>Places the lines again, after <see cref="Lay"/> was given.</summary>
    public void Refresh() => Place();

    /// <summary>The line comes to the lower end (with <see cref="ByPixel"/>).</summary>
    public void ScrollToEntry(int last)
    {
        if (Lay == null || !ByPixel) return;
        up = 0;
        for (int i = count - 1; i > last && i >= 0; i--)
        {
            while (unlaid > i) LayNext();
            up += entries[i].Laid.Advance;
        }
        Place();
    }

    /// <summary>Moves the lines down by <paramref name="pixels"/> (to older ones), up when negative. False when none of it was
    /// possible.</summary>
    public bool ScrollBy(double pixels)
    {
        double was = up;
        up = Math.Max(0, up + pixels);
        Place();
        return up != was;
    }

    // how many rows fit when the last one is whole
    int Fitting()
    {
        double used = 0;
        int n = 0;
        for (int i = count - 1; i >= 0; i--)
        {
            while (unlaid > i) LayNext();
            var laid = entries[i].Laid;
            for (int k = laid.LineCount - 1; k >= 0; k--)
            {
                used += n == 0 ? laid.HeightOf(k) : (k == laid.LineCount - 1 ? laid.Advance : laid.TopOf(k + 1)) - laid.TopOf(k);
                if (n > 0 && used > room) return n;
                n++;
            }
        }
        return n;
    }

    void Place()
    {
        if (Lay == null) return;
        if (ByPixel) PlaceByPixel();
        else
        {
            int fit = Fitting();
            if (atEnd || fromEnd <= fit) (atEnd, fromEnd) = (true, fit);
            // the rows under the top one are in sight
            int seen = rows;
            while (unlaid > 0 && seen < fromEnd) { LayNext(); seen = rows; }
            fromEnd = Math.Min(fromEnd, Rows);
            var (entry, line) = Top();
            (FirstEntry, FirstOffset) = count == 0 ? (0, 0) : (entry, line == 0 ? 0 : -entries[entry].Laid.TopOf(line));
            Sync(fit);
        }
        Changed?.Invoke();
    }

    void Sync(int fit)
    {
        syncing = true;
        Scroll.SetRows(Rows, Math.Max(1, fit));
        Scroll.MoveTo(Rows - fromEnd);
        syncing = false;
    }

    void PlaceByPixel()
    {
        double height = 0;
        int i = count;
        if (held != null)
        {
            int at = Array.IndexOf(entries, held, 0, count);
            for (int k = count - 1; k >= at; k--)
            {
                while (unlaid > k) LayNext();
                height += entries[k].Laid.Advance;
            }
            (up, held, height) = (Math.Max(0, heldAt + height - room), null, 0);
        }
        while (i > 0 && height < up + room)
        {
            i--;
            while (unlaid > i) LayNext();
            height += entries[i].Laid.Advance;
        }
        if (height < up + room) up = Math.Max(0, height - room);
        (FirstEntry, FirstOffset) = (i, height <= room && !FromBottom ? 0 : room - (height - up));
        double laid = 0;
        for (int k = unlaid; k < count; k++) laid += entries[k].Laid.Advance;
        Extent = unlaid < count ? laid / (count - unlaid) * count : 0;
    }

    /// <summary>Lays out some of the lines above.</summary>
    public void Advance()
    {
        if (!Pending) return;
        for (int i = 0; i < LaidPerAdvance && unlaid > 0; i++) LayNext();
        Sync(Scroll.ShownRows);
        (BarChanged ?? Changed)?.Invoke();
    }

    // ---- what is under a point, from the corner of the log's text

    // the entry there and where it starts, -1 beside the lines
    (int Entry, double Y) At(double y)
    {
        if (y < 0 || y >= room) return (-1, 0);
        double at = FirstOffset;
        for (int i = FirstEntry; i < count && at <= y; i++)
        {
            double next = at + entries[i].Laid.Advance;
            if (y < next) return (i, at);
            at = next;
        }
        return (-1, 0);
    }

    public string LinkAt(double x, double y) =>
        At(y) is var (entry, top) && entry >= 0 ? entries[entry].Laid.LinkAt((float)x, (float)(y - top)) : null;

    /// <summary>The whole paragraph a point is on, null under the last line.</summary>
    public string ParagraphAt(double y)
    {
        var (entry, top) = At(y);
        if (entry < 0) return null;
        var laid = entries[entry].Laid;
        int line = laid.LineAt((float)(y - top));
        if (line < 0) return "";
        string text = laid.Text;
        int from = Math.Min(laid.FirstChar(line), text.Length), to = from;
        while (from > 0 && text[from - 1] is not ('\n' or '\r')) from--;
        while (to < text.Length && text[to] is not ('\n' or '\r')) to++;
        return text[from..to];
    }
}
