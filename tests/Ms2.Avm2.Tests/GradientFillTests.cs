using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>
/// flash.display.Graphics gradient and bitmap fills as the client records them (beginGradientFill @0x142448460 through
/// the gradient reader FUN_142441010, lineGradientStyle @0x14244f9a0, beginBitmapFill @0x1424482e0): the records, the
/// type and interpolation, the matrix from twips to the gradient's unit square, and the texture the renderer makes from
/// them (GradientRamp @0x1425e5a90, CalcImageSize @0x1425e6390, GradientImage::Decode @0x1425e68e0).
/// </summary>
public class GradientFillTests
{
    static (Runtime rt, Player p) Empty()
    {
        var rt = new Runtime();
        var layout = new JsonObject { ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 }, ["symbols"] = new JsonObject(), ["root"] = new JsonObject() };
        var p = new Player(rt, layout);
        Runtime.Current = rt;
        return (rt, p);
    }

    static AsGraphics Graphics(Runtime rt, Player p)
    {
        var s = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        p.Stage.addChild(s);
        return s.graphics;
    }

    static AsArray Arr(Runtime rt, params object[] items) => AsArray.Of(rt, items);

    static AsMatrix GradientBox(Runtime rt, double w, double h, double rot = 0, double dx = 0, double dy = 0)
    {
        var m = AsMatrix.New(rt, Mat.Identity);
        m.createGradientBox(w, h, rot, dx, dy);
        return m;
    }

    static byte[] Ramp(GradientData g) { var r = new byte[1024]; g.Ramp(r); return r; }

    static byte[] At(byte[] ramp, int i) => ramp[(i * 4)..(i * 4 + 4)];

    [Test]
    public void SaturationBarFillRecordsItsGradient()
    {
        // GradientButton.drawLinearRGB: the colour to black, opaque, over a box twice the bar's height turned 90 degrees
        var (rt, p) = Empty();
        var g = Graphics(rt, p);
        g.beginGradientFill("linear", Arr(rt, 0xCC3366, 0), Arr(rt, 1, 1), Arr(rt, 0, 255), GradientBox(rt, 20, 200, Math.PI / 2));
        g.drawRect(0, 0, 20, 100);
        g.endFill();
        Assert.That(rt.Errors, Is.Empty);
        Assert.That(g.Drawing.Describe(), Does.Contain("f00000000[Linear 0:ffcc3366 255:ff000000 m "), "a gradient fill, not a flat colour");
    }

    [Test]
    public void GradientMatrixMapsTheBoxOntoTheRamp()
    {
        var (rt, p) = Empty();
        var g = Graphics(rt, p);
        g.beginGradientFill("linear", Arr(rt, 0xCC3366, 0), Arr(rt, 1, 1), Arr(rt, 0, 255), GradientBox(rt, 20, 200, Math.PI / 2));
        g.drawRect(0, 0, 20, 100);
        g.endFill();
        var part = g.Drawing.Mesh().Parts.Single(q => !q.Stroke);
        var fill = part.Fill;
        Assert.That(fill?.Gradient, Is.Not.Null, "the mesh part carries the gradient");
        Assert.That(part.Drawn, Is.True);
        // turned 90 degrees: the ramp runs down; the box is 200 high, so the 100 high bar reaches half way
        foreach (var (y, u) in new[] { (0f, 0f), (50f, 0.25f), (100f, 0.5f) })
            Assert.That(fill.Apply(10 * 20, y * 20).U, Is.EqualTo(u).Within(1e-4), $"u at y {y}");
        Assert.That(fill.Apply(0, 0).U, Is.EqualTo(fill.Apply(20 * 20, 0).U).Within(1e-4), "no change across the bar");
    }

    [Test]
    public void RadialGradientCentresOnTheBox()
    {
        var (rt, p) = Empty();
        var g = Graphics(rt, p);
        g.beginGradientFill("radial", Arr(rt, 0xFFFFFF, 0x000000), Arr(rt, 1, 0.5), Arr(rt, 0, 255), GradientBox(rt, 100, 100, 0, 10, 20), "pad", "linearRGB", 0.5);
        var fill = g.Drawing.FillComplex[^1];
        var gd = fill.Gradient;
        Assert.That((gd.Type, gd.LinearRGB, gd.FocalRatio), Is.EqualTo((GradientType.FocalPoint, true, 0.5f)));
        Assert.That(gd.Colors, Is.EqualTo(new[] { 0xFFFFFFFFu, 0x7F000000u }), "alpha 0.5 is 127 (truncated)");
        var (u, v) = fill.Apply(60 * 20, 70 * 20);
        Assert.That((u, v), Is.EqualTo((0.5f, 0.5f)).Using<(float, float)>((a, b) => Math.Abs(a.Item1 - b.Item1) < 1e-4 && Math.Abs(a.Item2 - b.Item2) < 1e-4), "the box centre is the texture centre");
        Assert.That(fill.Apply(110 * 20, 70 * 20).U, Is.EqualTo(1f).Within(1e-4), "the box edge is the texture edge");
    }

    [Test]
    public void ReaderClampsRatiosAndAlphasAsTheClient()
    {
        var (rt, p) = Empty();
        var g = Graphics(rt, p);
        // a ratio past 255 and NaN both give 255, a negative ratio 0; an alpha past 1 is 255; a missing alpha is NaN (0)
        g.beginGradientFill("linear", Arr(rt, 0x112233, 0x445566, 0x778899, 0xAABBCC), Arr(rt, 2, 1, 0.5), Arr(rt, -5, 300, double.NaN, 128.9));
        var gd = g.Drawing.FillComplex[^1].Gradient;
        Assert.That(gd.Ratios, Is.EqualTo(new byte[] { 0, 255, 255, 128 }));
        Assert.That(gd.Colors, Is.EqualTo(new[] { 0xFF112233u, 0xFF445566u, 0x7F778899u, 0x00AABBCCu }));
    }

    [Test]
    public void AnUnknownTypeThrows2008()
    {
        var (rt, p) = Empty();
        var g = Graphics(rt, p);
        var e = Assert.Throws<AsThrow>(() => g.beginGradientFill("conic", Arr(rt, 0), Arr(rt, 1), Arr(rt, 0)));
        Assert.That(e.Message, Does.Contain("2008"));
    }

    [Test]
    public void AFillIsBegunWhenTheListsAreNotArrays()
    {
        // the reader returns early, beginGradientFill still begins the new (empty) complex fill: the client draws it from
        // a null image; we draw nothing, but the path is filled (hit, bounds)
        var (rt, p) = Empty();
        var g = Graphics(rt, p);
        g.beginGradientFill("linear", 0xff0000, 1, 0);
        g.drawRect(0, 0, 50, 50);
        g.endFill();
        var part = g.Drawing.Mesh().Parts.Single(q => !q.Stroke);
        Assert.That(part.Fill, Is.Not.Null);
        Assert.That(part.Fill.Gradient, Is.Null);
        Assert.That(part.Fill.Image, Is.Null);
        Assert.That(p.HitTestShapes(25, 25), Is.True);
    }

    [Test]
    public void LineGradientStyleSetsTheStrokesGradient()
    {
        var (rt, p) = Empty();
        var g = Graphics(rt, p);
        g.lineStyle(4, 0xff0000);
        g.lineGradientStyle("linear", Arr(rt, 0x00ff00, 0x0000ff), Arr(rt, 1, 1), Arr(rt, 0, 255), GradientBox(rt, 100, 10));
        g.moveTo(0, 0); g.lineTo(100, 0);
        var stroke = g.Drawing.Mesh().Parts.Single(q => q.Stroke);
        Assert.That(stroke.Fill?.Gradient, Is.Not.Null);
        Assert.That(stroke.Fill.Gradient.Colors, Is.EqualTo(new[] { 0xFF00FF00u, 0xFF0000FFu }));
        Assert.That(stroke.Fill.Apply(100 * 20, 0).U, Is.EqualTo(1f).Within(1e-4));
        // SameLineStyle is false for a gradient stroke: the same lineStyle again is a new style without the gradient
        g.lineStyle(4, 0xff0000);
        g.lineTo(100, 50);
        var strokes = g.Drawing.Mesh().Parts.Where(q => q.Stroke).ToArray();
        Assert.That(strokes.Last().Fill, Is.Null, "the plain style again");
    }

    [Test]
    public void BitmapFillKeepsItsModesAndMatrix()
    {
        var (rt, p) = Empty();
        var g = Graphics(rt, p);
        var bmp = (AsBitmapData)rt.GetClass("flash.display.BitmapData").Construct(Rt.Box(16), Rt.Box(8));
        var m = AsMatrix.New(rt, new Mat(2, 0, 0, 2, 10, 5));
        g.beginBitmapFill(bmp, m, false, true);
        g.drawRect(0, 0, 50, 50);
        var fill = g.Drawing.Mesh().Parts.Single(q => !q.Stroke).Fill;
        Assert.That((fill.Image, fill.Repeat, fill.Smooth), Is.EqualTo((bmp, false, true)));
        // the matrix places the bitmap: pixel (10 + 2 x, 5 + 2 y) is bitmap pixel (x, y)
        var (u, v) = fill.Apply(30 * 20, 21 * 20);
        Assert.That(u, Is.EqualTo(10f).Within(1e-3));
        Assert.That(v, Is.EqualTo(8f).Within(1e-3));
        // the defaults: repeat on, smoothing off
        g.beginBitmapFill(bmp);
        var d = g.Drawing.FillComplex[^1];
        Assert.That((d.Repeat, d.Smooth), Is.EqualTo((true, false)));
        var (du, dv) = d.Apply(20, 40);
        Assert.That(new[] { du, dv }, Is.EqualTo(new[] { 1f, 2f }).Within(1e-5));
    }

    [Test]
    public void LinearRampInterpolatesAsTheClient()
    {
        var gd = new GradientData(GradientType.Linear, 2, false);
        gd.Ratios[0] = 0; gd.Ratios[1] = 255;
        gd.Colors[0] = 0xFFFF0000; gd.Colors[1] = 0xFF0000FF;
        var r = Ramp(gd);
        // each entry is the blend one step on (ratio start - x0 + 1), in the byte-doubled 16-bit channels
        Assert.That(At(r, 0), Is.EqualTo(new byte[] { 254, 0, 1, 255 }));
        Assert.That(At(r, 127), Is.EqualTo(new byte[] { 127, 0, 128, 255 }));
        Assert.That(At(r, 255), Is.EqualTo(new byte[] { 0, 0, 255, 255 }));
        // before the first ratio and after the last the ends repeat
        gd.Ratios[0] = 64; gd.Ratios[1] = 192;
        r = Ramp(gd);
        Assert.That(At(r, 0), Is.EqualTo(new byte[] { 255, 0, 0, 255 }));
        Assert.That(At(r, 63), Is.EqualTo(new byte[] { 255, 0, 0, 255 }));
        Assert.That(At(r, 200), Is.EqualTo(new byte[] { 0, 0, 255, 255 }));
    }

    [Test]
    public void LinearRgbBlendsInGamma()
    {
        var gd = new GradientData(GradientType.Linear, 2, true);
        gd.Ratios[0] = 0; gd.Ratios[1] = 255;
        gd.Colors[0] = 0xFFFFFFFF; gd.Colors[1] = 0xFF000000;
        // white to black half way: 32639 / 65535 to the power 1 / 2.17 is 185, not 127
        Assert.That(At(Ramp(gd), 127), Is.EqualTo(new byte[] { 185, 185, 185, 255 }));
        var plain = new GradientData(GradientType.Linear, 2, false);
        gd.Ratios.CopyTo(plain.Ratios, 0); gd.Colors.CopyTo(plain.Colors, 0);
        Assert.That(At(Ramp(plain), 127), Is.EqualTo(new byte[] { 127, 127, 127, 255 }));
    }

    [Test]
    public void NoRecordsIsBlack()
    {
        var r = Ramp(new GradientData(GradientType.Linear, 0, false));
        Assert.That(At(r, 0), Is.EqualTo(new byte[] { 0, 0, 0, 255 }));
        Assert.That(At(r, 255), Is.EqualTo(new byte[] { 0, 0, 0, 255 }));
    }

    static GradientData Two(GradientType t, byte r1, uint c0, uint c1, bool lrgb = false)
    {
        var gd = new GradientData(t, 2, lrgb);
        gd.Ratios[1] = r1; gd.Colors[0] = c0; gd.Colors[1] = c1;
        return gd;
    }

    [Test]
    public void RadialTextureSizeFollowsTheSteepestChannel()
    {
        Assert.That(Two(GradientType.Linear, 255, 0xFFFFFFFF, 0xFF000000).ImageSize, Is.EqualTo((256, 1)));
        // slope 1: sqrt(1.18 * 5) = 2.43 -> 32; slope 255 / 64: -> 64; slope 255 / 8: -> 128
        Assert.That(Two(GradientType.Radial, 255, 0xFFFFFFFF, 0xFF000000).ImageSize, Is.EqualTo((32, 32)));
        Assert.That(Two(GradientType.Radial, 64, 0xFFFF0000, 0xFF0000FF).ImageSize, Is.EqualTo((64, 64)));
        Assert.That(Two(GradientType.Radial, 8, 0xFFFF0000, 0xFF0000FF).ImageSize, Is.EqualTo((128, 128)));
        Assert.That(Two(GradientType.Radial, 255, 0xFF808080, 0xFF808080).ImageSize, Is.EqualTo((64, 64)), "flat: the default size");
        // linearRGB is 1.5 times steeper: slope 255 / 32 is 64 alone, 128 in linearRGB
        Assert.That(Two(GradientType.Radial, 32, 0xFFFF0000, 0xFF0000FF).ImageSize, Is.EqualTo((64, 64)));
        Assert.That(Two(GradientType.Radial, 32, 0xFFFF0000, 0xFF0000FF, true).ImageSize, Is.EqualTo((128, 128)));
        // a focus past half way divides the slope by 1.01 - ratio: 3.98 / 0.11 -> 256
        var focal = Two(GradientType.FocalPoint, 64, 0xFFFF0000, 0xFF0000FF);
        focal.FocalRatio = 0.9f;
        Assert.That(focal.ImageSize, Is.EqualTo((256, 256)));
        focal.FocalRatio = 0.5f;
        Assert.That(focal.ImageSize, Is.EqualTo((64, 64)), "up to half way the focus keeps the size");
    }

    [Test]
    public void RadialTextureTakesTheRampByDistance()
    {
        var gd = Two(GradientType.Radial, 255, 0xFFFFFFFF, 0xFF000000);
        var (w, h) = gd.ImageSize;
        var px = new byte[w * h * 4];
        var ramp = new byte[1024];
        gd.Decode(px, ramp);
        byte[] Texel(int x, int y) => px[((y * w + x) * 4)..((y * w + x) * 4 + 4)];
        Assert.That(Texel(0, 0), Is.EqualTo(At(ramp, 255)), "the border is the last colour");
        Assert.That(Texel(w - 1, 7), Is.EqualTo(At(ramp, 255)));
        // texel (15, 15) of 32: centre 16, radius 15, distance sqrt(0.5): floor(0.707 * 256 / 15 + 0.5) = 12
        Assert.That(Texel(15, 15), Is.EqualTo(At(ramp, 12)));
        // texel (25, 15): x 9.5, y 0.5: floor(9.513 * 256 / 15 + 0.5) = 162
        Assert.That(Texel(25, 15), Is.EqualTo(At(ramp, 162)));
    }

    [Test]
    public void FocalTextureIsBrightestAtTheFocus()
    {
        var gd = Two(GradientType.FocalPoint, 255, 0xFFFFFFFF, 0xFF000000);
        gd.FocalRatio = 0.5f;
        var (w, h) = gd.ImageSize;
        var px = new byte[w * h * 4];
        gd.Decode(px, new byte[1024]);
        int R(int x, int y) => px[(y * w + x) * 4];
        // the focus is half way to the right edge: brighter there than at the centre, and the centre brighter than left
        int c = w / 2, f = c + (c - 1) / 2;
        Assert.That(R(f, c), Is.GreaterThan(R(c, c)));
        Assert.That(R(c, c), Is.GreaterThan(R(2, c)));
        // half a texel off the focus (the row is between texel centres): the brightest texel of its row
        Assert.That(Enumerable.Range(1, w - 2).Max(x => R(x, c)), Is.EqualTo(R(f, c)));
    }

    [Test]
    public void SingularMatrixInvertsToItsNegatedTranslation()
    {
        Assert.That(ComplexFill.Inverse(0, 0, 100, 0, 0, 40), Is.EqualTo((1f, 0f, -100f, 0f, 1f, -40f)));
        var (sx, shx, tx, shy, sy, ty) = ComplexFill.Inverse(2, 0, 10, 0, 4, 20);
        Assert.That((sx, shx, tx, shy, sy, ty), Is.EqualTo((0.5f, 0f, -5f, 0f, 0.25f, -5f)));
    }
    [Test]
    public void CreateBoxRotatesThenScales()
    {
        // Matrix::createBox @0x142488df0: rotation, then scaling, then translation: b = sy*sin, c = -sx*sin
        var (rt, _) = Empty();
        var m = AsMatrix.New(rt, Mat.Identity);
        m.createBox(2, 3, Math.PI / 2, 5, 7);
        var r = m.M;
        Assert.That(new[] { r.A, r.B, r.C, r.D, r.Tx, r.Ty }, Is.EqualTo(new[] { 0.0, 3, -2, 0, 5, 7 }).Within(1e-12));
    }

    [Test]
    public void CreateBoxAppendsToTheCurrentMatrix()
    {
        var (rt, _) = Empty();
        var m = AsMatrix.New(rt, new Mat(1, 0, 0, 1, 10, 20));
        m.createBox(2, 2);
        var r = m.M;
        Assert.That(new[] { r.A, r.B, r.C, r.D, r.Tx, r.Ty }, Is.EqualTo(new[] { 2.0, 0, 0, 2, 20, 40 }).Within(1e-12));
    }

    [Test]
    public void CreateGradientBoxTurnsTheBoxBeforeScalingIt()
    {
        // Matrix::createGradientBox @0x142488ef0, from the identity: the saturation bar's 20 x 200 box turned 90 degrees
        // runs its ramp over the 200
        var m = GradientBox(Empty().rt, 20, 200, Math.PI / 2, 1, 2);
        var r = m.M;
        Assert.That(new[] { r.A, r.B, r.C, r.D, r.Tx, r.Ty },
            Is.EqualTo(new[] { 0.0, 200 / 1638.4, -20 / 1638.4, 0, 11, 102 }).Within(1e-6));
    }

    [Test]
    public void SameRecordsAreTheSameGradient()
    {
        // the renderer keeps one texture per gradient: a redraw with the same records finds it, a changed colour does not
        static GradientData Make(uint c)
        {
            var g = new GradientData(GradientType.Linear, 2, false);
            g.Ratios[0] = 0; g.Ratios[1] = 255; g.Colors[0] = c; g.Colors[1] = 0xFF000000;
            return g;
        }
        Assert.That(Make(0xFFCC3366), Is.EqualTo(Make(0xFFCC3366)));
        Assert.That(Make(0xFFCC3366).GetHashCode(), Is.EqualTo(Make(0xFFCC3366).GetHashCode()));
        Assert.That(Make(0xFFCC3366), Is.Not.EqualTo(Make(0xFFCC3367)));
        var radial = new GradientData(GradientType.Radial, 2, false);
        radial.Ratios[1] = 255; radial.Colors[0] = 0xFFCC3366; radial.Colors[1] = 0xFF000000;
        Assert.That(radial, Is.Not.EqualTo(Make(0xFFCC3366)));
    }

    static GradientData Linear(uint c)
    {
        var g = new GradientData(GradientType.Linear, 2, false);
        g.Ratios[1] = 255; g.Colors[0] = c; g.Colors[1] = 0xFF000000;
        return g;
    }

    /// <summary>One build of a drawing's gradients: claims first, then each gradient's texture (kept, a free one or new).</summary>
    static string[] Build(GradientTextures<string> tex, List<string> dropped, ref int made, params GradientData[] drawn)
    {
        foreach (var gd in drawn) tex.Claim(gd);
        tex.Release();
        var got = new string[drawn.Length];
        for (int i = 0; i < drawn.Length; i++)
        {
            if (tex.TryGet(drawn[i], out var t)) { got[i] = t; continue; }
            var (w, h) = drawn[i].ImageSize;
            if (!tex.TakeFree(w, h, out t)) t = "tex" + made++;
            tex.Add(drawn[i], w, h, t);
            got[i] = t;
        }
        tex.End(dropped.Add);
        return got;
    }

    [Test]
    public void AChangedGradientTakesTheFreeTextureNotAnUnchangedOnes()
    {
        // [G1, G2] then [G3, G2]: G2 keeps its texture and G3 decodes into G1's, even though G3 is built first
        var tex = new GradientTextures<string>();
        var dropped = new List<string>();
        int made = 0;
        Assert.That(Build(tex, dropped, ref made, Linear(0xFF111111), Linear(0xFF222222)), Is.EqualTo(new[] { "tex0", "tex1" }));
        Assert.That(Build(tex, dropped, ref made, Linear(0xFF333333), Linear(0xFF222222)), Is.EqualTo(new[] { "tex0", "tex1" }));
        Assert.That(made, Is.EqualTo(2), "no new texture");
        Assert.That(dropped, Is.Empty);
        // the same drawing again keeps both
        Assert.That(Build(tex, dropped, ref made, Linear(0xFF333333), Linear(0xFF222222)), Is.EqualTo(new[] { "tex0", "tex1" }));
    }

    [Test]
    public void TexturesNoGradientTakesAreDropped()
    {
        var tex = new GradientTextures<string>();
        var dropped = new List<string>();
        int made = 0;
        var radial = new GradientData(GradientType.Radial, 2, false);
        radial.Ratios[1] = 255; radial.Colors[0] = 0xFFFFFFFF; radial.Colors[1] = 0xFF000000;
        Build(tex, dropped, ref made, Linear(0xFF111111), radial);
        // one linear gradient left: the radial texture (another size) is dropped, the linear one changes in place
        Assert.That(Build(tex, dropped, ref made, Linear(0xFF444444)), Is.EqualTo(new[] { "tex0" }));
        Assert.That(dropped, Is.EqualTo(new[] { "tex1" }));
        Assert.That(tex.Count, Is.EqualTo(1));
        tex.Clear(dropped.Add);
        Assert.That(dropped, Is.EqualTo(new[] { "tex1", "tex0" }));
        Assert.That(tex.Count, Is.EqualTo(0));
    }

    [Test]
    public void ManyRecordsRampWithoutCopying()
    {
        // the ramp reads the records in place: a script's large colour array does not go to the stack
        const int n = 200_000;
        var g = new GradientData(GradientType.Linear, n, false);
        for (int i = 0; i < n; i++) { g.Ratios[i] = (byte)(i * 256L / n); g.Colors[i] = 0xFF000000 | (uint)(i * 256L / n); }
        var ramp = new byte[256 * 4];
        g.Ramp(ramp);
        Assert.That(ramp[255 * 4 + 2], Is.EqualTo(255));
        var none = new GradientData(GradientType.Linear, 0, false);
        none.Ramp(ramp);
        Assert.That(ramp[128 * 4 + 3], Is.EqualTo(255), "no records: opaque black");
        Assert.That(ramp[128 * 4], Is.EqualTo(0));
    }
}
