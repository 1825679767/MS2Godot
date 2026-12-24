using System.Numerics;

namespace Ms2.Net.Replay;

/// <summary>
/// StateGlide's row and move (stateglide.cpp) for another PC's <see cref="RemotePcStates"/>: the skill and glide tables and
/// the glide clock live outside this assembly (Ms2.Ui's GlideMotion), so the state reaches them through this. One per PC
/// (the state's m_spRow, m_fTime, m_fStartZ and the height flags).
/// </summary>
public interface IRemoteGlide
{
    /// <summary>StateGlide::vfunc_38 (@0x1417c9790, stateglide.cpp:290-301): StateMoveSkill::vfunc_38's skill level row
    /// (statemanager.cpp:770-779, SkillDataTableCli::GetSkillLevelData(skill, level)) and then the glide row
    /// (GetGlideData(glideId)) kept as m_spRow; false when either is missing (no row kept).</summary>
    bool Load(int skill, int level, int glideId);
    /// <summary>m_spRow->m_nId, 0 without a row (StateGlide::FUN_1417c9740).</summary>
    int RowId { get; }
    /// <summary>The row's effectIdle / effectRun / aniIdle / aniRun / nameTagOffset / onGroundDisable.</summary>
    string EffectIdle { get; }
    string EffectRun { get; }
    string AniIdle { get; }
    string AniRun { get; }
    int NameTagOffset { get; }
    /// <summary>How far the glide moves the HP bar: the KMS row's nameTagOffset, the GMS2 skill's own offsetHPBar.</summary>
    int HpBarOffset { get; }
    bool OnGroundDisable { get; }
    /// <summary>The row's horizontalVelocity (m/s), FUN_141671960's speed in UpdateGlide.</summary>
    float HorizontalVelocity { get; }
    /// <summary>The enter's reset (stateglide.cpp:117-129): m_fTime 0, m_fStartZ from the cell of the entity stood on last
    /// (<paramref name="standCell"/>, PCBase m_unk_af4), the flags cleared, and from a glide the height test at
    /// <paramref name="z"/>.</summary>
    void Start(int standCell, bool fromGlide, float z);
    /// <summary>UpdateGlide (@0x1417c9880, stateglide.cpp:304-311): the clock and the frame's move (field units) for the flat
    /// move direction <paramref name="dir"/> at height <paramref name="z"/>; <paramref name="velocity"/> is the horizontal
    /// velocity SetKVelocity takes (m/s).</summary>
    Vector3 Step(float dt, Vector3 dir, float z, out Vector3 velocity);
    /// <summary>vfunc_5's m_spRow.AssignRaw(0) (stateglide.cpp:203).</summary>
    void Clear();
}
