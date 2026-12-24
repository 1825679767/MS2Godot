using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Quest;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// CQuest::ShowRewards (@0x1416c7310, questmanager_1.cpp:318-386), run by CQuest::DecodeStart (reward 0) and CQuest::Complete
/// (reward 1): the reward notify's exp, meso and item toasts and the event bonus chat line, over every quest of MS2_DATA
/// (KMS2_DEV or KMS2) and MS2_GMS2_DATA (GMS2), wired to the quest book as the HUD does.
/// </summary>
[NonParallelizable]
[DataFixture]
public class QuestRewardNoticeTests
{
    sealed class State : IQuestState
    {
        public IReadOnlyList<Ms2.Quest.QuestRecord> Records => new List<Ms2.Quest.QuestRecord>();
        public Ms2.Quest.QuestRecord Get(int questId) => null;
        public bool CanStart(int questId) => false;
        public int PlayerLevel => 50;
        public long CharacterId => 1;
        public bool NpcFieldOpen(int npcId, int fieldId) => false;
    }

    sealed class Rig
    {
        public readonly QuestBook Book = new();
        public readonly QuestNotices Notices;
        public readonly List<string> Log = new();
        public readonly Dictionary<int, (bool Special, string Tag)?> Stamps = new();
        public Rig(QuestTable table)
        {
            var state = new State();
            Notices = new QuestNotices(table, Book, () => state)
            {
                Line = (s, k) => Log.Add("line " + k + " " + s),
                CommonById = id => "common" + id,
                PlayerLevel = () => 50,
                JobGroup = () => 7,
                ItemFitsJob = (id, job) => id % 2 == 0 && job == 7,           // some choice items fit, some do not
                ShowExpToast = (e, b) => Log.Add($"exp {e} {b}"),
                ShowMoneyToast = (m, b) => Log.Add($"money {m} {b}"),
                ShowItemToast = (i, c) => Log.Add($"item {i} {c}"),
                ShowIconToast = (icon, m, e) => Log.Add($"icon {icon} {e} {m}"),
                ShowSkillPointToast = (p, j) => Log.Add($"skillpoint {p} {j}"),
                ShowStatPointToast = p => Log.Add($"statpoint {p}"),
                StampOf = id => Stamps.TryGetValue(id, out var st) ? st : null,
                ShowStampToast = (m, special, tag) => Log.Add($"stamp {special} {tag} {m}"),
            };
            // as HudScene.QuestEvents: ShowRewards(0) inside Started, ShowRewards(1) inside Rewarded
            Book.Started += Notices.Started;
            Book.Rewarded += Notices.Rewarded;
        }
        public void Start(QuestData d) => Book.Apply(new QuestMessage.Start(d.Id, 1, false, new long[d.Conditions.Count]));
        public void Complete(int id) => Book.Apply(new QuestMessage.Complete(id, 1, 2));
    }

    static QuestTable Table(string region) => QuestTable.Load(TestData.Packs(DataSets.Dir()), new[] { "en" }, region, _ => true);

    /// <summary>A daily pick mission: CDailyMission::Complete adds its mission point line after CQuest::Complete.</summary>
    static bool MissionLine(QuestData d) => d.Type == 3 && d.GuideType is 3 or 4;

    /// <summary>A wedding quest with wedding exp: CWeddingMission::ShowRewards adds the icon toast after CQuest::ShowRewards.</summary>
    static bool WeddingToast(QuestData d) => d.Type == 10 && d.Complete.WeddingExp != 0;

