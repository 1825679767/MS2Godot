using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>
/// The quest tracker in the compact panel of a phone (<see cref="CompactPanel"/>). Folded it is a strip: one quest's title and its
/// current goal. A tap on it opens the list, which is drawn as on a computer but shows whole quests only, as many as there is room
/// for, with a page bar of its own. A finger that rests on a quest shows its close button; every area for a finger is at least
/// <see cref="Touch"/> high and wide, also where less is drawn.
/// </summary>
public sealed partial class NativeQuestGuide
{
    /// <summary>7 mm on a phone's screen, at the scale the panel is drawn there.</summary>
    public const double Touch = 66;
    /// <summary>The strip's accent line, its text's place and width, and how many lines the goal may take.</summary>
    public const double AccentWidth = 3, StripTextX = 12, StripTextWidth = 276;
    public const int StripGoalLines = 2;
    /// <summary>How long the strip shows a goal that is new or done.</summary>
    public const double NewsMs = 4000;
    /// <summary>The page number stands this much further left than on a computer: the button that closes the list needs the room.</summary>
    public const double CompactPageX = -52;
    const double BarAbove = CompactPanel.ListGap, GotoAbove = 23, GotoFoot = 12, SwipeLeast = 40, TapMost = 12;
    /// <summary>How far above its head a finger still finds the mission, over the strip's foot.</summary>
    const double MissionAbove = 15;
    /// <summary>From where on a finger finds the mission under a strip: the strip keeps what a finger needs.</summary>
    internal static double MissionTouchTop(double missionY) => Math.Max(missionY - MissionAbove, Touch);
    const double CompactButtonStep = 98, CompactButtonWidth = 95, CompactPrevX = 6, CompactNextX = 147, ListFoldY = 4, MoreRoom = 8,
        BesideTrace = 86;

    /// <summary>What the strip shows: a quest, the goal that counts now and where the two texts stand.</summary>
    public sealed class QuestStrip
    {
        public QuestFrameItem Quest { get; internal set; }
        /// <summary>The title, cut to its line.</summary>
        public string Title { get; internal set; }
        /// <summary>The goal's text, null for a quest without goals; one longer than its two lines is cut before its count.</summary>
        public string Goal { get; internal set; }
        public double TitleY { get; internal set; }
        public double GoalY { get; internal set; }
    }

    CompactPanel compact;
    readonly QuestStrip strip = new();
    readonly object unpick = new();
    readonly List<int> pages = new();
    /// <summary>The goals each quest had when the strip last looked.</summary>
    readonly Dictionary<QuestFrameItem, IReadOnlyList<TrackedGoal>> known = new();
    Row picked;
    QuestFrameItem newsOf;
    int newsGoal = -1, compactPage;
    double newsLeft;
    QuestMission startedMission;

    /// <summary>The panel the part stands in, null for the tracker as on a computer.</summary>
    public CompactPanel Compact
    {
        get => compact;
        set
        {
            if (compact == value) return;
            if (compact != null) compact.Changed -= Arranged;
            compact = value;
            Forget(strip);
            Forget(ListFold);
            Forget(unpick);
            (picked, newsOf, newsLeft, compactPage) = (null, null, 0, 0);
            known.Clear();
            if (compact != null)
            {
                compact.Changed += Arranged;
                startedMission = Shows.Mission;
                Remember();
            }
            Rebuild();
        }
    }

    /// <summary>The strip, null while the list is open or there is no quest.</summary>
    public QuestStrip Strip => compact is { Now.Strip: true } && strip.Quest != null ? strip : null;
    /// <summary>The button of the page bar that closes the list.</summary>
    public object ListFold { get; } = new();
    /// <summary>The list and its page bar show.</summary>
    public bool ListShown => compact?.Now.List ?? !Shows.ListFolded;
    /// <summary>The page bar shows: the list does and has a quest; the traced one is in it on a phone only.</summary>
    public bool BarShown => ListShown && (compact != null ? Shows.Count : Shows.Listed.Count) > 0;
    /// <summary>The mission's goals do not show.</summary>
    public bool MissionFolded => compact != null ? compact.Now.Mission != CompactMission.Open : Shows.Mission is { Folded: true };
    /// <summary>More quests follow below the last one that shows.</summary>
    public bool MoreFollow => compact != null && ListShown && compactPage + 1 < pages.Count;
    /// <summary>The top of the arrow that says so.</summary>
    public double MoreY => laidOut - RowGap + 2;
    /// <summary>The page that shows and how many there are, from 0.</summary>
    public int Page => compact != null ? compactPage : Shows.Page;
    public int Pages => compact != null ? pages.Count : Shows.Pages;
    /// <summary>The top of the mission panel.</summary>
    public double MissionY { get; private set; }

