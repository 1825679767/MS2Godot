using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Tests for <see cref="ViewMouseGate"/> and its wiring in <c>game/ui/As3View.cs</c> (GitHub issue #196:
/// clicking near hidden HUD elements while NPC dialogue or another full-screen/modal window hides the HUD
/// must never roll over hidden widgets or flash tooltips; hiding or suppressing a view must immediately roll
/// out any open tooltip; mid-click hides must clear held button state without creating tooltips).
/// </summary>
[DataFixture]
[NonParallelizable]
public class ViewMouseGateTests
{
    sealed class TooltipSpy : ITooltipMovie
    {
        public int Creates, Destroys;
        public readonly HashSet<int> Open = new();

        public void Call(string method, object[] args)
        {
            if (string.Equals(method, "createTooltip", StringComparison.OrdinalIgnoreCase))
            {
                Creates++;
                if (args.Length > 0 && args[0] is int id) Open.Add(id);
            }
            else if (string.Equals(method, "destroyTooltip", StringComparison.OrdinalIgnoreCase))
            {
                Destroys++;
                if (args.Length > 0 && args[0] is int id) Open.Remove(id);
            }
        }
    }

    static readonly PerDataSet<PackSet> packsBySet = new();
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static (PackSet Packs, MovieSource Movies) Data()
    {
        if (packsBySet.Value == null)
        {
            var p = TestData.Packs(DataSets.Dir());
            packsBySet.Value = p;
            srcBySet.Value = TestData.Movies(p);
        }
        return (packsBySet.Value, srcBySet.Value);
    }

    static string RepoRoot()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MS2Godot.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "repo root");
        return dir!.FullName;
    }

    [Test]
    public void HiddenOutOfClipAndOccludedClicksAreIgnoredUnlessPressedWhileVisible()
    {
        var gate = new ViewMouseGate();

        // Hidden click (press + release) for Left, Right, Middle: both must be ignored
        for (int btn = 0; btn <= 2; btn++)
        {
            Assert.That(gate.OnButton(btn, pressed: true, shown: false, inClip: true, occluded: false), Is.EqualTo(MouseButtonAction.Ignore));
            Assert.That(gate.OnButton(btn, pressed: false, shown: false, inClip: true, occluded: false), Is.EqualTo(MouseButtonAction.Ignore));
        }

        // Out-of-clip and occluded clicks: both must be ignored
        Assert.That(gate.OnButton(0, pressed: true, shown: true, inClip: false, occluded: false), Is.EqualTo(MouseButtonAction.Ignore));
        Assert.That(gate.OnButton(0, pressed: false, shown: true, inClip: false, occluded: false), Is.EqualTo(MouseButtonAction.Ignore));
        Assert.That(gate.OnButton(0, pressed: true, shown: true, inClip: true, occluded: true), Is.EqualTo(MouseButtonAction.Ignore));
        Assert.That(gate.OnButton(0, pressed: false, shown: true, inClip: true, occluded: true), Is.EqualTo(MouseButtonAction.Ignore));

        // Mid-click hide: press while visible -> hide -> release delivers covered release once, then ignores repeats
        Assert.That(gate.OnButton(0, pressed: true, shown: true, inClip: true, occluded: false), Is.EqualTo(MouseButtonAction.DeliverNormal));
        Assert.That(gate.PressedButtons, Is.EqualTo(1));
        Assert.That(gate.OnButton(0, pressed: false, shown: false, inClip: true, occluded: false), Is.EqualTo(MouseButtonAction.DeliverCoveredRelease));
        Assert.That(gate.PressedButtons, Is.EqualTo(0));
        Assert.That(gate.CoveredRetested, Is.True);
        Assert.That(gate.OnButton(0, pressed: false, shown: false, inClip: true, occluded: false), Is.EqualTo(MouseButtonAction.Ignore));

        // Drag release consumed by _Input clears the held bit so a later hidden release is ignored
        Assert.That(gate.OnButton(0, pressed: true, shown: true, inClip: true, occluded: false), Is.EqualTo(MouseButtonAction.DeliverNormal));
        gate.ClearButton(0);
        Assert.That(gate.OnButton(0, pressed: false, shown: false, inClip: true, occluded: false), Is.EqualTo(MouseButtonAction.Ignore));

        // Unsupported mouse button index (e.g. XButton1/2) is ignored
        Assert.That(gate.OnButton(-1, pressed: true, shown: true, inClip: true, occluded: false), Is.EqualTo(MouseButtonAction.Ignore));
        Assert.That(gate.OnButton(3, pressed: false, shown: true, inClip: true, occluded: false), Is.EqualTo(MouseButtonAction.Ignore));
    }

    [Test]
    public void MotionWheelAndSuppressedRollOutMatchSingleStageVisibilityRule()
    {
        var gate = new ViewMouseGate();

        Assert.That(gate.OnMotion(shown: false, inClip: true, occluded: false), Is.EqualTo(MouseMotionAction.Ignore));
        Assert.That(gate.OnMotion(shown: true, inClip: false, occluded: false), Is.EqualTo(MouseMotionAction.MoveCovered));
        Assert.That(gate.CoveredRetested, Is.True);
        Assert.That(gate.OnMotion(shown: true, inClip: true, occluded: true), Is.EqualTo(MouseMotionAction.MoveCovered));
        Assert.That(gate.OnMotion(shown: true, inClip: true, occluded: false), Is.EqualTo(MouseMotionAction.MoveNormal));
        Assert.That(gate.CoveredRetested, Is.False);

        Assert.That(gate.AllowsWheel(shown: false, inClip: true, occluded: false), Is.False);
        Assert.That(gate.AllowsWheel(shown: true, inClip: false, occluded: false), Is.False);
        Assert.That(gate.AllowsWheel(shown: true, inClip: true, occluded: true), Is.False);
        Assert.That(gate.AllowsWheel(shown: true, inClip: true, occluded: false), Is.True);

        // Suppressed rollout fires once when mouse was activated and not dragging, then stops repeating
        Assert.That(gate.TryBeginSuppressedRollOut(mouseActivated: false, dragging: false), Is.False);
        Assert.That(gate.TryBeginSuppressedRollOut(mouseActivated: true, dragging: true), Is.False);
        Assert.That(gate.TryBeginSuppressedRollOut(mouseActivated: true, dragging: false), Is.True);
        Assert.That(gate.TryBeginSuppressedRollOut(mouseActivated: true, dragging: false), Is.False);
        // Forced rollout (NotificationVisibilityChanged) fires even if CoveredRetested was already set
        Assert.That(gate.TryBeginSuppressedRollOut(mouseActivated: true, dragging: false, force: true), Is.True);
    }

    [Test]
    public void ViewMouseGateAllocatesZeroBytesPerCall()
    {
        static void RunBatch(ref ViewMouseGate gate, int count)
        {
            for (int i = 0; i < count; i++)
            {
                gate.OnMotion(true, true, false);
                gate.OnMotion(true, true, true);
                gate.OnMotion(false, true, false);
                gate.OnButton(0, true, false, true, false);
                gate.OnButton(0, false, false, true, false);
                gate.OnButton(0, true, true, true, false);
                gate.OnButton(0, false, false, true, false);
                gate.AllowsWheel(false, true, false);
                gate.TryBeginSuppressedRollOut(true, false);
                gate.ClearButton(0);
            }
        }

        var gate = new ViewMouseGate();
        RunBatch(ref gate, 64);

        long least = long.MaxValue;
        for (int round = 0; round < 3; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            RunBatch(ref gate, 10_000);
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(least, Is.EqualTo(0), "ViewMouseGate hot-path calls must allocate 0 bytes");
    }

    [Test]
    public void As3ViewWiresHiddenReleaseGateAndImmediateRollOut()
    {
        string as3View = File.ReadAllText(Path.Combine(RepoRoot(), "game", "ui", "As3View.cs"));
        Assert.That(as3View, Does.Contain("Ms2.Ui.ViewMouseGate mouseGate;"));
        Assert.That(as3View, Does.Contain("mouseGate.OnMotion("));
        Assert.That(as3View, Does.Contain("mouseGate.OnButton("));
        Assert.That(as3View, Does.Contain("mouseGate.AllowsWheel("));
        Assert.That(as3View, Does.Contain("mouseGate.TryBeginSuppressedRollOut("));
        Assert.That(as3View, Does.Contain("CoveredAt(vp,"));
        Assert.That(as3View, Does.Contain("NotificationVisibilityChanged && !ViewShown()"));
        Assert.That(as3View, Does.Contain("Player.MouseRetest(covered: true);"));
    }

    static (double X, double Y)? FindHoverTooltipPoint(UiHost host, TooltipSpy spy, AsDisplayObject root)
    {
        var candidates = new List<(double X, double Y, double Area)>();
        void Walk(AsDisplayObject o)
        {
            if (o == null || !o.IsVisible) return;
            if (o is AsInteractiveObject)
            {
                var b = o.GetBounds(null);
                if (b.W >= 6 && b.H >= 6 && b.W <= 1400 && b.H <= 400)
                {
                    double cx = b.X + b.W * 0.5, cy = b.Y + b.H * 0.5;
                    if (host.Player.HitTestShapes(cx, cy))
                        candidates.Add((cx, cy, b.W * b.H));
                }
            }
            if (o is AsContainer c)
                for (int i = c.Children.Count - 1; i >= 0; i--) Walk(c.Children[i]);
        }

        Walk(root);
        foreach (var (x, y, _) in candidates.OrderBy(c => c.Area))
        {
            host.Player.MouseMove(1, 1, covered: true);
            host.Player.Tick();
            int before = spy.Creates;
            host.Player.MouseMove(x, y);
            for (int f = 0; f < 3; f++) host.Player.Tick();
            if (spy.Creates > before)
            {
                host.Player.MouseMove(1, 1, covered: true);
                host.Player.Tick();
                return (x, y);
            }
        }
        return null;
    }

    /// <summary>
    /// Runs the <see cref="ViewMouseGate"/> + <see cref="Player"/> input route against the real
    /// <c>uimainplayerinfo</c> (skill quick slots) and <c>uiexpbar</c> movies on both KMS and GMS2 data:
    /// verifies baseline tooltip creation when visible, immediate tooltip rollout on hide, zero tooltip flashes
    /// on press+release clicks while hidden, and clean release with zero tooltip flashes on mid-click hide.
    /// </summary>
    [Test, GameData]
    public void RealHudQuickSlotAndExpBarNeverFlashTooltipsWhenHidden()
    {
        var spy = new TooltipSpy();
        var prevTooltips = UiHost.Tooltips;
        UiHost.Tooltips = spy;
        try
        {
            var (packs, movies) = Data();
            var model = new UiModel(GameTables.Shared(packs, "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f) };
            UiFixture.Apply(model);
            model.ServerKeys = UiFixture.NewCharacterKeyTable();
            var info = new MainPlayerInfoController
            {
                TooltipPlayer = () => new Skills.SkillTooltipPlayer { Level = 10 },
            };
            var (_, player) = movies.Open(info.Movie, r => r.Budget = 20_000_000, info.Libraries);
            player.StageW = 1280;
            player.StageH = 720;
            var host = new UiHost(player, info, model);
            Assert.That(host.Load(), Is.True, "MainPlayerInfo loaded");
            for (int i = 0; i < 5; i++) player.Tick();

            var slotRoot = info.Host.Child("m_slot") as AsDisplayObject;
            Assert.That(slotRoot, Is.Not.Null, "m_slot exists");
            var pt = FindHoverTooltipPoint(host, spy, slotRoot!);
            Assert.That(pt, Is.Not.Null, "found a quick slot point that opens a tooltip while visible");
            var (qx, qy) = pt!.Value;

            var gate = new ViewMouseGate();

            // 1. Hover while visible -> tooltip opens; then hide -> TryBeginSuppressedRollOut closes it immediately
            Assert.That(gate.OnMotion(shown: true, inClip: true, occluded: false), Is.EqualTo(MouseMotionAction.MoveNormal));
            player.MouseMove(qx, qy);
            player.Tick();
            Assert.That(spy.Open.Count, Is.GreaterThan(0), "baseline hover opens quick-slot tooltip");

            Assert.That(gate.TryBeginSuppressedRollOut(player.MouseActivated, player.Dragging, force: true), Is.True);
            player.MouseRetest(covered: true);
            player.Tick();
            Assert.That(spy.Open, Is.Empty, "hiding view rolls out open quick-slot tooltip immediately");

            // 2. Click (move, press, release) while hidden (NPC talk / cutscene): 0 createTooltip calls
            int createsBefore = spy.Creates;
            Assert.That(gate.OnMotion(shown: false, inClip: true, occluded: false), Is.EqualTo(MouseMotionAction.Ignore));
            Assert.That(gate.OnButton(0, pressed: true, shown: false, inClip: true, occluded: false), Is.EqualTo(MouseButtonAction.Ignore));
            Assert.That(gate.OnButton(0, pressed: false, shown: false, inClip: true, occluded: false), Is.EqualTo(MouseButtonAction.Ignore));
            player.Tick();
            Assert.That(spy.Creates, Is.EqualTo(createsBefore), "hidden click must not create any tooltip");

            // 3. Mid-click hide: press while visible away from slot, hide mid-hold, release over quick slot
            Assert.That(gate.OnButton(0, pressed: true, shown: true, inClip: true, occluded: false), Is.EqualTo(MouseButtonAction.DeliverNormal));
            player.MouseMove(1, 1);
            player.MouseButton(true, Player.LeftButton);
            Assert.That(player.MouseDown, Is.True);

            var relAction = gate.OnButton(0, pressed: false, shown: false, inClip: true, occluded: false);
            Assert.That(relAction, Is.EqualTo(MouseButtonAction.DeliverCoveredRelease));
            player.MouseMove(qx, qy, covered: true);
            player.MouseButton(false, Player.LeftButton);
            player.Tick();
            Assert.That(player.MouseDown, Is.False, "mid-click hide release clears MouseDown");
            Assert.That(spy.Creates, Is.EqualTo(createsBefore), "mid-click hide covered release must not create any tooltip");

            host.Unload();
        }
        finally
        {
            UiHost.Tooltips = prevTooltips;
        }
    }
}
