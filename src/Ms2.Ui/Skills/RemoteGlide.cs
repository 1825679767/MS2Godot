using System.Numerics;
using Ms2.Net.Replay;

namespace Ms2.Ui.Skills;

/// <summary>
/// Another PC's StateGlide row and move (<see cref="IRemoteGlide"/>) on <see cref="GlideMotion"/>, the move the own glide
/// runs: the glide rows (<paramref name="findGlide"/> of glide id, skill and level, <see cref="GlideDataTable.Find(int, int, int)"/>),
/// the skill level rows
/// (<paramref name="hasSkillLevel"/>, GetSkillLevelData), the field's bounds top (<paramref name="boundsMaxZ"/>, the
/// height limit's FUN_1417ca000) and the PC's PC::FUN_141662930(0x73) (<paramref name="verticalBonus"/>, pc.cpp:2179-2184:
/// 0 unless special ability 0x73 is a rate, FUN_14081dcd0, else its CEquipment::GetAbilityRate), which GetVerticalVelocity
/// (@0x1417c9ad0, stateglide.cpp:326-335) reads each frame; null reads 0.
/// StateGlide::vfunc_3's no-land test for class 0x6200044 (stateglide.cpp:158-185) is AvatarPC's (avatarpc.h:91), the UI
/// preview copy; another PC is always a PC (class 0x06200003, OnAddUser's new PC, scenestategame.cpp:11133), so it lands.
/// </summary>
public sealed class RemoteGlide(System.Func<int, int, int, GlideData> findGlide, System.Func<int, int, bool> hasSkillLevel,
    System.Func<float> boundsMaxZ, System.Func<float> verticalBonus = null) : IRemoteGlide
{
    readonly GlideMotion motion = new();

    /// <summary>The move (tests).</summary>
    public GlideMotion Motion => motion;

    public bool Load(int skill, int level, int glideId)
    {
        motion.Row = null;
        // StateMoveSkill::vfunc_38 (statemanager.cpp:770-779), then GetGlideData(m_n20) (stateglide.cpp:290-301)
        if (!hasSkillLevel(skill, level)) return false;
        motion.Row = findGlide(glideId, skill, level);
        return motion.Row != null;
    }

    public int RowId => motion.Row?.Id ?? 0;
    public string EffectIdle => motion.Row?.EffectIdle ?? "";
    public string EffectRun => motion.Row?.EffectRun ?? "";
    public string AniIdle => motion.Row?.AniIdle ?? "";
    public string AniRun => motion.Row?.AniRun ?? "";
    public int NameTagOffset => motion.Row?.NameTagOffset ?? 0;
    public int HpBarOffset => motion.Row?.HpBarOffset ?? 0;
    public bool OnGroundDisable => motion.Row?.OnGroundDisable ?? false;
    public float HorizontalVelocity => motion.Row?.HorizontalVelocity ?? 0f;

    public void Start(int standCell, bool fromGlide, float z)
    {
        // FUN_1408a15b0(FUN_1408a0400(m_unk_af4)): the cell's height, as the own glide's GlideStartZ. vfunc_4 has no test for
        // the unset cell 0x7fffffff (pcbase.cpp:789): its height byte is -1, so the limit counts from -150
        float startZ = CubeCell.Unpack(standCell).Z * CubeCell.Size;
        motion.Start(motion.Row, startZ, fromGlide, z, boundsMaxZ());
    }

    public Vector3 Step(float dt, Vector3 dir, float z, out Vector3 velocity)
    {
        if (motion.Row == null) { velocity = Vector3.Zero; return Vector3.Zero; }
        motion.VerticalBonus = verticalBonus?.Invoke() ?? 0f;
        return motion.Step(dt, dir, z, boundsMaxZ(), out velocity, out _);
    }

    public void Clear() => motion.Row = null;
}
