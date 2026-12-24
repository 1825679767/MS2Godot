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
/// Then a pony hair at a customized scale (<see cref="Pony"/>) and at size 0 (<see cref="NoSize"/>), and a crawling wearer's cape without wind (<see cref="CrawlWind"/>). Then the bench, and a town crowd timed with its swings on
/// and off (each body with the pony hair and a cape or the fox tail). The bench: <see cref="BenchCount"/> dressed bodies,
/// each with the cape, walking for <see cref="BenchFrames"/> frames:
/// the swings' own time per character (in-modifier Stopwatch) and the managed bytes they allocate per frame (must be 0).
/// With CHAIN_SWING_SHOTS=&lt;dir&gt; (on a display) a side camera follows the first body and saves frames of the stand and the
/// run there (stand-NN.png, run-NN.png); CHAIN_SWING_OFF=1 turns the swings off first (the rigid cape of before).
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when it holds, else 1.
/// </summary>
public partial class ChainSwingCheck : Node3D
{
    const int Cape = 11800015;
    const int BenchCount = 32;
    const int FoxTail = 11850014;
    const int BenchFrames = 300;
    const int PonyHair = 10200055;
    const float PonyScale = 1.2f;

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
        // the town crowd: the pony hair on every body, every other one with the fox tail on the back instead of the cape
        var hairApp = new float[CreateItem.AppearanceLength(EquipSlot.HR)];
        hairApp[0] = 1;
        var crowdWorn = new[]
        {
            worn.Where(i => i.Slot != EquipSlot.HR).Append(new EquipItem { Id = PonyHair, Uid = 9003, Slot = EquipSlot.HR, Appearance = hairApp }).ToList(),
            worn.Where(i => i.Slot is not (EquipSlot.HR or EquipSlot.MT)).Append(new EquipItem { Id = PonyHair, Uid = 9003, Slot = EquipSlot.HR, Appearance = hairApp })
                .Append(new EquipItem { Id = FoxTail, Uid = 9004, Slot = EquipSlot.MT }).ToList(),
        };

