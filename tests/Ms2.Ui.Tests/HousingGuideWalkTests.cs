using System.Numerics;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Guide;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The housing tutorial's guide arrows on the data's own tables (guide_mapleguide.xml, needs MS2_DATA): a fresh record in the
/// own home (field 62000000, IsMyHome, HomeMode 0) with one of the three housing quests in progress, walked by a player who does
/// what each open event's close conditions ask (opens the build palette from the home menu, picks the cube the guide names,
/// waits out the timeouts). The build-mode events gate on CubeHolderSelectItem (CGuideConditionCubeHolderSelectItem::vfunc_3,
/// @0x1413ae7e0): before any pick the palette's selection is 0, so not="1" opens them and each one's uiArrowDialog shows.
/// </summary>
[DataFixture]
public class HousingGuideWalkTests
{
    sealed class Pane : IGuideEventPane
    {
        public readonly List<int> Arrows = new();
        public bool Loaded => true;
        public void ShowTutorial(int entityId, int textId, bool first) { }
        public void HideTutorial(int entityId) { }
        public bool TutorialShowing => false;
        public void ShowSummary(int entityId, int textId, int durationMs = 0) { }
        public void HideSummary(int entityId) { }
        public bool SummaryShowing => false;
        public void AddArrow(GuideArrow arrow) => Arrows.Add(arrow.EntityId);
        public void ReleaseArrow(int entityId) { }
        public void QueueOrShowTextTip(int entityId, int textId) { }
        public void AdvanceTextTip(int entityId) { }
        public int LastClosedTip => 0;
    }

    sealed class OpenDialog(string name) : GuideDialog
    {
        public override string TypeName => name;
        public override bool Hidden => false;
    }

    const int HomeField = 62000000;
    const string Palette = "UGCCubePaletteDialog";

    /// <summary>The own home with one quest in progress. <see cref="Selection"/> is null until a cube is picked: the world then
    /// gives the base answer, as the live world did before it read the palette.</summary>
    sealed class HomeWorld(int quest) : GuideWorld
    {
        public readonly Pane Arrows = new();
        public uint Time = 1000;
        public bool Building;
        public int? Selection;
        public readonly Dictionary<string, OpenDialog> Open = new(StringComparer.OrdinalIgnoreCase);
        public override uint Now => Time;
        public override IGuideEventPane Pane => Arrows;
        public override int SceneId => 0x620000c;
        public override bool HasPlayer => true;
        public override Vector3 PlayerPosition => new(-1350, -1350, 175);
        public override int FieldId => HomeField;
        public override bool IsMyHome => true;
        public override int HouseMode => 0;
        public override bool IsQuestActive(int questId) => questId == quest;
        public override bool CubeMode => Building;
        public override int CubePaletteSelection => Selection ?? base.CubePaletteSelection;
        public override GuideDialog FindDialog(string name) => GuideDialogLookup.Resolve(name, n => Open.GetValueOrDefault(n));
    }

    /// <summary>What the player does for one close condition. A palette open is the home menu's craft button (build mode on,
    /// the palette opens with it); a pick is a click on the cube's row; a timeout is waited out, and in an anyOne it is taken
    /// first, so each timed arrow stays its full time as a player reading it would let it. Quest steps are not met.</summary>
    static bool Satisfy(HomeWorld w, GuideManager g, GuideCondition c)
    {
        switch (c)
        {
            case DialogCondition { Not: false, IsOpen: 1 } d when d.DialogName.Equals(Palette, StringComparison.OrdinalIgnoreCase):
                w.Building = true;
                w.Open[Palette] = new OpenDialog(Palette);
                g.QueueOccurrence(GuideOccurrence.Dialog, 0);
                return true;
            case CubeHolderSelectItemCondition { Not: false } s:
                w.Selection = s.Value;
                return true;
            case TimeoutCondition:
                return true;
            case AnyOneCondition any:
                foreach (var child in any.Children)
                    if (child is TimeoutCondition) return true;
                foreach (var child in any.Children)
                    if (Satisfy(w, g, child)) return true;
                return false;
            case AllOfCondition all:
                foreach (var child in all.Children)
                    if (!Satisfy(w, g, child)) return false;
                return true;
            default:
                return false;
        }
    }

    static (List<int> Opened, List<int> Arrows) Walk(int quest)
    {
        var w = new HomeWorld(quest);
        var g = new GuideManager(w);
        g.Load(GuideTable.Load(new PackSet(DataSets.Dir())));
        g.ReceiveStates(new GuideRecordIn(Array.Empty<(int, int)>(), 0));
        g.QueueOccurrence(GuideOccurrence.FieldId, HomeField);
        var opened = new List<int>();
        for (int step = 0; step < 400; step++)
        {
            w.Time += 300;
            g.OwnPcTick();
            foreach (var e in g.Entities)
            {
                if (e.State != 2) continue;
                if (!opened.Contains(e.Id)) opened.Add(e.Id);
                foreach (var c in e.CloseConditions) Satisfy(w, g, c);
            }
        }
        return (opened, w.Arrows.Arrows);
    }

