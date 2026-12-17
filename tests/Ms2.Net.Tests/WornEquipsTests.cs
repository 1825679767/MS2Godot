using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The slot logic of another player's put-on / put-off: the lists (CEquipment::EquipItem, FUN_1411e3960), which slots
/// rebuild and what a replace asset takes the place of.</summary>
public class WornEquipsTests {
    static EquipItem It(int id, long uid, EquipSlot slot) => new() { Id = id, Uid = uid, Slot = slot };
    // item ids under 20000000 are gear (layer 0), 20000000 and up are outfits (layer 1), 0 = no model preset
    static int? Layer(int id) => id == 0 ? null : id >= 20000000 ? 1 : 0;

    static (IReadOnlyList<EquipItem> Gear, IReadOnlyList<EquipItem> Outfit) Lists(params EquipItem[] gear) => (gear, new List<EquipItem>());

    [Test] public void APutOnReplacesTheItemOfItsSlotAndLayer() {
        var (g, o) = Lists(It(11, 1, EquipSlot.CL), It(12, 2, EquipSlot.SH));
        Assert.That(WornEquips.PutOn(ref g, ref o, new ItemPutOn(5, 0, It(13, 3, EquipSlot.CL)), Layer), Is.True);
        Assert.That(g.Select(e => e.Uid), Is.EquivalentTo(new long[] { 2, 3 }));
    }

    [Test] public void TheHandIsTheLayerZeroItemOfTheSlotNotItsSkin() {
        // a layer 1 skin over the right hand weapon, listed after it (as PutOn inserts it), and listed before it
        IReadOnlyList<EquipItem> after = new[] { It(15000001, 1, EquipSlot.RH), It(25000001, 2, EquipSlot.RH) };
        IReadOnlyList<EquipItem> before = new[] { It(25000001, 2, EquipSlot.RH), It(15000001, 1, EquipSlot.RH) };
        Assert.That(WornEquips.Hand(after, (int)EquipSlot.RH, Layer)?.Uid, Is.EqualTo(1));
        Assert.That(WornEquips.Hand(before, (int)EquipSlot.RH, Layer)?.Uid, Is.EqualTo(1));
        Assert.That(WornEquips.Hand(new[] { It(25000001, 2, EquipSlot.RH) }, (int)EquipSlot.RH, Layer), Is.Null);
        Assert.That(WornEquips.Hand(after, (int)EquipSlot.LH, Layer), Is.Null);
    }

    [Test] public void AnOutfitLayerItemSitsAfterTheGearSoItIsTheOneShown() {
        var (g, o) = Lists(It(11, 1, EquipSlot.CL));
        WornEquips.PutOn(ref g, ref o, new ItemPutOn(5, 2, It(14, 4, EquipSlot.CL)), Layer);
        Assert.That(g.Count, Is.EqualTo(1));
        Assert.That(o.Select(e => e.Uid), Is.EqualTo(new long[] { 4 }));
        Assert.That(WornEquips.Look(g, o).Last().Uid, Is.EqualTo(4));
        Assert.That(WornEquips.Shown(WornEquips.Look(g, o))[EquipSlot.CL].Uid, Is.EqualTo(4));
    }

    [Test] public void APutOffOfTheOutfitShowsTheGearAgain() {
        var (g, o) = Lists(It(11, 1, EquipSlot.CL));
        WornEquips.PutOn(ref g, ref o, new ItemPutOn(5, 2, It(14, 4, EquipSlot.CL)), Layer);
        Assert.That(WornEquips.PutOff(ref g, ref o, 4, Layer), Is.EqualTo(EquipSlot.CL));
        Assert.That(WornEquips.Shown(WornEquips.Look(g, o))[EquipSlot.CL].Uid, Is.EqualTo(1));
    }

    [Test] public void AnItemWithoutAPresetOrAKindAboveTwoIsNotWorn() {
        var (g, o) = Lists(It(11, 1, EquipSlot.CL));
        Assert.That(WornEquips.PutOn(ref g, ref o, new ItemPutOn(5, 0, It(0, 9, EquipSlot.SH)), Layer), Is.False);
        Assert.That(WornEquips.PutOn(ref g, ref o, new ItemPutOn(5, 3, It(12, 9, EquipSlot.SH)), Layer), Is.False);
        Assert.That(WornEquips.PutOff(ref g, ref o, 77, Layer), Is.Null);
        Assert.That(g.Count, Is.EqualTo(1));
    }

