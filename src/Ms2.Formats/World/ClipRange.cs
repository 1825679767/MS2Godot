namespace Ms2.Formats.World;

/// <summary>
/// How far from the camera an EffectMesh entity with a ClippingDistance (<see cref="FieldEntity.ClippingDistance"/>) is shown:
/// WorldService::UpdateEntityVisibility (@0x141bd6240, worldservice_1.cpp:7660-7704) and FUN_141bd6690 (:7743-7756), each tick.
/// The entity shows while its Position is nearer to the camera's position than the smaller of its own distance and the
/// general limit. The general limit is 3000, or 8000 while the camera's fov is over 65 or the player glides.
/// <para>A hidden one has IsVisible off and IsStatic on: its scene graph gets no updates, so its controllers and particle
/// systems do not run. The rule touches no sound.</para>
/// </summary>
public static class ClipRange
{
    public const float Near = 3000f, Far = 8000f, WideFov = 65f;
    /// <summary>StateGlide's id (stateglide.cpp:401-404).</summary>
    public const int GlideState = 0x1e;

    /// <summary>The general limit (m_0b4) for the camera's fov in degrees and the own player's state id.</summary>
    public static float Limit(float fov, int stateId) => fov > WideFov || stateId == GlideState ? Far : Near;

    /// <summary>Whether an entity with this ClippingDistance, <paramref name="distanceSquared"/> from the camera, is shown.</summary>
    public static bool Shown(float own, float limit, float distanceSquared)
    {
        float max = Math.Min(own, limit);
        return max > 0f && max * max > distanceSquared;
    }
}
