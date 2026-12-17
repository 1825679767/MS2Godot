using System;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>StateFishing::FUN_140ddb620 (@0x140ddb620) and StateFishing::EquipRod (@0x140ddb740, statefishingdata.cpp:443-492):
/// held rod item on layer 5 (Variant 5), fishing gem override in slot 8, missing row refusal, SyncRod re-equip and zero
/// allocation when unchanged, and Exit / Drop cleanup.</summary>
public class FishingModelsTests
{
    static FishingModelRow? Table(int id) => id switch
    {
        32000001 => new FishingModelRow(32000001, EquipSlot.RH, "Data/Resource/Model/Item/3/20/32000001_fishingChair001.nif", ""),
        32000002 => new FishingModelRow(19000002, EquipSlot.RH, "Data/Resource/Model/Item/3/20/32000002_fishingChair002.nif", "ETC/Fishing/Eff_chair.xml"),
        _ => null,
    };

    [Test]
    public void EnterEquipsRodAsVariant5AndExitRemovesIt()
    {
        int changes = 0;
        var m = new FishingModels { Lookup = Table, HeldChanged = () => changes++ };
        Assert.That(m.Enter(32000001), Is.True);
        Assert.That((m.Active, m.ActiveRodId, changes), Is.EqualTo((true, 32000001, 1)));
        Assert.That(m.Held, Is.Not.Null);
        Assert.That((m.Held.Id, m.Held.Slot, m.Held.Variant), Is.EqualTo((32000001, EquipSlot.RH, (byte)5)));

        m.Exit();
        Assert.That((m.Active, m.ActiveRodId, m.Held, changes), Is.EqualTo((false, 0, (EquipItem)null, 2)));
        // Repeated Exit is a no-op
        m.Exit();
        Assert.That(changes, Is.EqualTo(2));
    }

    [Test]
    public void MissingRodRowRefusesAndClearsState()
    {
        int changes = 0;
        var m = new FishingModels { Lookup = Table, HeldChanged = () => changes++ };
        Assert.That(m.Enter(32000001), Is.True);
        Assert.That(m.Enter(99999999), Is.False, "unknown rod clears state so caller leaves to StateIdle");
        Assert.That((m.Active, m.ActiveRodId, m.Held, changes), Is.EqualTo((false, 0, (EquipItem)null, 2)));
    }

    [Test]
    public void FishingGemOverridesStateRodAndSyncRodReEquipsWithZeroSteadyStateAlloc()
    {
        int gemId = 0;
        int changes = 0;
        var m = new FishingModels { Lookup = Table, FishingGemId = () => gemId, HeldChanged = () => changes++ };
        Assert.That(m.Enter(32000001), Is.True);
        Assert.That(m.Held.Id, Is.EqualTo(32000001));

        // Steady-state SyncRod when gem unchanged: false, 0 B allocated
        Assert.That(m.SyncRod(32000001), Is.False);
        bool changed = false;
        long b0 = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
            changed |= m.SyncRod(32000001);
        long alloc = GC.GetAllocatedBytesForCurrentThread() - b0;
        Assert.That(changed, Is.False);
        Assert.That(alloc, Is.EqualTo(0));
        Assert.That(changes, Is.EqualTo(1));

        // Equipping a fishing gem switches the held rod on next SyncRod
        gemId = 32000002;
        Assert.That(m.SyncRod(32000001), Is.True);
        Assert.That((m.ActiveRodId, m.Held.Id, changes), Is.EqualTo((32000002, 19000002, 2)));

        // Drop clears without firing HeldChanged
        m.Drop();
        Assert.That((m.Active, m.ActiveRodId, m.Held, changes), Is.EqualTo((false, 0, (EquipItem)null, 2)));
    }
}
