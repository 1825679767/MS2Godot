using System.Numerics;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Guide;
using Ms2.Ui.Items;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The tutorial's limits on the quick slot edits and the click of a taken one: FUN_14092f690, FUN_14092fac0 and
/// SendKeyTableMode5 (unnamed/unit_14092f420_accountsessionstate.cpp:352, :418, :481) ask CGuideManager::IsRestricted for
/// 10 (ShortcutModify), 11 (all but slot 8) and 12 (all but slot 9), give the notice 0x888 and send nothing.
/// </summary>
[NonParallelizable]   // UiSound.Requested
public class QuickSlotGuideLimitTests
{
    const int All = (int)GuideLimit.ShortcutModify, But8 = (int)GuideLimit.ShortcutModifyExceptIndex8, But9 = (int)GuideLimit.ShortcutModifyExceptIndex9;

    readonly List<string> sounds = new();
    readonly List<IOutPacket> sent = new();
    readonly List<int> notices = new();

    [SetUp]
    public void SetUp()
    {
        sounds.Clear(); sent.Clear(); notices.Clear();
        UiSound.Requested = (name, _) => sounds.Add(name);
    }

    [TearDown] public void TearDown() => UiSound.Requested = null;

    static SlotWorld World(params int[] limits) => new()
    {
        Tables = new SkillTables(JobTable.Empty, new SkillDataTable(
            () => new[] { XDocument.Parse("<ms2><skill id=\"100\"><basic mainType=\"1\"/><level value=\"1\"/></skill><skill id=\"300\"><basic mainType=\"6\"/><level value=\"1\"/></skill></ms2>") },
            (e, name, _) => e.Elements(name).ToList())),
        GuideLimited = limits.Contains,
    };

    bool Add(SlotWorld w, int slot, int skill = 100) => QuickSlotEdit.Add(w, _ => false, sent.Add, notices.Add, skill, 0, 0, 0, slot);
    bool Append(SlotWorld w, bool full = false, int skill = 100) => QuickSlotEdit.Append(w, _ => false, sent.Add, notices.Add, full, skill, 0, 0, 0);
    bool Remove(SlotWorld w, int slot, int skill = 100) => QuickSlotEdit.Remove(w, sent.Add, notices.Add, skill, 0, 0, 0, slot);

    [Test]
    public void ALimitLetsOnlyItsOwnSlotThrough()
    {
        foreach (var (limits, open) in new (int[], int[])[]
                 { (new[] { All }, Array.Empty<int>()), (new[] { But8 }, new[] { 8 }), (new[] { But9 }, new[] { 9 }), (new[] { But8, But9 }, Array.Empty<int>()), (new[] { All, But8 }, Array.Empty<int>()) })
        {
            var taken = new List<int>();
            sent.Clear(); notices.Clear(); sounds.Clear();
            for (int slot = 0; slot < QuickSlotEdit.ShownSlotCount; slot++)
                if (Add(World(limits), slot)) taken.Add(slot);
            string what = string.Join("+", limits);
            Assert.That(taken, Is.EqualTo(open), what);
            Assert.That(sent, Has.Count.EqualTo(open.Length), what);
            Assert.That(sounds, Has.Count.EqualTo(open.Length), what);
            Assert.That(notices, Is.EqualTo(Enumerable.Repeat(0x888, QuickSlotEdit.ShownSlotCount - open.Length)), what);
        }
        Assert.That(Add(World((int)GuideLimit.ItemUse), 0), Is.True, "another limit does not refuse");
    }

    [Test]
    public void AddAsksTheLimitBeforeTheSkillAndAppendAfterIt()
    {
        // FUN_14092f690 asks first (:354); FUN_14092fac0 after the full slots' and the skill's own refusals (:459)
        Add(World(All), 0, skill: 300);
        Append(World(All), skill: 300);
        Append(World(All), full: true);
        Assert.That(notices, Is.EqualTo(new[] { 0x888, QuickSlotEdit.PassiveNotice, QuickSlotEdit.SlotsFullNotice }));
        Assert.That(sent, Is.Empty);
        Assert.That(sounds, Is.Empty);
    }

