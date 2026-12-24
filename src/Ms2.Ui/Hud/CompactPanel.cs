using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>How the party's members stand in the compact panel: as their rows, or as bars with the job and the health.</summary>
public enum CompactMembers { None, Rows, Bars }

/// <summary>How the mission stands there: its panel's head alone, or all of it.</summary>
public enum CompactMission { None, Folded, Open }

/// <summary>
/// Where the party frames and the quest tracker stand when they share the corner of a phone's screen (ours). The members are on top;
/// below them is a strip with one quest, or after a tap the whole list. What does not fit gives way in a fixed order: the members
/// become bars, in more and lower columns, then the strip gets lower, then it goes for a mission's goals, the goals fold, and at last they go. Beside a
/// vote the dungeon's buttons go too, and at the very last the members. Lengths are in units of the two parts, both drawn at one scale.
/// </summary>
public sealed class CompactPanel
{
    public const double Width = 294, RowStep = NativeParty.RowStep, BarStep = 20, MissionFolded = 37;
    /// <summary>The strip's height, and the one it takes before it gives way: what a finger needs.</summary>
    public const double StripHeight = 80, StripLow = NativeQuestGuide.Touch;
    /// <summary>The gap between what stands below each other, and the one above the list: its page buttons are touched from there on.</summary>
    public const double Gap = 4, ListGap = 10;
    /// <summary>More members than this stand as bars, more than <see cref="MostInColumn"/> in two columns, or three beside an open list.</summary>
    public const int MostRows = 4, MostInColumn = 5, MostColumns = 3;
    /// <summary>The open list has at least this much room: more columns of bars make it, and the mission's head goes for it.</summary>
    public const double ListLeast = 140;
    /// <summary>How long a mission's goals show when it starts.</summary>
    public const double MissionMs = 8000;

    /// <summary>What stands where: the tops are below the panel's own.</summary>
    public readonly record struct Places(CompactMembers Members, bool Buttons, double BelowY, double QuestY, CompactMission Mission, double StripHigh,
        bool List, double ListRoom, int Columns)
    {
        public bool Strip => StripHigh > 0;
    }

    double room = double.MaxValue, buttons, vote, mission, missionLeft;
    int members;
    bool quest, open, missionOpen, chat;
    (double Wants, double Needs) listNeeds;
    Places now;

    /// <summary>What stands where now.</summary>
    public Places Now => now;
    /// <summary>How far down the panel shows something now; the open list has all of the room.</summary>
    public double Height => now.List ? room
        : now.Strip || now.Mission != CompactMission.None ? now.QuestY + QuestHeight(now.Mission, now.StripHigh, mission)
        : Math.Max(0, now.QuestY - Gap);
    /// <summary><see cref="Now"/> is another one.</summary>
    public event Action Changed;
    /// <summary>The player opened the list: an open chat window goes.</summary>
    public event Action Opened;
    /// <summary>The player opened or closed the list or the mission's goals, which is kept.</summary>
    public event Action Chosen;

    /// <summary>How far down the panel may reach.</summary>
    public double Room { get => room; set => Set(ref room, value); }
    public int Members { get => members; set => Set(ref members, value); }
    /// <summary>The height of the buttons and the dungeon's name below the members, and that of the vote; 0 without.</summary>
    public double Buttons { get => buttons; set => Set(ref buttons, value); }
    public double Vote { get => vote; set => Set(ref vote, value); }
    public bool HasQuest { get => quest; set => Set(ref quest, value); }
    /// <summary>The height of the mission's whole panel, 0 without a mission.</summary>
    public double Mission { get => mission; set => Set(ref mission, value); }
    /// <summary>The chat window is open beside the panel, below <see cref="Room"/>.</summary>
    public bool Chat { get => chat; set => Set(ref chat, value); }

    /// <summary>The list is open: the player's choice, also while something else is in its place.</summary>
    public bool Open => open;
    /// <summary>The room the open list wants for its highest quest, and what it cannot do without.</summary>
    public (double Wants, double Needs) ListNeeds { set { if (value == listNeeds) return; listNeeds = value; Arrange(); } }

    /// <summary>The mission's goals stay in sight: the player's choice.</summary>
    public bool MissionOpen => missionOpen;

    /// <summary>What the player chose the last time.</summary>
    public void Restore(bool list, bool goals)
    {
        (open, missionOpen) = (list, goals);
        Arrange();
    }

    /// <summary>The player opens or closes the list.</summary>
    public void OpenList(bool on)
    {
        if (open == on) return;
        open = on;
        if (on) { chat = false; Opened?.Invoke(); }
        Arrange();
        Chosen?.Invoke();
    }

    /// <summary>The player taps the mission: its goals show, or fold.</summary>
    public void TurnMission()
    {
        missionOpen = now.Mission != CompactMission.Open;
        missionLeft = 0;
        Arrange();
        Chosen?.Invoke();
    }

