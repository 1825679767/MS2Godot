using System.Numerics;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// A NiPSMeshEmitter on a skinned mesh. The +15 enchant fire (Eff_Level3_Type1, worn by long swords, blades, knuckles,
/// cannons, orbs and throwing stars) emits its flames and smoke from a skinned mesh that has bind-pose streams only
/// (POSITION_BP, NORMAL_BP). Before, the reader took no points from it and every particle started at the system's node,
/// one blob beside the weapon. The client deforms the picked vertices by the skin's bones
/// (NiPSMeshEmitter.cpp:131-170, EmitFromSkinnedVertex / Face / Edge), so <see cref="MeshSource"/> carries the bind-pose
/// parts, their bone weights and the skin's bones.
/// </summary>
[DataFixture]
public class SkinnedMeshEmitterTests
{
    static Xform WorldAtRest(EffectScene sc, int node)
    {
        var w = Xform.Identity;
        for (int i = node; i >= 0; i = sc.Nodes[i].Parent) w = sc.Nodes[i].Local.Compose(w);
        return w;
    }

    /// <summary>The fire emitters read a skinned source with sane weights, bones and triangles. Its WorldToSkin
    /// (Skeleton Transform * World(skeleton root)^-1) is the inverse of the mesh's own world, so the deformed points are
    /// in the mesh's space as the emitter expects (the frame taken the other way round is off). The file's node pose is
    /// not its bind pose (each wing's bones sit rotated as one), so the rest-pose deform is only checked to stay near the
    /// mesh, with each vertex's weights summing to one.</summary>
    [Test, GameData]
    public void TheEnchantFireEmitsFromItsSkinnedMesh()
    {
        var (packs, spec) = NifEnv.Open();
        var nif = NifFile.Load(spec, packs.Read("Resource/Model/Effect", "item/enchant/eff_level3_type1.nif"));
        var sc = EffectScene.Load(nif);
        var mesh = sc.Systems.SelectMany(s => s.Emitters).Where(e => e.Kind == EmitterKind.Mesh).ToList();
        Assert.That(mesh, Is.Not.Empty);
        foreach (var e in mesh)
        {
            Assert.That(e.MeshSources, Is.Not.Null, e.Name);
            foreach (var src in e.MeshSources)
            {
                Assert.That(src.Skinned, Is.True, e.Name);
                Assert.That(src.SkinRoot, Is.GreaterThanOrEqualTo(0), e.Name);
                Assert.That(src.BoneNodes, Has.All.GreaterThanOrEqualTo(0), e.Name);
                var toSkin = src.SkinFrame.Compose(WorldAtRest(sc, src.SkinRoot).Inverse());
                var meshToSkin = WorldAtRest(sc, src.Node).Compose(toSkin);
                Assert.That(Math.Abs(meshToSkin.S - 1) + Math.Sqrt(meshToSkin.T.X * meshToSkin.T.X + meshToSkin.T.Y * meshToSkin.T.Y + meshToSkin.T.Z * meshToSkin.T.Z)
                    + meshToSkin.R.Select((x, i) => Math.Abs(x - (i % 4 == 0 ? 1 : 0))).Sum(), Is.LessThan(1e-4), $"{e.Name}: mesh world * WorldToSkin is not identity");
                double worst = 0, extent = 0;
                foreach (var part in src.Parts)
                {
                    int nv = part.Positions.Length / 3;
                    Assert.That(nv, Is.GreaterThan(0), e.Name);
                    Assert.That(part.Weights, Has.Length.EqualTo(nv * 4), e.Name);
                    Assert.That(part.Bones, Has.Length.EqualTo(nv * 4), e.Name);
                    Assert.That(part.Bones, Has.All.InRange(0, src.BoneNodes.Length - 1), e.Name);
                    Assert.That(part.Triangles, Is.Not.Null.And.Not.Empty, e.Name);
                    Assert.That(part.Triangles, Has.All.InRange(0, nv - 1), e.Name);
                    for (int v = 0; v < nv; v++)
                    {
                        double sum = 0;
                        var bp = MeshSource.At(part.Positions, v);
                        var p = new Vec3(0, 0, 0);
                        for (int j = 0; j < 4; j++)
                        {
                            double w = part.Weights[v * 4 + j];
                            sum += w;
                            if (w == 0) continue;
                            int b = part.Bones[v * 4 + j];
                            p += toSkin.Compose(WorldAtRest(sc, src.BoneNodes[b])).Compose(src.BoneBinds[b]).Apply(bp) * w;
                        }
                        Assert.That(sum, Is.EqualTo(1).Within(1e-4), $"{e.Name} vertex {v} weights");
                        var d = p - bp;
                        worst = Math.Max(worst, Math.Sqrt(d.X * d.X + d.Y * d.Y + d.Z * d.Z));
                        extent = Math.Max(extent, Math.Sqrt(bp.X * bp.X + bp.Y * bp.Y + bp.Z * bp.Z));
                    }
                }
                TestContext.Out.WriteLine($"{e.Name}: {src.Parts.Length} parts, {src.BoneNodes.Length} bones, extent {extent:0.##}, rest deform off by {worst:0.####}");
                Assert.That(extent, Is.GreaterThan(1), e.Name);
                Assert.That(worst, Is.LessThan(extent * 0.5), $"{e.Name}: the rest pose deforms the mesh away from itself");
            }
        }
    }

