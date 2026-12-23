using System.Numerics;
using Ms2.Net.Packets;

namespace Ms2.Ui.Skills;

/// <summary>
/// CSkillMagicControlGuide (class 0x06200081, cubecraft_1.cpp:1278-1460), the point a magic control skill's magics follow, made
/// only by the server's guide create of type 2 (CSceneStateGame::OnGuideObject, scenestategame.cpp:12286-12313). In the game's
/// axes (x, y ground, z up).
/// </summary>
public sealed class SkillMagicGuide
{
    /// <summary>The packet's guide id and owner (character id).</summary>
    public int GuideId;
    public long OwnerUid;
    /// <summary>The packet's magic block: the tag id (FUN_1410a67f0, m_spInfo->m_n18: the registry key and the cast id the magics
    /// look the guide up by), skill, level, source level and index, and the (tag sub, hit index) records.</summary>
    public GuideMagic Magic;
    /// <summary>m_bLocal / m_bControl: the guide of the local player, which it steers.</summary>
    public bool Local;
    /// <summary>m_kAim, the create's position: the point the range is measured from (GetOriginPosition).</summary>
    public Vector3 Origin;
    /// <summary>The guide's point (vfunc_18) and its unit forward on the ground (GetForwardDirection).</summary>
    public Vector3 Position, Forward;
    /// <summary>m_fDc8 / m_fDcc, the row's magicControl moveSpeed and maxDistance (FUN_1410a5ea0, cubecraft_1.cpp:1320-1321).</summary>
    public float Speed, MaxDistance;
    /// <summary>m_bReleased (ReleaseGuide): it no longer moves (GetMoveSpeed 0, vfunc_125 returns).</summary>
    public bool Released;
    /// <summary>The input direction the last step took (the record's move, GameObject m_pos98): x, y camera-relative.</summary>
    public Vector3 MoveInput;

    public long TagId => Magic?.TagId ?? 0;

    /// <summary>GetMoveSpeed (@0x1410a6790): 0 once released.</summary>
    public float MoveSpeed => Released ? 0f : Speed;

    /// <summary>The guide's own body (PCBase m_unk_150, the controller PCBase::vfunc_10 makes), which
    /// <see cref="Step"/> sweeps; null for none (another player's guide, or no field).</summary>
    public IGuideMover Mover;

    /// <summary>
    /// Ours: how far the stepped height may be from the origin's before the step goes back. The client compares exactly
    /// (Origin.z != the new z, stateskillmagiccontrol.cpp:96), but the origin is the create's point, which the server
    /// gives in whole units and does not settle on the ground, and the port's sweeps land within a skin (1 unit) of the
    /// client's analytic stop; so a step that lands up to one skin off the origin's height goes on, and a step onto a
    /// ledge or down a drop the controller follows (its 30 unit step offset) goes back.
    /// </summary>
    public const float HeightSlack = 1f;

