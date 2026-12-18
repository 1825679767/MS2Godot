using System;
using System.Collections.Generic;
using System.Numerics;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// The field's vibrate objects (MS2Vibrate: a door, a crate, a tree that a skill shakes or breaks) and their running vibrators.
/// <para>The registry is WorldService m_5e8 (worldservice_1.cpp:6819-6866, the field load): each entity of model 0x2a95a20
/// (net hash of "MS2Vibrate") whose Enabled (0x2683e9ec) reads true and whose ShapeDimensions (0x9dc22aea) is not zero,
/// keyed by its DataFileID lowercased (SetAt: a later entity of the same key replaces the earlier). Each also gets its tag
/// box in m_420: the half size (x, y * 0.5, z) at (0, y * 0.5, 0) from the position, turned by the rotation, its notify flag
/// SkillPauseControllFeedback (0xa34897b1). The NameTag alias map (m_618, 0x64ea534e) is another lookup that nothing here
/// reads.</para>
/// <para>The vibrators are WorldService m_468 by entity: <see cref="Vibrator"/> (CEntityVibrator). A Vibrate packet
/// (<see cref="Apply"/>, OnVibrate scenestategame.cpp:5981) starts one, HideVibrate (OnHideVibrate, :6018) drops the object
/// and ShowVibrate (OnShowVibrate, :6026) lets it come back; the world tick (FUN_141bc3560, worldservice_1.cpp:9243-9250)
/// updates each and drops the finished ones (<see cref="Update"/>).</para>
/// <para>The host does what the client does to the entity: <see cref="CollisionSet"/> (CPhysXHelper::SetEntityCollisionGroup:
/// group 5, which the player does not meet, or group 0; the host skips an entity without PhysX props, as HasPhysicsProps does),
/// <see cref="Faded"/> (WorldService::FadeEntity), <see cref="VisibleSet"/> (IsVisible, 0xa0b6b179), <see cref="Moved"/> (the
/// Position property, as an offset from the rest position) and <see cref="EffectPlayed"/> (CEffectService::InsertEffect, type 7,
/// at the entity).</para>
/// <para>A break flies the object (<see cref="Debris"/>, MakePhysxActor entityvibrator.cpp:332-425): the host makes a box body
/// (<see cref="DebrisMade"/>), each update reads its pose back (<see cref="DebrisRead"/>) into the entity's Position and
/// Rotation (<see cref="Entry.Offset"/>, <see cref="Entry.Turn"/>), and the body goes (<see cref="DebrisReleased"/>) when it
/// sleeps, 3 s after the cast, or with its vibrator.</para>
/// The debris shape's groupsMask (the counter mod 8 into DAT_1439f7040's eight masks) filters nothing: the client sets no group
/// pair flag or filter equation, so the PhysX scene's default filter lets every pair collide (<see cref="DebrisMask"/>).
/// The broken object's own collision before the box flies (MakePhysxActor :343-350): its actors go to group 5 (unless
/// DisableCollision), then CubeMapInformationService::RemovePhysXActor (cubemapinformationservice_3.cpp:1354) takes its
/// GeneratePhysX box out of the scene, whatever DisableCollision says (<see cref="ActorRemoved"/>), so that box is not left
/// around the debris; a NIF prop's actors stay in group 5 and the debris meets them like any other group. The return and
/// RestoreRestPose make the box again (FUN_1410c5570, :283 and :481) before its group 0 (<see cref="ActorMade"/>).
/// A cast's motion also plays an effect by the object's material (the ctor, entityvibrator.cpp:192-215): the record's motion
/// (GetMotionData, null past the level's motions) has its strTagEffects map (<see cref="Skills.SkillMotionData.TagEffects"/>),
/// and the entity's materialTag (0x82e054a5) found in it plays that effect as the XmlFilePath one plays (<see cref="Attack"/>).
/// A cast's model name and a mode 2 packet's set the entity's NifAsset (0x770e5fc6) to that scene graph
/// (<see cref="Entry.Asset"/>, <see cref="ModelSet"/>; FUN_1411cddc0 :605-630 and FUN_141bc9560, worldservice_1.cpp:5100).
/// </summary>
public sealed class FieldVibrates
{
    /// <summary>The model every vibrate object has: net hash 0x2a95a20 (worldservice_1.cpp:6822).</summary>
    public const string Model = "MS2Vibrate";

    /// <summary>The groups a debris body (group 10, entityvibrator.cpp:418) meets: every group, as the scene's default filter
    /// has it (<see cref="Skills.NpcDeathPush.BoxMask"/>): the field groups, the other debris (10), the npc push boxes (6), the
    /// broken and dead (5) and the controllers' kinematic capsules (2 the pc's, 4 an npc's). A capsule pushes the debris and is
    /// not pushed back (kinematic against dynamic); a controller's move does not stop on it (no active group holds 10:
    /// MoveConfig.PcGroups, NpcDeathPush.SweepStops).</summary>
    public const uint DebrisMask = Skills.NpcDeathPush.BoxMask;