        Node3D Dressed(Vector3 at, List<EquipItem> items = null)
        {
            var v = builder.Build(md, "Caped");
            v.Position = at;
            AddChild(v);
            equip.Apply(v, md, gender, items ?? worn);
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

        await Pony(builder, packs, fails);
        await NoSize(builder, packs, fails);
        await CrawlWind(fails, equip, at => Dressed(at));
        await OtherPcShowPhysxGate(builder, packs, md, gender, worn, fails);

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
        foreach (var b in bodies) b.QueueFree();
        await Frames(2);

        // ---- the town crowd: frames with the swings on and off ----
        // every body with the pony hair, half with the cape and half with the fox tail: the swings' own time a frame (the
        // in-modifier Stopwatch) and the frame's wall time with them on and off; headless frames are paced, so the wall time
        // shows the swings and the skeleton updates their pose writes cause only past the pacing's wait
        var crowd = new List<Node3D>();
        for (int n = 0; n < BenchCount; n++) crowd.Add(Dressed(new Vector3(n % 8 * 80, 0, n / 8 * 80), crowdWorn[n % 2]));
        bodies.Clear(); bodies.AddRange(crowd);
        await Frames(10);
        var crowdSwings = new List<Look.ChainSwing>();
        int tails = 0, capes = 0, hairs = 0;
        for (int n = 0; n < crowd.Count; n++)
        {
            int from = crowdSwings.Count;
            Collect(crowd[n], crowdSwings);
            for (int k = from; k < crowdSwings.Count; k++)
            {
                // the item's kfm root (EquipApplier.AttachKfm names it eq<item id>_...) holds Model, the skeleton, the swing
                string item = crowdSwings[k].GetParent().GetParent().GetParent().Name;
                if (item.StartsWith($"eq{PonyHair}_")) hairs++;
                else if (item.StartsWith($"eq{FoxTail}_")) tails++;
                else capes++;
            }
        }
        if (hairs != BenchCount || capes != BenchCount / 2 || tails != BenchCount / 2)
            fails.Add($"crowd: {hairs} hair, {capes} cape and {tails} tail swings on {BenchCount} bodies");
        // a frame's wall time, from one process frame to the next: the scene's process with its deferred skeleton updates,
        // where the modifiers run (Performance's TimeProcess is the second's most, not the frame's)
        // paired frames (on, then off, each after a settle frame for the toggle's own pose reset) and the median of the
        // pairs' differences, so the machine's load drift cancels out of the crowd's cost
        var on = new List<double>(); var off = new List<double>(); var diff = new List<double>();
        long crowdTicks = 0, crowdRuns = 0;
        for (int pair = -10; pair < BenchFrames; pair++)
        {
            double onMs = 0;
            for (int side = 0; side < 2; side++)
            {
                bool active = side == 0;
                foreach (var s in crowdSwings) s.Active = active;
                Walk(); await Frames(1);
                long t0 = Look.ChainSwing.Ticks, r0 = Look.ChainSwing.Runs, w0 = System.Diagnostics.Stopwatch.GetTimestamp();
                Walk(); await Frames(1);
                double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - w0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                if (pair < 0) continue;
                if (active) { onMs = ms; on.Add(ms); crowdTicks += Look.ChainSwing.Ticks - t0; crowdRuns += Look.ChainSwing.Runs - r0; }
                else { off.Add(ms); diff.Add(onMs - ms); if (Look.ChainSwing.Runs != r0) fails.Add("crowd: the swings ran with the swings off"); }
            }
        }
        on.Sort(); off.Sort(); diff.Sort();
        double Median(List<double> l) => l[l.Count / 2];
        double self = crowdTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / on.Count;
        GD.Print($"chain swing crowd: {BenchCount} bodies ({hairs} pony hair, {capes} cape, {tails} tail swings), {on.Count} frame pairs: " +
                 $"median frame {Median(on):F3} ms with the swings, {Median(off):F3} ms without, median pair difference {Median(diff):F3} ms " +
                 $"(the swings' own {self:F3} ms, {crowdRuns / on.Count} runs a frame; a paced frame hides less than its wait)");
        foreach (var b in crowd) b.QueueFree();
        await Frames(2);
    }

    /// <summary>Engine errors of a transform without a size, from any thread.</summary>
    sealed partial class SizeErrors : Logger
    {
        public int Count;
        public override void _LogError(string function, string file, int line, string code, string rationale, bool editorNotify, int errorType,
            Godot.Collections.Array<ScriptBacktrace> scriptBacktraces)
        {
            if (code.Contains("det == 0") || (code + rationale).Contains("must be normalized")) System.Threading.Interlocked.Increment(ref Count);
        }
    }

