using System.Numerics;
using Ms2.Formats.Model;

namespace Ms2.Formats.World;

/// <summary>
/// CBirdMovement (orbmovement.cpp:110-224): the movement a nif part's root takes for &lt;lerp type="bird"&gt;
/// (CNifEffect::vfunc_3, nifeffectparam.cpp:693-701). EffectNode::UpdateWorldData (@0x1411a3720, effectservice.cpp:967-970)
/// hands it the root's world transform each frame (parent times local) and takes its result as the root's world. In
/// Gamebryo (client) space; no allocation per update.
/// </summary>
public sealed class BirdMovement
{
    /// <summary>m_fVelocity (+0x50, INodeMovement's 300, SetVelocity @0x141550030).</summary>
    public float Velocity = 300f;
    /// <summary>m_fMaxLength (+0x54, the bird's ctor 300 @0x141625910, SetMaxLength @0x14154ff50).</summary>
    public float MaxLength = 300f;
    /// <summary>m_fMinLength (+0x58, 1, SetMinLength @0x14154ff70); the bird does not read it.</summary>
    public float MinLength = 1f;
    /// <summary>m_fRate (+0x5c, 0.0003; the part's lerp Step, nifeffectparam.cpp:699).</summary>
    public float Rate = 0.0003f;
    bool initialized;
    /// <summary>m_kTransform: the moved world translate and rotation.</summary>
    public Vector3 Translate;
    public Quaternion Rotate = Quaternion.Identity;

    /// <summary>The bird for a part's &lt;lerp&gt;, null when its type is not "bird" (CompareNoCase, nifeffectparam.cpp:693).</summary>
    public static BirdMovement For(EffectPart part) =>
        string.Equals(part.LerpType, "bird", StringComparison.OrdinalIgnoreCase)
            ? new BirdMovement { MaxLength = part.LerpMaxLength, MinLength = part.LerpMinLength, Rate = part.LerpStep, Velocity = part.LerpVelocity }
            : null;

    /// <summary>The next <see cref="Update"/> takes its target again, as a new movement's first call does (FUN_1416263a0):
    /// a finished effect played again gets a fresh start.</summary>
    public void Reset() => initialized = false;

    /// <summary>Whether the first <see cref="Update"/> has taken its target.</summary>
    public bool Started => initialized;

    /// <summary>vfunc_2 @0x141625a40 (orbmovement.cpp:132-224): the first call takes the target (FUN_1416263a0); then the
    /// translate flies toward the target's at the velocity (faster by rate times the share past the max length) and the
    /// rotation turns a third of the way each call toward a basis whose up is away from the flight (its z flattened to 0.3,
    /// tilted 0.8 of a right angle when straight up or down); a target reached within the step is taken, with a third of
    /// the turn toward its rotation.</summary>
    public void Update(float dt, Vector3 targetT, Quaternion targetR)
    {
        if (!initialized)
        {
            Translate = targetT; Rotate = targetR; initialized = true;
            return;
        }
        const float turn = 0.33f, slope = 0.8f;
        var dir = targetT - Translate;
        var up = -dir;
        up.Z *= 0.3f;
        up = Unitize(up);
        up.X = Snap(up.X); up.Y = Snap(up.Y); up.Z = Snap(up.Z);
        float dist = dir.Length();
        if (dist > 1e-6f) dir /= dist; else dir = Vector3.Zero;    // efd::Point3::Unitize keeps a zero vector
        float over = dist - MaxLength > 0f ? dist - MaxLength : 0f;
        float speed = Velocity + Velocity * (over / MaxLength) * Rate;
        float time = dist / speed;
        if (time <= dt)
        {
            Translate = targetT;
            Rotate = Turn(turn, Rotate, targetR);
            return;
        }
        if (up == Vector3.Zero) up = Unitize(-Vector3.Transform(Vector3.UnitY, targetR));
        Vector3 side;
        float tilt = 0f;
        if (up == Vector3.UnitZ) { side = Vector3.Transform(Vector3.UnitX, targetR); tilt = MathF.PI / 2 * slope; }
        else if (up == -Vector3.UnitZ) { side = Vector3.Transform(Vector3.UnitX, targetR); tilt = MathF.PI / 2 * -slope; }
        else side = Unitize(Vector3.Cross(up, Vector3.UnitZ));
        var front = Unitize(Vector3.Cross(side, up));
        // kBasis (columns side, up, front) times MakeXRotation(tilt): Gamebryo's X rotation is the transposed one, so it
        // turns by -tilt about x in the column convention
        var basis = FromColumns(side, up, front);
        var goal = tilt == 0f ? basis : basis * Quaternion.CreateFromAxisAngle(Vector3.UnitX, -tilt);
        Rotate = Turn(turn, Rotate, goal);
        Translate += dir * speed * dt;
    }

