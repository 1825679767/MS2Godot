using System.Xml.Linq;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Quest.Tests;

public class QuestRewardsTests
{
    static bool All(TableXml.Node _) => true;

    // synthetic tables: exp table 1 (levels 1 .. 3), the epicQuest type at 2.5 times it; meso table 2 by level, 7 without one;
    // rewards 1003 (table 2) and 1004 (table 7, factor 1.5); guild npc level 2 pays 1.5 times; quest type 4 meso turned off
    static QuestRewards Tables()
    {
        var r = new QuestRewards();
        r.LoadNextExp(XDocument.Parse(@"<ms2><exp level=""1"" value=""100"" /><exp level=""2"" value=""300"" /></ms2>"), All);
        r.ReadExpTable(XDocument.Parse(@"<ms2><table expTableID=""1""><base level=""1"" exp=""4"" /><base level=""2"" exp=""9"" />
            <base level=""3"" exp=""16"" /></table><table expTableID=""1""><base level=""1"" exp=""999"" /></table></ms2>"), All);
        r.LoadCommonExp(XDocument.Parse(@"<ms2><exp expType=""epicQuest"" expTableID=""1"" factor=""2.5"" />
            <exp expType=""quest"" expTableID=""1"" factor=""0.01"" /></ms2>"), All);
        Assert.That(r.ReadMesoTable(XDocument.Parse(@"<ms2><table mesoTableID=""2""><v level=""1"" meso=""100"" /><v level=""2"" meso=""250"" /></table>
            <table mesoTableID=""7""><v meso=""1000"" /></table></ms2>"), All), Is.True);
        r.ReadContents(XDocument.Parse(@"<ms2><v rewardID=""1003"" mesoTableID=""2"" mesoFactor=""1"" />
            <v rewardID=""1004"" mesoTableID=""7"" mesoFactor=""1.5"" /></ms2>"), All);
        r.LoadGuildQuestRewardFactor(XDocument.Parse(@"<ms2><guildNpc level=""1"" guildExpFactor=""1"" userExpFactor=""1"" guildFundFactor=""1"" userMesoFactor=""1"" GuildCoinFactor=""1"" />
            <guildNpc level=""2"" guildExpFactor=""1.2"" userExpFactor=""1.2"" guildFundFactor=""1.5"" userMesoFactor=""1.5"" GuildCoinFactor=""2"" /></ms2>"), All);
        r.LoadMultiControl(XDocument.Parse(@"<ms2><multi type=""questRewardMeso"" key=""4"" value=""0"" />
            <multi type=""questRewardMeso"" key=""4"" value=""3"" /></ms2>"));
        return r;
    }

    static QuestData Quest(string basic, string reward)
    {
        var t = new QuestTable("KR", _ => true);
        t.AddQuests(XDocument.Parse($@"<ms2><quest id=""1""><basic {basic} /><completeReward {reward} /></quest></ms2>"));
        return t.Quest(1);
    }

    // RewardContentsTable::GetReward: exp and meso by level, the items of the first group whose level range fits (0/0 fits all), each by its percent roll
    [Test]
    public void TheRewardGivesTheFirstFittingItemGroupAndTheScaledExpAndMeso()
    {
        var r = Tables();
        r.ReadContents(XDocument.Parse(@"<ms2><v rewardID=""2001"" mesoTableID=""2"" mesoFactor=""2"" expTableID=""1"" expFactor=""2"" itemTableID=""5"" /></ms2>"), All);
        Assert.That(r.ReadItemTable(XDocument.Parse(@"<ms2><table itemTableID=""5"">
            <v minLevel=""1"" maxLevel=""1""><item itemID=""11"" grade=""2"" count=""3"" prob=""0"" /><item itemID=""12"" count=""1"" prob=""5000"" /></v>
            <v minLevel=""0"" maxLevel=""0""><item itemID=""13"" count=""4"" /></v>
            <v minLevel=""2"" maxLevel=""2""><item itemID=""14"" count=""0"" /></v></table></ms2>"), All), Is.True);
        r.PercentRoll = chance => chance < 5000;      // the 5000 roll fails

        var low = new QuestRewards.RewardResult();
        Assert.That(r.GetReward(2001, 1, low), Is.True);
        Assert.That(low.Meso, Is.EqualTo(200));
        Assert.That(low.Exp, Is.EqualTo(8));           // curve 1 at level 1 is 4, times 2
        Assert.That(low.Items, Is.EqualTo(new[] { new QuestRewards.RewardItem(11, 2, 3, 0) }));

        var other = new QuestRewards.RewardResult();    // level 2: the 1..1 group does not fit, the 0/0 group does (the 2..2 group was skipped for count 0)
        r.GetReward(2001, 2, other);
        Assert.That(other.Items.Select(i => i.ItemId), Is.EqualTo(new uint[] { 13 }));
        Assert.That(other.Meso, Is.EqualTo(500));
        Assert.That(other.Exp, Is.EqualTo(18));

        r.PercentRoll = _ => true;
        var rolled = new QuestRewards.RewardResult();
        r.GetReward(2001, 1, rolled);
        Assert.That(rolled.Items.Select(i => i.ItemId), Is.EqualTo(new uint[] { 11, 12 }));

        Assert.That(r.GetReward(9999, 1, new QuestRewards.RewardResult()), Is.False);
        Assert.That(r.GetScaledValue(1, 0, 3), Is.EqualTo(0));
        Assert.That(r.GetScaledValue(1, 99, 3), Is.EqualTo(1));          // a table that was never read: the value 0 is raised to 1
    }

    [Test]
    public void TheItemTableReadStopsOnASecondTableOfOneId()
    {
        var r = new QuestRewards();
        Assert.That(r.ReadItemTable(XDocument.Parse(@"<ms2><table itemTableID=""1""><v><item itemID=""5"" count=""1"" /></v></table>
            <table itemTableID=""1""><v><item itemID=""6"" count=""1"" /></v></table></ms2>"), All), Is.False);
    }

    [Test]
    public void TheLuaFunctionsAsTheClientChunkAnswers()
    {
        // run with the client's own precompiled chunk: alliances up to 5 and the others, ranks S .. D and none
        Assert.That(QuestRewards.LuaFamePoint(0, 3, 2, 0, "KR"), Is.EqualTo(4000));
        Assert.That(QuestRewards.LuaFamePoint(3, 3, 1, 5, "KR"), Is.EqualTo(800));
        Assert.That(QuestRewards.LuaFamePoint(4, 3, 2, 6, "KR"), Is.EqualTo(900));
        Assert.That(QuestRewards.LuaFamePoint(0, 3, 2, 9, "KR"), Is.EqualTo(2300));
        Assert.That(QuestRewards.LuaFamePoint(5, 3, 2, 0, "KR"), Is.EqualTo(0));
        Assert.That(QuestRewards.LuaExpFactorRateByRank(8, 2, 1, 6, "KR"), Is.EqualTo(0.32f));
        Assert.That(QuestRewards.LuaExpFactorRateByRank(9, 0, 1, 0, "KR"), Is.EqualTo(5f));
        Assert.That(QuestRewards.LuaExpFactorRateByRank(9, 1, 1, 0, "KR"), Is.EqualTo(4f));
        Assert.That(QuestRewards.LuaExpFactorRateByRank(9, 0, 1, 6, "KR"), Is.EqualTo(1.4f));
        Assert.That(QuestRewards.LuaExpFactorRateByRank(0, 0, 1, 0, "KR"), Is.EqualTo(0f));   // the Lua call fails
    }

    [Test]
    public void TheLuaFunctionsAsTheGms2ChunkAnswersUnderNa()
    {
        // run with the GMS2 client's own precompiled chunk after set_locale("NA"): the alliances up to 5 have no numbers of
        // their own there
        Assert.That(QuestRewards.LuaFamePoint(0, 3, 2, 0, "NA"), Is.EqualTo(2300));
        Assert.That(QuestRewards.LuaFamePoint(3, 3, 1, 5, "NA"), Is.EqualTo(100));
        Assert.That(QuestRewards.LuaFamePoint(4, 3, 2, 6, "NA"), Is.EqualTo(900));
        Assert.That(QuestRewards.LuaFamePoint(5, 3, 2, 0, "NA"), Is.EqualTo(0));
        Assert.That(QuestRewards.LuaExpFactorRateByRank(8, 2, 1, 0, "NA"), Is.EqualTo(0.32f));
        Assert.That(QuestRewards.LuaExpFactorRateByRank(9, 0, 1, 0, "NA"), Is.EqualTo(1.4f));
        Assert.That(QuestRewards.LuaExpFactorRateByRank(9, 4, 1, 5, "NA"), Is.EqualTo(1f));
        Assert.That(QuestRewards.LuaExpFactorRateByRank(0, 0, 1, 0, "NA"), Is.EqualTo(0f));
    }

    [Test]
    public void TheEnumNames()
    {
        Assert.That(QuestRewards.ParseRank("b"), Is.EqualTo(2));
        Assert.That(QuestRewards.ParseRank("E"), Is.EqualTo(5));
        Assert.That(QuestRewards.ParseAlliance("GreenHood_KritiasExped"), Is.EqualTo(8));
        Assert.That(QuestRewards.ParseExpType("epicQuest"), Is.EqualTo(0x2c));
        Assert.That(QuestRewards.ParseExpType("EpicQuest"), Is.EqualTo(-1));          // case sensitive
        Assert.That(QuestRewards.ParseExpType("Exp_Quest"), Is.EqualTo(16));
        Assert.That(QuestRewards.ParseRewardContents("guildquest"), Is.EqualTo(0x3eb));
        var d = Quest(@"questType=""9"" rank=""A"" alliance=""darkwind""", @"relativeExp=""epicQuest"" relativeMeso=""GuildWeeklyQuest"" exp=""5""");
        Assert.That((d.Type, d.Rank, d.Alliance, d.Complete.RelativeExp, d.Complete.RelativeMeso, d.Complete.Exp),
            Is.EqualTo((9, 1, 1, 0x2c, 0x3ec, 5)));
        Assert.That(Quest("", "").Rank, Is.EqualTo(5));
    }

    [Test]
    public void ExpIsTheLargerOfTheFixedAndTheTypeExpScaledByTheRankRate()
    {
        var r = Tables();
        var c = new QuestRewards.Context(2, 0);
        Assert.That(r.GetTypeValue(2, 0x2c), Is.EqualTo(23));                       // 9 * 2.5 + 0.5
        Assert.That(r.GetTypeValue(2, 16), Is.EqualTo(1));                          // at least 1
        Assert.That(r.GetTypeValue(4, 0x2c), Is.EqualTo(1));                        // an unset level: 0 scaled, at least 1
        Assert.That(r.GetTypeValue(100, 0x2c), Is.EqualTo(0));                      // past the 99 levels
        Assert.That(r.GetTypeValue(2, 8), Is.EqualTo(0));
        Assert.That(r.Exp(Quest("", @"relativeExp=""epicQuest"" exp=""5"""), c), Is.EqualTo(23));
        Assert.That(r.Exp(Quest("", @"relativeExp=""epicQuest"" exp=""50"""), c), Is.EqualTo(50));
        // a type 9 rank A quest of an old alliance: 4 times; of another: 1.3f times, truncated
        Assert.That(r.Exp(Quest(@"questType=""9"" rank=""A""", @"exp=""50"""), c), Is.EqualTo(200));
        Assert.That(r.Exp(Quest(@"questType=""9"" rank=""A"" alliance=""georg""", @"exp=""50"""), c), Is.EqualTo(64));   // 50 * (double)1.3f = 64.99999..
        Assert.That(r.Exp(Quest(@"questType=""1"" rank=""A""", @"exp=""50"""), c), Is.EqualTo(50));   // the Lua has no rate
        Assert.That(r.GetNextExp(2), Is.EqualTo(300));
        Assert.That(r.GetNextExp(3), Is.EqualTo(long.MaxValue));
    }

    [Test]
    public void MesoFromTheRewardContentsWithTheGuildBonusAndTheMultiControl()
    {
        var r = Tables();
        Assert.That(r.Meso(Quest("", @"money=""77"""), new(2, 0)), Is.EqualTo(77));
        Assert.That(r.Meso(Quest(@"questType=""4""", @"money=""77"""), new(2, 0)), Is.EqualTo(0));     // the first factor, 0
        var guild = Quest(@"questType=""6""", @"relativeMeso=""GuildQuest"" money=""77"" guildFund=""10"" guildCoin=""3""");
        Assert.That(r.Meso(guild, new(2, 0)), Is.EqualTo(250));                      // no guild: factor 0, no bonus
        Assert.That(r.Meso(guild, new(2, 2)), Is.EqualTo(375));                      // npc level 2: 1.5 times
        Assert.That(r.Meso(guild, new(1, 2)), Is.EqualTo(150));
        Assert.That(r.GuildFund(guild, new(2, 2)), Is.EqualTo(15));
        Assert.That(r.GuildCoin(guild, new(2, 2)), Is.EqualTo(6));
        Assert.That(r.Meso(Quest(@"questType=""1""", @"relativeMeso=""GuildWeeklyQuest"""), new(50, 2)), Is.EqualTo(1500)); // level-less table
    }

    [Test]
    public void FamePointsOnlyForMainFameQuests()
    {
        Assert.That(new QuestRewards().FamePoint(Quest(@"rank=""S"" alliance=""greenhood""", @"useMainFamePoint=""2""")), Is.EqualTo(4000));
        Assert.That(new QuestRewards("NA").FamePoint(Quest(@"rank=""S"" alliance=""greenhood""", @"useMainFamePoint=""2""")), Is.EqualTo(2300));
        Assert.That(new QuestRewards().FamePoint(Quest(@"rank=""S""", "")), Is.EqualTo(0));
    }

    [Test]
    public void TheRankRateOfTheExpFollowsTheLocale()
    {
        var quest = Quest(@"questType=""9"" rank=""S"" alliance=""greenhood""", @"exp=""1000""");
        Assert.That(new QuestRewards("KR").Exp(quest, new(50, 0)), Is.EqualTo(5000));
        Assert.That(new QuestRewards("NA").Exp(quest, new(50, 0)), Is.EqualTo(1399));   // ScaleValue truncates 1000 * 1.4f
    }

    /// <summary>QuestDataTable::FUN_14074ee30 (questdata.cpp:2349-2382) after the global factor packet: exp and money times the rates of
    /// the quest's type and level, cut to an int; the rates also scale the relative rewards. Applied again or taken back, the files'
    /// values are the base.</summary>
    [Test]
    public void TheGlobalRatesScaleEveryQuestsRewardFromTheFilesValues()
    {
        var t = new QuestTable("KR", _ => true);
        t.AddQuests(XDocument.Parse(@"<ms2>
            <quest id=""1""><basic questType=""0"" standardLevel=""10"" /><completeReward exp=""101"" money=""33"" /></quest>
            <quest id=""2""><basic questType=""2"" /><completeReward exp=""100"" money=""50"" /></quest></ms2>"));
        t.ApplyRates((type, level) => type == 0 && level == 10 ? (1.5f, 2.5f) : (1f, 1f));
        var q = t.Quest(1).Complete;
        Assert.That((q.Exp, q.Money, q.ExpRate, q.MesoRate), Is.EqualTo((151, 82, 1.5f, 2.5f)));
        Assert.That((t.Quest(2).Complete.Exp, t.Quest(2).Complete.Money), Is.EqualTo((100, 50)));
        t.ApplyRates((type, level) => (2f, 2f));
        Assert.That((q.Exp, q.Money), Is.EqualTo((202, 66)), "over the files' values, not the scaled ones");
        t.ApplyRates(null);
        Assert.That((q.Exp, q.Money, q.ExpRate, q.MesoRate), Is.EqualTo((101, 33, 1f, 1f)));
    }

    // the server extension BalanceTables: the bar's experience is the connected server's, further levels too
    [Test]
    public void TheNextExperienceIsTheConnectedServers()
    {
        var overlay = new BalanceBytes().Row(BalanceSection.NextExp, 2, 777).Row(BalanceSection.NextExp, 3, 888).Row(BalanceSection.NextExp, 500, 1).Overlay();
        var r = new QuestRewards(balance: overlay);
        r.LoadNextExp(XDocument.Parse(@"<ms2><exp level=""1"" value=""100"" /><exp level=""2"" value=""300"" /></ms2>"), All);
        Assert.That((r.GetNextExp(1), r.GetNextExp(2), r.GetNextExp(3), r.GetNextExp(500)), Is.EqualTo((100L, 777L, 888L, long.MaxValue)));
        overlay.Clear();
        Assert.That(r.GetNextExp(2), Is.EqualTo(300));
    }

    [Test]
    public void AQuestsMesosTakeTheConnectedServersFactor()
    {
        var overlay = new BalanceBytes().Row(BalanceSection.Factor, 5004, BitConverter.SingleToInt32Bits(0.5f)).Row(BalanceSection.Factor, 5007, 0).Overlay();
        var r = new QuestRewards(balance: overlay);
        r.LoadMultiControl(XDocument.Parse(@"<ms2><multi type=""questRewardMeso"" key=""4"" value=""0"" /><multi type=""questRewardMeso"" key=""2"" value=""3"" /></ms2>"));
        float[] Factors() => new[] { 2, 4, 7 }.Select(type => r.GetMultiControlFactor(QuestRewards.MultiQuestRewardMeso, type)).ToArray();
        Assert.That(Factors(), Is.EqualTo(new[] { 3f, 0.5f, 0f }));
        overlay.Clear();
        Assert.That(Factors(), Is.EqualTo(new[] { 3f, 0f, 1f }));
    }
}
