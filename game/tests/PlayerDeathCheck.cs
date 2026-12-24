using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2Godot.Movement;
using Act = Ms2Godot.Movement.ActionAnims.Act;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/player_death.tscn) of the own player's StateDead (0xc) and StateRevival (0x18) on the female
/// body (PlayerDeath.cs):
/// - dead: DEAD plays, the move and jump keys do not move the body, the sync records after the queued walk record carry state 0xc, a repeat death
///   (ChangeState to the current state) does not restart the sequence;
/// - revival: REVIVAL plays, the keys still do not move it, its end goes to idle, then the keys walk again;
/// - the revive-in-place death plays MODEPVP_DEAD entry 1 (ShadowWorldAutoReviveDeadAction's default), and an entry past
///   the list's end plays nothing (PCActionList::Name gives ""); another user state then leaves the death state for idle;
/// - a body added alive: the load's fall, then the land and the idle; added again after a death, the death is left for the fall;
/// - the dead flag alone (a player added dead): the body stays idle, the keys neither walk nor jump it, the death state still
///   enters (PC::vfunc_124); with the flag cleared the revival goes on to idle.
/// - the body: hidden by the normal death (PC::vfunc_23(1)), shown by the revival and the revive-in-place death;
/// - the tomb (PlayerTombstone): MS2TombStone and MS2TombStoneDark load with their kfm; the entity add's SetState
///   (PC::FUN_14165c970) starts a tomb of a PC not seen dying in idle (the idle sequence, not the initial regen entry) and
///   one of a PC seen dying in regen, whose clamped sequence's end goes to idle; it stands on the middle of the cube under the player; a hit plays the hit sequence and gives the
///   bar's stage, it stays while the player is dead and is gone after the revival; the regen shakes the camera once;
/// - the bar's movie (uitombgaugebar): the class tombGaugeBar builds with the labels start and hit0-hit4;
/// - the own death effects: dead_Start_MyPC, dead_Start_MyPC_PvP and EFFECT_RESOLVE_PANELTY name effect xmls with parts.
/// With MS2_SHOT_DIR set and a window, saves dead.png and revival.png. Quits with 0 when all hold, else 1.
/// </summary>
public partial class PlayerDeathCheck : Node3D
{
    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    readonly List<Ms2.Net.Packets.StateSync> sent = new();
    Player pc;
    BlobShadow shadow;
    PlayerTombstone tomb;
    string tombHit;
    int shakes;
    bool popupDone;
    int popupWait;
    ulong physicsAt;
    PackSet packs;
    ModelBuilder builder;
    MethodInfo step;
    readonly Ms2.Ui.CubeCellMap cubes = new();
    static readonly Vector3 CubeAt = new(1057, 900, 150);   // MS2 axes
    int frames;
    const float Dt = 1f / 60;
    static readonly string ShotDir = System.Environment.GetEnvironmentVariable("MS2_SHOT_DIR");