    /// <summary>One registered object: the m_5e8 key and entity, and its m_420 tag box.</summary>
    public sealed class Entry
    {
        public string Name { get; internal set; }
        public FieldEntity Entity { get; internal set; }
        /// <summary>The entity's id (GetEntityIDValue): a tag area keeps the ids it entered.</summary>
        public ulong EntityId { get; } = Hud.Tombstone.NextEntityId();
        public Vec3 Size { get; internal set; }
        public Vec3 Position { get; internal set; }
        public Vec3 Rotation { get; internal set; }
        /// <summary>The box's notify flag: SkillPauseControllFeedback (worldservice_1.cpp:6863).</summary>
        public bool SkillPauseFeedback { get; internal set; }
        /// <summary>SoundMaterial (0x8843d885), the hit sound the tag pass plays.</summary>
        public int HitSound { get; internal set; }
        /// <summary>The offset of the entity's Position from its rest position (the vibrator's SetPosition).</summary>
        public Vector3 Offset { get; internal set; }
        /// <summary>The entity's turn while a debris body flies it (the vibrator's SetRotation of the body's pose, FUN_1411cd0c0),
        /// in the field's frame; null: its rest Rotation.</summary>
        public Quaternion? Turn { get; internal set; }
        /// <summary>NifAsset (0x770e5fc6) as a vibrate packet set it: "urn:gamebryo-scenegraph:" and the model name; null: the
        /// map's own.</summary>
        public string Asset { get; internal set; }
        /// <summary>Transparency (0x9004569a) as set on the entity now: the map's value at the attach, then the vibrator's writes
        /// (a cube entity's write also goes with its cube, <see cref="CubeCellMap.SetTransparency"/>).</summary>
        internal bool TransparencyNow;

        Skills.HitBox? box;

        /// <summary>The m_420 box (worldservice_1.cpp:6855-6862): the field load makes it once and the tag pass reads it, so it
        /// is posed on the first read and kept.</summary>
        public Skills.HitBox Box() => box ??= Skills.HitBox.Pose(
            new((float)Size.X, (float)(Size.Y * 0.5), (float)Size.Z), new(0, (float)(Size.Y * 0.5), 0),
            new((float)Position.X, (float)Position.Y, (float)Position.Z), new((float)Rotation.X, (float)Rotation.Y, (float)Rotation.Z));
    }

    /// <summary>
    /// The box body MakePhysxActor makes (entityvibrator.cpp:332-425), in the field's units (cm): half extents (ShapeDimensions - 1)
    /// / 2, its centre the rest position raised by the half height and 5 cm, turned about Z by the rest Rotation's z, with no
    /// damping, density 1, the scene's <see cref="Gravity"/> (units/s^2) and the launch <see cref="Velocity"/>. Its shapes are in
    /// group 10. PhysX computes the mass from the shapes because the body's mass is 0 (NxBodyDesc), which replaces the
    /// massLocalPose the client sets: the centre of mass is the box centre. The material is the scene's default (index 0).
    /// </summary>
    public readonly record struct Debris(Vector3 Centre, Vector3 HalfExtents, float TurnZ, Vector3 Velocity, float Gravity);

    /// <summary>A debris body's state as the host's physics has it: its centre, turn, velocity (units/s) and spin (rad/s), in the
    /// field's frame.</summary>
    public readonly record struct DebrisPose(Vector3 Centre, Quaternion Turn, Vector3 Velocity, Vector3 Spin);

    /// <summary>What a Vibrate, HideVibrate or ShowVibrate did.</summary>
    public enum Outcome { NotFound, NoSkill, StillBroken, Broke, Shook, Visibility, Hidden, Shown, NotRunning, Held }

    /// <summary>
    /// CEntityVibrator (entityvibrator.cpp): one object's shake, or its break and return.
    /// FUN_1411cd570 (@0x1411cd570, :500) reads the entity: frequency (0x4e98cfb7), amp (0xd993099), damping (0xbd4a4f13, kept
    /// in 0..1), dampingstarttime (0x68bb3f0f) and duration (0x597dcc01) in seconds, ShapeDimensions, DisableCollision
    /// (0x7e5f4195), resetTimer (0x4764b338, the time hidden) and brokenTick (0x292206c1, the time broken before the hide), both
    /// in ms, and Transparency (0x9004569a); the start is the server tick and the phase a random turn.
    /// </summary>
    public sealed class Vibrator
    {
        readonly FieldVibrates owner;
        public Entry Entry { get; }
        uint start, end, dampStart;        // m_2c, m_34, m_38
        readonly float frequency, amp, damping, phase;
        Vector3 dir;                       // m_3c
        bool negative = true;              // m_60
        readonly float sizeZ;              // m_98.z
        readonly bool disableCollision;    // m_a8
        readonly bool transparency;        // m_ab
        readonly int resetTimer;           // m_94
        int brokenTick;                    // m_90
        bool returned, hiddenDone;         // m_80, m_88
        uint dropStart;                    // m_8c
        bool held, showAgain;              // m_a9, m_aa
        readonly float forceScale;         // m_a4
        uint made;                         // m_30
        bool flying;                       // m_68 set
        uint? slowSince;                   // the tick the body last fell under PhysX's sleep energy
        Vector3 debrisHalf;                // the flying box's half extents

