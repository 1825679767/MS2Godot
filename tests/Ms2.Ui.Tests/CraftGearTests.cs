using Ms2.Formats.World;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The craft's gear (Unk_PCCubeCraft::FUN_1410ad780, cubecraft_2.cpp:826-865): the safety cap on any craft, the two
/// light sticks only in cube mode 1, each piece ending the list when its item cannot be made.</summary>
public class CraftGearTests
{
    static readonly CraftGear.Ids Ids = new(11300053, 13100014, 13100046);
    static readonly Func<int, bool> All = _ => true;

    static string Worn(IReadOnlyList<EquipItem> gear) => string.Join(" ", gear.Select(g => $"{g.Slot}:{g.Id}"));

    [Test]
    public void TheCapOutsideModeOneAndTheCapWithBothSticksInModeOne()
    {
        Assert.That(Worn(CraftGear.Items(true, false, Ids, All)), Is.EqualTo("CP:11300053"));
        Assert.That(Worn(CraftGear.Items(true, true, Ids, All)), Is.EqualTo("CP:11300053 LH:13100014 RH:13100046"));
        Assert.That(CraftGear.Items(true, true, Ids, All).All(g => g.Amount == 1 && g.Uid == 0), Is.True);
    }

    // the pieces are worn on layer 5 (SetVariant(5), cubecraft_2.cpp:839-863): a light stick in the left hand covers a two-hander
    // of layer 0 (RH+LH) as the held item does; on the gear's own layer it would only share the left hand slot with it
    [Test]
    public void EveryPieceIsWornOnLayerFiveAndACraftStickCoversATwoHandedWeapon()
    {
        var gear = CraftGear.Items(true, true, Ids, id => id != 13100046);
        Assert.That(CraftGear.Items(true, true, Ids, All).Select(g => g.Variant), Is.All.EqualTo(5));
        const int TwoHander = 15000001;
        var weapon = new EquipItem { Id = TwoHander, Uid = 9, Slot = EquipSlot.RH };
        var drawn = WornEquips.Drawn(CraftGear.With(new[] { weapon }, gear).ToList(),
            it => it.Id == TwoHander ? new[] { EquipSlot.RH, EquipSlot.LH } : new[] { it.Slot },
            _ => true, it => WornEquips.Layer(it, _ => 0));
        Assert.That(drawn.Select(e => e.Id), Is.EqualTo(new[] { 11300053, 13100014 }));
    }

    [Test]
    public void NoGearWithoutACraft() =>
        Assert.That(CraftGear.Items(false, true, Ids, All), Is.Empty);

    [Test]
    public void APieceThatCannotBeMadeEndsTheList()
    {
        Assert.That(CraftGear.Items(true, true, Ids, id => id != 11300053), Is.Empty);
        Assert.That(Worn(CraftGear.Items(true, true, Ids, id => id != 13100014)), Is.EqualTo("CP:11300053"));
        Assert.That(Worn(CraftGear.Items(true, true, Ids, id => id != 13100046)), Is.EqualTo("CP:11300053 LH:13100014"));
        Assert.That(CraftGear.Items(true, true, default, All), Is.Empty);
    }

    [Test]
    public void TheIdsComeFromTheConstants()
    {
        var c = new ClientConstants(new Dictionary<string, string>
        {
            ["CubeCraftSafetyCapID"] = "11300053", ["CubeCraftLightStickLeftID"] = "13100014", ["CubeCraftLightStickRightID"] = "13100046",
        });
        Assert.That(CraftGear.Ids.From(c), Is.EqualTo(Ids));
        Assert.That(CraftGear.Ids.From(new ClientConstants(new Dictionary<string, string>())), Is.EqualTo(default(CraftGear.Ids)));
    }

    [Test]
    public void TheGearGoesAfterTheLookSoItsSlotsWin()
    {
        var look = new[] { new EquipItem { Id = 11300001, Slot = EquipSlot.CP } };
        var gear = CraftGear.Items(true, false, Ids, All);
        Assert.That(WornEquips.Shown(CraftGear.With(look, gear))[EquipSlot.CP].Id, Is.EqualTo(11300053));
        Assert.That(CraftGear.With(look, CraftGear.Items(false, false, Ids, All)), Is.SameAs(look));
    }

    // the own pc's order on a field change in a mode-1 craft: the craft sync dressed the old body, the body is dropped, the
    // next AddUser makes a new pc (NewPc, then Set with the same mode 1 craft, which waits for the model) while no body is
    // bound, the model attaches (the craft is made, still no body bound), and the sync after the new body binds must dress
    // it again, as FUN_1410ad780 runs for the new pc's craft
    [Test]
    public void AFieldChangeInAModeOneCraftDressesTheNewBody()
    {
        var cube = new CubeCraftState();
        var dressed = new CraftGear.Dressed();
        cube.Set(1, 1, new CubeItemInfo { ItemId = 50200286 }, dead: false);
        cube.ModelAttached();
        Assert.That(dressed.Set(CraftGear.Of(cube, Ids, All)), Is.True);
        Assert.That(Worn(dressed.Gear), Is.EqualTo("CP:11300053 LH:13100014 RH:13100046"));
        Assert.That(dressed.Set(CraftGear.Of(cube, Ids, All)), Is.False, "the same craft does not redress");

        dressed.BodyDropped();
        Assert.That(dressed.Gear, Is.Empty);
        cube.NewPc();
        cube.Set(1, 1, new CubeItemInfo { ItemId = 50200286 }, dead: false);
        Assert.That(CraftGear.Of(cube, Ids, All), Is.Empty, "the craft waits for the new model");
        cube.ModelAttached();
        Assert.That(dressed.Set(CraftGear.Of(cube, Ids, All)), Is.True, "the new body is dressed with the gear");
        Assert.That(Worn(dressed.Gear), Is.EqualTo("CP:11300053 LH:13100014 RH:13100046"));
    }

    [Test]
    public void AChangeOfPiecesRedressesEvenAtTheSameCount()
    {
        var dressed = new CraftGear.Dressed();
        Assert.That(dressed.Set(CraftGear.Items(true, false, Ids, All)), Is.True);
        Assert.That(dressed.Set(CraftGear.Items(true, false, Ids with { Cap = 11300054 }, All)), Is.True);
        Assert.That(dressed.Set(CraftGear.Items(false, false, Ids, All)), Is.True);
        Assert.That(dressed.Set(CraftGear.Items(false, true, Ids, All)), Is.False);
    }
}
