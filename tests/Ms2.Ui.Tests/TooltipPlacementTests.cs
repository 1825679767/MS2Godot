using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Where the tooltip movie (CommonTooltip) puts a tooltip with the host's placement fix
/// (<see cref="TooltipPlacement"/>, applied by <see cref="TooltipController"/> after the root's createTooltip).</summary>
[NonParallelizable]
[DataFixture]
public class TooltipPlacementTests
{
    [TearDown]
    public void Drop() => UiHost.Tooltips = null;

    static Dictionary<string, object> Rect(double x, double y, double w, double h) => new() { ["x"] = x, ["y"] = y, ["width"] = w, ["height"] = h };

    internal sealed class Movie
    {
        public TooltipController C;
        public Player P;
        public UiHost H;
        public List<string> Errors;

        public static Movie Open(double stageH)
        {
            var packs = TestData.Packs(DataSets.Dir());
            var c = new TooltipController();
            var (rt, p) = TestData.Movies(packs).Open(c.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = stageH;
            var h = new UiHost(p, c, new UiModel(GameTables.Shared(packs, "en")));
            Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 5; i++) p.Tick();
            return new Movie { C = c, P = p, H = h, Errors = rt.Errors };
        }

        /// <summary>The tooltip's stage rect (x, y, getRealW, getRealH).</summary>
        public (double X, double Y, double W, double H) Bounds(int id)
        {
            var t = C.TooltipById(id) as AsObject;
            Assert.That(t, Is.Not.Null, "tooltip " + id);
            return (Rt.ToNumber(H.Get(t, "x")), Rt.ToNumber(H.Get(t, "y")), Rt.ToNumber(H.Invoke(t, "getRealW")), Rt.ToNumber(H.Invoke(t, "getRealH")));
        }

        public void Create(int id, Dictionary<string, object> data, Dictionary<string, object> rect) => C.Call("createTooltip", new object[] { id, data, rect });
    }

    [Test]
    public void ATallTooltipBelowTheTopStripMovesUpToFit()
    {
        // Tooltip.setPositionInStage: y below getClipY (60) is set to 60 and the bottom is not checked then
        Assert.That(TooltipPlacement.Fix(100, 60, 200, 700, Owner(100, 10, 40, 20), 5, 1280, 720), Is.EqualTo((100.0, 20.0)), "h = stageH - 20");
        Assert.That(TooltipPlacement.Fix(100, 60, 200, 760, Owner(100, 10, 40, 20), 5, 1280, 720), Is.EqualTo((100.0, 0.0)), "h = stageH + 40: the top shown");
        Assert.That(TooltipPlacement.Fix(100, 60, 200, 300, Owner(100, 10, 40, 20), 5, 1280, 720), Is.EqualTo((100.0, 60.0)), "fits: unchanged");
        Assert.That(TooltipPlacement.Fix(100, 400, 200, 320, Owner(100, 400, 40, 20), 5, 1280, 720), Is.EqualTo((100.0, 400.0)), "ends at the bottom: unchanged");
    }

    static (double X, double Y, double W, double H) Owner(double x, double y, double w, double h) => (x, y, w, h);

    [Test]
    public void ATooltipAboveItsOwnerThatWouldCoverItGoesBelow()
    {
        // alignBottom puts the tooltip above the owner; near the top it is pushed down to 60, over the owner
        Assert.That(TooltipPlacement.Fix(500, 60, 200, 150, Owner(500, 70, 40, 30), 7, 1280, 720), Is.EqualTo((500.0, 100.0)), "below the owner");
        Assert.That(TooltipPlacement.Fix(500, 60, 200, 150, Owner(500, 70, 40, 30), 9, 1280, 720), Is.EqualTo((500.0, 100.0)), "ALIGN_BOTTOM too");
        Assert.That(TooltipPlacement.Fix(500, 60, 200, 150, Owner(500, 10, 40, 30), 7, 1280, 720), Is.EqualTo((500.0, 60.0)), "already clear of the owner");
        Assert.That(TooltipPlacement.Fix(500, 60, 200, 650, Owner(500, 70, 40, 30), 7, 1280, 720), Is.EqualTo((500.0, 60.0)), "no room below: kept");
        Assert.That(TooltipPlacement.Fix(460, 70, 40, 150, Owner(500, 70, 40, 30), 5, 1280, 720), Is.EqualTo((460.0, 70.0)), "a side align is not moved");
    }