        /// <summary>m_7c (FUN_1411cd550): the object is broken.</summary>
        public bool Broken { get; private set; }
        /// <summary>m_d0: the cast's visibility mode (1 show, 2 hide).</summary>
        public int Mode { get; private set; }

        internal Vibrator(FieldVibrates owner, Entry entry, uint now)
        {
            this.owner = owner;
            Entry = entry;
            var e = entry.Entity;
            start = now;
            frequency = (float)e.Number("frequency");
            amp = (float)e.Number("amp");
            damping = Math.Clamp((float)e.Number("damping"), 0f, 1f);
            float dampingStart = (float)e.Number("dampingstarttime");
            float duration = (float)e.Number("duration");
            end = (uint)(int)Ms(duration) + start;
            dampStart = (uint)(int)Ms(dampingStart) + start;
            phase = owner.Random01() * 6.2831855f;
            sizeZ = (float)entry.Size.Z;
            disableCollision = e.Bool("DisableCollision");
            resetTimer = (int)e.Number("resetTimer");
            brokenTick = (int)e.Number("brokenTick");
            transparency = owner.Transparency(entry);   // GetPropertyValue(0x9004569a): the value set now, :544
            forceScale = e.Get("brokenForceScale") != null ? (float)e.Number("brokenForceScale") : 1.0f;   // 0x80448caa, :518
        }

        /// <summary>FUN_14028d260: seconds to milliseconds, truncated.</summary>
        static long Ms(float seconds) => (long)(seconds * 1000.0f);

        /// <summary>
        /// The ms from <paramref name="from"/> to <paramref name="now"/> on the 32-bit tick, negative while
        /// <paramref name="from"/> is still ahead. The original compares the ticks themselves as unsigned
        /// (<c>now &gt; start + brokenTick + resetTimer</c>), so once the server tick is within brokenTick + resetTimer of
        /// 2^32 the sum wraps and a broken object comes back 16 ms after its break. The server tick is the machine's uptime
        /// in ms, so a wall with resetTimer 999999999 did that for 11.6 days of every 49.7. The elapsed time is the same
        /// on both sides of the wrap; every return time in the data is under 2^31 ms (the longest 1814400000). Ours compares the
        /// elapsed time instead, a deliberate deviation from the original (a bug there).
        /// </summary>
        internal static long Since(uint now, uint from) => unchecked((int)(now - from));

        /// <summary>
        /// The cast ctor (@0x1411cb390, entityvibrator.cpp:153-224) after FUN_1411cd570: the start is the cast's tick (the
        /// record's m_nTick, the packet's serial). The object breaks when brokenTick is above 0 and the attack's brokenOffence is
        /// above the entity's brokenDefence (0xf5d61d2b); otherwise it shakes from now. A break runs MakePhysxActor: the entity's
        /// collision goes to group 5 (unless DisableCollision). Then the entity's XmlFilePath (0xdd2ac78a) effect plays at it, and
        /// the motion's effect for the entity's materialTag (0x82e054a5) when <paramref name="tagEffects"/> (the motion's
        /// m_mapTagEffects, null without a motion) holds it (:192-215), then the cast's model and visibility mode apply
        /// (FUN_1411cddc0, :605-630). The ctor keeps the record's point (m_70, the packet's Position) and the server tick (m_30)
        /// for the break.
        /// </summary>
        internal void Cast(uint serial, int brokenOffence, float brokenForce, Vector3 hit, int mode, uint now,
                           IReadOnlyDictionary<string, string> tagEffects = null, string model = null)
        {
            start = serial;
            made = now;
            int limit = (int)Entry.Entity.Number("brokenDefence");
            if (brokenTick > 0 && brokenOffence > limit)
            {
                Broken = true;
                owner.CellCleared?.Invoke(Entry);   // the height index's FUN_1410b25a0 at m_ac's cell (:162-167)
                if (transparency) owner.SetTransparency(Entry, false);   // SetCachedBoolProperty(0x9004569a, false), :168-171
            }
            else start = now;
            if (Broken) MakeDebris(brokenForce, hit);
            owner.EffectPlayed?.Invoke(Entry, Entry.Entity.Get("XmlFilePath") ?? "");
            if (tagEffects != null && tagEffects.TryGetValue(Entry.Entity.Get("materialTag") ?? "", out var byMaterial))
                owner.EffectPlayed?.Invoke(Entry, byMaterial);
            owner.SetModel(Entry, model);   // the vibrator's m_c8 is empty at its ctor: any model name is a change
            Mode = mode;
            if (mode == 1) owner.VisibleSet?.Invoke(Entry, true);
            if (mode == 2) owner.VisibleSet?.Invoke(Entry, false);
        }