    [TestCase(All)] [TestCase(But8)] [TestCase(But9)]
    public void EveryLimitRefusesAppend(int limit)
    {
        Assert.That(Append(World(limit)), Is.False);
        Assert.That((notices.Single(), sent.Count, sounds.Count), Is.EqualTo((0x888, 0, 0)));
    }

    [Test]
    public void RemoveAsksOnlyTheLimitOfEverySlot()
    {
        Assert.That(Remove(World(All), 3, skill: 0), Is.False, "an empty slot");
        Assert.That(notices, Is.Empty, "an empty slot gives no notice");
        Assert.That(Remove(World(All), 3), Is.False);
        Assert.That((notices.Single(), sent.Count, sounds.Count), Is.EqualTo((0x888, 0, 0)));
        Assert.That(Remove(World(But8), 3), Is.True);
        Assert.That(Remove(World(But9), 3), Is.True);
        Assert.That(sent, Has.Count.EqualTo(2));
    }

    [Test]
    public void ATakenEditClicksOnceAlsoWithASkillSetHeld()
    {
        foreach (bool held in new[] { false, true })
        {
            sounds.Clear(); sent.Clear();
            var w = World();
            w.SkillSetActive = held;
            Assert.That(Add(w, 1) && Append(w) && Remove(w, 1), Is.True);
            Assert.That(sounds, Is.EqualTo(new[] { "button_click", "button_click", "button_click" }), $"skill set {held}");
            Assert.That(sent, Has.Count.EqualTo(held ? 0 : 3));
        }
        sounds.Clear();
        Add(World(), 1, skill: 300);
        Assert.That(sounds, Is.Empty, "a refused edit is silent");
    }
}

/// <summary>
/// The limits over the tutorials of the data (table/guide*.xml): each event that holds one gives it back when it ends, and
/// each event that waits for a skill on a quick slot can be done under every limit held at that moment, with the item its
/// arrow points at put on the slot it asks for.
/// </summary>
[NonParallelizable]   // GuideManager.Current
[DataFixture]
public class QuickSlotGuideLimitDataTests
{
    static readonly GuideLimit[] Limits = { GuideLimit.ShortcutModify, GuideLimit.ShortcutModifyExceptIndex8, GuideLimit.ShortcutModifyExceptIndex9 };

    sealed class FieldWorld(int field) : GuideWorld
    {
        readonly GuideTests.World pane = new();
        public uint Time = 1000;
        public readonly QuickSlotEntry[] Bar = new QuickSlotEntry[QuickSlotEdit.ShownSlotCount];
        public override uint Now => Time;
        public bool NoPane, CutScene;
        public override bool CutScenePlaying => CutScene;
        public override IGuideEventPane Pane => NoPane ? null : pane.Pane;
        public override int GuideMode => 1;
        public override int SceneId => 0x620000c;
        public override bool HasPlayer => true;
        public override int FieldId => field;
        public override int QuickSlotSkill(int slot) => Bar[slot].SkillId;
    }

    [TearDown] public void TearDown() => GuideManager.Current = null;

    static GuideManager Manager(FieldWorld w)
    {
        var g = new GuideManager(w);
        g.Load(GuideTable.Load(TestData.Packs(DataSets.Dir())));
        g.ReceiveStates(new GuideRecordIn(Array.Empty<(int, int)>(), 0));
        return GuideManager.Current = g;
    }

    static IEnumerable<GuideLimit> Held(GuideEntity e) => e.Actions.OfType<LimitAction>().Select(a => a.Limit).Where(Limits.Contains);

    static IEnumerable<GuideCondition> Flat(IEnumerable<GuideCondition> list) => list.SelectMany(c => c switch
    {
        AnyOneCondition a => Flat(a.Children),
        AllOfCondition a => Flat(a.Children),
        _ => new[] { c },
    });

    /// <summary>What starts an event: its trigger conditions (the load moves the field and the cleared event there) and its open ones.</summary>
    static IEnumerable<GuideCondition> Starts(GuideEntity e) => e.TriggerConditions.Concat(e.OpenConditions);

    static void Tick(FieldWorld w, GuideManager g, int steps = 5)
    {
        for (int i = 0; i < steps; i++) { w.Time += 300; g.OwnPcTick(); }
    }

