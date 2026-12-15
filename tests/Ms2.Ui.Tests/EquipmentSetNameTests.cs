using System.Xml.Linq;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>EquipmentSetName (CEquipment::FUN_1411ec480, equipment.cpp:2681-2792) on made-up set rows: the animation prefix of
/// a complete set part per layer, the show-effect flag, the effect gate that keeps the old name, set id order and the marks.</summary>
public class EquipmentSetNameTests
{
    static SetItemTable Table(string sets) => new(XDocument.Parse(sets), (p, c, k) => p.Elements(c), _ => true, _ => "", _ => "", null);

    // set 1: items 10, 11; two pieces give the prefix A_ with an effect, shown. Set 2: item 20, 21; B_ with an effect, not
    // shown. Set 3: items 30, 31; C_ without an effect. Item 40 is in no set.
    static readonly SetItemTable Sets = Table("<ms2>"
        + "<set id=\"1\" itemIDs=\"10,11\" showEffectIfItsSetItemMotion=\"1\"><part count=\"1\" str=\"1\"/>"
        + "<part count=\"2\" animationPrefix=\"A_\" setEffect=\"Eff_A.xml\" groundAttribute=\"A\"/></set>"
        + "<set id=\"2\" itemIDs=\"20,21\"><part count=\"2\" animationPrefix=\"B_\" setEffect=\"Eff_B.xml\"/></set>"
        + "<set id=\"3\" itemIDs=\"30,31\"><part count=\"2\" animationPrefix=\"C_\"/></set>"
        + "</ms2>");

    static EquipmentSetName.Piece P(int id, long uid, int layer = 1, bool expired = false) => new(id, uid, layer, expired);

    static EquipmentSetName Worn(EquipmentSetName s, params EquipmentSetName.Piece[] worn)
    {
        foreach (var w in worn) s.ItemChanged(Sets, w.SetItemId, w.Layer);
        s.RefreshIfDirty(Sets, worn);
        return s;
    }

    [Test]
    public void TheReaderKeepsThePartsPrefixEffectAndGround()
    {
        var part = Sets.Get(1).Parts[2];
        Assert.That((part.AnimationPrefix, part.SetEffect, part.GroundAttribute), Is.EqualTo(("A_", "Eff_A.xml", "A")));
        Assert.That(Sets.Get(1).Parts[1].AnimationPrefix, Is.Empty);
        Assert.That(Sets.IsShowEffect(1), Is.True);
        Assert.That(Sets.IsShowEffect(2), Is.False);
        Assert.That(Sets.IsShowEffect(99), Is.False);
    }

    [Test]
    public void TheCompleteSetPartGivesThePrefixAndTheShowFlag()
    {
        var s = new EquipmentSetName();
        Worn(s, P(10, 1));
        Assert.That(s.Name, Is.Empty, "one piece of two");
        Worn(s, P(10, 1), P(11, 2));
        Assert.That((s.Name, s.HasName), Is.EqualTo(("A_", true)));
        Worn(s, P(10, 1));
        Assert.That((s.Name, s.HasName), Is.EqualTo(("", false)), "a piece taken off");
    }

    [Test]
    public void PiecesCountPerLayerAndExpiredOnesNot()
    {
        Assert.That(Worn(new EquipmentSetName(), P(10, 1, 0), P(11, 2, 1)).Name, Is.Empty, "two layers");
        Assert.That(Worn(new EquipmentSetName(), P(10, 1, 2), P(11, 2, 2)).Name, Is.EqualTo("A_"), "the outfit layer");
        Assert.That(Worn(new EquipmentSetName(), P(10, 1, 3), P(11, 2, 3)).Name, Is.Empty, "layer 3 is not read");
        Assert.That(Worn(new EquipmentSetName(), P(10, 1), P(11, 2, expired: true)).Name, Is.Empty, "an expired piece");
    }

    [Test]
    public void TheLastSetInIdOrderNamesIt()
    {
        var s = Worn(new EquipmentSetName(), P(21, 4), P(10, 1), P(20, 3), P(11, 2));
        Assert.That((s.Name, s.HasName), Is.EqualTo(("B_", false)));
        // the later layer wins over a lower set id
        Assert.That(Worn(new EquipmentSetName(), P(20, 3, 0), P(21, 4, 0), P(10, 1, 2), P(11, 2, 2)).Name, Is.EqualTo("A_"));
    }

