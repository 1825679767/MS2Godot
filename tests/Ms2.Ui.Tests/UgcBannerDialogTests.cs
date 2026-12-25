using System.Numerics;
using System.Xml.Linq;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Behaviour tests for Item 1: FieldBannerTable (Table/banner.xml), UgcBannerObject / UgcBannerRegistry,
/// RegistUgcAction (action 0x10), UgcManager banner upload flow (kind 3), and UIUGCBannerDialog (0x4e70)
/// running its own ActionScript movie on both KMS and GMS2 data sets.
/// </summary>
[DataFixture]
public class UgcBannerDialogTests
{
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
        yield return DataSets.Name != "gms2" ? new TestCaseData("restore").SetName("Restore") : new TestCaseData("gms2").SetName("Gms2");
    }

    internal sealed class EmptyFiles : IUgcFiles
    {
        public IEnumerable<UgcFileEntry> List(string folder) => Array.Empty<UgcFileEntry>();
        public bool Exists(string path) => false;
        public long? WriteTime(string path) => null;
        public (int Width, int Height)? ImageSize(string path) => null;
        public int MakeThumbnail(string src, string dst, int size) => 0;
        public void DeleteFiles(string folder) { }
        public bool Copy(string src, string dst) => false;
        public byte[] Read(string path) => null;
        public void Delete(string path) { }
        public void OpenFolder(string folder) { }
        public void OpenInEditor(string path) { }
        public void PickImage(string dir, string filter, Action<string> picked) => picked("");
    }

    [Test]
    public void BannerRegistryAppliesFieldBannerVisibilityAndRegistUgcActionPollsNearest()
    {
        var reg = new UgcBannerRegistry();
        reg.Rebuild(new[]
        {
            new UgcBannerObject(10, "b1", new Vector3(100, 0, 0), initialVisible: true, defaultCollisionGroup: 1),
            new UgcBannerObject(20, "b2", new Vector3(50, 0, 0), initialVisible: false, defaultCollisionGroup: 2),
        });

        var opened = new List<uint>();
        var action = new RegistUgcActionState(reg)
        {
            OpenBanner = b => opened.Add(b.BannerId),
        };

        // Banner 20 is closer but invisible, so banner 10 wins
        Assert.That(action.Poll(Vector3.Zero, 225f), Is.True);
        Assert.That(action.Current?.BannerId, Is.EqualTo(10u));
        Assert.That(action.Use(), Is.True);
        Assert.That(opened.Single(), Is.EqualTo(10u));

        // Inbound FieldBanner mode 0 toggles banner 20 visible -> now banner 20 is closer and wins
        int changed = reg.Apply(new FieldBannerPacket(0, new[] { (20u, true) }));
        Assert.That(changed, Is.EqualTo(1));
        Assert.That(action.Poll(Vector3.Zero, 225f), Is.True);
        Assert.That(action.Current?.BannerId, Is.EqualTo(20u));

        // Outside distance clears selection
        Assert.That(action.Poll(new Vector3(500, 0, 0), 225f), Is.False);
        Assert.That(action.Current, Is.Null);
    }

    [Test]
    public void ActionKeyPollSelectsRegistUgcInAscendingClientKeyOrder()
    {
        // RegistUgc (0x10) yields to FunctionCube (0x01) and beats Portal (0x13) and None
        Assert.That(ActionKeyPoll.ApplyRegistUgc(ActionKeyTarget.None, registUgc: true), Is.EqualTo(ActionKeyTarget.RegistUgc));
        Assert.That(ActionKeyPoll.ApplyRegistUgc(ActionKeyTarget.None, registUgc: false), Is.EqualTo(ActionKeyTarget.None));
        Assert.That(ActionKeyPoll.ApplyRegistUgc(ActionKeyTarget.FunctionCube, registUgc: true), Is.EqualTo(ActionKeyTarget.FunctionCube));
        Assert.That(ActionKeyPoll.ApplyRegistUgc(ActionKeyTarget.Portal, registUgc: true), Is.EqualTo(ActionKeyTarget.RegistUgc));

        // the walk stops at the first action whose vfunc_1 is true (actionkeyobject.cpp:561-571): 0x10 is not polled when a
        // lower key won, so its banner pick and highlight stay as they were
        Assert.That(ActionKeyPoll.RegistUgcReached(ActionKeyTarget.FunctionCube), Is.False);
        Assert.That(ActionKeyPoll.RegistUgcReached(ActionKeyTarget.PullWeapon), Is.False);
        for (int code = 1; code < 0x10; code++)
            Assert.That(ActionKeyPoll.RegistUgcReached(ActionKeyTarget.Interact, code), Is.False, "interact code " + code);
        Assert.That(ActionKeyPoll.RegistUgcReached(ActionKeyTarget.Interact, 0x12), Is.True);
        Assert.That(ActionKeyPoll.RegistUgcReached(ActionKeyTarget.Portal), Is.True);
        Assert.That(ActionKeyPoll.RegistUgcReached(ActionKeyTarget.None), Is.True);
    }

    [Test]
    public void RegistUgcLeaveClearsTheHighlightAndVisibilityChangesAreRaised()
    {
        var reg = new UgcBannerRegistry();
        reg.Rebuild(new[] { new UgcBannerObject(10, "b1", new Vector3(100, 0, 0), initialVisible: true, defaultCollisionGroup: 1) });
        var lit = new List<(string, bool)>();
        var action = new RegistUgcActionState(reg) { Highlight = (id, on) => lit.Add((id, on)) };
        Assert.That(action.Poll(Vector3.Zero, 225f), Is.True);
        // RegistUgcAction::vfunc_3 (actionkeyobject.cpp:1756-1760): the highlight off and no banner
        action.Leave();
        Assert.That(lit, Is.EqualTo(new[] { ("b1", true), ("b1", false) }));
        Assert.That(action.Current, Is.Null);

        // FieldBanner mode 0 (worldservice_1.cpp:8595-8635) reaches the drawn side through VisibilityChanged
        var changed = new List<(string, bool, int)>();
        reg.VisibilityChanged += o => changed.Add((o.EntityId, o.Visible, o.CollisionGroup));
        reg.Apply(new FieldBannerPacket(0, new[] { (10u, false) }));
        Assert.That(changed, Is.EqualTo(new[] { ("b1", false, (int)UgcBannerObject.HiddenCollisionGroup) }));
    }

    /// <summary>FUN_141b36a60 (uiugcbannerdialog.cpp:803-808) pays with FUN_14036d710(99) (featuremanager.cpp:878-891): feature
    /// 99 counts only with feature 0x43 (RedMerat) on too, so 99 alone keeps the merat pay type 3 and its icon.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void BannerPayTypeNeedsTheRedMeratFeatureToo(string set)
    {
        var (packs, _) = Data();
        var tables = GameTables.Shared(packs, "en");
        var on = new HashSet<int>();
        var mgr = new UgcManager(new EmptyFiles(), tables) { FeatureEnabled = on.Contains };
        var dlg = new UgcBannerDialogController(mgr);

        on.Add(99);
        Assert.That(dlg.PayType(), Is.EqualTo(3), "feature 99 alone");
        Assert.That(mgr.FormatPrice(dlg.PayType(), 30), Does.Contain("export_common_icon_merat'"), "feature 99 alone");

        on.Add(Feature.RedMerat);
        Assert.That(dlg.PayType(), Is.EqualTo(10), "features 0x43 and 99");
        Assert.That(mgr.FormatPrice(dlg.PayType(), 30), Does.Contain("export_common_icon_rbmerat'"), "features 0x43 and 99");

        on.Remove(99);
        Assert.That(dlg.PayType(), Is.EqualTo(3), "feature 0x43 alone");
    }

    [Test]
    [NonParallelizable]   // sets the process-wide CMsTime zone
    public void UgcManagerBannerFlowBuildsTimeReserveRowsAndPreReserves()
    {
        var zone = Ms2.Net.MsTime.Save();
        try
        {
            // the rows read the hours in the server's zone (CMsTime), here KST
            Ms2.Net.MsTime.SetTimeZone(-32400, 0);
            UgcManagerBannerFlowRows();
        }
        finally { Ms2.Net.MsTime.Restore(zone); }
    }

    static void UgcManagerBannerFlowRows()
    {
        var bannerXml = XDocument.Parse("""
            <ms2>
              <banner id="101" field="20000062" ad="1" size="256" default="" webOpenURL="" admin="0" isManage="1" isVisible="1"
                      price="10,20,30,40,50,60,70,80,90,100,110,120,130,140,150,160,170,180,190,200,210,220,230,240" />
              <banner id="102" field="20000062" ad="0" size="256" default="" webOpenURL="" admin="0" isManage="1" isVisible="1"
                      price="0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0" />
            </ms2>
            """);
        var bannerTable = new FieldBannerTable(bannerXml);
        Assert.That(bannerTable.Count, Is.EqualTo(2));
        Assert.That(bannerTable.GetBanner(101)?.GetHourly(10), Is.EqualTo(110));

        var mgr = new UgcManager(new EmptyFiles(), GameTables.Empty)
        {
            HasLocalPlayer = () => true,
            InField = () => true,
            PlayerName = () => "Hero",
            ServerTime = () => new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.FromHours(9)).ToUnixTimeSeconds(),
        };

        // Apply loaded banner reservations (hour 14 confirmed, hour 15 pending)
        mgr.ApplyBannerPacket(new UgcReserveBannerList(101, new[]
        {
            new UgcReserveBannerEntry(2026120700014UL, "Alice", 1),
            new UgcReserveBannerEntry(2026120700015UL, "Bob", 0),
        }));

        // BuildTimeReserveRows: cutoff is 10 + 1 = 11 -> hours 0..10 past (3), 14 confirmed (2), 15 pending (4), 16 free & selected
        var rows = mgr.BuildTimeReserveRows(101, 20261207, new HashSet<int> { 16 });
        Assert.That(rows.Count, Is.EqualTo(24));
        Assert.That(rows[9]["state"], Is.EqualTo(3));
        Assert.That(rows[11]["state"], Is.EqualTo(0));
        Assert.That(rows[14]["state"], Is.EqualTo(2));
        Assert.That(rows[14]["name"], Is.EqualTo("Alice"));
        Assert.That(rows[15]["state"], Is.EqualTo(4));
        Assert.That(rows[16]["selected"], Is.EqualTo(1));
    }

    /// <summary>CUgcManager::SetReserveBannerState (@0x141888af0, ugcmanager_4.cpp:2462) only marks hours the banner
    /// holds; AddReserveBanner (@0x1418889d0, :2440) keeps the first entry of a key.</summary>
    [Test]
    public void ReserveConfirmMarksOnlyListedHoursAndFirstEntryOfAKeyStays()
    {
        var mgr = new UgcManager(new EmptyFiles(), GameTables.Empty);
        ulong h14 = UgcReserveDate.PackKey(20261207, 14), h15 = UgcReserveDate.PackKey(20261207, 15);
        mgr.ApplyBannerPacket(new UgcReserveBannerList(101, new[]
        {
            new UgcReserveBannerEntry(h14, "Alice", 0),
            new UgcReserveBannerEntry(h14, "Bob", 1),
        }));
        var hours = mgr.GetReserveBannerHours(101, 20261207);
        Assert.That(hours[14], Is.EqualTo(("Alice", (byte)0)), "the first entry of a key stays");

        mgr.ReserveChanged = false;
        mgr.ApplyBannerPacket(new UgcReserveBannersConfirmed(101, new[] { h14, h15 }));
        hours = mgr.GetReserveBannerHours(101, 20261207);
        Assert.That(hours[14], Is.EqualTo(("Alice", (byte)1)), "a held hour is confirmed");
        Assert.That(hours.ContainsKey(15), Is.False, "a confirm never adds an hour the banner does not hold");
        Assert.That(mgr.ReserveChanged, Is.True);

        mgr.ReserveChanged = false;
        mgr.ApplyBannerPacket(new UgcReserveBannersConfirmed(102, new[] { h14 }));
        Assert.That(mgr.GetReserveBannerHours(102, 20261207), Is.Empty);
        Assert.That(mgr.ReserveChanged, Is.False, "a banner with no list is left alone");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void FieldBannerTableAndBannerDialogMovieWorkOnRealGameData(string set)
    {
        var (packs, src) = Data();
        var tables = GameTables.Shared(packs, "en");
        Assert.That(tables.FieldBanners.Count, Is.GreaterThan(0), "Table/banner.xml must load banners on " + set);

        var firstAd = tables.FieldBanners.All.FirstOrDefault(b => b.Ad == 1);
        Assert.That(firstAd, Is.Not.Null, "expected at least one ad banner in banner.xml on " + set);

        var boxes = new List<int>();
        var reserves = new List<UgcBannerReserveRequest>();
        var toggled = new List<int>();
        var mgr = new UgcManager(new EmptyFiles(), tables)
        {
            HasLocalPlayer = () => true,
            InField = () => true,
            PlayerName = () => "Tester",
            CanPay = (_, _) => true,
            Box = (id, _, _) => boxes.Add(id),
            ToggleDialog = toggled.Add,
            SendBannerReserve = reserves.Add,
            ServerTime = () => new DateTimeOffset(2026, 12, 7, 8, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(),
        };

        Assert.That(mgr.OpenBannerUpload(firstAd!.Id, firstAd.Field, playerLevel: 50), Is.True);
        Assert.That(toggled, Contains.Item(UgcManager.BannerDialogId));
        var dlg = new UgcBannerDialogController(mgr);

        var model = new UiModel(tables) { HasLocalPlayer = true };
        var (rt, p) = src.Open(dlg.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, dlg, model);
        Assert.That(host.Load(), Is.True, dlg.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        Assert.That(dlg.BannerId, Is.EqualTo(firstAd.Id));

        // Picking hours updates total price; uploading with no image triggers box 0x2e0
        Assert.That(dlg.OnCallback("onTimeReserve", new object[] { 12, true }), Is.True);
        Assert.That(dlg.PickedHours, Contains.Item(12));
        Assert.That(dlg.TotalPrice(), Is.EqualTo(firstAd.GetHourly(12)));
        // GitHub issue #140: SetPriceText (uiugcbannerdialog.cpp:766-774) puts FUN_1418fec00(pay type 3, price, false) in
        // m_labelMeso, the number with the merat icon (s_common_payment, uicommon.cpp:912-922)
        Assert.That(dlg.PayType(), Is.EqualTo(3));
        string fee = Ms2.Avm2.Rt.ToString(host.Get(host.Get(host.Entity, "m_labelMeso"), "htmlText"));
        Assert.That(fee, Does.Contain("export_common_icon_merat"), "the fee label: " + fee);

        // ReserveBannerHours sends UgcBannerReserveRequest (mode 0x13)
        Assert.That(mgr.ReserveBannerHours(new[] { 12, 13 }, 20261207), Is.True);
        Assert.That(reserves.Count, Is.EqualTo(1));
        Assert.That((reserves[0].BannerId, reserves[0].Date), Is.EqualTo((firstAd.Id, 20261207)));
        Assert.That(reserves[0].Hours, Is.EquivalentTo(new[] { 12, 13 }));

        Assert.That(dlg.UploadFile(-1), Is.False);
        Assert.That(boxes, Contains.Item(0x2e0));

        // Moving day offset clears picked hours and refreshes reserve list
        Assert.That(dlg.OnCallback("onDateOffset", new object[] { 1 }), Is.True);
        Assert.That(dlg.DayOffset, Is.EqualTo(1));
        Assert.That(dlg.PickedHours, Is.Empty);

        // Tooltip for time reserve slot returns formatted text
        var tip = dlg.GetTooltip(new object[] { "m_timeSlot12" });
        Assert.That(tip, Is.Not.Null);
        // uiugcbannerdialog.cpp:472-475: the hour tooltip is 0x9b6 of the same FUN_1418fec00 price, with the merat icon
        string tipText = (string)((AsTooltip)tip!)["text"];
        Assert.That(tipText, Does.Contain("export_common_icon_merat"), "the hour tooltip: " + tipText);
    }

    /// <summary>Lists one 256x256 image in the banner folder.</summary>
    sealed class OneImageFiles : IUgcFiles
    {
        public static readonly string Path = UgcManager.FolderOf(UgcManager.BannerKind) + "\\banner.png";
        public IEnumerable<UgcFileEntry> List(string folder) =>
            folder == UgcManager.FolderOf(UgcManager.BannerKind) ? new[] { new UgcFileEntry("banner.png", 1, 1, false) } : Array.Empty<UgcFileEntry>();
        public bool Exists(string path) => path == Path;
        public long? WriteTime(string path) => path == Path ? 1 : null;
        public (int Width, int Height)? ImageSize(string path) => path == Path ? (256, 256) : null;
        public int MakeThumbnail(string src, string dst, int size) => 0;
        public void DeleteFiles(string folder) { }
        public bool Copy(string src, string dst) => false;
        public byte[] Read(string path) => null;
        public void Delete(string path) { }
        public void OpenFolder(string folder) { }
        public void OpenInEditor(string path) { }
        public void PickImage(string dir, string filter, Action<string> picked) => picked("");
    }

    static FieldBannerTable TestBanners() => new(XDocument.Parse("""
        <ms2>
          <banner id="101" field="2000062" ad="1" size="256" default="" webOpenURL="" admin="0" isManage="1" isVisible="1"
                  price="10,20,30,40,50,60,70,80,90,100,110,120,130,140,150,160,170,180,190,200,210,220,230,240" />
          <banner id="102" field="2000062" ad="0" size="256" default="" webOpenURL="" admin="0" isManage="1" isVisible="1"
                  price="110,110,110,110,110,110,110,110,110,110,110,110,110,110,110,110,110,110,110,110,110,110,110,110" />
        </ms2>
        """));

    /// <summary>GitHub issue #137: FUN_14088e170 takes the date parts from CMsTime (GetLocalTm, mstime.cpp:238), the zone the
    /// server gave, never the PC's zone; the same instant gives the same parts on every PC.</summary>
    [Test]
    [NonParallelizable]   // sets the process-wide CMsTime zone
    public void BannerDatePartsUseTheServerZoneNotThePcZone()
    {
        var zone = Ms2.Net.MsTime.Save();
        try
        {
            long t = new DateTimeOffset(2026, 12, 7, 20, 30, 0, TimeSpan.Zero).ToUnixTimeSeconds();
            Ms2.Net.MsTime.SetTimeZone(-32400, 0);   // KST: 2026-12-08 05:30, a Tuesday
            var kst = UgcReserveDate.FromUnixSeconds(t, 0);
            Assert.That((kst.Date, kst.Hour, kst.Minute, kst.DayOfWeek), Is.EqualTo((20261208, 5, 30, 2)));
            Assert.That(UgcReserveDate.FromUnixSeconds(t, 1).Hour, Is.EqualTo(6), "the hour offset (check time) moves the parts");
            Ms2.Net.MsTime.SetTimeZone(21600, 0);    // CST: 2026-12-07 14:30, a Monday
            var cst = UgcReserveDate.FromUnixSeconds(t, 0);
            Assert.That((cst.Date, cst.Hour, cst.DayOfWeek), Is.EqualTo((20261207, 14, 1)));
            Ms2.Net.MsTime.SetTimeZone(0, 0);        // UTC
            var utc = UgcReserveDate.FromUnixSeconds(t, 0);
            Assert.That((utc.Date, utc.Hour), Is.EqualTo((20261207, 20)));
            Assert.That(UgcReserveDate.FromUnixSeconds(0, 0), Is.EqualTo(default(UgcReserveDate)), "no time, no parts");
        }
        finally { Ms2.Net.MsTime.Restore(zone); }
    }

    /// <summary>GitHub issue #137: the dialog's day and the hours of the 0x13 request are in the server's zone, so the server
    /// (which reads them in the zone it gave) keeps every picked hour and the 0x14 answer has as many reserves as were
    /// picked (FUN_141b35540, uiugcbannerdialog.cpp:508: else 0x2b, "image registration failed. code = 43").</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    [NonParallelizable]   // sets the process-wide CMsTime zone
    public void BannerDialogReservesTheServerZoneDayAndHours(string set)
    {
        var zone = Ms2.Net.MsTime.Save();
        try
        {
            Ms2.Net.MsTime.SetTimeZone(-32400, 0);
            var (packs, src) = Data();
            var tables = GameTables.Shared(packs, "en");
            tables.UseFieldBanners(TestBanners());
            var reserves = new List<UgcBannerReserveRequest>();
            var sent = new List<UgcUploadCtrl>();
            var mgr = new UgcManager(new OneImageFiles(), tables)
            {
                BannerPreview = (_, _) => true,
                HasLocalPlayer = () => true,
                InField = () => true,
                PlayerName = () => "Hero",
                CanPay = (_, _) => true,
                Box = (_, _, _) => { },
                SendBannerReserve = reserves.Add,
                SendUpload = sent.Add,
                Post = (_, _) => true,
                // 2026-12-07 20:00 UTC = 2026-12-08 05:00 KST
                ServerTime = () => new DateTimeOffset(2026, 12, 7, 20, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(),
            };
            Assert.That(mgr.OpenBannerUpload(101, 2000062, playerLevel: 50), Is.True);
            mgr.DialogOpen = id => id == UgcManager.BannerDialogId;
            var dlg = new UgcBannerDialogController(mgr);
            mgr.BannerDialog = () => dlg;
            var (rt, p) = src.Open(dlg.Movie, x => x.Budget = 40_000_000);
            p.StageW = 1280; p.StageH = 720;
            var host = new UiHost(p, dlg, new UiModel(tables) { HasLocalPlayer = true });
            Assert.That(host.Load(), Is.True, dlg.Movie + " load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 30; i++) p.Tick();

            // the rows of the server's day: the check time cutoff is KST 05:00 + UgcBannerCheckTime
            int cutoff = 5 + tables.UgcBannerCheckTime;
            var rows = mgr.BuildTimeReserveRows(101, 20261208, new HashSet<int>());
            Assert.That(rows[cutoff - 1]["state"], Is.EqualTo(3), "an hour before the cutoff is past on " + set);
            Assert.That(rows[cutoff]["state"], Is.EqualTo(0), "the cutoff hour is free on " + set);

            mgr.RefreshLocalFiles(UgcManager.BannerKind);
            Assert.That(dlg.PreviewFile(0), Is.True, "the listed image previews on " + set);
            Assert.That(dlg.OnCallback("onTimeReserve", new object[] { cutoff, true }), Is.True);
            Assert.That(dlg.UploadFile(0), Is.True);
            Assert.That(dlg.OnMessageBox(null, 0, "terms,true"), Is.True);
            Assert.That(reserves.Count, Is.EqualTo(1));
            Assert.That(reserves[0].Date, Is.EqualTo(20261208), "the server zone's day, not the PC's");
            Assert.That(reserves[0].Hours, Is.EqualTo(new[] { cutoff }));
        }
        finally { Ms2.Net.MsTime.Restore(zone); }
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void BannerDialogRefusesASecondUploadWhileTheReserveIsOutAndReadsOneDigitSlots(string set)
    {
        var (packs, src) = Data();
        var tables = GameTables.Shared(packs, "en");
        tables.UseFieldBanners(TestBanners());
        var reserves = new List<UgcBannerReserveRequest>();
        var sent = new List<UgcUploadCtrl>();
        var posted = 0;
        var mgr = new UgcManager(new OneImageFiles(), tables)
        {
            BannerPreview = (_, _) => true,
            HasLocalPlayer = () => true,
            InField = () => true,
            CanPay = (_, _) => true,
            Box = (_, _, _) => { },
            SendBannerReserve = reserves.Add,
            SendUpload = sent.Add,
            Post = (_, _) => { posted++; return true; },
            ServerTime = () => new DateTimeOffset(2026, 12, 7, 8, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(),
        };
        Assert.That(mgr.OpenBannerUpload(101, 2000062, playerLevel: 50), Is.True);
        mgr.DialogOpen = id => id == UgcManager.BannerDialogId;
        var dlg = new UgcBannerDialogController(mgr);
        mgr.BannerDialog = () => dlg;

        var (rt, p) = src.Open(dlg.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, dlg, new UiModel(tables) { HasLocalPlayer = true });
        Assert.That(host.Load(), Is.True, dlg.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();

        mgr.RefreshLocalFiles(UgcManager.BannerKind);
        Assert.That(dlg.PreviewFile(0), Is.True, "the listed image previews on " + set);
        Assert.That(dlg.OnCallback("onTimeReserve", new object[] { 12, true }), Is.True);

        // UploadFile (uiugcbannerdialog.cpp:613-644) shows the terms; agreeing sends mode 0x13 (OnMessage :311-313)
        Assert.That(dlg.UploadFile(0), Is.True);
        Assert.That(dlg.OnMessageBox(null, 0, "terms,true"), Is.True);
        Assert.That(reserves.Count, Is.EqualTo(1));
        // a second click while the 0x14 answer is out sends nothing more
        Assert.That(dlg.UploadFile(0), Is.False);
        Assert.That(reserves.Count, Is.EqualTo(1));

        // the 0x14 answer: the slots kept on the viewer and the server-first start (SendUGCMode1), nothing posted yet
        var slot = new UgcBannerReserveSlot(1, 0, 101, reserves[0].Date, 12, 0);
        Assert.That(mgr.OnBannerPreReserve(new UgcBannerPreReserve(101, new[] { slot })), Is.EqualTo(0));
        Assert.That(sent.Count, Is.EqualTo(1));
        Assert.That(((BannerUploadViewer)sent[0].Viewer).Reserves, Is.EqualTo(new[] { slot }));
        Assert.That(posted, Is.EqualTo(0));

        // atoi(strType.Mid(10, 2)) reads "m_timeSlot5" as hour 5
        Assert.That(dlg.GetTooltip(new object[] { "m_timeSlot5" }), Is.Not.Null);
        Assert.That(dlg.GetTooltip(new object[] { "m_timeSlot05" }), Is.Not.Null);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ImageUploadDialogChecksTheBannerPriceAgainstTheMesos(string set)
    {
        var (packs, src) = Data();
        var tables = GameTables.Shared(packs, "en");
        tables.UseFieldBanners(TestBanners());
        var boxes = new List<int>();
        var mgr = new UgcManager(new OneImageFiles(), tables)
        {
            BannerPreview = (_, _) => true,
            HasLocalPlayer = () => true,
            InField = () => true,
            Box = (id, _, _) => boxes.Add(id),
            ServerTime = () => new DateTimeOffset(2026, 12, 7, 8, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(),
        };
        Assert.That(mgr.OpenBannerUpload(102, 2000062, playerLevel: 50), Is.True);
        Assert.That(mgr.Current.Dialog, Is.EqualTo(UgcManager.UploadDialogId));
        var dlg = new UgcImageUploadController(mgr) { Money = () => 50 };

        var (rt, p) = src.Open(dlg.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, dlg, new UiModel(tables) { HasLocalPlayer = true });
        Assert.That(host.Load(), Is.True, dlg.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        Assert.That(dlg.IsClosed, Is.False, "the image upload dialog takes the banner kind on " + set);
        Assert.That(dlg.OpenKind, Is.EqualTo(UgcManager.BannerKind));

        // UploadFile kind 3 (uiugcimageuploaddialog.cpp:425-433): the hourly price over the mesos is box 0x34
        Assert.That(dlg.OnCallback("onupload", new object[] { 0 }), Is.True);
        Assert.That(boxes, Is.EqualTo(new[] { 0x34 }));
    }

    /// <summary>IsUploadKind (@0x141b3a780, uiugcimageuploaddialog.cpp:353-361) takes kind 8 with a guild poster viewer: the
    /// dialog the poster's OpenGuildPosterUpload opens stays up with changeOpenType(8).</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ImageUploadDialogTakesTheGuildPosterKind(string set)
    {
        var (packs, src) = Data();
        var tables = GameTables.Shared(packs, "en");
        var mgr = new UgcManager(new OneImageFiles(), tables) { HasLocalPlayer = () => true, InField = () => true, GuildId = () => 77 };
        mgr.OpenGuildPosterUpload("poster_a", 3);
        Assert.That(mgr.Current?.Kind, Is.EqualTo(UgcManager.GuildPosterKind));
        var dlg = new UgcImageUploadController(mgr);

        var (rt, p) = src.Open(dlg.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, dlg, new UiModel(tables) { HasLocalPlayer = true });
        Assert.That(host.Load(), Is.True, dlg.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        Assert.That(dlg.IsClosed, Is.False, "the image upload dialog takes the guild poster kind on " + set);
        Assert.That(dlg.OpenKind, Is.EqualTo(UgcManager.GuildPosterKind));
    }
}
