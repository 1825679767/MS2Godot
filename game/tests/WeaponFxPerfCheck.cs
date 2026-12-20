using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Perf probe (res://tests/weapon_fx_perf.tscn, game data, headless is enough): a field of players all wearing the +15
/// enchant fire (Item/Enchant/Eff_Level3_Type1.nif, the long sword, blade, knuckle, cannon, orb and throwing star glow),
/// whose fire and smoke emit from a skinned mesh. MS2_FX_WEAPON_N instances (default 20), each on its own node walking a
/// circle, run 120 frames to fill, then a window of 600 frames records the frame median and mean, the effects' own
/// _Process ms and bytes per frame (EffectInstance.Count) and the main thread's bytes per frame. Prints one
/// "weapon fx perf:" line and quits 0, or 1 when the effects allocate in the window.
/// </summary>
public partial class WeaponFxPerfCheck : Node3D
{
    const string Archive = "Resource/Model/Effect", Entry = "item/enchant/eff_level3_type1.nif";
    const int Settle = 120, Window = 600;
    readonly List<Node3D> hosts = new();
    readonly List<float> phaseOf = new();
    readonly List<double> frameMs = new(Window);
    readonly Stopwatch sw = new();
    int n, frame;
    long bytes0;
    float t;

    public override void _Ready()
    {
        n = int.TryParse(System.Environment.GetEnvironmentVariable("MS2_FX_WEAPON_N"), out int v) && v > 0 ? v : 20;
        var packs = PackSet.Shared(Settings.DataDir);
        var spec = ModelBuilder.SharedSpec(Settings.NifXml);
        var builder = new ModelBuilder(spec, packs) { TextureArchives = new[] { ModelBuilder.TextureArchive, Archive } };
        var scene = EffectScene.Load(NifFile.Load(spec, packs.Read(Archive, Entry)));
        var rng = new RandomNumberGenerator { Seed = 7 };
        for (int i = 0; i < n; i++)
        {
            var host = new Node3D { Position = new Vector3((i % 5 - 2) * 150f, 0, (i / 5 - 2) * 150f) };
            AddChild(host);
            host.AddChild(new EffectInstance(scene, builder, 1e7f, 1 + i));
            hosts.Add(host); phaseOf.Add(rng.Randf() * Mathf.Tau);
        }
        AddChild(new WeaponFxPerfProbe { Bench = this, ProcessPriority = 2000 });
    }

    public override void _Process(double delta)
    {
        t += 1f / 60;
        for (int i = 0; i < hosts.Count; i++)
        {
            float a = t + phaseOf[i];
            var p = hosts[i].Position;
            hosts[i].Position = new Vector3(p.X + 3 * Mathf.Cos(a), 0, p.Z + 3 * Mathf.Sin(a));
            hosts[i].Rotation = new Vector3(0, a, 0);
        }
    }

    public void Frame()
    {
        frame++;
        if (frame == Settle)
        {
            frameMs.Clear(); sw.Restart();
            EffectInstance.CountTicks = EffectInstance.CountBytes = EffectInstance.CountInstances = 0; EffectInstance.Count = true;
            bytes0 = System.GC.GetAllocatedBytesForCurrentThread();
            return;
        }
        if (frame < Settle) return;
        frameMs.Add(sw.Elapsed.TotalMilliseconds); sw.Restart();
        if (frameMs.Count < Window) return;
        long bytes = System.GC.GetAllocatedBytesForCurrentThread() - bytes0;
        EffectInstance.Count = false;
        var sorted = new List<double>(frameMs); sorted.Sort();
        double mean = 0; foreach (var m in frameMs) mean += m; mean /= frameMs.Count;
        GD.Print($"weapon fx perf: {n} x {Entry}: frame {sorted[sorted.Count / 2]:0.000} ms median ({mean:0.000} mean), effects _Process "
            + $"{EffectInstance.CountTicks * 1000.0 / Stopwatch.Frequency / Window:0.000} ms/frame {EffectInstance.CountBytes / Window} B/frame, "
            + $"main thread {bytes / Window} B/frame");
        bool ok = EffectInstance.CountBytes == 0;
        GD.Print(ok ? "weapon fx perf: PASS (the effects allocate nothing managed)" : $"weapon fx perf: FAIL (the effects allocated {EffectInstance.CountBytes} B)");
        GetTree().Quit(ok ? 0 : 1);
    }
}

/// <summary>Times the probe's frames after every effect's step (priority 2000).</summary>
public partial class WeaponFxPerfProbe : Node
{
    public WeaponFxPerfCheck Bench;
    public override void _Process(double delta) => Bench.Frame();
}