    /// <summary>A pony hair whose data was never written (all zeros: part scale 0, as the client draws it: nothing) swings
    /// nothing and logs nothing; once it gets a size its chain swings at that size.</summary>
    async System.Threading.Tasks.Task NoSize(ModelBuilder builder, PackSet packs, List<string> fails)
    {
        var md = builder.LoadModel("female/f_body.nif");
        var v = builder.Build(md, "NoSize");
        var equip = new EquipApplier(packs, builder);
        var app = new float[CreateItem.AppearanceLength(EquipSlot.HR)];
        List<EquipItem> Hair() => new() { new EquipItem { Id = PonyHair, Uid = 9005, Slot = EquipSlot.HR, Appearance = (float[])app.Clone() } };
        var errors = new SizeErrors();
        OS.AddLogger(errors);
        try
        {
            AddChild(v);
            equip.Apply(v, md, 1, Hair());
            await Frames(10);
            var swings = new List<Look.ChainSwing>();
            Collect(v, swings);
            GD.Print($"chain swing: pony hair {PonyHair} at size 0: {swings.Count} swings, {errors.Count} errors in 10 frames");
            if (swings.Count == 0) { fails.Add($"pony hair {PonyHair} at size 0: no swing to check"); return; }
            if (errors.Count > 0) fails.Add($"pony hair {PonyHair} at size 0: {errors.Count} engine errors in 10 frames");
            app[0] = 1;
            errors.Count = 0;
            equip.Apply(v, md, 1, Hair());
            var sized = new List<Look.ChainSwing>();
            Collect(v, sized);
            float most = 0, least = float.MaxValue;
            foreach (var sw in sized)
            {
                var skel = (Skeleton3D)sw.GetParent();
                skel.SkeletonUpdated += () =>
                {
                    if (!GodotObject.IsInstanceValid(skel)) return;
                    for (int i = 0; i < sw.Sim.Count; i++)
                    {
                        if (sw.Sim.Body(i).Kinematic) continue;
                        float size = skel.GetBoneGlobalPose(sw.Sim.Body(i).Bone).Basis.X.Length();
                        most = Math.Max(most, size); least = Math.Min(least, size);
                    }
                };
            }
            await Frames(10);
            GD.Print($"chain swing: pony hair {PonyHair} from size 0 to 1: dynamic bones at {least:F3} to {most:F3}, {errors.Count} errors");
            if (errors.Count > 0 || !(least > 0.5f) || !(most < 2)) fails.Add($"pony hair {PonyHair} from size 0 to 1: dynamic bones at {least:F3} to {most:F3}, {errors.Count} engine errors");
        }
        finally
        {
            OS.RemoveLogger(errors);
            v.QueueFree();
        }
        await Frames(2);
    }

    /// <summary>
    /// A pony hair (10200055, BigPonyTail) worn at the hair data's scale <see cref="PonyScale"/>: its chain takes the hair's
    /// joint rows (UConstraint01's swing limits 0.5 from the nif's 0.262, CPonyTailPhysXHelper::UpdateModelPhysXValues), and
    /// after 1 s at rest every dynamic bone hangs on its parent where the rest pose puts it (joint gap at most 0.5) and draws at
    /// the part's scale, the same as the kinematic bones (the client scales the joint anchors by the model scale).
    /// </summary>
    async System.Threading.Tasks.Task Pony(ModelBuilder builder, PackSet packs, List<string> fails)
    {
        var md = builder.LoadModel("female/f_body.nif");
        var v = builder.Build(md, "Pony");
        AddChild(v);
        var app = new float[CreateItem.AppearanceLength(EquipSlot.HR)];
        app[0] = PonyScale;
        new EquipApplier(packs, builder).Apply(v, md, 1, new[] { new EquipItem { Id = PonyHair, Uid = 9002, Slot = EquipSlot.HR, Appearance = app } });
        await Frames(2);
        var swings = new List<Look.ChainSwing>();
        Collect(v, swings);
        var sw = swings.FirstOrDefault(s => Enumerable.Range(0, s.Sim.Count).Any(i => s.Sim.Body(i).JointName == "UConstraint01"));
        if (sw == null) { fails.Add($"pony hair {PonyHair}: no swing with a UConstraint01 joint ({swings.Count} swings)"); v.QueueFree(); return; }
        var sim = sw.Sim;
        var skel = (Skeleton3D)sw.GetParent();
        for (int i = 0; i < sim.Count; i++)
            if (sim.Body(i).JointName == "UConstraint01" && (Math.Abs(sim.Body(i).Swing1 - 0.5f) > 1e-4f || Math.Abs(sim.Body(i).Swing2 - 0.5f) > 1e-4f))
                fails.Add($"pony hair {PonyHair}: UConstraint01 swing limits {sim.Body(i).Swing1:F3}/{sim.Body(i).Swing2:F3}, not the hair row's 0.5");
        var drawn = new Transform3D[sim.Count];
        skel.SkeletonUpdated += () =>
        {
            if (!GodotObject.IsInstanceValid(skel)) return;
            for (int i = 0; i < drawn.Length; i++) drawn[i] = skel.GetBoneGlobalPose(sim.Body(i).Bone);
        };
        await Frames(60);
        // the part's scale sits on its self node, the top bone over the chain (EquipApplier.AttachKfm sets its rest and pose
        // to the hair data's transform, so the rests below carry it too): each drawn bone keeps its rest's scale
        float gap = 0, ratioOff = 0, kinRatio = 0;
        for (int i = 0; i < sim.Count; i++)
        {
            if (!sim.Body(i).Kinematic) continue;
            int top = sim.Body(i).Bone;
            while (skel.GetBoneParent(top) >= 0) top = skel.GetBoneParent(top);
            kinRatio = Math.Max(kinRatio, skel.GetBonePoseScale(top).X);
        }
        for (int i = 0; i < sim.Count; i++)
        {
            var bi = sim.Body(i);
            if (bi.Kinematic || bi.Parent < 0) continue;
            int pb = sim.Body(bi.Parent).Bone;
            var at = drawn[bi.Parent] * (RestGlobal(skel, pb).AffineInverse() * RestGlobal(skel, bi.Bone)).Origin;
            gap = Math.Max(gap, at.DistanceTo(drawn[i].Origin));
            float ratio = drawn[i].Basis.X.Length() / RestGlobal(skel, bi.Bone).Basis.X.Length();
            ratioOff = Math.Max(ratioOff, Math.Abs(ratio - 1));
        }
        GD.Print($"chain swing: pony hair {PonyHair} at scale {PonyScale}: {sim.Count} bodies, kinematic scale {kinRatio:F3}, most joint gap {gap:F3}, most dynamic scale off its rest {ratioOff:F4}");
        if (Math.Abs(kinRatio - PonyScale) > 0.01f) fails.Add($"pony hair {PonyHair}: the part's self node is at {kinRatio:F3}, not the part's {PonyScale}");
        if (gap > 0.5f) fails.Add($"pony hair {PonyHair} at scale {PonyScale}: a dynamic bone is {gap:F2} off its joint on the parent");
        if (ratioOff > 0.01f) fails.Add($"pony hair {PonyHair} at scale {PonyScale}: a dynamic bone draws {ratioOff:F3} off the part's scale");
        v.QueueFree();
        await Frames(2);
    }