    [Test]
    public void ANameIsStoredOnlyWhenAnEffectChangesOrForced()
    {
        var s = Worn(new EquipmentSetName(), P(30, 5), P(31, 6));
        Assert.That(s.Name, Is.Empty, "no set effect, nothing changed");
        s.Refresh(Sets, new[] { P(30, 5), P(31, 6) }, true);
        Assert.That(s.Name, Is.EqualTo("C_"), "forced");
        Worn(s, P(30, 5));
        Assert.That(s.Name, Is.EqualTo("C_"), "taking off a piece changes no effect, the old name stays");
    }

    [Test]
    public void OnlySetItemsAndLayerThreeMarkTheRefresh()
    {
        var s = new EquipmentSetName();
        s.ItemChanged(Sets, 40, 1);
        Assert.That(s.RefreshIfDirty(Sets, new[] { P(10, 1), P(11, 2) }), Is.False);
        Assert.That(s.Name, Is.Empty);
        s.ItemChanged(Sets, 40, 3);
        Assert.That(s.RefreshIfDirty(Sets, new[] { P(10, 1), P(11, 2) }), Is.True);
        Assert.That(s.Name, Is.EqualTo("A_"));
        Assert.That(s.RefreshIfDirty(Sets, new[] { P(10, 1) }), Is.False, "the mark is cleared");
    }
}

/// <summary>The set effects (CEquipment::FUN_1411eaa00 / FUN_1411efa00, equipment.cpp:2057-2070, :1672-1681, :2740-2792): started
/// per layer, stopped when the layer's set breaks, all stopped together when every layer changed, replayed when one ended; the
/// ground attribute override (PCBase::FUN_141671480, pcbase.cpp:2488-2500).</summary>
public class EquipmentSetEffectTests
{
    static SetItemTable Table(string sets) => new(XDocument.Parse(sets), (p, c, k) => p.Elements(c), _ => true, _ => "", _ => "", null);

    // set 1: items 10, 11 effect Eff_A with ground A; set 2: items 20, 21 effect Eff_B; set 4: items 40, 41 effect Eff_D
    static readonly SetItemTable Sets = Table("<ms2>"
        + "<set id=\"1\" itemIDs=\"10,11\" showEffectIfItsSetItemMotion=\"1\"><part count=\"2\" animationPrefix=\"A_\" setEffect=\"Eff_A.xml\" groundAttribute=\"A\"/></set>"
        + "<set id=\"2\" itemIDs=\"20,21\"><part count=\"2\" setEffect=\"Eff_B.xml\"/></set>"
        + "<set id=\"4\" itemIDs=\"40,41\"><part count=\"2\" setEffect=\"Eff_D.xml\"/></set>"
        + "</ms2>");

    sealed class Host
    {
        public readonly List<string> Log = new();
        public readonly HashSet<int> Alive = new();
        int next;
        public EquipmentSetName.EffectHost Api => new()
        {
            Start = (name, group) => { Log.Add($"start {name}@{group}"); Alive.Add(++next); return next; },
            Stop = id => { Log.Add($"stop {id}"); Alive.Remove(id); },
            Alive = Alive.Contains,
        };
    }

    static EquipmentSetName.Piece P(int id, long uid, int layer) => new(id, uid, layer, false);

    static EquipmentSetName Dress(Host host, params EquipmentSetName.Piece[] worn)
    {
        var s = new EquipmentSetName { Host = host.Api };
        Wear(s, worn);
        return s;
    }

    static void Wear(EquipmentSetName s, params EquipmentSetName.Piece[] worn)
    {
        foreach (var w in worn) s.ItemChanged(Sets, w.SetItemId, w.Layer);
        s.RefreshIfDirty(Sets, worn);
    }

    [Test]
    public void ACompleteSetStartsItsEffectOnItsLayerAndBreakingItStopsIt()
    {
        var host = new Host();
        var s = Dress(host, P(10, 1, 1), P(11, 2, 1));
        Assert.That(host.Log, Is.EqualTo(new[] { "start Eff_A.xml@1" }));
        Wear(s, P(10, 1, 1));
        Assert.That(host.Log, Is.EqualTo(new[] { "start Eff_A.xml@1", "stop 1" }));
        Assert.That(host.Alive, Is.Empty);
    }