        /// <summary>
        /// MakePhysxActor (@0x1411cc570, entityvibrator.cpp:332-425). Nothing with a point that is not finite. The entity's
        /// collision goes to group 5 (unless DisableCollision). The flight's length is brokenForce (1.5 when 0) times the entity's
        /// brokenForceScale (when above 0); the fall time t = sqrt(0.2 / -g), g the scene's gravity in m/s^2; the speed length /
        /// (2 t). The direction is flat and away from the hit: with d the unit vector from the point to the rest position,
        /// side = d.UnitCross(Z) and back = -side.UnitCross(Z), it is (side, back, Z) * MakeZRotation(r) * UNIT_Y = side * sin r +
        /// back * cos r, r a random 0..0.7 of a right angle (MakeZRotation is Gamebryo's clockwise matrix). The vertical speed is
        /// 0 (fVz is computed, then zeroed). Nothing more when the velocity is not finite.
        /// </summary>
        void MakeDebris(float brokenForce, Vector3 hit)
        {
            if (!(float.IsFinite(hit.X) && float.IsFinite(hit.Y) && float.IsFinite(hit.Z))) return;
            float? scene = owner.SceneGravity == null ? DefaultSceneGravity : owner.SceneGravity();
            if (scene is not float gravity) return;   // no NxScene, :341
            if (!disableCollision) owner.CollisionSet?.Invoke(Entry, false);   // :343-347
            owner.ActorRemoved?.Invoke(Entry);                                 // RemovePhysXActor, :348-350
            float scale = 1.5f;
            if (brokenForce != 0.0f) scale = brokenForce;
            if (0.0f < forceScale) scale *= forceScale;
            float turn = owner.Random01() * 1.5707964f * 0.7f;
            float fall = -gravity / 100f;
            float time = MathF.Sqrt(1.0f * 0.1f * 2.0f / fall);
            var rest = new Vector3((float)Entry.Position.X, (float)Entry.Position.Y, (float)Entry.Position.Z);
            var d = AlignedQuad.Unitize(rest - hit, Vector3.Zero);
            var side = AlignedQuad.UnitCross(d, Vector3.UnitZ);
            var back = -AlignedQuad.UnitCross(side, Vector3.UnitZ);
            var v = (side * MathF.Sin(turn) + back * MathF.Cos(turn)) * (1.0f * scale / (time * 2.0f)) * 100f;
            v.Z = 0;
            if (!(float.IsFinite(v.X) && float.IsFinite(v.Y))) return;   // :397-403
            var half = (new Vector3((float)Entry.Size.X, (float)Entry.Size.Y, (float)Entry.Size.Z) - Vector3.One) * 0.5f;
            var body = new Debris(rest + new Vector3(0, 0, half.Z + 5f), half, (float)Entry.Rotation.Z * 3.1415927f / 180f, v, gravity);
            flying = owner.DebrisMade?.Invoke(Entry, body) ?? false;
            debrisHalf = half;
            slowSince = null;
        }

        /// <summary>
        /// The debris step of Update (:239-246): the body goes when it sleeps or 3 s after the cast; otherwise FUN_1411cd0c0
        /// (:445-470) puts the entity where the body is: its Position the box centre less half the full height along the box's
        /// up axis, its Rotation the box's turn. Sleep is PhysX 2.8's: the box's mass-normalised kinetic energy stays under
        /// 0.005 m²/s² for 0.4 s (<see cref="PhysXScene.Sleepy"/>: the body's default energy test, and the wake counter of 20
        /// steps of 0.02 s), its spin taken in the box's own axes.
        /// </summary>
        void StepDebris(uint now)
        {
            if (!flying) return;
            var read = owner.DebrisRead?.Invoke(Entry);
            if (read is not DebrisPose pose) { ReleaseDebris(); return; }
            bool slow = PhysXScene.Sleepy(pose.Velocity, Vector3.Transform(pose.Spin, Quaternion.Conjugate(pose.Turn)), debrisHalf);
            if (!slow) slowSince = null;
            else slowSince ??= now;
            if (now - slowSince >= PhysXScene.WakeMs || Since(now, made) > 3000)
            {
                ReleaseDebris();
                return;
            }
            var up = Vector3.Transform(Vector3.UnitZ, pose.Turn);
            var rest = new Vector3((float)Entry.Position.X, (float)Entry.Position.Y, (float)Entry.Position.Z);
            SetPose(pose.Centre - up * ((float)Entry.Size.Z * 0.5f) - rest, pose.Turn);
        }

        /// <summary>ReleaseActor (@0x1411cd040, :428): the body goes; the entity stays where it was put.</summary>
        internal void ReleaseDebris()
        {
            if (!flying) return;
            flying = false;
            owner.DebrisReleased?.Invoke(Entry);
        }

        /// <summary>StartFall (@0x1411cdba0, :584): HideVibrate's drop. The collision goes to group 5, the entity fades out in
        /// 0.1 s, and the object counts as broken and held (m_a9) until a ShowVibrate.</summary>
        internal void StartFall()
        {
            if (!disableCollision) owner.CollisionSet?.Invoke(Entry, false);
            owner.Faded?.Invoke(Entry, false, 0.1f);
            if (transparency) owner.SetTransparency(Entry, true);   // SetCachedBoolProperty(0x9004569a, m_ab), :584-586
            Broken = true;
            held = true;
            owner.CellCleared?.Invoke(Entry);   // FUN_1410b25a0 at m_ac's cell (:590-593)
        }

