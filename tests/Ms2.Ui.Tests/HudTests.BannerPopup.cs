using System.Numerics;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class HudTests
{
    [Test]
    [GameData]
    public void WallPosterBannerPopupShowsReportOnlyIgnoresOwnBannerAndBuildsWallPosterReport()
    {
        // PopUpMenuForBanner (@0x141a8b020, uipartydialog.cpp:3814-3827) -> UIPopUpMenu::FUN_141a7ff60 (@0x141a7ff60,
        // :2255-2277) -> UIPopUpMenu::ReportUser (@0x141a85760, :3285-3303) -> CClientPlatformBase::vfunc_48 case 2
        // (ms2clientplatformbase.cpp:380-382) -> UIReportDialog::FUN_141ab9a10 (uireportdialog.cpp:284-292).
        var m = Model();
        var ugc = ShownBanners(new UgcManager(null, m.Tables));
        var banner = new UgcRegistBanner(
            Type: 1,
            AccountId: 10001,
            CharacterId: 20001,
            CharacterName: "BannerOwner",
            UploadUid: 77001,
            UploadName: "banner/ms2/01/10010/17.m2u",
            UploadPath: "banner/ms2/01/10010/17.m2u",
            BannerId: 10010,
            Reserves: Array.Empty<UgcBannerReserveSlot>(),
            Url: "http://example.invalid/banner/17.m2u");
        ugc.ApplyBannerPacket(new UgcBannerRegistration(10010, banner));
        Assert.That(ugc.GetRegisteredBanner(10010), Is.EqualTo(banner));
        Assert.That(ugc.GetRegisteredBanner(99999), Is.Null);

        var c = new PopupMenuController
        {
            SelfCharacterId = 30001,
            ProfileImagePath = (_, _) => "",
            PlayerInField = _ => true,
            WorldToMovie = w => (w.X, w.Y),
            MenuHeightOffset = () => 0,
        };
        var h = Load(c, m);
        var otherSelf = new PlayerState { Name = "VisitorChar" };
        var ownerSelf = new PlayerState { Name = "BannerOwner" };

        // Null banner or null local player opens nothing
        Assert.That(c.OpenForBanner(200, 150, 10010, null, otherSelf), Is.False);
        Assert.That(c.IsClosed, Is.True);
        Assert.That(c.OpenForBanner(200, 150, 10010, banner, null), Is.False);
        Assert.That(c.IsClosed, Is.True);

        // Own banner is ignored (pMe->vfunc_77() == strName, :2264-2265)
        Assert.That(c.OpenForBanner(200, 150, 10010, banner, ownerSelf), Is.False);
        Assert.That(c.IsClosed, Is.True);

        // Another player's banner opens with Report (0x1f5) only and records banner fields
        Assert.That(c.OpenForBanner(200, 150, 10010, banner, otherSelf), Is.True);
        Assert.That(c.IsClosed, Is.False);
        Assert.That(c.Items, Is.EqualTo(new[] { PopupMenuController.Report }));
        Assert.That(c.MenuKind, Is.EqualTo(PopupMenuController.BannerMenuKind));
        Assert.That(c.BannerUploadUid, Is.EqualTo(77001));
        Assert.That(c.BannerIndex, Is.EqualTo(10010));
        Assert.That(c.BannerUrl, Is.EqualTo(banner.Url));

        // Clicking Report raises ItemClicked(Report) and BuildReport yields case-2 WallPoster report
        UserReportData built = null;
        c.ItemClicked += (id, _) => { if (id == PopupMenuController.Report) built = c.BuildReport(); };
        c.OnCallback("MenuItemClick", new object[] { (uint)PopupMenuController.Report });
        Assert.That(built, Is.Not.Null);
        Assert.That(built.Type, Is.EqualTo(UserReportData.TypeWallPoster));
        Assert.That(built.Id, Is.EqualTo(77001));
        Assert.That(built.Arg1, Is.EqualTo(10010));
        Assert.That(built.Url, Is.EqualTo(banner.UploadName));
        Assert.That(built.Target, Is.EqualTo("BannerOwner"));

        // ReportDialogController accepts the wall poster report, loads uireportdialog, and sends ReportKind.WallPoster
        var sent = new List<IOutPacket>();
        var boxes = new List<MessageBoxData>();
        var rep = new ReportDialogController { Common = m.Tables.Common, Send = sent.Add, ShowBox = boxes.Add };
        Assert.That(rep.ApplyReport(built), Is.True);
        var rh = Load(rep, m);
        Assert.That(rep.Mode, Is.EqualTo("OnSelectWallPoster"));
        Assert.That(rep.Target, Is.EqualTo("BannerOwner"));
        Assert.That(rep.OnCallback("onReport", new object[] { "OnSelectWallPoster", 1, "inappropriate poster", true, false, false, false, false }), Is.True);
        Assert.That(boxes, Has.Count.EqualTo(1));
        rep.OnMessageBox(null, 0, "report");
        var req = sent.OfType<ReportRequest>().Single();
        Assert.That(req.Kind, Is.EqualTo(ReportKind.WallPoster));
        Assert.That(req.Target, Is.EqualTo("BannerOwner"));
        Assert.That(req.Id, Is.EqualTo(77001));
        Assert.That(req.Url, Is.EqualTo(banner.UploadName));
        Assert.That(rh.RT.Errors, Is.Empty);

        // ResetState / subsequent character popup clears banner fields so BuildReport returns TypeCharacter
        c.OpenOnFieldPc(99, 2, new PopupMenuTarget { Name = "Other", CharacterId = 4002, Alive = true, World = new(100, 200, 0) });
        Assert.That(c.BannerUploadUid, Is.EqualTo(0));
        var charReport = c.BuildReport();
        Assert.That(charReport.Type, Is.EqualTo(UserReportData.TypeCharacter));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>Every banner object is in the field and every picture on disk, so a registration is kept at once
    /// (FUN_141887dc0 + FUN_1418881e0, ugcmanager_4.cpp:2325-2366).</summary>
    static UgcManager ShownBanners(UgcManager ugc)
    {
        ugc.BannerPictures.HasEntity = _ => true;
        ugc.BannerPictures.Exists = (_, _) => true;
        return ugc;
    }

    static UgcRegistBanner PosterBanner(long uploadUid, long bannerId) => new(
        Type: 1, AccountId: 10001, CharacterId: 20001, CharacterName: "BannerOwner", UploadUid: uploadUid,
        UploadName: "banner/ms2/01/17.m2u", UploadPath: "banner/ms2/01/17.m2u", BannerId: bannerId,
        Reserves: Array.Empty<UgcBannerReserveSlot>(), Url: "http://example.invalid/banner/17.m2u");

    [Test]
    [GameData]
    public void ReportedWallPosterRemovesTheBannerRegistrationSoItsPopupNoLongerOpens()
    {
        // UIReportDialog OnSelectWallPoster (uireportdialog.cpp:435-438): BlockId(2, m_nPosterId) then
        // CUgcManager::FUN_1418885b0(m_nBannerId) (ugcmanager_4.cpp:2382), which removes the banner's m_mapBanner key
        var m = Model();
        var blinded = new HashSet<ulong>();
        var ugc = ShownBanners(new UgcManager(null, m.Tables) { BannerBlinded = blinded.Contains });
        ugc.ApplyBannerPacket(new UgcBannerRegistration(10010, PosterBanner(77001, 10010)));
        ugc.ApplyBannerPacket(new UgcBannerRegistration(10011, PosterBanner(77002, 10011)));

        var boxes = new List<MessageBoxData>();
        var rep = new ReportDialogController { Common = m.Tables.Common, Send = _ => { }, ShowBox = boxes.Add };
        rep.TargetBlocked += (kind, id, _) => { if (kind == ReportKind.WallPoster) blinded.Add((ulong)id); };
        rep.BannerBlinded += ugc.RemoveBanner;
        Assert.That(rep.ApplyReport(UserReportData.WallPoster(77001, 10010, "banner/ms2/01/17.m2u", "BannerOwner")), Is.True);
        var rh = Load(rep, m);
        // a mode other than 1 asks the report-and-block box (vfunc_28 @0x141ab9350: 0x8a9 tagged "reportAndBan")
        Assert.That(rep.OnCallback("onReport", new object[] { "OnSelectWallPoster", 2, "inappropriate poster", true, false, false, false, false }), Is.True);
        Assert.That(boxes, Has.Count.EqualTo(1));
        Assert.That(boxes[0].Extra, Is.EqualTo("reportAndBan"));
        rep.OnMessageBox(null, 0, boxes[0].Extra);

        Assert.That(blinded, Is.EqualTo(new[] { 77001UL }));
        Assert.That(ugc.GetRegisteredBanner(10010), Is.Null, "the reported banner's registration is gone");
        Assert.That(ugc.GetRegisteredBanner(10011), Is.Not.Null, "another banner keeps its registration");
        var popup = new PopupMenuController { SelfCharacterId = 30001, ProfileImagePath = (_, _) => "", PlayerInField = _ => true,
            WorldToMovie = w => (w.X, w.Y), MenuHeightOffset = () => 0 };
        var ph = Load(popup, m);
        Assert.That(popup.OpenForBanner(200, 150, 10010, ugc.GetRegisteredBanner(10010), new PlayerState { Name = "VisitorChar" }), Is.False);
        Assert.That(rh.RT.Errors, Is.Empty);
        Assert.That(ph.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void BannerRegistrationOfABlindedUploadIsNotKept()
    {
        // FUN_141887dc0 (ugcmanager_4.cpp:2319-2321): a registration whose m_upload.m_uid is on blind list 2 goes to
        // FUN_1418885b0 instead of being kept, for the banners-loaded packet (:3734) and OnBannerRegistration (:3767)
        var m = Model();
        var ugc = ShownBanners(new UgcManager(null, m.Tables) { BannerBlinded = uid => uid == 77001 });
        ugc.ApplyBannerPacket(new UgcBannerRegistration(10010, PosterBanner(77002, 10010)));
        Assert.That(ugc.GetRegisteredBanner(10010), Is.Not.Null);
        ugc.ApplyBannerPacket(new UgcBannerRegistration(10010, PosterBanner(77001, 10010)));
        Assert.That(ugc.GetRegisteredBanner(10010), Is.Null, "a blinded upload replaces and removes the earlier registration");

        ugc.ApplyBannerPacket(new UgcBannersLoaded(Array.Empty<UgcBannerRollingImage>(),
            new List<(long, UgcRegistBanner)> { (10011, PosterBanner(77001, 10011)), (10012, PosterBanner(77003, 10012)) },
            Array.Empty<(long, IReadOnlyList<UgcReserveBannerEntry>)>()));
        Assert.That(ugc.GetRegisteredBanner(10011), Is.Null);
        Assert.That(ugc.GetRegisteredBanner(10012), Is.Not.Null);
    }

    [Test]
    public void UgcBannerRegistryTryPickBannerPicksNearestVisibleBannerAndSkipsHidden()
    {
        var reg = new UgcBannerRegistry();
        reg.Rebuild(new[]
        {
            new UgcBannerObject(10001, "hidden_near", new Vector3(0, 200, 0), initialVisible: false, 0),
            new UgcBannerObject(10010, "visible_mid", new Vector3(0, 400, 0), initialVisible: true, 0),
            new UgcBannerObject(10011, "visible_far", new Vector3(0, 800, 0), initialVisible: true, 0),
        });

        Assert.That(reg.TryPickBanner(new Vector3(0, 0, 100), new Vector3(0, 1, 0), out int picked), Is.True);
        Assert.That(picked, Is.EqualTo(10010), "skips closer hidden banner and picks nearest visible banner");

        Assert.That(reg.TryPickBanner(new Vector3(0, 0, 100), new Vector3(1, 0, 0), out _), Is.False, "ray missing all banners");
    }

    [Test]
    public void UgcBannerRegistryPickSkipsBannersWhoseMeshesWereTested()
    {
        // FUN_141a8b460 (uipartydialog.cpp:3866-3890) takes only a hit on one of the entity's meshes: a ray passing 50 units
        // beside a drawn banner is no hit, so the standing sphere must not pick it
        var reg = new UgcBannerRegistry();
        reg.Rebuild(new[] { new UgcBannerObject(10010, "drawn_poster", new Vector3(0, 400, 0), initialVisible: true, 0) });
        var beside = new Vector3(50, 0, 100);
        Assert.That(reg.TryPickBanner(beside, new Vector3(0, 1, 0), out _, id => id == "drawn_poster"), Is.False);
        Assert.That(reg.TryPickBanner(beside, new Vector3(0, 1, 0), out int picked, id => id == "other"), Is.True,
            "a banner the caller drew no mesh for keeps the sphere");
        Assert.That(picked, Is.EqualTo(10010));
    }

    [Test]
    [GameData]
    public void BannerHitTakesTheClickAndKeepsAnOpenPopupWithoutARegisteredBannerOrOutsideTheFieldScene()
    {
        // FUN_141a8b460 returns true for any banner mesh hit; PopUpMenuForBanner (:3814-3827) returns on another scene or
        // GetRegistBanner 0 before the popup's FUN_141a7ff60, so OnRightMouseDown's ClosePopupMenu (:3690) does not run
        var m = Model();
        var c = new PopupMenuController
        {
            SelfCharacterId = 30001,
            ProfileImagePath = (_, _) => "",
            PlayerInField = _ => true,
            WorldToMovie = w => (w.X, w.Y),
            MenuHeightOffset = () => 0,
        };
        var h = Load(c, m);
        var self = new PlayerState { Name = "VisitorChar" };
        var banner = new UgcRegistBanner(Type: 1, AccountId: 10001, CharacterId: 20001, CharacterName: "BannerOwner",
            UploadUid: 77001, UploadName: "banner/ms2/01/10010/17.m2u", UploadPath: "banner/ms2/01/10010/17.m2u",
            BannerId: 10010, Reserves: Array.Empty<UgcBannerReserveSlot>(), Url: "");

        c.OpenOnFieldPc(99, 2, new PopupMenuTarget { Name = "Other", CharacterId = 4002, Alive = true, World = new(100, 200, 0) });
        Assert.That(c.IsClosed, Is.False);
        Assert.That(c.PopUpMenuForBanner(0, 200, 150, inFieldScene: true, banner: null, self), Is.True, "unbooked poster (UccID 0)");
        Assert.That(c.IsClosed, Is.False, "the PC popup stays open");
        Assert.That(c.BannerUploadUid, Is.EqualTo(0));
        Assert.That(c.PopUpMenuForBanner(10010, 200, 150, inFieldScene: false, banner, self), Is.True, "another scene");
        Assert.That(c.BannerUploadUid, Is.EqualTo(0), "no banner popup outside the field scene");
        Assert.That(c.IsClosed, Is.False);

        Assert.That(c.PopUpMenuForBanner(10010, 200, 150, inFieldScene: true, banner, self), Is.True);
        Assert.That(c.MenuKind, Is.EqualTo(PopupMenuController.BannerMenuKind));
        Assert.That(c.BannerUploadUid, Is.EqualTo(77001));
        Assert.That(h.RT.Errors, Is.Empty);
    }
}