    [Test] public void OnlyTheChangedSlotsRebuild() {
        var before = WornEquips.Shown(new[] { It(11, 1, EquipSlot.CL), It(12, 2, EquipSlot.SH), It(13, 3, EquipSlot.HR) });
        var swapped = WornEquips.Shown(new[] { It(11, 1, EquipSlot.CL), It(15, 5, EquipSlot.SH), It(13, 3, EquipSlot.HR) });
        Assert.That(WornEquips.Changed(before, swapped), Is.EqualTo(new[] { EquipSlot.SH }));
        Assert.That(WornEquips.Changed(before, before), Is.Empty);
        var off = WornEquips.Shown(new[] { It(11, 1, EquipSlot.CL), It(13, 3, EquipSlot.HR) });
        Assert.That(WornEquips.Changed(before, off), Is.EqualTo(new[] { EquipSlot.SH }));
        var on = WornEquips.Shown(new[] { It(11, 1, EquipSlot.CL), It(12, 2, EquipSlot.SH), It(13, 3, EquipSlot.HR), It(16, 6, EquipSlot.CP) });
        Assert.That(WornEquips.Changed(before, on), Is.EqualTo(new[] { EquipSlot.CP }));
    }

    [Test] public void ADyeChangeRebuildsTheSlot() {
        var a = It(11, 1, EquipSlot.CL);
        var b = It(11, 1, EquipSlot.CL);
        b.Color = new EquipColor(new Rgba(1, 2, 3, 255), default, default, 0, 0);
        Assert.That(WornEquips.Changed(WornEquips.Shown(new[] { a }), WornEquips.Shown(new[] { b })), Is.EqualTo(new[] { EquipSlot.CL }));
    }

    [Test] public void SkinAndFaceDecalsDrawNoModel() {
        var shown = WornEquips.Shown(new[] { It(1, 1, EquipSlot.SK), It(2, 2, EquipSlot.FD), It(3, 3, EquipSlot.CL) });
        Assert.That(shown.Keys, Is.EqualTo(new[] { EquipSlot.CL }));
    }

    [Test] public void AReplaceAssetTakesTheBodyMeshesNamedItsPartNamePlusAClientSuffix() {
        // equipment.cpp:2511-2528 with s_meshSuffixes (545-566)
        Assert.That(WornEquips.Replaces("CL", "CL_Skin"), Is.True);
        Assert.That(WornEquips.Replaces("CL", "CL"), Is.True);
        Assert.That(WornEquips.Replaces("CL", "CL_Bra"), Is.True);
        Assert.That(WornEquips.Replaces("HR", "HR:3"), Is.True);
        Assert.That(WornEquips.Replaces("FA", "FA_Skin"), Is.True);
        Assert.That(WornEquips.Replaces("FA", "FA_EA"), Is.False);      // _EA is no client suffix: a face leaves the ears
        Assert.That(WornEquips.Replaces("FA_EA", "FA_EA"), Is.True);    // an ear asset takes them
        Assert.That(WornEquips.Replaces("FA", "FACE"), Is.False);
        Assert.That(WornEquips.Replaces("CL", "PA_Skin"), Is.False);
        Assert.That(WornEquips.Replaces("", "CL"), Is.False);
    }
    // the client's draw rule (WornEquips.Drawn): ids 122xxxxx are CL+PA overalls, 150xxxxx with uid 9 a two-hander (RH+LH),
    // 131xxxxx daggers and 134xxxxx throwing stars one OH group (itemmodel/131.xml, 134.xml), 180-183xxxxx held objects RH+LH
    static EquipSlot[] Groups(EquipItem it) =>
        it.Id / 100000 == 122 ? new[] { EquipSlot.CL, EquipSlot.PA }
        : it.Id / 100000 is 131 or 134 ? new[] { EquipSlot.OH }
        : it.Uid == 9 || it.Id / 100000 is >= 180 and <= 183 ? new[] { EquipSlot.RH, EquipSlot.LH } : new[] { it.Slot };
    static List<long> DrawnUids(long now, params EquipItem[] look) =>
        WornEquips.Drawn(look, Groups, it => !WornEquips.Expired(it, now)).Select(e => e.Uid).ToList();

