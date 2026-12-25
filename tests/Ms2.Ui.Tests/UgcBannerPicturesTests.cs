using System.Xml.Linq;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The pictures on the field's UGC banners (CUgcManager, ugcmanager_4.cpp:1748-1766, 2297-2436, 3249-3359;
/// CUgcDownloadBanner, ugcmanager_2.cpp:674-700).</summary>
[DataFixture]
public class UgcBannerPicturesTests
{
    const string Key = "banner/ms2/01/10010/17.m2u";
    const string FileName = "ms201_10010_17.m2u";

    static UgcRegistBanner Banner(long uploadUid, long bannerId, string url = Key) => new(
        Type: 1, AccountId: 10001, CharacterId: 30001, CharacterName: "BannerOwner", UploadUid: uploadUid,
        UploadName: url, UploadPath: url, BannerId: bannerId, Reserves: Array.Empty<UgcBannerReserveSlot>(), Url: url);

    sealed class Field
    {
        public readonly HashSet<int> Entities = new();
        public readonly HashSet<(int, string)> Files = new();
        public readonly HashSet<ulong> Blinded = new();
        public bool HasDefault;
        public readonly List<(int Id, UgcBannerPictures.Picture Picture)> Drawn = new();
        public readonly List<(int Kind, string Key, string Name)> Fetched = new();

        public UgcManager Manager(FieldBannerTable table = null, int fieldId = 0, Func<int, int> random = null)
        {
            var ugc = new UgcManager(null, null);
            var p = ugc.BannerPictures;
            p.Banners = table;
            p.HasEntity = Entities.Contains;
            p.Exists = (kind, name) => Files.Contains((kind, name));
            p.HasDefault = () => HasDefault;
            p.FieldId = () => fieldId;
            if (random != null) p.Random = random;
            ugc.BannerBlinded = Blinded.Contains;
            p.PictureChanged += (id, pic) => Drawn.Add((id, pic));
            p.DownloadRequested += (kind, key, name) => Fetched.Add((kind, key, name));
            return ugc;
        }
    }

    static UgcBannerPictures.Picture BannerFile(string name = FileName) =>
        new(UgcBannerPictures.Source.File, UgcBannerPictures.BannerFileKind, name);

    [Test]
    public void BannerFileNameIsTheClientsDownloadName()
    {
        // FUN_141027490 (ugcimagepath.cpp:173-181) and FUN_141027770 (:195-203)
        Assert.That(UgcBannerPictures.BannerFileName(Key), Is.EqualTo(FileName));
        Assert.That(UgcBannerPictures.BannerFileName("http://host/banner/ms2/01/10010/17.m2u"), Is.Empty);
        Assert.That(UgcBannerPictures.BannerFileName(""), Is.Empty);
        Assert.That(UgcBannerPictures.RollingFileName("ad/2026/spring.png"), Is.EqualTo("spring.png"));
        Assert.That(UgcBannerPictures.RollingFileName("spring.png"), Is.Empty);
    }

    [Test]
    public void ANameThatIsNotAPlainFileNameFetchesNothing()
    {
        // the file layer (UgcPaths.SafeFileName) refuses these names, so no download is asked for them (ProfileImages.FileName)
        Assert.That(UgcBannerPictures.BannerFileName("banner/ms2/01/10010/..\\17.m2u"), Is.Empty);
        Assert.That(UgcBannerPictures.BannerFileName("banner/c:/01/10010/17.m2u"), Is.Empty);
        Assert.That(UgcBannerPictures.RollingFileName("ad/2026/.."), Is.Empty);
        Assert.That(UgcBannerPictures.RollingFileName("ad/2026/a\\b.png"), Is.Empty);
        var f = new Field();
        f.Entities.Add(10010);
        var ugc = f.Manager();
        ugc.ApplyBannerPacket(new UgcBannerRegistration(10010, Banner(77001, 10010, "banner/ms2/01/10010/a:b.m2u")));
        Assert.That(f.Fetched, Is.Empty);
    }

