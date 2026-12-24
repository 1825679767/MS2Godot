using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>An item's rank, level and jobs in one line, on the real string and job tables (needs MS2_DATA).</summary>
[NonParallelizable]   // the tooltip draw sets process-wide hooks
[DataFixture]
public class ItemHeadLineTests
{
    static readonly PerDataSet<UiModel> models = new();

    static UiModel Model()
    {
        if (models.Value is { } m) return m;
        var packs = TestData.Packs(DataSets.Dir());
        return models.Value = new UiModel(new GameTables(packs, "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f) };
    }

    static string[] Line(ItemData d, int rarity)
    {
        var item = Item.Create(d, 1);
        item.Rarity = rarity;
        return new ItemTooltip(Model(), 0x200).HeadLine(item).Split(" \u00b7 ", StringSplitOptions.RemoveEmptyEntries);
    }

    [Test]
    [GameData]
    public void RankLevelAndJobsStandInOneLine()
    {
        var t = Model().Tables;
        string rank = t.Common("s_word_rank_04"), job = t.JobGroupName(10);
        Assert.That(new[] { rank, job }, Has.All.Not.Empty);
        var line = Line(new ItemData { Id = 60000001, Type = 0xb, LevelLimit = 56, JobLimit = { 10 } }, 4);
        Assert.That(line, Has.Length.EqualTo(3));
        Assert.That((line[0], line[2]), Is.EqualTo((rank, job)));
        Assert.That(line[1], Does.Contain("56"));
    }

    [Test]
    [GameData]
    public void WhatTheTooltipHasNoRowForIsLeftOut()
    {
        Assert.That(Line(new ItemData { Id = 60000001, Type = 0xb, LevelLimit = 1 }, 1), Has.Length.EqualTo(1));
        Assert.That(Line(new ItemData { Id = 60000001, Type = 0xb, LevelLimit = 20, JobLimit = { 10, 20, 30 } }, 1), Has.Length.EqualTo(2), "more jobs than fit");
        Assert.That(Line(new ItemData { Id = 60000001, Type = 0x13, LevelLimit = 20 }, 1), Has.Length.EqualTo(1));
    }
}
