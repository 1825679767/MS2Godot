namespace Ms2.Net.Replay;

/// <summary>
/// An actor's alpha fade, GameObject::vfunc_40(from, to, 0, 0.5) (gameobject.cpp:876-881): FUN_140ae1e80
/// (breakableobject.cpp:98-107) builds the keys (0, from) and (0.5, to) and StartAlphaAnimation (alphaanimation.cpp:249-293)
/// runs them as linear float keys on the game clock from now; CAlphaAnimation::vfunc_2 (:296-309) ends it on the first update
/// past the last key, the controller holding the last value.
/// </summary>
public readonly record struct AlphaFade(double Start, float From, float To)
{
    /// <summary>The last key's time: the npc fades' half second (CNpc::vfunc_12, OnFieldRemoveNpc).</summary>
    public const float Seconds = 0.5f;

    /// <summary>The length the fades run: <see cref="Seconds"/>, times MS2_FADE_SCALE when that is set to a positive number
    /// (a debug override, read once, that slows the fades so a shot catches one midway; the removed object's stay,
    /// <see cref="NpcSpawnFade.RemovedStay"/>, is not scaled, so a removal still ends at 0.5 s).</summary>
    public static readonly double Length = Seconds * DebugScale();

    static double DebugScale() =>
        double.TryParse(System.Environment.GetEnvironmentVariable("MS2_FADE_SCALE"), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out double k) && k > 0 && double.IsFinite(k) ? k : 1.0;

    /// <summary>vfunc_40(0, 1, 0, 0.5): CNpc::vfunc_12's spawn fade (unit_14108e1e0_npcactorandvibrate.cpp:593-597).</summary>
    public static AlphaFade In(double now) => new(now, 0f, 1f);

    /// <summary>vfunc_40(1, 0, 0, 0.5): OnFieldRemoveNpc's fade (scenestategame.cpp:3594-3596).</summary>
    public static AlphaFade Out(double now) => new(now, 1f, 0f);

    /// <summary>The alpha at <paramref name="now"/>: the keys' line, held at its ends.</summary>
    public float Alpha(double now)
    {
        double t = now - Start;
        if (t <= 0) return From;
        if (t >= Length) return To;
        return From + (To - From) * (float)(t / Length);
    }

    /// <summary>CAlphaAnimation::vfunc_2: the fade is over once the clock is past its end.</summary>
    public bool Over(double now) => now > Start + Length;
}

/// <summary>
/// The npc spawn and removal fades (&lt;model spawnAlphaAnimation&gt;, Unk_NpcModel m_nSpawnAlphaAnimation, 1 without it,
/// npcdata.cpp:126 and :1522): an npc whose row has 0 neither fades in nor out.
/// - CNpc::vfunc_12 (the object's creation) fades it in when its alpha blending is 1 (<see cref="AlphaFade.In"/>);
/// - OnFieldRemoveNpc fades it out, turns its shadow casting off (FUN_1410932c0(false)) and takes it out of the field's maps at
///   once with WorldService::FUN_141bbbcf0(id, 1) (worldservice_1.cpp:3202-3244): the object is kept in the timed list m_178
///   and freed (vfunc_14) by WorldService's update on the first frame its time since the removal is past m_dUnk20, 0.5
///   (gameobject.cpp:193; one object a frame, worldservice_1.cpp:9740-9750) whether it fades or not.
/// </summary>
public static class NpcSpawnFade
{
    /// <summary>GameObject m_dUnk20: a removed object's stay before it is freed.</summary>
    public const double RemovedStay = 0.5;

    /// <summary>Whether a row's spawnAlphaAnimation fades the npc.</summary>
    public static bool Fades(int spawnAlphaAnimation) => spawnAlphaAnimation != 0;

    /// <summary>A removed object is freed once its time since the removal is past <see cref="RemovedStay"/>.</summary>
    public static bool Expired(double removedAt, double now) => now - removedAt > RemovedStay;
}