    [Test, GameData]
    public void EveryLimitEndsWithItsEvent()
    {
        var g = Manager(new FieldWorld(0));
        int events = 0;
        foreach (var e in g.Entities.Where(e => Held(e).Any()).ToList())
        {
            events++;
            g.ChangeEntityState(e.Id);
            foreach (var limit in Held(e)) Assert.That(GuideManager.IsLimitActive((int)limit), Is.True, $"event {e.Id} holds {limit}");
            Assert.That(QuickSlotEdit.Append(new SlotWorld { Tables = new SkillTables(JobTable.Empty, new SkillDataTable(() => new[] { XDocument.Parse("<ms2><skill id=\"100\"><basic mainType=\"1\"/><level value=\"1\"/></skill></ms2>") }, (x, n, _) => x.Elements(n).ToList())) },
                _ => false, _ => Assert.Fail("sent"), null, false, 100, 0, 0, 0), Is.False, $"event {e.Id}: the default limit read is the session's guide");
            e.Clear(true);
            foreach (var limit in Limits) Assert.That(GuideManager.IsLimitActive((int)limit), Is.False, $"event {e.Id} gave {limit} back");
        }
        TestContext.Out.WriteLine($"{events} events with a quick slot limit");
        Assert.That(events, Is.GreaterThan(100));
    }

    /// <summary>
    /// A tutorial left before its step ends: a field change, a portal, a warp, a death's return and a channel change stop every event
    /// (StopAndUpdate @0x14138b140, also with the pane gone or a cut scene running, when no event is updated), a new login clears them with
    /// its saved steps (ReceiveStates @0x14138b280), and without a session's guide nothing is limited.
    /// </summary>
    [Test, GameData]
    public void NoLimitOutlivesALeftTutorial()
    {
        var w = new FieldWorld(0);
        var g = Manager(w);
        var holders = g.Entities.Where(e => Held(e).Any()).ToList();
        var ways = new (string Name, Action Leave)[]
        {
            ("field change", g.StopAndUpdate),
            ("field change, no pane", () => { w.NoPane = true; g.StopAndUpdate(); w.NoPane = false; }),
            ("field change, cut scene", () => { w.CutScene = true; g.StopAndUpdate(); w.CutScene = false; }),
            ("login", () => g.ReceiveStates(new GuideRecordIn(Array.Empty<(int, int)>(), 0))),
        };
        foreach (var (name, leave) in ways)
        {
            foreach (var e in holders) g.ChangeEntityState(e.Id);
            Assert.That(Limits.Any(l => GuideManager.IsLimitActive((int)l)), Is.True, name + ": held");
            leave();
            foreach (var l in Limits) Assert.That(GuideManager.IsLimitActive((int)l), Is.False, $"{name}: {l}");
        }
        foreach (var e in holders) g.ChangeEntityState(e.Id);
        GuideManager.Current = null;
        foreach (var l in Limits) Assert.That(GuideManager.IsLimitActive((int)l), Is.False, "no session");
        TestContext.Out.WriteLine("closes by: " + string.Join("; ", holders.GroupBy(e => string.Join("+", Flat(e.CloseConditions).Select(c => c.GetType().Name).Distinct().OrderBy(n => n)))
            .OrderByDescending(x => x.Count()).Select(x => $"{(x.Key == "" ? "none" : x.Key)} x{x.Count()} ({string.Join(",", x.Take(4).Select(e => e.Id))})")));
    }