        /// <summary>FUN_1411cdd90 (@0x1411cdd90, :601): ShowVibrate, the hold ends and the return shows the entity.</summary>
        internal void Release()
        {
            held = false;
            showAgain = true;
        }

        /// <summary>RestoreRestPose (@0x1411cd3b0, :474): the rest position again; a broken object gets its GeneratePhysX box
        /// made again (FUN_1410c5570, :481) and its collision back (group 0).</summary>
        internal void RestoreRestPose()
        {
            SetPose(Vector3.Zero, null);
            if (!Broken) return;
            owner.ActorMade?.Invoke(Entry);
            if (!disableCollision) owner.CollisionSet?.Invoke(Entry, true);
        }

        void SetOffset(Vector3 off) => SetPose(off, Entry.Turn);

        void SetPose(Vector3 off, Quaternion? turn)
        {
            if (Entry.Offset == off && Entry.Turn == turn) return;
            Entry.Offset = off;
            Entry.Turn = turn;
            owner.Moved?.Invoke(Entry);
        }

        /// <summary>
        /// Update (@0x1411cba60, entityvibrator.cpp:231-326; elapsed ticks, see Since); false when it is done (the world tick drops it).
        /// Broken: brokenTick is at least 3000 ms. After the start + brokenTick the entity fades out in 0.1 s when resetTimer is
        /// set; after start + brokenTick + resetTimer (not while held) it fades back in at once (when resetTimer is set or a
        /// ShowVibrate asked) and drops into place from three times its height over 500 ms, then its collision is back (group 0).
        /// Shaking: up to the end (start + duration) the entity moves along a random flat direction by
        /// sin(t * frequency * 2 pi + phase) * scale, t the part of the duration gone, scale = (fade * (1 - damping) + damping) *
        /// amp, the fade 1 - (now - dampStart) / (end - dampStart) in whole numbers (so 1 until the end); a new direction is drawn
        /// each time the offset changes sign. At the end it is back at rest.
        /// </summary>
        internal bool Update(uint now)
        {
            if (Broken)
            {
                if (brokenTick < 3000) brokenTick = 3000;
                StepDebris(now);
                if (!hiddenDone)
                {
                    hiddenDone = Since(now, start) > brokenTick;
                    if (hiddenDone && resetTimer > 0) owner.Faded?.Invoke(Entry, false, 0.1f);
                }
                if (!returned)
                {
                    returned = Since(now, start) > (long)brokenTick + resetTimer;
                    if (held) returned = false;
                    if (returned)
                    {
                        if (resetTimer > 0 || showAgain)
                        {
                            owner.Faded?.Invoke(Entry, true, 0f);
                            showAgain = false;
                            if (transparency) owner.SetTransparency(Entry, true);   // SetCachedBoolProperty(0x9004569a, m_ab), :262-264
                        }
                        SetPose(Entry.Offset, null);   // SetRotation(m_54), :266
                        dropStart = now;
                    }
                }
                if (returned)
                {
                    if (Since(now, dropStart) < 0) dropStart = now;
                    float drop = sizeZ * 3.0f;
                    float k = Math.Min(1.0f, (float)(now - dropStart) / 500);
                    SetOffset(new Vector3(0, 0, -drop + drop * k));
                    if (1.0f <= k)
                    {
                        SetPose(Vector3.Zero, null);
                        owner.ActorMade?.Invoke(Entry);   // FUN_1410c5570, :281-284
                        if (!disableCollision) owner.CollisionSet?.Invoke(Entry, true);
                        owner.CellReturned?.Invoke(Entry);   // FindCubeByEntityRef, then FUN_1410b2510 at m_ac's cell (:291-295)
                        return false;
                    }
                }
                return true;
            }
            if (Since(now, start) < 0) return true;
            if (Since(now, end) < 0)
            {
                float fade = 1.0f;
                if (Since(now, dampStart) >= 0) fade = 1.0f - (float)((now - dampStart) / (end - dampStart));
                float scale = (fade * (1.0f - damping) + damping) * amp;
                float t = (float)(now - start) / (float)(end - start);
                float off = MathF.Sin(t * frequency * 2.0f * 3.1415927f + phase) * scale;
                if (negative != (off < 0.0f))
                {
                    float a = (owner.RandomBit() - 0.5f) * 2.0f;
                    float b = (owner.RandomBit() - 0.5f) * 2.0f;
                    dir = new Vector3(owner.Random01() * a, owner.Random01() * b, 0);
                    float len = dir.Length();
                    if (len > 0) dir /= len;
                    negative = off < 0.0f;
                }
                SetOffset(dir * off);
                return true;
            }
            SetPose(Vector3.Zero, null);
            return false;
        }
    }

    readonly SortedDictionary<string, Entry> byName = new(StringComparer.Ordinal);
    readonly Dictionary<Entry, Vibrator> running = new();
    readonly List<Entry> done = new();
    readonly List<Entry> sorted = new();
    bool sortedDirty;

    public Action<Entry, bool> CollisionSet;
    public Action<Entry, bool, float> Faded;
    public Action<Entry, bool> VisibleSet;
    public Action<Entry> Moved;
    public Action<Entry, string> EffectPlayed;
    /// <summary>The entity's NifAsset changed (<see cref="Entry.Asset"/>): SceneGraphService swaps its scene graph.</summary>
    public Action<Entry> ModelSet;

