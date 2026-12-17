using Ms2.Formats.Model;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// WorldService::FindNearestNpcById (@0x141bd49d0, worldservice_1.cpp:7403-7431) and WorldService::Update
/// (worldservice_1.cpp:9677-9696): nearest-NPC 3D distance measures from the mount's position while riding
/// (PCBase::GetRidee -> GetPosition) rather than the unmounted player position.
/// </summary>
public class QuestNavigationMountDistanceTests
{
    [Test]
    public void NearestNpcMeasuresFromMountWhenRidingAndAllocatesZeroBytes()
    {
        var npcs = new List<(int NpcId, Vec3 Position, bool Dead)>
        {
            (11000001, new Vec3(0, 0, 0), false),         // closer to unmounted player (0,0,0)
            (11000001, new Vec3(1000, 0, 0), false),      // closer to mount (900,0,0)
            (11000001, new Vec3(910, 0, 0), true),        // dead -> skipped
        };
        var ids = new HashSet<int> { 11000001 };
        var playerPos = new Vec3(100, 0, 0);
        var mountPos = new Vec3(900, 0, 0);

        // On foot: selects NPC at (0,0,0), dist 100
        var onFoot = QuestNavigationFinders.NearestNpc(npcs, ids, playerPos, mountPos: null);
        Assert.That(onFoot, Is.Not.Null);
        Assert.That(onFoot.Value.X, Is.EqualTo(0));
        Assert.That(onFoot.Value.Dist, Is.EqualTo(100f).Within(0.01f));

        // Riding: measures from mount (900,0,0), selects live NPC at (1000,0,0), dist 100 (skipping dead NPC at 910)
        var riding = QuestNavigationFinders.NearestNpc(npcs, ids, playerPos, mountPos);
        Assert.That(riding, Is.Not.Null);
        Assert.That(riding.Value.X, Is.EqualTo(1000));
        Assert.That(riding.Value.Dist, Is.EqualTo(100f).Within(0.01f));

        // 0 B allocation guard after warm-up (warm up tiered JIT + method dispatch)
        for (int i = 0; i < 10; i++)
            QuestNavigationFinders.NearestNpc(npcs, ids, playerPos, mountPos);
        _ = GC.GetAllocatedBytesForCurrentThread();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
            QuestNavigationFinders.NearestNpc(npcs, ids, playerPos, mountPos);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(allocated, Is.EqualTo(0L), $"Expected 0 B allocated across 100 calls, got {allocated} B");
    }
}
