using System.Runtime.CompilerServices;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Guide;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Every guide event of the data's guide tables (table/guide.xml and its imports, CGuideManager, guideentity_1b.cpp) that a
/// dialog condition opens (KMS 92 events, GMS2 101), on a fresh guide record: the player meets each of the event's other
/// open conditions (its field, the events it waits on cleared, its level, items, quests, tabs), the guide ticks with the
/// dialog closed, then the dialog opens and queues the dialog occurrence (UiController open). Each event must open only
/// then, and its keyboard tip and summary actions reach the guide event pane (uiTextTip -> QueueOrShowTextTip, uiSummary ->
/// ShowSummary). The dungeon window's tip (10300, guide_Common.xml: guideClear 40000 and DungeonRoomDialog open) is one of
/// them. A trigger condition (the shop's ShopOpen, ShopController's open) fires with the dialog's open. Two kinds of event
/// cannot open on any client and are counted apart: those another event of the same save id and a higher step clears
/// (FinishEntity's save step, IsCleared), and those waiting on an event the table does not have (IsCleared @0x14138caa0 is
/// false for an unknown id: KMS 11120 waits on 11100, which only the GMS2 table has).
/// </summary>
[DataFixture]
public class GuideDialogTipCensusTests
{
    sealed class Pane : IGuideEventPane
    {
        public readonly List<string> Calls = new();
        public bool Loaded => true;
        public void ShowTutorial(int entityId, int textId, bool first) => Calls.Add($"tutorial {entityId} {textId}");
        public void HideTutorial(int entityId) { }
        public bool TutorialShowing => false;
        public void ShowSummary(int entityId, int textId, int durationMs = 0) => Calls.Add($"summary {entityId} {textId}");
        public void HideSummary(int entityId) { }
        public bool SummaryShowing => false;
        public void AddArrow(GuideArrow arrow) { }
        public void ReleaseArrow(int entityId) { }
        public void QueueOrShowTextTip(int entityId, int textId) => Calls.Add($"tip {entityId} {textId}");
        public void AdvanceTextTip(int entityId) { }
        public int LastClosedTip => 0;
    }

    sealed class Node : GuideNode
    {
        public static readonly Node Shown = new();
        public override bool Visible => true;
        public override (double X, double Y, double Z) Position => (0, 0, 0);
        public override GuideNode Child(string name) => this;
    }

    sealed class OpenDialog(string name, int subIndex) : GuideDialog
    {
        public override string TypeName => name;
        public override bool Hidden => false;
        public override int SubIndex => subIndex;
        public override GuideNode Root => Node.Shown;
    }

    sealed class World : GuideWorld
    {
        readonly Pane pane = new();
        public Pane Calls => pane;
        public uint Time = 1000;
        public int Field, Lvl;
        public int? Continent, MainTab, SubTab;
        public bool? Score;
        public readonly HashSet<int> Design = new(), Items = new(), ItemTypes = new(), Icons = new(), Rewarded = new(), Active = new(), Done = new();
        public readonly Dictionary<string, OpenDialog> Open = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> Log = new();
        public override uint Now => Time;
        public override IGuideEventPane Pane => pane;
        public override int SceneId => 0x620000c;
        public override bool HasPlayer => true;
        public override int Level => Lvl;
        public override int FieldId => Field;
        public override int? ContinentCode => Continent;
        public override int? MasteryMainTab => MainTab;
        public override int? MasterySubTab => SubTab;
        public override bool? InstrumentHasScore => Score;
        public override bool HasDesignItem(int itemType) => Design.Contains(itemType);
        public override bool HasItemCount(int itemId, int count) => Items.Contains(itemId);
        public override bool HasItemOfType(int itemType) => ItemTypes.Contains(itemType);
        public override bool HasItemWithIconCode(int iconCode) => Icons.Contains(iconCode);
        public override bool IsQuestRewarded(int questId) => Rewarded.Contains(questId);
        public override bool IsQuestActive(int questId) => Active.Contains(questId);
        public override bool IsQuestComplete(int questId) => Done.Contains(questId);
        public override GuideDialog FindDialog(string name) => GuideDialogLookup.Resolve(name, n => Open.GetValueOrDefault(n));
        public override void GuideLog(string text) => Log.Add(text);
    }

