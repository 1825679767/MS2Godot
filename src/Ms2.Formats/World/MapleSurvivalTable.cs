using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Ui;

namespace Ms2.Formats.World;

/// <summary>
/// CMapleSurvivalTable (the restored client's maplesurvival.cpp:207-282, GMS loaders 0x6268e0, 0x626d20, 0x627460): the Mushking
/// Royale tables the lobby reads. Load opens each file under table/na/ first, then table/ (ForEachRow, maplesurvival.cpp:153-173:
/// the first folder that holds the file, its &lt;ms2&gt; root, every available row); a missing file gives no rows.
/// <list type="bullet">
/// <item>survivalLevel.xml, survivalLevelExp rows: level, reqExp (read as an unsigned 64-bit number), grade; by level.</item>
/// <item>survivalLevelReward.xml, survivalLevelReward rows (loaded only while the pass mode, feature SurvivalContents03, is off):
/// level and three item id / rank / count triples, a blank attribute 0; by level.</item>
/// <item>mapleSurvivalOpenPeriod.xml, period rows: id, survivalLevelID, survivalRewardID, startTime, endTime, passPrice; by id.</item>
/// </list>
/// A later row of a key replaces the earlier one (std::map operator[]).
/// <item>survivalPassReward.xml and survivalPassReward_paid.xml (loaded only while the pass mode is on): rows of a reward set id and
/// a level with isSpecial and two entries (type, id, value, count as the text the file holds); by set, then level. A season uses the
/// set its period's survivalRewardID names (<see cref="PassRewards"/>).</item>
/// <item>mapleSurvivalSkinInfo.xml, skinInfo rows: id, type, imagePath, mainImagePath, value1, additionalEffectId and Level; by id.</item>
/// </summary>
public sealed class MapleSurvivalTable
{
    public const string LevelFile = "survivallevel.xml", LevelRewardFile = "survivallevelreward.xml", PeriodFile = "maplesurvivalopenperiod.xml",
        PassFreeFile = "survivalpassreward.xml", PassPaidFile = "survivalpassreward_paid.xml", SkinFile = "maplesurvivalskininfo.xml";

    /// <summary>ForEachRow's folders, in the order tried.</summary>
    public static readonly string[] Folders = { "table/na/", "table/" };

    /// <summary>SurvivalLevelData.</summary>
    public sealed record Level(int Number, long ReqExp, int Grade);
    /// <summary>SurvivalLevelReward: the three reward items (id, rank, count); an id of 0 is an empty slot.</summary>
    public sealed record LevelReward(int Number, IReadOnlyList<(int Id, int Rank, int Count)> Items);
    /// <summary>SurvivalOpenPeriod.</summary>
    public sealed record Period(int Id, int LevelId, int RewardId, string StartTime, string EndTime, int PassPrice);

    /// <summary>SurvivalPassRewardEntry: the type ("item", "genderItem", "additionalEffect" or blank) and the comma lists the file holds.</summary>
    public sealed record PassEntry(string Type, string Id, string Value, string Count);
    /// <summary>SurvivalPassReward: one level of a reward set.</summary>
    public sealed record PassReward(int Id, int Level, bool Special, IReadOnlyList<PassEntry> Entries);
    /// <summary>SurvivalSkinInfo.</summary>
    public sealed record SkinInfo(int Id, string Type, string ImagePath, string MainImagePath, int Value1, int EffectId, int EffectLevel)
    {
        /// <summary>The slot of the medal's type: 0 tail, 1 riding, 2 gliding, -1 for any other.</summary>
        public int Slot => Type switch { "effectTail" => 0, "riding" => 1, "gliding" => 2, _ => -1 };
    }

    readonly Dictionary<int, Level> levels = new();
    readonly Dictionary<int, Dictionary<int, PassReward>> passFree = new(), passPaid = new();
    readonly Dictionary<int, SkinInfo> skins = new();
    readonly Dictionary<int, LevelReward> levelRewards = new();
    readonly Dictionary<int, Period> periods = new();

    public IReadOnlyDictionary<int, Level> Levels => levels;
    public IReadOnlyDictionary<int, LevelReward> LevelRewards => levelRewards;
    public IReadOnlyDictionary<int, Period> Periods => periods;
    public IReadOnlyDictionary<int, SkinInfo> Skins => skins;

    static readonly IReadOnlyDictionary<int, PassReward> NoRewards = new Dictionary<int, PassReward>();

    /// <summary>PassRewards (maplesurvival.cpp:284-294): the levels of the reward set the season's period names, free or paid; empty
    /// without the period or the set.</summary>
    public IReadOnlyDictionary<int, PassReward> PassRewards(bool paid, int seasonId)
    {
        if (!periods.TryGetValue(seasonId, out var period)) return NoRewards;
        return (paid ? passPaid : passFree).TryGetValue(period.RewardId, out var set) ? set : NoRewards;
    }

