using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Ui.Guide;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/player_mount_state.tscn) of the states the own pc is given while riding. MyPC in StateRide
/// hands every vfunc_59 to its ridee (PCBase::vfunc_59, pcbase.cpp:1107-1110), whose ChangeState takes only the ids Ridee
/// registers (ridee.cpp:365-374, statemanager.cpp:295):
/// - the hit 0xd (also forced), the death 0xc, the revival 0x18, the hold 0x20, the fall damage 0x1f and the dash 0x14
///   leave the mount (the one body) in its state, the rider on its riding pose and still mounted;
/// - the trigger emotion 0x35 enters on the mount: a name the mount's kfm has plays on the mount (stateemotionidle.cpp:410-414
///   with m_pOwner the ridee) and the rider keeps StateRide's pose for 0x35 (rideAniPC); the list's end goes back to idle;
/// - a name the mount's kfm lacks plays nothing new: the mount's playing sequence's end (END_OF_SEQUENCE for every sequence,
///   animationcallbackmanager.cpp:163-164; statemanager.cpp:510-514) moves 0x35 on to idle, still mounted.
/// The mount is the first riding row (in id order) with a kfm that has the JUMP_LAND action. Quits with 0 when all hold.
/// </summary>
public partial class PlayerMountStateCheck : Node3D
{
    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    Player pc;
    MethodInfo step;
    PackSet packs;
    ModelBuilder builder;
    int frames;
    const float Dt = 1f / 60;

