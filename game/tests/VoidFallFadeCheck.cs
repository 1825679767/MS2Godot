using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2Godot.Movement;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/void_fall_fade.tscn, game data) of the void fall fade option on the real body, at 30, 60,
/// 144 and 400 fps: the body walks off nothing over a world box whose floor lies 2000 below, falls, crosses the floor, the
/// offline server return warps it to the return point over a small floor, and it lands there.
/// - off: the dip never shows (the client's cut).
/// - on: the dip shows about 0.3 s before the crossing, is black at the crossing and until the warp, and clears 0.25 s after
///   it; the crossing frame, the warp frame and the landing frame are the same as with the option off (only the picture).
/// - a fall onto ground above the floor never shows the dip.
/// - a reload from disk (a settings import) re-applies the stored option to the live layer's frame loop.
/// Also prints the layer's per-frame cost (mean us, bytes) off and on. Quits with 0 when all hold, else 1.
/// </summary>
public partial class VoidFallFadeCheck : Node3D
{
    static readonly int[] Rates = { 30, 60, 144, 400 };
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    const float FloorZ = -1000f;
    readonly List<string> fails = new();
    readonly NxController.FaceGrids faceGrids = new();
    Player pc;
    VoidFallFadeLayer layer;
    Action<double> step;
    int frame;
    readonly double[] costUs = new double[2];
    readonly long[] costBytes = new long[2];
    readonly int[] costFrames = new int[2];

