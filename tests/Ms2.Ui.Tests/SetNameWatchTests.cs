using System.Xml.Linq;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>SetNameWatch: one CEquipment's set name kept from worn-item lists, with the 500 ms tick's expiry check
/// (CEquipment::FUN_1411ebde0, equipment.cpp:2081-2093; the expired item marks the set, equipment.cpp:3068-3071) on made-up
/// set rows. The own player and every other player each hold one.</summary>
public class SetNameWatchTests
{
    static SetItemTable Table(string sets) => new(XDocument.Parse(sets), (p, c, k) => p.Elements(c), _ => true, _ => "", _ => "", null);

    // set 1: items 10, 11 give A_ with an effect (two pieces). Set 2: items 20, 21 give B_ with an effect.
    static readonly SetItemTable Sets = Table("<ms2>"
        + "<set id=\"1\" itemIDs=\"10,11\" showEffectIfItsSetItemMotion=\"1\"><part count=\"2\" animationPrefix=\"A_\" setEffect=\"Eff_A.xml\"/></set>"
        + "<set id=\"2\" itemIDs=\"20,21\"><part count=\"2\" animationPrefix=\"B_\" setEffect=\"Eff_B.xml\"/></set>"
        + "</ms2>");

    /// <summary>What a host does on a tick: fill the worn items again with their expiry as of now, commit.</summary>
    static bool Fill(SetNameWatch w, bool expireEleven, params (int Id, long Uid)[] worn)
    {
        w.Begin();
        foreach (var (id, uid) in worn) w.Add(id, uid, 1, expireEleven && id == 11);
        return w.Commit(Sets);
    }

    [Test]
    public void ASetOnTheWatchGivesItsNameAndTheFlag()
    {
        var w = new SetNameWatch();
        Assert.That(Fill(w, false, (10, 1)), Is.True, "a piece came");
        Assert.That(w.Name, Is.Empty, "one piece of two");
        Fill(w, false, (10, 1), (11, 2));
        Assert.That((w.Name, w.HasName), Is.EqualTo(("A_", true)));
        Fill(w, false, (10, 1));
        Assert.That(w.Name, Is.Empty, "a piece taken off");
    }

    [Test]
    public void TheTickDropsAPieceThatExpiredWithoutAnEquipChange()
    {
        var w = new SetNameWatch();
        Fill(w, false, (10, 1), (11, 2));
        Assert.That(w.Name, Is.EqualTo("A_"));
        // no put on or take off: the same two uids, one now past its expiry time
        Assert.That(Fill(w, true, (10, 1), (11, 2)), Is.True, "the expiry marked the set");
        Assert.That((w.Name, w.HasName), Is.EqualTo(("", false)));
    }

    [Test]
    public void AnUnchangedTickDoesNotRefresh()
    {
        var w = new SetNameWatch();
        Fill(w, false, (10, 1), (11, 2));
        Assert.That(Fill(w, false, (10, 1), (11, 2)), Is.False);
        Fill(w, true, (10, 1), (11, 2));
        Assert.That(Fill(w, true, (10, 1), (11, 2)), Is.False, "an item that stays expired marks nothing");
    }

    [Test]
    public void ANewPcStartsEmpty()
    {
        var w = new SetNameWatch();
        Fill(w, false, (10, 1), (11, 2));
        w.Reset();
        Assert.That((w.Name, w.HasName), Is.EqualTo(("", false)));
        Fill(w, false, (10, 1), (11, 2));
        Assert.That(w.Name, Is.EqualTo("A_"), "the worn items mark the new CEquipment again");
    }

    [Test]
    public void EachPlayerKeepsItsOwnName()
    {
        var mine = new SetNameWatch();
        var theirs = new SetNameWatch();
        Fill(mine, false, (10, 1), (11, 2));
        Fill(theirs, false, (20, 3), (21, 4));
        Assert.That((mine.Name, theirs.Name), Is.EqualTo(("A_", "B_")));
        Fill(theirs, false);
        Assert.That((mine.Name, theirs.Name), Is.EqualTo(("A_", "")));
    }

    [Test]
    public void AnotherPlayerWearingASetAsksForItsPrefixUntilItsWeaponsAreHeld()
    {
        var theirs = new SetNameWatch();
        Fill(theirs, false, (10, 1), (11, 2));
        Func<string, bool> has = n => n is "A_idle_a" or "idle_a" or "W_idle_a";
        // vfunc_60: not held, the set name; held with a weapon action, the weapon's prefix; held without an action, the set name
        string sheathed = SequenceResolve.PcPrefix(false, true, "W_", theirs.Name);
        Assert.That(sheathed, Is.EqualTo("A_"));
        Assert.That(SequenceResolve.Resolve("idle_a", sheathed, has), Is.EqualTo("A_idle_a"));
        Assert.That(SequenceResolve.PcPrefix(true, true, "W_", theirs.Name), Is.EqualTo("W_"));
        Assert.That(SequenceResolve.PcPrefix(true, false, "", theirs.Name), Is.EqualTo("A_"));
        // the set expires on the tick: the plain sequence again
        Fill(theirs, true, (10, 1), (11, 2));
        Assert.That(SequenceResolve.Resolve("idle_a", SequenceResolve.PcPrefix(false, true, "W_", theirs.Name), has), Is.EqualTo("idle_a"));
    }

    // Another player's worn items as the packets give them (FieldAddUser, ItemPutOn): RemoteLayer.UpdateSetName fills the watch
    // from these lists through SetNameWatch.Fill, the same fill as the own player's. Item 110 is a remade item of origin 10.
    static EquipItem Worn(int id, long uid, long expiry = 0) => new() { Id = id, Uid = uid, ExpiryTime = expiry };
    static int? GearLayer(int id) => id == 99 ? null : 1;
    static int OriginOf(int id) => id == 110 ? 10 : id;