    [Test]
    public void ALayerThatDidNotChangeKeepsItsEffect()
    {
        var host = new Host();
        var s = Dress(host, P(10, 1, 0), P(11, 2, 0));
        Wear(s, P(10, 1, 0), P(11, 2, 0), P(20, 3, 1), P(21, 4, 1));
        Assert.That(host.Log, Is.EqualTo(new[] { "start Eff_A.xml@0", "start Eff_B.xml@1" }), "layer 0 is not played again");
        Wear(s, P(10, 1, 0), P(11, 2, 0), P(20, 3, 1));
        Assert.That(host.Log[^1], Is.EqualTo("stop 2"), "only layer 1's effect stops");
        Assert.That(host.Alive, Is.EquivalentTo(new[] { 1 }));
    }

    [Test]
    public void EveryLayerChangingStopsAllAndStartsTheNew()
    {
        var host = new Host();
        var s = Dress(host, P(10, 1, 0), P(11, 2, 0), P(20, 3, 1), P(21, 4, 1), P(40, 5, 2), P(41, 6, 2));
        Assert.That(host.Alive, Has.Count.EqualTo(3));
        foreach (int id in new[] { 10, 20, 40 }) s.ItemChanged(Sets, id, 0);   // the taken-off items mark the set (SetNameWatch.Commit)
        Wear(s);   // all three sets taken off: ClearSetEffects
        Assert.That(host.Alive, Is.Empty);
        Assert.That((s.Name, s.HasName, s.Ground), Is.EqualTo(("", false, "")));
    }

    [Test]
    public void AnEffectThatEndedStartsAgainAtTheNextRefresh()
    {
        var host = new Host();
        var worn = new[] { P(10, 1, 0), P(11, 2, 0), P(20, 3, 1), P(21, 4, 1) };
        var s = Dress(host, worn);
        host.Alive.Remove(2);   // layer 1's effect ended on its own (OnSetEffectNotice, removed)
        s.ItemChanged(Sets, 40, 3);
        s.RefreshIfDirty(Sets, worn);
        Assert.That(host.Log, Is.EqualTo(new[] { "start Eff_A.xml@0", "start Eff_B.xml@1", "start Eff_B.xml@1" }), "m_nEffect == 0 on the last layer");
        Assert.That(host.Alive, Is.EquivalentTo(new[] { 1, 3 }));
    }

    [Test]
    public void NothingChangedPlaysNothing()
    {
        var host = new Host();
        var worn = new[] { P(10, 1, 0), P(11, 2, 0) };
        var s = Dress(host, worn);
        s.ItemChanged(Sets, 40, 3);
        s.RefreshIfDirty(Sets, worn);
        Assert.That(host.Log, Has.Count.EqualTo(1));
    }

    [Test]
    public void TheGroundAttributeFollowsTheWornSet()
    {
        var host = new Host();
        var s = Dress(host, P(10, 1, 1), P(11, 2, 1));
        Assert.That(s.Ground, Is.EqualTo("A"));
        Wear(s, P(10, 1, 1));
        Assert.That(s.Ground, Is.Empty);
    }

    [TestCase("Grass", "A", 0, false, false, ExpectedResult = "A")]
    [TestCase("Grass", "", 0, false, false, ExpectedResult = "Grass")]
    [TestCase("Water", "A", EquipmentSetName.WaterKind, false, false, ExpectedResult = "Water")]
    [TestCase("Grass", "A", 0, true, true, ExpectedResult = "Grass")]
    [TestCase("Grass", "A", 0, true, false, ExpectedResult = "A")]
    [TestCase("Grass", "A", 0, false, true, ExpectedResult = "A")]
    public string TheGroundOverrideAsPcbaseSaysIt(string touched, string set, int kind, bool shows, bool weaponAction) =>
        EquipmentSetName.GroundFor(touched, set, kind, shows, weaponAction);

    [Test]
    public void AWatchStopsItsEffectsOnReleaseAndReplaysThemOnANewBody()
    {
        var host = new Host();
        var watch = new SetNameWatch { Effects = host.Api };
        watch.Add(10, 1, 0, false); watch.Add(11, 2, 0, false);
        watch.Commit(Sets);
        Assert.That(host.Alive, Has.Count.EqualTo(1));
        watch.Replay(Sets);
        Assert.That(host.Log, Is.EqualTo(new[] { "start Eff_A.xml@0", "stop 1", "start Eff_A.xml@0" }), "a forced refresh plays anew");
        watch.Release();
        Assert.That(host.Alive, Is.Empty);
        Assert.That(watch.Name, Is.Empty);
    }
}

