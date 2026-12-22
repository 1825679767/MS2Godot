using System.Runtime.CompilerServices;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The whole list: a click inside any dialog never reaches the field. The game's mouse handling returns while the UI movie's
/// sampled hit flag is set (CMouseController::OnMouseMessage @0x140ad1da0, mousecontroller.cpp:336-344, reading
/// GFxManager::FUN_1422aeed0(2)); the flag is the movie's HitTest_ShapesNoInvisible at the cursor, taken every 50 ms
/// (CUIService::FUN_141aec760, uiservice.cpp:2896-2910). Here that sample is <see cref="Player.HitTestShapes"/> (what each
/// movie view's sample calls) and the press/release rule is <see cref="MouseReleaseGate"/> (what the click to move runs).
/// Every dialog controller whose movie has a Window (the dialogs of DialogDepthLayerTests, which sit above one another by
/// their layers) is loaded, its window shown, and every visible part of the window that draws at its own centre is pressed
/// there: the sample is "over" and the click does not walk. A point where no dialog draws still walks.
/// </summary>
[DataFixture]
// opens every dialog movie, so one at a time: next to the other whole-list fixtures a full run ran out of heap (OutOfMemoryException in the ABC read)
[NonParallelizable]
public class DialogClickHoldsFieldTests
{
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();

    static void Init()
    {
        if (src == null) src = TestData.Movies(packs = TestData.Packs(DataSets.Dir()));
    }

    /// <summary>Whether the point is inside a mask by the mask's own rectangle (not its shape).</summary>
    static bool Holds(AsDisplayObject mask, double gx, double gy)
    {
        var (x, y) = mask.GlobalToLocal(gx, gy);
        return mask.MemoBounds().Contains(x, y);
    }

    /// <summary>
    /// Whether <paramref name="o"/> draws at the stage point by its parts' own rectangles, independent of the movie's hit test:
    /// a visible, hit-enabled leaf (shape, bitmap, text) whose local bounds hold the point (so a rotated part is tested in its own
    /// space), or a container with such a child or a script drawing there. A clip-depth mask draws nothing itself; the siblings
    /// after it, up to its clip depth, draw only inside it (the SWF clip-depth rule), and a part under a script mask only inside
    /// that mask. Rectangles, not outlines: a part with a hole at its centre would be counted as drawn there and fail.
    /// </summary>
    static bool Draws(AsDisplayObject o, double gx, double gy)
    {
        if (!o.IsVisible || o.HitTestDisabled || o.ClipDepth is > 0) return false;
        if (o.MaskObject is { } m && !Holds(m, gx, gy)) return false;
        var (lx, ly) = o.GlobalToLocal(gx, gy);
        if (o is AsContainer c)
        {
            List<(int Clip, bool Inside)> masks = null;
            foreach (var k in c.Children)
            {
                masks?.RemoveAll(x => k.Depth > x.Clip);
                if (k.ClipDepth is int clip && clip > 0) { (masks ??= new()).Add((clip, Holds(k, gx, gy))); continue; }
                if ((masks == null || masks.TrueForAll(x => x.Inside)) && Draws(k, gx, gy)) return true;
            }
            return o is AsSprite { GraphicsOrNull: { } g } && g.Bounds.Contains(lx, ly);
        }
        return o.MemoBounds().Contains(lx, ly);
    }

    /// <summary>Whether a shown, hit-enabled leaf with an area is anywhere under <paramref name="o"/> (its parents shown).</summary>
    static bool Shown(AsDisplayObject o) =>
        o.IsVisible && !o.HitTestDisabled && o.ClipDepth is not > 0
        && (o is AsContainer c ? c.Children.Any(Shown) || o is AsSprite { GraphicsOrNull.Bounds: { W: > 0, H: > 0 } } : o.MemoBounds() is { W: > 0, H: > 0 });

    [Test]
    [GameData]
    public void AClickInsideEveryDialogWindowDoesNotWalk()
    {
        Init();
        int dialogs = 0, windows = 0, points = 0, masked = 0;
        var failures = new List<string>();
        var bare = new List<string>();
        foreach (var t in DialogDepthLayerTests.Controllers())
        {
            UiController c;
            string movie;
            try { c = DialogDepthLayerTests.Make(t); movie = c.Movie; }
            catch (Exception) { continue; }
            if (string.IsNullOrEmpty(movie) || !c.IsDialogEntity) continue;
            Player p;
            // a movie this data set does not ship has nothing to press
            if (!DataMovies.Held(packs, movie)) continue;
            (_, p) = src.Open(movie, r => r.Budget = 20_000_000);
            dialogs++;
            p.StageW = 1280; p.StageH = 720;
            p.HostLayer = c.LoadLayer;
            if (!p.Start()) { failures.Add($"{t.Name}: {movie} did not start"); continue; }
            for (int i = 0; i < 10; i++) p.Tick();
            if (DialogDepthLayerTests.Windows(p) is not [AsContainer w, ..]) continue;
            windows++;
            // the controller shows the dialog: the window and the clips holding it are visible
            for (AsDisplayObject x = w; x != null; x = x.Parent) x.IsVisible = true;
            int before = points;
            foreach (var part in w.Children) Press(part);
            void Press(AsDisplayObject part)
            {
                var b = part.GetBounds(null);
                if (b.W <= 0 || b.H <= 0) return;
                double px = b.X + b.W / 2, py = b.Y + b.H / 2;
                if (!Draws(part, px, py))
                {
                    // a shown group with a gap at its centre (a bar of slots) is pressed at its children's centres instead
                    if (part is AsContainer pc && Shown(part)) foreach (var k in pc.Children) Press(k);
                    return;
                }
                // the masks above the part (its parents' clip-depth siblings and script masks) apply too: the stage must draw there
                if (!Draws(p.Stage, px, py)) { masked++; return; }
                points++;
                bool over = p.HitTestShapes(px, py);
                var gate = new MouseReleaseGate();
                gate.Press(over);
                bool walked = gate.Release(over, moving: false);
                if (!over || walked)
                    failures.Add($"{t.Name} ({movie}): {part.name} at ({px:0}, {py:0}): sample {(over ? "over" : "not over")}, walked {walked}");
            }
            if (points == before)
            {
                // a window with no part pressed is one its controller fills or shows (rows, slots, notices): every part is
                // hidden or has no area yet; a shown part with an area that draws nowhere at its centre is not left out silently
                bare.Add(t.Name);
                foreach (var part in w.Children)
                    if (part.IsVisible && !part.HitTestDisabled && part.GetBounds(null) is { W: > 0, H: > 0 } && Shown(part))
                        failures.Add($"{t.Name} ({movie}): no part pressed, though {part.name} is shown with an area");
            }
        }
        // a click where no dialog draws walks: the flag is clear at the press and the release
        var field = new MouseReleaseGate();
        field.Press(false);
        Assert.That(field.Release(false), Is.True, "a click on the ground walks");
        TestContext.Out.WriteLine($"dialogs {dialogs}, with a window {windows}, points {points}, part centres masked above the part {masked}, failures {failures.Count}, windows with no part drawn before the controller fills or shows them {bare.Count}: {string.Join(", ", bare)}");
        Assert.That(failures, Is.Empty, string.Join("\n", failures));
        Assert.That(windows, Is.GreaterThanOrEqualTo(85), "dialogs with a window checked");
        Assert.That(points, Is.GreaterThanOrEqualTo(1000), "window parts pressed");
    }
}
