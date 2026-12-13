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
}