    [Test] public void AnOutfitOverallHidesTheGearPantsUnderIt() {
        // gear top and pants, then the outfit overall: both gear items are under it in one of its slots (Lower)
        Assert.That(DrawnUids(0, It(11400001, 1, EquipSlot.CL), It(11500001, 2, EquipSlot.PA), It(12200001, 3, EquipSlot.CL), It(11100001, 4, EquipSlot.SH)),
            Is.EqualTo(new long[] { 3, 4 }));
    }

    [Test] public void OutfitPantsOverAGearOverallHideTheWholeOverall() {
        // the overall is under the pants in PA, so its CL group is hidden too and CL draws nothing
        Assert.That(DrawnUids(0, It(12200001, 1, EquipSlot.CL), It(11500001, 2, EquipSlot.PA)), Is.EqualTo(new long[] { 2 }));
    }

    [Test] public void AnExpiredTopItemLetsTheUsableOneUnderItShow() {
        var gear = It(11300001, 1, EquipSlot.CP);
        var outfit = new EquipItem { Id = 11300000, Uid = 2, Slot = EquipSlot.CP, ExpiryTime = 500 };
        Assert.That(DrawnUids(1000, gear, outfit), Is.EqualTo(new long[] { 1 }));
        Assert.That(DrawnUids(400, gear, outfit), Is.EqualTo(new long[] { 2 }));
        Assert.That(DrawnUids(0, gear, outfit), Is.EqualTo(new long[] { 2 }), "no server time: nothing expires");
        gear.ExpiryTime = 600;
        Assert.That(DrawnUids(1000, gear, outfit), Is.Empty, "every item of the slot expired: the slot draws none");
        // an expired overall does not cover the pants under it
        var overall = new EquipItem { Id = 12200001, Uid = 3, Slot = EquipSlot.CL, ExpiryTime = 500 };
        Assert.That(DrawnUids(1000, It(11500001, 4, EquipSlot.PA), overall), Is.EqualTo(new long[] { 4 }));
    }

    [Test] public void TheLastItemOfASlotIsDrawnInTheOrderItsSlotFirstAppears() {
        Assert.That(DrawnUids(0, It(11400001, 1, EquipSlot.CL), It(11100001, 2, EquipSlot.SH), It(11400002, 3, EquipSlot.CL)),
            Is.EqualTo(new long[] { 3, 2 }));
        // a two-hander (RH+LH) put on over a shield: the shield is under it in LH
        Assert.That(DrawnUids(0, It(14000001, 5, EquipSlot.LH), It(15000001, 9, EquipSlot.RH)), Is.EqualTo(new long[] { 9 }));
    }

    [Test] public void DualWieldOhWeaponsInRhAndLhBothDraw() {
        // an OH group is the item's own hand (FUN_141420990): daggers in both hands draw, stars too
        Assert.That(DrawnUids(0, It(13100001, 10, EquipSlot.RH), It(13100002, 11, EquipSlot.LH)), Is.EqualTo(new long[] { 10, 11 }));
        Assert.That(DrawnUids(0, It(13400001, 10, EquipSlot.RH), It(13400002, 11, EquipSlot.LH)), Is.EqualTo(new long[] { 10, 11 }));
        // an LH dagger skin (listed after the gear) covers only the LH gear dagger; the RH one stays
        Assert.That(DrawnUids(0, It(13100001, 10, EquipSlot.RH), It(13100002, 11, EquipSlot.LH), It(13100003, 12, EquipSlot.LH)),
            Is.EqualTo(new long[] { 10, 12 }));
    }

    // layers as FUN_14052a170 gives them: the variant when set, else 1 for the outfit ids 11x00000 here, 0 for the gear
    static int? DataLayer(int id) => id % 100000 == 0 ? 1 : 0;
    static List<long> LayeredUids(params EquipItem[] look) =>
        WornEquips.Drawn(look, Groups, _ => true, it => WornEquips.Layer(it, DataLayer)).Select(e => e.Uid).ToList();