    /// <summary>The rest pose of the skin (each bone at its file world) as the bone matrices MeshSource.Deform reads.</summary>
    struct Pose : MeshSource.IBoneMatrices
    {
        public MeshSource Src; public Matrix4x4[] World; public Matrix4x4 ToSkin;
        public Matrix4x4 Bone(int b) => Src.BoneMatrix(b, World[b], ToSkin);
    }

    static float Dist(Vector3 a, Vector3 b) => (a - b).Length();

    /// <summary>
    /// The deform the game runs (MeshSource.Deform, called by EffectInstance.SkinnedMeshPoint with each bone's world this
    /// frame) follows a posed bone. One bone of each skinned fire source is turned 90 degrees about its own Z and moved 10
    /// units along its own X; the others stay at the file pose. A vertex weighted only to that bone must land where the
    /// bone's motion takes its rest point (the motion seen in mesh space: (W T)^-1 D W T, row-vector order, W the bone's
    /// world, T WorldToSkin, D the local move); a vertex with no weight on it must not move; one with a part weight moves
    /// part of the way. Emitting from the bind pose (no deform) or from the rest pose fails all three.
    /// </summary>
    [Test, GameData]
    public void TheSkinnedFireFollowsAPosedBone()
    {
        var (packs, spec) = NifEnv.Open();
        var nif = NifFile.Load(spec, packs.Read("Resource/Model/Effect", "item/enchant/eff_level3_type1.nif"));
        var sc = EffectScene.Load(nif);
        var srcs = sc.Systems.SelectMany(s => s.Emitters).Where(e => e.Kind == EmitterKind.Mesh && e.MeshSources != null)
                     .SelectMany(e => e.MeshSources).Where(s => s.Skinned).Distinct().ToList();
        Assert.That(srcs, Is.Not.Empty);
        foreach (var src in srcs)
        {
            var rest = src.BoneNodes.Select(n => MeshSource.Matrix(WorldAtRest(sc, n))).ToArray();
            var toSkin = src.WorldToSkin(MeshSource.Matrix(WorldAtRest(sc, src.SkinRoot)));
            // the posed bone: the one most vertices hang on alone
            var only = new int[src.BoneNodes.Length];
            foreach (var part in src.Parts)
                for (int v = 0; v < part.Positions.Length / 3; v++)
                    for (int j = 0; j < 4; j++)
                        if (part.Weights[v * 4 + j] >= 0.999f) only[part.Bones[v * 4 + j]]++;
            int x = Array.IndexOf(only, only.Max());
            Assert.That(only[x], Is.GreaterThan(0), "no vertex hangs on one bone alone");
            var d = Matrix4x4.CreateRotationZ(MathF.PI / 2) * Matrix4x4.CreateTranslation(10, 0, 0);
            var posed = (Matrix4x4[])rest.Clone();
            posed[x] = d * rest[x];
            Assert.That(Matrix4x4.Invert(rest[x] * toSkin, out var inv), Is.True);
            var motion = inv * d * rest[x] * toSkin;
            var a = new Pose { Src = src, World = rest, ToSkin = toSkin };
            var p = new Pose { Src = src, World = posed, ToSkin = toSkin };
            int full = 0, none = 0, some = 0;
            double worstFull = 0, worstNone = 0, moved = 0;
            foreach (var part in src.Parts)
                for (int v = 0; v < part.Positions.Length / 3; v++)
                {
                    MeshSource.Deform(part, v, ref a, out var pr, out _);
                    MeshSource.Deform(part, v, ref p, out var pp, out _);
                    float wx = 0;
                    for (int j = 0; j < 4; j++) if (part.Bones[v * 4 + j] == x) wx += part.Weights[v * 4 + j];
                    if (wx >= 0.999f) { full++; worstFull = Math.Max(worstFull, Dist(pp, Vector3.Transform(pr, motion))); moved = Math.Max(moved, Dist(pp, pr)); }
                    else if (wx == 0) { none++; worstNone = Math.Max(worstNone, Dist(pp, pr)); }
                    else { some++; Assert.That(Dist(pp, pr), Is.GreaterThan(0), $"vertex {v} with weight {wx} on the posed bone did not move"); }
                }
            TestContext.Out.WriteLine($"bone {x}: {full} vertices on it alone (off by {worstFull:0.####}, moved up to {moved:0.##}), {none} off it (moved {worstNone:0.####}), {some} shared");
            Assert.That(full, Is.GreaterThan(0));
            Assert.That(moved, Is.GreaterThan(5), "the posed bone's vertices did not move");
            Assert.That(worstFull, Is.LessThan(1e-2), "a vertex on the posed bone did not follow it");
            Assert.That(worstNone, Is.LessThan(1e-3), "a vertex off the posed bone moved");
        }
    }
}