    public override void _Ready()
    {
        // the reload check runs Settings.ReloadFromDisk: never touch a live Discord socket from it
        System.Environment.SetEnvironmentVariable("MS2_DISCORD_IPC_PATH",
            System.IO.Path.Combine(ProjectSettings.GlobalizePath("user://"), "no-discord.sock"));
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var field = new FieldStub(packs);
        AddChild(field);
        // the return point's floor only: (0, 0) in field units; the fall starts 3000 away over nothing
        var floor = new StaticBody3D { CollisionLayer = 1, Position = new Vector3(0, -50, 0) };
        floor.SetMeta(FieldBuilder.GroupMeta, 0);
        var cs = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(600, 100, 600) } };
        FieldBuilder.TagGround(cs, "stone");
        floor.AddChild(cs);
        field.AddChild(floor);
        var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs);
        pc = Player.Create(visual, anim, faceGrids);
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = true;
        pc.BoundsMin = new Vector3(-1e6f, -1e6f, FloorZ);
        pc.BoundsMax = new Vector3(1e6f, 1e6f, 1e6f);
        pc.PrismMin = pc.BoundsMin;
        pc.PrismMax = pc.BoundsMax;
        pc.ValidPosition = _ => true;
        layer = new VoidFallFadeLayer(pc);
        AddChild(layer);
        layer.SetProcess(false);
        step = (Action<double>)typeof(Player).GetMethod("Step", Private).CreateDelegate(typeof(Action<double>), pc);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (++frame != 5) return;
        bool was = Settings.VoidFallFade;
        try
        {
            foreach (int fps in Rates)
            {
                var off = Fall(fps, on: false, overVoid: true);
                var on = Fall(fps, on: true, overVoid: true);
                Compare(fps, off, on);
                var ground = Fall(fps, on: true, overVoid: false);
                Check(float.IsNaN(ground.Shows), $"{fps} fps: a fall onto ground showed the dip at {ground.Shows:0.000} s");
            }
            Reload();
        }
        catch (Exception e) { fails.Add(e.ToString()); }
        Settings.VoidFallFade = was;
        for (int i = 0; i < 2; i++)
            GD.Print($"void fall fade: cost {(i == 1 ? "on " : "off")}: {costUs[i] / Math.Max(1, costFrames[i]):0.000} us a frame"
                + $" over {costFrames[i]} frames, {costBytes[i]} bytes allocated");
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "void fall fade: ok" : $"void fall fade: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    // a reload from disk (what a settings import runs) re-applies the stored option to the live layer: with the
    // option set the other way in memory, the reload brings the layer's frame loop back to the stored value
    void Reload()
    {
        Settings.ReloadFromDisk();
        bool stored = Settings.VoidFallFade;
        Settings.VoidFallFade = !stored;
        Check(layer.IsProcessing() == !stored, $"reload: the setter left the layer processing {layer.IsProcessing()}");
        Settings.ReloadFromDisk();
        Check(Settings.VoidFallFade == stored && layer.IsProcessing() == stored,
            $"reload: stored {stored}, option {Settings.VoidFallFade}, layer processing {layer.IsProcessing()}");
        GD.Print($"void fall fade: reload re-applies the stored option ({stored}): layer processing {layer.IsProcessing()}");
        layer.SetProcess(false);
    }

    struct Run
    {
        public int CrossFrame, WarpFrame, LandFrame, ShowFrame, BlackFrame, ClearFrame, Frames;
        public float Shows => ShowFrame < 0 ? float.NaN : ShowFrame;
        public bool BlackToWarp;
    }

    // one fall: from 1000 above the field's origin plane, over the void (3000 off the return floor) or over that floor
    Run Fall(int fps, bool on, bool overVoid)
    {
        float dt = 1f / fps;
        Settings.VoidFallFade = on;
        // the option's setter starts or stops the layer's frame loop (off = no per-frame call at all); the check steps it
        Check(layer.IsProcessing() == on, $"{fps} fps: the option {(on ? "on" : "off")} left the layer processing {layer.IsProcessing()}");
        layer.SetProcess(false);
        // the start is a server move (MoveByPortal, field units): the warp's StateFall leaves the last landing's ground
        // contact behind; its frame runs before the count starts, the same off and on
        pc.ServerMoveByPortal(new Vector3(overVoid ? 3000 : 0, 0, 1000), 0f);
        pc.Input2 = Vector2.Zero;
        pc.JumpHeld = false;
        step(dt);
        layer.Tick(dt);
        int warps = pc.PortalWarps;
        var r = new Run { CrossFrame = -1, WarpFrame = -1, LandFrame = -1, ShowFrame = -1, BlackFrame = -1, ClearFrame = -1, BlackToWarp = true };
        int limit = 6 * fps, k = on ? 1 : 0;
        for (int i = 0; i < limit; i++)
        {
            pc.Input2 = Vector2.Zero;
            pc.JumpHeld = false;
            step(dt);
            long b0 = GC.GetAllocatedBytesForCurrentThread();
            long t0 = Stopwatch.GetTimestamp();
            layer.Tick(dt);
            costUs[k] += (Stopwatch.GetTimestamp() - t0) * 1e6 / Stopwatch.Frequency;
            costBytes[k] += GC.GetAllocatedBytesForCurrentThread() - b0;
            costFrames[k]++;
            float a = layer.Alpha;
            if (r.CrossFrame < 0 && pc.FieldPosition.Z < FloorZ) r.CrossFrame = i;
            if (r.WarpFrame < 0 && pc.PortalWarps != warps) r.WarpFrame = i;
            if (r.LandFrame < 0 && (r.WarpFrame >= 0 || !overVoid) && pc.Grounded) r.LandFrame = i;
            if (r.ShowFrame < 0 && a > 0f) r.ShowFrame = i;
            if (r.BlackFrame < 0 && a >= 1f) r.BlackFrame = i;
            if (r.BlackFrame >= 0 && r.WarpFrame < 0 && a < 1f) r.BlackToWarp = false;
            if (r.BlackFrame >= 0 && r.ClearFrame < 0 && a == 0f) r.ClearFrame = i;
            r.Frames = i + 1;
            if (r.LandFrame >= 0 && (r.ClearFrame >= 0 || r.ShowFrame < 0) && i > r.LandFrame + fps / 2) break;
        }
        return r;
    }

    void Compare(int fps, Run off, Run on)
    {
        float dt = 1f / fps;
        string w = $"{fps} fps";
        Check(off.CrossFrame >= 0 && off.WarpFrame >= 0 && off.LandFrame >= 0,
            $"{w}: the fall did not cross ({off.CrossFrame}), warp ({off.WarpFrame}) or land ({off.LandFrame})");
        Check(off.ShowFrame < 0, $"{w}: off showed the dip at frame {off.ShowFrame}");
        // only the picture: the body's frames are the client's
        Check(on.CrossFrame == off.CrossFrame && on.WarpFrame == off.WarpFrame && on.LandFrame == off.LandFrame,
            $"{w}: on moved the body: cross {on.CrossFrame}/{off.CrossFrame}, warp {on.WarpFrame}/{off.WarpFrame}, land {on.LandFrame}/{off.LandFrame}");
        float lead = (on.CrossFrame - on.ShowFrame) * dt;
        Check(on.ShowFrame >= 0 && MathF.Abs(lead - VoidFallFade.OutSeconds) <= 2.5f * dt,
            $"{w}: the dip showed {lead:0.000} s before the crossing, want {VoidFallFade.OutSeconds}");
        Check(on.BlackFrame >= 0 && MathF.Abs(on.BlackFrame - on.CrossFrame) <= 1, $"{w}: black at frame {on.BlackFrame}, crossing {on.CrossFrame}");
        Check(on.BlackToWarp, $"{w}: the dip lightened before the warp");
        float clear = (on.ClearFrame - on.WarpFrame) * dt;
        Check(on.ClearFrame >= 0 && MathF.Abs(clear - VoidFallFade.InSeconds) <= 2.5f * dt,
            $"{w}: the dip cleared {clear:0.000} s after the warp, want {VoidFallFade.InSeconds}");
        GD.Print($"void fall fade: {w}: crossing {off.CrossFrame * dt:0.000} s, warp {off.WarpFrame * dt:0.000} s, land {off.LandFrame * dt:0.000} s"
            + $" (on: {on.CrossFrame * dt:0.000}/{on.WarpFrame * dt:0.000}/{on.LandFrame * dt:0.000});"
            + $" off: no dip; on: shows {lead:0.000} s before the crossing, black {(on.BlackFrame - on.CrossFrame) * dt:+0.000;-0.000;0} s from it,"
            + $" {(on.WarpFrame - on.CrossFrame) * dt:0.000} s black to the warp, clear {clear:0.000} s after it");
    }
}