    [Test] public void ALaterItemOfTheSameLayerTakesOnlyTheSlotsItShares() {
        // FUN_1411ec190: gear pants put on over a gear overall take its PA slot; the overall keeps CL (its shown group) and both draw
        Assert.That(LayeredUids(It(12200001, 1, EquipSlot.CL), It(11500001, 2, EquipSlot.PA)), Is.EqualTo(new long[] { 1, 2 }));
        // outfit pants (layer 1) over the gear overall are above it in PA: the overall is Lower and draws nothing
        Assert.That(LayeredUids(It(12200001, 1, EquipSlot.CL), It(11500000, 2, EquipSlot.PA)), Is.EqualTo(new long[] { 2 }));
        // the overall put on after the pants takes PA, the pants' own slot: the pants draw nothing
        Assert.That(LayeredUids(It(11500001, 2, EquipSlot.PA), It(12200001, 1, EquipSlot.CL)), Is.EqualTo(new long[] { 1 }));
        // a shield put on beside a two-hander of the same layer takes LH; the two-hander keeps RH
        Assert.That(LayeredUids(It(15000001, 9, EquipSlot.RH), It(14000001, 5, EquipSlot.LH)), Is.EqualTo(new long[] { 9, 5 }));
        // a second outfit tab item (variant 2) is above a layer 1 one of the same slot, not beside it
        var tab = It(12200000, 3, EquipSlot.CL); tab.Variant = 2;
        Assert.That(LayeredUids(It(11500000, 2, EquipSlot.PA), tab), Is.EqualTo(new long[] { 3 }));
        // the held object (variant 5) still covers both hands
        var held = It(18100005, 20, EquipSlot.RH); held.Variant = 5;
        Assert.That(LayeredUids(It(13100001, 10, EquipSlot.RH), It(14000001, 11, EquipSlot.LH), held), Is.EqualTo(new long[] { 20 }));
    }

    [Test] public void APutOnOfKindTwoWearsTheItemOnLayerTwo() {
        IReadOnlyList<EquipItem> gear = new List<EquipItem>(), tab = new List<EquipItem>();
        var item = It(11400000, 7, EquipSlot.CL);
        Assert.That(WornEquips.PutOn(ref gear, ref tab, new ItemPutOn(1, 2, item), _ => 1), Is.True);
        Assert.That(item.Variant, Is.EqualTo(2));
        Assert.That(WornEquips.Layer(item, _ => 1), Is.EqualTo(2));
        Assert.That(WornEquips.Layer(It(11400000, 8, EquipSlot.CL), _ => 1), Is.EqualTo(1));
        Assert.That(WornEquips.Layer(It(11400001, 9, EquipSlot.CL), _ => null), Is.EqualTo(0));
    }

    [Test] public void AHeldObjectCoversTheWornLeftHandItem() {
        // the held object (RH+LH, layer 5, listed last by WithHeld) tags the worn items of both hands Lower (FUN_1411e46b0)
        var look = WornEquips.WithHeld(new[] { It(13100001, 10, EquipSlot.RH), It(13100002, 11, EquipSlot.LH), It(11100001, 2, EquipSlot.SH) },
            It(18100005, 20, EquipSlot.RH)).ToList();
        Assert.That(WornEquips.Drawn(look, Groups, _ => true).Select(e => e.Uid), Is.EqualTo(new long[] { 20, 2 }));
    }

