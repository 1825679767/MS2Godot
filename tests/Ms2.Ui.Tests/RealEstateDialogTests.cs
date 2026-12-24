using Ms2.Avm2;
using Ms2.Avm2.Flash;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>UIRealEstateDialog (uirealestatedialog.cpp), UIRealEstateSell (uirealestatesell.cpp) and UIHomeResizeDialog
/// (uihomeresizedialog.cpp) on their movies (needs MS2_DATA): the fills, every answered callback, and the sends behind the boxes.</summary>
[DataFixture]
public class RealEstateDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    const int Map = 2000062, Group = 3, Meso = 0x55d4a81, Merat = 0x55d4a84;
    const long Now = 1_700_000_000;

    static void Setup()
    {
        var d = DataSets.Dir();
        packs ??= TestData.Packs(d);
        src ??= TestData.Movies(packs);
        tables ??= GameTables.Shared(packs, "en");
    }

    /// <summary>Ticks the last loaded movie (the close tween runs on ticks).</summary>
    static Action tick { get => tickBySet.Value ?? (() => { }); set => tickBySet.Value = value; }
    static readonly PerDataSet<Action> tickBySet = new();

    static void Load(UiController c)
    {
        Setup();
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, new UiModel(tables));
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors) + " missing: " + string.Join("; ", rt.Missing.Keys));
        for (int i = 0; i < 3; i++) p.Tick();
        tick = () => { for (int i = 0; i < 120 && !c.IsClosed; i++) p.Tick(); };
    }

    static UgcMapTable Maps(int extensionItem = Meso, uint trophy = 0) => new(new Dictionary<int, XDocument>
    {
        [Map] = XDocument.Parse($"<ugcmap><group no=\"{Group}\" contractPrice=\"5000\" contractPriceItemCode=\"{Meso}\" extensionPrice=\"700\" " +
                                $"extensionPriceItemCode=\"{extensionItem}\" ugcHomeContractDate=\"30\" ugcHomeExtensionDate=\"15\" trophyID=\"{trophy}\"/></ugcmap>"),
    });

    /// <summary>The own home info: plotted on <see cref="Map"/> / <see cref="Group"/> with the expiry <paramref name="expiry"/>.</summary>
    static ResponseCubeHomeInfo Home(long expiry, int map = Map, int group = Group) => new(7, 62000000, map, group, "Nest", expiry, 0, 1, 0);

    static (RealEstateDialogController c, List<IOutPacket> sent, List<string> msgs) OpenPlot(ResponseCubeHomeInfo info, UgcMapTable maps = null, long meso = 0,
        bool load = true)
    {
        var sent = new List<IOutPacket>();
        var msgs = new List<string>();
        var c = new RealEstateDialogController
        {
            OwnInfo = () => info, Maps = () => maps ?? Maps(), Common = id => "c" + id.ToString("x"), ServerTime = () => Now,
            CubeMessage = code => "m" + code.ToString("x"), Meso = () => meso, Send = sent.Add, NextBox = () => { },
            ShowMessage = (t, _, _, tag) => msgs.Add(t + (tag.Length > 0 ? "|" + tag : "")), ShowBox = b => msgs.Add("box " + b.Msg + "|" + b.Extra),
            ShowTerms = (_, bit, title, text) => msgs.Add($"terms {bit} {title:x} {text:x}"),
        };
        c.SetGroupAndMapId(Group, Map);
        if (load) Load(c);
        return (c, sent, msgs);
    }

    /// <summary>An apartment house of two rooms.</summary>
    static UgcMapTable ApartmentMaps() => new(new Dictionary<int, XDocument>
    {
        [Map] = XDocument.Parse($"<ugcmap><group no=\"{Group}\" contractPrice=\"5000\" contractPriceItemCode=\"{Meso}\" extensionPrice=\"700\" " +
                                $"extensionPriceItemCode=\"{Meso}\" ugcHomeContractDate=\"30\" ugcHomeExtensionDate=\"15\" sellType=\"2\" indoorCount=\"2\"/></ugcmap>"),
    });

    [Test]
    public void AGlobalApartmentHouseWithoutAFreeRoomIsSoldOut()
    {
        var row = ApartmentMaps().GroupOf(Map, Group);
        var plots = new CubePlots();
        bool Sold(bool global = true, bool onField = true) => RealEstateDialogController.IsSoldOut(global, row, plots, Group, onField);
        Assert.That(Sold(), Is.False, "two free rooms");
        plots.SetOwner(Group, 1, "Ann", 1);
        Assert.That(Sold(), Is.False, "one free room");
        plots.SetOwner(Group, 2, "Ben", 2);
        Assert.That(Sold(), Is.True, "no free room");
        Assert.That(Sold(onField: false), Is.False, "another field's plots are not known");
        Assert.That(Sold(global: false), Is.False, "the Korean client has no sold out state");
        Assert.That(RealEstateDialogController.IsSoldOut(true, Maps().GroupOf(Map, Group), plots, Group, true), Is.False, "not an apartment house");
    }

    [Test]
    public void AnApartmentHouseHasNoSaleStateOnTheGlobalClient()
    {
        var plots = new CubePlots();
        plots.SetSaleState(Group, 0, 4, 77);
        (int, long)? State(bool global, UgcMapTable maps) => RealEstateDialogController.SaleStateOf(global, maps, plots, Map, Group);
        Assert.That(State(true, ApartmentMaps()), Is.Null, "the global client reads no record of an apartment house");
        Assert.That(State(false, ApartmentMaps()), Is.EqualTo((4, 77L)), "the Korean client reads it");
        Assert.That(State(true, Maps()), Is.EqualTo((4, 77L)), "a plot of its own keeps its state on both");
        plots.SetSaleState(Group, 0, 2, 0);
        Assert.That(State(true, Maps()), Is.Null, "a plot for sale is no state");
    }

    [Test]
    [GameData]
    public void AnApartmentHouseShowsNoWaitDateOnGlobalData()
    {
        List<string> Shown(bool global)
        {
            var (c, _, _) = OpenPlot(null, ApartmentMaps(), load: false);
            var plots = new CubePlots();
            plots.SetSaleState(Group, 0, 4, Now);
            c.Plots = () => plots;
            c.CubeMapId = () => Map;
            c.Global = global;
            Load(c);
            return StreamerRig.Texts(c.Host.Entity).ToList();
        }
        Assert.That(Shown(false), Has.Some.Contains("c7dd"), "the Korean client shows the date the plot is free");
        Assert.That(Shown(true), Has.None.Contains("c7dd"));
    }

    [Test]
    [GameData]
    public void ASoldOutApartmentHouseShowsItsTwoTextsOnGlobalDataOnly()
    {
        var plots = new CubePlots();
        plots.SetOwner(Group, 1, "Ann", 1);
        plots.SetOwner(Group, 2, "Ben", 2);
        List<string> Shown(bool global)
        {
            var (c, _, _) = OpenPlot(null, ApartmentMaps(), load: false);
            c.Plots = () => plots;
            c.CubeMapId = () => Map;
            c.Global = global;
            Load(c);
            return StreamerRig.Texts(c.Host.Entity).ToList();
        }
        Assert.That(Shown(true), Has.Some.Contains("c7f8").And.Some.Contains("c7f9"));
        Assert.That(Shown(false), Has.None.Contains("c7f8").And.None.Contains("c7f9"));
    }

    [Test]
    [GameData]
    public void AnApartmentHomesNameHasItsBuildingAndRoomOnGlobalDataOnly()
    {
        List<string> Shown(Func<string, string> apartment)
        {
            var (c, _, _) = OpenPlot(Home(Now + 40L * 86400) with { House = 1002 }, ApartmentMaps(), load: false);
            c.Apartment = apartment;
            Load(c);
            return StreamerRig.Texts(c.Host.Entity).ToList();
        }
        Assert.That(Shown(key => key == AddressTable.ApartmentNameKey ? "B{0} R{1} {2}" : ""), Has.Some.Contains("B2 R2 Nest"));
        Assert.That(Shown(null), Has.Some.Contains("Nest").And.None.Contains("B2 R2"));
    }

    [Test]
    [GameData]
    public void TheOwnPlotFillsAndItsCallbacksAreAnswered()
    {
        var (c, sent, msgs) = OpenPlot(Home(Now + 40L * 86400));
        Assert.That(c.Host.Entity, Is.Not.Null);
        Assert.That(c.OnCallback("OnContract", []), Is.True);          // a plotted home: box 0x7f5
        Assert.That(msgs[^1], Is.EqualTo("c7f5"));
        Assert.That(c.OnCallback("onRenew", []), Is.False);            // 40 days left > 10: box 1999, not answered
        Assert.That(msgs[^1], Does.StartWith("c7cf"));
        Assert.That(c.OnCallback("OnChangeHomeName", []), Is.True);
        Assert.That(msgs[^1], Is.EqualTo("box ca|changeHomeName"));
        Assert.That(c.OnCallback("onChangeAuth", []), Is.False);
        int sells = 0;
        c.ToggleSell = () => sells++;
        Assert.That(c.OnCallback("onSell", []), Is.False);
        Assert.That(sells, Is.EqualTo(1));
        Assert.That(c.OnCallback("OnClose", []), Is.True);
        tick();
        Assert.That(c.IsClosed, Is.True);
        Assert.That(sent, Is.Empty);
    }

    [Test]
    [GameData]
    public void RenewChecksTheMesoBeforeTheExtendSend()
    {
        var (c, sent, msgs) = OpenPlot(Home(Now + 3L * 86400), meso: 699);
        Assert.That(c.OnCallback("onRenew", []), Is.True);
        Assert.That(msgs[^1], Is.EqualTo("c7d1|onExtension"));
        c.OnMessageBox(null, 0, "onExtension");
        Assert.That(msgs[^1], Is.EqualTo("m43"));                      // 699 < 700
        Assert.That(sent, Is.Empty);
        c.Meso = () => 700;
        c.OnMessageBox(null, 0, "onExtension");
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new HomeExtendRequest() }));
        c.OnMessageBox(null, 1, "onExtension");                        // no
        Assert.That(sent, Has.Count.EqualTo(1));
    }

    [Test]
    public void AMeratRenewAsksTheShortageAndAnItemRenewCountsTheBags()
    {
        int lack = 0;
        var (c, sent, _) = OpenPlot(Home(Now), Maps(Merat), load: false);
        c.HasMerat = _ => false; c.LackMerat = () => lack++;
        c.OnMessageBox(null, 0, "onExtension");
        Assert.That((lack, sent.Count), Is.EqualTo((1, 0)));
        var (d, sentItem, msgs) = OpenPlot(Home(Now), Maps(30000123), load: false);
        d.ItemCount = id => id == 30000123 ? 700 : 0;
        d.OnMessageBox(null, 0, "onExtension");
        Assert.That(sentItem, Is.EqualTo(new IOutPacket[] { new HomeExtendRequest() }));
        d.ItemCount = _ => 1;
        d.OnMessageBox(null, 0, "onExtension");
        Assert.That(msgs[^1], Is.EqualTo("m43"));
    }

    [Test]
    [GameData]
    public void ContractAsksTheTermsThenSendsTheGroup()
    {
        // a home without a plot: the terms box, its yes sends RequestCube 2 with the group
        var (c, sent, msgs) = OpenPlot(Home(Now + 86400, 0, 0));
        Assert.That(c.OnCallback("OnContract", []), Is.True);
        Assert.That(msgs[^1], Is.EqualTo("terms 8 7fb 7fc"));
        c.OnMessageBox(null, 0, "terms,true");
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new HomeContractRequest(Group, 0) }));
        // no home at all: the model house window instead of a send
        int model = 0;
        var (d, sent2, _) = OpenPlot(null, load: false);
        d.OpenModelHouse = g => model = g;
        d.OnMessageBox(null, 0, "terms,true");
        Assert.That((model, sent2.Count), Is.EqualTo((Group, 0)));
    }

    [Test]
    public void ATrophyGroupNamesTheTrophyFirst()
    {
        var (c, _, msgs) = OpenPlot(Home(Now + 86400, 0, 0), Maps(trophy: 22100005), load: false);
        c.AchieveMaxGrade = id => id == 22100005 ? 3 : null;
        c.TaggedTitle = (id, grade, _) => $"[t]{id}/{grade}";
        c.Common = id => id == 0x7f6 ? "need {0}" : "c" + id.ToString("x");
        Assert.That(c.OnCallback("OnContract", []), Is.True);
        Assert.That(msgs[^1], Is.EqualTo("need [t]22100005/3"));
        c.AchieveCompleted = _ => true;
        c.OnCallback("OnContract", []);
        Assert.That(msgs[^1], Is.EqualTo("terms 8 7fb 7fc"));
    }

    [Test]
    public void TheRenameSendsOnlyAPassedName()
    {
        string error = null;
        var (c, sent, _) = OpenPlot(Home(Now), load: false);
        c.Checker = new Ms2.Formats.Text.BanTextChecker(f => f == "banWord.xml" ? "<ms2><key id=\"1\" name=\"bad\" /></ms2>" : null, k => "<" + k + ">");
        c.UpdateBoxError = e => error = e;
        Assert.That(c.OnMessageBox(null, 0, "changeHomeName,My nest"), Is.True);
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new HomeNameRequest("My nest") }));
        Assert.That(c.ChangeHomeName("bad"), Is.False);
        Assert.That(error, Is.Not.Empty);
        Assert.That(sent, Has.Count.EqualTo(1));
        // the split keeps empty parts: a typed name with a trailing or leading comma stays whole and its comma fails the check
        foreach (var tag in new[] { "changeHomeName,My nest,", "changeHomeName,,My nest" })
        {
            error = null;
            Assert.That(c.OnMessageBox(null, 0, tag), Is.True);
            Assert.That(error, Is.Not.Empty, tag);
        }
        Assert.That(sent, Has.Count.EqualTo(1));
    }

    [Test]
    [GameData]
    public void TheContractAnswerAndTheHomeInfoRunOnTheOpenWindow()
    {
        var (c, _, _) = OpenPlot(Home(Now + 86400));
        Assert.DoesNotThrow(c.OnContracted);
        Assert.DoesNotThrow(() => c.OnHomeInfo(true));
        c.Close();
        Assert.DoesNotThrow(c.OnContracted);                            // closed: nothing
    }

    /// <summary>UIObject::vfunc_47 (uirealestatedialog.cpp:210, :182; uirealestatesell.cpp:137, :111): both windows take the own pc's
    /// move and skill channels at the load and give them back at the close.</summary>
    [Test]
    [GameData]
    public void ThePlotAndSellWindowsHoldTheOwnPcUntilTheyClose()
    {
        Assert.That(KeyInput.Shared.MoveHeld, Is.False);
        var (c, _, _) = OpenPlot(Home(Now + 40L * 86400));
        Assert.That((c.KeysHeld, KeyInput.Shared.MoveHeld, KeyInput.WheelHeld), Is.EqualTo((true, true, true)));
        c.Close();
        Assert.That((c.KeysHeld, KeyInput.Shared.MoveHeld, KeyInput.WheelHeld), Is.EqualTo((false, false, false)));
        var sell = new RealEstateSellController
        {
            OwnInfo = () => Home(Now + 5L * 86400), Maps = () => Maps(), PlayerName = () => "Hero", ServerTime = () => Now,
            Common = id => "c" + id.ToString("x"), Send = _ => { }, ShowCommon = _ => { }, ShowBox = _ => { }, NextBox = () => { },
            CloseRealEstate = () => { }, OwnAccountId = () => 42,
        };
        Load(sell);
        Assert.That((sell.KeysHeld, KeyInput.Shared.MoveHeld, KeyInput.WheelHeld), Is.EqualTo((true, true, true)));
        sell.Close();
        Assert.That((sell.KeysHeld, KeyInput.Shared.MoveHeld, KeyInput.WheelHeld), Is.EqualTo((false, false, false)));
    }

    [Test]
    [GameData]
    public void SellConfirmsTheCharactersNameBeforeTheForfeit()
    {
        var sent = new List<IOutPacket>();
        var shown = new List<int>();
        var boxes = new List<MessageBoxData>();
        int plotClosed = 0;
        var c = new RealEstateSellController
        {
            OwnInfo = () => Home(Now + 5L * 86400), Maps = () => Maps(), PlayerName = () => "Hero", ServerTime = () => Now,
            Common = id => "c" + id.ToString("x"), Send = sent.Add, ShowCommon = shown.Add, ShowBox = boxes.Add, NextBox = () => { },
            CloseRealEstate = () => plotClosed++, OwnAccountId = () => 42,
        };
        Load(c);
        Assert.That(c.Host.Entity, Is.Not.Null);
        c.CubeOwner = () => 42;                                          // in the own house: box 0x7e6
        Assert.That(c.OnCallback("OnConfirm", []), Is.True);
        Assert.That(shown, Is.EqualTo(new[] { 0x7e6 }));
        c.CubeOwner = () => 0;
        Assert.That(c.OnCallback("OnConfirm", []), Is.True);
        Assert.That((boxes[^1].Type, boxes[^1].Extra), Is.EqualTo((10, RealEstateSellController.ConfirmTag)));
        Assert.That(c.OnMessageBox(null, 0, "confirmName,Villain"), Is.True);
        Assert.That(shown[^1], Is.EqualTo(0x7e5));
        Assert.That(c.OnMessageBox(null, 0, "confirmName,a,b"), Is.False);
        Assert.That(sent, Is.Empty);
        Assert.That(c.OnMessageBox(null, 0, "confirmName,Hero"), Is.True);
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new HomeForfeitRequest() }));
        Assert.That(c.Sold, Is.True);
        Assert.That(c.OnCallback("OnClose", []), Is.True);
        tick();
        Assert.That((plotClosed, c.IsClosed), Is.EqualTo((1, true)));
    }

    [Test]
    [GameData]
    public void TheDataHasTheExtendTables()
    {
        Setup();
        var t = new HousingExtendTable(packs);
        Assert.That(t.AreaCount, Is.GreaterThan(0));
        Assert.That(t.HeightCount, Is.GreaterThan(0));
    }

    [Test]
    [GameData]
    public void ResizeAsksBeforeEachResizeSend()
    {
        Setup();
        var real = new HousingExtendTable(packs);
        var sent = new List<IOutPacket>();
        var boxes = new List<MessageBoxData>();
        var notices = new List<string>();
        int area = 0, height = 0;
        for (int a = 1; a < 100 && area == 0; a++) if (real.NextArea(a) != null && real.PreviousArea(a) != null) area = a;
        for (int h = 1; h < 100 && height == 0; h++) if (real.NextHeight(h) != null && real.PreviousHeight(h) != null) height = h;
        Assert.That((area, height), Is.Not.EqualTo((0, 0)));
        bool shrink = false;
        var c = new HomeResizeDialogController
        {
            Area = () => area, Height = () => height, Table = () => real, FeatureEnabled = id => shrink && id == HomeResizeDialogController.ShrinkFeature,
            Common = id => "c" + id.ToString("x"), CommonByKey = k => k + " {0} {1} {2} {3}", Notice = notices.Add, Send = sent.Add, ShowBox = boxes.Add,
        };
        Load(c);
        Assert.That(c.Host.Entity, Is.Not.Null);
        Assert.That(System.Convert.ToDouble(c.Host.Get(c.Host.Entity, "y")), Is.EqualTo(34), "the window's top offset, DAT_1439f8cd4");
        Assert.That(c.OnCallback("OnShrinkArea", []), Is.True);         // feature 0xe4 off: nothing
        Assert.That(boxes, Is.Empty);
        shrink = true;
        c.Model.ContentShutdown = id => id == HomeResizeDialogController.ShrinkContent;
        c.OnCallback("OnShrinkArea", []);
        c.OnCallback("OnShrinkHeight", []);
        Assert.That((boxes.Count, sent.Count), Is.EqualTo((0, 0)), "shut down");
        Assert.That(notices, Is.EqualTo(new[] { "c2f7", "c2f7" }));
        notices.Clear();
        c.Model.ContentShutdown = null;
        foreach (var (cb, mode) in new[] { ("OnShrinkArea", HomeResizeRequest.AreaDown), ("OnShrinkHeight", HomeResizeRequest.HeightDown),
                                           ("OnExtensionArea", HomeResizeRequest.AreaUp), ("OnExtensionHeight", HomeResizeRequest.HeightUp) })
        {
            Assert.That(c.OnCallback(cb, []), Is.True, cb);
            Assert.That(boxes, Is.Not.Empty, cb);
            boxes[^1].Callback(1, boxes[^1]);                            // no: nothing sent
            boxes[^1].Callback(0, boxes[^1]);
            Assert.That(sent[^1], Is.EqualTo(new HomeResizeRequest(mode)), cb);
        }
        Assert.That(sent, Has.Count.EqualTo(4));
        c.Table = () => null;                                            // no next level: notices 0xcaa / 0xcab
        c.OnCallback("OnExtensionArea", []);
        c.OnCallback("OnExtensionHeight", []);
        Assert.That(notices, Is.EqualTo(new[] { "ccaa", "ccab" }));
        Assert.DoesNotThrow(c.Refresh);
    }
}
