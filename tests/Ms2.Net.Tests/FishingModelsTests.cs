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
    static long LeastAlloc(Action body)
    {
        body();
        long best = long.MaxValue;
        for (int t = 0; t < 5; t++)
        {
            long b0 = GC.GetAllocatedBytesForCurrentThread();
            body();
            long delta = GC.GetAllocatedBytesForCurrentThread() - b0;
            if (delta < best) best = delta;
        }
        return best;
    }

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
        long alloc = LeastAlloc(() =>
        {
            for (int i = 0; i < 64; i++)
                changed |= m.SyncRod(32000001);
        });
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

    [Test]
    public void ChairAndChairEffectSpawnRotateHideSwapAndRespectLayer()
    {
        object currentLayer = new();
        int nextChair = 10, nextFx = 100;
        var spawnedChairs = new System.Collections.Generic.List<string>();
        var freedChairs = new System.Collections.Generic.List<int>();
        var spawnedFx = new System.Collections.Generic.List<string>();
        var stoppedFx = new System.Collections.Generic.List<int>();
        float lastYaw = float.NaN;
        int visCalls = 0;
        bool lastVis = true;
        bool hidden = false;

        var m = new FishingModels
        {
            Lookup = Table,
            Layer = () => currentLayer,
            OwnerHidden = () => hidden,
            SpawnChair = path => { spawnedChairs.Add(path); return nextChair++; },
            RotateChair = (_, yaw) => lastYaw = yaw,
            SetChairVisible = (_, vis) => { visCalls++; lastVis = vis; },
            FreeChair = h => freedChairs.Add(h),
            SpawnChairEffect = fx => { spawnedFx.Add(fx); return nextFx++; },
            StopChairEffect = h => stoppedFx.Add(h),
        };

        // Enter with chair nif only (no chair effect)
        Assert.That(m.Enter(32000001), Is.True);
        Assert.That((m.Chair, m.ChairEffect), Is.EqualTo((10, 0)));
        Assert.That(spawnedChairs, Is.EqualTo(new[] { "Data/Resource/Model/Item/3/20/32000001_fishingChair001.nif" }));
        Assert.That(spawnedFx, Is.Empty);

        // Rotate chair when facing guide
        m.SetYaw(135f);
        Assert.That(lastYaw, Is.EqualTo(135f));

        // Hide / show chair only fires when changed, 0 B steady-state
        m.SyncHidden(false);
        Assert.That(visCalls, Is.EqualTo(0));
        long alloc = LeastAlloc(() =>
        {
            for (int i = 0; i < 64; i++) m.SyncHidden(false);
        });
        Assert.That(alloc, Is.EqualTo(0));
        m.SyncHidden(true);
        Assert.That((visCalls, lastVis), Is.EqualTo((1, false)));
        m.SyncHidden(false);
        Assert.That((visCalls, lastVis), Is.EqualTo((2, true)));

        // Swapping to rod with chairEffect tears down old chair and spawns new chair + effect
        Assert.That(m.Enter(32000002), Is.True);
        Assert.That(freedChairs, Is.EqualTo(new[] { 10 }));
        Assert.That((m.Chair, m.ChairEffect), Is.EqualTo((11, 100)));
        Assert.That(spawnedFx, Is.EqualTo(new[] { "ETC/Fishing/Eff_chair.xml" }));

        // Exit frees both chair and chair effect
        m.Exit();
        Assert.That((m.Chair, m.ChairEffect), Is.EqualTo((0, 0)));
        Assert.That(freedChairs, Is.EqualTo(new[] { 10, 11 }));
        Assert.That(stoppedFx, Is.EqualTo(new[] { 100 }));

        // Drop in a replaced field layer does NOT free handles belonging to the dead layer
        Assert.That(m.Enter(32000002), Is.True);
        Assert.That((m.Chair, m.ChairEffect), Is.EqualTo((12, 101)));
        currentLayer = new();
        m.Drop();
        Assert.That((m.Chair, m.ChairEffect), Is.EqualTo((0, 0)));
        Assert.That(freedChairs, Is.EqualTo(new[] { 10, 11 }));
        Assert.That(stoppedFx, Is.EqualTo(new[] { 100 }));
    }
}
