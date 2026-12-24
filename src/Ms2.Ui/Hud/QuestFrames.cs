using System.Collections;
using System.Globalization;
using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>A goal of a quest or a mission: its text and whether it is met.</summary>
public readonly record struct TrackedGoal(string Text, bool Met);

/// <summary>One quest as the tracker shows it.</summary>
public sealed class QuestFrameItem
{
    public uint Id { get; internal init; }
    public int Type, Progress;
    public bool Repeat, Satisfied, Forced, Navigated, Expired;
    /// <summary>The time limit's text, null without one; the quest's alliance symbol, null without one.</summary>
    public string Period, Alliance;
    public string Icon = "", Title = "", ChapterName = "", QuestIndex = "";
    /// <summary>When it was accepted; the earlier quest stands above.</summary>
    public double Accepted;
    public IReadOnlyList<TrackedGoal> Goals { get; internal set; } = Array.Empty<TrackedGoal>();
    /// <summary>The names of its go-to buttons, from the left.</summary>
    public IReadOnlyList<string> Buttons { get; internal set; } = Array.Empty<string>();

    /// <summary>The navigator's arrow: whether there is a way, where it points (degrees) and how far it is.</summary>
    public bool ArrowOn { get; internal set; }
    public double ArrowTurn { get; internal set; }
    public string Distance { get; internal set; } = "";

    /// <summary>What the client last said of the navigator; the traced quest itself is <see cref="QuestFrames.Traced"/>.</summary>
    internal bool SaidTraced;

    /// <summary>Forced quests first, then one that came as the traced one, then those in progress of type 8 and of type 0, then the others.</summary>
    internal int Group => Forced ? 0 : SaidTraced ? 1 : Progress == 0 ? 4 : Type == 8 ? 2 : Type == 0 ? 3 : 4;
}

/// <summary>The mission panel above the quests: a field's missions, or a dungeon's goal and its missions.</summary>
public sealed class QuestMission
{
    public bool Dungeon { get; internal init; }
    public string Goal { get; internal set; }
    public bool Folded { get; internal set; }
    public IReadOnlyList<TrackedGoal> Goals { get; internal set; } = Array.Empty<TrackedGoal>();
}

/// <summary>
/// What the quest tracker shows, apart from how it is drawn (ours): the same calls the controller makes on the original's movie, with
/// the same objects. The quests are kept in the order they stand in; the traced one stands above the list and takes one of the
/// page's places.
/// </summary>
public sealed class QuestFrames
{
    readonly List<QuestFrameItem> listed = new();
    int page;

    /// <summary>The quests of the list, without the traced one.</summary>
    public IReadOnlyList<QuestFrameItem> Listed => listed;
    public QuestFrameItem Traced { get; private set; }
    public QuestMission Mission { get; private set; }

    public int PageRows { get; private set; } = 4;
    public int Most { get; private set; } = 40;

    /// <summary>The list is made anew: nothing of what was shown stays.</summary>
    public event Action Rebuilt;
    public event Action<QuestFrameItem> Added, Removed, Updated;
    /// <summary>A quest went to the place above the list, came back from it, or both.</summary>
    public event Action TracedChanged;
    public event Action MissionChanged, PageChanged;
    public event Action<QuestFrameItem> Navigated;

    /// <summary>The quests a page of the list has room for.</summary>
    public int PageSize => Math.Max(1, PageRows - (Traced != null ? 1 : 0));
    public int Pages => Math.Max(1, (listed.Count + PageSize - 1) / PageSize);
    public int Page => Math.Clamp(page, 0, Pages - 1);
    public int Count => listed.Count + (Traced != null ? 1 : 0);

    /// <summary>The list's quests on the page that shows.</summary>
    public IEnumerable<QuestFrameItem> OnPage => listed.Skip(Page * PageSize).Take(PageSize);

    public void SetMost(int pageRows, int most)
    {
        Most = most;
        if (Math.Max(1, pageRows) == PageRows) return;
        PageRows = Math.Max(1, pageRows);
        PageChanged?.Invoke();
    }

    /// <summary>The player folded the list: neither its quests nor its page bar show.</summary>
    public bool ListFolded { get; private set; }
    public void FoldList(bool folded)
    {
        if (ListFolded == folded) return;
        ListFolded = folded;
        PageChanged?.Invoke();
    }

    /// <summary>Turns to a page. One the list is still too short for is kept until <see cref="Build"/> has filled it.</summary>
    public void Turn(int to)
    {
        int was = Page;
        page = Math.Max(0, to);
        if (Page != was) PageChanged?.Invoke();
    }

    public bool CanAdd => Count < Most;
    public bool Has(uint id) => listed.Exists(q => q.Id == id);
    public QuestFrameItem Find(uint id) => Traced?.Id == id ? Traced : listed.Find(q => q.Id == id);

    // ---- the controller's calls

    /// <summary>The whole list at once, with the mission above it.</summary>
    public void Build(object mission, bool dungeon, IEnumerable quests)
    {
        listed.Clear();
        Traced = null;
        Mission = mission == null ? null : Take(new QuestMission { Dungeon = dungeon }, mission);
        foreach (object o in quests)
        {
            var q = New(o);
            if (Truth(Of(o, "tracing")) && Traced == null) Traced = q;
            else Insert(q);
        }
        page = Page;
        Rebuilt?.Invoke();
    }