    /// <summary>FUN_14059d930 (fabs) tests: below 0.001 is 0, above 0.999 is +-1.</summary>
    static float Snap(float c) => MathF.Abs(c) < 0.001f ? 0f : MathF.Abs(c) > 0.999f ? (c > 0f ? 1f : -1f) : c;

    static Vector3 Unitize(Vector3 v)
    {
        float l = v.Length();
        return l > 1e-6f ? v / l : Vector3.Zero;
    }

    /// <summary>The rotation whose columns (the axes it turns x, y, z to) are <paramref name="x"/>, <paramref name="y"/>,
    /// <paramref name="z"/>.</summary>
    static Quaternion FromColumns(Vector3 x, Vector3 y, Vector3 z) =>
        Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1)));

    /// <summary>INodeMovement::FUN_1416260f0 @0x1416260f0 (:227-246): the rotation slerped by <paramref name="t"/>, the
    /// shorter way; the start at 0 or below, the end at 1 or above.</summary>
    static Quaternion Turn(float t, Quaternion from, Quaternion to)
    {
        if (t <= 0f) return from;
        if (t >= 1f) return to;
        if (Quaternion.Dot(from, to) < 0f) to = -to;
        return Quaternion.Normalize(Quaternion.Slerp(from, to, t));
    }
}

/// <summary>The PC an effect object belongs to (CEffectObject::m_nOwnerId found by WorldService::FindPCById): its set of
/// effect object ids and what its animation manager and state give the object.</summary>
public interface IEffectObjectOwner
{
    /// <summary>PC::m_set1210: the ids of the effect objects made on the PC (FUN_141663b70 adds, FUN_141663bb0 removes).</summary>
    HashSet<int> EffectObjects { get; }
    /// <summary>The owner's CAnimationManager m_78 (FUN_140a53f90): the name its last PlayAnimation asked for, before the
    /// weapon prefix (animationmanager.cpp:245).</summary>
    string AskedSequence { get; }
    /// <summary>Whether the owner is in the skill state (state 0x10), with StateSkill::GetSpeed and the skill's moveType
    /// (CSkillRecord m_spSkill +0x88, the stateAttr's) when it is.</summary>
    bool InSkillState(out float speed, out int moveType);
}

/// <summary>An effect object's model: its kfm's sequences (exact, case-sensitive names, AnimationService's
/// GetAnimationIdFromName) and its actor manager's target.</summary>
public interface IEffectObjectClips
{
    /// <summary>The kfm sequence id of <paramref name="name"/>, -1 when the actor has no such sequence.</summary>
    int Find(string name);
    /// <summary>The sequence's kf (its text keys and length), null when it fails to load.</summary>
    KfAnimation Kf(int id);
    /// <summary>NiActorManager::SetTargetAnimation: the sequence from its start at <paramref name="speed"/>, cross faded over
    /// <paramref name="blend"/> seconds (0 at once). With <paramref name="hold"/> (a kfm BLEND) the sequence stays on its
    /// first frame while the one before eases out, and plays from that frame at <paramref name="speed"/> when the blend ends
    /// (NiControllerSequence::StartBlend, NiControllerSequence.cpp:1096-1117, and :389-406).</summary>
    void Play(int id, float blend, float speed, bool hold);
    /// <summary>The playing sequence moved to <paramref name="time"/> seconds of its own time.</summary>
    void Seek(double time);
}

/// <summary>An effect object's animation calls (CAnimationManager::PlayAnimation for a GameObject, which has no prefix, and
/// CEffectObject::FUN_140a539d0).</summary>
public sealed class EffectObjectAnim
{
    readonly KfmFile kfm;
    readonly IEffectObjectClips clips;
    /// <summary>The actor manager's target sequence id, -1 before the first play.</summary>
    public int Target { get; private set; } = -1;
    /// <summary>m_fScale98 and m_78: the last asked speed and name.</summary>
    public float Speed { get; private set; } = 1f;
    public string Asked { get; private set; }
    string foundName;
    int foundId = -1;

    public EffectObjectAnim(KfmFile kfm, IEffectObjectClips clips) { this.kfm = kfm; this.clips = clips; }