    /// <summary>A mission starts: its goals show for a while.</summary>
    public void MissionStarts()
    {
        missionLeft = MissionMs;
        Arrange();
    }

    /// <summary>The player does not see the panel, behind a loading screen or in a scene: what shows for a while waits.</summary>
    public bool Hidden { get; set; }

    /// <summary>Time passes.</summary>
    public void Step(double ms)
    {
        if (missionLeft <= 0 || Hidden) return;
        missionLeft -= ms;
        if (missionLeft <= 0) Arrange();
    }

    void Set<T>(ref T field, T value) where T : IEquatable<T>
    {
        if (field.Equals(value)) return;
        field = value;
        Arrange();
    }

    public static int Columns(int members) => members > MostInColumn ? 2 : 1;

    /// <summary>The height of the members, as rows or as bars. One or two of them keep the room a finger needs.</summary>
    public static double HeightOf(int members, CompactMembers how, int columns) => members == 0 ? 0 : how switch
    {
        CompactMembers.Rows => Math.Max(NativeQuestGuide.Touch, members * RowStep),
        CompactMembers.Bars => Math.Max(NativeQuestGuide.Touch, (members + columns - 1) / columns * BarStep),
        _ => 0,
    };

    /// <summary>Where a member's bar stands: the first column from the top, then the next.</summary>
    public static RectD BarOf(int index, int members, int columns)
    {
        int high = (members + columns - 1) / columns;
        double wide = Width / columns;
        return new RectD(index / high * wide, index % high * BarStep, columns == 1 ? wide : wide - 3, BarStep);
    }

    void Arrange()
    {
        var next = Find();
        if (next == now) return;
        now = next;
        Changed?.Invoke();
    }

    Places Find()
    {
        int columns = Columns(members);
        var none = members == 0 ? CompactMembers.None : CompactMembers.Bars;
        if (open && quest && !chat && vote <= 0)
        {
            double top, head = MissionFolded + NativeQuestGuide.BarGap;
            double wants = Math.Max(ListLeast, listNeeds.Wants);
            while ((top = members > 0 ? HeightOf(members, none, columns) + ListGap : 0) > 0 && room - top < wants && columns < MostColumns) columns++;
            // a quest with its buttons is worth more than the bars, for as long as the list is open
            if (top > 0 && room - top < listNeeds.Needs) (none, top) = (CompactMembers.None, 0);
            bool goals = mission > 0 && room - top - head >= wants;
            return new(none, false, 0, top, goals ? CompactMission.Folded : CompactMission.None, 0, true, room - top - (goals ? head : 0), columns);
        }
        var wanted = mission <= 0 || chat ? CompactMission.None : missionOpen || missionLeft > 0 ? CompactMission.Open : CompactMission.Folded;
        int most = Math.Max(columns, Math.Min(MostColumns, members));
        bool rows = members is > 0 and <= MostRows && !chat, below = buttons > 0;
        Places found;
        // the goals before the strip, each first with the members as rows, then as ever lower bars
        for (var goals = wanted; goals >= CompactMission.None; goals--)
            foreach (double strip in Strips)
            {
                if (strip > 0 && (!quest || chat)) continue;
                if (rows && Fits(CompactMembers.Rows, columns, below, goals, strip, out found)) return found;
                for (int c = columns; c <= most; c++)
                    if (Fits(none, c, below, goals, strip, out found)) return found;
            }
        // nothing but the party itself is left; its bars always show, except for a vote
        if (Fits(none, columns, below, CompactMission.None, 0, out found) || vote <= 0) return found;
        for (int c = columns; c <= most; c++)
            if (Fits(none, c, false, CompactMission.None, 0, out found)) return found;
        Fits(CompactMembers.None, columns, false, CompactMission.None, 0, out found);
        return found;
    }

    static readonly double[] Strips = { StripHeight, StripLow, 0 };

    /// <summary>The places with these parts, and whether they end inside the room.</summary>
    bool Fits(CompactMembers how, int columns, bool below, CompactMission goals, double strip, out Places places)
    {
        double y = HeightOf(members, how, columns), belowY = y, high = (below ? buttons : 0) + vote;
        if (high > 0) y = (belowY = y > 0 ? y + Gap : 0) + high;
        double top = y > 0 ? y + Gap : 0;
        places = new(how, below, belowY, top, goals, strip, false, 0, columns);
        return (goals == CompactMission.None && strip <= 0 ? y : top + QuestHeight(goals, strip, mission)) <= room;
    }

    /// <summary>The height of the strip and a mission's goals under it, with what a finger needs for the goals' head.</summary>
    public static double QuestHeight(CompactMission goals, double strip, double mission)
    {
        if (goals == CompactMission.None) return strip;
        double top = strip > 0 ? strip + Gap : 0, touch = strip > 0 ? NativeQuestGuide.MissionTouchTop(top) : 0;
        return Math.Max(top + (goals == CompactMission.Open ? mission : MissionFolded), touch + NativeQuestGuide.Touch);
    }
}