    /// <summary>The type names of the game's dialog controllers (what the HUD's guide lookup matches a dialog name to).</summary>
    static HashSet<string> ControllerNames() =>
        typeof(UiController).Assembly.GetTypes()
            .Where(t => typeof(UiController).IsAssignableFrom(t) && !t.IsAbstract && !t.ContainsGenericParameters)
            .Select(t => ((UiController)RuntimeHelpers.GetUninitializedObject(t)).TypeName)
            .Where(n => n != null)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    static IEnumerable<GuideCondition> Flat(IEnumerable<GuideCondition> list)
    {
        foreach (var c in list)
        {
            if (c is AllOfCondition all) foreach (var x in Flat(all.Children)) yield return x;
            else yield return c;
        }
    }

    static IEnumerable<DialogCondition> Dialogs(GuideEntity e) =>
        Flat(e.TriggerConditions.Concat(e.OpenConditions)).OfType<DialogCondition>();

    /// <summary>What waits for the dialog's open: the dialog conditions, the triggers that fire with it, and the cleared
    /// events the table does not have.</summary>
    sealed class Later
    {
        public readonly List<DialogCondition> Dialogs = new();
        public readonly List<TriggerCondition> Triggers = new();
        public readonly List<int> Unknown = new();
    }

    /// <summary>Meets one open condition the way the player would (the dialogs and triggers wait for the second step); false
    /// when the test cannot meet it.</summary>
    static bool Meet(World w, GuideManager g, GuideCondition c, Later later)
    {
        switch (c)
        {
            case DialogCondition d:
                later.Dialogs.Add(d);
                return true;
            case TriggerCondition t when !t.Not && !t.Range.IsSet:
                later.Triggers.Add(t);
                return true;
            case AnyOneCondition any:
                return any.Children.Any(x => Meet(w, g, x, later));
            case AllOfCondition all:
                return all.Children.All(x => Meet(w, g, x, later));
            case FieldIdCondition f:
                if (f.Not) { if (w.Field == f.Value) w.Field = f.Value + 1; }
                else w.Field = f.RangeBeg != 0 ? f.RangeBeg : f.Value;
                return true;
            case GuideClearCondition gc:
                if (gc.Not) return true;
                if (g.FindEntity(gc.GuideId) == null) later.Unknown.Add(gc.GuideId);
                else g.FinishById(gc.GuideId);
                return true;
            case ContinentCodeCondition cc:
                w.Continent = cc.Not ? cc.Value + 1 : cc.Value;
                return true;
            case MasteryMainTabIndexCondition m:
                w.MainTab = m.Not ? m.Value + 1 : m.Value;
                return true;
            case MasterySubTabIndexCondition m:
                w.SubTab = m.Not ? m.Value + 1 : m.Value;
                return true;
            case MyPlayerLevelCondition l:
                w.Lvl = l.Not ? Math.Max(0, l.Value - 1) : Math.Max(w.Lvl, l.Value);
                return true;
            case PlayInstrumentHasSelectItemCondition p:
                w.Score = !p.Not;
                return true;
            case DesignItemCondition di:
                if (!di.Not) w.Design.Add(di.ItemType);
                return true;
            case ExistItemCondition ei:
                if (!ei.Not)
                {
                    if (ei.ItemId != 0) w.Items.Add(ei.ItemId);
                    if (ei.ItemType != 0) w.ItemTypes.Add(ei.ItemType);
                    if (ei.IconType != 0) w.Icons.Add(ei.IconType);
                }
                return true;
            case QuestCompleteCondition q:
                if (!q.Not) w.Rewarded.Add(q.Value);
                return true;
            case QuestProgressCondition q:
                if (!q.Not) w.Active.Add(q.Value);
                return true;
            case QuestSatisfiedCondition q:
                if (!q.Not) w.Done.Add(q.Value);
                return true;
            default:
                return false;
        }
    }

    static void Step(World w, GuideManager g, int n)
    {
        for (int i = 0; i < n; i++)
        {
            w.Time += 300;
            g.OwnPcTick();
        }
    }

    static bool Opened(World w, int id) => w.Log.Any(s => s.StartsWith($"[Guide] {(uint)id}:", StringComparison.Ordinal) && s.EndsWith(" Open", StringComparison.Ordinal));