/// <summary>EquipmentSetName on the data's sets (needs MS2_DATA / MS2_GMS2_DATA): every set with an animation prefix on a part
/// that also has a set effect names the equipment when all its items are worn on one layer.</summary>
[DataFixture]
public class EquipmentSetNameDataTests
{
    [Test, GameData]
    public void EveryCompleteMotionSetNamesTheEquipment()
    {
        var sets = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en").SetItems;
        var motion = sets.All.Where(s => s.Parts.Any(p => p.Key <= s.ItemIds.Count && p.Value.AnimationPrefix.Length > 0 && p.Value.SetEffect.Length > 0)).ToList();
        Assert.That(motion, Is.Not.Empty, "no set part with an animation prefix and a set effect");
        var unnamed = new List<int>();
        foreach (var set in motion)
        {
            var s = new EquipmentSetName();
            var worn = set.ItemIds.Select((id, i) => new EquipmentSetName.Piece(id, 1000 + i, 1, false)).ToList();
            foreach (var w in worn) s.ItemChanged(sets, w.SetItemId, w.Layer);
            s.RefreshIfDirty(sets, worn);
            if (s.Name.Length == 0) unnamed.Add(set.Id);
        }
        Assert.That(unnamed, Is.Empty, $"{motion.Count} motion sets");
    }
}

/// <summary>The data's set effects and ground attributes (needs MS2_DATA / MS2_GMS2_DATA): every set effect name resolves to an
/// effect with parts, and every ground attribute is one the ground table knows.</summary>
[DataFixture]
public class EquipmentSetEffectDataTests
{
    [Test, GameData]
    public void EverySetEffectResolvesAndEveryGroundAttributeIsKnown()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var sets = GameTables.Shared(packs, "en").SetItems;
        var effects = new Ms2.Formats.World.EffectTable(packs);
        var names = new SortedSet<string>(StringComparer.Ordinal);
        var grounds = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var set in sets.All)
            foreach (var part in set.Parts.Values)
            {
                if (part.SetEffect.Length > 0) names.Add(part.SetEffect);
                if (part.GroundAttribute.Length > 0) grounds.Add(part.GroundAttribute);
            }
        TestContext.Out.WriteLine($"{DataSets.Name}: {sets.All.Count()} sets, {names.Count} set effects, {grounds.Count} ground attributes ({string.Join(",", grounds)})");
        var missing = names.Where(n => !packs.Exists("Xml", "effect/" + n.ToLowerInvariant())).ToList();
        Assert.That(missing, Is.Empty, $"{names.Count} set effects");
        // the data's own empty effect files (a bare <ms2/>) play nothing, as in the client: only the second Lucifer skin's
        var empty = names.Where(n => effects.Get(n) is not { Count: > 0 }).ToList();
        Assert.That(empty, Is.EqualTo(new[] { "Item/SpecialSkin/Lucifer_B/Eff_Lucifer_Set_01.xml" }));
        Assert.That(names.Count - empty.Count, Is.GreaterThan(10));
    }

    [Test, GameData]
    public void EverySetWithAnEffectPartStartsItWhenWornOnAnyLayer()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var sets = GameTables.Shared(packs, "en").SetItems;
        int played = 0;
        var wrong = new List<string>();
        foreach (var set in sets.All)
            foreach (int layer in new[] { 0, 1, 2 })
            {
                var log = new List<string>();
                var s = new EquipmentSetName { Host = new() { Start = (n, g) => { log.Add(n + "@" + g); return log.Count; }, Stop = _ => { }, Alive = _ => true } };
                var worn = set.ItemIds.Select((id, i) => new EquipmentSetName.Piece(id, 1000 + i, layer, false)).ToList();
                foreach (var w in worn) s.ItemChanged(sets, w.SetItemId, w.Layer);
                s.RefreshIfDirty(sets, worn);
                bool has = set.Parts.Any(p => p.Key <= set.ItemIds.Count && p.Value.SetEffect.Length > 0);
                if (!has) continue;
                played++;
                if (log.Count == 0) wrong.Add($"{set.Id}@{layer}");
            }
        TestContext.Out.WriteLine($"{DataSets.Name}: {played} set layers with an effect part");
        Assert.That(wrong.Take(20), Is.Empty, $"{wrong.Count} of {played} set layers started no effect");
    }
}