    /// <summary>
    /// CSkillMagicControlGuide::vfunc_125 (@0x1410a64d0) and StateSkillMagicControl (state 0x41, stateskillmagiccontrol.cpp):
    /// nothing with maxDistance 0 or once released; else, for the local guide, vfunc_3 (@0x140ac0380, :85-100) steps the
    /// unit world direction <paramref name="worldDir"/> (CalcMoveDirectionNoYaw of the move input) times GetMoveSpeed times
    /// <paramref name="dt"/> seconds through the guide's controller (vfunc_68(kStep, t, 0, 0, 1): no gravity, a wall stops
    /// or slides it, <see cref="IGuideMover.Move"/>) and goes back to the old point (vfunc_19) when the planar distance from
    /// the origin reaches maxDistance or the height left the origin's (<see cref="HeightSlack"/>); vfunc_8 faces the move
    /// direction. <paramref name="moveInput"/> is the camera-relative input the guide's record carries. Returns whether the
    /// point moved. A guide without a <see cref="Mover"/> steps on the origin's plane (a test's guide; the client's
    /// vfunc_68 does nothing without a controller).
    /// </summary>
    public bool Step(Vector3 worldDir, Vector3 moveInput, float dt)
    {
        if (MaxDistance == 0f || Released || !Local) return false;
        MoveInput = moveInput;
        // vfunc_3 runs vfunc_68 every frame, a zero step too: the controller does not move (:1822) but a force zone's
        // push (FUN_141bc8420, pcbase.cpp:1771-1776) still carries the guide
        var flat = new Vector3(worldDir.X, worldDir.Y, 0f);   // a direction straight up or down has no way to go on the ground
        if (flat == Vector3.Zero && Mover == null) return false;
        var old = Position;
        var step = Vector3.Zero;
        if (flat != Vector3.Zero)
        {
            var dir = Vector3.Normalize(flat);
            Forward = dir;
            step = dir * (MoveSpeed * dt);
        }
        Vector3 next;
        if (Mover != null) next = Mover.Move(step, dt);
        else { next = old + step; next.Z = old.Z; }
        Position = next;
        float dx = Origin.X - next.X, dy = Origin.Y - next.Y;
        if (MathF.Sqrt(dx * dx + dy * dy) >= MaxDistance || MathF.Abs(Origin.Z - next.Z) > HeightSlack)
        {
            Position = old;
            Mover?.Place(old);
        }
        return Position != old;
    }
}

/// <summary>
/// A skill magic guide's body (PCBase::vfunc_10 @0x14166b550: GameObjectController::CreateController with m_unk_620's
/// radius 25 and height 105, then SetGroups(0x389)): moved by the guide's steps and put back by their revert. Game axes.
/// No allocation per call.
/// </summary>
public interface IGuideMover : IDisposable
{
    /// <summary>PCBase::vfunc_68 (@0x14166e100, pcbase.cpp:1760-1872) with bNoVelocity: <paramref name="step"/> plus the
    /// force zones' push over <paramref name="dt"/> seconds (FUN_141bc8420, :1771-1776), the controller's move by it, then
    /// the world box's slide; returns the feet point it ends at.</summary>
    Vector3 Move(Vector3 step, float dt);
    /// <summary>PCBase::vfunc_19 (@0x14166bb10): the body at <paramref name="feet"/> with no sweep.</summary>
    void Place(Vector3 feet);
}

/// <summary>
/// The skill magic guides of the field: WorldService's ref objects keyed by the tag id (AddRefObject / FindRefObject,
/// worldservice_1.cpp:4471-4495) and each pc's guide slot 2 (PC::SetGuide / GetSkillMagicControlGuide).
/// </summary>
public sealed class SkillMagicGuides
{
    readonly List<SkillMagicGuide> live = new();

    public int Count => live.Count;
    public SkillMagicGuide this[int index] => live[index];

    /// <summary>
    /// The create (mode 0, type 2) of guide <paramref name="guideId"/> owned by <paramref name="ownerUid"/> at
    /// <paramref name="position"/> facing <paramref name="direction"/>: FUN_1410a5ea0 takes the row's moveSpeed and maxDistance of
    /// <paramref name="skill"/> (none when the table has no row) and the position as the origin; vfunc_127 releases the owner's
    /// current guide and puts this one in its slot. A second create with the same id replaces the first (WorldService keeps
    /// one object per id). Returns the guide and, through <paramref name="released"/>, the guide it released (null for none).
    /// </summary>
    public SkillMagicGuide Create(int guideId, long ownerUid, bool local, Vector3 position, Vector3 direction, GuideMagic magic,
        SkillData skill, out SkillMagicGuide released)
    {
        for (int i = live.Count - 1; i >= 0; i--)
            if (live[i].GuideId == guideId) { live[i].Mover?.Dispose(); live.RemoveAt(i); }
        released = Current(ownerUid);
        if (released != null) released.Released = true;
        var flat = new Vector3(direction.X, direction.Y, 0f);
        var g = new SkillMagicGuide
        {
            GuideId = guideId, OwnerUid = ownerUid, Magic = magic, Local = local,
            Origin = position, Position = position,
            Forward = flat.LengthSquared() > 1e-12f ? Vector3.Normalize(flat) : Vector3.UnitY,
            Speed = skill?.MagicControlMoveSpeed ?? 0f, MaxDistance = skill?.MagicControlMaxDistance ?? 0f,
        };
        live.Add(g);
        return g;
    }