    public void Add(object o)
    {
        var q = New(o);
        if (Find(q.Id) != null) Remove(q.Id);
        if (Truth(Of(o, "tracing")) && Traced == null)
        {
            Traced = q;
            TracedChanged?.Invoke();
            return;
        }
        Insert(q);
        Added?.Invoke(q);
    }

    public void Remove(uint id)
    {
        if (Traced?.Id == id)
        {
            Traced = null;
            TracedChanged?.Invoke();
            return;
        }
        if (listed.Find(q => q.Id == id) is not { } gone) return;
        listed.Remove(gone);
        Removed?.Invoke(gone);
    }

    /// <summary>What the object says of a quest that shows. The members it does not have stay as they are, so the quest keeps the
    /// place its date gives it.</summary>
    public void Update(object o)
    {
        if (Find((uint)Whole(Of(o, "id"))) is not { } q) return;
        Take(q, o);
        Updated?.Invoke(q);
    }

    /// <summary>The navigator traces the quest from now on, or no longer.</summary>
    public void Trace(uint id, bool on)
    {
        if (on ? Traced?.Id == id : Traced?.Id != id) return;
        var next = on ? listed.Find(q => q.Id == id) : null;
        if (on && next == null) return;
        if (next != null) listed.Remove(next);
        if (Traced is { } old) Insert(old);
        Traced = next;
        TracedChanged?.Invoke();
    }

    public void SetMission(object o)
    {
        if (Mission == null) return;
        Take(Mission, o);
        MissionChanged?.Invoke();
    }

    public void FoldMission(bool folded)
    {
        if (Mission == null || Mission.Folded == folded) return;
        Mission.Folded = folded;
        MissionChanged?.Invoke();
    }

    /// <summary>The navigator's answer for a quest: null leaves it as it is.</summary>
    public void Navigate(QuestFrameItem q, bool on, double turn, string distance)
    {
        distance ??= "";
        if ((q.ArrowOn, q.ArrowTurn, q.Distance) == (on, turn, distance)) return;
        (q.ArrowOn, q.ArrowTurn, q.Distance) = (on, turn, distance);
        Navigated?.Invoke(q);
    }

    // ---- the objects

    /// <summary>The list is put in order when a quest joins it: one whose object has changed since moves only then.</summary>
    void Insert(QuestFrameItem q)
    {
        listed.Add(q);
        var order = listed.OrderBy(static o => o.Group).ThenBy(static o => o.Accepted).ToArray();
        listed.Clear();
        listed.AddRange(order);
    }

    static QuestFrameItem New(object o) => Take(new QuestFrameItem { Id = (uint)Whole(Of(o, "id")) }, o);

    static QuestFrameItem Take(QuestFrameItem q, object o)
    {
        q.Type = Whole(Of(o, "type"), q.Type);
        q.Repeat = Truth(Of(o, "repeat"), q.Repeat);
        q.Satisfied = Truth(Of(o, "satisfied"), q.Satisfied);
        q.Progress = Whole(Of(o, "progress"), q.Progress);
        q.Forced = Truth(Of(o, "forceRegistGuide"), q.Forced);
        q.Navigated = Truth(Of(o, "navi"), q.Navigated);
        q.SaidTraced = Truth(Of(o, "tracing"), q.SaidTraced);
        q.Icon = Of(o, "icon") as string ?? q.Icon;
        q.Title = Of(o, "title") as string ?? q.Title;
        q.ChapterName = Of(o, "chapterName") as string ?? q.ChapterName;
        q.QuestIndex = Of(o, "questIndex") as string ?? q.QuestIndex;
        q.Alliance = Of(o, "alliance") as string ?? q.Alliance;
        if (Of(o, "acceptedDate") is { } date) q.Accepted = Convert.ToDouble(date, CultureInfo.InvariantCulture);
        q.Period = Of(o, "period") as string;
        q.Expired = Truth(Of(o, "expired"));
        q.Goals = Goals(Of(o, "conditions"));
        q.Buttons = Each(Of(o, "gotoButton")).OfType<string>().ToArray();
        return q;
    }

    static QuestMission Take(QuestMission m, object o)
    {
        m.Goal = Of(o, "dungeonGoal") as string;
        m.Folded = Truth(Of(o, "toggle"));
        m.Goals = Goals(Of(o, "conditions"));
        return m;
    }

    static TrackedGoal[] Goals(object list) => Each(list).Select(c => new TrackedGoal(Of(c, "text") as string ?? "", Truth(Of(c, "satisfied")))).ToArray();

    static IEnumerable<object> Each(object list) => list switch
    {
        AsArray a => a.Items,
        string => Array.Empty<object>(),
        IEnumerable e => e.Cast<object>(),
        _ => Array.Empty<object>(),
    };

    static object Of(object o, string name)
    {
        object v = o switch
        {
            IDictionary<string, object> d => d.TryGetValue(name, out var found) ? found : null,
            AsObject a => a.GetDynamic(name),
            _ => null,
        };
        return Rt.IsNullish(v) ? null : v;
    }

    static bool Truth(object v, bool without = false) => v == null ? without : v is bool b ? b : Rt.ToBoolean(v);
    static int Whole(object v, int without = 0) => v == null ? without : (int)Convert.ToInt64(v, CultureInfo.InvariantCulture);
}
