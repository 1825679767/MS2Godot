using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;

namespace Ms2Godot.Tests;

/// <summary>
/// The engine's reader of the model files (<see cref="NativeMeshes"/>) against <see cref="ModelData.Load"/>: every model of the archives in
/// MS2_MESH_ARCHIVES (npcs and items), each MS2_MESH_STEP-th, read both ways. Every array, bind, count and flag of a mesh is equal, and the
/// engine mesh each makes has the same surface to the byte (format, vertex, attribute, skin and index data, box). Needs an engine
/// with the module; runs headless. Exit code 0 when all agree.
/// </summary>
public partial class NativeMeshCheck : Node
{
    static string Env(string name, string or) => System.Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : or;

    readonly List<string> fails = new();
    void Fail(string s) { lock (fails) if (fails.Count < 40) fails.Add(s); }

    public override async void _Ready()
    {
        try { await Run(); } catch (Exception e) { Fail(e.ToString()); }
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "native meshes: ALL OK" : "native meshes: FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static readonly MeshArray[] FloatParts = Enum.GetValues<MeshArray>().Where(p => p < MeshArray.Joints).ToArray();

    static float[] FloatsOf(ModelMesh m, MeshArray p) => p switch
    {
        MeshArray.Position => m.Positions, MeshArray.Normal => m.Normals, MeshArray.Tangent => m.Tangents, MeshArray.Binormal => m.Binormals,
        MeshArray.Uv0 => m.Uvs, MeshArray.Uv1 => m.Uvs1, MeshArray.Uv2 => m.Uvs2, MeshArray.Uv3 => m.Uvs3, MeshArray.Color => m.Colors, _ => m.Weights,
    };

    static bool Same(float[] a, float[] b)
    {
        if (a == null || b == null) return (a?.Length ?? 0) == (b?.Length ?? 0);
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (!a[i].Equals(b[i])) return false;   // NaN equals NaN, -0 equals 0
        return true;
    }

    static bool Same(int[] a, int[] b) => (a ?? Array.Empty<int>()).AsSpan().SequenceEqual(b ?? Array.Empty<int>());

    static string Differs(ModelMesh a, ModelMesh b)
    {
        if (a.Block != b.Block || a.Name != b.Name || a.Skinned != b.Skinned || a.Lines != b.Lines || a.VertexCount != b.VertexCount) return "head";
        if (a.HasColors != b.HasColors || a.HasNormals != b.HasNormals || a.HasTangents != b.HasTangents || a.HasUvs1 != b.HasUvs1) return "what it has";
        if (a.Skinned && !Same(a.SkinJoints?.Used, b.SkinJoints?.Used)) return "used bones";   // before the arrays are taken out
        if (a.Skinned && !Same(a.SkinJoints?.Compact, b.SkinJoints?.Compact)) return "joints of the skin";
        if ((a.SkinBinds?.Count ?? 0) != (b.SkinBinds?.Count ?? 0)) return "binds";
        foreach (var p in FloatParts) if (!Same(FloatsOf(a, p), FloatsOf(b, p))) return p.ToString();
        return !Same(a.Joints, b.Joints) ? "joints" : !Same(a.Indices, b.Indices) ? "index" : null;
    }

    static readonly string[] SurfaceParts = { "vertex_data", "attribute_data", "skin_data", "index_data" };

    static string SurfaceDiffers(ArrayMesh a, ArrayMesh b)
    {
        using var x = RenderingServer.MeshGetSurface(a.GetRid(), 0);
        using var y = RenderingServer.MeshGetSurface(b.GetRid(), 0);
        foreach (var k in new[] { "format", "vertex_count", "index_count", "aabb", "primitive" })
            if (x.ContainsKey(k) != y.ContainsKey(k) || x.ContainsKey(k) && x[k].ToString() != y[k].ToString()) return $"{k} {x[k]} / {y[k]}";
        foreach (var k in SurfaceParts)
        {
            byte[] p = x.ContainsKey(k) ? x[k].AsByteArray() : null, q = y.ContainsKey(k) ? y[k].AsByteArray() : null;
            if (!(p ?? Array.Empty<byte>()).AsSpan().SequenceEqual(q ?? Array.Empty<byte>())) return k;
        }
        return null;
    }

    async Task Run()
    {
        if (!NativeMeshes.Use(true)) { Fail("this engine has no MS2NifServer"); return; }
        var packs = PackSet.Shared(Settings.DataDir);
        var spec = ModelBuilder.SharedSpec(Settings.NifXml);
        int step = int.Parse(Env("MS2_MESH_STEP", "1"), CultureInfo.InvariantCulture), files = 0, meshes = 0, made = 0, here = 0, refused = 0;
        foreach (var archive in Env("MS2_MESH_ARCHIVES", "Resource/Model/Npc,Resource/Model/Item").Split(','))
        {
            var nifs = packs.List(archive).Where(e => e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)).Where((_, i) => i % step == 0).ToArray();
            for (int from = 0; from < nifs.Length && fails.Count < 20; from += 64)
            {
                var batch = nifs.AsMemory(from, Math.Min(64, nifs.Length - from));
                var read = new (ModelData Ours, ModelData Engine)[batch.Length];
                foreach (bool engine in new[] { false, true })
                {
                    NativeMeshes.Use(engine);
                    await Task.Run(() => Parallel.For(0, batch.Length, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i =>
                    {
                        try
                        {
                            var md = ModelData.Load(NifFile.Load(spec, packs.Read(archive, batch.Span[i])));
                            if (engine) read[i].Engine = md; else read[i].Ours = md;
                        }
                        catch (Exception e) when (e is InvalidDataException or NotSupportedException or ArgumentException or KeyNotFoundException) { }
                    }));
                }
                for (int i = 0; i < batch.Length; i++)
                {
                    var (a, b) = read[i];
                    string at = archive + "/" + batch.Span[i];
                    if (a == null || b == null) { if (a != null || b != null) Fail($"{at}: read by one side only"); refused++; continue; }
                    files++;
                    if (a.Meshes.Count != b.Meshes.Count || a.Lines.Count != b.Lines.Count || !a.Warnings.SequenceEqual(b.Warnings)) { Fail($"{at}: meshes or warnings"); continue; }
                    for (int k = 0; k < a.Meshes.Count; k++)
                    {
                        var (p, q) = (a.Meshes[k], b.Meshes[k]);
                        meshes++;
                        if (q.Geometry == null) { here++; continue; }
                        if (k == 0 || made < 4000)
                        {
                            bool uv2 = ModelBuilder.DetailOnUv2(p);
                            using var arrays = ModelBuilder.MeshArrays(p, out _, uv2: uv2);
                            using var ours = new ArrayMesh();
                            ours.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
                            using var theirs = NativeMeshes.Make(q, q.Skinned ? NativeMeshes.JointMapOf(q, null) : null, uv2);
                            if (theirs == null) Fail($"{at} {q.Name}: no mesh");
                            else if (SurfaceDiffers(ours, theirs) is { } s) Fail($"{at} {q.Name}: surface {s}");
                            made++;
                        }
                        if (Differs(p, q) is { } d) Fail($"{at} {q.Name}: {d}");
                    }
                }
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
        }
        GD.Print($"native meshes: {files} models, {meshes} meshes ({here} with a morph, read in the game), {made} surfaces compared, {refused} files neither side reads");
        if (files == 0) Fail("no model read");
    }
}