    [Test, GameData]
    public void EveryDialogOpenedEventRaisesItsTipOnTheDialogsOpen()
    {
        var table = GuideTable.Load(new PackSet(DataSets.Dir()));
        var names = ControllerNames();
        var probe = new GuideManager(new World());
        probe.Load(table);
        var rows = probe.Entities.Where(e => Dialogs(e).Any()).Select(e => e.Id).OrderBy(i => i).ToList();

        var opened = new List<int>();
        var clearedByPrerequisite = new List<int>();
        var unknownPrerequisite = new List<string>();
        var failures = new List<string>();
        int tips = 0, summaries = 0;
        foreach (int id in rows)
        {
            var w = new World();
            var g = new GuideManager(w) { Debug = true };
            g.Load(table);
            g.ReceiveStates(new GuideRecordIn(Array.Empty<(int, int)>(), 0));
            var e = g.FindEntity(id);

            foreach (var d in Dialogs(e))
            {
                if (!names.Contains(d.DialogName)) failures.Add($"{id}: no dialog controller is named {d.DialogName}");
                if (d.IsOpen == 0 && w.FindDialog(d.DialogName) == null)
                    failures.Add($"{id}: {d.DialogName} has no closed stand-in (an isOpen=0 test never holds)");
            }

            // the first step: everything but the dialogs, with the dialogs closed
            var later = new Later();
            bool met = true;
            foreach (var c in e.TriggerConditions.Concat(e.OpenConditions))
            {
                met &= Meet(w, g, c, later);
                if (c.Kind != 0) g.QueueOccurrence(c.Kind, 0);
            }
            if (!met) { failures.Add($"{id}: an open condition the census does not meet"); continue; }
            if (g.IsCleared(id)) { clearedByPrerequisite.Add(id); continue; }
            if (later.Unknown.Count != 0) { unknownPrerequisite.Add($"{id}<-{string.Join("/", later.Unknown)}"); continue; }
            Step(w, g, 3);
            bool needsOpen = later.Dialogs.Any(d => d.IsOpen == 1);
            if (needsOpen && Opened(w, id)) { failures.Add($"{id}: opened before its dialog"); continue; }

            // the second step: the dialogs open (UiController's open queues the dialog occurrence)
            foreach (var d in later.Dialogs.Where(d => d.IsOpen == 1))
                w.Open[d.DialogName] = new OpenDialog(d.DialogName, d.SubIndex);
            g.QueueOccurrence(GuideOccurrence.Dialog, 0);
            foreach (var t in later.Triggers) g.AddTrigger(t.Trigger, t.TriggerValue ?? 0, t.SubValue ?? 0);
            Step(w, g, 3);
            if (!Opened(w, id)) { failures.Add($"{id}: did not open with {string.Join(", ", later.Dialogs.Select(d => d.DialogName + (d.IsOpen == 1 ? " open" : " closed")))}"); continue; }
            opened.Add(id);

            foreach (var a in e.Actions.OfType<UiTextAction>())
            {
                if (a.ControllerType == GuideController.GamePad) continue;
                string want = a switch
                {
                    UiTextTipAction => $"tip {a.EntityId} {a.TextId}",
                    UiSummaryAction => $"summary {a.EntityId} {a.TextId}",
                    _ => null,
                };
                if (want == null) continue;
                if (a is UiTextTipAction) tips++; else summaries++;
                if (!w.Calls.Calls.Contains(want)) failures.Add($"{id}: {want} did not reach the pane");
            }
        }

        TestContext.Out.WriteLine($"{DataSets.Name}: {rows.Count} dialog-opened events; {opened.Count} open on their dialog " +
            $"({tips} tips, {summaries} summaries shown); {clearedByPrerequisite.Count} cleared by a prerequisite of the same save id " +
            $"({string.Join(" ", clearedByPrerequisite)}); {unknownPrerequisite.Count} waiting on an event the table does not have " +
            $"({string.Join(" ", unknownPrerequisite)}); {failures.Count} failures");
        foreach (var f in failures) TestContext.Out.WriteLine(f);
        Assert.That(rows, Does.Contain(10300), "the dungeon window's tip is a dialog-opened event");
        Assert.That(opened, Does.Contain(10300), "the dungeon window's tip opens on the window");
        Assert.That(failures, Is.Empty);
        // the skips are bounded, so a row that clears early or a lost event cannot hide in them: no event is cleared by a
        // prerequisite of its save id, and the one KMS row waiting on a missing event is 11120 (its guideClear 11100 is not in
        // the KMS table; GMS2 has both)
        Assert.That(clearedByPrerequisite, Is.Empty, "events cleared by a prerequisite");
        Assert.That(unknownPrerequisite, Is.EquivalentTo(DataSets.HoldsKmsData ? new[] { "11120<-11100" } : Array.Empty<string>()),
            "events waiting on an event the table does not have");
        Assert.That(opened.Count, Is.EqualTo(rows.Count - unknownPrerequisite.Count), "every other dialog-opened event opens");
    }
}