    [Test]
    public void ARegistrationIsKeptOnlyOnceItsPictureIsShownOnTheBannerObject()
    {
        // FUN_141887dc0 (ugcmanager_4.cpp:2325-2345) + FUN_1418881e0 (:2351-2366): the key is set only when the picture is on
        // disk and the banner object exists; a missing picture is downloaded (DownloadBannerImage, :1748) and registered from
        // CUgcDownloadBanner::ProcessResult (ugcmanager_2.cpp:684-700) when it arrives.
        var f = new Field();
        var ugc = f.Manager();
        ugc.ApplyBannerPacket(new UgcBannerRegistration(10010, Banner(77001, 10010)));
        Assert.That(ugc.GetRegisteredBanner(10010), Is.Null, "not on disk: not kept yet");
        Assert.That(f.Fetched, Is.EqualTo(new[] { (3, Key, FileName) }));
        Assert.That(f.Drawn, Is.Empty);

        f.Files.Add((3, FileName));
        ugc.BannerPictures.Downloaded(3, Key, true);
        Assert.That(ugc.GetRegisteredBanner(10010), Is.Null, "no banner object in the field: FUN_1418881e0 returns 0");
        Assert.That(f.Drawn, Is.Empty);

        f.Entities.Add(10010);
        var b = Banner(77001, 10010);
        ugc.ApplyBannerPacket(new UgcBannerRegistration(10010, b));
        Assert.That(ugc.GetRegisteredBanner(10010), Is.SameAs(b));
        Assert.That(f.Drawn, Is.EqualTo(new[] { (10010, BannerFile()) }));
        Assert.That(f.Fetched, Has.Count.EqualTo(1), "a picture on disk is not fetched again");

        ugc.ApplyBannerPacket(new UgcBannerRegistration(10010, b));
        Assert.That(f.Drawn, Has.Count.EqualTo(1), "the same registration does nothing (:2299)");
    }

    [Test]
    public void ADownloadedPictureRegistersTheFirstPushOnly()
    {
        // CUgcDownloadDown::Push (ugcmanager_2.cpp:1474-1558): one download per url, the first push's param (:1554);
        // CUgcDownloadBanner::AddProxy (:658-671) returns once m_spPost is set, so the first push's post is the one
        // ProcessResult (:684-700) registers
        var f = new Field();
        f.Entities.Add(10010);
        f.Entities.Add(10011);
        var ugc = f.Manager();
        ugc.ApplyBannerPacket(new UgcBannerRegistration(10010, Banner(77001, 10010)));
        ugc.ApplyBannerPacket(new UgcBannerRegistration(10011, Banner(77002, 10011)));
        Assert.That(f.Fetched, Has.Count.EqualTo(1));

        f.Files.Add((3, FileName));
        ugc.BannerPictures.Downloaded(3, Key, true);
        var kept = ugc.GetRegisteredBanner(10010);
        Assert.That(kept, Is.Not.Null);
        Assert.That(kept.UploadUid, Is.EqualTo(77001));
        Assert.That(kept.BannerId, Is.EqualTo(10010));
        Assert.That(ugc.GetRegisteredBanner(10011), Is.Null, "the second push's post is not kept: no other uploader on 10011");
        Assert.That(f.Drawn, Is.EqualTo(new[] { (10010, BannerFile()) }));

        ugc.BannerPictures.Downloaded(3, Key, true);
        Assert.That(f.Drawn, Has.Count.EqualTo(1), "an answered download is gone");
        ugc.ApplyBannerPacket(new UgcBannerRegistration(10012, Banner(77003, 10012, "banner/ms2/01/10012/18.m2u")));
        ugc.BannerPictures.Downloaded(3, "banner/ms2/01/10012/18.m2u", false);
        Assert.That(ugc.GetRegisteredBanner(10012), Is.Null, "a failed download registers nothing (m_nResult != 0)");
    }