    public override void _Ready()
    {
        packs = PackSet.Shared(Settings.DataDir);
        builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        var sb = new StaticBody3D { Position = new Vector3(0, -50, 0) };
        sb.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(4000, 100, 4000) } });
        sb.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(4000, 100, 4000) } });
        AddChild(sb);
        var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs);   // the field's own body (Field.SpawnPlayer)
        pc = Player.Create(visual, anim, faceGrids);
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        AddChild(pc);
        BlobShadow.Load(packs);
        shadow = pc.GetNodeOrNull<BlobShadow>(FieldShadows.ShadowNode) ?? BlobShadow.Add(pc, 50f, 1f);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = true;
        pc.Live = true;
        pc.BoundsMin = new Vector3(-2000, -2000, -1000);
        pc.BoundsMax = new Vector3(2000, 2000, 1000);
        pc.StateSyncOut += list => { foreach (var (r, _) in list) sent.Add(r); };
        // away from the player: a cube of the map (its cell keeps its own position, 7 off the grid) and beside it a box that is none
        cubes.AddMapCube(CubeGrid.Key(CubeAt), new System.Numerics.Vector3(CubeAt.X, CubeAt.Y, CubeAt.Z));
        var bodies = new FieldBodies();
        AddChild(bodies);
        var box = bodies.Create(1u << 9, 0, 9);
        foreach (var (x, cube) in new[] { (CubeAt.X, true), (CubeAt.X + 150, false) })
            bodies.Add(box, new BoxShape3D { Size = new Vector3(150, 150, 150) }, new Transform3D(Basis.Identity, new Vector3(x, CubeAt.Z + 75, -CubeAt.Y)),
                new ShapeTag("", Cell: ShapeTag.CellOf(CubeAt.X, CubeAt.Y, CubeAt.Z), Cube: cube));
        pc.GlobalPosition = new Vector3(0, 5, 0);
        step = typeof(Player).GetMethod("Step", BindingFlags.Instance | BindingFlags.NonPublic);
        if (ShotDir != null)
        {
            AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-50, 30, 0) });
            var cam = new Camera3D { Position = new Vector3(0, 220, 420) };
            AddChild(cam);
            cam.LookAt(new Vector3(0, 60, 0));
            cam.Current = true;
        }
    }

    void Steps(int n)
    {
        for (int i = 0; i < n; i++) { step.Invoke(pc, new object[] { (double)Dt }); pc.Anim.Advance(Dt); }
    }

    void Expect(bool ok, string what) { if (!ok) fails.Add(what); }

    float Flat(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();

    void Shot(string name)
    {
        if (ShotDir == null || DisplayServer.GetName() == "headless") return;
        RenderingServer.ForceDraw(false);   // a window the desktop does not show draws no frames by itself
        GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(ShotDir, name));
    }

    // the phases run a frame apart so a window draws the pose before its shot
    public override void _Process(double delta)
    {
        // the tomb's pick body reaches the physics space on a physics tick, which a headless run's frames can outrun: the
        // revival waits for the popup pick check (TombPopup, run from _PhysicsProcess)
        if (frames >= 29 && !popupDone)
        {
            if (++popupWait < 20000) return;
            bool built = tomb != null && IsInstanceValid(tomb);
            fails.Add(built ? $"tomb popup: no physics tick after the tomb was built (physics frames {Engine.GetPhysicsFrames()} from {physicsAt})"
                : "tomb popup: the dead player's tomb was never built (no tomb node to pick), so its popup pick did not run");
            popupDone = true;
        }
        frames++;
        try
        {
            switch (frames)
            {
                case 5: Dead(); break;
                case 30: Shot("dead.png"); TombHeld(); Revival(); break;
                case 60: Shot("revival.png"); TombGone(); AfterRevival(); InPlace(); FlagHold(); FlagCleared(); AddedDead(); AddedAlive(); FallDamage(); ObserverExitVisibility(); ObserverNameTag(); Bar(); Effects(); Finish(); break;
            }
        }
        catch (System.Exception e) { fails.Add($"{e.InnerException ?? e}"); Finish(); }
    }

    void Dead()
    {
        Steps(30);
        pc.Input2 = new Vector2(0, 1);
        Steps(20);
        Expect(pc.State == Player.MoveState.Walk, $"walk before death: {pc.State}");
        string dead = pc.Anims.Name(Act.Dead);
        Expect(dead != null, "the body has no DEAD sequence");
        pc.EnterDead(false, 1);
        Expect(pc.State == Player.MoveState.Dead && pc.CurrentAnim == dead, $"dead: {pc.State} '{pc.CurrentAnim}' (DEAD '{dead}')");
        var at = pc.GlobalPosition;
        sent.Clear();
        pc.JumpHeld = true;
        Steps(60);
        pc.JumpHeld = false;
        Expect(Flat(pc.GlobalPosition, at) < 0.01f && pc.State == Player.MoveState.Dead, $"dead body moved {Flat(pc.GlobalPosition, at):0.##} ({pc.State})");
        // the walk record queued before the death is flushed first; every record from the first 0xc on is 0xc
        int first = sent.FindIndex(r => r.State == 0xc);
        bool sync = first >= 0 && sent.FindIndex(first, r => r.State != 0xc) < 0;
        Expect(sync, $"dead sync states: {string.Join(",", sent.ConvertAll(r => r.State))}");
        double t = pc.Anim.CurrentAnimationPosition;
        pc.EnterDead(false, 1);
        Expect(pc.Anim.CurrentAnimationPosition == t, "a repeat death restarted the sequence");
        Expect(!pc.Visual.Visible, "the body is shown while dead");
        Expect(shadow != null && !shadow.Enabled, "the shadow is on while dead (StateDead::vfunc_4's vfunc_31(false))");
        GD.Print($"player death: dead '{dead}' held at {t:0.##} s, {sent.Count} sync records");
        Tomb();
    }

    bool InDeath() => pc.State == Player.MoveState.Dead;

    void Tomb()
    {
        shakes = Ms2Godot.Net.CameraShakes.Played;
        // not seen dying (m_nFF4 0): SetState(2, 0) plays the idle, forced, over the initial regen entry
        var dark = PlayerTombstone.Build(this, packs, builder, pc, InDeath, true, false);
        Expect(dark != null && dark.State.State == Ms2.Ui.Hud.Tombstone.Idle && dark.State.Play == null
            && !string.IsNullOrEmpty(dark.Current) && string.Equals(dark.Current, dark.State.IdleSequence, System.StringComparison.OrdinalIgnoreCase),
            $"dark tomb not seen dying: {(dark == null ? "not built" : $"state {dark.State.State} '{dark.Current}' (idle '{dark.State.IdleSequence}', initial '{dark.State.Initial}')")}");
        string darkShown = dark?.Current;
        dark?.QueueFree();
        // seen dying (m_nFF4 1): SetState(5, 0) plays a fresh regen entry, forced; its end (EndOfSequence) goes to idle
        tomb = PlayerTombstone.Build(this, packs, builder, pc, InDeath, false, true);
        if (tomb == null) { fails.Add("tomb not built"); return; }
        string initial = tomb.Current;
        physicsAt = Engine.GetPhysicsFrames();
        // the field popup's scene-entity lookup (uipartydialog.cpp:3676-3686, pc.cpp:4084): the tomb's pick body names its PC
        var pickBody = tomb.GetNodeOrNull<StaticBody3D>("TombPick");
        var pickShape = pickBody?.GetChildOrNull<CollisionShape3D>(0)?.Shape as BoxShape3D;
        Expect(pickBody != null && pickBody.CollisionLayer == PlayerTombstone.PickLayer && pickBody.CollisionMask == 0
            && pickShape != null && pickShape.Size.X > 0f && pickShape.Size.Y > 0f && pickShape.Size.Z > 0f,
            $"tomb pick body: {(pickBody == null ? "none" : $"layer {pickBody.CollisionLayer:x}, mask {pickBody.CollisionMask:x}, box {pickShape?.Size}")}");
        Expect(pickBody != null && PlayerTombstone.OwnerOf(pickBody.GetInstanceId()) == pc.GetInstanceId() && PlayerTombstone.OwnerOf(pc.GetInstanceId()) == null,
            "the tomb's pick body names its PC, no other collider names one");
        Expect(tomb.State.State == Ms2.Ui.Hud.Tombstone.Regen && !string.IsNullOrEmpty(initial)
            && !string.Equals(initial, tomb.State.IdleSequence, System.StringComparison.OrdinalIgnoreCase),
            $"tomb seen dying: state {tomb.State.State} '{initial}' (idle '{tomb.State.IdleSequence}')");
        var ap = tomb.FindChild("AnimationPlayer", true, false) as AnimationPlayer;
        var regenAnim = ap?.GetAnimation(ap.AssignedAnimation);
        bool clamped = regenAnim != null && regenAnim.LoopMode == Godot.Animation.LoopModeEnum.None;
        Expect(clamped, $"tomb regen '{initial}' is not clamped (loop {regenAnim?.LoopMode})");
        if (clamped) ap.Advance(regenAnim.Length + 0.05);
        Expect(tomb.State.State == Ms2.Ui.Hud.Tombstone.Idle
            && string.Equals(tomb.State.Play, tomb.State.IdleSequence, System.StringComparison.OrdinalIgnoreCase),
            $"tomb after its regen: state {tomb.State.State}, asks '{tomb.State.Play}' (idle '{tomb.State.IdleSequence}')");
        int? stage = tomb.Hit(1, 5);
        Expect(stage == 1 && tomb.State.State == Ms2.Ui.Hud.Tombstone.Hit, $"tomb hit 1 of 5: stage {stage}, state {tomb.State.State}");
        // SetState(6, 1000) (breakableobject.cpp:270-339) asks for a random damage entry, forced
        tombHit = tomb.State.Play;
        Expect(!string.IsNullOrEmpty(tombHit) && tomb.State.PlayForce, $"tomb hit asks for '{tombHit}', forced {tomb.State.PlayForce}");
        GD.Print($"player death: tomb seen dying '{initial}' {regenAnim?.Length:0.##} s, dark not seen dying '{darkShown}'");
    }

    void TombHeld()
    {
        // the regen's text key (BackgroundEffectKey): one shake for the tomb seen dying, none for the one that stood in idle
        // at once; no viewer here, so no view test
        int shook = Ms2Godot.Net.CameraShakes.Played - shakes;
        Expect(shook == 1, $"the landing tomb shook the camera {shook} times, not once");
        Expect(tomb != null && IsInstanceValid(tomb) && !tomb.IsQueuedForDeletion(), "the tomb went while the player is dead");
        if (tomb == null || !IsInstanceValid(tomb)) return;
        // the damage entry plays until it ends (EndOfSequence) or the timer runs out, whichever comes first; both run
        // FUN_140adf6e0 (breakableobject.cpp:516-534, :570-575), whose SetState(2, 0) plays the idle; which one shows depends
        // on the frames' wall time
        string shown = tomb.Current;
        if (tomb.State.State == Ms2.Ui.Hud.Tombstone.Hit)
            Expect(!string.IsNullOrEmpty(shown) && string.Equals(shown, tombHit, System.StringComparison.OrdinalIgnoreCase)
                && tomb.Playing, $"the tomb shows '{shown}' (playing {tomb.Playing}) in the hit state, not its damage entry '{tombHit}'");
        else
        {
            // the idle SetState asked for, when the damage entry ended after the tomb's last frame
            string next = tomb.State.Play ?? shown;
            Expect(tomb.State.State == Ms2.Ui.Hud.Tombstone.Idle && !string.IsNullOrEmpty(next)
                && !string.Equals(next, tombHit, System.StringComparison.OrdinalIgnoreCase),
                $"the tomb after the hit: state {tomb.State.State}, shows '{next}' (damage entry '{tombHit}')");
        }
        GD.Print($"player death: tomb after the hit '{tomb.Current}', state {tomb.State.State}");
    }

    public override void _PhysicsProcess(double delta)
    {
        if (popupDone || tomb == null || !IsInstanceValid(tomb) || Engine.GetPhysicsFrames() < physicsAt + 3) return;
        popupDone = true;
        TombPopup();
        TombOnCube();
    }

    /// <summary>The tomb takes the x and y of the cube under the player, at the player's height (FUN_1410b9150), and follows the
    /// player onto it; it stands at the player on anything that is no cube, and where the cube is out of the ray's reach.</summary>
    void TombOnCube()
    {
        float top = CubeAt.Z + 150;
        var middle = new Vector3(CubeAt.X, top + 3, -CubeAt.Y);
        var dead = new Node3D();
        AddChild(dead);
        dead.GlobalPosition = middle + new Vector3(40, 0, -55);
        var t = PlayerTombstone.Build(this, packs, builder, dead, () => true, false, false, cubes: cubes);
        if (t == null) { fails.Add("tomb on a cube: not built"); return; }
        Expect(t.GlobalPosition.IsEqualApprox(middle), $"tomb of a player on a cube: at {t.GlobalPosition}, not the cube's middle {middle}");
        foreach (var (to, want, what) in new[]
        {
            (middle + new Vector3(-60, 90, 20), middle + new Vector3(0, 90, 0), "in the air over the cube"),
            (middle + new Vector3(150, 0, 20), middle + new Vector3(150, 0, 20), "on a box that is no cube"),
            (middle + new Vector3(20, 900, 20), middle + new Vector3(20, 900, 20), "too high over the cube"),
        })
        {
            dead.GlobalPosition = to;
            t._Process(0);
            Expect(t.GlobalPosition.IsEqualApprox(want), $"tomb of a player {what}: at {t.GlobalPosition}, not {want}");
        }
        GD.Print("player death: the tomb stands on the middle of the cube under the player");
        t.QueueFree();
        dead.QueueFree();
    }

    /// <summary>
    /// The field popup's pick on a ray through the tomb (uipartydialog.cpp:3676-3686): the ray meets the pick body and
    /// <see cref="PlayerTombstone.OwnerOf"/> names the dead PC; the popup's own pick order (<c>FieldPopupPick</c>), with
    /// the PC / pet and banner openers refusing, ends on the tomb owner's PC menu. Without the tomb loop nothing opens.
    /// </summary>
    void TombPopup()
    {
        var pickBody = tomb.GetNodeOrNull<StaticBody3D>("TombPick");
        if (pickBody?.GetChildOrNull<CollisionShape3D>(0) is not { } shape) { fails.Add("tomb popup: no pick body"); return; }
        var centre = shape.GlobalPosition;
        float half = ((BoxShape3D)shape.Shape).Size.Y * 0.5f;   // start above the box: a ray from inside a body hits nothing
        var from = centre + Vector3.Up * (half + 20f);
        var to = centre + Vector3.Down * (half + 20f);
        var space = GetWorld3D().DirectSpaceState;
        var q = PhysicsRayQueryParameters3D.Create(from, to, PlayerTombstone.PickLayer);
        using var hit = space.IntersectRay(q);
        ulong? owner = hit.Count == 0 ? null : PlayerTombstone.OwnerOf((ulong)hit[PhysicsKeys.ColliderId]);
        Expect(owner == pc.GetInstanceId(), $"a ray down through the tomb's box names {(owner is { } o ? o.ToString() : "nobody")}, not the dead PC {pc.GetInstanceId()}");
        var opened = new List<ulong>();
        bool took = new Ms2Godot.Ui.FieldPopupPick().Run(space, from, to, _ => 0f, _ => false, () => false, id => { opened.Add(id); return true; });
        Expect(took && opened.Count == 1 && opened[0] == pc.GetInstanceId(),
            $"the popup pick through the tomb opened {opened.Count} PC menus ({string.Join(",", opened)}), took {took}; wanted the dead PC {pc.GetInstanceId()}");
        if (took && opened.Count == 1 && opened[0] == pc.GetInstanceId()) GD.Print($"player death: tomb popup pick opened the PC menu of {opened[0]}");
    }

    void TombGone() => Expect(tomb == null || !IsInstanceValid(tomb) || tomb.IsQueuedForDeletion(), "the tomb stayed after the revival");

    void Bar()
    {
        var movie = new Ms2Godot.Ui.UiMovie(Ms2Godot.World.FieldContents.Ui(packs), Ms2Godot.Ui.TombGaugeBar.Movie);
        var clip = movie.BuildClass(Ms2Godot.Ui.TombGaugeBar.Linkage, 1);
        if (clip == null) { fails.Add("tombGaugeBar not built"); return; }
        AddChild(clip);
        var missing = new List<string>();
        foreach (var l in new[] { "start", "hit0", "hit1", "hit2", "hit3", "hit4" }) if (!clip.HasLabel(l)) missing.Add(l);
        Expect(missing.Count == 0, $"tombGaugeBar labels missing: {string.Join(",", missing)} (has {string.Join(",", clip.Labels.Keys)})");
        GD.Print($"player death: tombGaugeBar labels {string.Join(",", clip.Labels.Keys)}");
        clip.QueueFree();
    }

    /// <summary>The own death, revive-in-place and revival-penalty-end effects (LiveSession's CommonResource keys) name effect
    /// xmls with parts.</summary>
    void Effects()
    {
        var tables = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage);
        var fx = new Ms2.Formats.World.EffectTable(packs);
        var got = new List<string>();
        foreach (var key in new[] { Net.LiveSession.DeathEffectKey, Net.LiveSession.DeathEffectInPlaceKey, Net.LiveSession.RevivalPenaltyEndKey })
        {
            string path = tables.CommonResource(key);
            int parts = fx.Get(path)?.Count ?? -1;
            Expect(parts > 0, $"effect {key} '{path}': {(parts < 0 ? "no xml" : "no parts")}");
            got.Add($"{key}={path}({parts})");
        }
        GD.Print($"player death: effects {string.Join(" ", got)}");
    }

    void Revival()
    {
        string rev = pc.Anims.Name(Act.Revival);
        Expect(rev != null, "the body has no REVIVAL sequence");
        pc.EnterRevival();
        Expect(pc.State == Player.MoveState.Revival && pc.CurrentAnim == rev, $"revival: {pc.State} '{pc.CurrentAnim}' (REVIVAL '{rev}')");
        Expect(pc.Visual.Visible, "the body is hidden while reviving");
        Expect(shadow != null && shadow.Enabled, "the shadow is off while reviving (StateDead::vfunc_5's vfunc_31(true))");
        var at = pc.GlobalPosition;
        Steps(10);
        Expect(Flat(pc.GlobalPosition, at) < 0.01f, $"reviving body moved {Flat(pc.GlobalPosition, at):0.##}");
        GD.Print($"player death: revival '{rev}' {pc.Anim.CurrentAnimationLength:0.##} s");
    }

    void AfterRevival()
    {
        pc.Input2 = Vector2.Zero;
        int n = 0;
        while (pc.State == Player.MoveState.Revival && n < 600) { Steps(1); n++; }
        Expect(pc.State == Player.MoveState.Idle, $"after revival: {pc.State} after {n} frames");
        var at = pc.GlobalPosition;
        pc.Input2 = new Vector2(0, 1);
        Steps(30);
        Expect(pc.State == Player.MoveState.Walk && Flat(pc.GlobalPosition, at) > 10, $"walk after revival: {pc.State}, {Flat(pc.GlobalPosition, at):0.#}");
        pc.Input2 = Vector2.Zero;
        Steps(30);
        GD.Print($"player death: idle {n * Dt:0.##} s after the revival's end step");
    }

    void InPlace()
    {
        string entry = pc.Anims.NameAt(Act.ModePvpDead, 1);
        pc.EnterDead(true, 1);
        Expect(entry == null || pc.CurrentAnim == entry, $"revive-in-place death: '{pc.CurrentAnim}' (MODEPVP_DEAD 1 '{entry}')");
        Expect(pc.Visual.Visible, "the body is hidden by the revive-in-place death");
        Expect(shadow != null && !shadow.Enabled, "the shadow is on in the revive-in-place death");
        Expect(pc.Anims.NameAt(Act.ModePvpDead, 99) == null, "MODEPVP_DEAD entry 99 resolved");
        pc.LeaveDeath();        // another user state let in (OnUserState's vfunc_59)
        Expect(pc.State == Player.MoveState.Idle, $"user state after death: {pc.State}");
        Expect(shadow != null && shadow.Enabled, "the shadow is off after a user state ended the death");
        pc.EnterRevival();
        GD.Print($"player death: revive-in-place entry 1 '{entry ?? "-"}'");
    }

    void FlagHold()
    {
        int n = 0;
        while (pc.State != Player.MoveState.Idle && n < 600) { Steps(1); n++; }
        pc.DeadFlag = true;
        var at = pc.GlobalPosition;
        pc.Input2 = new Vector2(0, 1);
        pc.JumpHeld = true;
        Steps(40);
        pc.JumpHeld = false;
        pc.Input2 = Vector2.Zero;
        Expect(pc.State == Player.MoveState.Idle && Flat(pc.GlobalPosition, at) < 0.01f, $"dead flag: {pc.State}, moved {Flat(pc.GlobalPosition, at):0.##}");
        pc.EnterDead(false, 1);
        Expect(pc.State == Player.MoveState.Dead, $"dead flag, death: {pc.State}");
        pc.DeadFlag = false;
        pc.EnterRevival();
        n = 0;
        while (pc.State == Player.MoveState.Revival && n < 600) { Steps(1); n++; }
        Expect(pc.State == Player.MoveState.Idle, $"dead flag cleared, after revival: {pc.State}");
        GD.Print($"player death: dead flag holds idle, death and revival pass");
    }

    /// <summary>The dead flag cleared without a revival (the live link off or lost), then a teleport's StateIdle: leaving
    /// StateDead runs StateDead::vfunc_5 (statedead.cpp:181), so the body is shown and the shadow on again.</summary>
    void FlagCleared()
    {
        pc.DeadFlag = true;
        pc.EnterDead(false, 1);
        bool hidden = pc.State == Player.MoveState.Dead && !pc.Visual.Visible && shadow != null && !shadow.Enabled;
        pc.DeadFlag = false;
        pc.ResetMotion();
        bool shown = pc.Visual.Visible, lit = shadow != null && shadow.Enabled;
        GD.Print($"player death: dead flag cleared, then a teleport: {pc.State}, body shown {shown}, shadow on {lit}");
        Expect(hidden && pc.State == Player.MoveState.Idle && shown && lit,
            $"dead flag cleared then a teleport: dead and hidden first {hidden}, {pc.State}, body shown {shown}, shadow on {lit}");
    }

    /// <summary>A body the own FieldAddUser added dead: the load enters its queued StateFall past the dead flag (pcbase.cpp:922,
    /// :3557-3567, 792), so it falls with gravity and JUMP_FALL, stays in the fall on the ground (the touchdown's land
    /// refused, statefall.cpp:218) and takes no move input; the Revival leaves it.</summary>
    void AddedDead()
    {
        pc.ResetMotion();
        pc.GlobalPosition = new Vector3(0, 150, 0);
        pc.DeadFlag = true;
        pc.EnterLoadFall();
        var entered = pc.State;
        pc.Input2 = new Vector2(0, 1);
        Steps(120);
        pc.Input2 = Vector2.Zero;
        var at = pc.GlobalPosition;
        string fall = pc.Anims?.Name(Act.JumpFall);
        GD.Print($"player death: added dead: entered {entered}, after 2 s {pc.State} at height {at.Y:0.##}, moved {Flat(at, Vector3.Zero):0.##}, anim {pc.CurrentAnim} (fall {fall})");
        Expect(entered == Player.MoveState.Fall && pc.State == Player.MoveState.Fall, $"added dead: entered {entered}, then {pc.State}");
        Expect(at.Y < 5f && Flat(at, Vector3.Zero) < 0.01f, $"added dead: height {at.Y:0.##}, moved {Flat(at, Vector3.Zero):0.##}");
        Expect(fall == null || pc.CurrentAnim == fall, $"added dead: anim {pc.CurrentAnim}, not {fall}");
        pc.DeadFlag = false;
        pc.EnterRevival();
        int n = 0;
        while (pc.State == Player.MoveState.Revival && n < 600) { Steps(1); n++; }
        Expect(pc.State == Player.MoveState.Idle, $"added dead, after the revival: {pc.State}");

        // the DeadUser after the load: StateDead from the held fall (vfunc_59(0xc) passes the dead gate)
        pc.ResetMotion();
        pc.GlobalPosition = new Vector3(0, 5, 0);
        pc.DeadFlag = true;
        pc.EnterLoadFall();
        Steps(30);
        pc.EnterDead(false, 1);
        Expect(pc.State == Player.MoveState.Dead && !pc.Visual.Visible, $"added dead, then the death: {pc.State}, body shown {pc.Visual.Visible}");
        pc.DeadFlag = false;
        pc.LeaveDeath();

        // the flag cleared without a revival (health back): the next touchdown's vfunc_59(4) is no longer refused, so the
        // held fall lands and goes on to idle
        pc.ResetMotion();
        pc.GlobalPosition = new Vector3(0, 5, 0);
        pc.DeadFlag = true;
        pc.EnterLoadFall();
        Steps(30);
        var held = pc.State;
        pc.DeadFlag = false;
        bool landed = false;
        n = 0;
        while (pc.State != Player.MoveState.Idle && n < 300) { Steps(1); landed |= pc.State == Player.MoveState.Land; n++; }
        Expect(held == Player.MoveState.Fall && landed && pc.State == Player.MoveState.Idle,
            $"added dead, flag cleared: held {held}, landed {landed}, then {pc.State}");
        pc.ResetMotion();
    }

    /// <summary>A body the own FieldAddUser added alive: the load's queued StateFall (pcbase.cpp:922, :3557-3567, 792) is
    /// entered too, its touchdown enters StateLand (statefall.cpp:218) and the land's end the idle. A repeat add on the same
    /// body (a new MyPC) falls again, also from a death left over: the death is left for the fall.</summary>
    void AddedAlive()
    {
        pc.ResetMotion();
        pc.DeadFlag = false;
        pc.GlobalPosition = new Vector3(0, 0, 0);
        pc.EnterLoadFall();
        var entered = pc.State;
        bool landed = false;
        int n = 0;
        while (pc.State != Player.MoveState.Idle && n < 300) { Steps(1); landed |= pc.State == Player.MoveState.Land; n++; }
        GD.Print($"player death: added alive: entered {entered}, landed {landed}, {pc.State} after {n} frames");
        Expect(entered == Player.MoveState.Fall && landed && pc.State == Player.MoveState.Idle,
            $"added alive: entered {entered}, landed {landed}, then {pc.State}");

        pc.ResetMotion();
        pc.GlobalPosition = new Vector3(0, 0, 0);
        pc.EnterDead(false, 1);
        pc.EnterAddedAgain();
        entered = pc.State;
        bool shown = pc.Visual.Visible;
        landed = false;
        n = 0;
        while (pc.State != Player.MoveState.Idle && n < 300) { Steps(1); landed |= pc.State == Player.MoveState.Land; n++; }
        Expect(entered == Player.MoveState.Fall && shown && landed && pc.State == Player.MoveState.Idle,
            $"added again alive after a death: entered {entered}, body shown {shown}, landed {landed}, then {pc.State}");
        pc.ResetMotion();
        AddedAgainInSkill();
        AddedAgainMidJump();
        AddedAgainInFall();
        AddedAgainDead();
    }

    /// <summary>The own FieldAddUser again mid-jump: the old body is dropped without StateJump::vfunc_5, so no
    /// SendStateChange(1, 6) goes out (statejump.cpp:157); the new body falls, lands and idles.</summary>
    void AddedAgainMidJump()
    {
        var changes = new List<(byte, byte)>();
        void Change(byte mode, byte arg, Vector3 _) => changes.Add((mode, arg));
        pc.StateChangeOut += Change;
        try
        {
            pc.GlobalPosition = new Vector3(0, 0, 0);
            Steps(10);
            pc.JumpHeld = true;
            Steps(2);
            pc.JumpHeld = false;
            Steps(4);
            var before = pc.State;
            bool started = changes.Contains((0, 6));
            changes.Clear();
            pc.EnterAddedAgain();
            var entered = pc.State;
            bool sentAtAdd = changes.Contains((1, 6));
            bool landed = false;
            int n = 0;
            while (pc.State != Player.MoveState.Idle && n < 300) { Steps(1); landed |= pc.State == Player.MoveState.Land; n++; }
            GD.Print($"player death: added again mid-jump: {before} (jump sent {started}) -> {entered}, (1,6) sent {sentAtAdd}, landed {landed}, {pc.State}");
            Expect(before == Player.MoveState.Jump && started, $"added again mid-jump: not jumping first ({before}, jump sent {started})");
            Expect(!sentAtAdd, "added again mid-jump: the old body's jump exit sent SendStateChange(1, 6)");
            Expect(entered == Player.MoveState.Fall && landed && pc.State == Player.MoveState.Idle,
                $"added again mid-jump: entered {entered}, landed {landed}, then {pc.State}");
            // an ordinary jump still sends its exit
            changes.Clear();
            pc.JumpHeld = true;
            Steps(2);
            pc.JumpHeld = false;
            n = 0;
            while (pc.State != Player.MoveState.Idle && n < 300) { Steps(1); n++; }
            Expect(changes.Contains((1, 6)), $"a jump after the add: no SendStateChange(1, 6) ({string.Join(",", changes)})");
        }
        finally { pc.StateChangeOut -= Change; }
        pc.ResetMotion();
    }

    static readonly FieldInfo FallStart = typeof(Player).GetField("fallStartY", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>The own FieldAddUser again mid-fall: the new MyPC's manager starts at state 0 (statemanager.cpp:195), so its
    /// load's ChangeState(5) enters the fall again: the fall start is where the body is, JUMP_FALL starts over.</summary>
    void AddedAgainInFall()
    {
        pc.ResetMotion();
        pc.DeadFlag = false;
        pc.GlobalPosition = new Vector3(0, 3000, 0);
        pc.EnterLoadFall();
        Steps(12);
        var before = pc.State;
        float startBefore = (float)FallStart.GetValue(pc);
        double posBefore = pc.Anim?.CurrentAnimationPosition ?? 0;
        float y = pc.GlobalPosition.Y;
        pc.EnterAddedAgain();
        float startAfter = (float)FallStart.GetValue(pc);
        double posAfter = pc.Anim?.CurrentAnimationPosition ?? 0;
        string fall = pc.Anims?.Name(Act.JumpFall);
        GD.Print($"player death: added again in a fall: {before}, start {startBefore:0.##} -> {startAfter:0.##} at {y:0.##}, anim {pc.CurrentAnim} at {posBefore:0.###} -> {posAfter:0.###}");
        Expect(before == Player.MoveState.Fall && pc.State == Player.MoveState.Fall && Mathf.Abs(startAfter - y) < 0.01f && startBefore > y + 1f,
            $"added again in a fall: {before} -> {pc.State}, fall start {startBefore:0.##} -> {startAfter:0.##} at {y:0.##}");
        Expect(fall == null || (pc.CurrentAnim == fall && posAfter < 0.01 && posBefore > 0.05),
            $"added again in a fall: anim {pc.CurrentAnim} ({fall}) at {posBefore:0.###} -> {posAfter:0.###}");
        int n = 0;
        while (pc.State != Player.MoveState.Idle && n < 600) { Steps(1); n++; }
        Expect(pc.State == Player.MoveState.Idle, $"added again in a fall, then: {pc.State}");
        pc.ResetMotion();
    }

    /// <summary>The own FieldAddUser again while dead: the new body was never in StateDead; its load's fall goes past the dead
    /// gate (pc.cpp:1189-1193), so it is shown with its shadow, falls and holds the fall on the ground until the Revival.</summary>
    void AddedAgainDead()
    {
        pc.ResetMotion();
        pc.GlobalPosition = new Vector3(0, 0, 0);
        pc.DeadFlag = true;
        pc.EnterDead(false, 1);
        bool hidden = pc.State == Player.MoveState.Dead && !pc.Visual.Visible;
        pc.EnterAddedAgain();
        var entered = pc.State;
        bool shown = pc.Visual.Visible, lit = shadow == null || shadow.Enabled;
        Steps(60);
        GD.Print($"player death: added again dead: dead and hidden {hidden} -> {entered}, shown {shown}, shadow {lit}, after 1 s {pc.State}");
        Expect(hidden && entered == Player.MoveState.Fall && shown && lit && pc.State == Player.MoveState.Fall,
            $"added again dead: dead and hidden {hidden}, entered {entered}, shown {shown}, shadow {lit}, then {pc.State}");
        pc.DeadFlag = false;
        pc.EnterRevival();
        int n = 0;
        while (pc.State != Player.MoveState.Idle && n < 600) { Steps(1); n++; }
        Expect(pc.State == Player.MoveState.Idle, $"added again dead, after the revival: {pc.State}");
        pc.ResetMotion();
    }

    /// <summary>The own FieldAddUser again while a skill runs: the new MyPC holds no StateSkill (the old body is dropped
    /// without vfunc_5), so the skill's sequence ends and the body falls, lands and idles.</summary>
    void AddedAgainInSkill()
    {
        pc.GlobalPosition = new Vector3(0, 0, 0);
        Steps(2);
        bool cast = pc.PlaySkillSequence("attack_01_a", 1f, default(Ms2.Net.Replay.CastMove), pc.FacingRotZ);
        Steps(3);
        string before = pc.SkillSequence;
        Expect(cast && before != null, $"added again in a skill: no skill sequence before ({cast}, '{before}')");
        pc.EnterAddedAgain();
        string after = pc.SkillSequence;
        var entered = pc.State;
        bool landed = false;
        int n = 0;
        while (pc.State != Player.MoveState.Idle && n < 300) { Steps(1); landed |= pc.State == Player.MoveState.Land; n++; }
        GD.Print($"player death: added again in a skill: '{before}' -> '{after}', entered {entered}, landed {landed}, {pc.State} after {n} frames, skill '{pc.SkillSequence}'");
        Expect(after == null && pc.SkillSequence == null && entered == Player.MoveState.Fall && landed && pc.State == Player.MoveState.Idle,
            $"added again in a skill: skill '{after}' then '{pc.SkillSequence}', entered {entered}, landed {landed}, then {pc.State}");
        pc.ResetMotion();
    }

    /// <summary>
    /// OnStateFallDamage's vfunc_59(0x1f) on the own PC (scenestategame.cpp:5823-5825): StateFallDamage plays FALL_DAMAGE
    /// once, holds the body still, goes to StateWalk on a held move and to StateIdle when the sequence ends; a dead PC
    /// stays out of it.
    /// </summary>
    void FallDamage()
    {
        var enter = typeof(Player).GetMethod("EnterFallDamage", BindingFlags.Instance | BindingFlags.Public);
        Expect(enter != null, "no fall damage state on the own PC");
        if (enter == null) return;
        string seq = pc.Anims.Name(Act.FallDamage);
        Expect(seq != null && pc.Anim.HasAnimation(seq), $"the body has no FALL_DAMAGE sequence ('{seq}')");
        if (seq == null) return;
        pc.Input2 = Vector2.Zero;
        Steps(10);
        sent.Clear();
        var at = pc.GlobalPosition;
        enter.Invoke(pc, null);
        bool entered = Player.StateId(pc.State) == 0x1f && pc.CurrentAnim == seq;
        Steps(10);
        bool held = Player.StateId(pc.State) == 0x1f && Flat(pc.GlobalPosition, at) < 0.01f;
        bool synced = sent.Exists(r => r.State == 0x1f);
        pc.Input2 = new Vector2(0, 1);
        Steps(1);
        bool walked = pc.State == Player.MoveState.Walk;
        pc.Input2 = Vector2.Zero;
        Steps(10);
        enter.Invoke(pc, null);
        int len = (int)(pc.Anim.GetAnimation(seq).Length / Dt) + 10;
        Steps(len);
        bool idled = pc.State == Player.MoveState.Idle;
        pc.DeadFlag = true;
        pc.EnterDead(false, 1);
        enter.Invoke(pc, null);
        bool deadKept = pc.State == Player.MoveState.Dead;
        pc.DeadFlag = false;
        pc.ResetMotion();
        GD.Print($"player death: fall damage '{seq}': entered {entered}, held {held}, synced {synced}, walked {walked}, idle at the end {idled}, dead kept {deadKept}");
        Expect(entered && held && synced && walked && idled && deadKept,
            $"fall damage: entered {entered}, held {held}, synced {synced}, walked {walked}, idle at the end {idled}, dead kept {deadKept}");
    }

    /// <summary>StateObserver (0x3f) exit preserves dead, field-hidden, and buff-alpha-0 ghost body/shadow state.</summary>
    void ObserverExitVisibility()
    {
        // Dead player entering and leaving observer keeps body hidden and shadow disabled
        pc.DeadFlag = true;
        pc.EnterDead(false, 1);
        pc.EnterObserver(10);
        pc.LeaveObserver();
        bool deadBodyHidden = !pc.BodyVisible;
        bool deadShadowOff = shadow != null && !shadow.Enabled;
        pc.DeadFlag = false;
        pc.LeaveDeath();

        // Field-hidden player keeps body hidden and shadow Off while shadow Enabled restores
        pc.SetHideReason(Player.HideReasonField, true);
        pc.EnterObserver(10);
        pc.LeaveObserver();
        bool fieldBodyHidden = !pc.BodyVisible;
        bool fieldShadowHidden = shadow != null && shadow.Enabled && !pc.ShadowShown;
        pc.SetHideReason(Player.HideReasonField, false);

        // Buff alpha-0 ghost keeps body hidden and shadow disabled
        pc.SetHideReason(Net.RemoteLayer.BuffHideReason, true);
        FieldShadows.SetShadowEnabled(pc, false);
        pc.EnterObserver(10);
        pc.LeaveObserver();
        bool ghostBodyHidden = !pc.BodyVisible;
        bool ghostShadowOff = shadow != null && !shadow.Enabled && !pc.ShadowShown;
        pc.SetHideReason(Net.RemoteLayer.BuffHideReason, false);
        FieldShadows.SetShadowEnabled(pc, true);

        // Revive-in-place dead player keeps body visible and shadow disabled on observer exit
        pc.DeadFlag = true;
        pc.EnterDead(true, 1);
        pc.EnterObserver(10);
        pc.LeaveObserver();
        bool inPlaceKept = pc.BodyVisible && shadow != null && !shadow.Enabled;
        pc.DeadFlag = false;
        pc.LeaveDeath();

        // Direct 0x3f -> 0x18 revival while DeadFlag is still true (Inbound.Revival before PlayerStat)
        pc.DeadFlag = true;
        pc.EnterDead(false, 1);
        pc.EnterObserver(10);
        pc.EnterRevival();
        bool revFlagDuring = pc.State == Player.MoveState.Revival && pc.BodyVisible && shadow != null && shadow.Enabled && pc.ShadowShown;
        pc.DeadFlag = false;
        for (int i = 0; i < 120 && pc.State == Player.MoveState.Revival; i++) Steps(1);
        bool revFlagAfter = pc.State == Player.MoveState.Idle && pc.BodyVisible && shadow != null && shadow.Enabled && pc.ShadowShown;

        // Direct 0x3f -> 0x18 revival after DeadFlag was already cleared (PlayerStat before Inbound.Revival)
        pc.DeadFlag = true;
        pc.EnterDead(false, 1);
        pc.EnterObserver(10);
        pc.DeadFlag = false;
        pc.EnterRevival();
        bool revClearDuring = pc.State == Player.MoveState.Revival && pc.BodyVisible && shadow != null && shadow.Enabled && pc.ShadowShown;
        for (int i = 0; i < 120 && pc.State == Player.MoveState.Revival; i++) Steps(1);
        bool revClearAfter = pc.State == Player.MoveState.Idle && pc.BodyVisible && shadow != null && shadow.Enabled && pc.ShadowShown;

        // Alive normal player restores body and shadow
        pc.EnterObserver(10);
        pc.LeaveObserver();
        bool aliveRestored = pc.BodyVisible && shadow != null && shadow.Enabled && pc.ShadowShown;

        GD.Print($"player death: observer exit: dead({deadBodyHidden},{deadShadowOff}) inPlace({inPlaceKept}) field({fieldBodyHidden},{fieldShadowHidden}) ghost({ghostBodyHidden},{ghostShadowOff}) revFlag({revFlagDuring},{revFlagAfter}) revClear({revClearDuring},{revClearAfter}) alive({aliveRestored})");
        Expect(deadBodyHidden && deadShadowOff && inPlaceKept && fieldBodyHidden && fieldShadowHidden && ghostBodyHidden && ghostShadowOff && revFlagDuring && revFlagAfter && revClearDuring && revClearAfter && aliveRestored,
            $"observer exit: dead({deadBodyHidden},{deadShadowOff}) inPlace({inPlaceKept}) field({fieldBodyHidden},{fieldShadowHidden}) ghost({ghostBodyHidden},{ghostShadowOff}) revFlag({revFlagDuring},{revFlagAfter}) revClear({revClearDuring},{revClearAfter}) alive({aliveRestored})");
    }

    /// <summary>UIHudEntity::Entity::vfunc_8 (uihudentity.cpp:195-213): StateObserver (0x3f) hides own nameplate even while dead.</summary>
    void ObserverNameTag()
    {
        pc.DeadFlag = true;
        pc.EnterDead(false, 1);
        bool deadShowsTag = !pc.HidesNameTag;
        pc.EnterObserver(10);
        bool deadEnteredObs = pc.State == Player.MoveState.Observer;
        bool deadObserverHidesTag = pc.HidesNameTag;
        pc.LeaveObserver();
        bool deadLeftToDead = pc.State == Player.MoveState.Dead;
        bool deadAfterLeaveShowsTag = !pc.HidesNameTag;
        pc.DeadFlag = false;
        pc.LeaveDeath();

        pc.EnterObserver(10);
        bool aliveObserverHidesTag = pc.HidesNameTag;
        pc.LeaveObserver();
        bool aliveAfterLeaveShowsTag = !pc.HidesNameTag;

        pc.BuffHidden = true;
        bool buffHiddenHidesTag = pc.HidesNameTag;
        pc.BuffHidden = false;

        // Revive straight from StateObserver while DeadFlag is still true (Inbound.Revival before PlayerStat)
        pc.DeadFlag = true;
        pc.EnterDead(false, 1);
        pc.EnterObserver(10);
        pc.EnterRevival();
        bool revTagDuringFlag = !pc.HidesNameTag && pc.BodyVisible && shadow != null && shadow.Enabled;
        pc.BuffHidden = true;
        bool revBuffHidesTag = pc.HidesNameTag;
        pc.BuffHidden = false;
        pc.DeadFlag = false;
        for (int i = 0; i < 120 && pc.State == Player.MoveState.Revival; i++) Steps(1);
        bool revTagAfterFlag = pc.State == Player.MoveState.Idle && !pc.HidesNameTag && pc.BodyVisible && shadow != null && shadow.Enabled;

        // Revive straight from StateObserver when DeadFlag already cleared before EnterRevival
        pc.DeadFlag = true;
        pc.EnterDead(false, 1);
        pc.EnterObserver(10);
        pc.DeadFlag = false;
        pc.EnterRevival();
        bool revTagDuringClear = !pc.HidesNameTag && pc.BodyVisible && shadow != null && shadow.Enabled;
        for (int i = 0; i < 120 && pc.State == Player.MoveState.Revival; i++) Steps(1);
        bool revTagAfterClear = pc.State == Player.MoveState.Idle && !pc.HidesNameTag && pc.BodyVisible && shadow != null && shadow.Enabled;

        GD.Print($"player death: observer nametag: deadShows {deadShowsTag}, deadEnteredObs {deadEnteredObs}, deadObsHides {deadObserverHidesTag}, deadLeftToDead {deadLeftToDead}, deadLeaveShows {deadAfterLeaveShowsTag}, aliveObsHides {aliveObserverHidesTag}, aliveLeaveShows {aliveAfterLeaveShowsTag}, buffHides {buffHiddenHidesTag}, revFlag({revTagDuringFlag},{revBuffHidesTag},{revTagAfterFlag}), revClear({revTagDuringClear},{revTagAfterClear})");
        Expect(deadShowsTag && deadEnteredObs && deadObserverHidesTag && deadLeftToDead && deadAfterLeaveShowsTag && aliveObserverHidesTag && aliveAfterLeaveShowsTag && buffHiddenHidesTag && revTagDuringFlag && revBuffHidesTag && revTagAfterFlag && revTagDuringClear && revTagAfterClear,
            $"observer nametag: revFlag({revTagDuringFlag},{revBuffHidesTag},{revTagAfterFlag}), revClear({revTagDuringClear},{revTagAfterClear})");
    }

    void Finish()
    {
        SetProcess(false);
        GD.Print($"player death: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
