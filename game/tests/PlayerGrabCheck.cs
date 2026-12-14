using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/player_grab.tscn) of the own pc's StateGrabTarget (0x2b, PlayerGrab.cs) on a grabber's
/// node given by <see cref="Player.GrabLookup"/>:
/// - a grab puts the pc on the node's position (feet, MS2 axes to Godot) with the node's Z rotation, plays STUN, takes no
///   hits and the move keys do not move it; it follows the node when the node moves;
/// - the sync records in the grab carry state 0x2b, the grabber (Flag1) and the node (Flag.Animation);
/// - SkillDamage mode 7 of another grabber does not let it go, its own grabber's does (StateIdle) with the entry direction
///   back;
/// - a grabber that dies drops the pc into StateFall;
/// - a server state running on the body's Idle takes hits by its own m_n14: StateStun none, StateTalk yes;
/// - a grab in the own cast ends the cast (vfunc_59(0x2b) leaves StateSkill) and plays STUN.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class PlayerGrabCheck : Node3D
{
    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    readonly List<StateSync> sent = new();
    Player pc;
    MethodInfo step;
    int frames;
    HoldTarget target;
    const int Grabber = 9001;
    const string Node = "Bip01 Head";
    const float Dt = 1f / 60;

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        var sb = new StaticBody3D { Position = new Vector3(0, -50, 0) };
        sb.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(4000, 100, 4000) } });
        AddChild(sb);
        var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs);
        pc = Player.Create(visual, anim, faceGrids);
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = true;
        pc.Live = true;
        pc.BoundsMin = new Vector3(-2000, -2000, -1000);
        pc.BoundsMax = new Vector3(2000, 2000, 1000);
        pc.StateSyncOut += list => { foreach (var (r, _) in list) sent.Add(r); };
        pc.GrabLookup = (id, node) => id == Grabber && node == Node ? target : default;
        pc.GlobalPosition = new Vector3(0, 5, 0);
        step = typeof(Player).GetMethod("Step", BindingFlags.Instance | BindingFlags.NonPublic);
    }

    void Steps(int n)
    {
        for (int i = 0; i < n; i++) { step.Invoke(pc, new object[] { (double)Dt }); pc.Anim.Advance(Dt); }
    }

    void Expect(bool ok, string what) { if (!ok) fails.Add(what); }

    /// <summary>A node's world rotation <paramref name="b"/> (client axes, its columns the node's MS2 axes) as a hold target's
    /// rows m[i][j].</summary>
    internal static void Rows(Basis b, out System.Numerics.Vector3 r0, out System.Numerics.Vector3 r1, out System.Numerics.Vector3 r2)
    {
        r0 = new(b.Column0.X, b.Column1.X, b.Column2.X);
        r1 = new(b.Column0.Y, b.Column1.Y, b.Column2.Y);
        r2 = new(b.Column0.Z, b.Column1.Z, b.Column2.Z);
    }

    /// <summary>A rotation about the client's Z axis whose row 0 is (0, 1, 0): EulerZ pi/2, the body's yaw -90.</summary>
    internal static readonly Basis YawOnly = new(new Vector3(0, 0, 1), -Mathf.Pi / 2);
    /// <summary>A node tilted 0.5 rad about its x axis under a 0.7 rad turn about Z: unique Euler angles.</summary>
    internal static readonly Basis Tilted = new Basis(new Vector3(0, 0, 1), 0.7f) * new Basis(new Vector3(1, 0, 0), 0.5f);
    /// <summary>A node turned 90 degrees about its y axis: row 0's z is 1, the angles are not unique.</summary>
    internal static readonly Basis Steep = new(new Vector3(0, 1, 0), Mathf.Pi / 2);

    /// <summary>Null when the body has the node's whole rotation (vfunc_21 with all three angles): its Godot right (x) and
    /// up (y) axes are the node's MS2 x and z axes in Godot axes.</summary>
    internal static string TurnMismatch(Node3D visual, Basis b)
    {
        var g = visual.GlobalBasis.Orthonormalized();
        static Vector3 G(Vector3 v) => new(v.X, v.Z, -v.Y);
        bool ok = g.Column0.DistanceTo(G(b.Column0)) < 0.01f && g.Column1.DistanceTo(G(b.Column2)) < 0.01f;
        return ok ? null : $"right {g.Column0} want {G(b.Column0)}, up {g.Column1} want {G(b.Column2)}";
    }

    /// <summary>The body stands up (no x / z rotation).</summary>
    internal static bool Upright(Node3D visual) => visual.GlobalBasis.Orthonormalized().Column1.DistanceTo(Vector3.Up) < 0.01f;

    public override void _Process(double delta)
    {
        if (++frames != 5) return;
        try { HoldAndRelease(); GrabberDies(); GrabEndsTheCast(); }
        catch (System.Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        SetProcess(false);
        GD.Print($"player grab: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void HoldAndRelease()
    {
        Steps(30);
        // a server state that runs on the body's Idle answers with its own m_n14: StateStun (0x12) 0, StateTalk (0x16) 1
        Expect(pc.StateTakesHits, "the idle pc on land takes no hits");
        pc.ServerState = () => 0x12;
        Expect(!pc.StateTakesHits, "a stunned pc takes hits (StateStun m_n14 0)");
        pc.ServerState = () => 0x16;
        Expect(pc.StateTakesHits, "a talking pc takes no hits (StateTalk m_n14 1)");
        pc.ServerState = () => 0;
        Expect(pc.StateTakesHits, "the idle pc on land takes no hits once the server state is left");
        pc.ServerState = null;
        float entry = pc.Visual.RotationDegrees.Y;
        target = new HoldTarget
        {
            Kind = HoldKind.Npc, NpcId = 21421218, HasNode = true,
            NodePosition = new System.Numerics.Vector3(100f, 200f, 70f),
        };
        Rows(YawOnly, out target.NodeRow0, out target.NodeRow1, out target.NodeRow2);
        float yaw = RemotePcStates.EulerZ(target.NodeRow0, out float z) ? z * -57.2957764f : 0f;
        sent.Clear();
        pc.GrabOn(Grabber, Node);
        pc.Input2 = new Vector2(0, 1);
        Steps(30);
        pc.Input2 = Vector2.Zero;
        var want = new Vector3(100f, 70f, -200f);
        Expect(pc.State == Player.MoveState.Grab && pc.GrabTargetId == Grabber, $"grab: state {pc.State}, grabber {pc.GrabTargetId}");
        Expect(pc.ClientStateId == 0x2b, $"client state {pc.ClientStateId:x}");
        Expect(!pc.StateTakesHits, "a grabbed pc takes hits (StateGrabTarget m_n14 0)");
        Expect(pc.GlobalPosition.DistanceTo(want) < 0.01f, $"node: at {pc.GlobalPosition}, want {want}");
        Expect(Mathf.Abs(Mathf.Wrap(pc.Visual.RotationDegrees.Y - yaw, -180f, 180f)) < 0.5f, $"node rotation {pc.Visual.RotationDegrees.Y:0.#}, want {yaw:0.#}");
        string stun = pc.Anims?.Name(ActionAnims.Act.Stun, pc.WeaponPrefix);
        Expect(stun != null && pc.CurrentAnim == stun, $"animation '{pc.CurrentAnim}', want '{stun}'");
        var grabs = sent.FindAll(r => r.State == 0x2b);
        Expect(grabs.Count > 0, $"grab sync states: {string.Join(",", sent.ConvertAll(r => r.State))}");
        foreach (var r in grabs)
        {
            bool ok = r.Flags.HasFlag(StateSync.Flag.Flag1) && r.Flag1Value == Grabber
                && r.Flags.HasFlag(StateSync.Flag.Animation) && r.AnimationName == Node;
            if (!ok) { fails.Add($"grab record: flags {r.Flags} grabber {r.Flag1Value} node '{r.AnimationName}'"); break; }
        }
        target.NodePosition = new System.Numerics.Vector3(130f, 200f, 90f);   // the grabber's node moves
        Steps(1);
        var moved = new Vector3(130f, 90f, -200f);
        Expect(pc.GlobalPosition.DistanceTo(moved) < 0.01f, $"node moved: at {pc.GlobalPosition}, want {moved}");
        Expect(TurnMismatch(pc.Visual, YawOnly) == null, $"yaw-only node: {TurnMismatch(pc.Visual, YawOnly)}");
        // the node tilts: the body takes its x angle too (statedatagrabtarget.cpp:134-139), then keeps it while the angles
        // of a steep node are not unique
        Rows(Tilted, out target.NodeRow0, out target.NodeRow1, out target.NodeRow2);
        Steps(1);
        Expect(TurnMismatch(pc.Visual, Tilted) == null, $"tilted node: {TurnMismatch(pc.Visual, Tilted)}");
        Rows(Steep, out target.NodeRow0, out target.NodeRow1, out target.NodeRow2);
        Steps(1);
        Expect(TurnMismatch(pc.Visual, Tilted) == null, $"steep node keeps the last rotation: {TurnMismatch(pc.Visual, Tilted)}");
        Expect(!pc.GrabRelease(Grabber + 1) && pc.State == Player.MoveState.Grab, $"another grabber's mode 7: {pc.State}");
        Expect(pc.GrabRelease(Grabber), "the grabber's mode 7 did not release");
        Expect(pc.State == Player.MoveState.Idle && pc.GrabTargetId == 0, $"released: {pc.State}");
        Steps(5);
        Expect(pc.State != Player.MoveState.Grab, $"after the release: {pc.State}");
        Expect(Mathf.Abs(Mathf.Wrap(pc.Visual.RotationDegrees.Y - entry, -180f, 180f)) < 0.5f, $"exit direction {pc.Visual.RotationDegrees.Y:0.#}, entry {entry:0.#}");
        Expect(Upright(pc.Visual), $"exit: the body still tilted, up {pc.Visual.GlobalBasis.Orthonormalized().Column1}");
        GD.Print($"player grab: at {want} yaw {yaw:0.#}, {grabs.Count} grab records, after the release {pc.State}");
        Steps(90);
    }

    void GrabberDies()
    {
        target.Dead = false;
        pc.GrabOn(Grabber, Node);
        Steps(2);
        Expect(pc.State == Player.MoveState.Grab, $"second grab: {pc.State}");
        target.Dead = true;
        Steps(1);
        Expect(pc.State == Player.MoveState.Fall, $"the grabber died: {pc.State}, want Fall");
        Steps(120);
        Expect(pc.State != Player.MoveState.Grab && pc.State != Player.MoveState.Fall, $"after the fall: {pc.State}");
    }

    static readonly CastMove StandCast = new(0, 0, 0, 0, 0, false, false, default);

    void GrabEndsTheCast()
    {
        target.Dead = false;
        Expect(pc.PlaySkillSequence("attack_01_a", 1f, StandCast, 0f), "attack_01_a did not play");
        Steps(2);
        Expect(pc.ClientStateId == 0x10, $"cast: client state {pc.ClientStateId:x}");
        pc.GrabOn(Grabber, Node);
        Steps(2);
        Expect(pc.SkillSequence == null && pc.ClientStateId == 0x2b, $"grab in a cast: sequence '{pc.SkillSequence}', client state {pc.ClientStateId:x}");
        string stun = pc.Anims?.Name(ActionAnims.Act.Stun, pc.WeaponPrefix);
        Expect(stun != null && pc.CurrentAnim == stun, $"grab in a cast: animation '{pc.CurrentAnim}', want '{stun}'");
        Expect(pc.GrabRelease(Grabber), "grab in a cast: the release");
    }
}