    /// <summary>The panel changed what stands where.</summary>
    void Arranged()
    {
        if (!compact.Now.List) picked = null;
        Arrange(null, glide: false);
        Mark(Marks.All);
    }

    /// <summary>The quests in the list's order: the strip's own quest first.</summary>
    List<QuestFrameItem> InOrder()
    {
        var all = new List<QuestFrameItem>(Shows.Count);
        var first = Current();
        if (first != null) all.Add(first);
        foreach (var q in Shows.Listed) if (q != first) all.Add(q);
        return all;
    }

    /// <summary>The quest of the strip: the traced one, else the one accepted last.</summary>
    QuestFrameItem Current()
    {
        if (Shows.Traced is { } traced) return traced;
        QuestFrameItem newest = null;
        foreach (var q in Shows.Listed) if (newest == null || q.Accepted > newest.Accepted) newest = q;
        return newest;
    }

    /// <summary>The panel is told what there is to show, then the parts take the places it gives them.</summary>
    void ArrangeCompact()
    {
        var m = Shows.Mission;
        double whole = m == null ? 0 : LayOut(m) + MissionFoot;
        // each of these may change the panel's mind, which comes back here
        compact.Mission = whole;
        compact.HasQuest = Shows.Count > 0;
        if (compact.Open) compact.ListNeeds = Least();
        if (m == null) startedMission = null;
        else if (startedMission == null) { startedMission = m; compact.MissionStarts(); }

        var now = compact.Now;
        MissionHeight = now.Mission switch { CompactMission.Open => whole, CompactMission.Folded => MissionHead, _ => 0 };
        MissionY = now.Strip ? now.StripHigh + CompactPanel.Gap : 0;
        BarY = now.List && MissionHeight > 0 ? MissionHeight + BarGap : 0;
        ListY = BarY + ListGap;
        ArrangeStrip();

        // a quest that was cut to the room of before counts whole again
        foreach (var r in rows)
        {
            if (!r.Cut) continue;
            Measure(r);
            r.Marked = RowMarks.All;
        }
        var old = rows.ToArray();
        pages.Clear();
        if (now.List)
        {
            var all = InOrder();
            FindPages(all, now.ListRoom - ListGap - MoreRoom);
            rows.Clear();
            compactPage = Math.Clamp(compactPage, 0, pages.Count - 1);
            int end = compactPage + 1 < pages.Count ? pages[compactPage + 1] : all.Count;
            double y = 0;
            for (int i = pages[compactPage]; i < end; i++)
            {
                var row = Array.Find(old, r => r.Quest == all[i]) ?? NewRow(all[i], top: false);
                Fit(row, now.ListRoom - ListGap - MoreRoom);
                (row.Y, row.To, row.Gone) = (y, y, GlideMs);
                row.Marked |= RowMarks.Place;
                y += row.Height + RowGap;
                rows.Add(row);
            }
            laidOut = ListY + y;
        }
        else
        {
            rows.Clear();
            laidOut = Math.Max(MissionHeight > 0 ? MissionY + MissionHeight : 0, now.StripHigh);
        }
        foreach (var r in old)
        {
            if (rows.Contains(r)) continue;
            Forget(r, all: true);
            if (picked == r) picked = null;
        }
        Mark(Marks.All);
        HitsChanged();
    }

    /// <summary>The first quest of each page: as many whole ones as there is room for, at least one.</summary>
    void FindPages(List<QuestFrameItem> all, double room)
    {
        pages.Add(0);
        double y = 0;
        for (int i = 0; i < all.Count; i++)
        {
            double high = Math.Min(room, RoomOf(all[i]) - RowGap);
            if (i > pages[^1] && y + high > room) { pages.Add(i); y = 0; }
            y += high + RowGap;
        }
    }