    /// <summary>An item's tooltip (TooltipKindsItem, placed by the base Tooltip.calcInitPosition), aligned top-left.</summary>
    internal static Dictionary<string, object> ItemData()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var m = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var tip = new Items.ItemTooltip(m, 0);
        Assert.That(tip.FillById(11300451, 3), Is.True);
        var d = new Dictionary<string, object>(tip.Data) { ["tooltipAlign"] = 5 };
        return d;
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void TheTooltipMovieKeepsATallItemTooltipOnTheStage(string env)
    {
        // the owner at the top: the movie pushes the tooltip down to 60 and checks no bottom then. A stage 20 taller than
        // the tooltip (it ran 40 off the bottom), then one 40 shorter (the item tooltip splits into columns)
        var data = ItemData();
        var m = Movie.Open(720);
        m.Create(1, data, Rect(600, 10, 40, 20));
        double h = m.Bounds(1).H;
        Assert.That(h, Is.GreaterThan(100), "the item tooltip's height");
        foreach (var stageH in new[] { h + 20, h - 40 })
        {
            var s = Movie.Open(stageH);
            s.Create(1, data, Rect(600, 10, 40, 20));
            var placed = s.Bounds(1);
            for (int i = 0; i < 3; i++) s.P.Tick();
            var b = s.Bounds(1);
            TestContext.WriteLine($"{env} stage {stageH}: tooltip placed at {placed}, after 3 frames {b}");
            Assert.That(b.Y, Is.GreaterThanOrEqualTo(0), $"stage {stageH}: the top on the stage");
            if (b.H > stageH) Assert.That(b.Y, Is.EqualTo(0), $"stage {stageH}: taller than the stage, its top shown");
            else Assert.That(b.Y + b.H, Is.LessThanOrEqualTo(stageH + 0.5), $"stage {stageH}: the bottom on the stage");
        }
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void AnItemTooltipAboveItsOwnerNearTheTopGoesBelowIt(string env)
    {
        // align 7 (alignBottom: above the owner); an owner at y 70 leaves no room above, the movie pushes it down to 60
        var data = ItemData();
        data["tooltipAlign"] = 7;
        var m = Movie.Open(720);
        m.Create(1, data, Rect(600, 70, 40, 30));
        var b = m.Bounds(1);
        TestContext.WriteLine($"{env}: tooltip at {b}");
        Assert.That(b.Y, Is.EqualTo(100), "below the owner (70 + 30)");
        Assert.That(b.X, Is.EqualTo(600), "x as the movie put it");
    }

    /// <summary>The host's fix reads where the movie put a new tooltip and its align on every open (Classic included): the
    /// values the movie holds, with nothing allocated once the tooltip's class was seen.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void PlacingReadsTheTooltipWithoutAllocating(string env)
    {
        var data = ItemData();
        data["tooltipAlign"] = 7;
        var m = Movie.Open(720);
        m.Create(1, data, Rect(600, 300, 40, 30));
        var tip = m.C.TooltipById(1);
        var b = m.Bounds(1);
        var spot = m.C.Spot(tip);
        Assert.That((spot.X, spot.Y), Is.EqualTo((b.X, b.Y)), "x and y as the movie holds them");
        Assert.That(spot.Align, Is.EqualTo(7), "m_tooltipAlign");
        long best = long.MaxValue;
        for (int pass = 0; pass < 3; pass++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++) m.C.Spot(tip);
            best = Math.Min(best, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(best, Is.Zero, "bytes for 100 reads");
    }

    /// <summary>The host's fix asks the movie a new tooltip's width (getRealW, run in the movie on every open) only for a
    /// tooltip above its owner (align 7 to 9), the one case the width decides; its height on every open.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void TheWidthIsAskedOnlyForATooltipAboveItsOwner(string env)
    {
        var m = Movie.Open(720);
        var asked = new List<string>();
        m.H.Invoked = (_, method, _) => { if (method is "getRealW" or "getRealH") asked.Add(method); };
        foreach (var align in new[] { 1, 5, 7, 8, 9 })
        {
            var data = ItemData();
            data["tooltipAlign"] = align;
            asked.Clear();
            m.Create(align, data, Rect(600, 300, 40, 30));
            Assert.That(m.C.Spot(m.C.TooltipById(align)).Align, Is.EqualTo(align));
            Assert.That(asked, Is.EqualTo(TooltipPlacement.AboveOwner(align) ? new[] { "getRealH", "getRealW" } : new[] { "getRealH" }),
                $"align {align}");
            m.C.Call("destroyTooltip", new object[] { align });
        }
        m.H.Invoked = null;
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void FindingATooltipSkipsTheMoviesOtherClips(string env)
    {
        // the root also holds the movie's resource and job icon clips, which have no getTooltipID
        var m = Movie.Open(720);
        m.Create(1, ItemData(), Rect(600, 300, 40, 20));
        Assert.That(m.C.TooltipById(1), Is.Not.Null, "the shown tooltip");
        Assert.That(m.C.TooltipById(9), Is.Null, "no tooltip 9");
        Assert.That(m.Errors, Is.Empty, string.Join("; ", m.Errors));
    }
}
