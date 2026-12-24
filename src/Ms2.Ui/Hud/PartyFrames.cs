namespace Ms2.Ui.Hud;

/// <summary>One party member as the party's frames show it (the values of FillMemberObject).</summary>
public sealed class PartyFrameMember
{
    public string Id = "";
    public int Level, Job;
    public string Name = "", Channel = "";
    public long Hp, MaxHp;
    /// <summary>1 or 2: the tomb of a dead member, 0 none.</summary>
    public int Tomb;
    public bool Chief;
    /// <summary>0 offline, 1 as usual, 2 asleep.</summary>
    public int State;
    /// <summary>The answer to a ready check: 0 none asked, 1 not yet, 2 yes, 3 no.</summary>
    public int Ready;
    /// <summary>In another channel or map than the player.</summary>
    public bool Elsewhere;
    /// <summary>1: the dead player can watch this member, 2: does so, 0 neither.</summary>
    public int Observe;
    public bool Returned;

    public bool Offline => State == 0;
    /// <summary>The filled share of the HP bar, 0 to 1.</summary>
    public double HpShare => MaxHp <= 0 ? 0 : Math.Clamp((double)Hp / MaxHp, 0, 1);
}

/// <summary>What the player can press below the party's frames.</summary>
[Flags]
public enum PartyButtons { None = 0, Recall = 1, EnterDungeon = 2, CreateClub = 4, GiveUpDungeon = 8 }

/// <summary>
/// What the party's frames show, without a word on where and how (ours): <see cref="PartyController"/> fills it when the engine
/// draws them, the frames of the big screen and the panel of the small one both read it.
/// </summary>
public sealed class PartyFrames
{
    /// <summary>What of a member changed.</summary>
    [Flags]
    public enum Marks { None = 0, Hp = 1, Body = 2, All = 3 }

    readonly List<PartyFrameMember> members = new();
    public IReadOnlyList<PartyFrameMember> Members => members;
    public PartyButtons Buttons { get; private set; }
    /// <summary>The dungeon the party has chosen, null for none.</summary>
    public string DungeonName { get; private set; }
    public bool VoteShown { get; private set; }
    public string VoteTitle { get; private set; } = "";
    public int VoteYes { get; private set; }
    public int VoteNo { get; private set; }
    /// <summary>The player has answered the vote.</summary>
    public bool Voted { get; private set; }

    public event Action<PartyFrameMember> Added, Removed;
    public event Action<PartyFrameMember, Marks> Updated;
    /// <summary>The buttons, the dungeon's name or the vote changed.</summary>
    public event Action BelowChanged;

    public PartyFrameMember Find(string id)
    {
        foreach (var m in members) if (m.Id == id) return m;
        return null;
    }

    /// <summary>A member's values (<see cref="PartyController.MemberObject"/>: only what changed is there); an unknown one is added
    /// when <paramref name="add"/>.</summary>
    public void Update(IDictionary<string, object> values, bool add = false)
    {
        string id = values.TryGetValue("charSN", out var sn) ? sn as string : null;
        if (string.IsNullOrEmpty(id)) return;
        var m = Find(id);
        bool isNew = m == null;
        if (isNew)
        {
            if (!add) return;
            m = new PartyFrameMember { Id = id };
        }
        var what = Marks.None;
        foreach (var (name, v) in values) what |= Take(m, name, v);
        if (isNew)
        {
            members.Add(m);
            Added?.Invoke(m);
        }
        else if (what != Marks.None) Updated?.Invoke(m, what);
    }

    static Marks Take(PartyFrameMember m, string name, object v) => name switch
    {
        "level" => Set(ref m.Level, Whole(v)),
        "job" => Set(ref m.Job, Whole(v)),
        "name" => Set(ref m.Name, v as string ?? ""),
        "chName" => Set(ref m.Channel, v as string ?? ""),
        "ch" => Set(ref m.Elsewhere, v as string == "diff"),
        "hp" => Set(ref m.Hp, Long(v), Marks.Hp),
        "maxhp" => Set(ref m.MaxHp, Long(v), Marks.Hp),
        "tombType" => Set(ref m.Tomb, Whole(v)),
        "chief" => Set(ref m.Chief, Whole(v) != 0),
        "state" => Set(ref m.State, Whole(v)),
        "readyState" => Set(ref m.Ready, Whole(v)),
        "observeMode" => Set(ref m.Observe, Whole(v)),
        "returnUser" => Set(ref m.Returned, v is true),
        _ => Marks.None,
    };

    static Marks Set<T>(ref T field, T value, Marks what = Marks.Body)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return Marks.None;
        field = value;
        return what;
    }

    static long Long(object v) => Convert.ToInt64(v, System.Globalization.CultureInfo.InvariantCulture);
    static int Whole(object v) => (int)Long(v);

    public void Remove(string id)
    {
        if (Find(id) is not { } m) return;
        members.Remove(m);
        Removed?.Invoke(m);
    }

    public void ChangeChief(string old, string now)
    {
        foreach (var m in members)
        {
            bool chief = m.Id == now || m.Chief && m.Id != old;
            if (Set(ref m.Chief, chief) != Marks.None) Updated?.Invoke(m, Marks.Body);
        }
    }

    public void Show(PartyButtons button, bool on)
    {
        var next = on ? Buttons | button : Buttons & ~button;
        if (next == Buttons) return;
        Buttons = next;
        BelowChanged?.Invoke();
    }

    public void SetDungeonName(string name)
    {
        if (name == DungeonName) return;
        DungeonName = name;
        BelowChanged?.Invoke();
    }

    public void HideVote()
    {
        if (!VoteShown) return;
        VoteShown = false;
        BelowChanged?.Invoke();
    }

    public void ShowVote(string title, int yes, int no, bool voted)
    {
        if (VoteShown && (title, yes, no, voted) == (VoteTitle, VoteYes, VoteNo, Voted)) return;
        (VoteShown, VoteTitle, VoteYes, VoteNo, Voted) = (true, title, yes, no, voted);
        BelowChanged?.Invoke();
    }
}