    /// <summary>
    /// A quest higher than the whole list gives way step by step: goals, first those that are done, then the line that says how many,
    /// the period, and lines of text. Its buttons stay, and the goal that counts now as long as it can.
    /// </summary>
    void Fit(Row row, double room)
    {
        while (row.Height > room && Squeeze(row))
        {
            Measure(row, again: true);
            row.Marked = RowMarks.All;
        }
    }

    bool Squeeze(Row row)
    {
        if (row.GoalAt.Length > 1)
        {
            int without = Array.FindLastIndex(row.GoalAt, i => row.Quest.Goals[i].Met);
            row.LeftOut.Add(row.GoalAt[without < 0 ? row.GoalAt.Length - 1 : without]);
        }
        else if (row.ShowsLeft) row.NoLeft = true;
        else if (row.ShowsPeriod) row.NoPeriod = true;
        else if (!row.ShortTitle) row.ShortTitle = true;
        else if (row.GoalLines == 0) row.GoalLines = 2;
        else if (row.GoalLines == 2) row.GoalLines = 1;
        else if (row.Goto.Length > 0 && row.GoalAt.Length > 0) row.LeftOut.Add(row.GoalAt[0]);
        else return false;
        return true;
    }

    /// <summary>The room the list needs for its highest quest: with a title and one goal of a line each, and with less than that.</summary>
    (double Wants, double Needs) Least()
    {
        double wants = 0, needs = 0;
        void See(QuestFrameItem q)
        {
            if (!leasts.TryGetValue(q, out var least))
            {
                var row = NewRow(q, top: false);
                while (row.GoalLines != 1) { Squeeze(row); Measure(row, again: true); }
                least.Wants = row.Height;
                while (Squeeze(row)) Measure(row, again: true);
                least.Needs = row.Height;
                leasts.Add(q, least);
            }
            (wants, needs) = (Math.Max(wants, least.Wants), Math.Max(needs, least.Needs));
        }
        if (Shows.Traced is { } traced) See(traced);
        foreach (var q in Shows.Listed) See(q);
        const double around = ListGap + MoreRoom;
        return (wants + around, needs + around);
    }
    readonly Dictionary<QuestFrameItem, (double Wants, double Needs)> leasts = new();

    // ---- the strip

    /// <summary>The strip's height, lower in a small room.</summary>
    public double StripHigh => compact.Now is { Strip: true } now ? now.StripHigh : CompactPanel.StripHeight;

    void ArrangeStrip()
    {
        if (newsOf != null && Shows.Find(newsOf.Id) != newsOf) (newsOf, newsLeft) = (null, 0);
        var q = newsOf ?? Current();
        strip.Quest = q;
        (strip.Title, strip.Goal) = (null, null);
        if (q == null) return;
        int at = newsOf != null ? newsGoal : -1;
        if (at < 0 || at >= q.Goals.Count) at = CurrentGoal(q);
        Lines("A", StripTextWidth, out double line);
        double high = line;
        strip.Title = Cut(q.Title, 1);
        if (at >= 0)
        {
            strip.Goal = Cut(q.Goals[at].Text, StripGoalLines);
            Lines(strip.Goal, StripTextWidth, out double goal);
            if (line + LabelGap + goal > StripHigh)
            {
                strip.Goal = Cut(q.Goals[at].Text, 1);
                goal = line;
            }
            high += LabelGap + goal;
        }
        strip.TitleY = Math.Round((StripHigh - high) / 2);
        strip.GoalY = strip.TitleY + line + LabelGap;
    }

    /// <summary>The first goal that is not met, else the last; -1 without goals.</summary>
    static int CurrentGoal(QuestFrameItem q)
    {
        for (int i = 0; i < q.Goals.Count; i++) if (!q.Goals[i].Met) return i;
        return q.Goals.Count - 1;
    }

