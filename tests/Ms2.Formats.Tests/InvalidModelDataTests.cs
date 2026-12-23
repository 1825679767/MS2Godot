using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>A few model and effect files hold NaN: vertices, bounding spheres, node transforms. The client draws nothing with
/// them; here one of them reaching the renderer as a transparent draw's box or transform breaks its sort (GitHub issue #249),
/// so the loaders take them out (<see cref="Xform.Collapsed"/>, ModelData.DropInvalidVertices, EffectScene.DropInvalidNodes).</summary>
[DataFixture]
public class InvalidModelDataTests
{
    static bool Finite(float[] a) => a == null || Array.TrueForAll(a, float.IsFinite);

    /// <summary>What of the mesh is not finite, or null.</summary>
    static string Broken(ModelMesh m) =>
        !Finite(m.Positions) ? "vertices" : !Finite(m.Bound) ? "bound" : !Finite(m.Weights) ? "weights"
        : m.BoneBounds != null && m.BoneBounds.Exists(b => !Finite(b.Bound)) ? "bone bound"
        : m.SkinBinds != null && m.SkinBinds.Values.Any(b => !b.IsFinite) ? "skin bind"
        : m.Morph != null && m.Morph.Deltas.Any(d => !Finite(d)) ? "morph target"
        : !m.Local.IsFinite || !m.BoundToRoot.IsFinite ? "transform" : null;

    static EffectScene Effect(PackSet packs, string entry) =>
        EffectScene.Load(NifFile.Load(new NifSpec(NifEnv.NifXml()), packs.Read("Resource/Model/Effect", entry)));

    /// <summary>Every model and effect of the data: nothing a loader hands out is non-finite.</summary>
    [Test, GameData]
    public void NothingLoadedIsNonFinite([Values("Effect", "Npc", "Map", "Item", "Character", "Tool")] string name)
    {
        using var packs = new PackSet(DataSets.Dir());
        var spec = new NifSpec(NifEnv.NifXml());
        string archive = "Resource/Model/" + name;
        int files = 0, meshes = 0;
        var bad = new List<string>();
        foreach (var entry in packs.List(archive).Where(e => e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)))
        {
            NifFile f; ModelData md = null; EffectScene sc = null;
            try
            {
                f = NifFile.Load(spec, packs.Read(archive, entry));
                if (name == "Effect") sc = EffectScene.Load(f); else md = ModelData.Load(f);
            }
            catch (Exception e) when (e is NotSupportedException or ArgumentOutOfRangeException) { continue; }
            files++;
            foreach (var m in sc != null ? sc.Meshes.Select(m => m.Mesh) : md.Meshes)
            {
                meshes++;
                if (Broken(m) is { } what) bad.Add($"{entry} [{m.Name}] {what}");
            }
            if (md != null) bad.AddRange(md.Bones.Where(b => !b.Rest.IsFinite || !b.World.IsFinite).Select(b => $"{entry} bone {b.Name}"));
            if (sc != null)
            {
                bad.AddRange(sc.Nodes.Where(n => !n.Local.IsFinite).Select(n => $"{entry} node {n.Name}"));
                bad.AddRange(sc.Systems.Where(d => !Finite(d.Bound)).Select(d => $"{entry} system {d.Name}"));
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Var} {name}: {files} files, {meshes} meshes, {bad.Count} not finite");
        Assert.That(files, Is.Positive);
        Assert.That(bad, Is.Empty);
    }

    /// <summary>The Magic Claw cast effect's sphere has no finite vertex: it is no mesh, and the effect's others stay.</summary>
    [Test, GameData]
    public void TheMagicClawSphereIsNoMesh()
    {
        using var packs = new PackSet(DataSets.Dir());
        var sc = Effect(packs, "ch/skill/wizard/eff_wizard_magicclaw_cast_01_a.nif");
        TestContext.Out.WriteLine($"{sc.Meshes.Count} meshes, {sc.Systems.Count} systems");
        Assert.That(sc.Meshes.Any(m => m.Mesh.Name == "Editable Poly"), Is.False);
        Assert.That(sc.Meshes.Count + sc.Systems.Count, Is.Positive);
    }