    /// <summary>
    /// EquipModelWindApplier::OnTick (equipmodelforceapplier.cpp:171) gives a crawling wearer's cape no gust: two caped bodies
    /// stand for 2.5 s, one of them crawling (<see cref="EquipApplier.SetWindStill"/>); over the next second the crawler's
    /// dynamic bones settle (gravity only) while the other's keep swaying in the wind. Fails when the crawler sways as much.
    /// </summary>
    async System.Threading.Tasks.Task CrawlWind(List<string> fails, EquipApplier equip, Func<Vector3, Node3D> dressed)
    {
        var crawler = dressed(new Vector3(-600, 0, 0));
        var stander = dressed(new Vector3(-900, 0, 0));
        bool crawling = true;
        equip.SetWindStill(crawler, () => crawling);
        await Frames(3);
        float[] sway = new float[2];
        bool measure = false;
        int k = 0;
        foreach (var v in new[] { crawler, stander })
        {
            var sws = new List<Look.ChainSwing>();
            Collect(v, sws);
            if (sws.Count == 0) { fails.Add("crawl wind: no cape swing"); crawler.QueueFree(); stander.QueueFree(); return; }
            var skel = (Skeleton3D)sws[0].GetParent();
            var sim = sws[0].Sim;
            var dyn = Enumerable.Range(0, sim.Count).Where(i => !sim.Body(i).Kinematic).ToArray();
            var last = new Vector3[dyn.Length];
            int which = k++;
            skel.SkeletonUpdated += () =>
            {
                if (!GodotObject.IsInstanceValid(skel)) return;
                for (int j = 0; j < dyn.Length; j++)
                {
                    var now = skel.GetBoneGlobalPose(sim.Body(dyn[j]).Bone).Origin;
                    if (measure) sway[which] = Math.Max(sway[which], now.DistanceTo(last[j]));
                    last[j] = now;
                }
            };
        }
        await Frames(150);
        measure = true;
        await Frames(60);
        measure = false;
        GD.Print($"chain swing: crawl wind, most a dynamic bone moved in a frame: crawling {sway[0]:F4}, standing {sway[1]:F4}");
        if (!(sway[1] > 0.01f)) fails.Add($"crawl wind: the standing wearer's cape does not sway ({sway[1]:F4})");
        if (!(sway[0] < sway[1] * 0.2f)) fails.Add($"crawl wind: the crawling wearer's cape sways {sway[0]:F4} a frame, the standing one's {sway[1]:F4} (the wind blows on a crawler)");
        crawler.QueueFree();
        stander.QueueFree();
        await Frames(2);
    }