    [Test]
    public void NoRegistrationPutsTheOwnDecalBackAndABlindedOneTheDefaultPicture()
    {
        // FUN_141887dc0 (:2302-2318): none -> RemoveKey + GetObjectTexture; blinded (:2319-2321) -> FUN_1418885b0 (:2382-2405):
        // RemoveKey + m_spDefaultTexture, else GetObjectTexture
        var f = new Field();
        f.Entities.Add(10010);
        f.Files.Add((3, FileName));
        var ugc = f.Manager();
        ugc.ApplyBannerPacket(new UgcBannerRegistration(10010, Banner(77001, 10010)));
        ugc.ApplyBannerPacket(new UgcBannerRegistration(10010, null));
        Assert.That(ugc.GetRegisteredBanner(10010), Is.Null);
        Assert.That(f.Drawn[^1], Is.EqualTo((10010, UgcBannerPictures.Picture.Own)));
        Assert.That(ugc.BannerPictures.AllShown, Is.Empty);

        f.Blinded.Add(77001);
        ugc.ApplyBannerPacket(new UgcBannerRegistration(10010, Banner(77001, 10010)));
        Assert.That(f.Drawn[^1], Is.EqualTo((10010, UgcBannerPictures.Picture.Own)), "no default texture: the own decal");
        f.HasDefault = true;
        ugc.ApplyBannerPacket(new UgcBannerRegistration(10010, Banner(77001, 10010)));
        Assert.That(ugc.GetRegisteredBanner(10010), Is.Null);
        Assert.That(f.Drawn[^1], Is.EqualTo((10010, UgcBannerPictures.Picture.Default)));
        Assert.That(f.Fetched, Is.Empty, "a blinded upload is never fetched");

        // a report blinds a shown banner (uireportdialog.cpp:437-438)
        ugc.ApplyBannerPacket(new UgcBannerRegistration(10010, Banner(77002, 10010)));
        Assert.That(f.Drawn[^1], Is.EqualTo((10010, BannerFile())));
        ugc.RemoveBanner(10010);
        Assert.That(ugc.GetRegisteredBanner(10010), Is.Null);
        Assert.That(f.Drawn[^1], Is.EqualTo((10010, UgcBannerPictures.Picture.Default)));
    }

    [Test]
    public void APictureThatDoesNotDecodeIsFetchedAgainOnce()
    {
        // FUN_1418881e0 (:2357-2361): a texture that does not load -> DownloadBannerImage, the key is kept
        var f = new Field();
        f.Entities.Add(10010);
        f.Files.Add((3, FileName));
        var ugc = f.Manager();
        ugc.ApplyBannerPacket(new UgcBannerRegistration(10010, Banner(77001, 10010)));
        ugc.BannerPictures.DecodeFailed(10010, BannerFile());
        Assert.That(ugc.GetRegisteredBanner(10010), Is.Not.Null);
        Assert.That(f.Fetched, Is.EqualTo(new[] { (3, Key, FileName) }));
        ugc.BannerPictures.Downloaded(3, Key, true);
        ugc.BannerPictures.DecodeFailed(10010, BannerFile());
        Assert.That(f.Fetched, Has.Count.EqualTo(1), "fetched again once only");
        ugc.BannerPictures.DecodeFailed(10010, BannerFile("other.m2u"));
        Assert.That(f.Fetched, Has.Count.EqualTo(1), "a stale picture is not the registration's");
    }

    static FieldBannerTable Table(int field, params int[] ids)
    {
        string price = string.Join(",", Enumerable.Repeat("1", 24));
        return new FieldBannerTable(new XDocument(new XElement("ms2",
            ids.Select(id => new XElement("banner", new XAttribute("id", id), new XAttribute("field", field), new XAttribute("price", price))))));
    }

    static UgcBannerRollingImage Rolling(long id, string ids, byte active, string url) =>
        new(id, ids, active, 0, 0, 0, url, "", "");

    [Test]
    public void TheBannersNobodyRegisteredShowTheirRollingImageOrARandomDefaultOne()
    {
        // FUN_14188c6f0 (ugcmanager_4.cpp:3315-3359) after the banners-loaded packet (:3751): banners by id, unregistered only,
        // FindRollingImageByBanner (m_n20 == 1) else GetRandomRollingImage (m_n20 == 0, GetRandomRange(count, 0)); grouped
        // by url in ordinal order; ApplyOrDownloadRollingBanner (:3298) per url
        var f = new Field();
        foreach (int id in new[] { 1, 2, 3, 4 }) f.Entities.Add(id);
        f.Files.Add((3, FileName));
        f.Files.Add((0xce, "b.png"));
        var picks = new List<int>();
        var ugc = f.Manager(Table(2000001, 4, 3, 2, 1), 2000001, n => { picks.Add(n); return 1; });
        var images = new[]
        {
            Rolling(1, "2", 1, "ad/1/z.png"),
            Rolling(2, "", 0, "ad/2/a.png"),
            Rolling(3, "", 0, "ad/3/b.png"),
        };
        ugc.ApplyBannerPacket(new UgcBannersLoaded(images, new List<(long, UgcRegistBanner)> { (3, Banner(77001, 3)) },
            Array.Empty<(long, IReadOnlyList<UgcReserveBannerEntry>)>()));
        Assert.That(picks, Is.EqualTo(new[] { 2, 2 }), "banners 1 and 4 pick among the two default images");
        Assert.That(ugc.FindRollingBanner(2), Is.SameAs(images[0]));
        var rollingB = new UgcBannerPictures.Picture(UgcBannerPictures.Source.File, 0xce, "b.png");
        Assert.That(f.Drawn, Is.EqualTo(new[] { (3, BannerFile()), (1, rollingB), (4, rollingB) }),
            "the registered banner first (:3734), then the urls in order: ad/1/z.png is fetched, ad/3/b.png is on disk");
        Assert.That(f.Fetched, Is.EqualTo(new[] { (0xce, "ad/1/z.png", "z.png") }));

        f.Entities.Remove(2);
        ugc.BannerPictures.Downloaded(0xce, "ad/1/z.png", true);
        Assert.That(f.Drawn, Has.Count.EqualTo(3), "ApplyBannerTexture needs the banner object (:2372)");
        f.Entities.Add(2);
        ugc.ApplyBannerPacket(new UgcBannersLoaded(images, new List<(long, UgcRegistBanner)>(),
            Array.Empty<(long, IReadOnlyList<UgcReserveBannerEntry>)>()));
        ugc.BannerPictures.Downloaded(0xce, "ad/1/z.png", true);
        Assert.That(f.Drawn[^1], Is.EqualTo((2, new UgcBannerPictures.Picture(UgcBannerPictures.Source.File, 0xce, "z.png"))));
        Assert.That(f.Drawn.Count(d => d.Id == 3), Is.EqualTo(1), "banner 3 keeps its registration (GetRegistBanner != 0)");
    }

