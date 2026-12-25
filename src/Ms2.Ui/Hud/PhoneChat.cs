using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>What lies under a finger on the phone chat.</summary>
public enum PhoneChatPiece
{
    None, Line, Bubble, Panel, Plus, Tab, Log, Target, Field, Emoticon, Emotion, Row, List,
    PreviewImage, PreviewFavorite, PreviewClose, PreviewPush,
}

/// <summary>A part and which one of its kind (the tab, the row).</summary>
public readonly record struct PhoneChatHit(PhoneChatPiece Part, int Index = 0)
{
    // the record's own go through the enum's boxing comparer
    public bool Equals(PhoneChatHit o) => Part == o.Part && Index == o.Index;
    public override int GetHashCode() => (int)Part * 397 ^ Index;
}

/// <summary>What has to be drawn again.</summary>
[Flags]
public enum PhoneChatDirty
{
    None = 0, Closed = 1, Frame = 2, Tabs = 4, Log = 8, Input = 16, List = 32, Preview = 64, Feed = 128, FeedAlpha = 256, All = 511,
}

/// <summary>The list that is open over the window: one at a time.</summary>
public enum PhoneChatList { None, Plus, Targets, TabMenu, GroupMenu, Members }

/// <summary>A row of an open list.</summary>
public readonly record struct PhoneRow(string Label, string Detail = "", string Icon = "", bool On = true, object Color = null);

/// <summary>
/// Where the phone chat may stand, in the units of the stage it is drawn on. The closed line and the fading lines have their
/// places in the table of the touch controls; <paramref name="Room"/> is what the open window may use, <paramref name="KeyboardTop"/>
/// the upper edge of the phone's keyboard (0 without one) and <paramref name="Scale"/> the units of one pixel of a 512 dpi screen,
/// in which the sizes of <see cref="PhoneChatSizes"/> are given. <paramref name="LineOnLeft"/>: the closed line stands in the left half
/// of the screen, its button at the left end. A line or fading lines without a size have no room now and do not show.
/// </summary>
public readonly record struct PhoneChatPlaces(ChatRect Line, ChatRect Feed, ChatRect Room, double KeyboardTop, bool RightHanded, bool LineOnLeft, double Scale);

/// <summary>The sizes of the phone chat in pixels of a 512 dpi screen, where 141 are the 7 mm a finger needs.</summary>
public static class PhoneChatSizes
{
    public const double Finger = 141, Row = 144;
    // closed
    public const double BubbleW = 99, BubbleH = 93, Strip = 51, StripGap = 6, StripPad = 15, LineText = 34;
    public const double FeedStep = 44, FeedText = 34;
    // open
    public const double WindowW = 1255, WindowLeast = 900, Top = 260, Bottom = 952, KeyboardGap = 8, LeastH = 374;
    public const double Tab = 96, TabGap = 6, TabPad = 70, TabLeast = 200, TabStart = 154, TabText = 46, PlusX = 10;
    public const double LogX = 76, LogRight = 24, LogPad = 16, LogText = 40, ThumbX = 18, ThumbW = 44, ThumbLeast = 60;
    public const double Input = 120, InputGap = 4, Split = 523.6, TextPad = 24, TextH = 50, Edge = 6;
    public const double PreviewK = 3.6, PreviewW = 142 * PreviewK, PreviewH = 91 * PreviewK;
    public const double MenuW = 640, TargetsW = 760;
    public const double DragStart = 16;
    public const double LongPress = 0.5, FeedLife = 4, FeedFade = 0.8;
}

/// <summary>
/// The chat on a phone, without the engine: closed it is one line with the newest message and a button, open it is one window with
/// a strip of tabs, in which the tabs of every chat window and every group chat stand side by side. The controllers are those of
/// the windows on a monitor and know nothing of it: each talks to its page (<see cref="PhoneTalkPage"/>, <see cref="PhoneGroupPage"/>),
/// and what the player does goes back by the names of the callbacks of the original's movies.
/// </summary>
public sealed class PhoneChat : IDrawnWindow
{
    public const int FeedLines = 4;

    readonly struct Slot(PhoneChatPage page, int tab)
    {
        public readonly PhoneChatPage Page = page;
        public readonly int Tab = tab;
    }

    enum Command { NewTab, NewGroup, TabOptions, TabDelete, Members, Invite, Settings, Leave }

    PhoneChatPage[] pages = [];
    Slot[] strip = [];
    double[] tabX = [], tabW = [];
    Command[] commands = [];
    PhoneRow[] rows = [];
    int listTab;
    double stripAt, stripLength, listAt;
    PhoneChatDirty dirty;
    PhoneChatHit pressed;
    double pressX, pressY, lastX, lastY, held;
    bool moved, handled, settleLater, settling, membersLater, rowsStale;
    readonly string[] feedText = new string[FeedLines];
    readonly uint[] feedColor = new uint[FeedLines];
    readonly double[] feedAge = new double[FeedLines];

    // ---- what the canvas, the host and the HUD give

    public Action Changed { get; set; }
    /// <summary>A callback of the group chats' bar (<see cref="GroupMessengerBrowserController.OnCallback"/>).</summary>
    public Action<string, object[]> GroupReport;
    /// <summary>A tap on a link of a page's log.</summary>
    public Action<PhoneChatPage, string> LinkPressed;
    public Func<string, string> Translate;
    /// <summary>A label's width at the size of a tab's, in stage units.</summary>
    public Func<string, double> Measure;
    /// <summary>A press outside landed on a window that belongs to the chat (the emoticons, an invitation), so it stays open.</summary>
    public Func<bool> OutsideBelongs;
    /// <summary>The window's area changed: opened, closed or moved.</summary>
    public Action Resized;
    /// <summary>The chat window was opened.</summary>
    public event Action Opened;
    /// <summary>The chat window was closed.</summary>
    public event Action Closed;

