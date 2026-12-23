using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Whole-list census of the npc talk menu over every npc of a data set. An npc with a function (a shop, the storage, the beauty
/// shops, the black market, the birthday card, a job script) is offered to the client with talk flag 1 (the server's Dialog), and
/// CSelectableTalkCinematicComponent::vfunc_5 lists its job choice first (after the quests, before the talk). The census checks
/// that our menu has that choice, in that place, with a non-empty text, for each such npc, and lists the npcs whose choice leads to
/// a talk ui that is not ported (their talk would end where the client opens that ui).
/// </summary>
[DataFixture]
public class NpcTalkMenuCensusTests
{
    /// <summary>The kinds the server marks as a function npc with no shop id of their own (NpcTalkHandler.BeginTalk's switch).</summary>
    static bool FunctionKind(int kind) => kind is 2 or 86 or 88 or 501 || (kind >= 30 && kind < 40);

    static void Census(string envName)
    {
        var d = DataSets.Dir();
        var packs = TestData.Packs(d);
        var npcs = Ms2.Formats.World.NpcTable.For(packs);
        var tables = GameTables.Shared(packs, "en");
        var scripts = new NpcScriptTable(packs, new GameStrings(packs, "en"), e => FeatureElements.IsAvailable(packs, e));

        int viaJobScript = 0, shops = 0, functions = 0, jobScripts = 0, withJob = 0, ported = 0, fallbackText = 0;
        var notPorted = new SortedDictionary<string, List<int>>();
        var wrong = new List<string>();
        foreach (var row in npcs.Rows)
        {
            bool job = scripts.Find(row.Id)?.Scripts.Any(s => s.Kind == "job") ?? false;
            bool dialog = row.IsShopKind || FunctionKind(row.Kind) || job;
            if (!dialog) continue;
            if (row.IsShopKind) shops++; else if (job) jobScripts++; else functions++;

            // the menu for the flags the server sends: Dialog (1), with the talk (2) and the select (8) when it also has a script
            var order = TalkCinematicController.ChoiceOrder(1 | 2 | 8);
            if (order.Count != 2 || order[0] != TalkCinematicController.ChoiceKind.Job || order[1] != TalkCinematicController.ChoiceKind.Talk)
                wrong.Add($"{row.Id}: order {string.Join(",", order)}");
            string text = TalkCinematicController.JobChoiceText(tables, row.Id);
            if (text.Length == 0) wrong.Add($"{row.Id}: no job choice text");
            else withJob++;
            if (tables.StringTableText(0xe, row.Id).Length == 0) fallbackText++;

            int ui = NpcTalkUi.UiIdOf(row.NpcType, k => tables.Fame.IsOfficerNpc(k));
            if (NpcTalkUi.IsPorted(ui)) ported++;
            else if (ui == 0 && job) viaJobScript++;          // FindTalkScript(flag 1) finds the npc's job script and the window shows it
            else
            {
                string key = ui == 0 ? $"kind {row.Kind}: no talk ui and no job script (the beauty / function script opens it)" : $"kind {row.Kind}: talk ui 0x{ui:x} is not ported";
                if (!notPorted.TryGetValue(key, out var l)) notPorted[key] = l = new();
                l.Add(row.Id);
            }
        }
        TestContext.WriteLine($"{envName}: {shops} shop npcs, {functions} function npcs, {jobScripts} npcs with a job script; " +
            $"job choice offered for {withJob} ({fallbackText} with the common fallback text); talk ui ported for {ported}, job script shown for {viaJobScript}");
        foreach (var (k, l) in notPorted) TestContext.WriteLine($"  not ported: {k}: {l.Count} npcs, e.g. {string.Join(" ", l.Take(5))}");
        Assert.That(wrong, Is.Empty);
        Assert.That(shops, Is.GreaterThan(50), "the data has shop npcs");
        Assert.That(withJob, Is.EqualTo(shops + functions + jobScripts));
    }

    [Test] [GameData("kms")] public void EveryFunctionNpcOffersItsJobChoiceFirst() => Census("MS2_DATA");

    [Test] [GameData("gms2")] public void EveryFunctionNpcOffersItsJobChoiceFirstOnGms2Data() => Census("MS2_GMS2_DATA");

    /// <summary>
    /// Every npc of the data whose type has a talk ui (CNpc::GetTalkUiId @0x141094170) gets that ui opened on a talk without a
    /// script (CNpc::OpenTalkUi @0x141094200), so every such ui must be ported: none of them may end the talk instead.
    /// </summary>
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void EveryNpcTalkUiOfTheDataIsPorted(string variable)
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var byUi = new SortedDictionary<int, List<int>>();
        foreach (var row in Ms2.Formats.World.NpcTable.For(packs).Rows)
        {
            int ui = NpcTalkUi.UiIdOf(row.NpcType, k => tables.Fame.IsOfficerNpc(k));
            if (ui == 0) continue;
            if (!byUi.TryGetValue(ui, out var l)) byUi[ui] = l = new();
            l.Add(row.Id);
        }
        foreach (var (ui, l) in byUi)
            TestContext.WriteLine($"{variable}: talk ui 0x{ui:x}: {l.Count} npcs, ported {NpcTalkUi.IsPorted(ui)}, e.g. {string.Join(" ", l.Take(5))}");
        Assert.That(byUi.Keys, Does.Contain(NpcTalkUi.BlackMarketId), "the data has black market npcs");
        Assert.That(byUi.Keys.Where(ui => !NpcTalkUi.IsPorted(ui)).Select(ui => $"0x{ui:x}"), Is.Empty);
    }

    [Test]
    public void TheSelectListOrdersTheQuestsTheJobAndTheTalk()
    {
        Assert.That(TalkCinematicController.ChoiceOrder(1 | 2 | 4 | 8), Is.EqualTo(new[]
        {
            TalkCinematicController.ChoiceKind.Quest, TalkCinematicController.ChoiceKind.Job, TalkCinematicController.ChoiceKind.Talk,
        }));
        // CSelectableTalkCinematicComponent::vfunc_5 (@0x14107fd20): 0x20, 4, 1, 2
        Assert.That(TalkCinematicController.ChoiceOrder(0x20 | 1 | 2 | 4 | 8), Is.EqualTo(new[]
        {
            TalkCinematicController.ChoiceKind.Pick, TalkCinematicController.ChoiceKind.Quest, TalkCinematicController.ChoiceKind.Job,
            TalkCinematicController.ChoiceKind.Talk,
        }));
        Assert.That(TalkCinematicController.ChoiceOrder(1 | 8), Is.EqualTo(new[] { TalkCinematicController.ChoiceKind.Job }));
        Assert.That(TalkCinematicController.ChoiceOrder(2 | 8), Is.EqualTo(new[] { TalkCinematicController.ChoiceKind.Talk }));
    }
}