    /// <summary>The scene graph URN a vibrate packet's model name makes (entityvibrator.cpp:612, worldservice_1.cpp:5107).</summary>
    public const string ScenegraphUrn = "urn:gamebryo-scenegraph:";

    /// <summary>
    /// SetAssetIdProperty(0x770e5fc6) of a vibrate packet's model (FUN_1411cddc0 :608-623, FUN_141bc9560 worldservice_1.cpp:
    /// 5104-5112): nothing for an empty name or an entity without the Mesh model; the URN is set when it differs from the
    /// entity's. (FUN_141bc9560's own test compares the entity's URN with the bare name, so it sets it every time; a set of
    /// the same value changes nothing.)
    /// </summary>
    internal void SetModel(Entry e, string model)
    {
        if (string.IsNullOrEmpty(model) || !e.Entity.HasMixin("Mesh")) return;
        string urn = ScenegraphUrn + model;
        if (e.Asset == urn) return;
        e.Asset = urn;
        ModelSet?.Invoke(e);
    }

    /// <summary>
    /// OnVibrate's cast record for modes 0 and 1 (CSkillRecord::Init with <paramref name="level"/>, the skill's level row):
    /// null offence when there is none (Init fails and OnVibrate does nothing). The motion's attack's brokenOffence
    /// (GetBrokenOffence, skillrecord.cpp:382) and brokenForce (GetBrokenForce, :391), 0 when the level has no such attack;
    /// the motion's tag effects (GetMotionData, skillrecord.cpp:198: null past the level's motions).
    /// </summary>
    public static (int? Offence, float Force, IReadOnlyDictionary<string, string> TagEffects) Attack(Vibrate v, Skills.SkillLevelData level)
    {
        if (v == null || v.Mode is not (0 or 1)) return (0, 0, null);
        if (level == null) return (null, 0, null);
        if (v.Motion >= level.Motions.Count) return (0, 0, null);
        var motion = level.Motions[v.Motion];
        var attacks = motion.Attacks;
        return v.AttackPoint < attacks.Count
            ? (attacks[v.AttackPoint].BrokenOffence, attacks[v.AttackPoint].BrokenForce, motion.TagEffects)
            : (0, 0, motion.TagEffects);
    }
    /// <summary>A break (the cast ctor, entityvibrator.cpp:162-167) or a drop (StartFall, :590-593) cleared the height index
    /// cell of the rest position (CubeMapInformationService's FUN_1410b25a0, see <see cref="RainCubeHeights.VibrateCleared"/>).</summary>
    public Action<Entry> CellCleared;
    /// <summary>The return ended (Update, :291-295): the height index gets the rest position's cell back when the entity is a
    /// cube (FindCubeByEntityRef, then FUN_1410b2510; see <see cref="RainCubeHeights.VibrateReturned"/>).</summary>
    public Action<Entry> CellReturned;
    /// <summary>A break (MakePhysxActor :348-350): CubeMapInformationService::RemovePhysXActor takes the entity's GeneratePhysX box
    /// out of the scene (only a GeneratePhysX entity has one; its NIF gets no PhysX prop).</summary>
    public Action<Entry> ActorRemoved;
    /// <summary>The return's end (Update :283) and RestoreRestPose (:481): FUN_1410c5570 makes the GeneratePhysX box again,
    /// in group 9 (GeneratePhysX, cubemapinformationservice_3.cpp:4306-4343), when the entity has GeneratePhysX (0x38141815)
    /// and its box is not there.</summary>
    public Action<Entry> ActorMade;
    /// <summary>A break's debris body (<see cref="Debris"/>); false: the host made none (the client without a PhysX scene).</summary>
    public Func<Entry, Debris, bool> DebrisMade;
    /// <summary>The entry's debris body as it is now; null: it has none.</summary>
    public Func<Entry, DebrisPose?> DebrisRead;
    /// <summary>The entry's debris body goes (ReleaseActor).</summary>
    public Action<Entry> DebrisReleased;
    /// <summary>The field's PhysX scene gravity (units/s^2, WorldService::SetGravity); a null result: the field has no PhysX
    /// scene, and a break neither flies nor changes the collision (MakePhysxActor :341). Unset: <see cref="DefaultSceneGravity"/>.</summary>
    public Func<float?> SceneGravity;

    /// <summary>The scene gravity with no field property of kind 1 (the movement's scene gravity: -40 m/s^2 in units).</summary>
    public const float DefaultSceneGravity = -4000f;

    /// <summary>FUN_140768090: a random float in [0, 1). Tests set it.</summary>
    public Func<float> Random01 = () => Random.Shared.NextSingle();
    /// <summary>GetRandomRange(2, 0): 0 or 1. Tests set it.</summary>
    public Func<int> RandomBit = () => Random.Shared.Next(2);

    /// <summary>The field's cubes (CubeMapInformationService f98): a cube entity's Transparency goes with its cube. Unset or
    /// null: no cubes.</summary>
    public Func<CubeCellMap> Cells;

