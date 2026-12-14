namespace Ms2.Net.Replay;

/// <summary>
/// The scale rate (vfunc_97) of an npc and of a pet: the factor of the Run_ speed and the rate StateWalkNPC compares each tick
/// (<see cref="NpcWalkRate"/>). Both map a current scale against a base scale the same way: 1 when they are equal; 1.5 below
/// half the base, 2 - cur/base up to it, 1 - (cur - base)/(2 base) up to twice it, 0.5 above. They differ in which scales.
/// </summary>
public static class NpcScaleRate
{
    /// <summary>
    /// PCBase::vfunc_97 (@0x141671720, pcbase.cpp:2503-2518), which CNpc does not override: the buff list's scale multiplier
    /// <paramref name="buff"/> (m_fScaleA8) against the model scale <paramref name="model"/> (m_fScaleAC).
    /// </summary>
    public static float Pc(float buff, float model) => Rate(buff, model);

    /// <summary>
    /// CPet::vfunc_97 (@0x140b0f9d0, unit_140b0f4c0_petactor.cpp:263-284): the pet's scale (m_fScaleAC, <paramref name="scaleAc"/>,
    /// the FieldAddPet scale or the row's), or the buff multiplier <paramref name="buff"/> (m_fScaleA8) when that is not nearly 1
    /// (IsNearlyEqual, within 1e-6), against its npc row's model scale <paramref name="rowScale"/> (m_spNpcData's m_model.m_fScale).
    /// So a pet whose scale is its row's runs at 1 without a scale buff, and one made smaller or larger than its row runs faster or slower.
    /// </summary>
    public static float Pet(float buff, float scaleAc, float rowScale) =>
        Rate(MathF.Abs(buff - 1f) < 1e-6f ? scaleAc : buff, rowScale);

    static float Rate(float cur, float b)
    {
        if (cur == b) return 1f;
        if (b / 2f > cur) return 1.5f;
        if (cur < b) return 2f - cur / b;
        if (b * 2f < cur) return 0.5f;
        return 1f - (cur - b) / (b * 2f);
    }
}