    /// <summary>The tables of a data set; <paramref name="passMode"/> is feature SurvivalContents03 (the level rewards are skipped
    /// when it is on).</summary>
    public MapleSurvivalTable(PackSet packs, bool passMode)
        : this(Doc(packs, LevelFile), passMode ? null : Doc(packs, LevelRewardFile), Doc(packs, PeriodFile),
            packs == null ? null : (Func<XElement, bool>)(e => FeatureElements.IsAvailable(packs, e)),
            passMode ? Doc(packs, PassFreeFile) : null, passMode ? Doc(packs, PassPaidFile) : null, Doc(packs, SkinFile)) { }

    /// <summary>The tables from the files themselves (tests): a null document is a missing file; <paramref name="available"/> is
    /// IsElementAvailable (every row when null).</summary>
    public MapleSurvivalTable(XDocument level, XDocument levelReward, XDocument period, Func<XElement, bool> available,
        XDocument passFreeDoc = null, XDocument passPaidDoc = null, XDocument skinDoc = null)
    {
        available ??= _ => true;
        foreach (var e in Rows(level, "survivalLevelExp", available))
        {
            int n = Int(e, "level");
            levels[n] = new Level(n, (long)ULong(e, "reqExp"), Int(e, "grade"));
        }
        foreach (var e in Rows(levelReward, "survivalLevelReward", available))
        {
            int n = Int(e, "level");
            var items = new (int, int, int)[3];
            for (int i = 0; i < 3; i++)
                items[i] = (Int(e, "rewardItemID" + (i + 1)), Int(e, "rewardItemRank" + (i + 1)), Int(e, "rewardItemCount" + (i + 1)));
            levelRewards[n] = new LevelReward(n, items);
        }
        foreach (var e in Rows(period, "period", available))
        {
            int id = Int(e, "id");
            periods[id] = new Period(id, Int(e, "survivalLevelID"), Int(e, "survivalRewardID"),
                (string)e.Attribute("startTime") ?? "", (string)e.Attribute("endTime") ?? "", Int(e, "passPrice"));
        }
        LoadPass(passFreeDoc, passFree, available);
        LoadPass(passPaidDoc, passPaid, available);
        foreach (var e in Rows(skinDoc, "skinInfo", available))
        {
            int id = Int(e, "id");
            skins[id] = new SkinInfo(id, (string)e.Attribute("type") ?? "", (string)e.Attribute("imagePath") ?? "",
                (string)e.Attribute("mainImagePath") ?? "", Int(e, "value1"), Int(e, "additionalEffectId"), Int(e, "additionalEffectLevel"));
        }
    }

    /// <summary>One open time of the mode: its period's start and end.</summary>
    public readonly record struct OpenTime(DateTime Start, DateTime End);
    List<OpenTime> openTimes;
    /// <summary>The periods' start and end times, in the file's order.</summary>
    IReadOnlyList<OpenTime> OpenTimes
    {
        get
        {
            if (openTimes != null) return openTimes;
            var list = new List<OpenTime>();
            foreach (var p in periods.Values)
            {
                var v = PeriodParts(p.StartTime, p.EndTime);
                if (Time(v, 0) is { } s && Time(v, 5) is { } e) list.Add(new(s, e));
            }
            return openTimes = list;
        }
    }

    static DateTime? Time(int[] v, int at) =>
        v[at] is < 1 or > 9999 || v[at + 1] is < 1 or > 12 || v[at + 2] < 1 || v[at + 2] > DateTime.DaysInMonth(v[at], v[at + 1])
            || v[at + 3] is < 0 or > 23 || v[at + 4] is < 0 or > 59
            ? null : new DateTime(v[at], v[at + 1], v[at + 2], v[at + 3], v[at + 4], 0);

    /// <summary>Global CSurvivalTable::IsOpen (@0x14048a7f0): the periods in order, a period not begun ends the search, one that has
    /// not ended is open.</summary>
    public bool IsOpen(DateTime now)
    {
        foreach (var t in OpenTimes)
        {
            if (t.Start > now) return false;
            if (now < t.End) return true;
        }
        return false;
    }

    /// <summary>Global CSurvivalTable::GetPeriod(now): the period running now, found as <see cref="IsOpen"/> does; null without one.</summary>
    public Period Running(DateTime now)
    {
        foreach (var p in periods.Values)
        {
            var v = PeriodParts(p.StartTime, p.EndTime);
            if (Time(v, 0) is not { } start || Time(v, 5) is not { } end) continue;
            if (start > now) return null;
            if (now < end) return p;
        }
        return null;
    }

    /// <summary>The period whose pass is on sale on the global client: the one running now, else the one of the season the server
    /// sent (its table's only period ended in 2018, the same choice as the manager's open rule).</summary>
    public Period OnSale(DateTime now, int seasonId) => Running(now) ?? periods.GetValueOrDefault(seasonId);

