using System;
using System.Collections.Generic;
using System.Linq;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using Ms2.Ui.Touch;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Compares what a finger finds in a native window with what it finds in the original's movie, in the middle of each part.</summary>
static class FingerLooks
{
    /// <param name="own">The places where the native window answers in its own way, with the reason beside the call.</param>
    public static List<(string What, WindowLook Movie, WindowLook Native)> Compare(PressGestures.Side movie, string name, PressGestures.Side native, NativeWindowHost host,
        IEnumerable<(string What, double X, double Y)> places, Func<string, WindowLook, WindowLook, bool> own = null)
    {
        var all = new List<(string, WindowLook, WindowLook)>();
        var wrong = new List<string>();
        foreach (var (what, x, y) in places)
        {
            var (mx, my) = movie.E.LocalToGlobal(x, y);
            var (nx, ny) = native.E.LocalToGlobal(x, y);
            WindowLook theirs = WindowTargets.At(movie.P, movie.E, name, mx, my), ours = host.Look(nx, ny);
            string line = $"{what} at {x},{y}: original {theirs}, native {ours}";
            TestContext.WriteLine(line);
            all.Add((what, theirs, ours));
            // the native title bar moves no window under a finger, and a tap on it does nothing
            bool same = what.StartsWith("DragBar") ? ours == new WindowLook(FingerHit.None, FingerSpot.Plain)
                : theirs with { Row = 0 } == ours with { Row = 0 } && Math.Abs(theirs.Row - ours.Row) < 0.5;
            if (!same && own?.Invoke(what, theirs, ours) != true) wrong.Add(line);
        }
        Assert.That(all, Is.Not.Empty);
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
        return all;
    }
}
