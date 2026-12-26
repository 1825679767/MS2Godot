using System.Numerics;
using Ms2.Avm2;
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
        foreach (var ev in table.Events.Trees())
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

    sealed class FakeNode(double x, double y, Dictionary<string, FakeNode> kids = null, double width = 0) : GuideNode
    {
        public double Size = 1;
        public override double Scale => Size;
        public override double WidthCeil => width;
        public override bool Visible => true;
        public override (double X, double Y, double Z) Position => (x, y, 0);
        public override GuideNode Child(string name) => kids != null && kids.TryGetValue(name, out var k) ? k : null;
    }

    sealed class FakeMenu(GuideNode root = null) : GuideDialog
    {
        public override string TypeName => "GameMenuDialog";
        public override bool Hidden => false;
        public override GuideNode Root { get; } = root ?? new FakeNode(0, 0, new()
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

    static GuideDialogArrow EntryArrow(int id, string entry, int text) =>
        new(id, new Vector3(-80, 23, 0), 1, 0, text, 0, "GameMenuDialog", -1, new[] { "m_menus", entry, "m_button" }, Array.Empty<string>(), "", 0);

    /// <summary>Text, direction and place of every arrow the movie shows.</summary>
    static string Shown(GuideEventController c, UiHost h)
    {
        c.Process();
        var panel = (AsContainer)((AsContainer)h.Entity).Children.First(k => string.IsNullOrEmpty(k.InstanceName));
        return string.Join(" | ", panel.Children.Where(k => Rt.ToBoolean(h.Get(k, "visible"))).Select(k =>
            $"{string.Concat(Texts(k))} @{Math.Round(Rt.ToNumber(h.Get(k, "x")))},{Math.Round(Rt.ToNumber(h.Get(k, "y")))}"));
        static IEnumerable<string> Texts(AsDisplayObject o) =>
            o is AsTextField t ? [t.Text] : o is AsContainer k ? k.Children.SelectMany(Texts) : [];
    }

    /// <summary>A phone's layout folds the menu into one icon. Every arrow to one of its entries would lie at that icon: one shows,
    /// and it says to open the menu. With the menu open the entries' own arrows show one after the other.</summary>
    [Test]
    [GameData]
    public void OneMenuArrowShowsOnAPhone()
    {
        var (c, h) = LoadedPane();
        c.Strings = GuideStrings.Load(packsBySet.Value, "en");
        c.DialogOfName = n => n == "GameMenuDialog" ? new FakeMenu() : null;
        string own = c.GetGuideText(6), open = c.GetGuideText(600) is { Length: > 0 } click ? click : c.GetGuideText(5);
        Assert.That(open, Is.Not.Empty);
        Assert.That(open, Is.Not.EqualTo(own));

        c.AddArrow(EntryArrow(1, "fame", 6));
        c.AddArrow(MenuArrow(2, "contentsgroup"));
        Assert.That(c.ArrowPosition(1), Is.EqualTo((220d, 223d)), "no phone: both, at their own places");
        Assert.That(c.ArrowPosition(2), Is.EqualTo((80d, 100d)));
        string pc = Shown(c, h);
        Assert.That(pc.Split(" | "), Has.Length.EqualTo(2), pc);

        (double X, double Y)? icon = (40, 900);
        c.FoldedMenuPos = () => icon;
        c.OneMenuArrow = () => true;
        string folded = Shown(c, h);
        Assert.That(folded.Split(" | "), Has.Length.EqualTo(1), folded);
        Assert.That(folded, Does.StartWith(open), "the next step is to open the menu");
        Assert.That(c.ArrowPosition(2), Is.EqualTo((40d, 900d)), "at the icon, without the offset from an entry's corner");
        Assert.That(c.ArrowPosition(1), Is.Null);

        c.FoldedMenuWords = () => "Tap menu";
        icon = null; Shown(c, h); icon = (40, 900);
        Assert.That(Shown(c, h), Does.StartWith("Tap menu"), "a phone's own words");
        c.FoldedMenuWords = () => "";
        icon = null; Shown(c, h); icon = (40, 900);

        c.ReleaseArrow(2);
        Assert.That(Shown(c, h), Does.StartWith(open), "the entry's arrow stands alone: first the menu has to open");
        Assert.That(c.ArrowPosition(1), Is.EqualTo((40d, 900d)));

        c.AddArrow(MenuArrow(2, "contentsgroup"));
        icon = null;
        Assert.That(c.ArrowPosition(2), Is.EqualTo((80d, 100d)), "the menu is open: its group first");
        Assert.That(c.ArrowPosition(1), Is.Null);
        c.ReleaseArrow(2);
        Assert.That(c.ArrowPosition(1), Is.EqualTo((220d, 223d)), "then the entry");
        Assert.That(Shown(c, h), Does.StartWith(own), "with its own words");

        (double, double, double, double)? list = (200, 100, 130, 300);
        c.OpenMenuList = () => list;
        Assert.That(c.ArrowPosition(1), Is.EqualTo((220d, 223d)), "an arrow to a row of the open list stays");
        c.AddArrow(MenuArrow(2, "contentsgroup"));
        Assert.That(Shown(c, h), Is.Empty, "one to another icon would lie on the rows: it waits");
        Assert.That(c.ArrowPosition(2), Is.Null);
        list = null;
        Assert.That(c.ArrowPosition(2), Is.EqualTo((80d, 100d)), "the list is closed");
        c.FoldedMenuWords = () => "Tap menu";
        c.ReleaseArrow(2);
        Assert.That(Shown(c, h), Does.StartWith(own), "an entry says what it is");
        c.AddArrow(MenuArrow(2, "contentsgroup"));
        Assert.That(Shown(c, h), Does.StartWith("Tap menu"), "a group of the open menu is not asked for with a mouse");
        c.OneMenuArrow = null;
        c.FoldedMenuPos = null;
        Assert.That(Shown(c, h), Is.EqualTo(pc), "back on the PC layout both stand as before");
    }

    /// <summary>The touch controls draw a menu entry larger: what is in it, its width and the arrow's offset from its corner grow with it.</summary>
    [Test]
    [GameData]
    public void AnArrowReachesIntoAMenuEntryDrawnLarger()
    {
        var (c, _) = LoadedPane();
        var fame = new FakeNode(300, 200, new() { ["m_button"] = new FakeNode(10, 6, width: 40) });
        var root = new FakeNode(5, 7, new() { ["m_menus"] = new FakeNode(0, 0, new() { ["fame"] = fame }) });
        c.DialogOfName = n => n == "GameMenuDialog" ? new FakeMenu(root) : null;
        c.AddArrow(EntryArrow(1, "fame", 6));
        Assert.That(c.ArrowPosition(1), Is.EqualTo((5 + 300 + 10 + 20 - 80d, 7 + 200 + 6 + 23d)));
        fame.Size = 1.5;
        Assert.That(c.ArrowPosition(1), Is.EqualTo((5 + 300 + 1.5 * (10 + 20 - 80), 7 + 200 + 1.5 * (6 + 23))));
        fame.Size = 1;
        Assert.That(c.ArrowPosition(1), Is.EqualTo((5 + 300 + 10 + 20 - 80d, 7 + 200 + 6 + 23d)), "and back");
    }

    /// <summary>An arrow whose group is not there gives way to one that points at something.</summary>
    [Test]
    [GameData]
    public void AMenuArrowWithoutAPlaceDoesNotHoldTheNext()
    {
        var (c, _) = LoadedPane();
        c.DialogOfName = n => n == "GameMenuDialog" ? new FakeMenu() : null;
        c.OneMenuArrow = () => true;
        c.AddArrow(MenuArrow(1, "nosuchgroup"));
        c.AddArrow(EntryArrow(2, "fame", 6));
        c.AddArrow(EntryArrow(3, "fame", 5));
        Assert.That(c.ArrowPosition(1), Is.Null);
        Assert.That(c.ArrowPosition(2), Is.EqualTo((220d, 223d)));
        Assert.That(c.ArrowPosition(3), Is.Null, "the one that came first");
    }

    /// <summary>What a phone's layout puts away takes its arrow with it.</summary>
    [Test]
    [GameData]
    public void AnArrowPointsAtWhatAPhoneShows()
    {
        var (c, _) = LoadedPane();
        var menu = new FakeMenu();
        c.DialogOfName = _ => menu;
        c.AddArrow(new GuideDialogArrow(1, default, 2, 1, 5, 0, "UpperHudDialog", -1, new[] { "m_menus", "contentsgroup" }, Array.Empty<string>(), "", 0));
        c.AddArrow(new GuideDialogArrow(2, new(10, 5, 0), 2, 1, 6, 0, "MainPlayerInfo", -1, Array.Empty<string>(), Array.Empty<string>(), "myInfoSkillID", 7));
        c.SkillQuickSlot = _ => 2;
        var (own, ownSlot) = (c.ArrowPosition(1), c.ArrowPosition(2));
        Assert.That(own, Is.EqualTo((100d, 100d)));
        Assert.That(ownSlot, Is.Not.Null);

        string asked = null;
        c.TargetAway = a => { asked = a.DialogName; return a.DialogName == "UpperHudDialog"; };
        Assert.That(c.ArrowPosition(1), Is.Null, asked);
        c.TargetAway = _ => false;
        Assert.That((c.ArrowPosition(1), c.ArrowPosition(2)), Is.EqualTo((own, ownSlot)));
    }

    /// <summary>Choosing runs every frame a guide is up: it leaves nothing behind.</summary>
    [Test]
    [GameData]
    public void ChoosingTheMenuArrowAllocatesNothing()
    {
        var (c, _) = LoadedPane();
        var menu = new FakeMenu();
        c.DialogOfName = _ => menu;
        c.FoldedMenuPos = () => (40, 900);
        c.OneMenuArrow = () => true;
        c.AddArrow(EntryArrow(1, "fame", 6));
        c.AddArrow(MenuArrow(2, "contentsgroup"));
        c.ArrowPosition(1);
        Assert.That(Alloc.Least(() => { for (int i = 0; i < 100; i++) c.ArrowPosition(2); }), Is.Zero);
    }
}