    [Test] public void MoveWornMovesToEmptySlotAndSwapsWithOccupiedSlotAtMatchingLayer() {
        // CEquipment::FUN_1411e4150 (equipment.cpp:1246-1279): move RH weapon to empty LH slot
        IReadOnlyList<EquipItem> gear = new List<EquipItem> { It(13100001, 10, EquipSlot.RH), It(11400000, 20, EquipSlot.LH) };
        IReadOnlyList<EquipItem> outfit = new List<EquipItem>();
        Assert.That(WornEquips.MoveWorn(ref gear, ref outfit, new ItemPutOnOrOff.MoveWorn(1, 10, (byte)EquipSlot.LH, 0), DataLayer), Is.True);
        Assert.That(gear.Single(e => e.Uid == 10).Slot, Is.EqualTo(EquipSlot.LH), "moved to empty LH on layer 0 without disturbing layer 1 skin");
        Assert.That(gear.Single(e => e.Uid == 20).Slot, Is.EqualTo(EquipSlot.LH), "layer 1 skin stays in LH");
        Assert.That(gear.Select(e => e.Uid), Is.EqualTo(new long[] { 10, 20 }), "layer 0 stays before layer 1");

        // swap two weapons in RH and LH on layer 0
        var rh = It(13100002, 11, EquipSlot.RH);
        gear = new List<EquipItem> { gear.Single(e => e.Uid == 10), rh, gear.Single(e => e.Uid == 20) };
        Assert.That(WornEquips.MoveWorn(ref gear, ref outfit, new ItemPutOnOrOff.MoveWorn(1, 10, (byte)EquipSlot.RH, 0), DataLayer), Is.True);
        Assert.That(gear.Single(e => e.Uid == 10).Slot, Is.EqualTo(EquipSlot.RH));
        Assert.That(gear.Single(e => e.Uid == 11).Slot, Is.EqualTo(EquipSlot.LH));
        Assert.That(gear.Select(e => e.Uid), Is.EqualTo(new long[] { 10, 11, 20 }), "item then other re-inserted in layer 0 before layer 1");

        // swap in outfit2 tab (type 2 -> layer 2)
        var tabRh = It(13100000, 30, EquipSlot.RH); tabRh.Variant = 2;
        var tabLh = It(13100000, 31, EquipSlot.LH); tabLh.Variant = 2;
        outfit = new List<EquipItem> { tabRh, tabLh };
        Assert.That(WornEquips.MoveWorn(ref gear, ref outfit, new ItemPutOnOrOff.MoveWorn(1, 30, (byte)EquipSlot.LH, 2), DataLayer), Is.True);
        Assert.That(outfit.Single(e => e.Uid == 30).Slot, Is.EqualTo(EquipSlot.LH));
        Assert.That(outfit.Single(e => e.Uid == 31).Slot, Is.EqualTo(EquipSlot.RH));

        // out-of-range slot (>= 20) or invalid type (> 2 -> FUN_140222f60 returns 6) leaves lists unchanged
        Assert.That(WornEquips.MoveWorn(ref gear, ref outfit, new ItemPutOnOrOff.MoveWorn(1, 10, 20, 0), DataLayer), Is.False);
        Assert.That(WornEquips.MoveWorn(ref gear, ref outfit, new ItemPutOnOrOff.MoveWorn(1, 10, (byte)EquipSlot.LH, 3), DataLayer), Is.False);
        Assert.That(gear.Single(e => e.Uid == 10).Slot, Is.EqualTo(EquipSlot.RH));
    }

    [Test] public void MoveWornRejectsOutOfRangeLookupLayer() {
        // CEquipmentSlot::m_items has 6 entries (0..5, equipment.cpp:390): kind 0 with an out-of-range Variant must return false
        var hi = It(13100001, 40, EquipSlot.RH); hi.Variant = 6;
        var neg = It(13100002, 41, EquipSlot.RH); neg.Variant = -2;
        IReadOnlyList<EquipItem> gear = new List<EquipItem> { hi, neg };
        IReadOnlyList<EquipItem> outfit = new List<EquipItem>();
        Assert.That(WornEquips.MoveWorn(ref gear, ref outfit, new ItemPutOnOrOff.MoveWorn(1, 40, (byte)EquipSlot.LH, 0), DataLayer), Is.False);
        Assert.That(WornEquips.MoveWorn(ref gear, ref outfit, new ItemPutOnOrOff.MoveWorn(1, 41, (byte)EquipSlot.LH, 0), DataLayer), Is.False);
        Assert.That(gear.Single(e => e.Uid == 40).Slot, Is.EqualTo(EquipSlot.RH));
        Assert.That(gear.Single(e => e.Uid == 41).Slot, Is.EqualTo(EquipSlot.RH));
    }
}
