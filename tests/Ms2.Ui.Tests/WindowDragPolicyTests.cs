using System;
using System.Collections.Generic;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Window drag clamping, legacy saved-position clamping, and optional magnetic edge snapping (UIDialog / Window.onStartDrag).</summary>
[DataFixture]
public class WindowDragPolicyTests
{
    sealed class MemoryFolder : ICharacterFolder
    {
        public readonly Dictionary<string, string> Files = new();
        public string Read(string file) => Files.TryGetValue(file, out var t) ? t : null;
        public void Write(string file, string text) => Files[file] = text;
    }

    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static UiHost OpenInventory(MemoryFolder folder, double stageW = 1920, double stageH = 1080, Action<UiModel> configure = null)
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
        }
        var c = new InventoryController();
        var (rt, p) = src.Open(c.Movie, r => { r.Budget = 20_000_000; r.FixedWallClock = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc); });
        p.StageW = stageW;
        p.StageH = stageH;
        var model = new UiModel(tables);
        configure?.Invoke(model);
        var h = new UiHost(p, c, model) { Folder = folder, ClientStageW = stageW, ClientStageH = stageH };
        Assert.That(h.Load(), Is.True, string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        return h;
    }

    static (double X, double Y) Pos(UiHost h) => (Rt.ToNumber(h.Get(h.Entity, "x")), Rt.ToNumber(h.Get(h.Entity, "y")));

    static void DragBarTo(UiHost h, double targetDeltaX, double targetDeltaY)
    {
        var bar = h.Child("m_dragBar") as AsDisplayObject;
        Assert.That(bar, Is.Not.Null, "m_dragBar missing");
        var b = bar.GetBounds(null);
        double sx = b.X + b.W * 0.5;
        double sy = b.Y + b.H * 0.5;
        h.Player.MouseMove(sx, sy);
        h.Player.MouseButton(true);
        h.Player.MouseMove(sx + targetDeltaX, sy + targetDeltaY);
        h.Player.Tick();
        h.Player.MouseButton(false);
    }

    [TestCase(1280, 720, 582, 600, 48)]
    [TestCase(1920, 1080, 582, 600, 48)]
    [TestCase(2560, 1080, 582, 600, 48)]
    public void ClampBoundsKeepsTitleBarAndCloseButtonInsideStage(double sw, double sh, float w, float h, float titleH)
    {
        var (minX, minY, maxX, maxY) = WindowDragPolicy.ClampBounds(sw, sh, w, h, titleH);
        Assert.That(minX, Is.EqualTo(0f));
        Assert.That(minY, Is.EqualTo(0f));
        Assert.That(maxX, Is.EqualTo((float)sw - w));
        Assert.That(maxY, Is.EqualTo((float)sh - titleH));

        var left = WindowDragPolicy.ClampPosition(-120f, 100f, sw, sh, w, h, titleH);
        Assert.That(left, Is.EqualTo((0f, 100f)));

        var right = WindowDragPolicy.ClampPosition((float)sw - 100f, 100f, sw, sh, w, h, titleH);
        Assert.That(right.X + w, Is.LessThanOrEqualTo((float)sw));

        var bottom = WindowDragPolicy.ClampPosition(100f, (float)sh - 10f, sw, sh, w, h, titleH);
        Assert.That(bottom.Y + titleH, Is.LessThanOrEqualTo((float)sh));
    }

    [Test]
    public void ClampBoundsHandlesWindowWiderThanStage()
    {
        var (minX, minY, maxX, maxY) = WindowDragPolicy.ClampBounds(400, 300, 582, 600, 48);
        Assert.That(minX, Is.EqualTo(-182f), "allows sliding left just far enough to reach right-edge close button");
        Assert.That(maxX, Is.EqualTo(200f), "keeps at least half-stage / 200px of title bar on screen");
        Assert.That((minY, maxY), Is.EqualTo((0f, 252f)));
    }

    [Test]
    public void SnapAndClampSnapsToStageBottomHudAndSiblingsWithinThreshold()
    {
        var siblings = new List<DialogRect> { new(300f, 120f, 400f, 500f) };

        // Stage left & top within 12 px
        Assert.That(WindowDragPolicy.SnapAndClamp(9f, 11f, 300f, 400f, 48f, 1920, 1080, 78f, siblings),
            Is.EqualTo((0f, 0f)));
        // Outside 12 px does not snap
        Assert.That(WindowDragPolicy.SnapAndClamp(20f, 25f, 300f, 400f, 48f, 1920, 1080, 78f, siblings),
            Is.EqualTo((20f, 25f)));
        // Stage right edge (1920 - 300 = 1620)
        Assert.That(WindowDragPolicy.SnapAndClamp(1612f, 200f, 300f, 400f, 48f, 1920, 1080, 78f, siblings),
            Is.EqualTo((1620f, 200f)));
        // Bottom HUD margin (1080 - 78 - 400 = 602)
        Assert.That(WindowDragPolicy.SnapAndClamp(800f, 594f, 300f, 400f, 48f, 1920, 1080, 78f, siblings),
            Is.EqualTo((800f, 602f)));
        // Sibling right edge docking (300 + 400 = 700) & top alignment (120)
        Assert.That(WindowDragPolicy.SnapAndClamp(709f, 126f, 300f, 400f, 48f, 1920, 1080, 78f, siblings),
            Is.EqualTo((700f, 120f)));
        // Clamping wins even if sibling is past stage edge
        var offSibling = new List<DialogRect> { new(1700f, 1050f, 400f, 400f) };
        var clamped = WindowDragPolicy.SnapAndClamp(1700f, 1050f, 300f, 400f, 48f, 1920, 1080, 0f, offSibling);
        Assert.That(clamped.X + 300f, Is.LessThanOrEqualTo(1920f));
        Assert.That(clamped.Y + 48f, Is.LessThanOrEqualTo(1080f));
    }

    [Test]
    public void SnapAndClampAllocatesZeroBytes()
    {
        var siblings = new List<DialogRect> { new(300f, 120f, 400f, 500f), new(800f, 120f, 350f, 450f) };
        for (int i = 0; i < 64; i++)
            WindowDragPolicy.SnapAndClamp(705f, 125f, 300f, 400f, 48f, 1920, 1080, 78f, siblings);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++)
            WindowDragPolicy.SnapAndClamp(705f, 125f, 300f, 400f, 48f, 1920, 1080, 78f, siblings);
        long alloc = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(alloc, Is.EqualTo(0));
    }

    static float PanelWidth(UiHost h) =>
        h.Get(h.Entity, "m_panel") is AsObject p ? (float)Math.Ceiling(Rt.ToNumber(h.Get(p, "width"))) : (float)Math.Ceiling(Rt.ToNumber(h.Get(h.Entity, "width")));

    static float TitleBarH(UiHost h)
    {
        float b = 0f;
        if (h.Child("m_dragBar") is AsObject bar) b = MathF.Max(b, (float)(Rt.ToNumber(h.Get(bar, "y")) + Rt.ToNumber(h.Get(bar, "height"))));
        if (h.Child("m_close") is AsObject cl) b = MathF.Max(b, (float)(Rt.ToNumber(h.Get(cl, "y")) + Rt.ToNumber(h.Get(cl, "height"))));
        return b > 0f ? Math.Clamp(b, 40f, 96f) : WindowDragPolicy.DefaultTitleBarHeight;
    }

    [Test]
    [GameData]
    public void DraggingInventoryStaysWithinLeftRightAndBottomBounds()
    {
        var folder = new MemoryFolder();
        var h = OpenInventory(folder, 1920, 1080);
        float w = PanelWidth(h);
        float titleH = TitleBarH(h);
        Assert.That(w, Is.GreaterThan(200f));

        // Drag far past the left edge: must clamp at x = 0, never negative
        DragBarTo(h, -1500, 0);
        Assert.That(Pos(h).X, Is.EqualTo(0.0).Within(0.5), "left edge must clamp at 0");

        // Drag far past the right edge: right edge (and close button) must stay inside stageW
        DragBarTo(h, 2500, 0);
        var rightPos = Pos(h);
        Assert.That(rightPos.X + w, Is.LessThanOrEqualTo(1920.5), "close button and right edge must stay on-screen");
        Assert.That(rightPos.X, Is.EqualTo(1920.0 - w).Within(0.5));

        // Drag far past the bottom edge: title bar must stay on-screen
        DragBarTo(h, 0, 2000);
        var botPos = Pos(h);
        Assert.That(botPos.Y + titleH, Is.LessThanOrEqualTo(1080.5), "title bar must stay above bottom edge");
    }

    [Test]
    [GameData]
    public void LegacySavedPositionsClampOnceInsteadOfResettingToCenter()
    {
        var folder = new MemoryFolder();
        var baseline = OpenInventory(folder, 1920, 1080);
        var centered = Pos(baseline);
        float w = PanelWidth(baseline);
        float titleH = TitleBarH(baseline);

        // Older file saved slightly past left edge (x < 0, negative rateX): must clamp to x = 0 and preserve y, NOT snap to center
        var leftXml = new DialogSettings("InventoryDialog");
        leftXml.Set("transform", "editAlign", 1);
        leftXml.Set("transform", "x", -89.19f);
        leftXml.Set("transform", "y", 140f);
        leftXml.Set("transform", "rateX", -89.19f / 1920f);
        leftXml.Set("transform", "rateY", 140f / 1080f);
        folder.Write("InventoryDialog.xml", leftXml.ToString());

        var reopenedLeft = OpenInventory(folder, 1920, 1080);
        Assert.That(Pos(reopenedLeft).X, Is.EqualTo(0.0).Within(0.5), "legacy negative x clamps to 0 instead of resetting to center");
        Assert.That(Pos(reopenedLeft).Y, Is.EqualTo(140.0).Within(0.5), "legacy y preserved");
        Assert.That(Pos(reopenedLeft).X, Is.Not.EqualTo(centered.X).Within(10.0));

        // Older file saved half off the right edge: must clamp right edge onto stage while preserving y
        var rightXml = new DialogSettings("InventoryDialog");
        rightXml.Set("transform", "editAlign", 1);
        rightXml.Set("transform", "x", 1750f);
        rightXml.Set("transform", "y", 140f);
        rightXml.Set("transform", "rateX", 1750f / 1920f);
        rightXml.Set("transform", "rateY", 140f / 1080f);
        folder.Write("InventoryDialog.xml", rightXml.ToString());

        var reopenedRight = OpenInventory(folder, 1920, 1080);
        Assert.That(Pos(reopenedRight).X, Is.EqualTo(1920.0 - w).Within(0.5), "legacy right-edge x clamps so close button is on-screen");
        Assert.That(Pos(reopenedRight).Y, Is.EqualTo(140.0).Within(0.5));

        // Older file saved past bottom edge: title bar stays on-screen
        var botXml = new DialogSettings("InventoryDialog");
        botXml.Set("transform", "editAlign", 1);
        botXml.Set("transform", "x", 200f);
        botXml.Set("transform", "y", 1070f);
        botXml.Set("transform", "rateX", 200f / 1920f);
        botXml.Set("transform", "rateY", 1070f / 1080f);
        folder.Write("InventoryDialog.xml", botXml.ToString());

        var reopenedBot = OpenInventory(folder, 1920, 1080);
        Assert.That(Pos(reopenedBot).X, Is.EqualTo(200.0).Within(0.5));
        Assert.That(Pos(reopenedBot).Y, Is.EqualTo(1080.0 - titleH).Within(0.5));
    }

    [Test]
    [GameData]
    public void OptionalEdgeSnapSnapsDuringDragAndAltBypasses()
    {
        bool snapOn = false;
        var sibling = new DialogRect(300f, 100f, 400f, 500f);
        var folder = new MemoryFolder();
        var h = OpenInventory(folder, 1920, 1080, m =>
        {
            m.WindowEdgeSnap = () => snapOn;
            m.CollectSiblingDialogs = (_, dst) => dst.Add(sibling);
        });

        // Move window to x = 8, y = 100 with snap OFF: stays at 8
        var p0 = Pos(h);
        DragBarTo(h, 8.0 - p0.X, 100.0 - p0.Y);
        Assert.That(Pos(h).X, Is.EqualTo(8.0).Within(0.5), "snap off preserves exact position");

        // Turn snap ON and drag near x = 8 -> snaps to 0
        snapOn = true;
        p0 = Pos(h);
        DragBarTo(h, 1.0, 0.0); // now at 9, within 12 px of 0
        Assert.That(Pos(h).X, Is.EqualTo(0.0).Within(0.5), "snap on snaps to left stage edge");

        // Drag near sibling right edge (700) -> snaps to 700
        p0 = Pos(h);
        DragBarTo(h, 707.0 - p0.X, 105.0 - p0.Y);
        Assert.That(Pos(h).X, Is.EqualTo(700.0).Within(0.5), "snaps to sibling right edge");
        Assert.That(Pos(h).Y, Is.EqualTo(100.0).Within(0.5), "snaps to sibling top edge");

        // Holding Alt bypasses snap
        h.Player.ModifierKeys(shift: false, ctrl: false, alt: true);
        p0 = Pos(h);
        DragBarTo(h, 8.0 - p0.X, 100.0 - p0.Y);
        h.Player.ModifierKeys(shift: false, ctrl: false, alt: false);
        Assert.That(Pos(h).X, Is.EqualTo(8.0).Within(0.5), "Alt bypasses magnetic snap");
    }
}
