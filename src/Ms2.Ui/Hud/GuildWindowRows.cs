using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>A row of the guild search, or of the own requests. State 0 can be asked, the others are asked already.</summary>
public sealed record GuildSearchRow(string Guild, string GuildId, int Level, string Master, int Trophy, string Capacity, string RequestId, int State)
{
    public bool Asked => State != 0;
}

public sealed record GuildMemberRow(string Name, string Location, string Info, int Trophy, int Level, int Job, long Contribution, long TotalContribution,
    long ItemLevel, string Memo, string Photo, bool Master, bool Me, int Grade, int Raid, bool Offline);

public sealed record GuildAcceptRow(string CharId, string Name, string Info, int Trophy, string RequestId, string Photo);

/// <summary>State 0 can be used, 1 and 2 stand by, 3 is in use. Rate is how much of its time is gone, 0 to 1.</summary>
public sealed record GuildSkillRow(int Id, int Type, string Name, string Price, bool Enough, bool Master, int Sale, string Info, string Desc,
    int State, string StateText, string Icon, int Cooldown, int Left, double Rate)
{
    /// <summary>The upgrade button: the master's, for a skill the guild has.</summary>
    public bool CanUpgrade => Master && State != 1;
}

public sealed record GuildEventRow(int Id, string Name, string MaxUser, string Desc, string Picture, int State, bool Open);

public sealed record GuildNpcRow(int Type, string Name, string Condition, bool CanUpgrade, string Cost);

public sealed record GuildRaidRow(bool Complete, string Text);

/// <summary>One guild battle. The marks and the results of its five rounds are the left guild's and the right one's.
/// <paramref name="EndedAt"/> tells two battles of the same guilds apart, whose times are often the same words.</summary>
public sealed record GuildMatchRow(string LeftId, string RightId, string LeftGuild, string RightGuild, string Score, bool Win, bool NoFight, string Time,
    IReadOnlyList<string> Left, IReadOnlyList<string> Right, IReadOnlyList<bool> Won, string EndedAt = "");

public sealed record GuildSeasonRow(string Season, string Result, string Rank, int Grade);

/// <summary>A grade of the guild: its name and its rights.</summary>
public sealed record GuildGradeRow(int Index, string Name, int Rights);

/// <summary>Reads the rows the controller builds for the movie.</summary>
static class GuildRows
{
    static object Get(object o, string key) => (o as AsObject)?.GetDynamic(key);
    static string Text(object o, string key) => Get(o, key) is { } v && v is not Undefined ? Rt.ToString(v) ?? "" : "";
    static double Number(object o, string key) => Number(Get(o, key));
    /// <summary>A number of the controller; the script's own numbers have no float.</summary>
    public static double Number(object v) => v is float f ? f : v != null && Rt.ToNumber(v) is var n && !double.IsNaN(n) ? n : 0;
    static int Int(object o, string key) => (int)Number(o, key);
    static bool Flag(object o, string key) => Rt.ToBoolean(Get(o, key));

    /// <summary>The rows of a call's argument.</summary>
    public static List<T> Of<T>(object rows, Func<object, T> one)
    {
        var all = new List<T>();
        var from = rows switch { AsArray a => a.Items, IEnumerable<object> l => l, _ => Array.Empty<object>() };
        foreach (var r in from) if (r is AsObject) all.Add(one(r));
        return all;
    }

    public static GuildSearchRow Search(object o) => new(Text(o, "guildName"), Text(o, "guildSn"), Int(o, "guildLevel"), Text(o, "masterName"), Int(o, "trophy"),
        Text(o, "capacityText"), Text(o, "requestSn"), Int(o, "state"));
    public static GuildMemberRow Member(object o) => new(Text(o, "charname"), Text(o, "location"), Text(o, "memberInfo"), Int(o, "trophy"), Int(o, "level"),
        Int(o, "jobCode"), (long)Number(o, "contribution"), (long)Number(o, "totalContribution"), (long)Number(o, "itemLevel"), Text(o, "memo"), Text(o, "imgpath"),
        Flag(o, "master"), Flag(o, "isMe"), Int(o, "grade"), Int(o, "raid"), Flag(o, "offline"));
    public static GuildAcceptRow Accept(object o) => new(Text(o, "charSn"), Text(o, "charname"), Text(o, "memberInfo"), Int(o, "trophy"), Text(o, "requestSn"), Text(o, "imgpath"));
    public static GuildSkillRow Skill(object o) => new(Int(o, "id"), Int(o, "type"), Text(o, "skillName"), Text(o, "requireFund"), Flag(o, "isEnough"), Flag(o, "isMaster"),
        Int(o, "saleRate"), Text(o, "skillInfo"), Text(o, "skillDesc"), Int(o, "state"), Text(o, "stateString"), Text(o, "imgpath"), Int(o, "remainCoolSec"),
        Int(o, "remainDurationSec"), Number(o, "rate"));
    public static (int Id, int Cooldown, int Left, double Rate) SkillTime(object o) => (Int(o, "id"), Int(o, "remainCoolSec"), Int(o, "remainDurationSec"), Number(o, "rate"));
    public static string Picture(object o) => Text(o, "imgpath");
    public static GuildEventRow Event(object o) => new(Int(o, "id"), Text(o, "eventName"), Text(o, "maxUserText"), Text(o, "eventDesc"), Text(o, "imgpath"), Int(o, "state"), Flag(o, "isOpenTag"));
    public static GuildNpcRow Npc(object o) => new(Int(o, "type"), Text(o, "shopName"), Text(o, "condition"), Flag(o, "canUpgrade"), Text(o, "upgradeCost"));
    public static (string One, string Two) Facility(object o) => (Text(o, "facility1"), Text(o, "facility2"));
    public static GuildRaidRow Raid(object o) => new(Flag(o, "isComplete"), Text(o, "text"));
    public static GuildSeasonRow Season(object o) => new(Text(o, "seasonName"), Text(o, "combatHistory"), Text(o, "rank"), Int(o, "grade"));
    public static GuildGradeRow Grade(object o) => new(Int(o, "gradeRank"), Text(o, "gradeName"), Int(o, "gradeAuth"));

    public const int Rounds = 5;
    public static GuildMatchRow Match(object o)
    {
        var left = new string[Rounds];
        var right = new string[Rounds];
        var won = new bool[Rounds];
        for (int i = 0; i < Rounds; i++)
        {
            string n = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            left[i] = Text(o, "left" + n);
            right[i] = Text(o, "right" + n);
            won[i] = Flag(o, "result" + n);
        }
        return new(Text(o, "leftSn"), Text(o, "rightSn"), Text(o, "leftGuildName"), Text(o, "rightGuildName"), Text(o, "score"), Flag(o, "isWin"), Flag(o, "isNofight"),
            Text(o, "time"), left, right, won, Text(o, "endedAt"));
    }
}
