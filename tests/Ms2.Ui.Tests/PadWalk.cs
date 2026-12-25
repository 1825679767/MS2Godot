using Ms2.Ui.Pad;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Goes over a window with the directions alone.</summary>
static class PadWalk
{
    static readonly (int X, int Y)[] Ways = { (1, 0), (-1, 0), (0, 1), (0, -1) };

    public static PadFocus On(IPadWindow window)
    {
        var f = new PadFocus();
        f.Enter(window);
        Rest(f);
        Assert.That(f.On, Is.True, "the window has a place");
        return f;
    }

    /// <summary>The player looks at what came: half a second without a press.</summary>
    public static void Rest(PadFocus f) { for (int i = 0; i < 30; i++) f.Tick(0, 0, 0, 0.016); }

    public static List<PadPart> Places(IPadWindow window)
    {
        var parts = new PadParts();
        window.ListPlaces(parts);
        return Enumerable.Range(0, parts.Count).Select(i => parts[i]).ToList();
    }

    /// <summary>Each place the window has now is reached from the one the focus begins on, and none is named twice.</summary>
    public static void ReachesAll(PadFocus f)
    {
        var all = Places(f.Window).Select(p => (p.Kind, p.Index)).ToList();
        Assert.That(all, Is.Unique);
        Assert.That(Places(f.Window).Select(p => f.Window.WordFor(p)).Where(w => w?.Contains('<') == true), Is.Empty, "a label is plain text");
        var seen = new HashSet<(int, int)> { (f.At.Kind, f.At.Index) };
        var next = new Queue<(int Kind, int Index)>(seen);
        while (next.TryDequeue(out var at))
            foreach (var (x, y) in Ways)
            {
                if (!f.StandOn(at.Kind, at.Index)) continue;      // a row that scrolled away
                f.Move(x, y);
                if (seen.Add((f.At.Kind, f.At.Index))) next.Enqueue((f.At.Kind, f.At.Index));
            }
        Assert.That(all.Where(p => !seen.Contains(p)), Is.Empty);
    }

    /// <summary>A frame with a resting focus costs no memory.</summary>
    public static void CostsNothing(PadFocus f)
    {
        void Frames() { for (int i = 0; i < 200; i++) f.Tick(0, 0, 0, 0.016); }
        Frames();
        Assert.That(Alloc.Least(Frames), Is.Zero);
    }
}