    /// <summary>CAnimationManager::PlayAnimation(name, speed, false) (animationmanager.cpp:238-292): false when the actor has no
    /// such sequence; the name and speed are kept, and the target already that sequence is not restarted (nor its speed
    /// changed); else it plays with the kfm's transition from the target.</summary>
    public bool Play(string name, float speed)
    {
        if (string.IsNullOrEmpty(name)) return false;
        // the same name object as the last ask finds the same sequence (each frame asks again, vfunc_53)
        int id = ReferenceEquals(name, foundName) ? foundId : clips.Find(name);
        foundName = name; foundId = id;
        if (id < 0) return false;
        Speed = speed;
        Asked = name;
        if (id == Target) return false;
        // the kfm's transition from the target (NiActorManager::SetTargetAnimation, NiActorManager.cpp:624): a BLEND holds the
        // destination on its first frame for the blend, a CROSSFADE plays both
        var tr = Target < 0 ? null : kfm?.GetTransition(Target, id);
        float blend = tr?.Duration ?? 0f;
        Target = id;
        clips.Play(id, blend, speed, tr?.Type == KfmFile.TransitionType.Blend && blend > 0);
        return true;
    }

    /// <summary>
    /// CEffectObject::FUN_140a539d0 @0x140a539d0 (effectobject.cpp:140-160): nothing when the actor has no
    /// <paramref name="sequence"/>; else SetTargetAnimation(sequence, speed, forced), so it starts over at once, and the
    /// active sequence's offset moves by FUN_141b6fe90(sequence, key, 1) over its frequency, so it plays on from the key's
    /// time (the sequence's length when it has no such key, util.cpp:793-810). Returns the sequence time it lands on, -1 for
    /// none.
    /// </summary>
    public double Seek(string sequence, float speed, string key)
    {
        if (string.IsNullOrEmpty(sequence)) return -1;
        int id = clips.Find(sequence);
        if (id < 0) return -1;
        Target = id;
        clips.Play(id, 0f, speed, false);
        var kf = clips.Kf(id);
        if (kf == null) return -1;
        double t = KeyTime(kf, key);
        clips.Seek(t);
        return t;
    }

    /// <summary>FUN_141b6fe90 with a divisor of 1 (util.cpp:793-810): the first text key named <paramref name="key"/>, else the
    /// sequence's length.</summary>
    public static double KeyTime(KfAnimation kf, string key)
    {
        foreach (var (t, text) in kf.TextKeys)
            if (string.Equals(text, key, StringComparison.Ordinal)) return t;
        return kf.Duration;
    }
}

/// <summary>
/// CEffectObject (effectobject.cpp): the kfm actor a nif part with an effectObjectKfmName makes on its target's actor
/// (CNifEffect::vfunc_3, nifeffectparam.cpp:685-691). It stands at the effect root's world translate and turns to its
/// rotation each frame (CNifEffect::vfunc_9, :845-853) and plays what its owner PC's animation manager last asked for
/// (vfunc_53). The PC lists it (m_set1210) while it lives; <see cref="EffectObjectWorld.Seek"/> and
/// <see cref="EffectObjectWorld.Turn"/> reach it through that list.
/// </summary>
public sealed class EffectObject
{
    public int Id { get; internal set; }
    public IEffectObjectOwner Owner { get; internal set; }
    public EffectObjectAnim Anim { get; internal set; }
    /// <summary>The part's scale (Init's SetScaleAC, vfunc_12).</summary>
    public float Scale { get; internal set; } = 1f;
    /// <summary>The part's lerp bird, null for none.</summary>
    public BirdMovement Bird { get; internal set; }
    /// <summary>The GameObject's world translate (vfunc_19) and direction (vfunc_21).</summary>
    public Vector3 Position;
    public Quaternion Direction = Quaternion.Identity;
    public bool Freed { get; internal set; }

    /// <summary>One frame: the root's world (<paramref name="rootT"/>, <paramref name="rootR"/>, before the movement) through
    /// the bird, the object placed at it (CNifEffect::vfunc_9's vfunc_19 and vfunc_21), then vfunc_53 @0x140a53d30: its owner's
    /// asked name played at the skill state's speed, else 1.</summary>
    public void Update(float dt, Vector3 rootT, Quaternion rootR)
    {
        if (Freed) return;
        if (Bird != null) { Bird.Update(dt, rootT, rootR); rootT = Bird.Translate; rootR = Bird.Rotate; }
        Position = rootT;
        Turn(rootR);
        if (Owner == null) return;
        float speed = Owner.InSkillState(out float s, out _) ? s : 1f;
        Anim?.Play(Owner.AskedSequence, speed);
    }

