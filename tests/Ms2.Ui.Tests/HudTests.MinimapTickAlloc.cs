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
    /// guides on the map edge and the player standing still. MinimapDialogMax's timer has nothing new to place then, so no
    /// script runs at all; and the same frames with every run of it sent, which place each guide every few frames.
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
            long calls0 = Interp.CompiledCalls;
            for (int i = 0; i < 240; i++) Frame();
            Assert.That(Interp.CompiledCalls, Is.GreaterThan(calls0), "the frames ran the translated code");
            const int n = 3000;
            (double Bytes, long Touches) Measure()
            {
                // alloc-window: a per-frame average over 3000 frames of the running minimap against a budget of hundreds of bytes a frame
                long touches = h.RT.Touches, a0 = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < n; i++) Frame();
                return ((GC.GetAllocatedBytesForCurrentThread() - a0) / (double)n, h.RT.Touches - touches);
            }
            var still = Measure();
            ((Ms2.Avm2.Flash.AsTimer)h.Get(h.Child("m_maxpanel") as AsObject, "m_timer")).Inputs = null;
            var sent = Measure();
            Assert.That(h.RT.Errors, Is.Empty, string.Join("; ", h.RT.Errors));
            TestContext.Progress.WriteLine($"minimap guide tick alloc: {still.Bytes:F1} B/frame, {still.Touches} touches; every run sent {sent.Bytes:F0} B/frame, {sent.Touches} touches");
            Assert.That(still.Touches, Is.Zero, "no script runs and nothing is set while nothing moves");
            Assert.That(still.Bytes, Is.LessThan(MinimapStillBudget), "bytes per still frame");
            Assert.That(sent.Touches, Is.GreaterThan(n), "every run sent runs the script");
            Assert.That(sent.Bytes, Is.LessThan(MinimapTickBudget), "bytes per frame with every run sent");
        }
        finally { foreach (var a in blocks) GeneratedCode.Remove(a.Hash); }
    }

    /// <summary>Bytes per frame the minimap tick may allocate with its timer always sent: 1662 before, 1402 with typed Number locals in the translated
    /// code alone, 1520 with the array-free Math and two-argument native calls alone, 1260 with both (two data sets). What is
    /// left is the objects and values the movie asks for: the Rectangles getRect returns, the bounds walk of width and height,
    /// the component events a visible change sends, and the fractional Numbers native getters return boxed.</summary>
    const double MinimapTickBudget = 1350;

    /// <summary>Bytes per frame while nothing moves: the runs that would repeat the last one are not sent.</summary>
    const double MinimapStillBudget = 100;
}
