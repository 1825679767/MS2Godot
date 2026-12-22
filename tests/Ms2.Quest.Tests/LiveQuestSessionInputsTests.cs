using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2Godot.Net;
using NUnit.Framework;

namespace Ms2.Quest.Tests;

/// <summary>
/// The guild, dungeon record, mentoring, gear score and premium inputs of the live quest state (CQuestManager::vfunc_o10_5, 9-12, 15, 18
/// and 19, questmanager_2.cpp:398-560). They were always unknown, so none of the data's quests that ask for one could ever start.
/// Each test walks every quest of the data with that require: unknown without the source, and its answer on both sides of the limit.
/// </summary>
[DataFixture]
public class LiveQuestSessionInputsTests
{
    static readonly long Now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>What a character who meets the require has; a test changes one of them.</summary>
    sealed class Inputs
    {
        public int? GearScore = 1_000_000, GuildLevel = 99, GuildNpcLevel, DungeonClears = 1, Role = 0;
        public bool? InGuild = true, Vip = true;
        public long? MemberTime = 0;
        /// <summary>The clears of the dungeon the quest must not have a record of.</summary>
        public int? UnwantedClears = 0;
    }

    static Inputs Meets(QuestData q) => new()
    {
        InGuild = q.Require.GuildLevel != 0, GuildNpcLevel = q.Require.GuildNpcLevel,
        Role = q.Require.Mentor != 0 ? 5 : q.Require.Mentee != 0 ? 2 : 0,
    };

    static bool? Start(QuestTable table, QuestData q, Inputs i)
    {
        var book = new QuestBook();
        void Reward(uint id)
        {
            if (id == 0) return;
            book.Apply(new QuestMessage.Start((int)id, Now - 100, false, new long[] { 0 }));
            book.Apply(new QuestMessage.Complete((int)id, 1, Now - 99));
        }
        foreach (uint id in q.RequireQuest) Reward(id);
        if (q.SelectableQuest.Length > 0) Reward(q.SelectableQuest[0]);
        foreach (uint id in q.Require.ProgressQuest)
            if (id != 0) book.Apply(new QuestMessage.Start((int)id, Now - 100, false, new long[] { 0 }));
        var st = new LiveQuestState(book, table, null, 1, Math.Max(1, q.Require.Level), q.Fields.Length > 0 ? (int)q.Fields[0] : 2000001, null)
        {
            JobSource = () => q.Require.Job.Length > 0 ? q.Require.Job[0] : 0, SubJobSource = () => q.Require.SubJob.Length > 0 ? q.Require.SubJob[0] : 0,
            FameGradeSource = _ => 99, MasteryGradeSource = _ => 99, StampSource = _ => true, EquipmentSource = _ => true,
            HelperRewardSource = _ => 0, DungeonEnterStateSource = _ => 0, AchievementDoneSource = _ => true,
            AchievementGradeClearedSource = (id, _) => id == q.Require.Achievement,
            GearScoreSource = () => i.GearScore, InGuildSource = () => i.InGuild, GuildLevelSource = () => i.GuildLevel,
            GuildNpcLevelSource = () => i.GuildNpcLevel, GuildMemberTimeSource = () => i.MemberTime,
            DungeonRecordSource = d => d == q.Require.UnrequireDungeon ? i.UnwantedClears : i.DungeonClears,
            MentoringRoleSource = () => i.Role, VipSource = () => i.Vip,
        };
        return new QuestRules(table, st).CanStart(q.Id);
    }

    /// <summary>Every quest of the data with the require that a character who meets it can start: unknown once the input is, refused past
    /// the limit. The others wait for something else (a locked quest, a weekday, a term tag): never offered without the input.</summary>
    static void Walk(string env, string region, string what, int atLeast, Func<QuestData, bool> has, Action<Inputs> unknown, Action<QuestData, Inputs> refuse)
    {
        using var packs = new PackSet(RcGap.Data(env));
        var table = QuestTable.Load(packs, new[] { "en" }, region, _ => true);
        var quests = table.Quests.Where(q => !q.Locking && has(q)).ToList();
        int open = 0;
        var waiting = new List<int>();
        foreach (var q in quests)
        {
            var i = Meets(q);
            unknown(i);
            bool? without = Start(table, q, i);
            Assert.That(without, Is.Not.True, $"{q.Id} without the input");
            i = Meets(q);
            refuse(q, i);
            Assert.That(Start(table, q, i), Is.False, $"{q.Id} past its limit");
            if (Start(table, q, Meets(q)) != true) { waiting.Add(q.Id); continue; }
            open++;
            Assert.That(without, Is.Null, $"{q.Id} is unknown without the input");
        }
        TestContext.Out.WriteLine($"{region} {what}: {quests.Count} quests, {open} start once the input is known, others {string.Join(" ", waiting)}");
        Assert.That(open, Is.GreaterThanOrEqualTo(atLeast));
    }

    [GameData]
    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    public void GuildQuestsStartInAGuildADayOrAWeekAfterJoining(string env, string region) =>
        // vfunc_o10_21's type 6 test: a daily guild quest a day after the join time (vfunc_o10_12), a weekly one seven days after
        Walk(env, region, "guild daily and weekly", 1, q => q.Type == 6 && q.Repeat is 2 or 3, i => i.MemberTime = null,
             (q, i) => i.MemberTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - (q.Repeat == 2 ? 1 : 7) * 86400 + 600);

    [GameData]
    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    public void AGuildLevelRequireReadsTheOwnGuild(string env, string region) =>
        Walk(env, region, "guild level", 1, q => q.Require.GuildLevel != -1, i => i.InGuild = null, (q, i) =>
        {
            if (q.Require.GuildLevel == 0) i.InGuild = true;      // guildLevel 0: only without a guild
            else i.GuildLevel = q.Require.GuildLevel - 1;
        });

    [GameData]
    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    public void ADungeonRequireReadsTheRecordsClears(string env, string region)
    {
        Walk(env, region, "dungeon record", 1, q => q.Require.Dungeon != 0, i => i.DungeonClears = null, (_, i) => i.DungeonClears = 0);
        Walk(env, region, "no dungeon record", 0, q => q.Require.UnrequireDungeon != 0, i => i.UnwantedClears = null, (_, i) => i.UnwantedClears = 1);
    }

    [GameData]
    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    public void AMentoringRequireReadsTheOwnRole(string env, string region) =>
        Walk(env, region, "mentoring", 1, q => q.Require.Mentor != 0 || q.Require.Mentee != 0, i => i.Role = null, (_, i) => i.Role = 0);

    [GameData]
    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    public void AGearScoreRequireReadsTheOwnGearScore(string env, string region) =>
        Walk(env, region, "gear score", 0, q => q.Require.GearScore != 0, i => i.GearScore = null, (q, i) => i.GearScore = (int)q.Require.GearScore - 1);

    [GameData]
    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    public void AGuildNpcOrPremiumRequireReadsItsInput(string env, string region)
    {
        Walk(env, region, "guild npc level", 0, q => q.Require.GuildNpcLevel != 0, i => i.GuildNpcLevel = null, (q, i) => i.GuildNpcLevel = q.Require.GuildNpcLevel + 1);
        Walk(env, region, "premium", 0, q => q.Require.Vip != 0, i => i.Vip = null, (_, i) => i.Vip = false);
    }
}
