using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The game menu's beauty, epic restart and sky fortress entries (UIGameMenuDialog FUN_14193e2e0 @0x14193e2e0, FUN_14193c000
/// @0x14193c000, FUN_14193d030 @0x14193d030): what each click decides, the notice and box keys over the data's common strings, and
/// the whole list of the five entries in the menu table.
/// </summary>
[DataFixture]
public class GameMenuGotoTests
{
    static GameTables tablesOf { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static GameTables Tables() => tablesOf ??= GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");

    static GameEventUserValues Values(params (int Type, int Id, string Value)[] rows)
    {
        var v = new GameEventUserValues(() => 1);
        v.Apply(new GameEventUserValueMessage(0, 1, rows.Select(r => new GameEventVariable(r.Type, r.Id, r.Value, 100)).ToList()));
        return v;
    }

    [Test]
    public void TheFiveEntriesAreBoundAndNoLongerListedAsNotPorted()
    {
        foreach (int id in new[] { 30, 31, 32, 34, 46 })
        {
            var def = GameMenuTable.Defs.First(d => d.Id == id);
            Assert.That(GameMenuBindings.StateOf(def), Is.EqualTo(GameMenuBindings.State.Bound), $"entry {id} {def.Name}");
            Assert.That(GameMenuBindings.NotPorted.ContainsKey(id), Is.False, $"entry {id}");
        }
        Assert.That(GameMenuBindings.NotPorted.Keys.OrderBy(k => k), Is.EqualTo(new[] { 40 }), "14 and 36 open the web browser and the visitors book");
    }

    [Test]
    public void TheBeautyEntriesPassTheirMapType()
    {
        Assert.That(GameMenuGoto.BeautyMapType(GameMenuTable.Defs.First(d => d.Id == 30).Action), Is.EqualTo(1), "hair");
        Assert.That(GameMenuGoto.BeautyMapType(GameMenuTable.Defs.First(d => d.Id == 32).Action), Is.EqualTo(3), "skin");
        Assert.That(GameMenuGoto.BeautyMapType(GameMenuTable.Defs.First(d => d.Id == 31).Action), Is.EqualTo(5), "item");
        Assert.That(GameMenuGoto.BeautyMapType(GameMenuActions.ReturnHome), Is.Zero);
    }

    [Test]
    public void TheBeautyBoxWarnsOnlyForAPlayerWhoCannotMoveAndIsNotOnASalonMap()
    {
        Assert.That(GameMenuGoto.BeautyBoxKey(false, false, 3), Is.EqualTo("s_beauty_goto_map_return_warn"));
        Assert.That(GameMenuGoto.BeautyBoxKey(true, false, 3), Is.EqualTo("s_beauty_goto_map_beauty_3"));
        Assert.That(GameMenuGoto.BeautyBoxKey(false, true, 1), Is.EqualTo("s_beauty_goto_map_beauty_1"));
    }

    [Test]
    public void TheBeautyAnswerSendsModeTenOnlyForButtonZeroWithAPlayerThatMayMove()
    {
        Assert.That(GameMenuGoto.BeautyAnswer(0, true, true, 5), Is.EqualTo(new BeautyListRequest(5)));
        Assert.That(GameMenuGoto.BeautyAnswer(1, true, true, 5), Is.Null, "no button");
        Assert.That(GameMenuGoto.BeautyAnswer(0, false, true, 5), Is.Null, "no local player");
        Assert.That(GameMenuGoto.BeautyAnswer(0, true, false, 5), Is.Null, "a portal lock runs");
    }

    [Test]
    public void TheEpicRestartEntryAnswersInTheClientsOrder()
    {
        var running = new EpicRestartEvent(7, 0, new uint[] { 2000001 });
        Assert.That(GameMenuGoto.EpicRestartStep(null, Values(), 2000002), Is.EqualTo(GameMenuGoto.EpicStep.EventEnd));
        Assert.That(GameMenuGoto.EpicRestartStep(new EpicRestartEvent(0, 0, new uint[0]), Values(), 2000002), Is.EqualTo(GameMenuGoto.EpicStep.EventEnd));
        Assert.That(GameMenuGoto.EpicRestartStep(running, Values((GameMenuGoto.EpicRestartedValue, 7, "1")), 2000001), Is.EqualTo(GameMenuGoto.EpicStep.Restarted),
            "the restart value is read before the field");
        Assert.That(GameMenuGoto.EpicRestartStep(running, Values((GameMenuGoto.EpicRestartedValue, 8, "1")), 2000001), Is.EqualTo(GameMenuGoto.EpicStep.InvalidField),
            "another event's value does not count");
        Assert.That(GameMenuGoto.EpicRestartStep(running, Values(), 2000002), Is.EqualTo(GameMenuGoto.EpicStep.Confirm));
        Assert.That(GameMenuGoto.EpicNoticeKey(GameMenuGoto.EpicStep.Confirm), Is.Null);
        Assert.That(GameMenuGoto.EpicAnswer(0), Is.EqualTo(new QuestEpicRestartRequest()));
        Assert.That(GameMenuGoto.EpicAnswer(1), Is.Null);
    }

    [Test]
    public void TheSkyFortressWarningFollowsCanEnterSkyFortress()
    {
        string Common(string k) => k + "|{0}";
        Assert.That(GameMenuGoto.SkyFortressWarning(false, "Q", 2000001, 62000000, true, Common), Does.StartWith("s_sky_fortress_warn_quest"));
        Assert.That(GameMenuGoto.SkyFortressWarning(true, "Q", 62000000, 62000000, true, Common), Does.StartWith("s_sky_fortress_warn_field"), "already there");
        Assert.That(GameMenuGoto.SkyFortressWarning(true, "Q", 2000001, 62000000, false, Common), Does.StartWith("s_sky_fortress_warn_field"), "cannot leave here");
        Assert.That(GameMenuGoto.SkyFortressWarning(true, "Q", 2000001, 62000000, true, Common), Is.Null);
        Assert.That(GameMenuGoto.SkyFortressAnswer(0, true), Is.EqualTo(new QuestSkyFortressRequest()));
        Assert.That(GameMenuGoto.SkyFortressAnswer(0, false), Is.Null, "the second check refuses");
        Assert.That(GameMenuGoto.SkyFortressAnswer(1, true), Is.Null);
    }

    [Test]
    [GameData]
    public void EveryNoticeAndBoxKeyOfTheEntriesExistsInTheData()
    {
        var t = Tables();
        var keys = new List<string> { "s_beauty_goto_map_return_warn", "s_sky_fortress_goto_map", "s_sky_fortress_warn_quest", "s_sky_fortress_warn_field",
            "s_quest_epic_restart_warning" };
        foreach (int type in new[] { 1, 3, 5 }) keys.Add($"s_beauty_goto_map_beauty_{type}");
        foreach (var step in Enum.GetValues<GameMenuGoto.EpicStep>())
            if (GameMenuGoto.EpicNoticeKey(step) is { } k) keys.Add(k);
        foreach (var k in keys) Assert.That(t.Common(k), Is.Not.Null.And.Not.Empty, k);
    }
}