    /// <summary>vfunc_21 @0x140a53b70 (effectobject.cpp:173-190): a new direction is refused while the owner is in the skill
    /// state with a skill whose kind (+0x88) is 2; false when refused. A new object's direction is the GameObject's zero one.</summary>
    public bool Turn(Quaternion dir)
    {
        if (dir != Direction && Owner != null && Owner.InSkillState(out _, out int moveType) && moveType == 2) return false;
        SetDirection(dir);
        return true;
    }

    /// <summary>GameObject::vfunc_21, which FUN_140a53b30 @0x140a53b30 calls with no test.</summary>
    public void SetDirection(Quaternion dir) => Direction = dir;
}

/// <summary>
/// The world's effect objects by id (WorldService::FindObjectById over them) and the PC calls that reach them.
/// </summary>
public sealed class EffectObjectWorld
{
    /// <summary>FindFreeObjectId @0x140a53830 (effectobject.cpp:114-122): the ids it tries, 0x4bf to 0x8a6.</summary>
    public const int FirstId = 0x4bf, LastId = 0x8a6;
    /// <summary>The game's one world (WorldService's object map); tests make their own.</summary>
    public static readonly EffectObjectWorld Shared = new();
    readonly Dictionary<int, EffectObject> objects = new();

    public int Count => objects.Count;
    public EffectObject Find(int id) => objects.TryGetValue(id, out var o) ? o : null;

    /// <summary>FindFreeObjectId: the lowest id with no object, else the first.</summary>
    public int FreeId()
    {
        for (int id = FirstId; id <= LastId; id++)
            if (!objects.ContainsKey(id)) return id;
        return FirstId;
    }

    /// <summary>CEffectObject::Init @0x140a53880 (effectobject.cpp:125-137) and OnObjectCreated: a free id, the part's scale,
    /// and the owner PC's set gets the id (PC::FUN_141663b70). <paramref name="owner"/> null: the target is not a PC.</summary>
    public EffectObject Create(IEffectObjectOwner owner, EffectObjectAnim anim, float scale, BirdMovement bird)
    {
        var o = new EffectObject { Id = FreeId(), Owner = owner, Anim = anim, Scale = scale, Bird = bird };
        objects[o.Id] = o;
        owner?.EffectObjects.Add(o.Id);
        return o;
    }

    /// <summary>CNifEffect::vfunc_7 (nifeffectparam.cpp:927-931, WorldService::FUN_141bbb7f0) and the dtor @0x140a537a0: the
    /// object leaves the world and its owner's set (PC::FUN_141663bb0).</summary>
    public void Destroy(EffectObject o)
    {
        if (o == null || o.Freed) return;
        o.Freed = true;
        if (objects.TryGetValue(o.Id, out var cur) && cur == o) objects.Remove(o.Id);
        o.Owner?.EffectObjects.Remove(o.Id);
    }

    /// <summary>PC::FUN_141663be0 (pc.cpp:2373-2387): each object in the owner's set seeks (CEffectObject::FUN_140a539d0).
    /// Returns how many did.</summary>
    public int Seek(IEffectObjectOwner owner, string sequence, float speed, string key)
    {
        if (owner == null || owner.EffectObjects.Count == 0) return 0;
        int n = 0;
        foreach (int id in owner.EffectObjects)
            if (Find(id) is { Anim: { } a } && a.Seek(sequence, speed, key) >= 0) n++;
        return n;
    }

    /// <summary>PC::FUN_141663d00 (pc.cpp:2389-2403): each object in the owner's set takes the direction with no test
    /// (CEffectObject::FUN_140a53b30).</summary>
    public void Turn(IEffectObjectOwner owner, Quaternion dir)
    {
        if (owner == null || owner.EffectObjects.Count == 0) return;
        foreach (int id in owner.EffectObjects)
            Find(id)?.SetDirection(dir);
    }

    /// <summary>The direction a PC's rotation (m_ptRot, degrees about z) gives an object: the turn about z, the rotation the
    /// PC's own root takes for it.</summary>
    public static Quaternion Yaw(float degrees) => Quaternion.CreateFromAxisAngle(Vector3.UnitZ, degrees * (MathF.PI / 180f));
}
