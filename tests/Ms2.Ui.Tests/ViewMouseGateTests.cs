using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Tests for <see cref="ViewMouseGate"/>, <see cref="Player.MouseButton(bool, int, bool)"/> covered releases,
/// and their wiring in <c>game/ui/As3View.cs</c> (GitHub issue #196: clicking near hidden HUD elements while NPC
/// dialogue or another full-screen/modal window hides the HUD must never roll over hidden widgets or flash tooltips;
/// hiding, focus loss, leaving the tree, modal blocks, or scene suppression must roll out hover and release held
/// buttons with <c>covered = true</c>; unhiding must sync cursor position so no ghost tooltip appears).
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

    static Player MakeSyntheticButtonPlayer(out AsSprite widget, out AsTextField linkField)
    {
        var rt = new Runtime();
        var layout = new JsonObject
        {
            ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new JsonObject(), ["root"] = new JsonObject { ["frames"] = 1 },
        };
        var p = new Player(rt, layout);
        Runtime.Current = rt;
        Assert.That(p.Start(), Is.True);

        widget = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        widget.buttonMode = true;
        var g = (AsGraphics)rt.GetProperty(widget, Name.Public("graphics"));
        g.beginFill(0xFFFFFF, 1.0);
        g.drawRect(0, 0, 100, 40);
        g.endFill();
        widget.x = 50;
        widget.y = 50;
        p.Stage.addChild(widget);

        linkField = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
        linkField.x = 50;
        linkField.y = 120;
        linkField.width = 200;
        linkField.height = 30;
        linkField.htmlText = "<a href=\"event:itemLink\">ClickMe</a>";
        p.Stage.addChild(linkField);
        return p;
    }

    static AsPlainFunction CountListener(Runtime rt, Action<object> onCall) =>
        new(rt, new NativeMethod("count", (_, a) => { onCall(a.Length > 0 ? a[0] : null); return Rt.Undef; }));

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
        // Forced rollout (NotificationVisibilityChanged / FocusOut) fires even if CoveredRetested was already set
        Assert.That(gate.TryBeginSuppressedRollOut(mouseActivated: true, dragging: false, force: true), Is.True);
    }

    /// <summary>
    /// HIGH-1: A covered release (Option A: Player.MouseButton(..., covered: true)) at the exact coordinates of a
    /// previously pressed widget sends mouseUp only to Stage and never fires mouseUp, click, rightClick, or LinkClick
    /// on the hidden/occluded widget (DisplayObjContainer::GetTopMostMouseEntity, sfr_gfx_06d.cpp:298-308).
    /// </summary>
    [Test]
    public void CoveredReleaseHitsOnlyStageAndNeverFiresWidgetMouseUpRightClickOrLinkClick()
    {
        var p = MakeSyntheticButtonPlayer(out var widget, out var linkField);
        int widgetUp = 0, widgetClick = 0, widgetRightUp = 0, widgetRightClick = 0, stageUp = 0, stageRightUp = 0, linkClicks = 0;

        widget.addEventListener("mouseUp", CountListener(p.RT, _ => widgetUp++));
        widget.addEventListener("click", CountListener(p.RT, _ => widgetClick++));
        widget.addEventListener("rightMouseUp", CountListener(p.RT, _ => widgetRightUp++));
        widget.addEventListener("rightClick", CountListener(p.RT, _ => widgetRightClick++));
        p.Stage.addEventListener("mouseUp", CountListener(p.RT, e => { if (e is AsMouseEvent me && ReferenceEquals(me.target, p.Stage)) stageUp++; }));
        p.Stage.addEventListener("rightMouseUp", CountListener(p.RT, e => { if (e is AsMouseEvent me && ReferenceEquals(me.target, p.Stage)) stageRightUp++; }));
        linkField.addEventListener("link", CountListener(p.RT, _ => linkClicks++));

        // 1. Right-button press on visible widget, then covered release at the exact same coordinates
        p.MouseMove(80, 70);
        p.MouseButton(true, Player.RightButton);
        p.MouseMove(80, 70, covered: true);
        p.MouseButton(false, Player.RightButton, covered: true);

        Assert.That(widgetUp, Is.EqualTo(0), "hidden/covered right release must not fire mouseUp on widget");
        Assert.That(widgetClick, Is.EqualTo(0), "hidden/covered right release must not fire click on widget");
        Assert.That(widgetRightUp, Is.EqualTo(0), "hidden/covered right release must not fire rightMouseUp on widget");
        Assert.That(widgetRightClick, Is.EqualTo(0), "hidden/covered right release must not fire rightClick on widget");
        Assert.That(stageRightUp, Is.EqualTo(1), "Stage must still receive rightMouseUp on covered release");

        // 2. Left-button press on clickable text link, then covered release at the exact same coordinates
        p.MouseMove(70, 130);
        p.MouseButton(true, Player.LeftButton);
        Assert.That(p.MouseDown, Is.True);
        p.MouseMove(70, 130, covered: true);
        p.MouseButton(false, Player.LeftButton, covered: true);

        Assert.That(p.MouseDown, Is.False, "covered left release must clear MouseDown");
        Assert.That(linkClicks, Is.EqualTo(0), "hidden/covered left release must not trigger TextEvent.LINK");
        Assert.That(stageUp, Is.EqualTo(1), "Stage must receive mouseUp on covered left release");
    }

    /// <summary>
    /// HIGH-3: Dedicated tests for each reset path (hide, window focus loss, LeaveTree, FieldMoveCover teleport,
    /// PhotoMode, and modal Blocked) verifying held button bits and covered rollout state reset cleanly.
    /// </summary>
    [Test]
    public void ResetPath_HideRollsOutAndIgnoresSubsequentUnpressedRelease()
    {
        var p = MakeSyntheticButtonPlayer(out var widget, out _);
        int rollOvers = 0, rollOuts = 0;
        widget.addEventListener("rollOver", CountListener(p.RT, _ => rollOvers++));
        widget.addEventListener("rollOut", CountListener(p.RT, _ => rollOuts++));

        var gate = new ViewMouseGate();
        Assert.That(gate.OnMotion(shown: true, inClip: true, occluded: false), Is.EqualTo(MouseMotionAction.MoveNormal));
        p.MouseMove(80, 70);
        Assert.That(rollOvers, Is.EqualTo(1));

        // Hide rolls out hover immediately
        Assert.That(gate.TryBeginSuppressedRollOut(p.MouseActivated, p.Dragging, force: true), Is.True);
        p.MouseRetest(covered: true);
        Assert.That(rollOuts, Is.EqualTo(1));

        // Unpressed release while hidden is ignored
        Assert.That(gate.OnButton(Player.LeftButton, false, shown: false, inClip: true, occluded: false), Is.EqualTo(MouseButtonAction.Ignore));
        Assert.That(rollOvers, Is.EqualTo(1));
    }

    [Test]
    public void ResetPath_FocusLossClearsHeldButtonsAndRollsOutHover()
    {
        var p = MakeSyntheticButtonPlayer(out var widget, out _);
        int rollOuts = 0, widgetClicks = 0;
        widget.addEventListener("rollOut", CountListener(p.RT, _ => rollOuts++));
        widget.addEventListener("click", CountListener(p.RT, _ => widgetClicks++));

        var gate = new ViewMouseGate();
        gate.OnMotion(shown: true, inClip: true, occluded: false);
        p.MouseMove(80, 70);
        gate.OnButton(Player.LeftButton, true, shown: true, inClip: true, occluded: false);
        p.MouseButton(true, Player.LeftButton);
        Assert.That(gate.PressedButtons, Is.EqualTo(1));
        Assert.That(p.MouseDown, Is.True);

        // Window focus loss: roll out hover + ClearHeldButtons + covered release
        Assert.That(gate.TryBeginSuppressedRollOut(p.MouseActivated, p.Dragging, force: true), Is.True);
        p.MouseRetest(covered: true);
        byte held = gate.ClearHeldButtons(markCovered: true);
        Assert.That(held, Is.EqualTo(1));
        Assert.That(gate.PressedButtons, Is.EqualTo(0));
        p.MouseButton(false, Player.LeftButton, covered: true);

        Assert.That(rollOuts, Is.EqualTo(1));
        Assert.That(p.MouseDown, Is.False);
        Assert.That(widgetClicks, Is.EqualTo(0));
        // Later release while still hidden is ignored (no duplicate covered release)
        Assert.That(gate.OnButton(Player.LeftButton, false, shown: false, inClip: true, occluded: false), Is.EqualTo(MouseButtonAction.Ignore));
    }

    [Test]
    public void ResetPath_LeaveTreeReleasesHeldButtonsAndResetsGate()
    {
        var p = MakeSyntheticButtonPlayer(out _, out _);
        var gate = new ViewMouseGate();
        gate.OnButton(Player.LeftButton, true, shown: true, inClip: true, occluded: false);
        gate.OnButton(Player.RightButton, true, shown: true, inClip: true, occluded: false);
        p.MouseMove(80, 70);
        p.MouseButton(true, Player.LeftButton);
        p.MouseButton(true, Player.RightButton);

        byte held = gate.ClearHeldButtons(markCovered: true);
        Assert.That(held, Is.EqualTo((1 << Player.LeftButton) | (1 << Player.RightButton)));
        for (int b = 0; b <= 2; b++)
            if ((held & (1 << b)) != 0) p.MouseButton(false, b, covered: true);
        gate.Reset();

        Assert.That(gate.PressedButtons, Is.EqualTo(0));
        Assert.That(gate.CoveredRetested, Is.False, "LeaveTree Reset clears coveredRetested for re-entry/reparenting");
        Assert.That(p.MouseDown, Is.False);
    }

    [Test]
    public void ResetPath_FieldMoveCoverTeleportClearsHeldPressWithoutTooltip()
    {
        var p = MakeSyntheticButtonPlayer(out var widget, out _);
        int widgetClicks = 0;
        widget.addEventListener("click", CountListener(p.RT, _ => widgetClicks++));

        var gate = new ViewMouseGate();
        gate.OnButton(Player.LeftButton, true, shown: true, inClip: true, occluded: false);
        p.MouseMove(80, 70);
        p.MouseButton(true, Player.LeftButton);

        // FieldMoveCover.Raise -> fastSuppressed clears held press with covered release
        FieldMoveCover.Raise();
        try
        {
            Assert.That(FieldMoveCover.Up, Is.True);
            byte held = gate.ClearHeldButtons(markCovered: true);
            Assert.That(held, Is.EqualTo(1));
            p.MouseButton(false, Player.LeftButton, covered: true);
            Assert.That(p.MouseDown, Is.False);
            Assert.That(widgetClicks, Is.EqualTo(0));
        }
        finally
        {
            FieldMoveCover.Lower();
        }
    }

    [Test]
    public void ResetPath_PhotoModeSuppressionClearsHeldPressAndHover()
    {
        var p = MakeSyntheticButtonPlayer(out var widget, out _);
        int rollOuts = 0;
        widget.addEventListener("rollOut", CountListener(p.RT, _ => rollOuts++));

        var gate = new ViewMouseGate();
        gate.OnMotion(shown: true, inClip: true, occluded: false);
        p.MouseMove(80, 70);
        gate.OnButton(Player.LeftButton, true, shown: true, inClip: true, occluded: false);
        p.MouseButton(true, Player.LeftButton);

        var prevPhoto = InputBlock.PhotoMode;
        InputBlock.PhotoMode = static () => true;
        try
        {
            Assert.That(InputBlock.PhotoModeActive, Is.True);
            Assert.That(gate.TryBeginSuppressedRollOut(p.MouseActivated, p.Dragging), Is.True);
            p.MouseRetest(covered: true);
            byte held = gate.ClearHeldButtons(markCovered: true);
            Assert.That(held, Is.EqualTo(1));
            p.MouseButton(false, Player.LeftButton, covered: true);
            Assert.That(rollOuts, Is.EqualTo(1));
            Assert.That(p.MouseDown, Is.False);
        }
        finally
        {
            InputBlock.PhotoMode = prevPhoto;
        }
    }

    [Test]
    public void ResetPath_ModalBlockedDeliversCoveredReleaseForHeldButton()
    {
        var p = MakeSyntheticButtonPlayer(out var widget, out _);
        int widgetClicks = 0;
        widget.addEventListener("click", CountListener(p.RT, _ => widgetClicks++));

        var gate = new ViewMouseGate();
        gate.OnButton(Player.LeftButton, true, shown: true, inClip: true, occluded: false);
        p.MouseMove(80, 70);
        p.MouseButton(true, Player.LeftButton);

        // Modal dialog sets Blocked() == true before mouse release arrives in _UnhandledInput
        var action = gate.OnButton(Player.LeftButton, false, shown: false, inClip: false, occluded: true);
        Assert.That(action, Is.EqualTo(MouseButtonAction.DeliverCoveredRelease));
        p.MouseMove(80, 70, covered: true);
        p.MouseButton(false, Player.LeftButton, covered: true);
        Assert.That(p.MouseDown, Is.False);
        Assert.That(widgetClicks, Is.EqualTo(0));
    }

    [Test]
    public void ResetPath_FocusLossDuringDrag_ReleasesDragBeforeRollingOutResidualHover()
    {
        var p = MakeSyntheticButtonPlayer(out var widget, out _);
        int rollOvers = 0, rollOuts = 0, stageUps = 0;
        widget.addEventListener("rollOver", CountListener(p.RT, _ => rollOvers++));
        widget.addEventListener("rollOut", CountListener(p.RT, _ => rollOuts++));
        p.Stage.addEventListener("mouseUp", CountListener(p.RT, _ =>
        {
            stageUps++;
            p.StopDrag(widget);
        }));

        var gate = new ViewMouseGate();
        p.MouseMove(80, 70);
        Assert.That(rollOvers, Is.EqualTo(1));

        gate.OnButton(Player.LeftButton, true, shown: true, inClip: true, occluded: false);
        p.MouseButton(true, Player.LeftButton);
        p.StartDrag(widget, false, null);
        Assert.That(p.Dragging, Is.True);

        // FocusOut releases held buttons first (covered mouseUp on Stage ends the drag) and then runs
        // TryBeginSuppressedRollOut(..., force: true) so residual hover rolls out immediately.
        byte held = gate.ClearHeldButtons(markCovered: true);
        for (int b = 0; b <= 2; b++)
            if ((held & (1 << b)) != 0)
                p.MouseButton(false, b, covered: true);

        Assert.That(stageUps, Is.EqualTo(1));
        Assert.That(p.Dragging, Is.False, "covered release on FocusOut must end the active drag");
        Assert.That(p.MouseDown, Is.False);
        Assert.That(gate.TryBeginSuppressedRollOut(p.MouseActivated, p.Dragging, force: true), Is.True,
            "forced suppressed rollout must run after the drag ends so residual hover clears");
        p.MouseRetest(covered: true);
        Assert.That(rollOuts, Is.EqualTo(1), "residual hover must roll out after FocusOut ends the drag");
    }

    /// <summary>
    /// HIGH-2: Syncing Player.MouseX/MouseY before un-covering MouseRetest(false) prevents a ghost rollOver at stale
    /// pre-hide coordinates when the cursor moved away while hidden.
    /// </summary>
    [Test]
    public void UnhideAfterCursorMovedAwaySyncsMousePositionAndPreventsGhostHover()
    {
        var p = MakeSyntheticButtonPlayer(out var widget, out _);
        int rollOvers = 0, rollOuts = 0;
        widget.addEventListener("rollOver", CountListener(p.RT, _ => rollOvers++));
        widget.addEventListener("rollOut", CountListener(p.RT, _ => rollOuts++));

        p.MouseMove(80, 70);
        Assert.That(rollOvers, Is.EqualTo(1));

        // Hide rolls out hover; MouseX/Y remain at (80, 70)
        p.MouseRetest(covered: true);
        Assert.That(rollOuts, Is.EqualTo(1));

        // Cursor moved to empty space (500, 400) while hidden; SampleMouseOver syncs MouseX/Y before un-covering
        p.MouseX = 500;
        p.MouseY = 400;
        p.MouseRetest(covered: false);
        Assert.That(rollOvers, Is.EqualTo(1), "syncing MouseX/Y before un-covering must prevent ghost rollOver at stale coordinates");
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
                gate.ClearHeldButtons(markCovered: true);
                gate.Reset();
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
    public void As3ViewWiresHiddenReleaseGateResetPathsStaleSyncAndCachedLayerOcclusion()
    {
        string as3View = File.ReadAllText(Path.Combine(RepoRoot(), "game", "ui", "As3View.cs"));
        Assert.That(as3View, Does.Contain("Ms2.Ui.ViewMouseGate mouseGate;"));
        Assert.That(as3View, Does.Contain("mouseGate.OnMotion("));
        Assert.That(as3View, Does.Contain("mouseGate.OnButton("));
        Assert.That(as3View, Does.Contain("mouseGate.AllowsWheel("));
        Assert.That(as3View, Does.Contain("mouseGate.TryBeginSuppressedRollOut("));
        Assert.That(as3View, Does.Contain("Player.MouseButton(false, btnIdx, covered: true);"));
        Assert.That(as3View, Does.Contain("if (!covered && wasCovered) { Player.MouseX = p.X; Player.MouseY = p.Y; }"));
        Assert.That(as3View, Does.Contain("ReleaseHeldButtonsCovered();"));
        Assert.That(as3View, Does.Contain("ReleaseIfHeldCovered("));
        Assert.That(as3View, Does.Contain("windowUnfocused = true;"));
        Assert.That(as3View, Does.Contain("mouseGate.Reset();"));
        Assert.That(as3View, Does.Contain("CanvasLayer canvasLayer;"));
        Assert.That(as3View, Does.Contain("CachedCanvasLayer("));
        Assert.That(as3View, Does.Contain("CoveredAt(vp, mm.Position, higherLayerOnly: true)"));
        Assert.That(as3View, Does.Contain("CoveredAt(vp, mb.Position, higherLayerOnly: true)"));
        Assert.That(as3View, Does.Contain("NotificationVisibilityChanged && !retired && !ViewShown()) HiddenNow();"));
        Assert.That(as3View, Does.Contain("mouseGate.TryBeginSuppressedRollOut(Player.MouseActivated, Player.Dragging, force: true)"));
        Assert.That(as3View, Does.Contain("Player.MouseRetest(covered: true);"));

        // FocusOut must call ReleaseHeldButtonsCovered() before TryBeginSuppressedRollOut so a drag ended by
        // focus loss also rolls out any residual hover immediately.
        int focusUnfocused = as3View.IndexOf("windowUnfocused = true;", StringComparison.Ordinal);
        int focusEnd = as3View.IndexOf("ime.WindowFocusChanged();", focusUnfocused, StringComparison.Ordinal);
        Assert.That(focusUnfocused, Is.GreaterThan(0));
        Assert.That(focusEnd, Is.GreaterThan(focusUnfocused));
        string focusOutBlock = as3View.Substring(focusUnfocused, focusEnd - focusUnfocused);
        int releasePos = focusOutBlock.IndexOf("ReleaseHeldButtonsCovered();", StringComparison.Ordinal);
        int rolloutPos = focusOutBlock.IndexOf("mouseGate.TryBeginSuppressedRollOut(", StringComparison.Ordinal);
        Assert.That(releasePos, Is.GreaterThan(-1));
        Assert.That(rolloutPos, Is.GreaterThan(releasePos),
            "FocusOut must call ReleaseHeldButtonsCovered() before TryBeginSuppressedRollOut");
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

    static void VerifyRealHudMovieHiddenRoute(UiHost host, TooltipSpy spy, AsDisplayObject searchRoot, string label)
    {
        var pt = FindHoverTooltipPoint(host, spy, searchRoot);
        Assert.That(pt, Is.Not.Null, $"found a {label} point that opens a tooltip while visible");
        var (qx, qy) = pt!.Value;
        var player = host.Player;
        var gate = new ViewMouseGate();

        // 1. Hover while visible -> tooltip opens; hide -> TryBeginSuppressedRollOut closes it immediately
        Assert.That(gate.OnMotion(shown: true, inClip: true, occluded: false), Is.EqualTo(MouseMotionAction.MoveNormal));
        player.MouseMove(qx, qy);
        player.Tick();
        Assert.That(spy.Open.Count, Is.GreaterThan(0), $"{label}: baseline hover opens tooltip");

        Assert.That(gate.TryBeginSuppressedRollOut(player.MouseActivated, player.Dragging, force: true), Is.True);
        player.MouseRetest(covered: true);
        player.Tick();
        Assert.That(spy.Open, Is.Empty, $"{label}: hiding view rolls out open tooltip immediately");

        // 2. Click (move, press, release) while hidden: 0 createTooltip calls
        int createsBefore = spy.Creates;
        Assert.That(gate.OnMotion(shown: false, inClip: true, occluded: false), Is.EqualTo(MouseMotionAction.Ignore));
        Assert.That(gate.OnButton(0, pressed: true, shown: false, inClip: true, occluded: false), Is.EqualTo(MouseButtonAction.Ignore));
        Assert.That(gate.OnButton(0, pressed: false, shown: false, inClip: true, occluded: false), Is.EqualTo(MouseButtonAction.Ignore));
        player.Tick();
        Assert.That(spy.Creates, Is.EqualTo(createsBefore), $"{label}: hidden click must not create any tooltip");

        // 3. Mid-click hide: press while visible, hide mid-hold, release over widget with covered=true
        Assert.That(gate.OnButton(0, pressed: true, shown: true, inClip: true, occluded: false), Is.EqualTo(MouseButtonAction.DeliverNormal));
        player.MouseMove(1, 1);
        player.MouseButton(true, Player.LeftButton);
        Assert.That(player.MouseDown, Is.True);

        var relAction = gate.OnButton(0, pressed: false, shown: false, inClip: true, occluded: false);
        Assert.That(relAction, Is.EqualTo(MouseButtonAction.DeliverCoveredRelease));
        player.MouseMove(qx, qy, covered: true);
        player.MouseButton(false, Player.LeftButton, covered: true);
        player.Tick();
        Assert.That(player.MouseDown, Is.False, $"{label}: mid-click hide release clears MouseDown");
        Assert.That(spy.Creates, Is.EqualTo(createsBefore), $"{label}: mid-click hide covered release must not create any tooltip");

        // 4. Stale MouseX/Y unhide: sync to away point (1, 1) before MouseRetest(false) -> 0 ghost tooltips
        player.MouseX = 1;
        player.MouseY = 1;
        player.MouseRetest(covered: false);
        player.Tick();
        Assert.That(spy.Creates, Is.EqualTo(createsBefore), $"{label}: unhide after cursor moved away must not create ghost tooltip");
    }

    /// <summary>
    /// Runs the <see cref="ViewMouseGate"/> + <see cref="Player"/> input route against the real
    /// <c>uimainplayerinfo</c> (skill quick slots) and <c>uiexpbar</c> (exp bar) movies on both KMS and GMS2 data:
    /// verifies baseline tooltip creation when visible, immediate tooltip rollout on hide, zero tooltip flashes on
    /// press+release clicks while hidden, clean covered release on mid-click hide, and no ghost tooltip on unhide.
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

            // 1. uimainplayerinfo (skill quick slots)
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
            VerifyRealHudMovieHiddenRoute(host, spy, slotRoot!, "quick_slot");
            host.Unload();

            // 2. uiexpbar (exp bar)
            var exp = new ExpBarController { ShowPoint = true };
            var (_, expPlayer) = movies.Open(exp.Movie, r => r.Budget = 20_000_000, exp.Libraries);
            expPlayer.StageW = 1280;
            expPlayer.StageH = 720;
            var expHost = new UiHost(expPlayer, exp, model);
            Assert.That(expHost.Load(), Is.True, "ExpBar loaded");
            exp.Layout(1280, 720);
            for (int i = 0; i < 5; i++) expPlayer.Tick();
            VerifyRealHudMovieHiddenRoute(expHost, spy, (AsDisplayObject)expHost.Entity, "exp_bar");
            expHost.Unload();
        }
        finally
        {
            UiHost.Tooltips = prevTooltips;
        }
    }
}