    public override void _Ready()
    {
        packs = PackSet.Shared(Settings.DataDir);
        builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        var sb = new StaticBody3D { Position = new Vector3(0, -50, 0) };
        sb.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(4000, 100, 4000) } });
        AddChild(sb);
        // 3-cube climbable wall at z = -300 (center at z = -375, x = 0, y = 0..450) for mounted auto-climb test
        var wallCubes = new CubeGrid();
        for (int i = 0; i < 3; i++)
        {
            var bottom = new Vector3(0, i * MoveConfig.CubeSize, -375);
            var wb = new StaticBody3D { Position = bottom + new Vector3(0, MoveConfig.CubeSize / 2f, 0) };
            wb.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(MoveConfig.CubeSize, MoveConfig.CubeSize, MoveConfig.CubeSize) } });
            AddChild(wb);
            var ms2 = CubeGrid.Ms2(bottom);
            wallCubes.Cells.AddMapCube(CubeGrid.Key(ms2), new System.Numerics.Vector3(ms2.X, ms2.Y, ms2.Z));
        }
        var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs);
        pc = Player.Create(visual, anim, faceGrids);
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        pc.Cubes = wallCubes;
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = true;
        pc.Live = true;
        pc.BoundsMin = new Vector3(-2000, -2000, -1000);
        pc.BoundsMax = new Vector3(2000, 2000, 1000);
        pc.GlobalPosition = new Vector3(0, 5, 0);
        step = typeof(Player).GetMethod("Step", BindingFlags.Instance | BindingFlags.NonPublic);
    }

    void Steps(int n)
    {
        for (int i = 0; i < n; i++)
        {
            step.Invoke(pc, new object[] { (double)Dt });
            pc.Anim.Advance(Dt);
            pc.Mount?.Anim?.Advance(Dt);
        }
    }

    void Expect(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _Process(double delta)
    {
        if (++frames != 5) return;
        try { MountedStates(); }
        catch (System.Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        SetProcess(false);
        GD.Print($"player mount state: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    Mount FindMount()
    {
        var ids = packs.List("Xml").Where(e => e.StartsWith("riding/") && e.Count(c => c == '/') == 1 && e.EndsWith(".xml"))
            .Select(e => int.TryParse(e[7..^4], out var id) ? id : -1).Where(id => id > 0).OrderBy(id => id);
        foreach (int rid in ids)
        {
            RideData d;
            try { d = RideData.Load(packs, rid); } catch (System.Exception) { continue; }
            if (d == null || string.IsNullOrEmpty(d.Kfm) || d.HideRider) continue;
            Mount m;
            try { m = Mount.Load(packs, builder, rid); } catch (System.IO.FileNotFoundException) { continue; }
            if (m.Key("JUMP_LAND") != null && m.Key("IDLE") != null) return m;
        }
        return null;
    }

    void MountedStates()
    {
        var m = FindMount();
        Expect(m != null, "no riding row with a kfm that has IDLE and JUMP_LAND");
        if (m == null) return;
        pc.RideOn(m);
        Steps(20);
        string riderIdle = pc.CurrentAnim, mountIdle = m.Current;
        Expect(pc.State == Player.MoveState.Idle && pc.RideeStateIds.State == 1, $"mounted: state {pc.State}, ridee {pc.RideeStateIds.State:x}");

        void Refused(string what, System.Action give)
        {
            give();
            Steps(3);
            Expect(pc.Mount == m && pc.State == Player.MoveState.Idle && pc.RideeStateIds.State == 1,
                $"{what}: the mount took it (state {pc.State}, ridee {pc.RideeStateIds.State:x}, mounted {pc.Mount == m})");
            Expect(pc.CurrentAnim == riderIdle && m.Current == mountIdle, $"{what}: rider {pc.CurrentAnim} (want {riderIdle}), mount {m.Current} (want {mountIdle})");
        }
        Refused("hit 0xd", () => pc.EnterHit(new Ms2.Ui.Skills.StateHitData(), false));
        Refused("hit 0xd forced", () => pc.EnterHit(new Ms2.Ui.Skills.StateHitData { Duration = 0.5f }, true));
        Refused("death 0xc", () => pc.EnterDead(false, 1));
        Refused("revival 0x18", () => pc.EnterRevival());
        Refused("hold 0x20", () => pc.HoldOn(1, ""));
        Refused("fall damage 0x1f", () => pc.EnterFallDamage());
        Refused("dash 0x14", () => pc.StartDash());

        // a trigger emotion with a name the mount's kfm has: it plays on the mount, the rider keeps its riding pose
        string land = m.Key("JUMP_LAND");
        string riderPose = pc.Anims.Sequence(Ms2.Net.Replay.StateRideAnim.For(0x35, 0, m.Data.Rider, false));
        pc.EnterTriggerEmotion(new TriggerEmotionData(new[] { land }, 0, 0, 0, false));
        Steps(2);
        Expect(pc.State == Player.MoveState.TriggerEmotion && pc.RideeStateIds.State == 0x35, $"emotion: state {pc.State}, ridee {pc.RideeStateIds.State:x}");
        Expect(m.Current == land && m.Anim.CurrentAnimation == land, $"emotion: the mount plays {m.Anim.CurrentAnimation} ({m.Current}), want {land}");
        Expect(riderPose != null && pc.CurrentAnim == riderPose, $"emotion: the rider plays {pc.CurrentAnim}, want its riding pose {riderPose}");
        Expect(pc.Anim.CurrentAnimation != land, "emotion: the rider plays the mount's name");
        Steps((int)(m.Length(land) / Dt) + 30);
        Expect(pc.State == Player.MoveState.Idle && pc.RideeStateIds.State == 1 && m.Current == mountIdle,
            $"emotion end: state {pc.State}, ridee {pc.RideeStateIds.State:x}, mount {m.Current} (want {mountIdle})");

        // a name the kfm lacks: nothing new plays; the mount's playing sequence's end moves the state on to idle
        pc.EnterTriggerEmotion(new TriggerEmotionData(new[] { "Emotion_Hello_A" }, 0, 0, 0, false));
        Steps(2);
        Expect(pc.State == Player.MoveState.TriggerEmotion && pc.RideeStateIds.State == 0x35, $"no name: state {pc.State}, ridee {pc.RideeStateIds.State:x}");
        Expect(m.Current == mountIdle && pc.CurrentAnim == riderPose, $"no name: mount {m.Current} (want {mountIdle}), rider {pc.CurrentAnim} (want {riderPose})");
        Steps((int)(m.Length(mountIdle) / Dt) + 30);
        Expect(pc.State == Player.MoveState.Idle && pc.RideeStateIds.State == 1 && m.Current == mountIdle,
            $"no name end: state {pc.State}, ridee {pc.RideeStateIds.State:x}, mount {m.Current} (want {mountIdle})");
        Expect(pc.Mount == m, "no name: rode off");
        GD.Print($"player mount state: riding {m.Data.Id}, 7 refused states kept {mountIdle} / {riderIdle}; emotion {land} on the mount, rider {riderPose}");
        MountGaitSpeeds(m);
        pc.RideOff();
        MountAutoDismountClimb();
        DismountEntity();
        ZeroDirection();
    }

    /// <summary>PCBase::vfunc_121 (@gms pcbase.cpp:3764-3772): off the mount the rider's hit report names what the mount stands on.</summary>
    void DismountEntity()
    {
        var bodies = new FieldBodies();
        AddChild(bodies);
        foreach (float x in new[] { 1000f, 1400f })
            bodies.Add(bodies.Create(1, 0, 0), new BoxShape3D { Size = new Vector3(200, 100, 200) }, new Transform3D(Basis.Identity, new Vector3(x, 50, 0)),
                new ShapeTag("", Cell: ShapeTag.CellOf(x, 0, 60)));
        var owner = typeof(Player).GetField("hitOwner", BindingFlags.Instance | BindingFlags.NonPublic);
        var sub = typeof(Player).GetFields(BindingFlags.Instance | BindingFlags.NonPublic).First(f => f.Name == "hitSub");
        (ulong, object) Named() => ((ulong)owner.GetValue(pc), sub.GetValue(pc));   // the shape's body node and its number in it
        (ulong, object) On(float x)
        {
            pc.GlobalPosition = new Vector3(x, 105, 0);
            pc.ResetMotion();
            Steps(20);
            return Named();
        }
        pc.Input2 = Vector2.Zero;
        var first = On(1000);
        pc.RideOn(FindMount());
        var mounted = On(1400);
        pc.RideOff();
        var off = Named();
        Expect(first.Item1 != 0 && mounted.Item1 != 0 && !first.Equals(mounted), $"dismount: the boxes name no two entities ({first}, {mounted} at {pc.GlobalPosition}, {pc.State})");
        Expect(off.Equals(mounted), $"dismount: the report names {off}, want the mount's box {mounted}");
        Steps(5);
        Expect(Named().Equals(mounted) && pc.State == Player.MoveState.Idle, $"dismount: later {Named()}, state {pc.State}");
    }

    /// <summary>PCBase::FUN_14166d8e0: a zero direction keeps the facing in the Korean client; in the global one the pc faces away
    /// from the camera at once (UpdateTargetYaw without the zero test).</summary>
    void ZeroDirection()
    {
        bool was = pc.Gms2Data;
        foreach (float camera in new[] { 0f, 1f, -2.5f })
        {
            pc.CameraYaw = camera;
            var away = pc.WorldDir(new Vector2(0, 1));
            foreach (bool global in new[] { false, true })
            {
                pc.Gms2Data = global;
                pc.Face(new Vector3(0.6f, 0, 0.8f));
                float side = pc.FacingRotZ;
                pc.Face(Vector3.Zero);
                float want = global ? Mathf.RadToDeg(Mathf.Atan2(away.X, away.Z)) : side;
                Expect(Mathf.Abs(Mathf.Wrap(pc.FacingRotZ - want, -180f, 180f)) < 0.01f && Mathf.Abs(Mathf.Wrap(pc.TargetRotZ - want, -180f, 180f)) < 0.01f,
                    $"zero direction, global {global}, camera {camera}: facing {pc.FacingRotZ}, target {pc.TargetRotZ}, want {want}");
            }
        }
        pc.Gms2Data = was;
        pc.CameraYaw = 0;
    }

    /// <summary>
    /// StateWalk::vfunc_9 (@0x141800580, statewalk.cpp:356-372) on a Ridee: mount animation playback speed scales with
    /// movement speed buffs, slows, and walk gait (Ridee::vfunc_115 -> PC::vfunc_115, ridee.cpp:862-865).
    /// </summary>
    void MountGaitSpeeds(Mount m)
    {
        static long[] MountStatRow(long mountSpeed)
        {
            var row = new long[Ms2.Net.Replay.MoveSpeedRate.StatCount];
            row[Ms2.Net.Replay.MoveSpeedRate.MovementSpeedStat] = 100;
            row[Ms2.Net.Replay.MoveSpeedRate.MountSpeedStat] = mountSpeed;
            row[Ms2.Net.Replay.MoveSpeedRate.JumpHeightStat] = 100;
            return row;
        }
        float run = m.Data.RunSpeed * 100f, walk = m.Data.WalkSpeed * 100f;
        pc.MoveSpeed.Apply(MountStatRow(100));
        pc.WalkMode = false;
        pc.Input2 = new Vector2(0, 1);
        Steps(5);
        double normalSpeed = m.Anim.GetPlayingSpeed();
        float wantNormal = Ms2.Net.Replay.OwnMoveSpeed.MountWalkGait(run, run, walk, 1f, false, false, out _);
        Expect(pc.State == Player.MoveState.Walk && Mathf.Abs((float)normalSpeed - wantNormal) < 0.02f,
            $"mount gait 100%: state {pc.State}, playing {normalSpeed:F3}, want {wantNormal:F3}");

        // 150% mount speed buff
        pc.MoveSpeed.Apply(MountStatRow(150));
        Steps(3);
        double buffSpeed = m.Anim.GetPlayingSpeed();
        float wantBuff = Ms2.Net.Replay.OwnMoveSpeed.MountWalkGait(run * 1.5f, run, walk, 1f, false, false, out _);
        Expect(Mathf.Abs((float)buffSpeed - wantBuff) < 0.02f,
            $"mount gait 150%: playing {buffSpeed:F3}, want {wantBuff:F3}");

        // 60% mount speed slow
        pc.MoveSpeed.Apply(MountStatRow(60));
        Steps(3);
        double slowSpeed = m.Anim.GetPlayingSpeed();
        float wantSlow = Ms2.Net.Replay.OwnMoveSpeed.MountWalkGait(run * 0.6f, run, walk, 1f, false, false, out _);
        Expect(Mathf.Abs((float)slowSpeed - wantSlow) < 0.02f,
            $"mount gait 60%: playing {slowSpeed:F3}, want {wantSlow:F3}");

        // WalkMode with 50% mount speed slow (effective = 0.5 * walk)
        pc.MoveSpeed.Apply(MountStatRow(50));
        pc.WalkMode = true;
        Steps(3);
        double walkSlowSpeed = m.Anim.GetPlayingSpeed();
        float wantWalkSlow = Ms2.Net.Replay.OwnMoveSpeed.MountWalkGait(walk * 0.5f, run, walk, 1f, true, false, out _);
        Expect(Mathf.Abs((float)walkSlowSpeed - wantWalkSlow) < 0.02f,
            $"mount gait walk+50%: playing {walkSlowSpeed:F3}, want {wantWalkSlow:F3}");

        GD.Print($"player mount gait: 100%={normalSpeed:F3} (want {wantNormal:F3}), 150%={buffSpeed:F3} (want {wantBuff:F3}), 60%={slowSpeed:F3} (want {wantSlow:F3}), walk50%={walkSlowSpeed:F3} (want {wantWalkSlow:F3})");

        // StateSwim::vfunc_9 (stateswim.cpp:228-259): speed change while swimming on a mount must NOT restart the clip
        // (Anim.Seek(0) must not reset mid-clip position), and walkSpeedRate must not be mutated by Swim.
        // Mark the mount as a water-runner (Type = 1) so StateSwim plays RUN (which exists on 20910001).
        int savedType = m.Data.Type;
        m.Data.Type = 1;
        pc.Input2 = new Vector2(1, 0);
        pc.WalkMode = false;
        pc.MoveSpeed.Apply(MountStatRow(100));
        typeof(Player).GetField("hitGroup", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(pc, MoveConfig.WaterGroup);
        typeof(Player).GetMethod("Enter", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(pc, new object[] { Player.MoveState.Swim });
        Steps(1);
        m.Anim.Seek(0.25, true);
        float walkRateBeforeSwim = (float)typeof(Player).GetField("walkSpeedRate", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(pc);
        pc.MoveSpeed.Apply(MountStatRow(150));
        typeof(Player).GetMethod("MountStateAnimation", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(pc, new object[] { m });
        double posAfterSpeedChange = m.Anim.CurrentAnimationPosition;
        float walkRateAfterSwim = (float)typeof(Player).GetField("walkSpeedRate", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(pc);
        m.Data.Type = savedType;
        Expect(posAfterSpeedChange > 0.20,
            $"mount swim speed change must not restart clip: pos={posAfterSpeedChange:F3}, want >= 0.20");
        Expect(Mathf.IsEqualApprox(walkRateAfterSwim, walkRateBeforeSwim),
            $"mount swim must not mutate walkSpeedRate: before={walkRateBeforeSwim:F3} after={walkRateAfterSwim:F3}");
        typeof(Player).GetField("hitGroup", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(pc, -1);
        pc.Input2 = Vector2.Zero;
        pc.WalkMode = false;
        pc.MoveSpeed.Apply(MountStatRow(100));
        pc.ResetMotion();
        Steps(3);
    }

    /// <summary>
    /// Mounted auto-dismount onto ladders, ropes, and climbable walls (statewalk.cpp:295-303, stateidle.cpp:249-262,
    /// statejump.cpp:229-261, statefall.cpp:180-184, mypc.cpp:3439-3445, :3522-3528).
    /// </summary>
    void MountAutoDismountClimb()
    {
        // 1. Mounted Walk into a ladder -> auto-dismounts and enters MoveState.Ladder
        var m1 = FindMount();
        pc.Climbs = new Climbables();
        pc.GlobalPosition = new Vector3(0, 5, 0);
        pc.ResetMotion();
        pc.RideOn(m1);
        Steps(5);
        pc.Climbs.All.Add(new Climbables.Climb { Name = "mount_ladder", Position = pc.GlobalPosition, YawDeg = 0, Extrude = 0, Usable = true });
        pc.Input2 = new Vector2(0, 1);
        Steps(4);
        Expect(pc.Mount == null && pc.State == Player.MoveState.Ladder,
            $"mount walk -> ladder: mounted={pc.Mount != null}, state={pc.State}, want dismounted Ladder");
        pc.Input2 = Vector2.Zero;
        pc.ResetMotion();

        // 2. Mounted Idle beside a rope with fresh Up press -> auto-dismounts and enters MoveState.Rope
        var m2 = FindMount();
        pc.Climbs = new Climbables();
        pc.GlobalPosition = new Vector3(0, 5, 0);
        pc.ResetMotion();
        pc.RideOn(m2);
        pc.Input2 = Vector2.Zero;
        Steps(5);
        pc.Climbs.All.Add(new Climbables.Climb { Name = "mount_rope", IsRope = true, Position = pc.GlobalPosition, YawDeg = 0, Extrude = 0, Usable = true });
        pc.Input2 = new Vector2(0, 1);
        Steps(2);
        Expect(pc.Mount == null && pc.State == Player.MoveState.Rope,
            $"mount idle -> rope: mounted={pc.Mount != null}, state={pc.State}, want dismounted Rope");
        pc.Input2 = Vector2.Zero;
        pc.ResetMotion();

        // 3. Mounted Jump descending against a climbable cube wall -> auto-dismounts and enters MoveState.Climb
        var m3 = FindMount();
        pc.Climbs = new Climbables();
        pc.CheckClimb = true;
        pc.GlobalPosition = new Vector3(0, 5, -265);
        pc.ResetMotion();
        pc.SetRotZ(180);
        pc.RideOn(m3);
        pc.Input2 = Vector2.Zero;
        Steps(5);
        typeof(Player).GetMethod("StartJump", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(pc, new object[] { new Vector3(0, 0, -1), true, 0x25, new Vector3(0, 0, -300) });
        pc.Input2 = new Vector2(0, 1);
        for (int i = 0; i < 45 && pc.State != Player.MoveState.Climb; i++) Steps(1);
        Expect(pc.Mount == null && pc.State == Player.MoveState.Climb,
            $"mount jump -> climb wall: mounted={pc.Mount != null}, state={pc.State}, want dismounted Climb");
        pc.Input2 = Vector2.Zero;
        pc.ResetMotion();

        // 4. Online callback path: walking mounted into a ladder sends RequestRideOffTakeLR ONCE within cooldown,
        // enters Idle, retries cleanly if the server drops mode 1 after cooldown elapses, then takes ladder on RideOff + follow-up.
        var m4 = FindMount();
        int sentCount = 0; byte sentSide = 0; int sentType = 0;
        pc.RequestRideOffTakeLR = (side, type) => { sentCount++; sentSide = side; sentType = type; return true; };
        try
        {
            pc.Climbs = new Climbables();
            pc.GlobalPosition = new Vector3(0, 5, 0);
            pc.ResetMotion();
            pc.RideOn(m4);
            pc.Input2 = new Vector2(0, 1);
            Steps(3);   // enter MoveState.Walk first
            pc.Climbs.All.Add(new Climbables.Climb { Name = "online_ladder", Position = pc.GlobalPosition, YawDeg = 0, Extrude = 0, Usable = true });
            Steps(1);
            Expect(sentCount == 1 && sentSide == 1 && sentType == Ms2.Ui.RideOff.LadderType,
                $"online mount->ladder send: count={sentCount} side={sentSide} type=0x{sentType:x}");
            Expect(pc.Mount == m4 && pc.State == Player.MoveState.Idle,
                $"online mount->ladder enters Idle on send: mounted={pc.Mount == m4} state={pc.State}");
            Steps(4);   // within 0.5s cooldown: no duplicate send, and player is not trapped in Idle
            Expect(sentCount == 1,
                $"online mount->ladder cooldown suppresses duplicate send: count={sentCount}");
            // Simulate dropped ResponseRide mode 1: wait past the 0.5s cooldown (>30 frames at 60fps), then walk into ladder again -> must retry!
            pc.Input2 = Vector2.Zero;
            Steps(35);
            pc.Climbs.All[0].Position = pc.GlobalPosition;
            pc.Input2 = new Vector2(0, 1);
            Steps(3);
            Expect(sentCount == 2,
                $"online mount->ladder retry after cooldown: count={sentCount}, want 2");
            // Simulate server ResponseRide mode 1 + RideOffTakeLR follow-up
            pc.RideOff();
            pc.TryTakeLadderOrRope(sentSide, sentType);
            Expect(pc.Mount == null && pc.State == Player.MoveState.Ladder,
                $"online mount->ladder follow-up: mounted={pc.Mount != null} state={pc.State}");
        }
        finally
        {
            pc.RequestRideOffTakeLR = null;
            pc.Input2 = Vector2.Zero;
            pc.ResetMotion();
        }

        // 5. Mounted MoveState.Fall with an active skill (StateSkill) landing beside a ladder must NOT auto-dismount
        var m5 = FindMount();
        int fallSkillSends = 0;
        pc.RequestRideOffTakeLR = (_, _) => { fallSkillSends++; return true; };
        try
        {
            pc.Climbs = new Climbables();
            pc.GlobalPosition = new Vector3(0, 5, 0);
            pc.ResetMotion();
            pc.RideOn(m5);
            Steps(10);  // settle firmly on floor (Grounded == true)
            Expect(pc.Grounded, "fall skill guard setup: expected Grounded == true before Fall");
            pc.Climbs.All.Add(new Climbables.Climb { Name = "fall_skill_ladder", Position = pc.GlobalPosition, YawDeg = 0, Extrude = 0, Usable = true });
            bool playedSkill = pc.PlaySkillSequence("Idle_A", 1f, default, 0f);
            Expect(playedSkill, "fall skill guard setup: PlaySkillSequence returned false");
            typeof(Player).GetMethod("Enter", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(pc, new object[] { Player.MoveState.Fall });
            Steps(2);
            Expect(pc.Mount == m5 && fallSkillSends == 0,
                $"mounted fall during skill must not dismount: mounted={pc.Mount == m5} sends={fallSkillSends}");
        }
        finally
        {
            pc.RequestRideOffTakeLR = null;
            pc.CancelSkillSequence();
            pc.Input2 = Vector2.Zero;
            pc.ResetMotion();
        }

        // 6. Mounted MoveState.Jump held Up (not fresh press) beside a rope must NOT auto-dismount onto the rope (pc.cpp:3196-3203);
        // a fresh Up press DOES auto-dismount onto the rope.
        var m6 = FindMount();
        pc.Climbs = new Climbables();
        pc.GlobalPosition = new Vector3(0, 5, 0);
        pc.ResetMotion();
        pc.RideOn(m6);
        pc.Input2 = new Vector2(0, 1);
        Steps(2);   // Up is already held before jump so upPressed == false during jump
        typeof(Player).GetMethod("StartJump", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(pc, new object[] { new Vector3(0, 0, -1), true, 0x25, Vector3.Zero });
        Steps(4);   // advance past 0.05s jump delay while holding Up
        pc.Climbs.All.Add(new Climbables.Climb { Name = "jump_rope", IsRope = true, Position = pc.GlobalPosition, YawDeg = 0, Extrude = 0, Usable = true });
        Steps(2);   // held Up (upPressed == false): must NOT grab rope
        Expect(pc.Mount == m6 && pc.State == Player.MoveState.Jump,
            $"mounted jump held Up must not grab rope: mounted={pc.Mount == m6} state={pc.State}");
        // Release Up for 1 frame, then fresh Up press -> MUST auto-dismount onto rope
        pc.Input2 = Vector2.Zero;
        Steps(1);
        pc.Climbs.All[0].Position = pc.GlobalPosition;
        pc.Input2 = new Vector2(0, 1);
        Steps(1);
        Expect(pc.Mount == null && pc.State == Player.MoveState.Rope,
            $"mounted jump fresh Up grabs rope: mounted={pc.Mount != null} state={pc.State}");
        pc.Input2 = Vector2.Zero;
        pc.ResetMotion();

        // 7. A refused ride off (a battle mount: the notice, nothing sent) starts the cooldown too: a held Up key at the
        // ladder asks twice in half a second and a bit, not on every frame
        var m7 = FindMount();
        int refusals = 0;
        pc.RequestRideOffTakeLR = (_, _) => { refusals++; return false; };
        try
        {
            pc.Climbs = new Climbables();
            pc.GlobalPosition = new Vector3(0, 5, 0);
            pc.ResetMotion();
            pc.RideOn(m7);
            pc.Input2 = new Vector2(0, 1);
            Steps(3);
            pc.Climbs.All.Add(new Climbables.Climb { Name = "refused_ladder", Position = pc.GlobalPosition, YawDeg = 0, Extrude = 0, Usable = true });
            for (int i = 0; i < 36; i++) { pc.Climbs.All[0].Position = pc.GlobalPosition; Steps(1); }
            Expect(pc.Mount == m7 && refusals == 2, $"refused at a ladder for 0.6 s: mounted={pc.Mount == m7} asked {refusals} times, want 2");
        }
        finally
        {
            pc.RequestRideOffTakeLR = null;
            pc.Input2 = Vector2.Zero;
            pc.RideOff();
            pc.ResetMotion();
        }

        GD.Print("player mount auto-dismount climb: walk->ladder, idle->rope, jump->wall, online send/cooldown/follow-up, fall-skill guard, jump-rope held-Up guard, refusal cooldown checked");
    }
}
