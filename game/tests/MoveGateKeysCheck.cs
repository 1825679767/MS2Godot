using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/move_gate_keys.tscn) of Unk_PCMove::FUN_141683ef0 (@0x141683ef0, unit_141682f80.cpp:495-518)
/// on the own player's key and click reads (Ms2.Ui.InputBlock):
/// - with the jump key (C) held the body jumps; in cube mode 1 (:513-514, PC::FUN_1416596d0) it does not, while the
///   construction guide's read (MoveInput.ReadGuide) still gets the key;
/// - in cube mode 1 with "opposite keys: last pressed wins" on, the guide's read keeps its own key order: left held, then
///   right pressed, the guide goes right while the own pc's blocked read forgets its order each frame;
/// - a click move walks the body; under a stun (m_ready 0) FUN_141683900 (:428-430) gives it no direction and the body
///   stays put;
/// - the click walk's ledge jump (MouseJumpRequest, FUN_140ad2830) does not jump a stunned body; the click walk pauses under
///   the stun with no direction and goes on after it; cube mode 1 ends it even under a state flag (mousecontroller.cpp:726-729);
/// - the arcade's input off (OnPlayArcade mode 14, scenestategame.cpp:8292-8304) stops a walking body and holds it with the
///   move key down; input on walks again.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class MoveGateKeysCheck : Node3D
{
    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    Player pc;
    MethodInfo step;
    int frames;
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
        pc.ScriptDriven = false;
        pc.BoundsMin = new Vector3(-2000, -2000, -1000);
        pc.BoundsMax = new Vector3(2000, 2000, 1000);
        pc.GlobalPosition = new Vector3(0, 5, 0);
        step = typeof(Player).GetMethod("Step", BindingFlags.Instance | BindingFlags.NonPublic);
    }

    void Steps(int n, Vector2 click = default)
    {
        for (int i = 0; i < n; i++)
        {
            pc.MouseInput = click;
            step.Invoke(pc, new object[] { (double)Dt });
            pc.Anim.Advance(Dt);
        }
    }

    void Expect(bool ok, string what) { if (!ok) fails.Add(what); }

    /// <summary>A key event, flushed at once: the steps run inside one frame, before the engine's own flush.</summary>
    static void Key(Key k, bool down)
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = down });
        Input.FlushBufferedEvents();
    }

    static float Flat(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();

    void Jumps()
    {
        Steps(30);   // settle on the floor
        float floor = pc.GlobalPosition.Y;
        Key(Godot.Key.C, true);
        Steps(10);
        Expect(pc.GlobalPosition.Y > floor + 5, $"the jump key held: body at {pc.GlobalPosition.Y}, floor {floor}");
        Key(Godot.Key.C, false);
        Steps(120);
        Expect(Mathf.Abs(pc.GlobalPosition.Y - floor) < 1, $"landed after the jump: {pc.GlobalPosition.Y}, floor {floor}");
    }

    void CubeMode1()
    {
        float floor = pc.GlobalPosition.Y;
        pc.Craft = new Player.CraftStance { InCubeMode = true, CubeMode1 = true };
        Key(Godot.Key.C, true);
        Steps(10);
        Expect(Mathf.Abs(pc.GlobalPosition.Y - floor) < 0.5f && pc.State != Player.MoveState.Jump,
            $"cube mode 1 with the jump key held: body at {pc.GlobalPosition.Y} in {pc.State}, floor {floor}");
        Expect(!MoveInput.Read().Jump, "cube mode 1: the own key read gets the jump key");
        Expect(MoveInput.ReadGuide().Jump, "cube mode 1: the construction guide's read misses the jump key");
        Key(Godot.Key.C, false);
        bool keepLastWins = Settings.OppositeKeysLastWins;
        Settings.OppositeKeysLastWins = true;
        try
        {
            // the frame's order: Player.Step's Read, then LiveSession.OwnGuideMove's ReadGuide
            Key(Godot.Key.Left, true);
            MoveInput.Read(); MoveInput.ReadGuide();
            Key(Godot.Key.Right, true);
            MoveInput.Read();
            var guide = MoveInput.ReadGuide();
            Expect(guide.Move.X > 0, $"cube mode 1, last pressed wins: left held, right pressed, the guide reads x {guide.Move.X}");
        }
        finally
        {
            Settings.OppositeKeysLastWins = keepLastWins;
            Key(Godot.Key.Left, false);
            Key(Godot.Key.Right, false);
        }
        pc.Craft = default;
        Steps(5);
    }

    void StunnedClick()
    {
        var start = pc.GlobalPosition;
        Steps(30, new Vector2(0, 1));
        Expect(Flat(pc.GlobalPosition, start) > 20, $"the click move walks: moved {Flat(pc.GlobalPosition, start)}");
        Steps(30);
        var keep = Ms2.Ui.InputBlock.OwnStunned;
        Ms2.Ui.InputBlock.OwnStunned = () => true;
        try
        {
            start = pc.GlobalPosition;
            Steps(30, new Vector2(0, 1));
            Expect(Flat(pc.GlobalPosition, start) < 0.5f, $"a stun with the click move held: moved {Flat(pc.GlobalPosition, start)}");
            float floor = pc.GlobalPosition.Y;
            for (int i = 0; i < 10; i++) { pc.MouseJumpRequest = true; Steps(1); }
            Expect(pc.State != Player.MoveState.Jump && Mathf.Abs(pc.GlobalPosition.Y - floor) < 0.5f,
                $"a stun with the click walk's jump asked: {pc.State} at {pc.GlobalPosition.Y}, floor {floor}");
        }
        finally { Ms2.Ui.InputBlock.OwnStunned = keep; }
        Steps(60);
    }

    void ClickWalkGate()
    {
        var cam = new Camera3D();
        AddChild(cam);
        var mm = new MouseMove(pc, cam);
        AddChild(mm);
        mm.SetProcess(false);
        try
        {
            mm.Go(pc.GlobalPosition + new Vector3(1500, 0, 0));
            mm._Process(Dt);
            Expect(mm.Moving && pc.MouseInput != Vector2.Zero, "the click walk did not start");
            var keep = Ms2.Ui.InputBlock.OwnStunned;
            Ms2.Ui.InputBlock.OwnStunned = () => true;
            try
            {
                mm._Process(Dt);
                Expect(mm.Moving && pc.MouseInput == Vector2.Zero, $"a stun under the click walk: moving {mm.Moving}, direction {pc.MouseInput}");
            }
            finally { Ms2.Ui.InputBlock.OwnStunned = keep; }
            mm._Process(Dt);
            Expect(mm.Moving && pc.MouseInput != Vector2.Zero, "the click walk did not go on after the stun");
            pc.AddStateFlags(Ms2.Ui.KeyInputLayers.MoveStateFlag);
            pc.Craft = new Player.CraftStance { InCubeMode = true, CubeMode1 = true };
            try
            {
                mm._Process(Dt);
                Expect(!mm.Moving, "cube mode 1 under a state flag kept the click walk");
            }
            finally
            {
                pc.Craft = default;
                pc.RemoveStateFlags(Ms2.Ui.KeyInputLayers.MoveStateFlag);
            }
        }
        finally
        {
            pc.MouseInput = Vector2.Zero;
            mm.QueueFree();
            cam.QueueFree();
        }
    }

    void ArcadeInputOff()
    {
        Key(Godot.Key.Up, true);
        Steps(20);
        Expect(pc.State == Player.MoveState.Walk, $"the move key held: {pc.State}");
        var arcade = new Ms2.Ui.Hud.PlayArcadeHud();
        var host = new ArcadeHost(pc);
        arcade.OnInputMode(false, host);
        try
        {
            var start = pc.GlobalPosition;
            Steps(30);
            Expect(Flat(pc.GlobalPosition, start) < 0.5f && !pc.CanAct,
                $"the arcade's input off with the move key held: moved {Flat(pc.GlobalPosition, start)}, flags {pc.StateFlags:x}");
        }
        finally { arcade.OnInputMode(true, host); }
        var from = pc.GlobalPosition;
        Steps(30);
        Expect(Flat(pc.GlobalPosition, from) > 20 && pc.CanAct, $"the arcade's input on again: moved {Flat(pc.GlobalPosition, from)}");
        Key(Godot.Key.Up, false);
        Steps(10);
    }

    public override void _Process(double delta)
    {
        if (++frames != 5) return;
        try { Jumps(); CubeMode1(); StunnedClick(); ClickWalkGate(); ArcadeInputOff(); }
        catch (System.Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        Key(Godot.Key.C, false);
        Key(Godot.Key.Up, false);
        SetProcess(false);
        bool ok = fails.Count == 0;
        GD.Print($"move gate keys: {(ok ? "ok" : "FAIL")}{(ok ? "" : ": " + string.Join("; ", fails))}");
        GetTree().Quit(ok ? 0 : 1);
    }

    /// <summary>The HUD's arcade host (HudScene.PlayArcadeHudHost) on the test body: mode 14 reaches the pc through it.</summary>
    sealed class ArcadeHost(Player p) : Ms2.Ui.Hud.IPlayArcadeHudHost
    {
        public bool HasLocalPlayer => true;
        public void SetMainPlayerInfoHide(uint mask, bool show) { }
        public void SetUpperHpBarLoaded(bool loaded) { }
        public void SetKillCountLoaded(bool loaded) { }
        public void SetMovieLayerVisible(int layer, bool visible) { }
        public void SetOwnNameTagHidden(bool hidden) { }
        public void RefreshOwnHpBar() { }
        public void ZeroOwnMotion() => p.ZeroMotion();
        public void SetOwnStateFlags(uint flags, bool on)
        {
            if (on) p.AddStateFlags(flags);
            else p.RemoveStateFlags(flags);
        }
    }
}