    /// <summary>What the client's Complete shows for a quest: ShowRewards(1)'s exp, meso and the choice items that fit, in that
    /// order, then a daily pick mission's mission point line (unit_140d72a60_questmissionclasses.cpp:130-135).</summary>
    static List<string> ExpectedComplete(QuestTable table, QuestData d, int hotTime, int saIgnore = 10, int guildNpcLevel = 0)
    {
        var want = new List<string>();
        var ctx = new QuestRewards.Context(50, guildNpcLevel);
        long exp = table.Rewards.Exp(d, ctx);
        if (exp != 0)
        {
            long extra = d.Level >= saIgnore ? (long)((float)exp * (1.0f + hotTime / 1000.0f) - (float)exp) : 0;
            want.Add($"exp {exp} {extra}");
        }
        long meso = table.Rewards.Meso(d, ctx);
        if (meso != 0) want.Add($"money {meso} 0");
        foreach (var item in d.Complete.Given(id => id % 2 == 0)) want.Add($"item {item.ItemId} {item.Rank}");
        if (WeddingToast(d))
            want.Add($"icon {QuestNotices.WeddingExpIcon} 0 {ClientFormat.Format(table.Common("s_system_quest_reward_wedding_exp") ?? "", d.Complete.WeddingExp)}");
        if (MissionLine(d))
            want.Add($"line {QuestNotices.MissionPointLine} {ClientFormat.Format(table.Common("s_daily_mission_reward_mission_point") ?? "", d.Complete.MissionPoint)}");
        return want;
    }

    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void EveryQuestAcceptShowsItsAcceptItemsOnly(string variable, string region)
    {
        var table = Table(region);
        int withItems = 0, rankNotCount = 0;
        var problems = new List<string>();
        foreach (var d in table.Quests)
        {
            var r = new Rig(table);
            r.Start(d);
            // no exp, meso or line on accept, and no filter but the job of the global job list; the rank is the grade
            var want = d.AcceptRewards.Where((x, at) => at < (d.AcceptForEveryone ?? int.MaxValue) || x.ItemId % 2 == 0).Select(i => $"item {i.ItemId} {i.Rank}").ToList();
            if (want.Count != 0) withItems++;
            rankNotCount += d.AcceptRewards.Count(i => i.Rank != i.Count);
            if (!r.Log.SequenceEqual(want)) problems.Add($"{d.Id}: {string.Join("|", r.Log)} != {string.Join("|", want)}");
        }
        Assert.That(problems, Is.Empty, string.Join("\n", problems.Take(20)));
        Assert.That(withItems, Is.GreaterThan(0), "the data has quests with accept items");
        Assert.That(rankNotCount, Is.GreaterThan(0), "the data has accept items whose rank differs from their count, so the grade is checked");
    }

    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void EveryQuestCompleteShowsExpMesoAndTheFittingChoiceItems(string variable, string region)
    {
        var table = Table(region);
        int exps = 0, mesos = 0, items = 0, filtered = 0, missions = 0, weddings = 0, rankNotCount = 0;
        var problems = new List<string>();
        foreach (var d in table.Quests)
        {
            var r = new Rig(table);
            r.Notices.HotTimeTotal = all => 100;                 // the quest exp ability's 10 percent
            r.Start(d);
            r.Log.Clear();
            r.Complete(d.Id);
            var want = ExpectedComplete(table, d, 100);
            exps += want.Count(w => w.StartsWith("exp")); mesos += want.Count(w => w.StartsWith("money")); items += want.Count(w => w.StartsWith("item"));
            filtered += d.Complete.ChoiceRewards.Count(i => i.ItemId % 2 != 0);
            rankNotCount += d.Complete.ChoiceRewards.Count(i => i.ItemId != 0 && i.ItemId % 2 == 0 && i.Rank != i.Count);
            if (MissionLine(d) && want.Count > 1) missions++;
            if (WeddingToast(d)) weddings++;
            if (!r.Log.SequenceEqual(want)) problems.Add($"{d.Id}: {string.Join("|", r.Log)} != {string.Join("|", want)}");
        }
        Assert.That(problems, Is.Empty, string.Join("\n", problems.Take(20)));
        Assert.That(exps, Is.GreaterThan(0));
        Assert.That(mesos, Is.GreaterThan(0));
        Assert.That(items, Is.GreaterThan(0));
        Assert.That(filtered, Is.GreaterThan(0), "the job filter dropped some choice items");
        Assert.That(rankNotCount, Is.GreaterThan(0), "the data has shown choice items whose rank differs from their count, so the grade is checked");
        Assert.That(missions, Is.GreaterThan(0), "daily pick missions with toasts before their mission point line");
        Assert.That(weddings, Is.GreaterThan(0), "wedding quests with the wedding exp toast");
        TestContext.Out.WriteLine($"{weddings} wedding exp toasts, {table.Quests.Count(q => q.Complete.WeddingExp != 0 && q.Type != 10)} wedding exp rows outside type 10");
    }