    /// <summary>
    /// CEquipModel::FUN_141201780 (@0x141201780, equipmodel.cpp:852-872): other PCs omit ChainSwing (MS2EquipItemNoPhysX)
    /// when GameOption.Optimizer.ShowPhysx is false (0 runs, 0 bytes/frame) and attach it when true, while own PC always
    /// attaches ChainSwing even when ShowPhysx is false.
    /// </summary>
    async System.Threading.Tasks.Task OtherPcShowPhysxGate(ModelBuilder builder, PackSet packs, Ms2.Formats.Model.ModelData md, int gender, List<EquipItem> worn, List<string> fails)
    {
        int before = fails.Count;
        var prev = EquipApplier.OtherPcPhysxShown;
        Node3D otherOff = null, ownOff = null, otherOn = null;
        try
        {
            EquipApplier.OtherPcPhysxShown = () => false;
            var otherApplier = new EquipApplier(packs, builder) { OwnerKind = Ms2.Audio.SoundMusicEffectState.CasterOtherPc };
            otherOff = builder.Build(md, "OtherPcPhysxOff");
            AddChild(otherOff);
            otherApplier.Apply(otherOff, md, gender, worn);
            await Frames(3);
            var swOff = new List<Look.ChainSwing>();
            Collect(otherOff, swOff);
            if (swOff.Count != 0)
                fails.Add($"other pc ShowPhysx=false: expected 0 ChainSwing nodes, got {swOff.Count}");
            long r0 = Look.ChainSwing.Runs, b0 = Look.ChainSwing.Bytes;
            await Frames(5);
            if (Look.ChainSwing.Runs != r0 || Look.ChainSwing.Bytes != b0)
                fails.Add($"other pc ShowPhysx=false: ran {Look.ChainSwing.Runs - r0} swings / {Look.ChainSwing.Bytes - b0} B");

            var ownApplier = new EquipApplier(packs, builder);
            ownOff = builder.Build(md, "OwnPcPhysxOff");
            AddChild(ownOff);
            ownApplier.Apply(ownOff, md, gender, worn);
            await Frames(2);
            var swOwn = new List<Look.ChainSwing>();
            Collect(ownOff, swOwn);
            if (swOwn.Count == 0)
                fails.Add("own pc ShowPhysx=false: expected >= 1 ChainSwing node, got 0");

            EquipApplier.OtherPcPhysxShown = () => true;
            otherOn = builder.Build(md, "OtherPcPhysxOn");
            AddChild(otherOn);
            otherApplier.Apply(otherOn, md, gender, worn);
            await Frames(2);
            var swOn = new List<Look.ChainSwing>();
            Collect(otherOn, swOn);
            if (swOn.Count == 0)
                fails.Add("other pc ShowPhysx=true: expected >= 1 ChainSwing node, got 0");

            if (fails.Count == before)
                GD.Print($"chain swing: ShowPhysx gate ok (other off={swOff.Count}, own off={swOwn.Count}, other on={swOn.Count})");
        }
        finally
        {
            EquipApplier.OtherPcPhysxShown = prev;
            otherOff?.QueueFree();
            ownOff?.QueueFree();
            otherOn?.QueueFree();
            await Frames(2);
        }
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
