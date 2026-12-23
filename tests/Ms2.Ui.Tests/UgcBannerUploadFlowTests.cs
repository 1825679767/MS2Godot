using System.Xml.Linq;
using Ms2.Formats.World;
using Ms2.Ui.Hud;
using Ms2Godot.Tests;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The banner upload (kind 3) through CUgcManager: the server-first start (FUN_141882020, ugcmanager_4.cpp:1175-1185), the
/// converted .m2u that is posted (PrepareUploadByKind, ugcviewerequip.cpp:1588-1608), the upload error's unlock that keeps
/// the upload (FUN_14188f450, ugcmanager_4.cpp:3805-3870) and the pre-reserve guards (FUN_141883400, :1488-1522).
/// </summary>
public class UgcBannerUploadFlowTests
{
    const int AdBanner = 101, FieldId = 2000062;
    static readonly string Source = UgcManager.FolderOf(UgcManager.BannerKind) + "\\banner.png";
    static readonly byte[] SourceBytes = { 0x89, 0x50, 0x4e, 0x47, 1, 2, 3 };
    static readonly byte[] M2uBytes = { 0x78, 0x9c, 9, 8, 7, 6 };
    // PrepareUploadByKind's work files (ugcviewerequip.cpp:1588-1608)
    const string DdsPath = @".\Custom\Convert\upload.dds", M2uPath = @".\Custom\Convert\upload.m2u";

    /// <summary>Upload folder files kept in memory; every call that touches a file is logged.</summary>
    sealed class FakeUgcFiles : IUgcFiles
    {
        public readonly List<string> Log = new();
        public readonly Dictionary<string, byte[]> Disk = new(StringComparer.Ordinal);

        public IEnumerable<UgcFileEntry> List(string folder) => Array.Empty<UgcFileEntry>();
        public bool Exists(string path) => Disk.ContainsKey(path);
        public long? WriteTime(string path) => Disk.ContainsKey(path) ? 1 : null;
        public (int Width, int Height)? ImageSize(string path) => Disk.ContainsKey(path) ? (256, 256) : null;
        public int MakeThumbnail(string src, string dst, int size) => 0;
        public void DeleteFiles(string folder) { }
        public bool Copy(string src, string dst) => false;
        public byte[] Read(string path) { Log.Add("read " + path); return Disk.TryGetValue(path, out var b) ? b : null; }
        public void Delete(string path) { Log.Add("delete " + path); Disk.Remove(path); }
        public void OpenFolder(string folder) { }
        public void OpenInEditor(string path) { }
        public void PickImage(string dir, string filter, Action<string> picked) => picked("");
        public int ConvertTexture(string src, string dst, int size, bool png)
        {
            Log.Add($"convert {src} {dst} {size} {png}");
            if (!Disk.ContainsKey(src)) return 0x3d;
            Disk[dst] = new byte[] { 0x44, 0x44, 0x53, 0x20 };
            return 0;
        }
        public int CompressM2u(string src, string dst)
        {
            Log.Add($"compress {src} {dst}");
            if (!Disk.ContainsKey(src)) return 0x53;
            Disk[dst] = M2uBytes;
            return 0;
        }
    }

    static GameTables Tables()
    {
        var doc = XDocument.Parse($"""
            <ms2>
              <banner id="{AdBanner}" field="{FieldId}" ad="1" size="256" default="" webOpenURL="" admin="0" isManage="1" isVisible="1"
                      price="10,20,30,40,50,60,70,80,90,100,110,120,130,140,150,160,170,180,190,200,210,220,230,240" />
            </ms2>
            """);
        return GameTables.WithFieldBanners(new FieldBannerTable(doc));
    }

    sealed class Harness
    {
        public readonly FakeUgcFiles Files = new();
        public readonly UgcManager Mgr;
        public readonly List<UgcUploadCtrl> Sent = new(), Confirmed = new();
        public readonly List<byte[]> Posted = new();
        public readonly List<Ms2.Net.Packets.UgcBannerReserveRequest> Reserves = new();
        public Action<string> Answer;
        public int ItemEditAsked;

        public Harness()
        {
            Files.Disk[Source] = SourceBytes;
            Mgr = new UgcManager(Files, Tables())
            {
                HasLocalPlayer = () => true,
                InField = () => true,
                User = () => new UgcUser(1, 7, 8),
                SendUpload = Sent.Add,
                SendConfirm = Confirmed.Add,
                SendBannerReserve = Reserves.Add,
                Post = (body, cb) => { Posted.Add(body); Answer = cb; return true; },
                ItemEditDialog = () => { ItemEditAsked++; return null; },
            };
        }

