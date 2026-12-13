using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/chain_swing.tscn) of the worn PhysX chains (<see cref="Look.ChainSwing"/>, GitHub issue #122:
/// capes hung rigid). The starter look with the King Mantle cape (11800015, a cape of two strands of four bodies) put on:
/// <list type="bullet">
/// <item>the cape's skeleton carries a swing;</item>
/// <item>standing, the cape's dynamic bones move (gravity settles the chain, the cape wind sways it);</item>
/// <item>set off forward at a run's 350 units/s for half a second, the strand ends swing back off their drape and stay on the
/// body, and the kinematic bones keep their place on it.</item>
/// </list>
/// Then the bench: <see cref="BenchCount"/> dressed bodies, each with the cape, walking for <see cref="BenchFrames"/> frames:
/// the swings' own time per character (in-modifier Stopwatch) and the managed bytes they allocate per frame (must be 0).
/// With CHAIN_SWING_SHOTS=&lt;dir&gt; (on a display) a side camera follows the first body and saves frames of the stand and the
/// run there (stand-NN.png, run-NN.png); CHAIN_SWING_OFF=1 turns the swings off first (the rigid cape of before).
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when it holds, else 1.
/// </summary>
public partial class ChainSwingCheck : Node3D
{
    const int Cape = 11800015;
    const int BenchCount = 32;
    const int BenchFrames = 300;

    public override async void _Ready()
    {
        var fails = new List<string>();
        try { await Run(fails); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"chain swing: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async System.Threading.Tasks.Task Run(List<string> fails)
    {
        Engine.MaxFps = 60;   // the moves below are per 1/60 s frame
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var (probe, _, md, bodyDir) = Look.PlayerLook.Build(builder, packs);
        int gender = bodyDir == "male" ? 0 : 1;
        probe.Free();
        var worn = Look.PlayerLook.OfflineWorn.Where(i => i.Slot != EquipSlot.MT).Append(new EquipItem { Id = Cape, Uid = 9001, Slot = EquipSlot.MT }).ToList();
        var equip = new EquipApplier(packs, builder);

        Node3D Dressed(Vector3 at)
        {
            var v = builder.Build(md, "Caped");
            v.Position = at;
            AddChild(v);
            equip.Apply(v, md, gender, worn);
            return v;
        }

        var shotDir = System.Environment.GetEnvironmentVariable("CHAIN_SWING_SHOTS");
        Camera3D cam = null;
        void Shoot(string name)
        {
            if (cam == null) return;
            GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(shotDir, name + ".png"));
        }

        // ---- one body: the swing moves the cape ----
        var body = Dressed(Vector3.Zero);
        await Frames(5);
        var swings = new List<Look.ChainSwing>();
        Collect(body, swings);
        if (swings.Count == 0)
        {
            fails.Add($"cape {Cape} worn: no swing on any skeleton (the cape's bones keep their rest pose)");
            return;
        }
        if (System.Environment.GetEnvironmentVariable("CHAIN_SWING_OFF") == "1")
            foreach (var s in swings) s.Active = false;   // the old code's look, for the before frames: the bones keep their rest pose
        var sw = swings[0];
        var skel = (Skeleton3D)sw.GetParent();
        var sim = sw.Sim;
        var dyn = Enumerable.Range(0, sim.Count).Where(i => !sim.Body(i).Kinematic).ToArray();
        var kin = Enumerable.Range(0, sim.Count).Where(i => sim.Body(i).Kinematic).ToArray();
        // the strand ends: dynamic bodies no other body hangs on
        var leaves = dyn.Where(i => !dyn.Any(k => sim.Body(k).Parent == i)).ToArray();
        GD.Print($"chain swing: cape {Cape} {sim.Count} bodies ({kin.Length} kinematic, {dyn.Length} dynamic, {leaves.Length} strands) on {skel.Name}");

        // the drawn pose: the skeleton puts its unmodified poses back after the skins take the modified ones, so the bones
        // are read as the skins see them, in its skeleton_updated
        var drawn = new Vector3[sim.Count];
        skel.SkeletonUpdated += () =>
        {
            if (!GodotObject.IsInstanceValid(skel)) return;
            for (int i = 0; i < drawn.Length; i++) drawn[i] = skel.GlobalTransform * skel.GetBoneGlobalPose(sim.Body(i).Bone).Origin;
        };
        await Frames(2);
        Vector3 BonePos(int i) => drawn[i];
        if (!string.IsNullOrEmpty(shotDir))
        {
            System.IO.Directory.CreateDirectory(shotDir);
            cam = new Camera3D { Fov = 40, Far = 5000 };
            AddChild(cam);
            AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-50, 30, 0) });
            AddChild(new WorldEnvironment { Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.55f, 0.6f, 0.65f), AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.6f, 0.6f, 0.6f) } });
        }
        void Aim(Vector3 side)
        {
            if (cam == null) return;
            var at = body.GlobalPosition + new Vector3(0, 70, 0);
            cam.GlobalPosition = at + side * 420 + new Vector3(0, 60, 0);
            cam.LookAt(at, Vector3.Up);
        }
        Vector3[] Rest(int[] set) => set.Select(i => BonePos(i) - body.GlobalPosition).ToArray();

        var drape = Vector3.Zero;
        foreach (int i in leaves) drape += RestGlobal(skel, sim.Body(i).Bone).Origin;
        foreach (int i in kin) drape -= RestGlobal(skel, sim.Body(i).Bone).Origin * leaves.Length / kin.Length;
        var back = skel.GlobalTransform.Basis * drape;
        back.Y = 0;
        back = back.Normalized();
        var sideOn = (back.Cross(Vector3.Up).Normalized() + back).Normalized();   // the camera: behind and to the side
        Aim(sideOn);

        // standing: gravity and wind move the dynamic bones from their authored pose
        var authored = dyn.Select(i => skel.GlobalTransform * RestGlobal(skel, sim.Body(i).Bone).Origin - body.GlobalPosition).ToArray();
        float settled = 0, sway = 0;
        var prev = Rest(dyn);
        for (int f = 0; f < 120; f++)
        {
            await Frames(1);
            if (f % 12 == 0) Shoot($"stand-{f / 12:00}");
            var now = Rest(dyn);
            for (int k = 0; k < dyn.Length; k++) sway = Math.Max(sway, now[k].DistanceTo(prev[k]));
            prev = now;
        }
        for (int k = 0; k < dyn.Length; k++) settled = Math.Max(settled, prev[k].DistanceTo(authored[k]));
        GD.Print($"chain swing: standing, most a dynamic bone left its authored place {settled:F2}, most it moved in a frame {sway:F3}");
        if (settled < 1f) fails.Add($"standing: the dynamic bones stay within {settled:F2} of their authored pose (rigid)");
        if (sway < 0.01f) fails.Add($"standing: no dynamic bone moved more than {sway:F3} a frame over 2 s (no sway)");

        // running forward (away from the side the cape hangs on, its authored drape) at 350 units/s for 0.5 s: the strands
        // swing back as the body sets off and stay on it. At a steady run they hang near their drape again: the PhysX bodies'
        // angular damping (50 to 300 per second on the king mantle) takes most of a body's turn relative to its joint each step.
        float Behind(int i) => (BonePos(i) - body.GlobalPosition).Dot(back);
        var standLeaves = leaves.Select(Behind).ToArray();
        var standKin = Rest(kin);
        var most = new float[leaves.Length];
        for (int f = 0; f < 30; f++)
        {
            body.Position -= back * (350f / 60);
            Aim(sideOn);
            await Frames(1);
            if (f % 3 == 0) Shoot($"run-{f / 3:00}");
            for (int k = 0; k < leaves.Length; k++) most[k] = Math.Max(most[k], Math.Abs(Behind(leaves[k]) - standLeaves[k]));
        }
        var runLeaves = leaves.Select(Behind).ToArray();
        var runKin = Rest(kin);
        for (int k = 0; k < leaves.Length; k++)
        {
            GD.Print($"chain swing: strand end {skel.GetBoneName(sim.Body(leaves[k]).Bone)} {standLeaves[k]:F2} behind standing, {runLeaves[k]:F2} running, most off {most[k]:F2}");
            if (most[k] < 2f)
                fails.Add($"running: strand end {skel.GetBoneName(sim.Body(leaves[k]).Bone)} kept within {most[k]:F2} of its drape (no trail as the body set off)");
            if (most[k] > 40f)
                fails.Add($"running: strand end {skel.GetBoneName(sim.Body(leaves[k]).Bone)} left its drape by {most[k]:F2} (the chain came off the body)");
        }
        for (int k = 0; k < kin.Length; k++)
            if (runKin[k].DistanceTo(standKin[k]) > 2f)
                fails.Add($"running: kinematic bone {skel.GetBoneName(sim.Body(kin[k]).Bone)} left the body by {runKin[k].DistanceTo(standKin[k]):F2}");
        body.QueueFree();
        await Frames(2);

        // ---- the bench ----
        Engine.MaxFps = 0;
        var bodies = new List<Node3D>();
        for (int n = 0; n < BenchCount; n++) bodies.Add(Dressed(new Vector3(n % 8 * 80, 0, n / 8 * 80)));
        await Frames(10);
        var all = new List<Look.ChainSwing>();
        foreach (var b in bodies) Collect(b, all);
        if (all.Count != BenchCount) fails.Add($"bench: {all.Count} swings on {BenchCount} caped bodies");

        // moving bodies (a back-and-forth walk), so every chain works each frame
        float t = 0;
        void Walk()
        {
            t += 1f / 60;
            for (int n = 0; n < bodies.Count; n++)
                bodies[n].Position = new Vector3(n % 8 * 80 + 60 * MathF.Sin(t * 3 + n), 0, n / 8 * 80);
        }

        // the swings' own time and managed bytes, in the modifiers (the frame pacing left out); the engine's spring bones
        // are no stand-in to time against: they run in the skeleton's deferred update, out of a script's reach, and take
        // none of the chains' PhysX parameters (per-body swing cones, damping, mass under the wind)
        for (int f = 0; f < 30; f++) { Walk(); await Frames(1); }
        long runs0 = Look.ChainSwing.Runs, ticks0 = Look.ChainSwing.Ticks, bytes0 = Look.ChainSwing.Bytes;
        for (int f = 0; f < BenchFrames; f++) { Walk(); await Frames(1); }
        long runs = Look.ChainSwing.Runs - runs0;
        double us = (Look.ChainSwing.Ticks - ticks0) * 1e6 / System.Diagnostics.Stopwatch.Frequency;
        double bytes = (double)(Look.ChainSwing.Bytes - bytes0) / BenchFrames;
        GD.Print($"chain swing bench: {all.Count} caped bodies, {BenchFrames} frames: {(runs > 0 ? us / runs : 0):F2} us per character a frame, " +
                 $"{us / BenchFrames:F0} us a frame for all, {runs} runs, swing bytes per frame {bytes:F0}");
        if (runs < (long)all.Count * BenchFrames * 9 / 10) fails.Add($"bench: {runs} swing runs over {BenchFrames} frames of {all.Count} bodies");
        if (bytes > 0) fails.Add($"bench: the swings allocate {bytes:F0} managed bytes a frame");
    }

    /// <summary>A bone's rest pose in the skeleton's space.</summary>
    static Transform3D RestGlobal(Skeleton3D s, int bone)
    {
        var t = s.GetBoneRest(bone);
        for (int p = s.GetBoneParent(bone); p >= 0; p = s.GetBoneParent(p)) t = s.GetBoneRest(p) * t;
        return t;
    }

    static void Collect(Node n, List<Look.ChainSwing> into)
    {
        if (n is Look.ChainSwing s) into.Add(s);
        for (int i = 0; i < n.GetChildCount(); i++) Collect(n.GetChild(i), into);
    }

    async System.Threading.Tasks.Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
}