    // ---- the state

    public bool IsOpen { get; private set; }
    public PhoneChatPage Shown { get; private set; }
    public PhoneChatPlaces Places { get; private set; }
    public int PageCount => pages.Length;
    public PhoneChatPage Page(int index) => pages[index];
    public PhoneChatList List { get; private set; }
    public PhoneChatHit Pressed => pressed;
    public bool Dirty => dirty != 0;
    /// <summary>The height the log's letters are given, in whole units as the controllers know them.</summary>
    public uint TextSize { get; private set; } = 27;

    /// <summary>The newest message and its colour (0xRRGGBB), "" before the first.</summary>
    public string Latest { get; private set; } = "";
    public uint LatestColor { get; private set; } = 0xFFFFFF;
    /// <summary>Whispers that came while no tab of the chat was in sight.</summary>
    public int Whispers { get; private set; }
    /// <summary>The number at the button: the whispers and the lines of the group chats nobody has seen.</summary>
    public int Unread
    {
        get
        {
            int n = Whispers;
            foreach (var p in pages) if (p is PhoneGroupPage g) n += g.Unread;
            return n;
        }
    }

    /// <summary>Lays a line of the log out at the width the window has.</summary>
    public Func<string, ILaidText> Lay
    {
        get => lay;
        set { lay = value; LayShown(); }
    }
    Func<string, ILaidText> lay;

    public void Mark(PhoneChatDirty what)
    {
        if ((what & PhoneChatDirty.List) != 0) rowsStale = true;
        if ((dirty & what) == what) return;
        bool first = dirty == 0;
        dirty |= what;
        if (first) Changed?.Invoke();
    }
    public void MarkAll() => Mark(PhoneChatDirty.All);
    public PhoneChatDirty TakeDirty() { var d = dirty; dirty = 0; return d; }
    public void Wake() => Changed?.Invoke();

    public string Localized(string key) => Translate?.Invoke(key) ?? key;
    // the original names these buttons in their tooltips only: the first line is the name
    string Named(string key) => ChatPlainText.FirstLine(Localized(key));

    // ---- the pages

    public PhoneTalkPage AddTalk(Action<string, object[]> report) => Add(new PhoneTalkPage(this) { Report = report });
    public PhoneGroupPage AddGroup(Action<string, object[]> report, Func<int> unread) =>
        Add(new PhoneGroupPage(this) { Report = report, CountUnread = unread });

    T Add<T>(T page) where T : PhoneChatPage
    {
        pages = [.. pages, page];
        page.Log.Room = LogRect.H;
        Shown ??= page;
        TabsMoved();
        return page;
    }

    public void Remove(PhoneChatPage page)
    {
        int at = Array.IndexOf(pages, page);
        if (at < 0) return;
        pages = [.. pages[..at], .. pages[(at + 1)..]];
        page.Log.Lay = null;
        if (Shown == page)
        {
            CloseList();
            Shown = null;
            if (pages.Length > 0) Show(pages[Math.Max(0, at - 1)]);
            else Close();
        }
        TabsMoved();
        Mark(PhoneChatDirty.All);
    }

    // ---- open and closed

    public void Open()
    {
        if (IsOpen || Shown == null) return;
        IsOpen = true;
        SeeWhispers();
        LayShown();
        Shown.Log.ScrollToEnd();
        Mark(PhoneChatDirty.All);
        Resized?.Invoke();
        Opened?.Invoke();
        Settle();
    }

    public void OpenOn(PhoneChatPage page)
    {
        Show(page);
        Open();
    }

    public void Close()
    {
        if (!IsOpen) return;
        CloseList();
        foreach (var p in pages) p.Field?.Focus(false);
        Shown?.CloseEmoticonPreview();
        IsOpen = false;
        LayShown();
        Mark(PhoneChatDirty.All);
        Resized?.Invoke();
        Closed?.Invoke();
        Settle();
    }

    /// <summary>Shows a page in the window, which may be closed.</summary>
    public void Show(PhoneChatPage page)
    {
        if (page == null || page == Shown || Array.IndexOf(pages, page) < 0) return;
        CloseList();
        Shown?.Field?.Focus(false);
        Shown = page;
        SeeWhispers();
        LayShown();
        KeepTabInSight();
        Mark(PhoneChatDirty.All);
        Settle();
    }

    void SeeWhispers()
    {
        if (!IsOpen || Shown is not PhoneTalkPage || Whispers == 0) return;
        Whispers = 0;
        Mark(PhoneChatDirty.Closed);
    }

    // only the log in sight is laid out
    void LayShown()
    {
        foreach (var p in pages)
        {
            p.Log.Lay = p.Shown ? lay : null;
            if (p.Shown) p.Log.Refresh();
        }
    }

    // ---- what comes in

    /// <summary>The newest message of the chat, for the closed line.</summary>
    public void SetLatest(string html)
    {
        (Latest, LatestColor) = ChatPlainText.Read(html);
        Mark(PhoneChatDirty.Closed);
    }

    public void SetLatest(string text, uint color)
    {
        (Latest, LatestColor) = (text, color);
        Mark(PhoneChatDirty.Closed);
    }

