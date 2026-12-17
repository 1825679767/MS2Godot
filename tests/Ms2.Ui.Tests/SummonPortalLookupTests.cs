using System.Numerics;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Guide;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// WorldService::FUN_141bc2800 (@0x141bc2800, worldservice_1.cpp:4003) and CQuestManager::OnQuest mode 0x12
/// (questmanager_2.cpp:1125-1141): runtime-spawned portals registered via FieldPortal (0x48) mode 0 are found by
/// <see cref="LivePortals.ResolvePose"/> and trigger GuideQuests' summon-portal trigger (0x1a), track mode-3 moves,
/// and stop matching after mode-1 removal.
/// </summary>
public class SummonPortalLookupTests
{
    static FieldPortalMessage SpawnPortal(int id, byte type, Vector3 pos, Vector3 rot) => new()
    {
        Mode = 0,
        Id = id,
        Type = type,
        Visible = true,
        Enabled = true,
        Position = pos,
        Rotation = rot,
        Dimension = new Vector3(200, 200, 250),
    };

    [Test]
    public void RuntimeSpawnedPortalIsFoundMovedAndRemovedInLivePortals()
    {
        var portals = new LivePortals(2000001, null, null, null);
        portals.Attach(Array.Empty<FieldEntity>());   // no xblock entities at all

        // Not present before server spawns it
        Assert.That(LivePortals.ResolvePose(portals, 77), Is.Null);

        // Server spawns a runtime portal (type 4, Portal_Type_A)
        portals.Apply(SpawnPortal(77, 4, new Vector3(300, -450, 150), new Vector3(0, 0, 90)));
        var pose = LivePortals.ResolvePose(portals, 77);
        Assert.That(pose, Is.Not.Null);
        Assert.That(pose.Value.Position, Is.EqualTo(new Vec3(300, -450, 150)));
        Assert.That(pose.Value.Rotation, Is.EqualTo(new Vec3(0, 0, 90)));

        // GuideQuests.OnQuest mode 0x12 fires trigger 0x1a when TargetPortalExists asks ResolvePose
        var guide = new GuideManager(new GuideWorld());
        guide.Load(new GuideTable());
        GuideQuests.OnQuest(guide, new QuestMessage.SummonPortal(2000001, 77, 1000), null, false,
            id => LivePortals.ResolvePose(portals, id) != null);
        Assert.That(guide.CheckTrigger(GuideTrigger.QuestSummonPortal, 0, null), Is.True,
            "runtime-spawned portal must trigger GuideTrigger.QuestSummonPortal (0x1a)");

        // Mode 3 move updates the pose returned by ResolvePose
        portals.Apply(new FieldPortalMessage
        {
            Mode = 3,
            Id = 77,
            Position = new Vector3(600, -150, 300),
            Rotation = new Vector3(0, 0, 180),
        });
        var moved = LivePortals.ResolvePose(portals, 77);
        Assert.That(moved, Is.Not.Null);
        Assert.That(moved.Value.Position, Is.EqualTo(new Vec3(600, -150, 300)));
        Assert.That(moved.Value.Rotation, Is.EqualTo(new Vec3(0, 0, 180)));

        // Mode 1 remove clears the portal (RemoveFieldObject, worldservice_1.cpp:4054)
        portals.Apply(new FieldPortalMessage { Mode = 1, Id = 77 });
        Assert.That(LivePortals.ResolvePose(portals, 77), Is.Null);

        var guideAfterRemove = new GuideManager(new GuideWorld());
        guideAfterRemove.Load(new GuideTable());
        GuideQuests.OnQuest(guideAfterRemove, new QuestMessage.SummonPortal(2000001, 77, 1000), null, false,
            id => LivePortals.ResolvePose(portals, id) != null);
        Assert.That(guideAfterRemove.CheckTrigger(GuideTrigger.QuestSummonPortal, null, null), Is.False,
            "removed runtime portal must not trigger QuestSummonPortal");
    }

    [Test]
    public void AllSpawnedPortalTypesAreResolvedAndOfflineFallbackWorksWhenUnattached()
    {
        var portals = new LivePortals(2000001, null, null, null);
        portals.Attach(Array.Empty<FieldEntity>());

        byte[] spawnedTypes = { 3, 4, 5, 6, 7, 10, 0xb, 0x10 };
        for (int i = 0; i < spawnedTypes.Length; i++)
        {
            int id = 500 + i;
            portals.Apply(SpawnPortal(id, spawnedTypes[i], new Vector3(10 * i, 20 * i, 30 * i), new Vector3(0, 0, 45)));
            var pose = LivePortals.ResolvePose(portals, id);
            Assert.That(pose, Is.Not.Null, $"spawned portal type 0x{spawnedTypes[i]:x} must resolve");
            Assert.That(pose.Value.Position, Is.EqualTo(new Vec3(10 * i, 20 * i, 30 * i)));
        }

        // Unattached or null LivePortals uses xblock fallback
        var fallbackPose = (new Vec3(1, 2, 3), new Vec3(0, 0, 15));
        Assert.That(LivePortals.ResolvePose(null, 99, id => id == 99 ? fallbackPose : null), Is.EqualTo(fallbackPose));
    }
}