    /// <summary>A guild quest (type 6) scales its exp and meso by the guild's npc level factor (Unk_QuestRewardCalc's
    /// m_guildNpcLevel, CGuildManager::GetNpcLevel(6)): the toasts read the level, not 0.</summary>
    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void GuildQuestToastsReadTheGuildNpcLevel(string variable, string region)
    {
        var table = Table(region);
        int raised = 0;
        var problems = new List<string>();
        foreach (var d in table.Quests.Where(q => q.Type == 6))
        {
            foreach (int level in new[] { 1, 5, 10 })
            {
                var r = new Rig(table);
                r.Notices.GuildNpcLevel = () => level;
                r.Start(d); r.Log.Clear(); r.Complete(d.Id);
                var want = ExpectedComplete(table, d, 0, guildNpcLevel: level);
                if (!want.SequenceEqual(ExpectedComplete(table, d, 0))) raised++;
                if (!r.Log.SequenceEqual(want)) problems.Add($"{d.Id} level {level}: {string.Join("|", r.Log)} != {string.Join("|", want)}");
            }
        }
        Assert.That(problems, Is.Empty, string.Join("\n", problems.Take(20)));
        Assert.That(raised, Is.GreaterThan(0), "some guild quest toast differs with a guild npc level");
    }

    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void TheEventRatesRaiseTheToastsAndAddTheBonusLine(string variable, string region)
    {
        var table = Table(region);
        var d = table.Quests.First(q => !MissionLine(q) && table.Rewards.Exp(q, new QuestRewards.Context(50, 0)) != 0 && table.Rewards.Meso(q, new QuestRewards.Context(50, 0)) != 0);
        var plain = new Rig(table);
        plain.Start(d); plain.Log.Clear(); plain.Complete(d.Id);
        Assert.That(plain.Log.Any(l => l.StartsWith("line ")), Is.False, "no event: no bonus line");

        var r = new Rig(table);
        r.Notices.AdditionalRate = (type, sub, i) => type != d.Type || sub != d.Repeat ? 0 : i == 0 ? 5000u : i == 1 ? 10000u : 0;
        r.Start(d); r.Log.Clear(); r.Complete(d.Id);
        long exp = table.Rewards.Exp(d, new QuestRewards.Context(50, 0)), meso = table.Rewards.Meso(d, new QuestRewards.Context(50, 0));
        Assert.That(r.Log, Does.Contain($"exp {(long)((float)exp * 1.5f)} 0"));
        Assert.That(r.Log, Does.Contain($"money {(long)((float)meso * 2.0f)} 0"), "the meso rate of the quest's own key");
        Assert.That(r.Log.Last(), Is.EqualTo($"line {QuestNotices.SystemLine} {table.Common(QuestNotices.AdditionalRewardKey)}"));

        // an accept shows no bonus line even with an event (only reward 1 adds it)
        var a = new Rig(table);
        a.Notices.AdditionalRate = (_, _, _) => 5000;
        a.Start(d);
        Assert.That(a.Log.Any(l => l.StartsWith("line ")), Is.False);

        // an item rate of a complete's toast sets the flag
        var item = table.Quests.FirstOrDefault(q => !MissionLine(q) && q.Complete.ChoiceRewards.Any(c => c.ItemId != 0 && c.ItemId % 2 == 0));
        if (item != null)
        {
            var i = new Rig(table);
            int wanted = item.Complete.ChoiceRewards.First(c => c.ItemId != 0 && c.ItemId % 2 == 0).ItemId;
            i.Notices.AdditionalItemRate = (_, _, id) => id == wanted ? 1u : 0;
            i.Start(item); i.Log.Clear(); i.Complete(item.Id);
            Assert.That(i.Log.Last(), Does.StartWith($"line {QuestNotices.SystemLine} "));
        }
    }

