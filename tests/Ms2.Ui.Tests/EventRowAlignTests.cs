using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The top-right event row (table/alignwidget.xml's first widget: align type 6, x offset -298) laid out by the align widgets
/// (UIAlignWidgetManager, uialignwidget.cpp) over the movies of "Go to Event Map" (UIEnterEventFieldDialog 0x4f00), the timed reward tile
/// (UIDTEventDialog 0x4f01) and the attendance tile (UIDTAttendPopup 0x4eba). None of the three calls SetTweenEnabled in its ctor, so
/// UIDialog::OnLoadComplete (uidialog.cpp:701) never runs the movie's startOpen; with it, the open tween put each dialog back on the y the
/// movie had before the layout, and the row came apart down the right side of the screen.
/// </summary>
[DataFixture]
public class EventRowAlignTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    const int StageW = 1920, StageH = 1080;

    sealed class Row
    {
        public UiModel Model;
        public readonly List<(UiController C, UiHost H, Player P, Runtime Rt)> Dialogs = new();
        public (bool Loaded, double? X)? Minimap;
        public List<DtRewardEvent> Held = new();
        public DtEventDialogController DtEvent;

        public double X(int i) => Rt.ToNumber(Dialogs[i].H.Get(Dialogs[i].H.Entity, "x"));
        public double Y(int i) => Rt.ToNumber(Dialogs[i].H.Get(Dialogs[i].H.Entity, "y"));
        public void Place(int i, double x, double y) { Dialogs[i].H.Set(Dialogs[i].H.Entity, "x", x); Dialogs[i].H.Set(Dialogs[i].H.Entity, "y", y); }
        public int W(int i) => (int)Math.Ceiling(Rt.ToNumber(Dialogs[i].H.Get(Dialogs[i].H.Entity, "width")));

        /// <summary>Frames on every movie, each ended by UISwfEntityManager::UpdateEntities' ProcessPendingLayout.</summary>
        public void Frames(int n)
        {
            for (int f = 0; f < n; f++)
            {
                foreach (var d in Dialogs) d.P.Tick();
                Model.AlignWidgets.ProcessPendingLayout();
            }
        }

        public void Load(UiController c)
        {
            var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
            p.StageW = StageW; p.StageH = StageH;
            var h = new UiHost(p, c, Model);
            Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
            Dialogs.Add((c, h, p, rt));
        }
    }

    static DtRewardEvent Reward(int id) =>
        new(id, new[] { new DtRewardStep(0, 3600, 0, 20000004, 2, 1, 0, 0, 0) }, true, 1, false, false);

    static Row Load()
    {
        if (packs == null)
        {
            packs = TestData.Packs(DataSets.Dir());
            src = TestData.Movies(packs);
        }
        var tables = GameTables.Shared(packs, "en");
        var r = new Row { Model = new UiModel(tables) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = true } };
        r.Model.AlignWidgets = AlignWidgetManager.Load(System.Xml.Linq.XDocument.Load(new MemoryStream(packs.Read("Xml", "table/alignwidget.xml"))).Root);
        r.Held.Add(Reward(12));

        var enter = new EnterEventFieldDialogController { CurrentField = () => (2000001, false, 0), Minimap = () => r.Minimap };
        enter.SetFieldId(63000060);
        long now = 1_700_000_000;
        var values = new GameEventUserValues(() => now);
        r.DtEvent = new DtEventDialogController(new DtEventBoard { Events = () => r.Held, Values = values, ServerNow = () => now, Level = () => 25 })
        { Minimap = () => r.Minimap };
        var attend = new AttendEvents();
        attend.Apply(new GameEventMessage(0, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false)
        {
            AttendGiftEvents = new[] { new AttendGiftEvent(170042, now - 1000, now + 100000, "Attend", "", false, true, 1800, 0, 0, 0, 0, 0, 0,
                new[] { new GuildStorageItem(20000004, 1, 1, false, false, false, false) }) },
        });
        var gift = new AttendGiftState(attend, values, () => now);
        var popup = new DtAttendPopupState(attend, gift, values, () => now);

        r.Load(enter);
        r.Load(r.DtEvent);
        r.Load(new DtAttendPopupController(popup));
        return r;
    }

    [Test]
    [GameData]
    public void TheRowStaysOnTopRightAfterTheOpenFrames()
    {
        var r = Load();
        r.Frames(60);
        var names = r.Dialogs.Select(d => d.C.TypeName).ToArray();
        Assert.That(names, Is.EqualTo(new[] { "EnterEventFieldDialog", "DTEventDialog", "DTAttendPopup" }));
        for (int i = 0; i < 3; i++)
        {
            Assert.That(r.Model.AlignWidgets.HasWidgetForEntity(r.Dialogs[i].C, false), Is.True, names[i] + " is held");
            Assert.That(r.W(i), Is.GreaterThan(0), names[i] + " width");
            Assert.That(r.Y(i), Is.EqualTo(0), names[i] + " sits on the top edge (align type 6, offset y 0), not on the movie's own y");
        }
        // the first one's right edge 298 from the stage's; each next one ends where the one before starts (ASDisplayObject::vfunc_2 places by
        // the int width, LayoutEntities moves on by the ceiled one)
        Assert.That(r.X(0) + r.W(0), Is.EqualTo(StageW - 298).Within(1));
        Assert.That(r.X(1) + r.W(1), Is.EqualTo(r.X(0)).Within(1));
        Assert.That(r.X(2) + r.W(2), Is.EqualTo(r.X(1)).Within(1));
        foreach (var d in r.Dialogs) Assert.That(d.Rt.Errors, Is.Empty, d.C.Movie);
    }

    [Test]
    [GameData]
    public void AnAddedRewardLaysTheRowOutAgain()
    {
        // vfunc_84 (uidteventdialog.cpp:374): addItem, then the align widgets' RequestLayout(0)
        var r = Load();
        r.Frames(60);
        double attendX = r.X(2);
        int width = r.W(1);
        var later = Reward(13);
        r.Held.Add(later);
        r.DtEvent.OnEventStarted(later);
        Assert.That(r.DtEvent.ActiveCount, Is.EqualTo(2));
        r.Frames(30);
        Assert.That(r.W(1), Is.GreaterThan(width), "two tiles are wider than one");
        Assert.That(r.X(2) + r.W(2), Is.EqualTo(r.X(1)).Within(1), "the attendance tile moved left of the wider tile");
        Assert.That(r.X(2), Is.LessThan(attendX));
        Assert.That(r.Y(2), Is.EqualTo(0));
    }

    [Test]
    [GameData]
    public void NotHeldTheRewardTileSitsLeftOfTheMinimap()
    {
        // vfunc_43 (@0x140f35e30, uidteventdialog.cpp:245): no minimap, unmoved; not loaded, unmoved (m_60 set); loaded: its right edge on the
        // minimap clip's global x, y 0x1c, not left of 0
        var r = Load();
        r.Frames(60);
        var c = r.DtEvent;
        r.Place(1, -50, 500);       // off the stage: it does not keep its place
        double x0 = r.X(1), y0 = r.Y(1);
        c.Layout(StageW, StageH);
        Assert.That((r.X(1), r.Y(1)), Is.EqualTo((x0, y0)), "no minimap");
        r.Minimap = (false, null);
        c.Layout(StageW, StageH);
        Assert.That((r.X(1), r.Y(1)), Is.EqualTo((x0, y0)), "minimap not loaded");
        r.Minimap = (true, 1700.0);
        c.Layout(StageW, StageH);
        Assert.That((r.X(1), r.Y(1)), Is.EqualTo(((double)(1700 - r.W(1)), 28.0)));
        r.Place(1, -50, 500);
        r.Minimap = (true, 5.0);
        c.Layout(StageW, StageH);
        Assert.That((r.X(1), r.Y(1)), Is.EqualTo((0.0, 28.0)), "not left of 0");
    }
}