    [Test]
    public void AnotherPlayersListsNameTheSetByOriginIdAndOutfitLayer()
    {
        var gear = new List<EquipItem> { Worn(110, 1), Worn(11, 2) };
        var none = new List<EquipItem>();
        var w = new SetNameWatch();
        w.Fill(gear, none, GearLayer, OriginOf, now: 5);
        Assert.That(w.Commit(Sets), Is.True);
        Assert.That(w.Name, Is.EqualTo("A_"), "the remade piece counts under its origin id");
        // the same two pieces on the outfit tab (layer 2) make the set too
        var outfit = new SetNameWatch();
        outfit.Fill(none, new List<EquipItem> { Worn(20, 3), Worn(21, 4) }, GearLayer, OriginOf, now: 5);
        outfit.Commit(Sets);
        Assert.That(outfit.Name, Is.EqualTo("B_"));
        // an item without data has no worn layer: not shown, so it does not count
        var unknown = new SetNameWatch();
        unknown.Fill(new List<EquipItem> { Worn(10, 5), Worn(99, 6) }, none, id => id == 10 ? 1 : null, OriginOf, now: 5);
        unknown.Commit(Sets);
        Assert.That(unknown.Name, Is.Empty);
    }

    [Test]
    public void AnotherPlayersPieceExpiresOnTheTickAtItsExpiryTime()
    {
        // CItem::IsExpired: m_80 > 0 && m_80 <= server time; the 500 ms tick refills with the server time and drops the piece
        var gear = new List<EquipItem> { Worn(10, 1), Worn(11, 2, expiry: 1000) };
        var w = new SetNameWatch();
        w.Fill(gear, null, GearLayer, OriginOf, now: 999);
        w.Commit(Sets);
        Assert.That(w.Name, Is.EqualTo("A_"), "one second before the expiry time");
        w.Fill(gear, null, GearLayer, OriginOf, now: 1000);
        Assert.That(w.Commit(Sets), Is.True, "the expired piece marks the set");
        Assert.That(w.Name, Is.Empty, "at the expiry time the piece has expired");
        Assert.That(SetNameWatch.Expired(Worn(10, 1, expiry: 0), long.MaxValue), Is.False, "no expiry time never expires");
    }

    [Test]
    public void AnUnchangedRemoteFillAllocatesNothing()
    {
        // every other player's watch refills on each 500 ms tick: with nothing changed that costs no allocation
        var gear = new List<EquipItem> { Worn(110, 1), Worn(11, 2) };
        var outfit = new List<EquipItem> { Worn(20, 3) };
        Func<int, int?> layer = GearLayer; Func<int, int> origin = OriginOf;
        var w = new SetNameWatch();
        for (int i = 0; i < 50; i++) { w.Fill(gear, outfit, layer, origin, 5); w.Commit(Sets); }
        long bytes = Alloc.Least(() => { for (int i = 0; i < 1000; i++) { w.Fill(gear, outfit, layer, origin, 5); w.Commit(Sets); } });
        Assert.That(bytes, Is.LessThanOrEqualTo(0), $"{bytes} bytes over 1000 ticks");
    }

    [Test]
    public void ATickThatChangesNothingAllocatesNothing()
    {
        var w = new SetNameWatch();
        Fill(w, false, (10, 1), (11, 2));
        for (int i = 0; i < 50; i++) Fill(w, false, (10, 1), (11, 2));   // warm the buffers
        long bytes = Alloc.Least(() =>
        {
            for (int i = 0; i < 1000; i++)
            {
                w.Begin();
                w.Add(10, 1, 1, false);
                w.Add(11, 2, 1, false);
                w.Commit(Sets);
            }
        });
        Assert.That(bytes, Is.LessThanOrEqualTo(0), $"{bytes} bytes over 1000 ticks");
    }
}

/// <summary>SetNameWatch on the data's sets (needs MS2_DATA / MS2_GMS2_DATA): every set with an animation prefix on a part with
/// a set effect names the PC when all its items are worn, and the tick drops the name once they expired, with no equip change.</summary>
[DataFixture]
public class SetNameWatchDataTests
{
    [Test, GameData]
    public void EveryMotionSetNamesThePcAndTheTickDropsItOnExpiry()
    {
        var sets = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en").SetItems;
        var motion = sets.All.Where(s => s.Parts.Any(p => p.Key <= s.ItemIds.Count && p.Value.AnimationPrefix.Length > 0 && p.Value.SetEffect.Length > 0)).ToList();
        Assert.That(motion, Is.Not.Empty, "no set part with an animation prefix and a set effect");
        var unnamed = new List<int>();
        var kept = new List<int>();
        foreach (var set in motion)
        {
            var w = new SetNameWatch();
            for (int pass = 0; pass < 2; pass++)
            {
                w.Begin();
                for (int i = 0; i < set.ItemIds.Count; i++) w.Add(set.ItemIds[i], 1000 + i, 1, pass == 1);
                w.Commit(sets);
                if (pass == 0 && w.Name.Length == 0) unnamed.Add(set.Id);
                if (pass == 1 && w.Name.Length != 0) kept.Add(set.Id);
            }
        }
        Assert.That(unnamed, Is.Empty, $"{motion.Count} motion sets named on wear");
        Assert.That(kept, Is.Empty, $"{motion.Count} motion sets dropped on expiry");
    }
}
