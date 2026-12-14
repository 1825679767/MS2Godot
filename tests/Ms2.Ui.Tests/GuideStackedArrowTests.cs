using System.Numerics;
using Ms2.Avm2.Flash;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Guide;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>A character that satisfies several guide events' open conditions at once (a level-only open condition holds for
/// every level above it, and a character with no saved guide progress has none cleared) gets one arrow per event. The movie
/// draws an arrow per id, so two events that point at one control with one text drew the same balloon twice on top of each
/// other. Arrows that are drawn alike share one drawn arrow, held until every event that added it has released it.</summary>
[DataFixture]
public class GuideStackedArrowTests
{
    static readonly PerDataSet<PackSet> packsBySet = new();
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static readonly PerDataSet<GameTables> tablesBySet = new();

    /// <summary>A pane with its movie loaded (the arrows are built by the movie).</summary>
    static (GuideEventController, UiHost) LoadedPane()
    {
        var packs = packsBySet.Value ??= TestData.Packs(DataSets.Dir());
        var src = srcBySet.Value ??= TestData.Movies(packs);
        var tables = tablesBySet.Value ??= GameTables.Shared(packs, "en");
        var c = new GuideEventController();
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, new UiModel(tables));
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
        return (c, h);
    }

    sealed class World(int field, int level, GuideEventController pane, int gamepad = 0) : GuideWorld
    {
        public override int GamepadState => gamepad;
        public uint Time = 1000;
        public override uint Now => Time;
        public override IGuideEventPane Pane => pane;
        public override int FieldId => field;
        public override int Level => level;
        public override bool HasPlayer => true;
    }

    static GuideDialogArrow MenuArrow(int id, string group, int text = 5) =>
        new(id, new Vector3(-20, 0, 0), 2, 1, text, 0, "GameMenuDialog", -1, new[] { "m_menus", group }, Array.Empty<string>(), "", 0);

    [Test]
    [GameData]
    public void ArrowsDrawnAlikeShareOneDrawnArrowUntilTheLastEventReleasesIt()
    {
        var (c, _) = LoadedPane();
        c.AddArrow(MenuArrow(10382, "contentsgroup"));
        c.AddArrow(MenuArrow(10740, "contentsgroup"));
        c.AddArrow(MenuArrow(10553, "charactergroup"));
        c.AddArrow(MenuArrow(10741, "contentsgroup", text: 6));
        Assert.That(c.DrawnArrowCount, Is.EqualTo(3), "one contentsgroup text-5 arrow, one charactergroup, one other text");

        c.AddArrow(MenuArrow(10740, "contentsgroup"));                       // the same id twice: its own two uses
        c.ReleaseArrow(10382);
        Assert.That(c.DrawnArrowCount, Is.EqualTo(3), "10740 still holds the shared arrow");
        c.ReleaseArrow(10740);
        Assert.That(c.DrawnArrowCount, Is.EqualTo(3), "10740 added twice");
        c.ReleaseArrow(10740);
        Assert.That(c.DrawnArrowCount, Is.EqualTo(2), "the last user released it");
        c.ReleaseArrow(10740);                                              // a release nobody holds changes nothing
        c.ReleaseArrow(10553); c.ReleaseArrow(10741);
        Assert.That(c.DrawnArrowCount, Is.EqualTo(0));
    }

    [Test]
    [GameData]
    public void TheEventThatDrewTheSharedArrowMayLeaveFirst()
    {
        var (c, _) = LoadedPane();
        c.AddArrow(MenuArrow(1, "contentsgroup"));
        c.AddArrow(MenuArrow(2, "contentsgroup"));
        Assert.That(c.DrawnArrowCount, Is.EqualTo(1));
        c.ReleaseArrow(1);
        Assert.That(c.DrawnArrowCount, Is.EqualTo(1));
        c.AddArrow(MenuArrow(1, "contentsgroup"));                           // it comes back while 2 still holds the drawing
        Assert.That(c.DrawnArrowCount, Is.EqualTo(1));
        c.ReleaseArrow(2);
        Assert.That(c.DrawnArrowCount, Is.EqualTo(1));
        c.ReleaseArrow(1);
        Assert.That(c.DrawnArrowCount, Is.EqualTo(0));
    }

    /// <summary>Every uiArrowDialog row of the tables: a twin of the row under another event id is drawn once, and both
    /// release cleanly.</summary>
    [Test]
    [GameData]
    public void EveryTableArrowRowIsDrawnOnceWhenAnotherEventAddsItToo()
    {
        var (c, _) = LoadedPane();
        var table = GuideTable.Load(packsBySet.Value);
        int rows = 0, bad = 0;
        string first = null;
        foreach (var ev in table.Events)
            foreach (var xml in ev.Descendants("action").Where(a => (string)a.Attribute("type") == "uiArrowDialog"))
            {
                var g = new GuideManager(new World(2000001, 99, c, string.Equals((string)xml.Attribute("controllerType"), "gamepad", StringComparison.OrdinalIgnoreCase) ? 1 : 0));
                var a = new UiArrowDialogAction(); a.Load(xml);
                var twin = new UiArrowDialogAction(); twin.Load(xml); twin.EntityId += 1_000_000;
                a.Start(g); twin.Start(g);
                rows++;
                int drawn = c.DrawnArrowCount;
                twin.Stop(g);
                int afterTwin = c.DrawnArrowCount;
                a.Stop(g);
                if (a.IsNotClose != 0) { c.ReleaseArrow(a.EntityId); c.ReleaseArrow(twin.EntityId); }   // isNotClose rows stay up until released
                // the row's own event leaves first and releases once more (a redundant close): the twin keeps the drawing
                a.Start(g); twin.Start(g);
                c.ReleaseArrow(a.EntityId); c.ReleaseArrow(a.EntityId);
                int ownerFirst = c.DrawnArrowCount;
                c.ReleaseArrow(twin.EntityId);
                if (ownerFirst != 1 || c.DrawnArrowCount != 0) { bad++; first ??= $"{(string)ev.Attribute("id")} xml={xml} ownerFirst={ownerFirst} end={c.DrawnArrowCount}"; }
                if (drawn != 1 || afterTwin != 1 || c.DrawnArrowCount != 0) { bad++; first ??= $"{(string)ev.Attribute("id")} xml={xml} drawn={drawn} afterTwin={afterTwin} end={c.DrawnArrowCount}"; }
            }
        Assert.That(rows, Is.GreaterThan(100));
        Assert.That(bad, Is.Zero, $"{bad} of {rows} arrow rows, first in event {first}");
    }

    sealed class FakeNode(double x, double y, Dictionary<string, FakeNode> kids = null) : GuideNode
    {
        public override bool Visible => true;
        public override (double X, double Y, double Z) Position => (x, y, 0);
        public override GuideNode Child(string name) => kids != null && kids.TryGetValue(name, out var k) ? k : null;
    }

    sealed class FakeMenu : GuideDialog
    {
        public override string TypeName => "FakeMenu";
        public override bool Hidden => false;
        public override GuideNode Root { get; } = new FakeNode(0, 0, new()
        {
            ["m_menus"] = new FakeNode(0, 0, new()
            {
                ["contentsgroup"] = new FakeNode(100, 100),
                ["fame"] = new FakeNode(300, 200, new() { ["m_button"] = new FakeNode(0, 0) }),
            })
        });
    }

    [Test]
    [GameData]
    public void ExtraReleaseOfOriginalOwnerMustNotKillLiveSharer()
    {
        var (c, _) = LoadedPane();
        c.DialogOfName = n => n == "GameMenuDialog" ? new FakeMenu() : null;
        c.AddArrow(MenuArrow(10382, "contentsgroup"));
        c.AddArrow(MenuArrow(10740, "contentsgroup"));
        c.ReleaseArrow(10382);
        Assert.That(c.ArrowPosition(10382), Is.Null, "10382 released its own arrow");
        c.ReleaseArrow(10382); // redundant release (e.g. uiArrowClose) must be a no-op
        Assert.That(c.DrawnArrowCount, Is.EqualTo(1), "10740 still holds the shared arrow");
        Assert.That(c.ArrowPosition(10740), Is.EqualTo((80d, 100d)));
        c.ReleaseArrow(10740);
        Assert.That(c.DrawnArrowCount, Is.EqualTo(0));
    }

    [Test]
    [GameData]
    public void ReusingReleasedOwnerIdForDifferentArrowWhileSharedDrawsBoth()
    {
        var (c, _) = LoadedPane();
        c.DialogOfName = n => n == "GameMenuDialog" ? new FakeMenu() : null;
        c.AddArrow(MenuArrow(10740, "contentsgroup"));
        c.AddArrow(MenuArrow(10382, "contentsgroup"));
        c.ReleaseArrow(10740);
        // Real table case: ev=80041 reuses entityId=10740 for m_menus.fame.m_button while ev=10385 (10382) still holds contentsgroup
        c.AddArrow(new GuideDialogArrow(10740, new Vector3(-20, 0, 0), 2, 1, 5, 0, "GameMenuDialog", -1,
            new[] { "m_menus", "fame", "m_button" }, Array.Empty<string>(), "", 0));
        Assert.That(c.DrawnArrowCount, Is.EqualTo(2), "contentsgroup for 10382 plus fame.m_button for 10740");
        Assert.That(c.ArrowPosition(10382), Is.EqualTo((80d, 100d)));
        Assert.That(c.ArrowPosition(10740), Is.EqualTo((280d, 200d)));
        c.ReleaseArrow(10382); c.ReleaseArrow(10740);
        Assert.That(c.DrawnArrowCount, Is.EqualTo(0));
    }
}
