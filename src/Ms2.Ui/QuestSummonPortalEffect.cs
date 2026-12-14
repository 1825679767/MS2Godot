using Ms2.Formats.Model;

namespace Ms2.Ui;

/// <summary>
/// The quest summon portal's effect (CQuestManager::OnQuest mode 0x12, questmanager_2.cpp:1125-1141): the common resource's portal
/// effect (m_portalEffect, key <see cref="CommonKey"/>) requested once through CEffectService (FUN_1411a49c0, object 0) at the
/// target portal's position + (0, 0, 1) with its rotation (FromEulerAnglesXYZ of the portal's degrees) and scale 1. The client
/// keeps no handle, so the effect plays out as its file says; no portal of the object id, no effect.
/// </summary>
public static class QuestSummonPortalEffect
{
    /// <summary>The CommonResource key of m_portalEffect (commonresource.cpp:251, EFFECT_SUMMON_PORTAL).</summary>
    public const string CommonKey = "EFFECT_SUMMON_PORTAL";

    /// <summary>The effect's transform for a portal at <paramref name="position"/> turned by <paramref name="rotationDeg"/>.</summary>
    public static Xform Placement(Vec3 position, Vec3 rotationDeg) =>
        new(new Vec3(position.X, position.Y, position.Z + 1), DummyWorld.EulerXyz(rotationDeg.X, rotationDeg.Y, rotationDeg.Z), 1f);
}
