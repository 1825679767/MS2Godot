using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2Godot.Movement;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/swim_dash.tscn) of the own pc's swim sprint, StateSwimDash (0x1c, stateswimdash.cpp), on its
/// built body over a water floor, entered as UseStateSkill enters it (<see cref="Player.StartSwimDash"/>):
/// - the entry: state 0x1c, the WATER_DASH action (vfunc_9, :167-189) and the dash effect started (FUN_1417fbec0, :221-233);
/// - the first frame moves at the swim speed, the next ones at Client::Constants SwimDashSpeed (vfunc_3, :111-127),
///   measured from the body's position;
/// - the attack key let go goes back to StateSwim at the swim speed (StateMoveSkill::vfunc_8, statemanager.cpp:696-713),
///   the skill's own key held keeps the dash (StateSwimDash::vfunc_36, :199-208), and the effect stops on the leave
///   (vfunc_5, :102-108);
/// - no move input goes to StateIdle (:155-157); off the water StateIdle (:160-162);
/// - the EP under the level's EP at the one second check goes to StateSwim with refusal 7 (FUN_1417df6a0,
///   statemanager.cpp:782-803; :114-118), and so does the skill's own use check refusing, on any frame;
/// - the server's mode 6 refusal of 0x1c goes to StateIdle (scenestategame.cpp:3440-3447, statemanager.cpp:682-685);
/// - a frame of the dash allocates nothing;
/// - the idle's sync records carry sub 7 on the water and 1 on land (the state's m_n10, mypc.cpp:2323).
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class SwimDashCheck : Node3D
{
    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    readonly List<string> events = new();
    readonly List<int> idleSubs = new();
    readonly System.Collections.Generic.List<Ms2.Net.Packets.StateSync> dashRecords = new();
    Player pc;
    MethodInfo step;
    readonly object[] stepArgs = { (double)Dt };
    int frames;
    bool attackHeld, skillKeyHeld;
    long ep = 100;
    bool ownUse = true;
    const float Dt = 1f / 60;
    const int SwimDashSkill = 20000001;
    static readonly Vector3 Water = new(0, 0, 0), Land = new(0, 0, 20000);

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        MoveConfig.LoadConstants(packs);   // the field's read of table/constants.xml, as the game runs it
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        Floor(Water, "water", true);
        Floor(Land, "grass", false);
        var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs);
        pc = Player.Create(visual, anim, faceGrids);
        pc.Gender = bodyDir == "male" ? 0 : 1;
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = true;
        pc.BoundsMin = new Vector3(-100000, -100000, -100000);
        pc.BoundsMax = new Vector3(100000, 100000, 100000);
        pc.GlobalPosition = Water + new Vector3(0, 400, 0);
        pc.AttackKeyDown = () => attackHeld;
        pc.SkillKeyHeld = id => skillKeyHeld && id == SwimDashSkill;
        pc.SkillRefused = why => events.Add($"refused {why}");
        pc.CurrentEp = () => ep;
        pc.OwnSkillUse = id => ownUse && id == SwimDashSkill;
        pc.SwimDashEffectStart += () => events.Add("effect start");
        pc.SwimDashEffectStop += () => events.Add("effect stop");
        step = typeof(Player).GetMethod("Step", BindingFlags.Instance | BindingFlags.NonPublic);
        pc.StateSyncOut += list =>
        {
            foreach (var (r, _) in list)
            {
                if (r.State == 1) idleSubs.Add(r.SubState);
                if (r.State == 0x1c) dashRecords.Add(r);
            }
        };
    }

    // a floor 12000 x 12000, its top at y 150
    void Floor(Vector3 at, string material, bool water)
    {
        var sb = new StaticBody3D { Position = at + new Vector3(0, 75, 0) };
        var cs = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(12000, 150, 12000) } };
        FieldBuilder.TagGround(cs, material);
        if (water) cs.SetMeta(FieldBuilder.KindMeta, MoveConfig.WaterGroup);
        sb.AddChild(cs);
        AddChild(sb);
    }

    void Steps(float seconds)
    {
        for (float t = 0; t < seconds - 1e-4f; t += Dt) { step.Invoke(pc, stepArgs); pc.Anim?.Advance(Dt); }
    }

    static float Flat(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();

    // the flat speed over the next seconds, in units/s
    float Speed(float seconds)
    {
        var from = pc.GlobalPosition;
        Steps(seconds);
        return Flat(pc.GlobalPosition, from) / seconds;
    }

    void Expect(bool ok, string what) { if (!ok) fails.Add(what); }

    void Where(string what) => GD.Print($"swim dash: {what}: at {pc.GlobalPosition}, {pc.State} ({pc.ClientStateId:x}), anim {pc.CurrentAnim}, water {pc.OnWater}, events [{string.Join(", ", events)}]");

    // swimming forward on the water (StateSwim), the events cleared
    void Swim()
    {
        attackHeld = skillKeyHeld = false;
        pc.Input2 = new Vector2(0, 1);
        Steps(0.3f);
        events.Clear();
    }

    void Dash()
    {
        attackHeld = true;
        pc.StartSwimDash(SwimDashSkill, 20);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (++frames != 3) return;
        SetPhysicsProcess(false);
        try { Run(); }
        catch (Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        GD.Print($"swim dash: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Run()
    {
        Steps(1.5f);
        Expect(pc.OnWater && pc.ClientStateId == 1, $"rest on the water: OnWater {pc.OnWater}, state {pc.ClientStateId:x}");
        // table/constants.xml sets SwimDashSpeed 5.4 in the KMS and the GMS2 data (the client's own default is 6.4)
        Expect(Math.Abs(MoveConfig.SwimDashSpeed - 5.4f) < 0.001f, $"SwimDashSpeed read from constants.xml: {MoveConfig.SwimDashSpeed}");
        float dashSpeed = MoveConfig.SwimDashSpeed * 100f;

        Swim();
        float swim = Speed(0.5f);
        Where($"swim at {swim:0}");
        Expect(pc.ClientStateId == 0x1b, $"swim: state {pc.ClientStateId:x}");
        Expect(Math.Abs(swim - MoveConfig.SwimSpeed) < 15, $"swim speed {swim:0}, want {MoveConfig.SwimSpeed}");

        // the entry, the first frame at the swim speed, then the dash speed
        Dash();
        Expect(pc.ClientStateId == 0x1c, $"dash: state {pc.ClientStateId:x}");
        Expect(events.Count == 1 && events[0] == "effect start", $"dash entry events: {string.Join(", ", events)}");
        var p0 = pc.GlobalPosition;
        Steps(Dt);
        float first = Flat(pc.GlobalPosition, p0) / Dt;
        float dash = Speed(0.5f);
        Where($"dash: first frame {first:0}, then {dash:0}");
        Expect(Math.Abs(first - MoveConfig.SwimSpeed) < 15, $"the dash's first frame {first:0}, want the swim speed {MoveConfig.SwimSpeed}");
        Expect(Math.Abs(dash - dashSpeed) < 20, $"dash speed {dash:0}, want {dashSpeed:0}");
        Expect(pc.ClientStateId == 0x1c && pc.CurrentAnim == pc.Anims.Name(ActionAnims.Act.WaterDash),
            $"dash animation {pc.CurrentAnim}, want {pc.Anims.Name(ActionAnims.Act.WaterDash)}");

        // a dash frame allocates nothing
        long least = long.MaxValue;
        for (int r = 0; r < 3; r++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 30; i++) { step.Invoke(pc, stepArgs); pc.Anim?.Advance(Dt); }
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Expect(pc.ClientStateId == 0x1c, $"after the allocation frames: state {pc.ClientStateId:x}");
        GD.Print($"swim dash: 30 dash frames allocate {least} B (the reflection call's own boxing included)");
        Expect(least < 30 * 64, $"30 dash frames allocate {least} B");

        // the skill's own key keeps it with the attack key up; both up go back to the swim
        attackHeld = false; skillKeyHeld = true;
        Steps(0.2f);
        Expect(pc.ClientStateId == 0x1c, $"the skill key held: state {pc.ClientStateId:x}");
        events.Clear();
        skillKeyHeld = false;
        Steps(Dt);
        Expect(pc.ClientStateId == 0x1b, $"the keys let go: state {pc.ClientStateId:x}");
        Expect(events.Contains("effect stop"), $"the leave's events: {string.Join(", ", events)}");
        float after = Speed(0.5f);
        Where($"swim after the dash at {after:0}");
        Expect(Math.Abs(after - MoveConfig.SwimSpeed) < 15, $"swim speed after the dash {after:0}");

        // no move input: StateIdle
        Swim();
        Dash();
        Steps(0.2f);
        pc.Input2 = Vector2.Zero;
        Steps(Dt);
        Where("no input");
        Expect(pc.ClientStateId == 1, $"no input: state {pc.ClientStateId:x}");
        // the idle's records on the water carry sub 7 (StateIdle::vfunc_9's MyPC branch sets m_n10 = 7 on water,
        // stateidle.cpp:300-318; the record's sub is the state's m_n10, mypc.cpp:2323), the land idle's 1
        idleSubs.Clear();
        pc.Live = true;                // the records go out only live
        Steps(1.5f);
        pc.Live = false;
        Expect(idleSubs.Count > 0 && idleSubs.All(n => n == 7), $"water idle record subs [{string.Join(", ", idleSubs)}]");

        // the dash's records carry its skill and level (StateSkillData::vfunc_1, state.cpp:2058-2063), the swim's after it none
        Swim();
        attackHeld = true;
        pc.Live = true;
        pc.StartSwimDash(SwimDashSkill, 20, 3);
        Steps(0.6f);
        pc.Live = false;
        Expect(dashRecords.Count > 0 && dashRecords.All(r => r.Flags == (Ms2.Net.Packets.StateSync.Flag.Flag1 | Ms2.Net.Packets.StateSync.Flag.Flag3)
                && r.Flag1Value == SwimDashSkill && r.Flag3Value == 3),
            $"swim dash records [{string.Join(", ", dashRecords.Select(r => $"{r.Flags} {r.Flag1Value} {r.Flag3Value}"))}], want skill {SwimDashSkill} level 3");

        // the EP under the level's at the one second check
        Swim();
        Dash();
        ep = 19;
        Steps(0.9f);
        Expect(pc.ClientStateId == 0x1c, $"before the EP check: state {pc.ClientStateId:x}");
        Steps(0.2f);
        Where("low EP");
        Expect(pc.ClientStateId == 0x1b && events.Contains("refused 7"), $"low EP: state {pc.ClientStateId:x}, events {string.Join(", ", events)}");
        ep = 100;

        // the skill's own use check (FUN_141765b80) refusing: the next frame, not only the second's tick
        Swim();
        Dash();
        Steps(0.2f);
        Expect(pc.ClientStateId == 0x1c, $"the use check passing: state {pc.ClientStateId:x}");
        ownUse = false;
        Steps(Dt * 2);
        Where("own use refused");
        Expect(pc.ClientStateId == 0x1b && events.Contains("refused 7"), $"own use refused: state {pc.ClientStateId:x}, events {string.Join(", ", events)}");
        ownUse = true;

        // the server's refusal of the dash (OnSkillUseFailed mode 6 with state 0x1c): StateIdle, the effect stopped; a
        // refusal of another state, or one after the dash ended, changes nothing
        Swim();
        Dash();
        Steps(0.2f);
        Expect(!pc.CancelRefusedState(0x10) && pc.ClientStateId == 0x1c, $"a refusal of state 10: state {pc.ClientStateId:x}");
        events.Clear();
        Expect(pc.CancelRefusedState(0x1c), "the refusal of the dash ended nothing");
        Where("refused by the server");
        Expect(pc.ClientStateId == 1 && events.Contains("effect stop"), $"refused by the server: state {pc.ClientStateId:x}, events {string.Join(", ", events)}");
        Expect(!pc.CancelRefusedState(0x1c), "a second refusal after the dash ended");

        // off the water: StateIdle
        Swim();
        Dash();
        Steps(0.2f);
        pc.GlobalPosition = Land + new Vector3(0, 152, 0);
        Steps(0.5f);
        Where("off the water");
        Expect(!pc.OnWater && pc.ClientStateId != 0x1c, $"off the water: OnWater {pc.OnWater}, state {pc.ClientStateId:x}");
        Expect(events.Contains("effect stop"), $"off the water events: {string.Join(", ", events)}");
        pc.Input2 = Vector2.Zero;
        Steps(0.3f);
        float land = Speed(0.1f);
        Expect(land < 1, $"idle on land still moves at {land:0}");
        idleSubs.Clear();
        pc.Live = true;                // the records go out only live
        Steps(1.5f);
        pc.Live = false;
        Expect(idleSubs.Count > 0 && idleSubs.All(n => n == 1), $"land idle record subs [{string.Join(", ", idleSubs)}]");

        // StateSwim / StateSwimDash ladder & rope grabs from water (stateswim.cpp:202-209, stateswimdash.cpp:143-150)
        SwimLadderAndRope();
    }

    void SwimLadderAndRope()
    {
        void PlaceOnWater()
        {
            attackHeld = skillKeyHeld = false;
            pc.Climbs = new Climbables();
            pc.GlobalPosition = Water + new Vector3(0, 155, 0);
            pc.ResetMotion();
            pc.Input2 = Vector2.Zero;
            Steps(0.25f);
            // Swim sideways first (input.Y == 0) so the next step's Up/Down is a fresh press while in MoveState.Swim
            pc.Input2 = new Vector2(1, 0);
            Steps(Dt * 2);
        }

        // 1. MoveState.Swim -> Ladder up (side 1)
        PlaceOnWater();
        Expect(pc.OnWater && pc.State == Player.MoveState.Swim, $"swim ladder up setup: water {pc.OnWater}, state {pc.State}");
        pc.Climbs.All.Add(new Climbables.Climb { Name = "water_ladder", Position = pc.GlobalPosition, YawDeg = 0, Extrude = 0, Usable = true });
        pc.Input2 = new Vector2(0, 1);
        Steps(Dt);
        Expect(pc.State == Player.MoveState.Ladder, $"swim -> ladder up: state {pc.State}, want Ladder");

        // 2. MoveState.Swim -> Rope up (side 1)
        PlaceOnWater();
        pc.Climbs.All.Add(new Climbables.Climb { Name = "water_rope", IsRope = true, Position = pc.GlobalPosition, YawDeg = 0, Extrude = 0, Usable = true });
        pc.Input2 = new Vector2(0, 1);
        Steps(Dt);
        Expect(pc.State == Player.MoveState.Rope, $"swim -> rope up: state {pc.State}, want Rope");

        // 3. MoveState.Swim -> Ladder down (side 2, ladder top below feet)
        PlaceOnWater();
        pc.Climbs.All.Add(new Climbables.Climb { Name = "water_ladder_down", Position = pc.GlobalPosition - new Vector3(0, 100, 0), YawDeg = 0, Extrude = 0, Usable = true });
        pc.Input2 = new Vector2(0, -1);
        Steps(Dt);
        Expect(pc.State == Player.MoveState.Ladder, $"swim -> ladder down: state {pc.State}, want Ladder");

        // 4. MoveState.SwimDash -> Ladder up (side 1)
        PlaceOnWater();
        Dash();
        Steps(Dt * 2);
        Expect(pc.State == Player.MoveState.SwimDash, $"swimdash ladder up setup: state {pc.State}");
        events.Clear();
        pc.Climbs.All.Add(new Climbables.Climb { Name = "dash_ladder", Position = pc.GlobalPosition, YawDeg = 0, Extrude = 0, Usable = true });
        pc.Input2 = new Vector2(0, 1);
        Steps(Dt);
        Expect(pc.State == Player.MoveState.Ladder && events.Contains("effect stop"),
            $"swimdash -> ladder up: state {pc.State}, events [{string.Join(", ", events)}]");

        // 5. MoveState.SwimDash -> Rope up (side 1)
        PlaceOnWater();
        Dash();
        Steps(Dt * 2);
        pc.Climbs.All.Add(new Climbables.Climb { Name = "dash_rope", IsRope = true, Position = pc.GlobalPosition, YawDeg = 0, Extrude = 0, Usable = true });
        pc.Input2 = new Vector2(0, 1);
        Steps(Dt);
        Expect(pc.State == Player.MoveState.Rope, $"swimdash -> rope up: state {pc.State}, want Rope");

        // 6. MoveState.Swim off water (!OnWater && !grounded before IdleFallDelay) must NOT grab a ladder (stateswim.cpp:185)
        PlaceOnWater();
        pc.GlobalPosition = Land + new Vector3(0, 400, 0);
        // Step 1 frame in air while hitGroup is still WaterGroup so Grounded becomes false while State stays Swim
        pc.Input2 = new Vector2(1, 0);
        Steps(Dt);
        // Now clear water hit report (as swimming off a water edge) while still airborne in Swim (< IdleFallDelay)
        typeof(Player).GetField("hitGroup", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(pc, -1);
        Expect(!pc.OnWater && !pc.Grounded && pc.State == Player.MoveState.Swim,
            $"swim off-water setup: water={pc.OnWater} grounded={pc.Grounded} state={pc.State}");
        pc.Climbs.All.Add(new Climbables.Climb { Name = "air_ladder", Position = pc.GlobalPosition, YawDeg = 0, Extrude = 0, Usable = true });
        pc.Input2 = new Vector2(0, 1);
        Steps(Dt);
        Expect(!pc.OnWater && pc.State != Player.MoveState.Ladder,
            $"swim off-water must not grab ladder: water {pc.OnWater}, state {pc.State}");

        GD.Print("swim dash: swim & swimdash ladder/rope grabs checked");
    }
}