    /// <summary>Every (type, repeat) key of the quest tables, through the game event: a QuestAdditionalReward packet raises the exp toast
    /// of a quest of that key (GetQuestAdditionalRewardRate index 0) and adds the bonus line, and leaves a quest of another key alone.</summary>
    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void AGameEventsRatesReachTheToastsOfEveryQuestKey(string variable, string region)
    {
        var table = Table(region);
        var ctx = new QuestRewards.Context(50, 0);
        var problems = new List<string>();
        int keys = 0, checkedKeys = 0;
        foreach (var group in table.Quests.GroupBy(q => (q.Type, q.Repeat)))
        {
            keys++;
            var d = group.FirstOrDefault(q => !MissionLine(q) && table.Rewards.Exp(q, ctx) != 0);
            if (d == null) continue;
            checkedKeys++;
            var w = new ByteWriter();
            w.WriteByte(1); w.WriteInt(1);
            w.WriteUnicodeString("QuestAdditionalReward"); w.WriteInt(1); w.WriteShort((short)d.Type); w.WriteShort((short)d.Repeat);
            for (int i = 0; i < 8; i++) w.WriteInt(i == 0 ? 5000 : 0);
            w.WriteInt(0);
            var m = GameEventMessage.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()));
            var store = new QuestAdditionalRewards();
            store.Apply(m);
            var r = new Rig(table);
            r.Notices.AdditionalRate = store.Rate;
            r.Start(d); r.Log.Clear(); r.Complete(d.Id);
            long exp = table.Rewards.Exp(d, ctx);
            string want = $"exp {(long)((float)exp * 1.5f)} 0";
            if (!r.Log.Contains(want)) problems.Add($"type {d.Type} repeat {d.Repeat}: quest {d.Id} lacks '{want}': {string.Join(" | ", r.Log)}");
            if (r.Log.Count == 0 || !r.Log.Last().StartsWith($"line {QuestNotices.SystemLine} ")) problems.Add($"type {d.Type} repeat {d.Repeat}: quest {d.Id} has no bonus line");
            var other = new Rig(table);
            other.Notices.AdditionalRate = (t, s, i) => store.Rate(t, s + 1000, i);
            other.Start(d); other.Log.Clear(); other.Complete(d.Id);
            if (!other.Log.Contains($"exp {exp} 0") && other.Log.Any(l => l.StartsWith("exp "))) problems.Add($"type {d.Type} repeat {d.Repeat}: another key changed the toast");
        }
        TestContext.Out.WriteLine($"quest keys {keys}, checked {checkedKeys}, problems {problems.Count}");
        Assert.That(problems, Is.Empty, string.Join("\n", problems.Take(20)));
        Assert.That(checkedKeys, Is.GreaterThan(3));
    }

    /// <summary>CFieldMission::Complete (@0x140d72df0): the field missions completed so far (CountCompletedQuests80) pick the round of
    /// CFieldMissionTable; a skill point round shows the skill point toast and its line, a stat point round the stat point toast and its
    /// line, after the exp, meso and item toasts. Every field mission quest of the data, completed one after the other.</summary>
    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void EveryFieldMissionCompleteShowsItsRoundsPointToast(string variable, string region)
    {
        var table = Table(region);
        var rounds = Ms2.Ui.WorldMap.FieldMissionTable.Load(TestData.Packs(DataSets.Dir()));
        var missions = table.Quests.Where(q => q.Type == 4).OrderBy(q => q.Id).ToList();
        var r = new Rig(table);
        r.Book.QuestInfo = id => table.Quest(id) is { } q ? new QuestBook.QuestInfoRow(q.Type, q.Repeat, 0) : null;
        r.Notices.FieldMissionReward = rounds.GetReward;
        var problems = new List<string>();
        int skill = 0, skillSub = 0, stat = 0, plain = 0, n = 0;
        foreach (var d in missions)
        {
            n++;
            r.Start(d); r.Log.Clear(); r.Complete(d.Id);
            var want = new List<string>();
            var row = rounds.GetReward(n);
            string text = null;
            if (row is { Type: 3 })
            {
                want.Add($"skillpoint {row.Value} {row.SubJobLevel}");
                text = ClientFormat.Format(table.Common(row.SubJobLevel == 2 ? "s_reward_notify_skill_point_sub_1" : "s_reward_notify_skill_point") ?? "", row.Value);
                if (row.SubJobLevel == 2) skillSub++; else skill++;
            }
            else if (row is { Type: 2 })
            {
                want.Add($"statpoint {row.Value}");
                text = ClientFormat.Format(table.Common("s_reward_notify_stat_point") ?? "", row.Value);
                stat++;
            }
            else plain++;
            if (text != null) want.Add($"line {QuestNotices.SystemLine} {text}");
            // the exp, meso and item toasts of ShowRewards(1) come first, the point toast is last
            var tail = r.Log.Skip(Math.Max(0, r.Log.Count - want.Count)).ToList();
            if (!tail.SequenceEqual(want)) problems.Add($"mission {n} ({d.Id}): {string.Join(" | ", r.Log)} != ..{string.Join(" | ", want)}");
            if (want.Count == 0 && r.Log.Any(l => l.StartsWith("skillpoint") || l.StartsWith("statpoint"))) problems.Add($"mission {n} ({d.Id}): a point toast without a point round");
        }
        TestContext.Out.WriteLine($"field missions {missions.Count}, rounds {rounds.Rewards.Count}, skill {skill}, sub skill {skillSub}, stat {stat}, other {plain}");
        Assert.That(problems, Is.Empty, string.Join("\n", problems.Take(20)));
        Assert.That(skill + skillSub + stat, Is.GreaterThan(0), "the data has a point round among the field missions");
    }

    /// <summary>The data's field mission rounds are stat point rounds only; the skill point rounds (a sub job level 0 and 1 row) are
    /// read from a table of the same shape: sub job level 1 is the client's sub job 2 and has its own text.</summary>
    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void ASkillPointRoundShowsItsToastAndTheTextOfItsSubJob(string variable, string region)
    {
        var table = Table(region);
        var rounds = Ms2.Ui.WorldMap.FieldMissionTable.Parse(System.Xml.Linq.XDocument.Parse(
            "<ms2><round mission=\"1\" type=\"skillpoint\" value=\"3\"/><round mission=\"2\" type=\"skillpoint\" value=\"5\" subJobLevel=\"1\"/>"
            + "<round mission=\"3\" type=\"item\" value=\"20000001,1,2\"/></ms2>"));
        var missions = table.Quests.Where(q => q.Type == 4).OrderBy(q => q.Id).Take(4).ToList();
        var r = new Rig(table);
        r.Book.QuestInfo = id => table.Quest(id) is { } q ? new QuestBook.QuestInfoRow(q.Type, q.Repeat, 0) : null;
        r.Notices.FieldMissionReward = rounds.GetReward;
        var seen = new List<string>();
        foreach (var d in missions)
        {
            r.Start(d); r.Log.Clear(); r.Complete(d.Id);
            seen.Add(string.Join("|", r.Log.Where(l => l.StartsWith("skillpoint") || l.StartsWith("statpoint") || l.StartsWith("line"))));
        }
        string one = ClientFormat.Format(table.Common("s_reward_notify_skill_point") ?? "", 3);
        string two = ClientFormat.Format(table.Common("s_reward_notify_skill_point_sub_1") ?? "", 5);
        Assert.That(seen[0], Does.Contain($"skillpoint 3 1|line {QuestNotices.SystemLine} {one}"));
        Assert.That(seen[1], Does.Contain($"skillpoint 5 2|line {QuestNotices.SystemLine} {two}"));
        Assert.That(seen[2], Does.Not.Contain("point"), "an item round shows no point toast (mode 0x1a shows it)");
        Assert.That(seen[3], Does.Not.Contain("point"), "no round, no toast");
        Assert.That(one, Is.Not.EqualTo(two));
        r.Notices.HasRewardNotify = () => false;
        r.Log.Clear();
        var again = new Rig(table) { };
        again.Notices.HasRewardNotify = () => false;
        again.Book.QuestInfo = r.Book.QuestInfo;
        again.Notices.FieldMissionReward = rounds.GetReward;
        again.Start(missions[0]); again.Log.Clear(); again.Complete(missions[0].Id);
        Assert.That(again.Log.Any(l => l.StartsWith("skillpoint") || l.Contains(one)), Is.False, "no reward notify, no toast");
    }

    /// <summary>CEventMission::Complete (@0x140d73190): an event mission of kind 2 (m_78) shows the stamp notice after CQuest::Complete when
    /// the stamp event has a stamp for it, with the special flag and tag of the event; kinds 0 and 1 and the other quest types show none.
    /// Every event mission quest of the data, with and without a stamp.</summary>
    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void EveryStampEventMissionShowsItsStampNotice(string variable, string region)
    {
        var table = Table(region);
        string template = table.Common("s_stampevent_quest_complete");
        Assert.That(template, Is.Not.Null.And.Not.Empty, "the text of the notice is in the data");
        var problems = new List<string>();
        int stamp = 0, other = 0, special = 0;
        var events = table.Quests.Where(q => q.Type == 5).OrderBy(q => q.Id).ToList();
        foreach (var d in events)
        {
            var r = new Rig(table);
            r.Book.QuestInfo = id => table.Quest(id) is { } q ? new QuestBook.QuestInfoRow(q.Type, q.Repeat, 0) : null;
            bool isSpecial = d.Id % 2 == 0;
            r.Stamps[d.Id] = (isSpecial, "tag" + d.Id);
            r.Start(d); r.Log.Clear(); r.Complete(d.Id);
            var got = r.Log.Where(l => l.StartsWith("stamp ")).ToList();
            if (d.EventMission == 2)
            {
                string want = $"stamp {(isSpecial ? 1 : 0)} tag{d.Id} {ClientFormat.Format(template, table.QuestName(d.Id))}";
                if (got.Count != 1 || got[0] != want) problems.Add($"{d.Id}: {string.Join(" | ", got)} != {want}");
                if (r.Log.Last() != want) problems.Add($"{d.Id}: the stamp notice is not after the reward toasts");
                stamp++; if (isSpecial) special++;
                // no stamp event for the quest (GetStampFlag -1): no notice
                var none = new Rig(table);
                none.Book.QuestInfo = r.Book.QuestInfo;
                none.Start(d); none.Log.Clear(); none.Complete(d.Id);
                if (none.Log.Any(l => l.StartsWith("stamp "))) problems.Add($"{d.Id}: a stamp notice without a stamp");
                // no reward notify window: no notice
                var off = new Rig(table);
                off.Book.QuestInfo = r.Book.QuestInfo;
                off.Notices.HasRewardNotify = () => false;
                off.Stamps[d.Id] = (true, "x");
                off.Start(d); off.Log.Clear(); off.Complete(d.Id);
                if (off.Log.Any(l => l.StartsWith("stamp "))) problems.Add($"{d.Id}: a stamp notice without the reward notify");
            }
            else
            {
                other++;
                if (got.Count != 0) problems.Add($"{d.Id} (event mission {d.EventMission}): a stamp notice");
            }
        }
        // the other quest types never show it, even with a stamp row for the id: every one of them, on one rig
        var rest = new Rig(table);
        rest.Book.QuestInfo = id => table.Quest(id) is { } q ? new QuestBook.QuestInfoRow(q.Type, q.Repeat, 0) : null;
        foreach (var d in table.Quests.Where(q => q.Type != 5))
        {
            rest.Stamps[d.Id] = (true, "x");
            rest.Start(d); rest.Log.Clear(); rest.Complete(d.Id);
            if (rest.Log.Any(l => l.StartsWith("stamp "))) problems.Add($"{d.Id} (type {d.Type}): a stamp notice");
        }
        TestContext.Out.WriteLine($"event missions {events.Count}: stamp kind {stamp} (special {special}), other kinds {other}");
        Assert.That(problems, Is.Empty, string.Join("\n", problems.Take(20)));
    }

    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void TheHotTimeBonusIsForQuestsFromTheIgnoreLevelUp(string variable, string region)
    {
        var table = Table(region);
        int low = 0, high = 0, big = 0;
        foreach (var d in table.Quests)
        {
            if (table.Rewards.Exp(d, new QuestRewards.Context(50, 0)) == 0) continue;
            var r = new Rig(table);
            r.Notices.HotTimeTotal = all => 250;
            r.Start(d); r.Log.Clear(); r.Complete(d.Id);
            string toast = r.Log.First(l => l.StartsWith("exp "));
            long extra = long.Parse(toast.Split(' ')[2]), exp = long.Parse(toast.Split(' ')[1]);
            if (d.Level < 10) { low++; Assert.That(extra, Is.EqualTo(0), $"quest {d.Id} level {d.Level}"); }
            else
            {
                high++;
                Assert.That(extra, Is.EqualTo((long)((float)exp * 1.25f - (float)exp)), $"quest {d.Id} level {d.Level}");   // a tiny exp rounds the extra to 0
                if (extra > 0) big++;
            }
        }
        Assert.That(big, Is.GreaterThan(0));
        TestContext.Out.WriteLine($"{low} quests under the ignore level, {high} from it");
    }

    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void WithoutThePlayerOrTheQuestNothingIsShown(string variable, string region)
    {
        var table = Table(region);
        var d = table.Quests.First(q => !MissionLine(q) && table.Rewards.Exp(q, new QuestRewards.Context(50, 0)) != 0);
        var r = new Rig(table);
        r.Notices.HasLocalPlayer = () => false;
        r.Start(d); r.Complete(d.Id);
        Assert.That(r.Log, Is.Empty);
        r.Notices.HasLocalPlayer = () => true;
        r.Notices.ShowRewards(-12345, 1);                        // no data: the client returns
        Assert.That(r.Log, Is.Empty);
        // no reward notify: no toasts, the bonus line stays
        r.Notices.HasRewardNotify = () => false;
        r.Notices.AdditionalRate = (_, _, _) => 1;
        r.Notices.ShowRewards(d.Id, 1);
        Assert.That(r.Log.Count, Is.EqualTo(1));
        Assert.That(r.Log[0], Does.StartWith("line "));
    }

    /// <summary>The global client adds the hot time of the quest exp (0x31) and of the quest meso (0x32), a rate and a flat value, from the
    /// ignore level up (@0x140be1670); the Korean one shows no bonus beside the meso.</summary>
    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void TheGlobalHotTimeIsAddedToTheExpAndTheMeso(string variable, string region)
    {
        var table = Table(region);
        int low = 0, high = 0;
        foreach (var d in table.Quests)
        {
            if (table.Rewards.Meso(d, new QuestRewards.Context(50, 0)) == 0 || table.Rewards.Exp(d, new QuestRewards.Context(50, 0)) == 0) continue;
            (long Value, long Extra) Toast(string kind, Func<int, (float, float)?> added)
            {
                var r = new Rig(table);
                if (added != null) r.Notices.HotTimeAdded = added;
                r.Start(d); r.Log.Clear(); r.Complete(d.Id);
                var p = r.Log.First(l => l.StartsWith(kind + " ")).Split(' ');
                return (long.Parse(p[1]), long.Parse(p[2]));
            }
            (float, float)? Both(int type) => type == 0x31 ? (0.25f, 5f) : (0.5f, 7.9f);
            var (money, exp) = (Toast("money", Both), Toast("exp", Both));
            bool on = d.Level >= 10;
            if (on) high++; else low++;
            Assert.That(money.Extra, Is.EqualTo(on ? (long)((float)money.Value * 1.5f + 7f - (float)money.Value) : 0), $"quest {d.Id}");
            Assert.That(exp.Extra, Is.EqualTo(on ? (long)((float)exp.Value * 1.25f + 5f - (float)exp.Value) : 0), $"quest {d.Id}");
            Assert.That(Toast("money", null).Extra, Is.EqualTo(0), $"quest {d.Id}");
        }
        Assert.That((low > 0, high > 0), Is.EqualTo((true, true)));
    }
}