    [Test]
    public void LeavingTheFieldForgetsThePicturesAndLogoutTheRegistrations()
    {
        var f = new Field();
        f.Entities.Add(10010);
        f.Files.Add((3, FileName));
        var ugc = f.Manager();
        ugc.ApplyBannerPacket(new UgcBannerRegistration(10010, Banner(77001, 10010)));
        Assert.That(ugc.BannerPictures.AllShown, Has.Count.EqualTo(1));
        ugc.BannerPictures.FieldLeft();
        Assert.That(ugc.BannerPictures.AllShown, Is.Empty);
        Assert.That(ugc.GetRegisteredBanner(10010), Is.Not.Null, "m_mapBanner outlives the field (only the ctor clears it, :570)");
        ugc.BannerPictures.Clear();
        Assert.That(ugc.GetRegisteredBanner(10010), Is.Null);
    }

    [Test]
    public void LeavingTheFieldDropsTheDownloadsSoTheNextFieldsPushFetchesAgain()
    {
        // the game layer cancels the field's banner downloads with its pictures (ProfileImageService.ReleaseFieldBanners), so
        // their answer never comes: the next field's push of the registration (banners-loaded, :3734) downloads it again
        var f = new Field();
        f.Entities.Add(10010);
        var ugc = f.Manager();
        ugc.ApplyBannerPacket(new UgcBannerRegistration(10010, Banner(77001, 10010)));
        Assert.That(f.Fetched, Has.Count.EqualTo(1));
        ugc.BannerPictures.FieldLeft();
        ugc.BannerPictures.Loaded(null, new[] { (10010L, Banner(77001, 10010)) });
        Assert.That(f.Fetched, Has.Count.EqualTo(2));
        Assert.That(f.Fetched[1], Is.EqualTo((UgcBannerPictures.BannerFileKind, Key, FileName)));
    }