    readonly Dictionary<FieldEntity, Entry> byEntity = new();

    /// <summary>The entity's Transparency (0x9004569a) as GetPropertyValue reads it now, for BGTransparencyMgr's Apply
    /// (bgtransparencymgr.cpp:499); null: not a registered vibrate object (its map value stands).</summary>
    public bool? TransparencyOf(FieldEntity e) => e != null && byEntity.TryGetValue(e, out var entry) ? Transparency(entry) : null;

    /// <summary>The entry's Transparency now: a cube entity's set on its cube (kept and restored across the cube's away
    /// timer, <see cref="CubeCellMap.TransparencySet"/>), else the entry's.</summary>
    internal bool Transparency(Entry e)
    {
        var cells = Cells?.Invoke();
        if (cells != null && CubeKey(e, cells) is { } key && cells.TransparencySet(key) is { } set) return set;
        return e.TransparencyNow;
    }

    /// <summary>The vibrator's SetCachedBoolProperty(0x9004569a) on its entity (entityvibrator.cpp:170, :263, :586).</summary>
    internal void SetTransparency(Entry e, bool value)
    {
        e.TransparencyNow = value;
        var cells = Cells?.Invoke();
        if (cells != null && CubeKey(e, cells) is { } key) cells.SetTransparency(key, value);
    }

    static int? CubeKey(Entry e, CubeCellMap cells)
    {
        if (!RainCubeHeights.IsCubeEntity(e, cells)) return null;
        var (x, y, z) = RainCubeHeights.Cell(e.Position);
        return CubeCell.Key(x, y, z);
    }

    public int Count => byName.Count;
    public int Running => running.Count;

    /// <summary>The m_5e8 entry of the key (the map's Lookup: the name as sent, against the lowercase keys).</summary>
    public Entry Find(string name) => name != null && byName.TryGetValue(name, out var e) ? e : null;

    public Vibrator VibratorOf(Entry e) => e != null && running.TryGetValue(e, out var v) ? v : null;

    /// <summary>FUN_1410b25a0's skip (cubemapinformationservice_1.cpp:92-95): the cube at the cell belongs to an entity whose
    /// vibrator (FindVibrator) is broken (FUN_1411cd550). The cube's entity is the vibrate object that makes that cell's cube
    /// (<see cref="RainCubeHeights.IsCubeEntity"/>).</summary>
    public bool BrokenCubeAt(int x, int y, int z, CubeCellMap cells)
    {
        foreach (var (e, v) in running)
        {
            if (!v.Broken) continue;
            if (RainCubeHeights.Cell(e.Position) != (x, y, z)) continue;
            if (RainCubeHeights.IsCubeEntity(e, cells)) return true;
        }
        return false;
    }

    /// <summary>The entries in key order, as the tag pass walks m_5e8 (a CRBMap keyed by the lowercase name: ordinal order).</summary>
    public IReadOnlyList<Entry> Sorted
    {
        get
        {
            if (sortedDirty)
            {
                sorted.Clear();
                sorted.AddRange(byName.Values);
                sortedDirty = false;
            }
            return sorted;
        }
    }

    /// <summary>The registry's test of an entity (worldservice_1.cpp:6826-6829): the model, Enabled read true and a size
    /// other than zero.</summary>
    public static bool Registers(FieldEntity e) =>
        e.HasMixin(Model) && e.Get("Enabled") != null && e.Bool("Enabled") && e.Get("ShapeDimensions") != null
        && e.Vector("ShapeDimensions") is var s && !(s.X == 0 && s.Y == 0 && s.Z == 0);

    /// <summary>The field load's loop (worldservice_1.cpp:6819-6866). Returns the entries; the packets held since
    /// <see cref="Clear"/> are applied after.</summary>
    public int AttachField(IReadOnlyList<FieldEntity> entities, uint now)
    {
        for (int i = 0; entities != null && i < entities.Count; i++)
        {
            var e = entities[i];
            if (!Registers(e)) continue;
            string id = e.Raw?.Id;
            if (id == null) continue;
            var entry = new Entry
            {
                Name = id.ToLowerInvariant(), Entity = e, Size = e.Vector("ShapeDimensions"), Position = e.Position,
                Rotation = e.Vector("Rotation"), SkillPauseFeedback = e.Bool("SkillPauseControllFeedback"),
                HitSound = (int)e.Number("SoundMaterial"), TransparencyNow = e.Bool("Transparency"),
            };
            if (byName.TryGetValue(entry.Name, out var was)) byEntity.Remove(was.Entity);
            byName[entry.Name] = entry;
            byEntity[e] = entry;
        }
        sortedDirty = true;
        Holding = false;
        foreach (var h in held)
        {
            if (h.Packet != null) Apply(h.Packet, h.Offence, now, h.Force, h.Tags);
            else if (h.Hide) Hide(h.Name, now);
            else Show(h.Name);
        }
        held.Clear();
        return byName.Count;
    }

    readonly List<(Vibrate Packet, int? Offence, float Force, IReadOnlyDictionary<string, string> Tags, string Name, bool Hide)> held = new();

