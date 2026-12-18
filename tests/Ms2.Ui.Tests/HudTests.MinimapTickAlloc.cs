using Ms2.Avm2;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Ui.Hud;
using Ms2.UiGen;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class HudTests
{
    /// <summary>
    /// The bytes one steady frame of the field minimap allocates, run by its translated code as the game runs it: five portal
    /// guides on the map edge (MinimapDialogMax.onUpdateGuide places each one every few frames), the player standing still.
    /// </summary>
    [Test]
    [GameData]
    public void TheMinimapGuideTickAllocatesUnderItsBudget()
    {
        var c = new MinimapController { ImageName = "map/minimap/02000001.dds", LocalPlayer = () => (new Vec3(3, 7, 0), 33f, false), Viewport = NpcView };
        Model();
        int k = 0;
        foreach (var (x, y) in new[] { (400f, 300f), (-700f, 250f), (120f, -900f), (-300f, -400f), (850f, 820f) })
        {
            float px = x, py = y;
            c.Marks.Add(new() { Entity = new MinimapIcons.Entity("portal", "", "portal", "Field " + k, true, false), Position = () => new Vec3(px, py, 0),
                                HasPortal = true, PortalId = ++k, ShowGuide = true });
        }
        // the code blocks the movie runs (its own and its libraries'), translated as the game's setup step does
        var (rt0, _) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        var blocks = rt0.Abcs.Select(a => a.Abc).Where(a => GeneratedCode.Find(a.Hash) == null).ToList();
        var build = UiGenerator.LoadInMemory(blocks);
        try
        {
            Assert.That(build.Ok, Is.True, string.Join("; ", build.Errors));
            var h = Load(c, Model());
            Assert.That(c.OnCallback("onFieldLoadComplete", new object[] { c.FieldClip }), Is.True);
            ulong now = 1000;
            void Frame() { now += 16; c.Process(now); h.Player.Tick(); }
            for (int i = 0; i < 240; i++) Frame();
            long calls0 = Interp.CompiledCalls;
            const int n = 3000;
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < n; i++) Frame();
            double perFrame = (GC.GetAllocatedBytesForCurrentThread() - a0) / (double)n;
            Assert.That(Interp.CompiledCalls - calls0, Is.GreaterThan(n), "the frames ran the translated code");
            Assert.That(h.RT.Errors, Is.Empty, string.Join("; ", h.RT.Errors));
            TestContext.Progress.WriteLine($"minimap guide tick alloc: {perFrame:F0} B/frame");
            Assert.That(perFrame, Is.LessThan(MinimapTickBudget), "bytes per frame");
        }
        finally { foreach (var a in blocks) GeneratedCode.Remove(a.Hash); }
    }

    /// <summary>Bytes per frame the minimap tick may allocate: 1662 before, 1402 with typed Number locals in the translated
    /// code alone, 1520 with the array-free Math and two-argument native calls alone, 1260 with both (two data sets). What is
    /// left is the objects and values the movie asks for: the Rectangles getRect returns, the bounds walk of width and height,
    /// the component events a visible change sends, and the fractional Numbers native getters return boxed.</summary>
    const double MinimapTickBudget = 1350;
}
