using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/player_hold.tscn) of the own pc's StateHold (0x20, PlayerHold.cs) on another player's mount
/// seat, with a held actor given by <see cref="Player.HoldLookup"/>:
/// - ResponseRide mode 3 (HoldOn): the pc enters the hold, stands on the seat's position (feet, MS2 axes to Godot) with the
///   seat's Z rotation, and the move keys do not move it;
/// - the hold turns the shadow off and leaving it on again (vfunc_31); a hold on a pc with a ridee moves the camera to the
///   ridee (FUN_1417ccd50) and leaving it, or modes 4 / 5 for that owner, moves it back (only once);
/// - the sync records in the hold carry state 0x20, skill 20000031 level 1 (Flag1, Flag3), the owner and node (Flag6) and the
///   ridee's feet z;
/// - the jump key does not leave the hold while the owner rides (MyPC::FUN_141527960);
/// - the owner riding off (the seat node gone) leaves for StateJump sub 0x22 and sends the mode 4 leave once;
/// - a second hold after modes 4 / 5 (HoldCameraBack) sends no mode 4 on leaving, and the jump key leaves it when the held
///   actor has no ridee, the entry direction back;
/// - the server's refusal (OnSkillUseFailed mode 6) of the hold, and of a glide, ends that state to StateIdle; a refusal
///   naming another state, or one after the state ended, changes nothing.
/// - the glide's start height is the cell z of the entity stood on last (-150 before any), kept off it; the skill key's exit
///   (GlideFallback) falls once.
/// - the hold attack (feature 0xae): a cast attached to the held npc and node leaves the hold, is sub state 0x3b, stands on
///   the node each frame as the npc moves (StateSkill::FUN_1417efbe0) and carries the npc and node in its sync records
///   (Flag6, vfunc_26); the node lost ends the cast for StateJump sub 0x22; the end's way back (HoldOn) holds again with no
///   attach left over; a refused attached cast (mode 5) leaves the node for idle on the floor below with no attach and no 0x3b record after it.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class PlayerHoldCheck : Node3D
{
    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    readonly List<StateSync> sent = new();
    Player pc;
    MethodInfo step;
    int frames, leaves, cameraOnRidee, cameraOwn;
    BlobShadow shadow;
    HoldTarget target;
    const int Owner = 7001;
    const string Node = "Bip01 Spine";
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
        pc.HoldLookup = (id, node) => id == Owner && node == Node ? target : default;
        pc.HoldLeft += () => leaves++;
        pc.HoldCameraOnRidee += id => { if (id == Owner) cameraOnRidee++; };
        pc.HoldCameraOwn += () => cameraOwn++;
        shadow = new BlobShadow { Name = FieldShadows.ShadowNode };   // a bare shadow node: only its Enabled flag is read
        pc.AddChild(shadow);
        shadow.SetProcess(false);
        // a field body box whose entity stands at field (1000, 0, 450), cell z 3: its top is the glide's start check's floor
        var bodies = new FieldBodies();
        AddChild(bodies);
        var box = bodies.Create(1u, 0, 0);
        bodies.Add(box, new BoxShape3D { Size = new Vector3(200, 100, 200) }, new Transform3D(Basis.Identity, new Vector3(1000, 440, 0)),
            new ShapeTag("", Cell: ShapeTag.CellOf(1000, 0, 450)));
        pc.GlobalPosition = new Vector3(0, 5, 0);
        step = typeof(Player).GetMethod("Step", BindingFlags.Instance | BindingFlags.NonPublic);
    }

    void Steps(int n)
    {
        for (int i = 0; i < n; i++) { step.Invoke(pc, new object[] { (double)Dt }); pc.Anim.Advance(Dt); }
    }

    void Expect(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _Process(double delta)
    {
        if (++frames != 5) return;
        try { Seat(); Plain(); Attached(); }
        catch (System.Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        SetProcess(false);
        GD.Print($"player hold: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Seat()
    {
        Steps(30);
        target = new HoldTarget
        {
            Kind = HoldKind.Pc, HasNode = true, HasRidee = true, RideeZ = 40f, HasSeat = true,
            SeatPosition = new System.Numerics.Vector3(100f, 200f, 70f),
            RideeState = RemotePcStates.StateIdle, RideeAnimSpeed = 1f,
        };
        PlayerGrabCheck.Rows(PlayerGrabCheck.YawOnly, out target.SeatRow0, out target.SeatRow1, out target.SeatRow2);
        float yaw = RemotePcStates.EulerZ(target.SeatRow0, out float z) ? z * -57.2957764f : 0f;
        sent.Clear();
        pc.HoldOn(Owner, Node);
        pc.Input2 = new Vector2(0, 1);
        Steps(30);
        pc.Input2 = Vector2.Zero;
        var want = new Vector3(100f, 70f, -200f);
        Expect(pc.State == Player.MoveState.Hold && pc.HoldTargetId == Owner, $"hold: state {pc.State}, target {pc.HoldTargetId}");
        // FUN_14166ebf0: only the Korean client asks for the carrier's mount's place on its platform
        int asked = 0;
        var carryWas = pc.HoldRideeCarry;
        pc.HoldRideeCarry = _ => { asked++; return null; };
        Steps(3);
        Expect(asked == 3, $"the carrier's mount's platform asked {asked} times in 3 frames, want 3");
        pc.Gms2Data = true;
        Steps(3);
        pc.Gms2Data = false;
        Expect(asked == 3 && pc.State == Player.MoveState.Hold, $"global data: the mount's platform asked {asked - 3} times, want none ({pc.State})");
        pc.HoldRideeCarry = carryWas;
        Expect(pc.StateTakesHits, "a held pc takes hits (StateHold m_n14 1)");
        Expect(!shadow.Enabled, "the shadow stays on in the hold");   // vfunc_31(false)
        Expect(cameraOnRidee == 1 && cameraOwn == 0, $"hold on a pc with a ridee: camera on the ridee {cameraOnRidee}, own {cameraOwn}");
        Expect(pc.GlobalPosition.DistanceTo(want) < 0.01f, $"seat: at {pc.GlobalPosition}, want {want}");
        Expect(Mathf.Abs(Mathf.Wrap(pc.Visual.RotationDegrees.Y - yaw, -180f, 180f)) < 0.5f, $"seat rotation {pc.Visual.RotationDegrees.Y:0.#}, want {yaw:0.#}");
        float seatYaw = pc.Visual.RotationDegrees.Y;
        var at = pc.GlobalPosition;
        var holds = sent.FindAll(r => r.State == 0x20);
        Expect(holds.Count > 0, $"hold sync states: {string.Join(",", sent.ConvertAll(r => r.State))}");
        foreach (var r in holds)
        {
            bool ok = r.Flags.HasFlag(StateSync.Flag.Flag1) && r.Flag1Value == Player.HoldSkillId && r.Flags.HasFlag(StateSync.Flag.Flag3) && r.Flag3Value == 1
                && r.Flags.HasFlag(StateSync.Flag.Flag6) && r.Flag6Value == Owner && r.Flag6Text == Node && r.Position.Z == 40;
            if (!ok) { fails.Add($"hold record: flags {r.Flags} skill {r.Flag1Value} level {r.Flag3Value} target {r.Flag6Value} '{r.Flag6Text}' z {r.Position.Z}"); break; }
        }
        pc.JumpHeld = true;
        Steps(5);
        pc.JumpHeld = false;
        Steps(5);
        Expect(pc.State == Player.MoveState.Hold, $"jump left the hold while the owner rides: {pc.State}");
        Expect(leaves == 0, $"{leaves} mode 4 leaves while held");
        // a tilted seat: the passenger takes its whole rotation (ridee.cpp:1276-1291), also with angles that are not unique
        PlayerGrabCheck.Rows(PlayerGrabCheck.Tilted, out target.SeatRow0, out target.SeatRow1, out target.SeatRow2);
        Steps(1);
        Expect(PlayerGrabCheck.TurnMismatch(pc.Visual, PlayerGrabCheck.Tilted) == null, $"tilted seat: {PlayerGrabCheck.TurnMismatch(pc.Visual, PlayerGrabCheck.Tilted)}");
        PlayerGrabCheck.Rows(PlayerGrabCheck.Steep, out target.SeatRow0, out target.SeatRow1, out target.SeatRow2);
        Steps(1);
        Expect(PlayerGrabCheck.TurnMismatch(pc.Visual, PlayerGrabCheck.Steep) == null, $"steep seat: {PlayerGrabCheck.TurnMismatch(pc.Visual, PlayerGrabCheck.Steep)}");
        target.HasNode = false;                              // the owner rode off: the seat node is gone
        Steps(1);
        Expect(pc.State != Player.MoveState.Hold && pc.HoldTargetId == 0, $"lost seat: state {pc.State}");
        Expect(leaves == 1, $"lost seat: {leaves} mode 4 leaves, want 1");
        Expect(shadow.Enabled, "the shadow stays off after the hold");   // vfunc_31(true)
        Expect(cameraOwn == 1, $"lost seat: camera back on the own pc {cameraOwn} times, want 1");
        Expect(PlayerGrabCheck.Upright(pc.Visual), $"lost seat: the body still tilted, up {pc.Visual.GlobalBasis.Orthonormalized().Column1}");
        Steps(90);
        GD.Print($"player hold: seat at {at} yaw {seatYaw:0.#} (want {yaw:0.#}), exit yaw {pc.Visual.RotationDegrees.Y:0.#}, {holds.Count} hold records, after the seat {pc.State}");
    }

    void Plain()
    {
        float entry = pc.Visual.RotationDegrees.Y;
        target = new HoldTarget { Kind = HoldKind.Pc, HasNode = true, HasRidee = true, HasSeat = false };
        pc.HoldOn(Owner, Node);
        Expect(cameraOnRidee == 2, $"second hold: camera on the ridee {cameraOnRidee} times, want 2");
        pc.HoldCameraBack(Owner + 1);                         // modes 4 / 5 for another owner change nothing
        Expect(cameraOwn == 1, $"modes 4 / 5 for another owner: camera back {cameraOwn} times, want 1");
        pc.HoldCameraBack(Owner);
        Expect(cameraOwn == 2, $"modes 4 / 5: camera back {cameraOwn} times, want 2");
        target.HasRidee = false;
        Steps(5);
        Expect(pc.State == Player.MoveState.Hold, $"seatless hold: {pc.State}");
        pc.JumpHeld = true;
        Steps(1);
        pc.JumpHeld = false;
        Expect(pc.State != Player.MoveState.Hold, $"jump in a hold without a ridee: {pc.State}");
        Expect(leaves == 1, $"leave after modes 4 / 5: {leaves} mode 4 leaves, want 1");
        Expect(cameraOwn == 2, $"leave after modes 4 / 5: camera back {cameraOwn} times, want 2");
        Expect(Mathf.Abs(Mathf.Wrap(pc.Visual.RotationDegrees.Y - entry, -180f, 180f)) < 0.5f, $"exit direction {pc.Visual.RotationDegrees.Y:0.#}, entry {entry:0.#}");
        Steps(90);

        // the server's refusal of the hold (OnSkillUseFailed mode 6 with state 0x20): StateMoveSkill::vfunc_7(1), StateIdle;
        // a refusal naming another state, or one after the hold ended, changes nothing
        pc.HoldOn(Owner, Node);
        Steps(5);
        Expect(pc.ClientStateId == 0x20, $"hold again: state {pc.ClientStateId:x}");
        Expect(!pc.CancelRefusedState(0x1d) && pc.ClientStateId == 0x20, $"a refusal of the climb state in a hold: state {pc.ClientStateId:x}");
        Expect(pc.CancelRefusedState(0x20) && pc.ClientStateId == 1, $"the refusal of the hold: state {pc.ClientStateId:x}");
        Expect(!pc.CancelRefusedState(0x20), "a second refusal after the hold ended");
        Steps(30);

        // the glider item used as the hold ends (the global client): no jump when it was used, asked with the held npc
        target = new HoldTarget { Kind = HoldKind.Npc, NpcId = Ms2.Ui.Skills.SurvivalSkins.GliderNpc, HasNode = true, NodePosition = new System.Numerics.Vector3(0f, 0f, 600f) };
        PlayerGrabCheck.Rows(Basis.Identity, out target.NodeRow0, out target.NodeRow1, out target.NodeRow2);
        var asked = new System.Collections.Generic.List<(int, bool)>();
        bool used = true;
        pc.HoldItemUse = (npc, own) => { asked.Add((npc, own)); return used; };
        pc.HoldOn(Owner, Node);
        Steps(2);
        Expect(asked.Count == 0, $"no item is used while the hold goes on: {asked.Count}");
        pc.HoldLetGo();
        Expect(pc.ClientStateId == 0x20 && asked.Count == 1 && asked[0] == (Ms2.Ui.Skills.SurvivalSkins.GliderNpc, false), $"the action key with the glider: state {pc.ClientStateId:x}, asked {string.Join(" ", asked)}");
        target.HasNode = false;
        Steps(1);
        Expect(pc.ClientStateId == 0x20 && asked.Count == 2 && asked[1].Item2, $"a lost node with the glider: state {pc.ClientStateId:x}, asked {string.Join(" ", asked)}");
        used = false;
        Steps(1);
        Expect(pc.ClientStateId != 0x20, $"a lost node without the glider: state {pc.ClientStateId:x}");
        pc.HoldItemUse = null;
        Steps(90);

        // a survival field of the global client: StateHold::vfunc_5 ends after the direction, so no fall start is kept, the camera
        // stays and no mode 4 goes out
        var fallStart = typeof(Player).GetField("fallStartY", BindingFlags.Instance | BindingFlags.NonPublic);
        foreach (bool survival in new[] { false, true })
        {
            pc.SurvivalGround = () => survival;
            target = new HoldTarget { Kind = HoldKind.Pc, HasNode = true, HasRidee = true, HasSeat = false };
            pc.HoldOn(Owner, Node);
            Steps(2);
            int left = leaves, own = cameraOwn;
            fallStart.SetValue(pc, float.NaN);
            var exit = typeof(Player).GetMethod("HoldExit", BindingFlags.Instance | BindingFlags.NonPublic);
            exit.Invoke(pc, null);
            Expect((leaves - left, cameraOwn - own) == (survival ? (0, 0) : (1, 1)), $"end of a hold, survival field {survival}: {leaves - left} mode 4 leaves, camera back {cameraOwn - own} times");
            Expect(float.IsNaN((float)fallStart.GetValue(pc)) == survival, $"end of a hold, survival field {survival}: the fall start is {fallStart.GetValue(pc)}");
            Expect(shadow.Enabled, $"end of a hold, survival field {survival}: the shadow stays off");
            target.HasNode = false;
            Steps(1);
            Steps(90);
        }
        pc.SurvivalGround = null;

        // the glide's start height (m_fStartZ): -150 while no entity was stood on (the plain floor has none), then the cell z of
        // the box's entity, kept off it; the skill key's exit (FUN_1417df370) falls once
        Expect(pc.GlideStartZ == -150f, $"start z before any entity: {pc.GlideStartZ}");
        // a hold on a node over the box, let go: the jump lands on the box (a warp alone keeps the last move's flags)
        target = new HoldTarget { Kind = HoldKind.Npc, NpcId = 23000001, HasNode = true, NodePosition = new System.Numerics.Vector3(1000f, 0f, 600f) };
        PlayerGrabCheck.Rows(Basis.Identity, out target.NodeRow0, out target.NodeRow1, out target.NodeRow2);
        pc.HoldOn(Owner, Node);
        Steps(2);
        pc.HoldLetGo();
        Steps(90);
        Expect(pc.GlideStartZ == 450f, $"start z on the box: {pc.GlideStartZ} at y {pc.GlobalPosition.Y}, {pc.State}");
        bool boxGlide = pc.StartGlide(1, 1, new Ms2.Ui.Skills.GlideData { Id = 1, HeightLimit = 400 });
        Expect(boxGlide && pc.Glide.StartZ == 450f, $"glide from the box: started {boxGlide}, start z {pc.Glide.StartZ}");
        Expect(pc.GlideFallback() && pc.State == Player.MoveState.Fall, $"the key exit: {pc.State}");
        Expect(!pc.GlideFallback(), "a second key exit after the glide ended");
        pc.GlobalPosition = new Vector3(0, 5, 0);
        Steps(30);
        Expect(pc.GlideStartZ == 450f, $"start z kept off the box: {pc.GlideStartZ}");

        // the same refusal of a glide (state 0x1e): StateGlide::vfunc_7(1) (stateglide.cpp:210-213), vfunc_59(1): StateIdle
        pc.GlobalPosition = new Vector3(0, 5, 0);
        bool glides = pc.StartGlide(1, 1, new Ms2.Ui.Skills.GlideData { Id = 1 });
        Expect(glides && pc.ClientStateId == 0x1e, $"glide: started {glides}, state {pc.ClientStateId:x}");
        Expect(!pc.CancelRefusedState(0x20) && pc.ClientStateId == 0x1e, $"a refusal of the hold state in a glide: state {pc.ClientStateId:x}");
        Expect(pc.CancelRefusedState(0x1e) && pc.ClientStateId == 1 && !pc.IsGliding, $"the refusal of the glide: state {pc.ClientStateId:x}");
        Expect(!pc.CancelRefusedState(0x1e), "a second refusal after the glide ended");
        Steps(30);

        // GetVerticalVelocity (stateglide.cpp:326-335): the row's vertical velocity grows by the pc's special ability 0x73, asked each frame
        float rate = 0f;
        pc.RideAbilityRate = type => type == Player.GlideVerticalAbility ? rate : 0f;
        float Climb()
        {
            pc.GlobalPosition = new Vector3(0, 100, 0);
            pc.StartGlide(1, 1, new Ms2.Ui.Skills.GlideData { Id = 1, VerticalVelocity = 2f });
            float from = pc.GlobalPosition.Y;
            Steps(30);
            float up = pc.GlobalPosition.Y - from;
            pc.GlideFallback();
            return up;
        }
        float plain = Climb();
        rate = 0.5f;
        float more = Climb();
        Expect(Mathf.Abs(plain - 100f) < 5f && Mathf.Abs(more - plain * 1.5f) < 1f, $"glide climb in half a second: {plain}, with the ability at 0.5 {more}");
        pc.RideAbilityRate = null;
        Steps(60);

        // the global client's glide asks for the level's stamina once a second (@gms 0x140c67490) and falls without it; the Korean one asks nothing
        var epWas = pc.CurrentEp;
        foreach (var (global, ep, want) in new[] { (true, 0L, Player.MoveState.Fall), (true, 1000L, Player.MoveState.Glide), (false, 0L, Player.MoveState.Glide) })
        {
            pc.CurrentEp = () => ep;
            pc.GlobalPosition = new Vector3(0, 500, 0);
            pc.StartGlide(1, 1, new Ms2.Ui.Skills.GlideData { Id = 1 }, 10, global);
            Steps(65);
            Expect(pc.State == want, $"a glide that costs 10 with {ep} stamina (global {global}): {pc.State} after a second, want {want}");
            pc.GlideFallback();
            Steps(5);
        }
        pc.CurrentEp = epWas;
        pc.GlobalPosition = new Vector3(0, 5, 0);
        Steps(60);
    }

    const string HoldAttackSequence = "Thief_Hold_Attack_01_A";

    void Attached()
    {
        pc.GlobalPosition = new Vector3(0, 5, 0);
        Steps(30);
        target = new HoldTarget
        {
            Kind = HoldKind.Npc, NpcId = 23000001, HasNode = true,
            NodePosition = new System.Numerics.Vector3(300f, 400f, 90f),
        };
        PlayerGrabCheck.Rows(PlayerGrabCheck.YawOnly, out target.NodeRow0, out target.NodeRow1, out target.NodeRow2);
        float yaw = RemotePcStates.EulerZ(target.NodeRow0, out float z) ? z * -57.2957764f : 0f;
        pc.HoldOn(Owner, Node);
        Steps(5);
        Expect(pc.State == Player.MoveState.Hold, $"npc hold: {pc.State}");
        int camerasBefore = cameraOnRidee;
        sent.Clear();
        bool played = pc.PlaySkillSequence(HoldAttackSequence, 1, default, pc.FacingRotZ, null, "", Owner, Node);
        Expect(played, $"{HoldAttackSequence} did not play");
        if (!played) return;
        Expect(pc.State != Player.MoveState.Hold && pc.ClientStateId == 0x10, $"attached cast: state {pc.State}, client state {pc.ClientStateId:x}");
        Expect(pc.SkillSubState == 0x3b && pc.SkillAttachId == Owner, $"attached cast: sub {pc.SkillSubState:x}, attach {pc.SkillAttachId}");
        target.NodePosition = new System.Numerics.Vector3(320f, 380f, 95f);    // the npc moves under the cast
        Steps(10);
        var want = new Vector3(320f, 95f, -380f);
        Expect(pc.GlobalPosition.DistanceTo(want) < 0.01f, $"attached cast: at {pc.GlobalPosition}, want {want}");
        Expect(Mathf.Abs(Mathf.Wrap(pc.Visual.RotationDegrees.Y - yaw, -180f, 180f)) < 0.5f, $"attached cast rotation {pc.Visual.RotationDegrees.Y:0.#}, want {yaw:0.#}");
        PlayerGrabCheck.Rows(PlayerGrabCheck.Tilted, out target.NodeRow0, out target.NodeRow1, out target.NodeRow2);   // stateskill.cpp:3204-3209
        Steps(1);
        Expect(PlayerGrabCheck.TurnMismatch(pc.Visual, PlayerGrabCheck.Tilted) == null, $"attached cast on a tilted node: {PlayerGrabCheck.TurnMismatch(pc.Visual, PlayerGrabCheck.Tilted)}");
        PlayerGrabCheck.Rows(PlayerGrabCheck.YawOnly, out target.NodeRow0, out target.NodeRow1, out target.NodeRow2);
        var casts = sent.FindAll(r => r.State == 0x10);
        Expect(casts.Count > 0, $"attached cast sync states: {string.Join(",", sent.ConvertAll(r => r.State))}");
        foreach (var r in casts)
            if (r.SubState != 0x3b || !r.Flags.HasFlag(StateSync.Flag.Flag6) || r.Flag6Value != Owner || r.Flag6Text != Node)
            { fails.Add($"attached cast record: sub {r.SubState:x} flags {r.Flags} target {r.Flag6Value} '{r.Flag6Text}'"); break; }

        // the end's way back (FUN_1417f0070, the HUD's EndOwnStateBack): the hold again on the npc and node
        pc.CancelSkillSequence();
        pc.HoldOn(Owner, Node);
        Steps(2);
        Expect(pc.State == Player.MoveState.Hold && pc.HoldTargetId == Owner && pc.HoldNode == Node && pc.SkillAttachId == 0,
            $"back to the hold: state {pc.State}, target {pc.HoldTargetId}, attach {pc.SkillAttachId}");

        // the server refuses the attached cast (OnSkillUseFailed mode 5 / OnSkillCancel: StateSkill::vfunc_7(1), vfunc_59(1),
        // the HUD's CancelSkillSequence + EndOwnState): the pc leaves the node for idle, not the hold, with no attach left,
        // sends no more 0x3b records and falls to the floor under the node
        Expect(pc.PlaySkillSequence(HoldAttackSequence, 1, default, pc.FacingRotZ, null, "", Owner, Node), "refused attached cast did not play");
        Steps(5);
        pc.CancelSkillSequence();
        sent.Clear();
        Steps(1);
        Expect(pc.ClientStateId != 0x10 && pc.State != Player.MoveState.Hold && pc.SkillAttachId == 0 && pc.SkillSequence == null,
            $"refused attached cast: state {pc.State}, client state {pc.ClientStateId:x}, attach {pc.SkillAttachId}");
        Steps(120);
        var landed = pc.GlobalPosition;
        Expect(landed.IsFinite() && landed.Y > -1f && landed.Y < 5f && pc.State is not (Player.MoveState.Jump or Player.MoveState.Fall or Player.MoveState.Hold),
            $"refused attached cast: at {landed}, state {pc.State}, want on the floor under the node");
        Expect(PlayerGrabCheck.Upright(pc.Visual), $"refused attached cast: the body still tilted, up {pc.Visual.GlobalBasis.Orthonormalized().Column1}");
        // the first packet still carries the cast's records made before the cancel; none after the first other state
        int after = sent.FindIndex(r => r.State != 0x10);
        Expect(after >= 0 && !sent.GetRange(after, sent.Count - after).Exists(r => r.State == 0x10 || r.SubState == 0x3b || r.Flags.HasFlag(StateSync.Flag.Flag6)),
            $"refused attached cast: records after the refusal {string.Join(",", sent.ConvertAll(r => $"{r.State:x}/{r.SubState:x}"))}");
        pc.HoldOn(Owner, Node);
        Steps(2);

        // the node lost under an attached cast: StateJump sub 0x22 (FUN_1417efbe0's vfunc_59(6, 0, 0x22, 0))
        Expect(pc.PlaySkillSequence(HoldAttackSequence, 1, default, pc.FacingRotZ, null, "", Owner, Node), "second attached cast did not play");
        Steps(2);
        target.HasNode = false;
        Steps(1);
        Expect(pc.SkillSequence == null && pc.SkillAttachId == 0 && pc.State is Player.MoveState.Jump or Player.MoveState.Fall,
            $"lost node under the cast: sequence {pc.SkillSequence}, attach {pc.SkillAttachId}, state {pc.State}");
        Expect(cameraOnRidee == camerasBefore, "a hold on an npc moved the camera");
        Steps(90);
        GD.Print($"player hold: attached cast at {want} yaw {yaw:0.#}, {casts.Count} 0x3b records");
    }
}