    /// <summary>Whether packets wait for <see cref="AttachField"/>: from a field enter until its entities are attached.</summary>
    public bool Holding { get; private set; }

    /// <summary>The field goes (worldservice_1.cpp:10066-10076: m_420, m_468 and m_5e8 RemoveAll). The client loads the new
    /// field before it reads the next packet; here the field loads later, so the packets that come first are held until
    /// <see cref="AttachField"/> and applied in order.</summary>
    public void Clear()
    {
        byName.Clear();
        byEntity.Clear();
        foreach (var v in running.Values) v.ReleaseDebris();   // ~CEntityVibrator, :223
        running.Clear();
        sortedDirty = true;
        held.Clear();
        Holding = true;
    }

    /// <summary>
    /// OnVibrate (@0x14172a1c0, scenestategame.cpp:5981-6012). Modes 0 and 1: the cast record is built from the skill and
    /// level (CSkillRecord::Init, which fails without them: <paramref name="brokenOffence"/> is null then, and nothing
    /// happens), its attack the packet's motion and attack index (GetBrokenOffence, skillrecord.cpp:382); then
    /// WorldService::FUN_141bc9020 (worldservice_1.cpp:5048): the named object, unless its vibrator is broken, is put back at
    /// rest and gets a new vibrator (the old one's debris body goes with it, ~CEntityVibrator :223). The record's
    /// <paramref name="brokenForce"/> (GetBrokenForce) and point (the packet's Position) start a break's flight; the motion's
    /// <paramref name="tagEffects"/> (<see cref="Attack"/>) play the effect of the object's material. The packet's model name
    /// (the client's strBone, the ctor's strModel) and flag go to the cast. Mode 2: FUN_141bc9560 (:5100), the object's
    /// NifAsset set to the model (<see cref="SetModel"/>), then its IsVisible by the flag (1 show, 2 hide).
    /// </summary>
    public Outcome Apply(Vibrate v, int? brokenOffence, uint now, float brokenForce = 0, IReadOnlyDictionary<string, string> tagEffects = null)
    {
        if (v == null) return Outcome.NotFound;
        if (Holding) { held.Add((v, brokenOffence, brokenForce, tagEffects, null, false)); return Outcome.Held; }
        if (v.Mode is 0 or 1)
        {
            if (brokenOffence is not int offence) return Outcome.NoSkill;
            var entry = Find(v.Entity);
            if (entry == null) return Outcome.NotFound;
            if (running.TryGetValue(entry, out var cur))
            {
                if (cur.Broken) return Outcome.StillBroken;
                cur.RestoreRestPose();
                cur.ReleaseDebris();
            }
            var vib = new Vibrator(this, entry, now);
            vib.Cast(unchecked((uint)v.Serial), offence, brokenForce, new Vector3(v.Position.X, v.Position.Y, v.Position.Z), v.Flag, now,
                     tagEffects, v.Bone);
            running[entry] = vib;
            return vib.Broken ? Outcome.Broke : Outcome.Shook;
        }
        if (v.Mode == 2)
        {
            var entry = Find(v.Entity);
            if (entry == null) return Outcome.NotFound;
            SetModel(entry, v.Model);
            if (v.Flag == 1) VisibleSet?.Invoke(entry, true);
            if (v.Flag == 2) VisibleSet?.Invoke(entry, false);
            return Outcome.Visibility;
        }
        return Outcome.NotFound;
    }

    /// <summary>OnHideVibrate (@0x14172a7b0) -> FUN_141bc92e0 (worldservice_1.cpp:5067): the running vibrator back at rest, a
    /// new one (FUN_1411cd570 alone) and its StartFall.</summary>
    public Outcome Hide(string name, uint now)
    {
        if (Holding) { held.Add((null, null, 0, null, name, true)); return Outcome.Held; }
        var entry = Find(name);
        if (entry == null) return Outcome.NotFound;
        if (running.TryGetValue(entry, out var cur)) { cur.RestoreRestPose(); cur.ReleaseDebris(); }
        var vib = new Vibrator(this, entry, now);
        vib.StartFall();
        running[entry] = vib;
        return Outcome.Hidden;
    }

    /// <summary>OnShowVibrate (@0x14172a850) -> FUN_141bc9480 (worldservice_1.cpp:5083): the running vibrator's hold ends.</summary>
    public Outcome Show(string name)
    {
        if (Holding) { held.Add((null, null, 0, null, name, false)); return Outcome.Held; }
        var entry = Find(name);
        if (entry == null) return Outcome.NotFound;
        if (!running.TryGetValue(entry, out var cur)) return Outcome.NotRunning;
        cur.Release();
        return Outcome.Shown;
    }

    /// <summary>The world tick's m_468 loop (worldservice_1.cpp:9243-9250): each vibrator's Update, the finished ones dropped.
    /// Nothing runs with no vibrator.</summary>
    public void Update(uint now)
    {
        if (running.Count == 0) return;
        foreach (var (e, v) in running)
            if (!v.Update(now)) { v.ReleaseDebris(); done.Add(e); }
        foreach (var e in done) running.Remove(e);
        done.Clear();
    }
}
