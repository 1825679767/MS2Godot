using Ms2.Avm2.Flash;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>
/// The drawing's mesh (what the view draws): fills tessellate even-odd into triangles covering exactly the filled area,
/// strokes become one polyline per path, and a drawing that does not change is tessellated once and tested without
/// allocating (the views ask for the mesh every redraw and point-test the cursor several times a frame).
/// </summary>
public class DrawingMeshTests
{
    static double FillArea(DrawingMesh m)
    {
        double a = 0;
        foreach (var part in m.Parts)
        {
            if (part.Stroke) continue;
            for (int i = part.First; i + 2 < part.First + part.Count; i += 3)
            {
                double x0 = m.Points[2 * i], y0 = m.Points[2 * i + 1];
                double x1 = m.Points[2 * i + 2], y1 = m.Points[2 * i + 3];
                double x2 = m.Points[2 * i + 4], y2 = m.Points[2 * i + 5];
                a += Math.Abs((x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0)) / 2;
            }
        }
        return a;
    }

    static Drawing Rect(Drawing d, float x, float y, float w, float h)
    {
        d.MoveTo(x * 20, y * 20); d.LineTo((x + w) * 20, y * 20); d.LineTo((x + w) * 20, (y + h) * 20);
        d.LineTo(x * 20, (y + h) * 20); d.LineTo(x * 20, y * 20);
        return d;
    }

    [Test]
    public void AFrameTessellatesToItsArea()
    {
        var d = new Drawing();
        d.AcquirePath(true); d.BeginSolidFill(0xff000000);
        Rect(d, 0, 0, 100, 100);
        Rect(d, 25, 25, 50, 50);
        d.AcquirePath(true); d.EndFill();
        var m = d.Mesh();
        Assert.That(m.Parts.Count(x => !x.Stroke), Is.EqualTo(1), "one fill style, one part");
        Assert.That(FillArea(m), Is.EqualTo(100 * 100 - 50 * 50).Within(0.5));
    }

    [Test]
    public void ACurveTessellatesCloseToItsArea()
    {
        var d = new Drawing();
        d.AcquirePath(true); d.BeginSolidFill(0xff0000ff);
        d.AcquirePath(false); d.MoveTo(0, 0); d.CurveTo(2000, 2000, 0, 4000);
        d.AcquirePath(true); d.EndFill();
        // the area between a quadratic and its chord is two thirds of the control triangle: 2/3 * (200 * 100 / 2)
        Assert.That(FillArea(d.Mesh()), Is.EqualTo(2.0 / 3 * 10000).Within(10000 * 0.01));
    }

    [Test]
    public void AStrokeIsOnePolylinePerPath()
    {
        var d = new Drawing();
        d.ChangeLineStyle(80, 0xff004dff, true, 0, 0, 0, 3);
        d.AcquirePath(false); d.MoveTo(0, 0); d.LineTo(2000, 0); d.LineTo(2000, 2000);
        var m = d.Mesh();
        var strokes = m.Parts.Where(x => x.Stroke).ToArray();
        Assert.That(strokes, Has.Length.EqualTo(1));
        Assert.That(strokes[0].Width, Is.EqualTo(4f));
        Assert.That(strokes[0].Count, Is.EqualTo(3));
        Assert.That(m.Parts.Any(x => !x.Stroke), Is.False, "no fill");
    }

    [Test]
    public void AStaticDrawingTessellatesOnceAndTestsWithoutAllocating()
    {
        var d = new Drawing();
        d.ChangeLineStyle(60, 0xff0000ff, true, 0, 0, 0, 3);
        d.AcquirePath(true); d.BeginSolidFill(0x00000000);
        d.AcquirePath(false); d.MoveTo(0, 0); d.CurveTo(2000, 2000, 0, 4000); d.LineTo(-2000, 2000);
        d.AcquirePath(true); d.EndFill();
        var m = d.Mesh();
        int v = d.Version;
        bool hit = false;
        for (int i = 0; i < 4; i++) { d.Mesh(); hit |= d.PointTest(10, 100, true); _ = d.Bounds; }
        long allocated = Alloc.Least(() => { for (int i = 0; i < 1000; i++) { d.Mesh(); hit |= d.PointTest(10 + i % 30, 100, true); _ = d.Bounds; } });
        TestContext.WriteLine($"bytes allocated by 1000 mesh reads, point tests and bounds of an unchanged drawing: {allocated}");
        Assert.That(hit, Is.True);
        Assert.That(d.Mesh(), Is.SameAs(m), "the mesh is kept");
        Assert.That(d.Version, Is.EqualTo(v), "reading does not move the version");
#if !DEBUG
        Assert.That(allocated, Is.EqualTo(0));
#endif
    }

    [Test]
    public void AChangeRebuildsTheMesh()
    {
        var d = new Drawing();
        d.AcquirePath(true); d.BeginSolidFill(0xff000000);
        Rect(d, 0, 0, 10, 10);
        var m = d.Mesh();
        d.LineTo(500, 500);
        Assert.That(d.Mesh(), Is.Not.SameAs(m));
    }
}
