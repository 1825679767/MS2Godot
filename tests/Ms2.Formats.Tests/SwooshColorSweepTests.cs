using System.Xml.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// A nif swoosh draws its trail with the walked mesh's own material and vertex colour properties (CSwooshEffect init,
/// swoosheffectparam.cpp:353-390), white vertex colours and no lights (the effect root is an EffectNode(false, false)), so its
/// colour is the base map times the material emissive, the detail map doubling it and the glow map added whole. The sweep reads
/// every swoosh effect of the data set, pins that each nif swoosh's walked mesh has a material emissive and no vertex colour
/// source that would stand in for it, and prints each nif's emissive (the base map was multiplied by 1 before the trail took it).
/// </summary>
[DataFixture]
public class SwooshColorSweepTests
{
    const string EffectArchive = "Resource/Model/Effect";
    const string Captured = "item/cape/eff_mantle_moonrabbit_trail.nif";

    /// <summary>The captured trail (the Moon Rabbit cape's battle idle swoosh, D3D9 capture: the trail's vertex shader writes
    /// <c>mov o1, c12</c>, with c12 = g_MaterialEmissive = 0.866667, 0.6, 0.137255, 0.4): its walked mesh holds that emissive
    /// and alpha, and its vertex colour property has lighting E.</summary>
    [Test, GameData]
    public void CapturedTrailHoldsTheDrawnEmissive()
    {
        using var packs = new PackSet(DataSets.Dir());
        if (!packs.Exists(EffectArchive, Captured)) Assert.Ignore($"{Captured} is not in this data set");
        var w = EffectScene.Load(NifFile.Load(new NifSpec(NifEnv.NifXml()), packs.Read(EffectArchive, Captured))).WalkedMesh;
        Assert.That(w, Is.Not.Null, "the captured trail has a walked mesh");
        Assert.That(w!.Emissive, Is.Not.Null);
        Assert.That(w.Emissive![0], Is.EqualTo(0.866667f).Within(1e-3f), "emissive r = c12.x");
        Assert.That(w.Emissive[1], Is.EqualTo(0.6f).Within(1e-3f), "emissive g = c12.y");
        Assert.That(w.Emissive[2], Is.EqualTo(0.137255f).Within(1e-3f), "emissive b = c12.z");
        Assert.That(w.MaterialAlpha, Is.EqualTo(0.4f).Within(1e-3f), "material alpha = c12.w");
        Assert.That(w.LightingE, Is.True, "the captured trail's vertex colour property has lighting E");
    }

    [Test, GameData]
    public void EveryNifSwooshTakesItsMaterialEmissive()
    {
        using var packs = new PackSet(DataSets.Dir());
        var users = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (var entry in packs.List("Xml").Where(e => e.StartsWith("effect/", StringComparison.Ordinal) && e.EndsWith(".xml", StringComparison.Ordinal)))
        {
            XDocument x;
            try { x = PackXml.Parse(packs.Read("Xml", entry)); } catch (Exception) { continue; }
            foreach (var p in EffectTable.Parse(x))
            {
                if (p.Strip == null || p.TypeId != EffectSkipTable.TypeSwoosh || p.Strip.NifPath.Length == 0) continue;
                string nif = p.Strip.NifPath.Replace('\\', '/').ToLowerInvariant();
                if (!packs.Exists(EffectArchive, nif)) continue;
                if (!users.TryGetValue(nif, out var s)) users[nif] = s = new(StringComparer.Ordinal);
                s.Add(entry);
            }
        }
        var spec = new NifSpec(NifEnv.NifXml());
        static string F(float[] c) => string.Join(",", c.Take(3).Select(v => v.ToString("0.###")));
        int noMesh = 0, white = 0, black = 0, coloured = 0, blackGlow = 0, guarded = 0;
        var rank = new List<(double change, string row)>();
        var blackRows = new List<string>();
        foreach (var (nif, us) in users)
        {
            var sc = EffectScene.Load(NifFile.Load(spec, packs.Read(EffectArchive, nif)));
            var w = sc.WalkedMesh;
            if (w == null) { noMesh++; continue; }  // the client finds no mesh and makes no swoosh (swoosheffectparam.cpp:361-362)
            // The client sets the walked mesh's material and texturing controllers to their begin key (swoosheffectparam.cpp:371-385);
            // SwooshEffect.EmissiveOf and the material alpha read the static values, which is the same only while no emissive colour
            // or alpha controller drives that mesh. A walked mesh that is culled (read on its own) has no controllers read.
            if (sc.Meshes.FirstOrDefault(m => ReferenceEquals(m.Mesh, w)) is { } em)
            {
                guarded++;
                Assert.That(em.Alpha == null && !em.Colors.Any(c => c.Target == 3), Is.True,  // 3: the emissive (self-illum) target
                    $"{nif}: swoosh walked mesh has a material controller (emissive or alpha): take its begin key in EmissiveOf");
            }
            Assert.That(w.Emissive, Is.Not.Null, $"{nif}: the walked mesh has a material, so the trail has an emissive");
            int src = w.VertexColorFlags >= 0 ? (w.VertexColorFlags >> 4) & 3 : 0;
            Assert.That(src, Is.Not.EqualTo(1), $"{nif}: white vertex colours as the emissive source would replace the material emissive");
            var e = w.Emissive!;
            bool glow = w.Textures.ContainsKey("glow");
            string light = w.LightingE ? "E" : $"EAD amb {(w.Ambient is { } a ? F(a) : "-")} dif {(w.Diffuse is { } d ? F(d) : "-")}";
            string row = $"{nif}\temissive {F(e)}\tlighting {light}\tblend {w.Blend}\talpha {w.MaterialAlpha:0.###}\tmaps {string.Join("+", w.Textures.Keys)}\tusers {us.Count}\t{us.First()}";
            if (e[0] == 1 && e[1] == 1 && e[2] == 1) white++;
            else if (e[0] == 0 && e[1] == 0 && e[2] == 0) { black++; if (glow) blackGlow++; blackRows.Add(row); }
            else coloured++;
            rank.Add((Math.Abs(1 - e[0]) + Math.Abs(1 - e[1]) + Math.Abs(1 - e[2]), row));
        }
        TestContext.Out.WriteLine($"SUMMARY\t{DataSets.Var}\tnif swooshes {users.Count}\tno mesh {noMesh}\twhite {white}\tcoloured {coloured}\tblack {black} (with glow map {blackGlow})\tcontroller guard on {guarded}");
        foreach (var (change, row) in rank.OrderByDescending(r => r.change).ThenBy(r => r.row, StringComparer.Ordinal))
            TestContext.Out.WriteLine($"CENSUS\t{DataSets.Var}\t{change:0.###}\t{row}");
        foreach (var row in blackRows) TestContext.Out.WriteLine($"BLACK\t{DataSets.Var}\t{row}");
        Assert.That(users.Count, Is.GreaterThan(100), "the sweep reads the swoosh effects");
        Assert.That(guarded, Is.GreaterThanOrEqualTo(users.Count - noMesh - 2), "the controller guard sees the walked meshes (a culled one is read alone)");
        Assert.That(users.ContainsKey(Captured), Is.True, $"{Captured}: the captured trail is a swoosh of the data");
        Assert.That(coloured, Is.GreaterThan(white), "most nif swooshes carry a coloured emissive");
    }
}