    /// <summary>Global CSurvivalTable::GetOpenTime (@0x14048a8c0): the first period not begun yet, null without one.</summary>
    public OpenTime? NextOpen(DateTime now)
    {
        foreach (var t in OpenTimes)
            if (t.Start > now) return t;
        return null;
    }

    /// <summary>Global CSurvivalTable::GetPassEffects (@0x14048a490): the additional effects (id, level) the season's free rewards give
    /// up to the claimed free level, then the paid rewards' up to the claimed paid level, each by level.</summary>
    public IReadOnlyList<(int Id, int Level)> PassEffects(int seasonId, int freeClaimed, int paidClaimed)
    {
        var list = new List<(int, int)>();
        foreach (var (paid, claimed) in new[] { (false, freeClaimed), (true, paidClaimed) })
            foreach (var r in PassRewards(paid, seasonId).Values.Where(r => r.Level <= claimed).OrderBy(r => r.Level))
                foreach (var e in r.Entries)
                    if (e.Type == "additionalEffect" && int.TryParse(e.Id, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id))
                        list.Add((id, int.TryParse(e.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int lv) ? lv : 0));
        return list;
    }

    static void LoadPass(XDocument doc, Dictionary<int, Dictionary<int, PassReward>> into, Func<XElement, bool> available)
    {
        foreach (var e in Rows(doc, "survivalPassReward", available))
        {
            int id = Int(e, "id"), level = Int(e, "level");
            var entries = new PassEntry[2];
            for (int i = 0; i < 2; i++)
            {
                string n = (i + 1).ToString(CultureInfo.InvariantCulture);
                entries[i] = new PassEntry((string)e.Attribute("type" + n) ?? "", (string)e.Attribute("id" + n) ?? "",
                    (string)e.Attribute("value" + n) ?? "", (string)e.Attribute("count" + n) ?? "");
            }
            if (!into.TryGetValue(id, out var set)) into[id] = set = new Dictionary<int, PassReward>();
            set[level] = new PassReward(id, level, Int(e, "isSpecial") != 0, entries);   // the tables hold several sets; a season uses one
        }
    }

    /// <summary>The first of <see cref="Folders"/> holding the file, parsed; null when none does.</summary>
    static XDocument Doc(PackSet packs, string file)
    {
        if (packs == null) return null;
        foreach (var dir in Folders)
            if (packs.Exists("Xml", dir + file)) return PackXml.Parse(packs.Read("Xml", dir + file));
        return null;
    }

    static IEnumerable<XElement> Rows(XDocument doc, string element, Func<XElement, bool> available)
    {
        if (doc?.Root is not { Name.LocalName: "ms2" } root) yield break;
        foreach (var e in root.Elements(element))
            if (available(e)) yield return e;
    }

    /// <summary>AttrInt: the attribute's leading integer, 0 when blank or missing (_wtoi).</summary>
    static int Int(XElement e, string name) =>
        int.TryParse(((string)e.Attribute(name) ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;

    /// <summary>ParseUInt64W: the attribute as an unsigned 64-bit number, 0 when blank or missing.</summary>
    static ulong ULong(XElement e, string name) =>
        ulong.TryParse(((string)e.Attribute(name) ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong v) ? v : 0;

    /// <summary>
    /// The constant MapleSurvivalSeasonRewardUrl (OpenMapleSurvivalSeasonRewardUrl, maplesurvival.cpp:977-995): the first available
    /// &lt;v&gt; row of table/constants.xml (that folder only) with that key, its value; "" without one.
    /// </summary>
    public static string SeasonRewardUrl(PackSet packs)
    {
        const string file = "table/constants.xml";
        if (packs == null || !packs.Exists("Xml", file)) return "";
        return SeasonRewardUrl(PackXml.Parse(packs.Read("Xml", file)), e => FeatureElements.IsAvailable(packs, e));
    }

    /// <summary>The constant from the constants document itself (tests).</summary>
    public static string SeasonRewardUrl(XDocument constants, Func<XElement, bool> available)
    {
        available ??= _ => true;
        foreach (var e in Rows(constants, "v", available))
            if ((string)e.Attribute("key") == "MapleSurvivalSeasonRewardUrl") return (string)e.Attribute("value") ?? "";
        return "";
    }

    /// <summary>The season period text's ten numbers (the restored lobby's SplitTime, maplesurvivaldialog.cpp:76-80): year, month,
    /// day, hour, minute of "yyyy-mm-dd-hh-mm" start, then of end; a part that does not parse and the parts after it are 0.</summary>
    public static int[] PeriodParts(string start, string end)
    {
        var v = new int[10];
        Split(start, v, 0);
        Split(end, v, 5);
        return v;
    }

    static void Split(string text, int[] v, int at)
    {
        var parts = (text ?? "").Split('-');
        for (int i = 0; i < 5 && i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out int n)) return;
            v[at + i] = n;
        }
    }
}
