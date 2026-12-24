using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The lapenshard window's opening condition (UILapenshardSystemDialog::vfunc_73 @0x140c62000).</summary>
[DataFixture]
public class LapenshardOpenGateTests
{
    static readonly int[] Quests = { 20002390, 20002391 };

    [Test]
    public void WithNeitherQuestRewardedTheWindowRefusesAndNamesTheQuest()
    {
        var other = LapenshardOpenGate.Check(Quests, _ => false, 10, false);
        Assert.That((other.Open, other.NoticeKey, other.QuestId), Is.EqualTo((false, LapenshardOpenGate.NoticeKey, 20002390)));
        var newbie = LapenshardOpenGate.Check(Quests, _ => false, 1, false);
        Assert.That((newbie.Open, newbie.NoticeKey, newbie.QuestId), Is.EqualTo((false, LapenshardOpenGate.NewbieNoticeKey, 20002391)));
    }

    [Test]
    public void EitherQuestRewardedOrDebugModeOpensTheWindow()
    {
        Assert.That(LapenshardOpenGate.Check(Quests, id => id == 20002390, 10, false).Open, Is.True);
        Assert.That(LapenshardOpenGate.Check(Quests, id => id == 20002391, 1, false).Open, Is.True);
        Assert.That(LapenshardOpenGate.Check(Quests, _ => false, 10, true).Open, Is.True);
    }

    [Test]
    public void AConstantWithoutExactlyTwoQuestsRefusesSilently()
    {
        foreach (var q in new[] { Array.Empty<int>(), new[] { 1, 2, 3 } })
        {
            var v = LapenshardOpenGate.Check(q, _ => true, 10, true);
            Assert.That((v.Open, v.NoticeKey), Is.EqualTo((false, (string)null)), q.Length.ToString());
        }
    }

    /// <summary>The GMS2 shape, one quest (GMS2_64 @0x140688ef0): that quest decides for every job group and the refusal is always
    /// the plain notice (the GMS2 exe has no newbie string); 0 or debug mode opens.</summary>
    [Test]
    public void OneQuestInTheConstantGatesOnThatQuest()
    {
        foreach (int group in new[] { 1, 10 })
        {
            var refused = LapenshardOpenGate.Check(new[] { 20002391 }, _ => false, group, false);
            Assert.That((refused.Open, refused.NoticeKey, refused.QuestId), Is.EqualTo((false, LapenshardOpenGate.NoticeKey, 20002391)), group.ToString());
        }
        Assert.That(LapenshardOpenGate.Check(new[] { 20002391 }, id => id == 20002391, 10, false).Open, Is.True);
        Assert.That(LapenshardOpenGate.Check(new[] { 20002391 }, _ => false, 10, true).Open, Is.True);
        Assert.That(LapenshardOpenGate.Check(new[] { 0 }, _ => false, 10, false).Open, Is.True);
    }

    /// <summary>A shut down content refuses with its notice: KMS before the quests (0x5b, 0x2f7), GMS2 only once the quest passes
    /// (its 0x5d and 0x30a are the same content and text).</summary>
    [Test]
    public void AShutDownContentRefusesWithItsNotice()
    {
        var kms = LapenshardOpenGate.Check(Quests, _ => true, 10, true, c => c == LapenshardOpenGate.ShutdownContent);
        Assert.That((kms.Open, kms.NoticeId, kms.NoticeKey), Is.EqualTo((false, 0x2f7, (string)null)));
        var gms = LapenshardOpenGate.Check(new[] { 20002391 }, _ => true, 10, false, c => c == LapenshardOpenGate.ShutdownContent);
        Assert.That((gms.Open, gms.NoticeId), Is.EqualTo((false, 0x2f7)));
        var gmsQuest = LapenshardOpenGate.Check(new[] { 20002391 }, _ => false, 10, false, _ => true);
        Assert.That((gmsQuest.NoticeKey, gmsQuest.NoticeId), Is.EqualTo((LapenshardOpenGate.NoticeKey, 0)));
    }

    /// <summary>The constant names the epic quest 20002391 (KMS: after it the newbie quest too; GMS2: alone), and the notices it can show are strings of the data.</summary>
    [Test, GameData]
    public void TheDataNamesTheEpicQuestAndTheNoticesExist()
    {
        var tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
        var q = tables.LapenShardOpenQuestID;
        Assert.That(q, Has.Count.InRange(1, 2), "LAPEN " + string.Join(",", q) + " in " + DataSets.Dir());
        Assert.That(q, Does.Contain(20002391), "LAPEN " + string.Join(",", q) + " in " + DataSets.Dir());
        Assert.That(tables.Common(LapenshardOpenGate.NoticeKey), Is.Not.Empty);
        if (q.Count == 2) Assert.That(tables.Common(LapenshardOpenGate.NewbieNoticeKey), Is.Not.Empty);   // the one-quest rule never shows it
    }
}
