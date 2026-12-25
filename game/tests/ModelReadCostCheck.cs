using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;

namespace Ms2Godot.Tests;

/// <summary>
/// What a character model costs from its pack entry to its first body, step by step (res://tests/model_read_cost.tscn, in a
/// window so that the uploads are real): every MS2_READ_STEP-th npc nif (default 24) is read (decrypted and unpacked), parsed
/// (NifFile), turned into the model (ModelData), its textures decoded, its vertex arrays made, its meshes handed to the
/// renderer, its materials made and its nodes built (ModelBuilder.Build), each step's time and managed bytes taken on this
/// thread. The first models warm the code up and are not counted. "Worker" steps make no scene or renderer call and run on the
/// pool in the game; the others are the main thread's. Prints a table of means, the median and the slowest model.
/// </summary>
public partial class ModelReadCostCheck : Node3D
{
    const string Archive = "Resource/Model/Npc";
    enum Step { Read, Parse, Model, Decode, Arrays, Nodes, Mesh, Material, Texture, Skeleton, Skin }
    static readonly int Steps = Enum.GetValues<Step>().Length;

    public override void _Ready() => _ = Guarded();

    async Task Guarded()
    {
        int rc = 1;
        try { await Run(); rc = 0; }
        catch (Exception e) { GD.PrintErr("FAIL " + e); }
        GetTree().Quit(rc);
    }

    static string Env(string name, string or) => System.Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : or;

    readonly double[] ms = new double[Steps];
    readonly long[] bytes = new long[Steps];

    T Take<T>(Step s, Func<T> f)
    {
        long b = GC.GetAllocatedBytesForCurrentThread(), t = Stopwatch.GetTimestamp();
        var r = f();
        ms[(int)s] += Stopwatch.GetElapsedTime(t).TotalMilliseconds;
        bytes[(int)s] += GC.GetAllocatedBytesForCurrentThread() - b;
        return r;
    }

    async Task Run()
    {
        bool engine = NativeMeshes.Use(true);
        for (int round = 1; round <= int.Parse(Env("MS2_READ_ROUNDS", "1"), CultureInfo.InvariantCulture); round++)
            foreach (bool there in engine ? round % 2 == 1 ? new[] { false, true } : new[] { true, false } : new[] { false })
            {
                if (engine) NativeMeshes.Use(there);
                await Read(there, there ? $"engine {round}" : $"game {round}");
            }
    }

    async Task Read(bool engine, string who)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var spec = ModelBuilder.SharedSpec(Settings.NifXml);
        int step = int.Parse(Env("MS2_READ_STEP", "24"), CultureInfo.InvariantCulture), warm = 20;
        var nifs = packs.List(Archive).Where(e => e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)).Where((_, i) => i % step == 0).ToList();
        var order = nifs.Take(warm).Concat(nifs).ToList();
        var sum = new double[Steps]; var sumB = new long[Steps];
        var totals = new List<(double Worker, double Main, string At)>();
        long fileBytes = 0, blocks = 0, meshes = 0, bones = 0, verts = 0;
        int n = 0;
        SpawnCost.On = true;
        for (int k = 0; k < order.Count; k++)
        {
            if (k % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Array.Clear(ms); Array.Clear(bytes);
            string e = order[k];
            // its own builder: nothing of another model's (textures, materials) is found made
            var mb = new ModelBuilder(spec, packs);
            Node3D body;
            byte[] raw; NifFile nif; ModelData md;
            try
            {
                raw = Take(Step.Read, () => packs.Read(Archive, e));
                nif = Take(Step.Parse, () => NifFile.Load(spec, raw));
                md = Take(Step.Model, () => ModelData.Load(nif));
            }
            catch (Exception x) when (x is InvalidDataException or NotSupportedException or ArgumentException) { GD.Print($"model read cost [{who}]: {e}: {x.Message}"); continue; }
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ModelBuilder.TextureNames(md, names);
            foreach (var name in names)
                if (mb.FindQuiet(name) is { Entry: not null } at && Take(Step.Decode, () => mb.DecodeOffThread(at.Archive, at.Entry)) is { } img)
                    mb.Stage(ModelBuilder.TextureKey(at.Archive, at.Entry), img);
            foreach (var m in md.Meshes)
                if (engine) Take(Step.Arrays, () => NativeMeshes.Make(m, m.Skinned ? NativeMeshes.JointMapOf(m, null) : null, ModelBuilder.DetailOnUv2(m)))?.Dispose();
                else Take(Step.Arrays, () => ModelBuilder.MeshArrays(m, out _, uv2: ModelBuilder.DetailOnUv2(m))).Dispose();
            SpawnCost.Reset();
            body = Take(Step.Nodes, () => { var b = mb.Build(md, "body", new Dictionary<ModelMesh, ArrayMesh>()); AddChild(b); return b; });
            foreach (var (part, to) in new[] { (SpawnCost.Part.Mesh, Step.Mesh), (SpawnCost.Part.Material, Step.Material), (SpawnCost.Part.Texture, Step.Texture), (SpawnCost.Part.Skeleton, Step.Skeleton), (SpawnCost.Part.Skin, Step.Skin) })
            {
                ms[(int)to] = SpawnCost.Ms(part); bytes[(int)to] = SpawnCost.Bytes[(int)part];
                ms[(int)Step.Nodes] -= ms[(int)to]; bytes[(int)Step.Nodes] -= bytes[(int)to];
            }
            body.QueueFree();
            if (k < warm) continue;
            n++;
            fileBytes += raw.Length; blocks += nif.Blocks.Count; meshes += md.Meshes.Count; bones += md.Bones.Count; verts += md.Meshes.Sum(m => m.VertexCount);
            for (int s = 0; s < Steps; s++) { sum[s] += ms[s]; sumB[s] += bytes[s]; }
            // the arrays are made on the main thread today, inside Mesh: Arrays is that step's share, not one more
            totals.Add((ms[0] + ms[1] + ms[2] + ms[3], ms[5..].Sum(), e));
        }
        var c = CultureInfo.InvariantCulture;
        GD.Print(string.Create(c, $"model read cost [{who}]: {n} models, each {fileBytes / 1024.0 / n:F0} KB, {(double)blocks / n:F0} blocks, {(double)meshes / n:F1} meshes, {(double)bones / n:F0} bones, {(double)verts / n:F0} vertices"));
        foreach (var s in Enum.GetValues<Step>())
            GD.Print(string.Create(c, $"model read cost [{who}]: {s,-9} {(s <= Step.Decode ? "worker" : s == Step.Arrays ? "(in Mesh)" : "main"),-9} {sum[(int)s] / n,7:F3} ms {sumB[(int)s] / 1024.0 / n,8:F0} KB"));
        void Of(string what, Func<(double Worker, double Main, string At), double> f)
        {
            var o = totals.OrderBy(f).ToList();
            GD.Print(string.Create(c, $"model read cost [{who}]: {what} mean {o.Average(f):F2}, median {f(o[n / 2]):F2}, 95% {f(o[n * 95 / 100]):F2}, slowest {f(o[^1]):F2} ms ({o[^1].At})"));
        }
        Of("workers", t => t.Worker);
        Of("main thread", t => t.Main);
    }
}