    public void WhisperCame()
    {
        if (IsOpen && Shown is PhoneTalkPage) return;
        Whispers++;
        Mark(PhoneChatDirty.Closed);
    }

    /// <summary>A line of exp, mesos or loot: it stands in the open for some seconds and stays in the log.</summary>
    public void AddFeed(string html)
    {
        for (int i = 0; i < FeedLines - 1; i++) (feedText[i], feedColor[i], feedAge[i]) = (feedText[i + 1], feedColor[i + 1], feedAge[i + 1]);
        (feedText[^1], feedColor[^1]) = ChatPlainText.Read(html);
        feedAge[^1] = 0;
        Mark(PhoneChatDirty.Feed);
        Changed?.Invoke();
    }

    /// <summary>A fading line, 0 the oldest place; null when it has gone.</summary>
    public string FeedText(int index) => feedText[index];
    public uint FeedColor(int index) => feedColor[index];
    public double FeedAlpha(int index) =>
        feedText[index] == null ? 0 : Math.Clamp((PhoneChatSizes.FeedLife - feedAge[index]) / PhoneChatSizes.FeedFade, 0, 1);
    /// <summary>The open window tells the same in its log.</summary>
    public bool FeedShown => !IsOpen;

    // ---- the group chats' windows follow the tabs

    public void SettleLater()
    {
        if (settling) return;
        settleLater = true;
        Changed?.Invoke();
    }

    internal void HeaderCame(PhoneGroupPage page)
    {
        if (List == PhoneChatList.Members && Shown == page) membersLater = true;
        SettleLater();
    }

    /// <summary>
    /// A group chat's window is shown or minimized by its controller, which counts the lines that come to a minimized one: the
    /// page in sight is the shown one and every other is minimized.
    /// </summary>
    void Settle()
    {
        if (settling) { settleLater = true; return; }
        (settling, settleLater) = (true, false);
        foreach (var p in pages)
        {
            if (p is not PhoneGroupPage { HasHeader: true } g || g.Header.Minimized == !g.Shown) continue;
            if (g.Shown) GroupReport?.Invoke("OnToggleDialog", [g.Header.Name]);
            else g.Send("OnHideDialog");
        }
        settling = false;
        foreach (var p in pages)
            if (p is PhoneGroupPage g && g.ReadUnread()) Mark(PhoneChatDirty.Tabs | PhoneChatDirty.Closed);
    }

    // ---- the places

    public void Place(in PhoneChatPlaces places)
    {
        var was = Places;
        if (was.Line == places.Line && was.Feed == places.Feed && was.Room == places.Room && was.KeyboardTop == places.KeyboardTop
            && was.RightHanded == places.RightHanded && was.LineOnLeft == places.LineOnLeft && was.Scale == places.Scale) return;
        Places = places;
        double width = LogRect.W;
        bool scaled = was.Scale != places.Scale;
        Layout();
        if (scaled)
        {
            TextSize = (uint)Math.Max(1, Math.Round(PhoneChatSizes.LogText * places.Scale));
            foreach (var p in pages) p.Log.Again(TextSize);
        }
        else if (width != LogRect.W) foreach (var p in pages) p.Log.Again();
        foreach (var p in pages) p.PlaceField();
        MeasureTabs();
        KeepTabInSight();
        PlaceList();
        Mark(PhoneChatDirty.All);
        Resized?.Invoke();
    }

    public ChatRect LineRect { get; private set; }
    public ChatRect StripRect { get; private set; }
    public ChatRect BubbleRect { get; private set; }
    public ChatRect BubbleDrawn { get; private set; }
    public ChatRect WindowRect { get; private set; }
    public ChatRect PanelRect { get; private set; }
    public ChatRect PlusRect { get; private set; }
    public ChatRect TabsRect { get; private set; }
    public ChatRect LogRect { get; private set; }
    public ChatRect InputRect { get; private set; }
    public ChatRect TargetRect { get; private set; }
    public ChatRect FieldRect { get; private set; }
    public ChatRect TextRect { get; private set; }
    public ChatRect EmoticonRect { get; private set; }

    /// <summary>The emoticon button is there; without it the typed line takes its place.</summary>
    public bool EmoticonOffered
    {
        get => emoticonOffered;
        set { if (emoticonOffered != value) { emoticonOffered = value; Layout(); } }
    }
    bool emoticonOffered = true;
    public ChatRect EmotionRect { get; private set; }
    public ChatRect PreviewRect { get; private set; }
    public ChatRect ListRect { get; private set; }