    /// <summary>The text in so many lines, of the strip or of a row. A longer one loses words before its count, which is its last word.</summary>
    string Cut(string text, int lines, double width = StripTextWidth)
    {
        text ??= "";
        if (Lines(text, width, out _) <= lines) return text;
        int count = text.LastIndexOf('(');
        string end = count > 0 && text.EndsWith(')') ? " " + text[count..] : "";
        string start = end.Length > 0 ? text[..count] : text;
        if (start.Contains('<')) return text;   // the client's own marks are not cut through
        int low = 0, high = start.Length;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (Lines(start[..middle].TrimEnd() + "…" + end, width, out _) <= lines) low = middle;
            else high = middle - 1;
        }
        return start[..low].TrimEnd() + "…" + end;
    }

    void Remember()
    {
        known.Clear();
        if (Shows.Traced is { } t) known[t] = t.Goals;
        foreach (var q in Shows.Listed) known[q] = q.Goals;
    }

    /// <summary>A quest came or its goals changed: one that is new or done now shows in the strip for a while.</summary>
    void News(QuestFrameItem q)
    {
        if (compact == null) return;
        bool had = known.TryGetValue(q, out var before);
        known[q] = q.Goals;
        int goal = had ? -1 : CurrentGoal(q);
        for (int i = 0; had && i < q.Goals.Count; i++)
        {
            bool done = q.Goals[i].Met && !(i < before.Count && before[i].Met), added = i >= before.Count;
            if (done || added) { goal = i; if (done) break; }
        }
        if (goal < 0) return;
        (newsOf, newsGoal, newsLeft) = (q, goal, NewsMs);
    }

    /// <summary>One frame takes no more than this off what shows for a while. A loading is such a frame; the frames of a slow
    /// phone are shorter and count in full, so its player waits no longer than others.</summary>
    const double StallMs = 1000;

    void StepCompact(double ms)
    {
        Hold(ms);
        ms = Math.Min(ms, StallMs);
        compact.Step(ms);
        if (newsLeft <= 0 || compact.Hidden || (newsLeft -= ms) > 0) return;
        newsOf = null;
        ArrangeStrip();
        Mark(Marks.Strip);
    }

    // ---- the finger

    /// <summary>The close button of the quest the finger rested on shows until the next tap.</summary>
    public bool Picked(Row r) => ReferenceEquals(picked, r);

    protected override bool LongPress(object hit)
    {
        if (compact == null || picked != null || RowUnder(hit) is not { } row) return false;
        Pick(row);
        return true;
    }

    void Pick(Row row)
    {
        var was = picked;
        picked = row;
        if (was != null) Mark(was, RowMarks.Looks);
        if (row != null) Mark(row, RowMarks.Looks);
        HitsChanged();
    }

    /// <summary>What a finger finds. While a close button shows, a tap anywhere else only takes it away.</summary>
    object CompactAt(double x, double y)
    {
        var now = compact.Now;
        if (now.List)
        {
            if (!In(ListBlock, x, y)) return null;
            if (picked != null) return In(TouchOf(picked.Close), x, y) ? picked.Close : unpick;
            if (y < BarY + ListGap + BarBelow && y >= BarY - BarAbove)
            {
                if (In(TouchOf(ListFold), x, y)) return ListFold;
                foreach (var b in PageButtons) if (InCompact(b) && Enabled(b) && In(TouchOf(b), x, y)) return b;
                if (y < BarY + BarHeight) return bar;
            }
            foreach (var r in rows)
            {
                foreach (var b in r.Goto) if (In(TouchOf(b), x, y)) return b;
                if (r.Quest.Navigated && In(TouchOf(r.Trace), x, y)) return r.Trace;
                if (y >= TopOf(r) && y < TopOf(r) + r.Height + RowGap) return r;
            }
            return bar;
        }
        if (MissionHeight > 0 && In(MissionTouch, x, y)) return In(TouchOf(Fold), x, y) ? Fold : mission;
        return Strip != null && In(StripTouch, x, y) ? strip : null;
    }

    /// <summary>From below the page bar the buttons still reach this far into the first quest's head.</summary>
    const double BarBelow = Touch - BarAbove - ListGap;

    RectD ListBlock => new(0, -(MissionHeight > 0 ? 0 : BarAbove), Width, laidOut + (MissionHeight > 0 ? 0 : BarAbove));
    RectD MissionTouch => new(0, MissionTop, Width, Math.Max(MissionY + MissionHeight - MissionTop, Touch));
    double MissionTop => Strip != null ? MissionTouchTop(MissionY) : 0;
    RectD StripTouch => new(0, 0, Width, MissionHeight > 0 ? MissionTop : StripHigh);

    /// <summary>Whether a page button is there in the panel, too.</summary>
    public static bool InCompact(PageButton b) => b.Name is "prev" or "next";

    /// <summary>The area in which a finger means <paramref name="hit"/>.</summary>
    public RectD TouchOf(object hit) => hit switch
    {
        PageButton { Name: "prev" } => new RectD(0, BarY - BarAbove, 72, Touch),
        PageButton { Name: "next" } => new RectD(124, BarY - BarAbove, 82, Touch),
        Button { Name: not null } b => PlaceOf(b) is var p ? new RectD(p.X, p.Y - GotoAbove, p.W, Touch) : default,
        Button b when b == b.Of.Close => new RectD(Width - Touch, TopOf(b.Of), Touch, Touch),
        // go-to buttons below it are touched from there on
        Button b => new RectD(0, TopOf(b.Of) + (b.Of.Goto.Length > 1 ? 38 : 56), 130, Touch),
        Row r => PlaceOf(r),
        _ when ReferenceEquals(hit, ListFold) => new RectD(Width - Touch, BarY - BarAbove, Touch, Touch),
        _ when ReferenceEquals(hit, Fold) => new RectD(Width - Touch, MissionTop, Touch, Touch),
        _ when ReferenceEquals(hit, mission) => MissionTouch,
        _ when ReferenceEquals(hit, strip) => StripTouch,
        _ => default,
    };

    /// <summary>Everything a finger can mean now, for a check of the areas.</summary>
    public IEnumerable<(string Name, object Hit)> Touches()
    {
        if (compact == null) yield break;
        if (Strip != null) yield return ("strip", strip);
        if (!compact.Now.List)
        {
            if (MissionHeight > 0) { yield return ("mission", mission); yield return ("mission fold", Fold); }
            yield break;
        }
        yield return ("list fold", ListFold);
        foreach (var b in PageButtons) if (InCompact(b) && Enabled(b)) yield return (b.Name, b);
        foreach (var r in rows)
        {
            if (picked == r) yield return ("close", r.Close);
            yield return ("quest", r);
            foreach (var b in r.Goto) yield return (b.Name, b);
            if (r.Quest.Navigated) yield return ("trace", r.Trace);
        }
    }

    void AddCompactHits(AsGraphics g)
    {
        if (compact.Now.List) { Add(g, ListBlock); return; }
        if (MissionHeight > 0) Add(g, MissionTouch);
        if (Strip != null) Add(g, StripTouch);
    }

    /// <summary>What a tap does that the tracker of a computer does not have, or does otherwise.</summary>
    bool PressCompact(object hit)
    {
        if (compact == null) return false;
        if (picked != null)
        {
            bool close = ReferenceEquals(hit, picked.Close);
            Pick(null);
            if (!close) return true;
        }
        if (ReferenceEquals(hit, strip)) OpenAt(newsOf);
        else if (ReferenceEquals(hit, ListFold)) compact.OpenList(false);
        else if (ReferenceEquals(hit, Fold) || ReferenceEquals(hit, mission) && compact.Now.Mission == CompactMission.Folded) compact.TurnMission();
        else if (hit is PageButton b) { if (Enabled(b)) TurnCompact(b.Name == "next" ? 1 : -1); }
        else return false;
        return true;
    }

    /// <summary>The list opens at the quest the strip told of, else at its first page.</summary>
    void OpenAt(QuestFrameItem news)
    {
        compactPage = 0;
        compact.OpenList(true);
        int at = news != null ? InOrder().IndexOf(news) : -1;
        TurnCompact(pages.FindLastIndex(first => first <= at));
    }

    void TurnCompact(int by)
    {
        int to = Math.Clamp(compactPage + by, 0, Math.Max(0, pages.Count - 1));
        if (to == compactPage) return;
        compactPage = to;
        ArrangeCompact();
    }

    /// <summary>A finger drawn over the open list turns its page: up or to the left goes on, down or to the right goes back.</summary>
    protected override bool Swiped(double dx, double dy)
    {
        if (compact is not { Now.List: true }) return false;
        double way = Math.Abs(dx) > Math.Abs(dy) ? dx : dy;
        if (Math.Abs(way) >= SwipeLeast) TurnCompact(way < 0 ? 1 : -1);
        return Math.Abs(way) >= TapMost;
    }
}
