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
    /// <summary>How far past its border a shown entity is hidden, our own: the client tests a near entity once in 60 ticks
    /// (:7756), so one at the border changes at most about once a second there; tested every frame, it would come and go with
    /// each small move of the camera. Nothing is hidden sooner than in the client.</summary>
    public const float Margin = 100f;
    /// <summary>StateGlide's id (stateglide.cpp:401-404).</summary>
    public const int GlideState = 0x1e;

    /// <summary>The general limit (m_0b4) for the camera's fov in degrees and the own player's state id.</summary>
    public static float Limit(float fov, int stateId) => fov > WideFov || stateId == GlideState ? Far : Near;

    /// <summary>Whether an entity with this ClippingDistance, <paramref name="distanceSquared"/> from the camera, is shown;
    /// <paramref name="shown"/>: it is now, and stays so up to <see cref="Margin"/> past its border.</summary>
    public static bool Shown(float own, float limit, float distanceSquared, bool shown = false)
    {
        float max = Math.Min(own, limit);
        if (max <= 0f) return false;
        if (shown) max += Margin;
        return max * max > distanceSquared;
    }
}