    void Layout()
    {
        double s = Places.Scale;
        var line = Places.Line;
        double finger = Math.Min(PhoneChatSizes.Finger * s, line.H);
        LineRect = line;
        bool leftEnd = Places.LineOnLeft;      // the button is at the line's outer end
        BubbleRect = new(leftEnd ? line.X : line.Right - finger, line.Y + (line.H - finger) / 2, finger, finger);
        double bw = PhoneChatSizes.BubbleW * s, bh = PhoneChatSizes.BubbleH * s, sh = PhoneChatSizes.Strip * s, gap = PhoneChatSizes.StripGap * s;
        if (line.W <= 0) bw = bh = sh = 0;
        BubbleDrawn = new(leftEnd ? line.X : line.Right - bw, line.Y + (line.H - bh) / 2, bw, bh);
        StripRect = new(leftEnd ? line.X + bw + gap : line.X, line.Y + (line.H - sh) / 2, Math.Max(0, line.W - bw - gap), sh);

        var room = Places.Room;
        double top = Math.Max(room.Y, PhoneChatSizes.Top * s), bottom = PhoneChatSizes.Bottom * s;
        if (room.H > 0) bottom = Math.Min(bottom, room.Bottom);
        if (Places.KeyboardTop > 0) bottom = Math.Min(bottom, Places.KeyboardTop - PhoneChatSizes.KeyboardGap * s);
        if (bottom - top < PhoneChatSizes.LeastH * s) top = Math.Max(0, bottom - PhoneChatSizes.LeastH * s);
        // the button closes the window; where it stands on the window's side (left-handed, or a line on the left) the window ends beside it
        double left = room.X, right = room.Right;
        if (line.W > 0 && BubbleRect.Y < bottom && BubbleRect.Bottom > top)
        {
            double from = leftEnd ? Math.Max(left, BubbleRect.Right) : left, to = leftEnd ? right : Math.Min(right, BubbleRect.X);
            // a button in the middle of the window's room leaves too little beside it: the window begins under the button
            if (to - from < PhoneChatSizes.WindowLeast * s && bottom - BubbleRect.Bottom >= PhoneChatSizes.LeastH * s) top = BubbleRect.Bottom;
            else (left, right) = (from, to);
        }
        double w = Math.Min(PhoneChatSizes.WindowW * s, right - left), x = Places.RightHanded ? left : right - w;
        double row = PhoneChatSizes.Row * s, input = bottom - PhoneChatSizes.Input * s;
        WindowRect = new(x, top, w, bottom - top);
        PanelRect = new(x, top + row, w, input - PhoneChatSizes.InputGap * s - top - row);
        PlusRect = new(x, top, row, row);
        TabsRect = new(x + PhoneChatSizes.TabStart * s, top, w - PhoneChatSizes.TabStart * s, row);
        LogRect = new(x + PhoneChatSizes.LogX * s, PanelRect.Y + PhoneChatSizes.LogPad * s,
            w - (PhoneChatSizes.LogX + PhoneChatSizes.LogRight) * s, PanelRect.H - 2 * PhoneChatSizes.LogPad * s);
        InputRect = new(x, input, w, PhoneChatSizes.Input * s);
        // the row is lower than a finger needs; what is missing reaches up, a keyboard may be below
        double fy = bottom - row;
        EmotionRect = new(x + w - PhoneChatSizes.Edge * s - row, fy, row, row);
        double emoticon = EmoticonOffered ? row : 0;
        EmoticonRect = new(EmotionRect.X - emoticon, fy, emoticon, row);
        TargetRect = new(x, fy, PhoneChatSizes.Split * s, row);
        FieldRect = new(TargetRect.Right, fy, EmoticonRect.X - TargetRect.Right, row);
        TextRect = new(FieldRect.X + PhoneChatSizes.TextPad * s, input + (PhoneChatSizes.Input - PhoneChatSizes.TextH) / 2 * s,
            FieldRect.W - 1.5 * PhoneChatSizes.TextPad * s, PhoneChatSizes.TextH * s);
        double pw = PhoneChatSizes.PreviewW * s, ph = PhoneChatSizes.PreviewH * s, pad = PhoneChatSizes.LogPad * s;
        PreviewRect = new(x + w - pw - pad, Math.Max(top, PanelRect.Bottom - ph - pad), pw, ph);
        foreach (var p in pages) p.Log.Room = LogRect.H;
    }

    /// <summary>The part of the log's bar that stands for the lines in sight; no height when all are.</summary>
    public ChatRect ThumbRect
    {
        get
        {
            if (Shown?.Log is not { } log || log.Extent <= LogRect.H) return default;
            double s = Places.Scale, h = Math.Max(PhoneChatSizes.ThumbLeast * s, LogRect.H * LogRect.H / log.Extent);
            double at = log.FromEnd / Math.Max(1, log.Extent - LogRect.H);
            return new(PanelRect.X + PhoneChatSizes.ThumbX * s, LogRect.Bottom - h - Math.Clamp(at, 0, 1) * (LogRect.H - h), PhoneChatSizes.ThumbW * s, h);
        }
    }

    // ---- the tabs

    public int TabCount => strip.Length;
    public string TabLabel(int index) => strip[index].Page.ShownLabel(strip[index].Tab);
    public bool TabMarked(int index) => index != SelectedTab && strip[index].Page.Marked(strip[index].Tab);
    /// <summary>How many lines of a group chat are unread; 0 for the other tabs, which only know that there are new ones.</summary>
    public int TabUnread(int index) => strip[index].Page is PhoneGroupPage g ? g.Unread : 0;
    /// <summary>For checks: a line came into a tab that is not looked at, or was read.</summary>
    public void MarkTabScripted(int index, bool on) { strip[index].Page.MarkScripted(strip[index].Tab, on); Mark(PhoneChatDirty.Tabs); }
    public bool IsGroupTab(int index) => strip[index].Page is PhoneGroupPage;
    public int SelectedTab => Shown == null ? -1 : IndexOf(Shown, Shown.ChosenTab);

    int IndexOf(PhoneChatPage page, int tab)
    {
        for (int i = 0; i < strip.Length; i++) if (strip[i].Page == page && strip[i].Tab == tab) return i;
        return -1;
    }

    /// <summary>A tab as it is drawn; it may lie beside <see cref="TabsRect"/>. A finger has the whole row's height.</summary>
    public ChatRect TabRect(int index)
    {
        double s = Places.Scale;
        return new(TabsRect.X + tabX[index] - stripAt, TabsRect.Bottom - PhoneChatSizes.Tab * s, tabW[index], PhoneChatSizes.Tab * s);
    }