        /// <summary>The banner dialog opened on the ad banner with the source image picked.</summary>
        public UgcUploadCtrl Open()
        {
            Assert.That(Mgr.OpenBannerUpload(AdBanner, FieldId, 50), Is.True);
            var f = new UgcUploadFile();
            f.Set(Source, "banner.png", 1, 1);
            Mgr.Current.File = f;
            return Mgr.Current;
        }
    }

    /// <summary>CUgcViewerBanner::vfunc_1 (@0x1418a02f0, ugcviewerequip.cpp:540-559): the open window closes when the player is more
    /// than RegistUgcDistanceClose (300) from its banner; a banner that is not in the field, or no player, leaves it.</summary>
    [Test]
    public void TheUploadWindowClosesWhenThePlayerWalksAway()
    {
        var x = new Harness();
        var ctrl = x.Open();
        var closed = new List<int>();
        x.Mgr.DialogOpen = id => id == ctrl.Dialog && closed.Count == 0;
        x.Mgr.CloseDialog = closed.Add;
        var banner = new System.Numerics.Vector3(1000, 200, 50);
        System.Numerics.Vector3? own = banner + new System.Numerics.Vector3(900, 0, 0);
        x.Mgr.Update();
        Assert.That(closed, Is.Empty, "nothing known of the banner");
        x.Mgr.BannerPosition = id => id == AdBanner ? banner : null;
        x.Mgr.Update();
        Assert.That(closed, Is.Empty, "no local player");
        x.Mgr.OwnPosition = () => own;
        own = banner + new System.Numerics.Vector3(0, 299, 0);
        x.Mgr.Update();
        Assert.That(closed, Is.Empty, "near it");
        Assert.That(Alloc.Least(() => { for (int i = 0; i < 100; i++) x.Mgr.Update(); }), Is.Zero, "a frame of the open window");
        own = banner + new System.Numerics.Vector3(0, 280, 120);
        x.Mgr.Update();
        Assert.That(closed, Is.EqualTo(new[] { UgcManager.BannerDialogId }), "the height counts too");
        x.Mgr.Update();
        Assert.That(closed, Has.Count.EqualTo(1));
    }

    [Test]
    public void BannerStartAsksTheServerFirstAndPostsNothingBeforeTheAccept()
    {
        var h = new Harness();
        var ctrl = h.Open();

        // FUN_141882020 (ugcmanager_4.cpp:1175-1185): a server-first kind with a banner viewer sends SendUGCMode1 and waits
        Assert.That(h.Mgr.StartUpload(), Is.EqualTo(0));
        Assert.That(h.Sent, Is.EqualTo(new[] { ctrl }));
        Assert.That(h.Posted, Is.Empty, "nothing is posted before the mode 2 accept");
        Assert.That(h.Files.Log, Is.Empty, "the image is not converted before the accept");
        Assert.That(h.Mgr.Locked, Is.True);

        // OnUgc mode 2: the uid, PrepareUpload and UploadPendingUgc
        Assert.That(h.Mgr.OnUploadAccepted(UgcManager.BannerKind, 0x1234, "banner"), Is.EqualTo(0));
        Assert.That(ctrl.Uid, Is.EqualTo(0x1234));
        Assert.That(h.Posted.Count, Is.EqualTo(1));
    }

    [Test]
    public void BannerPostsTheConvertedM2uAndNeverDeletesThePickedImage()
    {
        var h = new Harness();
        var ctrl = h.Open();
        Assert.That(h.Mgr.StartUpload(), Is.EqualTo(0));
        Assert.That(h.Mgr.OnUploadAccepted(UgcManager.BannerKind, 0x1234, "banner"), Is.EqualTo(0));

        // PrepareUploadByKind kind 3 (ugcviewerequip.cpp:1588-1608): ChangeFormat to the banner's size, Compress, the .dds deleted
        Assert.That(ctrl.Result, Is.Not.EqualTo(Source));
        Assert.That(ctrl.Result, Is.EqualTo(M2uPath));
        Assert.That(h.Files.Log, Does.Contain($"convert {Source} {DdsPath} 256 False"));
        Assert.That(h.Files.Log, Does.Contain($"compress {DdsPath} {M2uPath}"));
        Assert.That(h.Posted.Count, Is.EqualTo(1));
        var body = h.Posted[0];
        Assert.That(body[^M2uBytes.Length..], Is.EqualTo(M2uBytes), "the posted file is the .m2u");

        // UploadPendingUgc deletes the posted file: the converted copy, never the picked source
        h.Answer("0,ugc/banner/key.m2u");
        Assert.That(h.Files.Log, Does.Not.Contain("delete " + Source));
        Assert.That(h.Files.Disk.ContainsKey(Source), Is.True);
        Assert.That(h.Files.Disk.ContainsKey(M2uPath), Is.False);
        Assert.That(h.Confirmed, Is.EqualTo(new[] { ctrl }), "a server-first upload is confirmed with SendUGCMode3");
    }

