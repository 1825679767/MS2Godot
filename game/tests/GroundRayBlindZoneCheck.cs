using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Movement;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/ground_ray_blind_zone.tscn) of the down rays that CPhysXHelper::CastRay makes unlimited
/// (m_maxDist 0 = FLT_MAX, physxhelper.cpp:187-234; RayCastFixedDirection :451-470). One GodotPhysics3D segment of
/// 1,000,000 misses a ConcavePolygonShape3D face up to 10 below its origin (a face hit counts only at t &gt; CMP_EPSILON of
/// the segment, Geometry3D::segment_intersects_triangle via GodotFaceShape3D::intersect_segment; _cull_segment needs
/// d &gt; 0, so a coplanar face is never hit). A one-sided mesh floor with nothing under it sits d = 0, 2, 6.25, 9.9, 150 and
/// 250 below each caller's ray origin; every caller family must find it: Player.ProbeGround, the ladder off-check and
/// climb-down floor, Player.TopPoint, PlayerRope.RopeStep, PlayerFallReturn.GroundFallReturnEntity, Player.GroundBelow
/// (hit push), RemotePc.ProbeGround / GroundBelow / CastDown, EffectGround.Snap (both its paths) and the beauty shop's
/// ground cast. A face 0.03 above the origin is not taken. Then the real 02000166_bf steel walkway (game data) at the
/// same d, and the per-frame paths allocate 0 B per call.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class GroundRayBlindZoneCheck : Node3D
{
    const float FloorY = 1000f;
    const int FallReturnId = 7;
    const float Dt = 1f / 60f;
    static readonly float[] Depths = { 0f, 2f, 6.25f, 9.9f, 150f, 250f };
    const float Tol = 0.01f;

    readonly List<string> fails = new();
    Player pc;
    RemotePc rpc;
    Node3D stage;
    int frame;
    int phase;

    MethodInfo probeGround, ladderUpdate, topPoint, ropeStep, fallReturnEntity, remoteProbe, beautyGround;
    FieldInfo ladderField, lsubField, ropeField, rsubField, remoteGroundDistance, stepRunningField, stepBeganField;
    Type ladderEnum, ropeSubEnum;

    void Expect(bool ok, string msg)
    {
        if (!ok) fails.Add(msg);
    }

    static MethodInfo M(Type t, string name) =>
        t.GetMethod(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
        ?? throw new MissingMethodException(t.Name, name);

    static FieldInfo F(Type t, string name) =>
        t.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
        ?? throw new MissingFieldException(t.Name, name);

    public override void _Ready()
    {
        var pt = typeof(Player);
        probeGround = M(pt, "ProbeGround");
        ladderUpdate = M(pt, "LadderUpdate");
        topPoint = M(pt, "TopPoint");
        ropeStep = M(pt, "RopeStep");
        fallReturnEntity = M(pt, "GroundFallReturnEntity");
        ladderField = F(pt, "ladder");
        lsubField = F(pt, "lsub");
        stepRunningField = F(pt, "stepRunning");
        stepBeganField = F(pt, "stepBegan");
        ropeField = F(pt, "rope");
        rsubField = F(pt, "rsub");
        ladderEnum = lsubField.FieldType;
        ropeSubEnum = rsubField.FieldType;
        remoteProbe = M(typeof(RemotePc), "ProbeGround");
        remoteGroundDistance = F(typeof(RemotePc), "groundDistance");
        beautyGround = M(typeof(Field), "BeautyGround");

        stage = new Node3D { Name = "Stage" };
        AddChild(stage);
        // One-sided mesh floor (up face) at Y = FloorY, group 9 (in 0x389, 0x201 and the down ray's groups), a ground tag
        // and a fall-return cube id; nothing under it, so a miss is a miss
        var body = new StaticBody3D { CollisionLayer = 1u << 9 };
        body.SetMeta(FieldBuilder.GroupMeta, 9);
        var v0 = new Vector3(-400, FloorY, 400);
        var v1 = new Vector3(400, FloorY, 400);
        var v2 = new Vector3(400, FloorY, -400);
        var v3 = new Vector3(-400, FloorY, -400);
        var shape = new CollisionShape3D { Shape = new ConcavePolygonShape3D { Data = new[] { v0, v2, v1, v0, v3, v2 }, BackfaceCollision = false } };
        FieldBuilder.TagGround(shape, "stone");
        shape.SetMeta(FieldBuilder.FallReturnMeta, FallReturnId);
        body.AddChild(shape);
        stage.AddChild(body);

        pc = MakePlayer(stage);
        var rvis = new Node3D();
        var ranim = new AnimationPlayer();
        rvis.AddChild(ranim);
        rpc = RemotePc.Create("remote", rvis, ranim, null, MoveConfig.SceneGravity, new Vector3(2000, 5000, 0), 0f, new NxController.FaceGrids());
        stage.AddChild(rpc.Body);
        rpc.Body.GlobalPosition = new Vector3(2000, 5000, 0);
    }

    static Player MakePlayer(Node parent)
    {
        var vis = new Node3D();
        var anim = new AnimationPlayer();
        vis.AddChild(anim);
        var p = Player.Create(vis, anim, new NxController.FaceGrids());
        p.BoundsMin = new Vector3(-50000, -50000, -50000);
        p.BoundsMax = new Vector3(50000, 50000, 50000);
        p.SetProcess(false);
        p.SetPhysicsProcess(false);
        p.ScriptDriven = true;
        parent.AddChild(p);
        p.GlobalPosition = new Vector3(2000, 5000, 0);
        return p;
    }

    static System.Numerics.Vector3 Ms2(Vector3 g) => new(g.X, -g.Z, g.Y);

    public override void _PhysicsProcess(double delta)
    {
        if (++frame < 3) return;
        try
        {
            switch (phase)
            {
                case 0:
                    SyntheticFloor();
                    phase = 1;
                    frame = 0;
                    return;
                case 1:
                    // EffectGround's RayCast3D (queued by the first Snap) is in the tree now: its node path
                    foreach (float d in Depths) EffectSnap(d, "node cast");
                    AllocChecks();
                    phase = 2;
                    frame = 0;
                    BuildWalkway();
                    return;
                case 2:
                    Walkway();
                    Done(null);
                    return;
            }
        }
        catch (Exception ex)
        {
            var e = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
            Done($"{e.GetType().Name}: {e.Message}\n{e.StackTrace}");
        }
    }

    void SyntheticFloor()
    {
        foreach (float d in Depths)
        {
            float oy = FloorY + d;
            string at = $"d={d}";

            // Player.ProbeGround (PCBase::vfunc_93): GroundDistance from the feet
            PlaceAt(new Vector3(0, oy, 0));
            probeGround.Invoke(pc, null);
            Report("Player.ProbeGround", d, pc.GroundDistance, d);

            // Player.GroundBelow (HitReaction / StateHitBody push, len 0 = unlimited; and a 300 ray)
            bool hb = pc.GroundBelow(new System.Numerics.Vector3(0, 0, oy), 0f, out float hz);
            Report("Player.GroundBelow len 0", d, hb ? hz : float.NaN, FloorY);
            hb = pc.GroundBelow(new System.Numerics.Vector3(0, 0, oy), 300f, out hz);
            Report("Player.GroundBelow len 300", d, hb ? hz : float.NaN, FloorY);

            // PlayerFallReturn.GroundFallReturnEntity: the hit's fall-return cube
            PlaceAt(new Vector3(0, oy, 0));
            int fr = (int)fallReturnEntity.Invoke(pc, null);
            Expect(fr == FallReturnId, $"GroundFallReturnEntity {at}: got {fr}, want {FallReturnId}");

            // Player.TopPoint (stateladder.cpp:580-597): from feet + forward probe + 500
            var tp = (Vector3?)topPoint.Invoke(pc, new object[] { new Vector3(0, oy - 500f, 0) });
            Report("Player.TopPoint", d, tp?.Y ?? float.NaN, FloorY);

            // Ladder off-check (LadderUpdate: an unusable ladder with ground below = Fall)
            PlaceAt(new Vector3(0, oy, 0));
            ladderField.SetValue(pc, new Climbables.Climb { Name = "check", Position = new Vector3(0, oy + 100f, 0), Usable = false });
            lsubField.SetValue(pc, Enum.ToObject(ladderEnum, 0x2a));
            ladderUpdate.Invoke(pc, new object[] { Vector2.Zero, false, Dt });
            Expect(pc.State == Player.MoveState.Fall, $"ladder off-check {at}: state {pc.State}, want Fall (ground below)");

            // Ladder climb-down past the last segment (stateladder.cpp:433-463): with a hit, the landing or (base passed) a fall
            PlaceAt(new Vector3(0, oy, 0));
            ladderField.SetValue(pc, new Climbables.Climb { Name = "check", Position = new Vector3(0, oy + 100f, 0), Usable = true });
            lsubField.SetValue(pc, Enum.ToObject(ladderEnum, 0x2c));
            stepRunningField.SetValue(pc, false);
            stepBeganField.SetValue(pc, false);
            ladderUpdate.Invoke(pc, new object[] { Vector2.Zero, false, Dt });
            int lsub = Convert.ToInt32(lsubField.GetValue(pc));
            Expect(pc.State == Player.MoveState.Fall || lsub == 0x2e,
                $"ladder climb-down {at}: state {pc.State} sub 0x{lsub:x}, want the landing (0x2e) or Fall (ground below)");
            ladderField.SetValue(pc, null);

            // PlayerRope.RopeStep: an unusable rope with ground below = Drop
            PlaceAt(new Vector3(0, oy, 0));
            ropeField.SetValue(pc, new Climbables.Climb { Name = "check", IsRope = true, Position = new Vector3(0, oy + 100f, 0), Usable = false });
            rsubField.SetValue(pc, Enum.Parse(ropeSubEnum, "Idle"));
            ropeStep.Invoke(pc, new object[] { Dt });
            string rsub = rsubField.GetValue(pc).ToString();
            Expect(rsub == "Drop", $"RopeStep {at}: sub {rsub}, want Drop (ground below)");
            ropeField.SetValue(pc, null);

            // RemotePc.ProbeGround / GroundBelow / CastDown
            rpc.Body.GlobalPosition = new Vector3(0, oy, 0);
            remoteProbe.Invoke(rpc, null);
            Report("RemotePc.ProbeGround", d, (float)remoteGroundDistance.GetValue(rpc), d);
            bool rb = rpc.GroundBelow(new System.Numerics.Vector3(0, 0, oy), 0f, out float rz);
            Report("RemotePc.GroundBelow len 0", d, rb ? rz : float.NaN, FloorY);
            var cd = rpc.CastDown(new System.Numerics.Vector3(0, 0, oy), 0x389);
            Report("RemotePc.CastDown", d, cd?.Z ?? float.NaN, FloorY);
            rpc.Body.GlobalPosition = new Vector3(2000, 5000, 0);

            // EffectGround.Snap: the first call has no node cast yet (the RayQuery path)
            EffectSnap(d, "query");

            // Beauty shop ground cast (100,000 from the point)
            var bg = (System.Numerics.Vector3?)beautyGround.Invoke(null, new object[] { RayQuery.CastRay(0x201), GetWorld3D().DirectSpaceState, new System.Numerics.Vector3(0, 0, oy), pc.GetRid() });
            Report("beauty shop ground", d, bg?.Z ?? float.NaN, FloorY);
        }

        // A face 0.03 above the origin is not taken (IsAtOrBelowOrigin), and nothing under it: a miss
        PlaceAt(new Vector3(0, FloorY - 0.03f, 0));
        probeGround.Invoke(pc, null);
        Expect(pc.GroundDistance == float.MaxValue, $"Player.ProbeGround face +0.03 above: got {pc.GroundDistance}, want no hit");
        bool above = pc.GroundBelow(new System.Numerics.Vector3(0, 0, FloorY - 0.03f), 0f, out float az);
        Expect(!above, $"Player.GroundBelow face +0.03 above: hit {az}, want none");
        PlaceAt(new Vector3(2000, 5000, 0));
    }

    void EffectSnap(float d, string path)
    {
        var root = new Vector3(0, FloorY + d - EffectOnGround.RayUp, 0);
        bool hit = EffectGround.Snap(this, root, out var ground);
        // the lift over a group-9 hit is EffectOnGround.Lift's; the point is at or just over the floor
        Expect(hit && ground.Y >= FloorY - Tol && ground.Y < FloorY + EffectOnGround.RayUp,
            $"EffectGround.Snap ({path}) d={d}: hit {hit} y {ground.Y}, want on the floor at {FloorY}");
        GD.Print($"ground ray: EffectGround.Snap ({path}) d={d} hit={hit} y={ground.Y:0.###}");
    }

    void PlaceAt(Vector3 p)
    {
        pc.GlobalPosition = p;
        pc.ResetMotion();
    }

    void Report(string what, float d, float got, float want)
    {
        bool ok = !float.IsNaN(got) && MathF.Abs(got - want) < Tol;
        GD.Print($"ground ray: {what} d={d} got {(float.IsNaN(got) ? "none" : got.ToString("0.###"))} want {want:0.###}{(ok ? "" : " MISS")}");
        Expect(ok, $"{what} d={d}: got {(float.IsNaN(got) ? "no hit" : got.ToString("0.###"))}, want {want}");
    }

    // ProbeGround and the hit-push GroundBelow run each frame (PC::vfunc_53, StateHitBody); RemotePc's per remote per frame
    void AllocChecks()
    {
        var probe = (Action)Delegate.CreateDelegate(typeof(Action), pc, probeGround);
        var rprobe = (Action)Delegate.CreateDelegate(typeof(Action), rpc, remoteProbe);
        foreach (float d in new[] { 2f, 250f })
        {
            float oy = FloorY + d;
            PlaceAt(new Vector3(0, oy, 0));
            rpc.Body.GlobalPosition = new Vector3(0, oy, 0);
            var from = new System.Numerics.Vector3(0, 0, oy);
            // EffectGround.Snap on its node cast path (its RayCast3D is in the tree from phase 1 on)
            var root = new Vector3(0, oy - EffectOnGround.RayUp, 0);
            probe(); rprobe(); pc.GroundBelow(from, 0f, out _); rpc.GroundBelow(from, 0f, out _); rpc.CastDown(from, 0x389);
            EffectGround.Snap(this, root, out _);
            long a = CheckAlloc.Least(() => { for (int i = 0; i < 1000; i++) probe(); });
            long b = CheckAlloc.Least(() => { for (int i = 0; i < 1000; i++) pc.GroundBelow(from, 0f, out _); });
            long c = CheckAlloc.Least(() => { for (int i = 0; i < 1000; i++) rprobe(); });
            long e = CheckAlloc.Least(() => { for (int i = 0; i < 1000; i++) rpc.GroundBelow(from, 0f, out _); });
            long f = CheckAlloc.Least(() => { for (int i = 0; i < 1000; i++) rpc.CastDown(from, 0x389); });
            long g = CheckAlloc.Least(() => { for (int i = 0; i < 1000; i++) EffectGround.Snap(this, root, out _); });
            GD.Print($"ground ray: alloc per 1000 calls d={d}: ProbeGround {a} B, GroundBelow {b} B, RemotePc.ProbeGround {c} B, "
                + $"RemotePc.GroundBelow {e} B, RemotePc.CastDown {f} B, EffectGround.Snap (node cast) {g} B");
            Expect(a == 0 && b == 0 && c == 0 && e == 0 && f == 0 && g == 0,
                $"per-frame ground rays allocate (d={d}): {a}/{b}/{c}/{e}/{f}/{g} B per 1000 calls, want 0");
        }
        rpc.Body.GlobalPosition = new Vector3(2000, 5000, 0);
        PlaceAt(new Vector3(2000, 5000, 0));
    }

    // The real steel walkway of 02000166_bf (the #200 hideout exit), one-sided mesh, from the game data
    Node3D walkStage;
    Player walkPc;

    void BuildWalkway()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        var map = FieldMap.Load(packs, new FlatLibrary(packs), "02000166_bf");
        walkStage = new Node3D { Name = "Walkway" };
        walkStage.Position = new Vector3(0, 0, 0);
        RemoveChild(stage);
        stage.QueueFree();
        AddChild(walkStage);
        walkStage.AddChild(new FieldBuilder(packs, AssetIndex.For(packs), builder).Build(map));
        walkPc = MakePlayer(walkStage);
    }

    void Walkway()
    {
        // The walkway at the 10_to_02000208 portal, MS2 (-295, -1975): its face from a short ray (no blind zone at 40)
        var xz = new Vector3(-295f, 0f, 1975f);
        var q = RayQuery.CastRay(0x389);
        var surf = q.Nearest(GetWorld3D().DirectSpaceState, xz + new Vector3(0, 2720f, 0), xz + new Vector3(0, 2680f, 0), walkPc.GetRid(), 0x389);
        Expect(surf != null, "02000166_bf walkway: no face at 2680..2720 under (-295, -1975)");
        if (surf is not { } s) return;
        float top = s.Position.Y;
        GD.Print($"ground ray: 02000166_bf walkway face y={top:0.###} collider group {ColliderGroups.Of(s.ColliderId)}");
        foreach (float d in Depths)
        {
            walkPc.GlobalPosition = new Vector3(xz.X, top + d, xz.Z);
            walkPc.ResetMotion();
            probeGround.Invoke(walkPc, null);
            Report("02000166_bf Player.ProbeGround", d, walkPc.GroundDistance, d);
            bool hb = walkPc.GroundBelow(new System.Numerics.Vector3(xz.X, -xz.Z, top + d), 0f, out float hz);
            Report("02000166_bf Player.GroundBelow len 0", d, hb ? hz : float.NaN, top);
        }
    }

    void Done(string fail)
    {
        if (fail != null) fails.Add(fail);
        SetPhysicsProcess(false);
        bool ok = fails.Count == 0;
        GD.Print($"ground ray: {(ok ? "ok" : $"FAIL ({fails.Count})\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(ok ? 0 : 1);
    }
}