    /// <summary>Where a finger finds a tab: the whole height of the row, and the gap to the next one.</summary>
    public ChatRect TabTouch(int index)
    {
        var r = TabRect(index);
        double from = Math.Max(r.X, TabsRect.X), to = Math.Min(r.Right + PhoneChatSizes.TabGap * Places.Scale, TabsRect.Right);
        return to <= from ? default : new(from, TabsRect.Y, to - from, TabsRect.H);
    }

    /// <summary>Tabs came, went or have another name.</summary>
    internal void TabsMoved()
    {
        int n = 0;
        // the chat's own tabs first, then the group chats
        foreach (var p in pages) n += p.TabCount;
        strip = new Slot[n];
        n = 0;
        foreach (var p in pages) if (p is PhoneTalkPage) for (int t = 0; t < p.TabCount; t++) strip[n++] = new Slot(p, t);
        foreach (var p in pages) if (p is PhoneGroupPage) strip[n++] = new Slot(p, 0);
        MeasureTabs();
        KeepTabInSight();
        Mark(PhoneChatDirty.Tabs);
    }

    /// <summary>The letters changed.</summary>
    public void MeasureTabs()
    {
        double s = Places.Scale, x = 0;
        (tabX, tabW) = (new double[strip.Length], new double[strip.Length]);
        for (int i = 0; i < strip.Length; i++)
        {
            double w = Math.Max(PhoneChatSizes.TabLeast * s, (Measure?.Invoke(TabLabel(i)) ?? 0) + PhoneChatSizes.TabPad * s);
            (tabX[i], tabW[i]) = (x, w);
            x += w + PhoneChatSizes.TabGap * s;
        }
        stripLength = Math.Max(0, x - PhoneChatSizes.TabGap * s);
        MoveStrip(0);
    }

    void MoveStrip(double by)
    {
        double at = Math.Clamp(stripAt + by, 0, Math.Max(0, stripLength - TabsRect.W));
        if (at == stripAt) return;
        stripAt = at;
        Mark(PhoneChatDirty.Tabs);
    }

    void KeepTabInSight()
    {
        int i = SelectedTab;
        if (i < 0 || TabsRect.W <= 0) return;
        if (tabX[i] < stripAt) MoveStrip(tabX[i] - stripAt);
        else if (tabX[i] + tabW[i] > stripAt + TabsRect.W) MoveStrip(Math.Min(tabX[i], tabX[i] + tabW[i] - TabsRect.W) - stripAt);
    }

    public void SelectTab(int index)
    {
        if (index < 0 || index >= strip.Length) return;
        var slot = strip[index];
        Show(slot.Page);
        slot.Page.Choose(slot.Tab);
        KeepTabInSight();
        Mark(PhoneChatDirty.Tabs);
    }

    // ---- the lists

    public int RowCount { get { FillRows(); return rows.Length; } }
    public PhoneRow Row(int index) { FillRows(); return rows[index]; }
    public bool RowChosen(int index) => List == PhoneChatList.Targets && Shown is PhoneTalkPage t && t.SelectedTarget == index;
    public ChatRect RowRect(int index)
    {
        double h = PhoneChatSizes.Row * Places.Scale;
        return new(ListRect.X, ListRect.Y + index * h - listAt, ListRect.W, h);
    }