    /// <summary>
    /// Each housing quest's arrow events up to the step that waits on the quest itself: 90000660 the home menu's craft button
    /// (60960), the palette's cube type tab (60962, cubeType childIndex 1), its search box (60970) and the build help (60980);
    /// 90000661 the craft button (60990), the type tab (60991) and the search box (61000); 90000670 the craft button (61040),
    /// the housing point help (61050) and the search box (61070); 90000760 the craft button (61310), the cube type tab (61311,
    /// cubeType childIndex 2) and the search box (61320); 90000690 the craft button (61100) and the type tab (61101, cubeType
    /// childIndex 2). The build-mode ones open on CubeHolderSelectItem not="1".
    /// The arrows go by their action's entityId, which the data shares between quests: 60990's is 60960, 61070's is 61000,
    /// 61101's is 61110.
    /// </summary>
    [DataCase("MS2_DATA", 90000660, new[] { 60960, 60962, 60970, 60980 }, new[] { 60960, 60962, 60970, 60980 })]
    [DataCase("MS2_GMS2_DATA", 90000660, new[] { 60960, 60962, 60970, 60980 }, new[] { 60960, 60962, 60970, 60980 })]
    [DataCase("MS2_DATA", 90000661, new[] { 60990, 60991, 61000 }, new[] { 60960, 60991, 61000 })]
    [DataCase("MS2_GMS2_DATA", 90000661, new[] { 60990, 60991, 61000 }, new[] { 60960, 60991, 61000 })]
    [DataCase("MS2_DATA", 90000670, new[] { 61040, 61050, 61070 }, new[] { 61040, 61050, 61000 })]
    [DataCase("MS2_GMS2_DATA", 90000670, new[] { 61040, 61050, 61070 }, new[] { 61040, 61050, 61000 })]
    [DataCase("MS2_DATA", 90000760, new[] { 61310, 61311, 61320 }, new[] { 61310, 61311, 61320 })]
    [DataCase("MS2_GMS2_DATA", 90000760, new[] { 61310, 61311, 61320 }, new[] { 61310, 61311, 61320 })]
    [DataCase("MS2_DATA", 90000690, new[] { 61100, 61101 }, new[] { 61100, 61110 })]
    [DataCase("MS2_GMS2_DATA", 90000690, new[] { 61100, 61101 }, new[] { 61100, 61110 })]
    [GameData]
    public void BuildModeArrowsShowBeforeTheCubeIsPicked(string set, int quest, int[] events, int[] arrows)
    {
        var (opened, shown) = Walk(quest);
        TestContext.Out.WriteLine($"{set} {quest}: opened {string.Join(" ", opened)}; arrows {string.Join(" ", shown)}");
        Assert.That(opened, Is.SupersetOf(events), "every arrow event of the quest's build steps opened");
        Assert.That(shown, Is.SupersetOf(arrows), "and added its arrow");
    }

    /// <summary>The palette has nothing selected (GetSelectedItemId 0): CubeHolderSelectItem not="1" answers 1 and the plain
    /// test 0, on a world that gives no selection of its own.</summary>
    [Test]
    public void NothingSelectedMeetsTheNegatedPick()
    {
        var g = new GuideManager(new GuideWorld());
        Assert.That(new CubeHolderSelectItemCondition { Value = 50200094, Not = true }.Check(g), Is.EqualTo(1));
        Assert.That(new CubeHolderSelectItemCondition { Value = 50200094 }.Check(g), Is.EqualTo(0));
    }

    static void CollectHousePointReward(List<GuideCondition> list, List<TriggerCondition> found)
    {
        foreach (var c in list)
        {
            if (c is TriggerCondition { Trigger: GuideTrigger.HousePointReward } t) found.Add(t);
            else if (c is AllOfCondition all) CollectHousePointReward(all.Children, found);
            else if (c is AnyOneCondition any) CollectHousePointReward(any.Children, found);
        }
    }

    /// <summary>
    /// The housing point dialog adds AddTrigger(0x1b, 1) when its reward can be taken and AddTrigger(0x1b, 2) on the claim
    /// (uiugchousingpointdialog.cpp:276, :361). 0x1b is HousePointReward (g_guideTriggerNames), the trigger the general home
    /// events 40020 / 40021 read: each of their HousePointReward conditions holds after the dialog's value is added.
    /// </summary>
    [Test]
    [GameData]
    public void TheHousingPointDialogsTriggerMeetsTheHomeEvents()
    {
        Assert.That((GuideTrigger)Ms2.Ui.Hud.HousingPointDialogController.GuideTriggerType, Is.EqualTo(GuideTrigger.HousePointReward));
        var table = GuideTable.Load(new PackSet(DataSets.Dir()));
        var events = new GuideManager(new GuideWorld());
        events.Load(table);
        var found = new List<TriggerCondition>();
        foreach (int id in new[] { 40020, 40021 })
        {
            var e = events.FindEntity(id);
            Assert.That(e, Is.Not.Null, id.ToString());
            foreach (var list in new[] { e.TriggerConditions, e.OpenConditions, e.CloseConditions, e.CancelConditions })
                CollectHousePointReward(list, found);
        }
        TestContext.Out.WriteLine("HousePointReward values: " + string.Join(" ", found.Select(c => (c.Not ? "not " : "") + (c.TriggerValue?.ToString() ?? "any"))));
        Assert.That(found, Is.Not.Empty, "the home events read HousePointReward");
        foreach (var c in found)
        {
            Assert.That(c.TriggerValue, Is.Null.Or.EqualTo(1).Or.EqualTo(2), "a value the dialog adds");
            var g = new GuideManager(new GuideWorld());
            Assert.That(c.Check(g), Is.EqualTo(c.Not ? 1 : 0), "no trigger yet");
            g.AddTrigger((GuideTrigger)Ms2.Ui.Hud.HousingPointDialogController.GuideTriggerType, c.TriggerValue ?? 1, 0);
            Assert.That(c.Check(g), Is.EqualTo(c.Not ? 0 : 1), "after the dialog's trigger");
        }
    }
}