    /// <summary>A skinned mesh with some vertices on a node that is NaN for the whole effect, in the file or by its keys, loses
    /// the triangles on them and keeps the others, all its nodes finite at every time so that it is drawn; one with every
    /// vertex on such a node is no mesh; one whose NaN node gets its value from the keys keeps every triangle.</summary>
    [TestCase("cinematic/cine_anosptos_separate_a.nif", "Anos_Body:0", "some"), GameData]
    [TestCase("bg/perform/eff_perform_pinkbeanguitar_a01_play03.nif", "Megaphone", "none")]
    [TestCase("bg/perform/eff_perform_pinkbeanguitar_a01_play03.nif", "Skycong", "none")]
    [TestCase("ch/emotion/eff_emotion_deepsleep_loop_a01.nif", "Sphere", "none")]
    [TestCase("ch/fly/40400113_f_colosseummanager_idle_a.nif", "40400113_F_ColosseumManager", "all")]
    public void OnlyTheTrianglesOnAnInvalidNodeGo(string entry, string mesh, string kept)
    {
        using var packs = new PackSet(DataSets.Dir());
        var f = NifFile.Load(new NifSpec(NifEnv.NifXml()), packs.Read("Resource/Model/Effect", entry));
        int all = ModelData.Load(f, keepCulledSubtrees: true, keepMasterParticles: true).Meshes.Single(m => m.Name == mesh).Indices.Length / 3;
        var sc = EffectScene.Load(f);
        var em = sc.Meshes.SingleOrDefault(m => m.Mesh.Name == mesh);
        int left = em == null ? 0 : em.Mesh.Indices.Length / 3;
        TestContext.Out.WriteLine($"{mesh}: {left} of {all} triangles");
        Assert.That(left, kept == "some" ? Is.InRange(1, all - 1) : Is.EqualTo(kept == "all" ? all : 0));
        if (em == null) return;
        foreach (int q in em.SkinNodes)
            for (int i = q; i >= 0; i = sc.Nodes[i].Parent)
            {
                var n = sc.Nodes[i];
                Assert.That(n.Local.IsFinite, n.Name);
                for (double t = 0; n.Anim != null && t <= sc.Duration; t += 0.1)
                {
                    double lt = n.AnimCtl?.Local(t) ?? t;
                    if (n.Anim.S != null) Assert.That(double.IsFinite(n.Anim.S(lt)), $"{n.Name} scale at {t}");
                    if (n.Anim.T != null) { var v = n.Anim.T(lt); Assert.That(double.IsFinite(v.X + v.Y + v.Z), $"{n.Name} place at {t}"); }
                    if (n.Anim.R != null) { var r = n.Anim.R(lt); Assert.That(double.IsFinite(r.W + r.X + r.Y + r.Z), $"{n.Name} turn at {t}"); }
                }
            }
    }

    [Test]
    public void DropInvalidVerticesKeepsTheOthers()
    {
        float x = float.NaN;
        ModelMesh Quad(params float[] p) => new() { Positions = p, Indices = new[] { 0, 1, 2, 1, 3, 2 } };
        var m = Quad(1, 1, 1, 2, 1, 1, 1, 2, 1, x, 2, 1);
        Assert.That(ModelData.DropInvalidVertices(m));
        Assert.That(m.Indices, Is.EqualTo(new[] { 0, 1, 2 }));
        Assert.That(m.Positions, Is.EqualTo(new float[] { 1, 1, 1, 2, 1, 1, 1, 2, 1, 1, 1, 1 }), "the invalid vertex lies on a drawn one");
        Assert.That(ModelData.DropInvalidVertices(Quad(x, 1, 1, 2, x, 1, 1, 2, x, x, 2, 1)), Is.False, "nothing is left");
    }

    [Test]
    public void ACollapsedTransformKeepsItsFiniteParts()
    {
        var turn = new double[] { 0, -1, 0, 1, 0, 0, 0, 0, 1 };
        var good = new Xform(new Vec3(1, 2, 3), turn, 2);
        Assert.That(good.Collapsed(), Is.EqualTo(good));
        var moved = (good with { T = new Vec3(double.NaN, 0, 0) }).Collapsed();
        Assert.That((moved.T, moved.R, moved.S), Is.EqualTo((new Vec3(0, 0, 0), turn, 0.0)));
        var turned = (good with { R = new double[] { 1, 0, 0, 0, double.NaN, 0, 0, 0, 1 } }).Collapsed();
        Assert.That(turned.IsFinite && turned.S == 0 && turned.T == good.T);
    }
}