    void FillRows()
    {
        if (!rowsStale) return;
        rowsStale = false;
        switch (List)
        {
            case PhoneChatList.Targets when Shown is PhoneTalkPage talk:
                rows = new PhoneRow[talk.TargetCount];
                for (int i = 0; i < rows.Length; i++)
                {
                    ref readonly var t = ref talk.Target(i);
                    rows[i] = new(t.Label, t.Priced ? t.Price.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) : "", t.Icon ?? ChatHtml.MegaphoneOf(t.Frame), Color: t.Color);
                }
                break;
            case PhoneChatList.Members when Shown is PhoneGroupPage group:
                rows = new PhoneRow[group.MemberCount];
                for (int i = 0; i < rows.Length; i++)
                {
                    ref readonly var m = ref group.Member(i);
                    rows[i] = new(m.Name, m.LevelAndJob, m.Icon, m.Joined);
                }
                break;
            case PhoneChatList.None:
                rows = [];
                break;
            default:
                rows = new PhoneRow[commands.Length];
                for (int i = 0; i < rows.Length; i++) rows[i] = new(CommandName(commands[i]));
                break;
        }
    }

    string CommandName(Command c) => c switch
    {
        Command.NewTab => Named("$s_tooltip_messenger_add_tab"),
        Command.NewGroup => Named("$s_groupmessenger_start_groupchat"),
        Command.TabOptions => Localized("$messenger_tab_setting"),
        Command.TabDelete => Localized("$messenger_tab_delete"),
        Command.Members => Named("$s_groupmessenger_show_userlist"),
        Command.Invite => Localized("$s_invitegroup_title"),
        Command.Settings => Named("$s_groupmessenger_config"),
        _ => Named("$s_groupmessenger_exit"),
    };

    void OpenList(PhoneChatList list, int tab = 0)
    {
        CloseList();
        commands = list switch
        {
            PhoneChatList.Plus => CanAddTab() ? [Command.NewTab, Command.NewGroup] : [Command.NewGroup],
            PhoneChatList.TabMenu => Shown is PhoneTalkPage t && t.Closes(t.SelectedTab) ? [Command.TabOptions, Command.TabDelete] : [Command.TabOptions],
            PhoneChatList.GroupMenu => [Command.Members, Command.Invite, Command.Settings, Command.Leave],
            _ => [],
        };
        bool log = LogShown;
        (List, listTab, listAt, rowsStale) = (list, tab, 0, true);
        PlaceList();
        Mark(PhoneChatDirty.List | PhoneChatDirty.Input);
        if (LogShown != log) Mark(PhoneChatDirty.Log);
        if (list == PhoneChatList.Members)
        {
            Shown.Send("OnShowUserList");
            membersLater = false;
            Shown.Send("OnBuildScrollingList");
            PlaceList();
        }
    }

    bool CanAddTab()
    {
        foreach (var p in pages) if (p is PhoneTalkPage { Additive: true }) return true;
        return false;
    }

    /// <summary>Whether the lines are drawn: the list of a group's members lies over all of them, and its
    /// ground lets them through.</summary>
    public bool LogShown => IsOpen && List != PhoneChatList.Members;

    public void CloseList()
    {
        if (List == PhoneChatList.None) return;
        bool members = List == PhoneChatList.Members;
        (List, listAt, rowsStale, ListRect) = (PhoneChatList.None, 0, true, default);
        Mark(PhoneChatDirty.List | PhoneChatDirty.Input | (members ? PhoneChatDirty.Log : PhoneChatDirty.None));
        if (members) Shown?.Send("OnHideUserList");
    }

    void PlaceList()
    {
        if (List == PhoneChatList.None) return;
        double s = Places.Scale, under = PanelRect.Y, h = RowCount * PhoneChatSizes.Row * s;
        double left = WindowRect.X, right = WindowRect.Right;
        switch (List)
        {
            case PhoneChatList.Members:
                ListRect = new(left, under, WindowRect.W, InputRect.Y - under);
                break;
            case PhoneChatList.Targets:
                double room = Math.Min(h, InputRect.Y - WindowRect.Y);
                ListRect = new(left, InputRect.Y - room, Math.Min(PhoneChatSizes.TargetsW * s, WindowRect.W), room);
                break;
            default:
                double w = Math.Min(PhoneChatSizes.MenuW * s, WindowRect.W);
                double x = List == PhoneChatList.Plus || listTab >= strip.Length ? left : TabRect(listTab).X;
                // all its rows are seen: it may reach under the window, and up over the tabs where a keyboard is below
                double end = Places.KeyboardTop > 0 ? Places.KeyboardTop - PhoneChatSizes.KeyboardGap * s : Math.Max(WindowRect.Bottom, Places.Room.Bottom);
                double y = Math.Max(Math.Min(Places.Room.Y, WindowRect.Y), Math.Min(under, end - h));
                ListRect = new(Math.Clamp(x, left, right - w), y, w, Math.Min(h, end - y));
                break;
        }
        MoveList(0);
    }

    void MoveList(double by)
    {
        double at = Math.Clamp(listAt + by, 0, Math.Max(0, RowCount * PhoneChatSizes.Row * Places.Scale - ListRect.H));
        if (at == listAt) return;
        listAt = at;
        Mark(PhoneChatDirty.List);
    }

    void ChooseRow(int index)
    {
        if (index < 0 || index >= RowCount) return;
        switch (List)
        {
            case PhoneChatList.Targets:
                var talk = Shown as PhoneTalkPage;
                CloseList();
                talk?.ChooseTarget(index);
                return;
            case PhoneChatList.Members:
                if (Shown is PhoneGroupPage group) group.Send("OnPopupMenu", group.Member(index).Name, pressX, pressY);
                return;
        }
        var command = commands[index];
        CloseList();
        switch (command)
        {
            case Command.NewTab: AddTab(); break;
            case Command.NewGroup: GroupReport?.Invoke("OnCreateDefaultGroupMessenger", []); break;
            case Command.TabOptions: Shown.Send("eventTabMenu", 0); break;
            case Command.TabDelete: Shown.Send("eventTabMenu", 1); break;
            case Command.Members: OpenList(PhoneChatList.Members); break;
            case Command.Invite: Shown.Send("OnShowInviteDialog"); break;
            case Command.Settings: Shown.Send("OnShowConfigDialog"); break;
            case Command.Leave: Shown.Send("OnLeaveGroupMessenger"); break;
        }
    }

    void AddTab()
    {
        var talk = Shown as PhoneTalkPage;
        if (talk is not { Additive: true })
            foreach (var p in pages) if (p is PhoneTalkPage { Additive: true } t) { talk = t; break; }
        if (talk == null) return;
        Show(talk);
        talk.Send("eventAdditiveTab");
    }

    // the open tab's own menu
    void OpenTabMenu(int index)
    {
        SelectTab(index);
        OpenList(Shown is PhoneGroupPage ? PhoneChatList.GroupMenu : PhoneChatList.TabMenu, index);
    }

    // ---- the finger

    public PhoneChatHit HitTest(double x, double y)
    {
        if (!IsOpen) return BubbleRect.Has(x, y) ? new(PhoneChatPiece.Bubble) : LineRect.Has(x, y) ? new(PhoneChatPiece.Line) : default;
        if (List != PhoneChatList.None && ListRect.Has(x, y))
        {
            int row = (int)((y - ListRect.Y + listAt) / (PhoneChatSizes.Row * Places.Scale));
            return row < RowCount ? new(PhoneChatPiece.Row, row) : new(PhoneChatPiece.List);
        }
        if (Shown is { EmoticonPreviewOpen: true } && PreviewRect.Has(x, y))
        {
            double f = PhoneChatSizes.Finger * Places.Scale;
            bool left = x < PreviewRect.X + f, right = x >= PreviewRect.Right - f, upper = y < PreviewRect.Y + f;
            return new(left && upper ? PhoneChatPiece.PreviewFavorite : right && upper ? PhoneChatPiece.PreviewClose
                : right ? PhoneChatPiece.PreviewPush : PhoneChatPiece.PreviewImage);
        }
        if (WindowRect.Has(x, y))
        {
            if (PlusRect.Has(x, y)) return new(PhoneChatPiece.Plus);
            if (TabsRect.Has(x, y))
                for (int i = 0; i < strip.Length; i++) if (TabTouch(i).Has(x, y)) return new(PhoneChatPiece.Tab, i);
            if (TargetRect.Has(x, y)) return new(PhoneChatPiece.Target);
            if (FieldRect.Has(x, y)) return new(PhoneChatPiece.Field);
            if (EmoticonRect.Has(x, y)) return new(PhoneChatPiece.Emoticon);
            if (EmotionRect.Has(x, y)) return new(PhoneChatPiece.Emotion);
            return new(PanelRect.Has(x, y) ? PhoneChatPiece.Log : PhoneChatPiece.Panel);
        }
        return BubbleRect.Has(x, y) ? new(PhoneChatPiece.Bubble) : default;
    }

    static readonly PressSounds PartSounds = PressSounds.Of(
        (PhoneChatPiece.None, "no part"), (PhoneChatPiece.Panel, "the window's picture"), (PhoneChatPiece.Log, "a text"), (PhoneChatPiece.Field, "a text field"),
        (PhoneChatPiece.List, "the list's ground"), (PhoneChatPiece.Line, "a text"));
    public PressSounds Sounds => PartSounds;
    public string PressSound(double x, double y) => PartSounds[(int)HitTest(x, y).Part];

    public bool Pressing => pressed.Part != PhoneChatPiece.None;
    /// <summary>Time matters: a finger is held, lines fade, or a group chat's window has to follow its tab.</summary>
    public bool Counting => settleLater || membersLater || Pressing && !moved && !handled && pressed.Part is PhoneChatPiece.Tab or PhoneChatPiece.Log || feedText[^1] != null
        || Shown?.Field?.Dragging == true;

    /// <summary>What became of the last press, for a test's message.</summary>
    public string PressState => $"{pressed.Part} {pressed.Index}, held {held:0.00} s, moved {moved}, handled {handled}";

    public void MouseMove(double x, double y)
    {
        if (Pressing)
        {
            if (!moved && Math.Max(Math.Abs(x - pressX), Math.Abs(y - pressY)) > PhoneChatSizes.DragStart * Places.Scale)
            {
                moved = true;
                (lastX, lastY) = (pressX, pressY);
                MarkPart(pressed.Part);
            }
            if (moved && !handled)
                switch (pressed.Part)
                {
                    case PhoneChatPiece.Tab: MoveStrip(lastX - x); break;
                    case PhoneChatPiece.Log: Shown?.Log.ScrollBy(y - lastY); TellScroll(); break;
                    case PhoneChatPiece.Row or PhoneChatPiece.List: MoveList(lastY - y); break;
                }
            if (pressed.Part == PhoneChatPiece.Field) Shown?.Field?.Drag(x - TextRect.X);
        }
        (lastX, lastY) = (x, y);
    }

    void TellScroll() => (Shown as PhoneGroupPage)?.TellScroll();

    public void MouseGone() { }

    public void MouseDown(double x, double y)
    {
        var h = HitTest(x, y);
        (pressX, pressY, lastX, lastY, held, moved, handled) = (x, y, x, y, 0, false, false);
        if (List != PhoneChatList.None && h.Part is not (PhoneChatPiece.Row or PhoneChatPiece.List))
        {
            // beside an open list a finger closes it and does no more, unless it goes to a tab or starts to type
            CloseList();
            if (h.Part is not (PhoneChatPiece.Tab or PhoneChatPiece.Field)) { h = new(PhoneChatPiece.Panel); }
        }
        pressed = h;
        MarkPart(h.Part);
        if (h.Part != PhoneChatPiece.Field || Shown?.Field is not { } field) return;
        field.Focus(true);
        field.Press(x - TextRect.X, false, (uint)Environment.TickCount);
    }

    void MarkPart(PhoneChatPiece part)
    {
        var what = part switch
        {
            PhoneChatPiece.Line or PhoneChatPiece.Bubble => PhoneChatDirty.Closed,
            PhoneChatPiece.Plus or PhoneChatPiece.Tab => PhoneChatDirty.Tabs,
            PhoneChatPiece.Target or PhoneChatPiece.Emoticon or PhoneChatPiece.Emotion => PhoneChatDirty.Input,
            PhoneChatPiece.Row => PhoneChatDirty.List,
            PhoneChatPiece.PreviewImage or PhoneChatPiece.PreviewFavorite or PhoneChatPiece.PreviewClose or PhoneChatPiece.PreviewPush => PhoneChatDirty.Preview,
            _ => PhoneChatDirty.None,
        };
        if (what != 0) Mark(what);
    }

    /// <summary>A part is drawn as held down.</summary>
    public bool Down(PhoneChatPiece part, int index = 0) => !moved && pressed.Part == part && pressed.Index == index;

    public void MouseUp(double x, double y, bool shift)
    {
        var from = pressed;
        pressed = default;
        MarkPart(from.Part);
        Shown?.Field?.Release();
        if (from.Part == PhoneChatPiece.None || moved || handled || !HitTest(x, y).Equals(from)) return;
        Tap(from, x, y);
    }

    void Tap(PhoneChatHit hit, double x, double y)
    {
        switch (hit.Part)
        {
            case PhoneChatPiece.Line: Open(); break;
            case PhoneChatPiece.Bubble: if (IsOpen) Close(); else Open(); break;
            case PhoneChatPiece.Plus: OpenList(PhoneChatList.Plus); break;
            case PhoneChatPiece.Tab: if (hit.Index == SelectedTab) OpenTabMenu(hit.Index); else SelectTab(hit.Index); break;
            case PhoneChatPiece.Log: TapLink(LinkAt(x, y)); break;
            case PhoneChatPiece.Target when Shown is PhoneTalkPage: Shown.Send("eventPressSubjectTab"); OpenList(PhoneChatList.Targets); break;
            case PhoneChatPiece.Target when Shown is PhoneGroupPage: OpenList(PhoneChatList.GroupMenu, SelectedTab); break;
            case PhoneChatPiece.Emoticon: Shown?.Send("eventChatEmoticonOpen"); break;
            case PhoneChatPiece.Emotion: Talk()?.Send("eventEmotion"); break;
            case PhoneChatPiece.Row: ChooseRow(hit.Index); break;
            case PhoneChatPiece.PreviewImage or PhoneChatPiece.PreviewPush: Shown.PushEmoticon(); break;
            case PhoneChatPiece.PreviewFavorite: Shown.ToggleFavorite(); break;
            case PhoneChatPiece.PreviewClose: Shown.CloseEmoticonPreview(); break;
        }
    }

    /// <summary>The strength of the ground behind the lines, 0 to 1: the option of the chat's tab. A group chat's tab follows the
    /// chat's too. A group chat keeps a value of its own, 100 until the player moves it (uigroupmessenger.cpp:283), which the
    /// original's window never shows; taken here it made the ground solid.</summary>
    public double GroundAlpha => Talk()?.Alpha ?? 0.5;

    // the emotions belong to the chat's window, a group chat has none
    PhoneTalkPage Talk()
    {
        if (Shown is PhoneTalkPage t) return t;
        foreach (var p in pages) if (p is PhoneTalkPage first) return first;
        return null;
    }

    public string LinkAt(double x, double y)
    {
        if (Shown == null || !LogRect.Has(x, y)) return null;
        string link = Shown.Log.LinkAt(x - LogRect.X, y - LogRect.Y);
        return link != null && link.StartsWith("event:", StringComparison.Ordinal) ? link["event:".Length..] : link;
    }

    void TapLink(string link)
    {
        if (string.IsNullOrEmpty(link)) return;
        if (Shown is PhoneGroupPage && link.StartsWith(PhoneGroupPage.NameLink, StringComparison.Ordinal))
            Shown.Send("OnPopupMenu", link[PhoneGroupPage.NameLink.Length..], pressX, pressY);
        else LinkPressed?.Invoke(Shown, link);
    }

    public void RightDown(double x, double y) { }
    public void RightUp(double x, double y) => Held(HitTest(x, y), x, y);

    // a finger that stays does what the right button does on a monitor
    void Held(PhoneChatHit hit, double x, double y)
    {
        switch (hit.Part)
        {
            case PhoneChatPiece.Tab: OpenTabMenu(hit.Index); break;
            case PhoneChatPiece.Log when Shown is PhoneTalkPage talk: talk.LogRightClicked?.Invoke(x, y, LinkAt(x, y)); break;
        }
    }

    public bool Wheel(double x, double y, int notches)
    {
        double by = notches * PhoneChatSizes.Row * Places.Scale;
        switch (HitTest(x, y).Part)
        {
            case PhoneChatPiece.Log: Shown.Log.ScrollBy(by); TellScroll(); return true;
            case PhoneChatPiece.Row or PhoneChatPiece.List: MoveList(-by); return true;
            case PhoneChatPiece.Tab: MoveStrip(-by); return true;
            default: return false;
        }
    }

    /// <summary>A finger beside the chat: it ends the typing first, which lowers the keyboard, and then folds the window.</summary>
    public void PressedOutside()
    {
        if (!IsOpen) return;
        CloseList();
        if (Shown?.InputFocused == true) { Shown.Field.Focus(false); return; }
        if (OutsideBelongs?.Invoke() != true) Close();
    }

    public void Advance(double dt)
    {
        if (membersLater)
        {
            membersLater = false;
            if (List == PhoneChatList.Members) { Shown.Send("OnBuildScrollingList"); PlaceList(); }
        }
        if (settleLater) Settle();
        if (Pressing && !moved && !handled && pressed.Part is PhoneChatPiece.Tab or PhoneChatPiece.Log && (held += dt) >= PhoneChatSizes.LongPress)
        {
            handled = true;
            Held(pressed, pressX, pressY);
        }
        if (feedText[^1] == null) return;
        for (int i = 0; i < FeedLines; i++)
        {
            if (feedText[i] == null) continue;
            feedAge[i] += dt;
            if (feedAge[i] >= PhoneChatSizes.FeedLife) { feedText[i] = null; Mark(PhoneChatDirty.Feed); }
            else if (feedAge[i] > PhoneChatSizes.FeedLife - PhoneChatSizes.FeedFade) Mark(PhoneChatDirty.FeedAlpha);
        }
    }
}