    /// <summary>The owner's guide slot 2: its newest guide not released (ReleaseGuide clears the slot).</summary>
    public SkillMagicGuide Current(long ownerUid)
    {
        for (int i = live.Count - 1; i >= 0; i--)
            if (live[i].OwnerUid == ownerUid && !live[i].Released) return live[i];
        return null;
    }

    /// <summary>The local player's guide in its slot (the one it steers), null for none.</summary>
    public SkillMagicGuide OwnCurrent()
    {
        for (int i = live.Count - 1; i >= 0; i--)
            if (live[i].Local && !live[i].Released) return live[i];
        return null;
    }

    /// <summary>FindRefObject(<paramref name="tagId"/>): the guide registered for the tag, released or not. No allocation.</summary>
    public bool Find(long tagId, out Vector3 position, out Vector3 forward)
    {
        for (int i = live.Count - 1; i >= 0; i--)
        {
            var g = live[i];
            if (g.TagId != tagId || tagId == 0) continue;
            position = g.Position;
            forward = g.Forward;
            return true;
        }
        position = forward = default;
        return false;
    }

    /// <summary>The guide with id <paramref name="guideId"/> owned by <paramref name="ownerUid"/>, null for none.</summary>
    public SkillMagicGuide Get(int guideId, long ownerUid)
    {
        foreach (var g in live)
            if (g.GuideId == guideId && g.OwnerUid == ownerUid) return g;
        return null;
    }

    /// <summary>The guide with id <paramref name="guideId"/>, null for none (the sync, mode 2, names only the id).</summary>
    public SkillMagicGuide Get(int guideId)
    {
        foreach (var g in live)
            if (g.GuideId == guideId) return g;
        return null;
    }

    /// <summary>
    /// The remove (mode 1, vfunc_128 @0x1410a63d0): ReleaseGuide when it is the owner's current guide (by tag id), then
    /// RemoveRefObject; the caller then drops the tag's caster models (CMagicService::RemoveCasterModels(tag, 1, 1)).
    /// Returns the guide removed, null for none.
    /// </summary>
    public SkillMagicGuide Remove(int guideId, long ownerUid)
    {
        var g = Get(guideId, ownerUid);
        if (g == null) return null;
        g.Released = true;
        live.Remove(g);
        g.Mover?.Dispose();   // the object's controller goes with it (PCBase's release)
        g.Mover = null;
        return g;
    }

    /// <summary>The release (mode 3, :12346-12357): ReleaseGuide of the owner's guide with that id. Returns it, null for none.</summary>
    public SkillMagicGuide Release(int guideId, long ownerUid)
    {
        var g = Get(guideId, ownerUid);
        if (g == null || g.Released) return null;
        g.Released = true;
        return g;
    }

    /// <summary>StateSkill::vfunc_5 (stateskill.cpp:556-561): the end of the local player's magic control cast releases its
    /// current guide when that guide's tag id is the cast id <paramref name="castId"/>. Returns it, null for none.</summary>
    public SkillMagicGuide ReleaseCast(long castId)
    {
        var g = OwnCurrent();
        if (g == null || g.TagId != castId) return null;
        g.Released = true;
        return g;
    }

    /// <summary>StateSkill::vfunc_5 (stateskill.cpp:556-561), run on every exit of a skill state with a record: a skill with
    /// magicControl enable != 0 releases the own current guide whose tag id is its cast id (<see cref="ReleaseCast(long)"/>).
    /// No check of the state that follows: the exit releases even when the next motion goes on. Returns it, null for none.</summary>
    public SkillMagicGuide ReleaseCast(SkillData skill, long castId) => skill is { MagicControlEnable: not 0 } ? ReleaseCast(castId) : null;

    /// <summary>The field's end: the world's objects go with it, their bodies too.</summary>
    public void Clear()
    {
        foreach (var g in live) { g.Mover?.Dispose(); g.Mover = null; }
        live.Clear();
    }
}
