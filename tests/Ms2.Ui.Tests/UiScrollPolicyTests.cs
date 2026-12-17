using System;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.WorldMap;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Uniform UI scroll speed across lists, scrollbars, text fields, and talk text; zoom exemptions; and faster held scrollbar arrow repeat.</summary>
[DataFixture]
public class UiScrollPolicyTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();
    static WorldMapTable wmTable { get => wmTableBySet.Value; set => wmTableBySet.Value = value; }
    static readonly PerDataSet<WorldMapTable> wmTableBySet = new();

    static void EnsureData()
    {
        if (packs != null) return;
        var d = DataSets.Dir();
        packs = TestData.Packs(d);
        src = TestData.Movies(packs);
        tables = GameTables.Shared(packs, "en");
    }

    static UiHost OpenMovie(UiController c, double stageW = 1920, double stageH = 1080, Action<UiModel> configure = null)
    {
        EnsureData();
        var (rt, p) = src.Open(c.Movie, r => { r.Budget = 20_000_000; r.FixedWallClock = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc); });
        p.StageW = stageW;
        p.StageH = stageH;
        var model = new UiModel(tables);
        configure?.Invoke(model);
        var h = new UiHost(p, c, model) { ClientStageW = stageW, ClientStageH = stageH };
        Assert.That(h.Load(), Is.True, string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        return h;
    }

    static void HoverCenter(Player p, AsDisplayObject d)
    {
        var b = d.GetBounds(null);
        p.MouseMove(b.X + b.W * 0.5, b.Y + b.H * 0.5);
    }

    [Test]
    [GameData]
    public void ScrollBarAndBagListAdvanceUniformlyByConfiguredStep()
    {
        var c = new InventoryController();
        var h = OpenMovie(c);
        var scroll = h.Child("m_scroll") as AsDisplayObject;
        var bag = (h.Child("m_itemBagEx") ?? h.Child("m_itemBag")) as AsDisplayObject;
        Assert.That(scroll, Is.Not.Null);
        Assert.That(bag, Is.Not.Null);
        h.Invoke(scroll, "setScrollProperties", 8.0, 0.0, 20.0);
        h.Set(scroll, "enabled", true);
        h.Set(scroll, "position", 0.0);
        h.Player.Tick();

        // Wheel directly over the ScrollBar (ScrollBar.handleMouseWheel normalizes delta to ±1 in retail)
        HoverCenter(h.Player, scroll);
        Assert.That(UiScrollPolicy.DispatchWheel(h.Player, -1, 1), Is.EqualTo(1));
        Assert.That(Rt.ToNumber(h.Get(scroll, "position")), Is.EqualTo(1.0).Within(0.01));

        Assert.That(UiScrollPolicy.DispatchWheel(h.Player, -1, 3), Is.EqualTo(3));
        Assert.That(Rt.ToNumber(h.Get(scroll, "position")), Is.EqualTo(4.0).Within(0.01));

        Assert.That(UiScrollPolicy.DispatchWheel(h.Player, -1, 5), Is.EqualTo(5));
        Assert.That(Rt.ToNumber(h.Get(scroll, "position")), Is.EqualTo(9.0).Within(0.01));

        // Wheel over the bag list container itself (KMS m_itemBagEx drives m_scroll; GMS2 m_itemBag is a TileCacheList)
        if (h.Child("m_itemBagEx") is AsDisplayObject bagEx)
        {
            HoverCenter(h.Player, bagEx);
            Assert.That(UiScrollPolicy.DispatchWheel(h.Player, -1, 5), Is.EqualTo(5));
            Assert.That(Rt.ToNumber(h.Get(scroll, "position")), Is.EqualTo(14.0).Within(0.01));
        }

        // Scrolling past bounds clamps cleanly to [0, 20]
        HoverCenter(h.Player, scroll);
        for (int i = 0; i < 4; i++) UiScrollPolicy.DispatchWheel(h.Player, -1, 5);
        Assert.That(Rt.ToNumber(h.Get(scroll, "position")), Is.EqualTo(20.0).Within(0.01));
    }

    [Test]
    [GameData]
    public void TextFieldScrollsUniformlyByConfiguredStep()
    {
        var c = new InventoryController();
        var h = OpenMovie(c);
        var tf = (AsTextField)h.RT.GetClass("flash.text.TextField").Construct();
        tf.x = 20; tf.y = 20; tf.width = 200; tf.height = 40;
        tf.multiline = true;
        tf.mouseWheelEnabled = true;
        tf.text = string.Join("\n", new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "10", "11", "12", "13", "14", "15" });
        h.Player.Stage.addChild(tf);
        h.Player.Tick();
        Assert.That(tf.maxScrollV, Is.GreaterThanOrEqualTo(10));
        tf.scrollV = 1;

        HoverCenter(h.Player, tf);
        Assert.That(UiScrollPolicy.DispatchWheel(h.Player, -1, 1), Is.EqualTo(1));
        Assert.That(tf.scrollV, Is.EqualTo(2));

        Assert.That(UiScrollPolicy.DispatchWheel(h.Player, -1, 3), Is.EqualTo(3));
        Assert.That(tf.scrollV, Is.EqualTo(5));

        Assert.That(UiScrollPolicy.DispatchWheel(h.Player, -1, 5), Is.EqualTo(5));
        Assert.That(tf.scrollV, Is.EqualTo(10));
    }

    [Test]
    [GameData]
    public void TalkScriptScrollsUniformlyByConfiguredStep()
    {
        EnsureData();
        var c = new TalkCinematicController
        {
            Talking = true,
            TalkNpcId = 11000001,
            Content = new TalkCinematicController.TalkContent
            {
                Script = string.Join("\n", new[] { "Line 1", "Line 2", "Line 3", "Line 4", "Line 5", "Line 6", "Line 7", "Line 8", "Line 9", "Line 10" }),
            },
            ButtonSet = 4,
            NpcName = _ => "Test NPC",
            NpcIllust = _ => "",
            FileExists = _ => false,
            ClientWidth = 1280,
            ClientHeight = 720,
            MovieScale = 1.43,
        };
        var (rt, p) = src.Open(c.Movie, r => { r.Budget = 20_000_000; r.FixedWallClock = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc); });
        p.StageW = 1837;
        p.StageH = 1034;
        var h = new UiHost(p, c, new UiModel(tables));
        Assert.That(h.Load(), Is.True, string.Join("; ", rt.Errors));
        for (int i = 0; i < 60 && !c.IsLoaded; i++) p.Tick();
        var script = h.Invoke(h.Get(h.Entity, "m_container"), "getChildByName", "m_script") as AsDisplayObject;
        Assert.That(script, Is.Not.Null, "TalkScript (m_script) missing");
        var container = h.Get(script, "m_container") as AsDisplayObject;
        var scrollBar = h.Get(script, "m_scrollBar") as AsDisplayObject;
        Assert.That(container, Is.Not.Null);
        Assert.That(scrollBar, Is.Not.Null);

        h.Set(scrollBar, "visible", true);
        h.Set(scrollBar, "enabled", true);
        h.Invoke(scrollBar, "setScrollProperties", 4.0, 0.0, 15.0);
        h.Set(scrollBar, "position", 0.0);
        var hit = (AsSprite)h.RT.GetClass("flash.display.Sprite").Construct();
        hit.graphics.beginFill(0xFFFFFF, 1.0);
        hit.graphics.drawRect(0, 0, 300, 120);
        hit.graphics.endFill();
        ((AsContainer)container).addChild(hit);
        p.Tick();

        HoverCenter(p, hit);
        Assert.That(UiScrollPolicy.DispatchWheel(p, -1, 1), Is.EqualTo(1));
        Assert.That(Rt.ToNumber(h.Get(scrollBar, "position")), Is.EqualTo(1.0).Within(0.01));

        Assert.That(UiScrollPolicy.DispatchWheel(p, -1, 3), Is.EqualTo(3));
        Assert.That(Rt.ToNumber(h.Get(scrollBar, "position")), Is.EqualTo(4.0).Within(0.01));

        Assert.That(UiScrollPolicy.DispatchWheel(p, -1, 5), Is.EqualTo(5));
        Assert.That(Rt.ToNumber(h.Get(scrollBar, "position")), Is.EqualTo(9.0).Within(0.01));
    }

    [Test]
    [GameData]
    public void WorldMapAndMinimapStayExemptAtOneStepPerNotch()
    {
        EnsureData();
        wmTable ??= WorldMapTable.Load(packs, tables.MapName, _ => null);
        var wm = new WorldMapController
        {
            Table = wmTable,
            FieldId = 2000001,
            PlayerName = "Tester",
            PlayerLevel = 1,
            JobGroupId = 50,
            VisitedFields = new uint[] { 2000001 },
        };
        var (rt, p) = src.Open(wm.Movie, r => r.Budget = 200_000_000);
        p.StageW = 1280;
        p.StageH = 720;
        var wh = new UiHost(p, wm, new UiModel(tables) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f) });
        Assert.That(wh.Load(), Is.True, string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        for (int i = 0; i < 400 && wm.QueuedTiles > 0; i++) { wm.Process(); p.Tick(); }
        Assert.That(wm.Zoom?.Attached, Is.True);

        p.MouseMove(640, 400);
        int startStep = wm.Zoom.Step;
        int dispatched = UiScrollPolicy.DispatchWheel(p, -1, 5);
        p.Tick();
        Assert.That(dispatched, Is.EqualTo(1), "world map zoom stays 1 stop per notch even at scroll speed 5");
        Assert.That(wm.Zoom.Step, Is.EqualTo(startStep - 1));

        var mm = new MinimapController();
        var mh = OpenMovie(mm);
        var maxPanel = mh.Get(mh.Entity, "m_maxpanel") as AsDisplayObject;
        Assert.That(maxPanel, Is.Not.Null);
        Assert.That(UiScrollPolicy.IsScrollExempt(maxPanel), Is.True, "minimap frame resize stays exempt");
    }

    [Test]
    [GameData]
    public void HeldScrollbarArrowRepeatsFasterThanRetail()
    {
        int speed = 1;
        var c = new InventoryController();
        var h = OpenMovie(c, configure: m => m.UiScrollSpeed = () => speed);
        var scroll = h.Child("m_scroll") as AsDisplayObject;
        Assert.That(scroll, Is.Not.Null);
        h.Invoke(scroll, "setScrollProperties", 8.0, 0.0, 30.0);
        h.Set(scroll, "enabled", true);
        h.Set(scroll, "position", 0.0);
        h.Player.Tick();

        var downArrow = h.Get(scroll, "downArrow") as AsDisplayObject;
        Assert.That(downArrow, Is.Not.Null, "ScrollBar.downArrow missing");
        HoverCenter(h.Player, downArrow);

        // Classic (1 line) keeps retail CLIK repeatDelay (500 ms) and repeatInterval (200 ms).
        h.Player.MouseButton(true);
        Assert.That(Rt.ToNumber(h.Get(downArrow, "repeatDelay")), Is.EqualTo(UiScrollOptions.RetailScrollbarRepeatDelayMs).Within(0.01));
        Assert.That(Rt.ToNumber(h.Get(downArrow, "repeatInterval")), Is.EqualTo(UiScrollOptions.RetailScrollbarRepeatIntervalMs).Within(0.01));
        h.Player.MouseButton(false);

        // Faster scroll speed (> 1) tunes held arrow repeat down to 300 ms / 60 ms.
        speed = 3;
        h.Set(scroll, "position", 0.0);
        h.Player.Tick();
        h.Player.MouseButton(true);
        Assert.That(Rt.ToNumber(h.Get(downArrow, "repeatDelay")), Is.EqualTo(UiScrollOptions.ScrollbarRepeatDelayMs).Within(0.01));
        Assert.That(Rt.ToNumber(h.Get(downArrow, "repeatInterval")), Is.EqualTo(UiScrollOptions.ScrollbarRepeatIntervalMs).Within(0.01));

        // Hold for 650 ms (39 frames at 60 FPS): 1 press + 1 at 300 ms + repeats every 60 ms (>= 6 steps vs retail 2).
        for (int i = 0; i < 39; i++) h.Player.Tick();
        h.Player.MouseButton(false);

        double pos = Rt.ToNumber(h.Get(scroll, "position"));
        Assert.That(pos, Is.GreaterThanOrEqualTo(6.0), $"held arrow advanced {pos} steps in 650 ms (retail is 2)");

        // Switching back to Classic (1 line) restores retail 500 ms / 200 ms.
        speed = 1;
        h.Player.MouseButton(true);
        Assert.That(Rt.ToNumber(h.Get(downArrow, "repeatDelay")), Is.EqualTo(UiScrollOptions.RetailScrollbarRepeatDelayMs).Within(0.01));
        Assert.That(Rt.ToNumber(h.Get(downArrow, "repeatInterval")), Is.EqualTo(UiScrollOptions.RetailScrollbarRepeatIntervalMs).Within(0.01));
        h.Player.MouseButton(false);
    }

    [Test]
    [GameData]
    public void IsScrollExemptAllocatesZeroBytes()
    {
        var c = new InventoryController();
        var h = OpenMovie(c);
        var scroll = h.Child("m_scroll") as AsDisplayObject;
        Assert.That(scroll, Is.Not.Null);
        for (int i = 0; i < 64; i++) UiScrollPolicy.IsScrollExempt(scroll);
        long alloc = Ms2Godot.Tests.Alloc.Least(() =>
        {
            for (int i = 0; i < 200; i++) UiScrollPolicy.IsScrollExempt(scroll);
        });
        Assert.That(alloc, Is.EqualTo(0));
    }
}