    [TestCase((byte)0x8a)]
    [TestCase((byte)0x82)]
    [TestCase((byte)0x7c)]
    public void UploadErrorUnlocksAndKeepsTheUpload(byte error)
    {
        var h = new Harness();
        var ctrl = h.Open();
        Assert.That(h.Mgr.StartUpload(), Is.EqualTo(0));
        Assert.That(h.Mgr.Locked, Is.True);

        // FUN_14188f450 (ugcmanager_4.cpp:3805-3870): UnlockUpload only; m_spUpload stays for the still-open dialog
        UploadError(h.Mgr, UgcManager.BannerKind, error);
        Assert.That(h.Mgr.Locked, Is.False);
        Assert.That(h.Mgr.Current, Is.SameAs(ctrl));
        // 0x7c: the item design dialog's ClearItemName (:3823-3829)
        Assert.That(h.ItemEditAsked, Is.EqualTo(error == 0x7c ? 1 : 0));
    }

    [Test]
    public void ReserveRefusesNoHoursAndAnUploadAlreadyOut()
    {
        var h = new Harness();
        h.Open();

        // the dialog refuses no hours (0x2e4, uiugcbannerdialog.cpp:628-632): no mode 0x13 with an empty list
        Assert.That(h.Mgr.ReserveBannerHours(Array.Empty<int>(), 20261207), Is.False);
        Assert.That(h.Reserves, Is.Empty);

        Assert.That(h.Mgr.ReserveBannerHours(new[] { 13, 12 }, 20261207), Is.True);
        Assert.That(h.Reserves.Single().Hours, Is.EqualTo(new[] { 12, 13 }));

        // an upload out (locked) takes no second reserve
        Assert.That(h.Mgr.StartUpload(), Is.EqualTo(0));
        Assert.That(h.Mgr.ReserveBannerHours(new[] { 14 }, 20261207), Is.False);
        Assert.That(h.Reserves.Count, Is.EqualTo(1));
    }

    [Test]
    public void LockedUploadIsNotReplacedByASecondBannerOpen()
    {
        var h = new Harness();
        var ctrl = h.Open();
        Assert.That(h.Mgr.StartUpload(), Is.EqualTo(0));
        Assert.That(h.Mgr.Locked, Is.True);

        // CUgcManager::SetCurrentUpload (ugcmanager_4.cpp:1263-1267) asserts "UgcManager is locked" while m_bLocked: the
        // second open stops before the toggle and the upload that is out stays current
        Assert.That(h.Mgr.OpenBannerUpload(AdBanner, FieldId, 50), Is.False);
        Assert.That(h.Mgr.Current, Is.SameAs(ctrl));
    }

    [TestCase(false), TestCase(true)]
    public void ClosingTheBannerWindowKeepsThePaidBooking(bool accepted)
    {
        // the booking's price goes at Mode 1; CUgcManager::OnUploadResult (@0x141880ec0, ugcmanager_4.cpp:960-985) leaves a
        // running post alone. Before the server's answer (type 0) keeping it is a deviation
        var h = new Harness();
        var ctrl = h.Open();
        Assert.That(h.Mgr.StartUpload(), Is.EqualTo(0));
        if (accepted) Assert.That(h.Mgr.OnUploadAccepted(UgcManager.BannerKind, 77, "banner"), Is.EqualTo(0));
        h.Mgr.OnUploadResult(UgcManager.BannerDialogId);
        if (!accepted) Assert.That(h.Mgr.OnUploadAccepted(UgcManager.BannerKind, 77, "banner"), Is.EqualTo(0));
        h.Answer("banner/ms2/77.m2u");
        Assert.That(h.Confirmed, Is.EqualTo(new[] { ctrl }));
        Assert.That((h.Sent.Count, h.Posted.Count), Is.EqualTo((1, 1)));
    }

    static void UploadError(UgcManager m, byte kind, byte error) => m.OnUploadError(kind, error);

    /// <summary>CUgcViewerBanner::vfunc_3 (ugcviewerequip.cpp:574-591): a file no texture comes from is refused, and the upload keeps the
    /// picture it had.</summary>
    [Test]
    public void APickedFileThatIsNoPictureLeavesTheUploadAsItWas()
    {
        var h = new Harness();
        var ctrl = h.Open();
        var kept = ctrl.File;
        var viewer = ctrl.Viewer;
        var broken = new UgcUploadFile();
        broken.Set(Source, "broken.png", 1, 1);
        bool loads = false;
        h.Mgr.BannerPreview = (_, _) => loads;
        Assert.That(viewer.Preview(broken), Is.False);
        Assert.That(ctrl.File, Is.SameAs(kept));
        loads = true;
        Assert.That(viewer.Preview(broken), Is.True);
        Assert.That(ctrl.File, Is.SameAs(broken));
    }
}