    [Test, GameData]
    public void EveryQuickSlotStepOfATutorialCanBeDone()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var ids = Manager(new FieldWorld(0)).Entities.Where(e => Flat(e.CloseConditions).OfType<ExistShortcutCondition>().Any()).Select(e => e.Id).ToList();
        var done = new List<string>();
        int alones = 0;
        foreach (int id in ids)
        {
            var probe = Manager(new FieldWorld(0)).FindEntity(id);
            // a step that only skips itself when the skill is on the bar already (it waits for the open bag, say) and holds every slot
            if (!probe.CloseConditions.OfType<ExistShortcutCondition>().Any())
            {
                Assert.That(!Held(probe).Any() || probe.CloseConditions.OfType<AnyOneCondition>().All(a => a.Children.Any(c => c is not ExistShortcutCondition)),
                    Is.True, $"event {id} closes another way");
                continue;
            }
            int field = Flat(Starts(probe)).OfType<FieldIdCondition>().Select(c => c.Value != 0 ? c.Value : c.RangeBeg).FirstOrDefault();
            var w = new FieldWorld(field);
            var g = Manager(w);
            var e = g.FindEntity(id);
            // the tutorial has come to this step: the steps before it are saved
            if (e.SaveId != 0) g.ReceiveStates(new GuideRecordIn(new[] { (e.SaveId, e.SaveStep - 1) }, 0));
            foreach (var c in Flat(Starts(e)).OfType<GuideClearCondition>()) g.FinishById(c.GuideId);
            g.QueueOccurrence(GuideOccurrence.FieldId, field);
            Tick(w, g);
            bool alone = e.State != 0;
            if (!alone) g.ChangeEntityState(id);
            Assert.That(e.State, Is.Not.Zero, $"event {id} is open");
            var held = Limits.Where(l => GuideManager.IsLimitActive((int)l)).ToList();

            var asked = Flat(e.CloseConditions).OfType<ExistShortcutCondition>().ToList();
            int skill = asked[0].SkillId;
            // the item the step's arrow points at; a step without one waits for the skill itself
            int item = e.Actions.OfType<UiArrowDialogAction>().Select(a => a.CustomPosValue).FirstOrDefault(v => v != 0 && tables.Items.Get(v) != null);
            var world = new SlotWorld { Tables = tables.Skills, ItemData = i => tables.Items.Get(i), Inventory = item == 0 ? Array.Empty<EquipItem>() : new[] { new EquipItem { Id = item, Uid = 7, Amount = 1 } } };
            var sent = new List<IOutPacket>();
            var took = new List<int>();
            for (int slot = 0; slot < w.Bar.Length; slot++)
            {
                var entry = item != 0 ? QuickSlotEdit.AddFromInventory(world, _ => false, sent.Add, null, null, 7, 0, slot)
                    : QuickSlotEdit.Add(world, _ => false, sent.Add, null, skill, 0, 0, 0, slot) ? new QuickSlotEntry(skill, 0, 0) : null;
                if (entry is not { } put) continue;
                Assert.That(put.SkillId, Is.EqualTo(skill), $"event {id}: item {item} brings the skill asked for");
                took.Add(slot);
            }
            done.Add($"{id} ({(alone ? "opens by itself" : "opened")}, field {field}, item {item}): held {string.Join("+", held)}, asks {string.Join(",", asked.Select(a => a.SlotIndex))}, takes {string.Join(",", took)}");
            Assert.That(took.Intersect(asked.Select(a => a.SlotIndex)), Is.Not.Empty, done[^1]);
            if (Held(e).Contains(GuideLimit.ShortcutModifyExceptIndex8)) Assert.That(took, Is.EqualTo(new[] { 8 }), done[^1]);
            if (Held(e).Contains(GuideLimit.ShortcutModifyExceptIndex9)) Assert.That(took, Is.EqualTo(new[] { 9 }), done[^1]);
            if (!Held(e).Any()) continue;

            // the entry is on the bar: the step closes by itself and its limits go
            w.Bar[asked[0].SlotIndex] = new QuickSlotEntry(skill, item, 7);
            Assert.That(e.CheckClose(), Is.EqualTo(1), $"event {id} may close");
            if (!alone) continue;
            alones++;
            Tick(w, g);
            Assert.That(e.State, Is.Zero, $"event {id} closed");
            Assert.That(g.IsCleared(id), Is.True, $"event {id} is cleared");
            foreach (var l in Held(e)) Assert.That(GuideManager.IsLimitActive((int)l), Is.False, $"event {id} gave {l} back");
        }
        TestContext.Out.WriteLine(string.Join("\n", done));
        Assert.That(done, Has.Count.GreaterThanOrEqualTo(5));
        Assert.That(alones, Is.GreaterThanOrEqualTo(1), "a step with a quick slot limit opened and closed by itself");
    }
}
