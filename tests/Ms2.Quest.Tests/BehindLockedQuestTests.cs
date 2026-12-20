using NUnit.Framework;

namespace Ms2.Quest.Tests;

/// <summary>QuestDataTable::FUN_140750f30 (m_2d0, the quests behind a locked quest) over a whole data set.</summary>
[DataFixture]
public class BehindLockedQuestTests
{
    /// <summary>
    /// Every quest of a data set (KMS: MS2_DATA, GMS2: MS2_GMS2_DATA): each locked quest is in the set; the set is closed
    /// under m_requiredBy (a quest that requires a member is a member); each member that is not locked requires a member
    /// or may only select members; and the item-key quests (a type 3 or 0xad condition) the set leaves out of item tooltips are counted.
    /// </summary>
    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void TheSetHoldsTheLockedQuestsAndEveryQuestBehindThem(string env, string region)
    {
        var data = DataSets.Dir();
        using var packs = new Ms2.Formats.Pack.PackSet(data);
        var t = QuestTable.Load(packs, new[] { "en" }, region, _ => true);
        var bad = new List<string>();
        int quests = 0, locked = 0, behind = 0, bySelect = 0, keyLinks = 0, keyLinksBehind = 0, keyLinksBehindOnly = 0;
        foreach (var d in t.Quests)
        {
            uint id = (uint)d.Id;
            quests++;
            bool member = t.IsBehindLockedQuest(id);
            if (member) behind++;
            if (d.Locking) { locked++; if (!member) bad.Add($"{id} locked, not in the set"); }
            foreach (uint r in d.RequiredBy)
                if (member && !t.IsBehindLockedQuest(r)) bad.Add($"{r} requires member {id}, not in the set");
            if (member && !d.Locking)
            {
                bool byRequire = d.RequireQuest.Any(t.IsBehindLockedQuest);
                bool bySel = d.SelectableQuest.Length > 0 && d.SelectableQuest.All(t.IsBehindLockedQuest);
                if (!byRequire && bySel) bySelect++;
                if (!byRequire && !bySel) bad.Add($"{id} in the set without a locked or member quest before it");
            }
        }
        // the quests an item tooltip could link (a type 3 or 0xad condition) that the set now leaves out
        var linked = new List<int>();
        foreach (var d in t.Quests)
        {
            if (!d.Conditions.Any(c => c.Type == 3 || c.Type == 0xad)) continue;
            keyLinks++;
            if (!t.IsBehindLockedQuest((uint)d.Id)) continue;
            keyLinksBehind++;
            if (!d.Locking) { keyLinksBehindOnly++; linked.Add(d.Id); }
        }
        TestContext.Out.WriteLine($"{env}: {quests} quests, {locked} locked, {behind} in the set ({behind - locked} behind a locked one, "
            + $"{bySelect} by selectable lists); item-key quests {keyLinks}, members {keyLinksBehind}, newly left out {keyLinksBehindOnly} "
            + $"(first: {string.Join(",", linked.Take(12))})");
        Assert.That(t.BehindLockedQuestCount, Is.EqualTo(behind));
        Assert.That(locked, Is.GreaterThan(0));
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)));
    }
}
