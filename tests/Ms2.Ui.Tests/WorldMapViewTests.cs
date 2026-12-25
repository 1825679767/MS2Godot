using System;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The motion of the map's view by itself: the drag, and the way to another scale.</summary>
public class WorldMapViewTests
{
    static WorldMapView View()
    {
        var v = new WorldMapView();
        v.Place(0, 0, 1000, 800);
        v.SetMap(4000, 3000);
        v.Pan(-600, -500);
        return v;
    }

    [Test]
    public void ADragGoesOnWhetherOrNotAnybodyListens()
    {
        foreach (bool listens in new[] { false, true })
        {
            var v = View();
            int told = 0;
            if (listens) v.DragChanged = _ => told++;
            double x = v.X;
            v.Take(500, 400);
            Assert.That(v.Dragging, Is.True);
            v.Drag(450, 400);
            Assert.That(v.X, Is.EqualTo(x - 50).Within(1e-9));
            v.Release();
            v.Release();
            Assert.That((v.Dragging, told), Is.EqualTo((false, listens ? 2 : 0)));
        }
    }

    /// <summary>A map that stopped at its edge goes on when the mouse is back where it stopped, and never jumps.</summary>
    [Test]
    public void TheMapStopsAtItsEdgeWithoutAJump()
    {
        var v = View();
        v.Take(500, 400);
        double last = v.X;
        for (int x = 500; x > -20000; x -= 100) { v.Drag(x, 400); Assert.That(v.X, Is.LessThanOrEqualTo(last)); last = v.X; }
        double edge = v.X;
        v.Drag(-19000, 400);
        Assert.That(v.X, Is.EqualTo(edge), "still behind the edge");
        v.Drag(500, 400);
        Assert.That(v.X, Is.EqualTo(-600).Within(1e-9), "back where it was taken");
    }

    /// <summary>The window at rest runs no frame until it hears that something moved.</summary>
    [Test]
    public void ANotchAtRestTellsTheWindowBeforeTheMapMoves()
    {
        var v = View();
        v.Glide = true;
        v.Zoom(-3, 500, 400);
        v.Settle();
        int told = 0;
        v.Moved = () => told++;
        double scale = v.Scale;
        Assert.That(v.Zoom(2, 500, 400), Is.True);
        Assert.That((told, v.Gliding, v.Scale), Is.EqualTo((1, true, scale)));
        for (int i = 0; i < 120 && v.Gliding; i++) v.Advance(1 / 60.0);
        Assert.That(v.Gliding, Is.False);
        Assert.That(v.Scale, Is.EqualTo(v.ScaleAt(v.Step)).Within(1e-9).And.GreaterThan(scale));
    }
}
