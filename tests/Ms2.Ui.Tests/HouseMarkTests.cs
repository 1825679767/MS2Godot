using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UIHouseMark (uihousemark.cpp, UI 0x4e88): the sale post marks and the plot window they open (FUN_14198c410 /
/// FUN_14198c5a0), the show test (UpdateScreenPosition @0x14198b340), the gauge (UpdateSaleState @0x14198b5b0), the icon and
/// popup states (FUN_1410c8670, UpdateAddress @0x14198b970, FUN_1410c7ce0) and the movie on the restored data (MS2_DATA) and
/// the GMS2 data (MS2_GMS2_DATA).
/// </summary>
[DataFixture]
public class HouseMarkTests
{
    static readonly Vec3 Pc = new(0, 0, 1000);

    [Test]
    public void AMarkAboveHidesPastClippingUpAndBelowPastClippingDown()
    {
        Assert.That(HouseMarkController.Shown(Pc, new Vec3(0, 0, 2500), 1500, 200, 2000), Is.True);
        Assert.That(HouseMarkController.Shown(Pc, new Vec3(0, 0, 2501), 1500, 200, 2000), Is.False);
        Assert.That(HouseMarkController.Shown(Pc, new Vec3(0, 0, 800), 1500, 200, 2000), Is.True);
        Assert.That(HouseMarkController.Shown(Pc, new Vec3(0, 0, 799), 1500, 200, 2000), Is.False);
    }

    [Test]
    public void AMarkPastShowDistanceHides()
    {
        Assert.That(HouseMarkController.Shown(Pc, new Vec3(1200, 1600, 1000), 1500, 200, 2000), Is.True);
        Assert.That(HouseMarkController.Shown(Pc, new Vec3(1200, 1601, 1000), 1500, 200, 2000), Is.False);
    }

    [Test]
    public void TheGaugeIsTheRemainingShareClampedToOneAndAHundred()
    {
        Assert.That(HouseMarkController.WaitingProgress(1000, 0, 5000), Is.EqualTo(100));
        Assert.That(HouseMarkController.WaitingProgress(1000, 200, 1050), Is.EqualTo(75));
        Assert.That(HouseMarkController.WaitingProgress(1000, 200, 1199), Is.EqualTo(1));
        Assert.That(HouseMarkController.WaitingProgress(1000, 200, 5000), Is.EqualTo(1));
        Assert.That(HouseMarkController.WaitingProgress(1000, 200, 900), Is.EqualTo(100));
    }

    [Test]
    public void TheIconStateFollowsTheOwnerTheOwnHomeAndTheSale()
    {
        Assert.That(HouseMarkController.IconStateOf(true, true, false, null), Is.EqualTo(2));
        Assert.That(HouseMarkController.IconStateOf(true, false, true, 4), Is.EqualTo(3));
        Assert.That(HouseMarkController.IconStateOf(false, false, false, null), Is.EqualTo(0));
        Assert.That(HouseMarkController.IconStateOf(false, false, true, null), Is.EqualTo(2));
        Assert.That(HouseMarkController.IconStateOf(false, false, true, 4), Is.EqualTo(1));
        Assert.That(HouseMarkController.IconStateOf(false, false, false, 1), Is.EqualTo(0));
        Assert.That(new[] { 0, 1, 2, 3, 4, 5 }.Select(HouseMarkController.IconTypeName),
            Is.EqualTo(new[] { "sale", "waiting", "myhouse", "open", "closed", "" }));
    }

    [Test]
    public void TheAddressStateAndTextFollowTheOwner()
    {
        Assert.That(HouseMarkController.AddressStateOf(false, false, true), Is.EqualTo(0));
        Assert.That(HouseMarkController.AddressStateOf(true, true, true), Is.EqualTo(1));
        Assert.That(HouseMarkController.AddressStateOf(true, false, true), Is.EqualTo(2));
        Assert.That(HouseMarkController.AddressStateOf(true, false, false), Is.EqualTo(3));
        string C(int id) => "c" + id.ToString("x");
        Assert.That(HouseMarkController.AddressText(true, 4, false, C), Is.EqualTo(""));
        Assert.That(HouseMarkController.AddressText(false, null, true, C), Is.EqualTo("c7e7"));
        Assert.That(HouseMarkController.AddressText(false, 4, true, C), Is.EqualTo("c7e8"));
        Assert.That(HouseMarkController.AddressText(false, 4, false, C), Is.EqualTo("c7e9"));
    }

    [Test]
    public void ASaleIconOnJpAsksTheTermsFirstElseTheClickTogglesThePlotWindow()
    {
        int toggled = -1, boxes = 0;
        var c = new HouseMarkController { Region = () => 1, ToggleContract = g => toggled = g };
        c.TermsBox = (text, title, ok) => { boxes++; Assert.That(text, Is.EqualTo("$s_msgbox_ugc_turms_content")); ok(); };
        var m = new HouseMarkController.Mark { Group = 7, IconType = 0 };
        c.Click(m);
        Assert.That((boxes, toggled), Is.EqualTo((1, 7)));
        c.Region = () => 0;
        toggled = -1;
        c.Click(m);
        Assert.That((boxes, toggled), Is.EqualTo((1, 7)), "KMS / GMS2: no terms box");
        c.Region = () => 1;
        c.ContractOpen = () => true;
        c.Click(m);
        Assert.That(boxes, Is.EqualTo(1), "an open plot window closes without the box");
    }

    // ---- the movie ------------------------------------------------------------------------------------------------------------

    static readonly PerDataSet<(PackSet, MovieSource)> dataBySet = new();

    static (PackSet, MovieSource) Data()
    {
        if (dataBySet.Value.Item1 == null)
        {
            var p = TestData.Packs(DataSets.Dir());
            dataBySet.Value = (p, TestData.Movies(p));
        }
        return dataBySet.Value;
    }

    static IEnumerable<TestCaseData> Sets()
    {
        yield return DataSets.Name == "kms" ? new TestCaseData("restore").SetName("Restore") : new TestCaseData("gms2").SetName("Gms2");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void AMarkMadeBeforeTheLoadIsPlacedAndItsButtonOpensThePlotWindow(string set)
    {
        var (packs, src) = Data();
        long tick = 0;
        int toggled = -1;
        var sounds = new List<string>();
        var c = new HouseMarkController
        {
            TickMs = () => tick,
            ServerTime = () => 1050,
            SaleWaitingTime = 200,
            PcPosition = () => Pc,
            Project = _ => (320f, 200f),
            IconState = _ => (1, 0),
            SaleState = _ => (4, 1000),
            Address = _ => new HouseMarkController.AddressArgs(0, "Map", "", "1,000", "", "For sale"),
            ToggleContract = g => toggled = g,
            PlaySound = sounds.Add,
        };
        c.Add(5, new Vec3(300, 0, 1000), true);           // past HouseMarkPopupDistance: only the roll over opens it
        Assert.That((c.PendingCount, c.Marks.Count), Is.EqualTo((1, 0)), "pending until the movie is loaded");
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        Assert.That(h.Has(h.Entity, "createEntity"), Is.True);
        c.Tick();
        Assert.That((c.PendingCount, c.Marks.Count), Is.EqualTo((0, 1)), "one pending mark made per frame");
        var m = c.Marks[5];
        Assert.That(m.Clip, Is.Not.Null, "createEntity gives the clip");
        Assert.That(m.Button, Is.Not.Null, "m_btn");
        foreach (string f in new[] { "setIconType", "setWaitingProgress", "setAddress", "showPopup" })
            Assert.That(h.Has(m.Clip, f), Is.True, f);
        c.Tick();
        Assert.That((m.Visible, m.X, m.Y), Is.EqualTo((true, 320f, 200f)));
        Assert.That((m.LastIcon, m.WaitingProgress), Is.EqualTo(("waiting", 75)));
        Assert.That(Rt.ToNumber(h.Get(m.Clip, "x")), Is.EqualTo(320));
        h.Invoke(m.Button, "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.Event"), new object[] { "rollOver" }));
        Assert.That((m.Popup, m.LastAddress?.Address), Is.EqualTo((true, "For sale")));
        Assert.That(sounds, Is.EqualTo(new[] { "System_HouseIcon" }));
        h.Invoke(m.Button, "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.Event"), new object[] { "rollOut" }));
        Assert.That(m.Popup, Is.False);
        h.Invoke(m.Button, "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.Event"), new object[] { "buttonClick" }));
        Assert.That(toggled, Is.EqualTo(5));
        c.Clear();
        Assert.That(c.Marks, Is.Empty);
        for (int i = 0; i < 5; i++) p.Tick();
        Assert.That(rt.Errors, Is.Empty, string.Join("; ", rt.Errors));
    }

    /// <summary>
    /// #130: CubeMapInformationService::OnTick's FUN_1410c93c0 (cubemapinformationservice_3.cpp:3366-3402). Without a held
    /// post the nearest sale post of the field within HouseMarkPopupDistance (3D, FUN_1410bb610 mask 5: owned and unowned)
    /// opens its mark's popup and is held; a held post closes its popup once the pc is HouseMarkPopupDistance or more away
    /// in the plane, and a nearer post does not take over while one is held. Range 200 = the client default (data 160).
    /// </summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void StandingNearAPlotOpensItsPopupAndLeavingClosesIt(string set)
    {
        var (packs, src) = Data();
        var pc = new Vec3(0, 0, 1000);
        var sounds = new List<string>();
        var c = new HouseMarkController
        {
            TickMs = () => 0,
            PcPosition = () => pc,
            Project = _ => (320f, 200f),
            IconState = g => (g == 2 ? 3 : 0, 0),       // group 2 owned by someone else: mask 5 takes it too
            Address = _ => new HouseMarkController.AddressArgs(0, "Map", "", "1,000", "", "For sale"),
            PlaySound = sounds.Add,
        };
        c.Add(1, new Vec3(1000, 0, 1000), false);
        c.Add(2, new Vec3(0, 1000, 1000), false);
        c.Add(3, new Vec3(1000, 300, 1000), false);
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        for (int i = 0; i < 3; i++) c.Tick();
        var (m1, m2, m3) = (c.Marks[1], c.Marks[2], c.Marks[3]);
        Assert.That((m1.Popup, m2.Popup, m3.Popup), Is.EqualTo((false, false, false)), "nothing within the range");

        pc = new Vec3(1000, 140, 1100);                 // 3D 172 from post 1, 188 from post 3: the nearest
        c.Tick();
        Assert.That((m1.Popup, m2.Popup, m3.Popup, m1.LastAddress?.Address), Is.EqualTo((true, false, false, "For sale")),
            "near post 1: its popup");
        Assert.That(sounds, Is.EqualTo(new[] { "System_HouseIcon" }));
        c.Tick();
        Assert.That(sounds.Count, Is.EqualTo(1), "held: not opened again");

        pc = new Vec3(1000, 199, 1000);                 // planar 199 from post 1: still held, post 3 (101) not taken
        c.Tick();
        Assert.That((m1.Popup, m3.Popup), Is.EqualTo((true, false)), "held: a nearer post does not take over");
        pc = new Vec3(1000, 200, 1000);                 // planar 200: closed, released
        c.Tick();
        Assert.That((m1.Popup, m3.Popup), Is.EqualTo((false, false)), "left the range: closed (the release tick opens none)");
        c.Tick();
        Assert.That(m3.Popup, Is.True, "then the nearest post within the range");

        pc = new Vec3(10, 990, 1000);                   // owned post 2: post 3 released first
        c.Tick();
        Assert.That(m3.Popup, Is.False);
        c.Tick();
        Assert.That((m1.Popup, m2.Popup), Is.EqualTo((false, true)), "an owned plot opens the same");

        pc = new Vec3(0, 0, 1000);
        c.Tick();
        pc = new Vec3(0, 900, 1260);                    // planar 100 but 3D 277: not opened (the open test is 3D)
        c.Tick();
        Assert.That(m2.Popup, Is.False, "open needs the 3D distance");
        c.Clear();
        Assert.That(rt.Errors, Is.Empty, string.Join("; ", rt.Errors));
    }
}