    /// <summary>The whole list (needs MS2_DATA and MS2_NIFXML): every banner of the banner table whose field has its banner
    /// object (MS2UccProp, UccID) names a decal mesh (Index00MeshName) its model has, which FUN_141888770
    /// (ugcmanager_4.cpp:2409) finds by name for the picture; and the default blind picture (CommonResource
    /// DEFAULT_BLIND_BANNER_PATH, ugcmanager_4.cpp:557-559) is in the image archive. That the picture reaches the mesh the
    /// field draws (a static banner's own draw, an animated one's prop mesh) is the game's scene check
    /// game/tests/BannerPictureDrawCheck.cs over the same list.</summary>
    [Test, GameData]
    public void EveryPlacedBannerNamesADecalMeshItsModelHas()
    {
        var nx = CoupleEmotionTableTests.NifXmlPath();
        if (nx == null) Assert.Ignore("MS2_NIFXML is not set and external/nifxml is not checked out");
        var spec = new Ms2.Formats.Nif.NifSpec(nx);
        var packs = TestData.Packs(DataSets.Dir());
        var flats = new FlatLibrary(packs);
        var assets = new Ms2.Formats.Pack.AssetIndex(packs);
        var tables = GameTables.Shared(packs, "en");
        // the table itself: another test swaps the shared tables' banners (UgcBannerDialogTests, UseFieldBanners)
        var table = new FieldBannerTable(packs);
        var lines = new List<string>();
        var bad = new List<string>();
        int rows = 0, placed = 0, animated = 0, unplaced = 0, noField = 0;
        var modelInfo = new Dictionary<(string Archive, string Entry), (List<string> Meshes, bool Animated)>();
        foreach (var field in table.All.Select(b => b.Field).Distinct().OrderBy(x => x))
        {
            var fd = FieldData.FindById(packs, field);
            var ids = table.GetBannersOfField(field).Select(b => b.Id).ToHashSet();
            rows += ids.Count;
            if (fd?.XBlock == null) { noField += ids.Count; lines.Add($"field {field}: no xblock ({ids.Count} banners)"); continue; }
            var map = FieldMap.Load(packs, flats, fd.XBlock);
            var seen = new HashSet<int>();
            foreach (var e in map.Entities)
            {
                if (!e.HasMixin(MouseInteract.UgcBannerMixin)) continue;
                int id = (int)e.Number(UgcBannerObject.BannerIdProperty, 0);
                if (!ids.Contains(id)) { lines.Add($"field {field} {fd.XBlock} banner object {e.Raw?.Id} UccID {id}: not in the table"); continue; }
                seen.Add(id);
                placed++;
                string mesh = e.Get(InteractDisplayRanking.DecalMeshProperty) ?? "";
                var (archive, entry) = assets.Resolve(FieldCollision.NifLlid(e) ?? "");
                var meshes = new List<string>();
                bool isAnimated = false;
                if (archive != null && entry != null && packs.Exists(archive, entry))
                {
                    if (!modelInfo.TryGetValue((archive, entry), out var info))
                    {
                        var nif = Ms2.Formats.Nif.NifFile.Load(spec, packs.Read(archive, entry));
                        var md = Ms2.Formats.Model.ModelData.Load(nif);
                        var anim = Ms2.Formats.Model.KfAnimation.FromControllers(nif);
                        bool takesProp = anim != null && anim.Channels.Keys.Any(n => md.BoneIndex(n) >= 0 || md.Meshes.Any(m => !m.Skinned && m.Name == n));
                        info = (md.Meshes.Select(m => m.FileName).ToList(), takesProp);
                        modelInfo[(archive, entry)] = info;
                    }
                    meshes = info.Meshes;
                    isAnimated = info.Animated;
                }
                if (isAnimated) animated++;
                lines.Add($"field {field} {fd.XBlock} banner {id} {(isAnimated ? "animated" : "static")} decal '{mesh}' model {entry}: {string.Join(",", meshes)}");
                if (mesh.Length == 0 || !meshes.Contains(mesh)) bad.Add($"{fd.XBlock} banner {id}: decal mesh '{mesh}' not in {entry}");
            }
            foreach (int id in ids.Where(i => !seen.Contains(i)).OrderBy(i => i))
            {
                unplaced++;
                lines.Add($"field {field} {fd.XBlock} banner {id}: no banner object");
            }
        }
        string blind = tables.CommonResource(UgcBannerPictures.DefaultPictureKey);
        var (blindArchive, blindEntry) = UgcBannerPictures.DefaultPictureEntry(blind);
        bool blindInPack = blindEntry != null && packs.Exists(blindArchive, blindEntry);
        TestContext.WriteLine($"{rows} banner rows, {placed} placed ({animated} animated), {unplaced} without object, {noField} on fields without xblock; " +
            $"default '{blind}' -> {blindArchive}/{blindEntry} in pack {blindInPack}\n" + string.Join("\n", lines));
        Assert.That(rows, Is.GreaterThan(200));
        Assert.That(placed, Is.GreaterThan(190));
        Assert.That(animated, Is.GreaterThanOrEqualTo(40));
        // two boards of the Chinese towns name a picture mesh their model does not have
        if (DataSets.Name == "cms2")
            Assert.That(bad.Where(b => !b.StartsWith("02000001_TW_Tria_CN banner 10221:") && !b.StartsWith("02000064_TW_Triatown02_CN banner 10222:")), Is.Empty);
        else Assert.That(bad, Is.Empty);
        Assert.That(blind, Is.Not.Empty);
        Assert.That(blindInPack, Is.True);
    }
}
