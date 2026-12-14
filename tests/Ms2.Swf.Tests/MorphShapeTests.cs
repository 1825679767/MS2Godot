using Ms2.Formats.Pack;
using Ms2.Swf;
using NUnit.Framework;

namespace Ms2.Swf.Tests;

/// <summary>
/// Every DefineMorphShape of every UI movie (GitHub issue #138): the layout keeps the start outline and, per point, the
/// paired end point, so a mask can be drawn at any ratio (MorphCharacterDef::Read @0x14265f0b0, sfr_gfx_08s3.cpp:122;
/// MorphInterpolator::ReadEdge @0x14262c600). Before, a morph kept only its bounds and drew nothing.
/// </summary>
[DataFixture]
public class MorphShapeTests
{
    static (float X0, float Y0, float X1, float Y1) Box(float[] p)
    {
        float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
        for (int i = 0; i < p.Length; i += 2)
        {
            x0 = Math.Min(x0, p[i]); x1 = Math.Max(x1, p[i]);
            y0 = Math.Min(y0, p[i + 1]); y1 = Math.Max(y1, p[i + 1]);
        }
        return (x0, y0, x1, y1);
    }

    [Test, GameData]
    public void EveryMorphShapeKeepsItsStartAndEndOutline()
    {
        var packs = new PackSet(DataSets.Dir());
        int movies = 0, morphs = 0;
        var bad = new List<string>();
        foreach (var e in packs.List("Resource/Gfx").Where(e => e.EndsWith(".gfx", StringComparison.OrdinalIgnoreCase)).OrderBy(e => e, StringComparer.Ordinal))
        {
            SwfMovie m;
            try { m = SwfMovie.Parse(packs.Read("Resource/Gfx", e)); }
            catch (FormatException) { continue; }   // a pack-reader limitation (fonts_kr.gfx)
            var ms = m.Characters.Values.Where(c => c.Kind == CharKind.MorphShape).ToList();
            if (ms.Count == 0) continue;
            movies++;
            morphs += ms.Count;
            foreach (var c in ms)
            {
                var at = $"{e} morph {c.Id}";
                if (c.Paths is not { Count: > 0 }) { bad.Add(at + ": no outline"); continue; }
                foreach (var p in c.Paths)
                {
                    if (p.To == null || p.To.Length != p.Points.Length) { bad.Add(at + ": end points not paired"); continue; }
                    // the start outline fills the tag's start bounds
                    var b = Box(p.Points);
                    if (Math.Abs(b.X0 - c.Bounds.X) > 0.1 || Math.Abs(b.Y0 - c.Bounds.Y) > 0.1
                        || Math.Abs(b.X1 - (c.Bounds.X + c.Bounds.W)) > 0.1 || Math.Abs(b.Y1 - (c.Bounds.Y + c.Bounds.H)) > 0.1)
                        bad.Add($"{at}: start outline {b} vs bounds {c.Bounds}");
                }
            }
            foreach (var pr in m.Problems.Where(pr => pr.StartsWith("tag 46 ") || pr.StartsWith("tag 84 "))) bad.Add($"{e}: {pr}");
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: {movies} movies, {morphs} morph shapes");
        Assert.That(bad, Is.Empty, string.Join("\n", bad));
        // both data sets: the same 26 morphs in 10 movies, every one a clip mask (lines, gauges, the house mark's line)
        Assert.That((movies, morphs), Is.EqualTo((10, 26)));
    }

    [Test, GameData]
    public void TheHouseMarkLineMasksGrowAndShrinkBetweenTheirTagOutlines()
    {
        var m = SwfMovie.Parse(new PackSet(DataSets.Dir()).Read("Resource/Gfx", "uihousemark.gfx"));
        (float, float, float, float) Start(int id) { var b = Box(m.Characters[id].Paths[0].Points); return (MathF.Round(b.X0, 1), MathF.Round(b.Y0, 1), MathF.Round(b.X1, 1), MathF.Round(b.Y1, 1)); }
        (float, float, float, float) End(int id) { var b = Box(m.Characters[id].Paths[0].To); return (MathF.Round(b.X0, 1), MathF.Round(b.Y0, 1), MathF.Round(b.X1, 1), MathF.Round(b.Y1, 1)); }
        // open: 51 grows from the icon (y 145) to 74, 54 settles at 79; close: 56 drops back to 144.7, 57 to the bottom
        Assert.That((Start(51), End(51)), Is.EqualTo(((-10f, 145f, 14f, 149f), (-10f, 74f, 14f, 149f))));
        Assert.That((Start(54), End(54)), Is.EqualTo(((-10f, 74f, 14f, 149f), (-10f, 79f, 14f, 149f))));
        Assert.That((Start(56), End(56)), Is.EqualTo(((-10f, 74f, 14f, 149f), (-10f, 144.7f, 14f, 148.7f))));
        Assert.That((Start(57), End(57)), Is.EqualTo(((-10f, 144.7f, 14f, 148.7f), (-10f, 148.7f, 14f, 152.7f))));
    }
}
