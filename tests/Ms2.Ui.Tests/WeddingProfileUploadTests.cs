using Maple2.PacketLib.Tools;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Wedding profile picture upload (<see cref="UgcManager.OpenWeddingProfileUpload"/>,
/// <see cref="WeddingProfileUploadViewer"/>, <see cref="UgcWeddingProfileImageRequest"/> Ugc mode 12,
/// ugcmanager_4.cpp:768,1421,1525; ugcviewerequip.cpp:788-865) and type-10 download
/// (<see cref="WeddingProfiles"/>, ugcimagepath.cpp:447-474; ugcmanager_2.cpp:803-856).
/// </summary>
public sealed class WeddingProfileUploadTests
{
    sealed class FakeFiles : IUgcFiles
    {
        public readonly Dictionary<string, byte[]> Data = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> Deleted = new();
        public IEnumerable<UgcFileEntry> List(string folder) => Array.Empty<UgcFileEntry>();
        public bool Exists(string path) => Data.ContainsKey(path);
        public long? WriteTime(string path) => Data.ContainsKey(path) ? 1 : null;
        public (int Width, int Height)? ImageSize(string path) => (100, 100);
        public int MakeThumbnail(string src, string dst, int size) { Data[dst] = new byte[] { 1, 2, 3, 4 }; return 0; }
        public void DeleteFiles(string folder) { }
        public bool Copy(string src, string dst) => true;
        public byte[] Read(string path) => Data.TryGetValue(path, out var b) ? b : null;
        public void Delete(string path) { Deleted.Add(path); Data.Remove(path); }
        public void OpenFolder(string folder) { }
        public void OpenInEditor(string path) { }
        public void PickImage(string dir, string filter, Action<string> picked) => picked("");
    }

    [Test]
    public void UgcWeddingProfileImageRequestWritesMode12AndKey()
    {
        // CUgcManager::SendUGCMode12 (@0x141883780, ugcmanager_4.cpp:1525; KMS UgcHandler.cs:69-73)
        var req = new UgcWeddingProfileImageRequest("data/profiles/wedding/42/abc.png");
        Assert.That(req.Op, Is.EqualTo(Outbound.Ugc));
        var w = new ByteWriter();
        req.Write(w);
        var r = new ByteReader(w.ToArray());
        Assert.That(r.ReadByte(), Is.EqualTo(0x0c));
        Assert.That(r.ReadUnicodeString(), Is.EqualTo("data/profiles/wedding/42/abc.png"));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test]
    public void OpenWeddingProfileUploadAndAsyncUploadSendsMode12AndUnlocks()
    {
        var files = new FakeFiles();
        string imgPath = UgcManager.WeddingProfileFolder + "\\couple.png";
        var uploadFile = new UgcUploadFile();
        uploadFile.Set(imgPath, "couple.png", 10, 10);
        files.Data[imgPath] = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
        files.Data[uploadFile.ThumbnailDir] = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };

        bool weddingOn = true;
        int proxyState = 2;
        int mode = 0;
        var toggled = new List<int>();
        var notices = new List<int>();
        string sentWeddingKey = null;
        int failedSent = 0;
        Action<byte[]> pendingRead = null;
        Action<string> pendingPost = null;
        byte[] postedBody = null;

        var m = new UgcManager(files, (GameTables)Activator.CreateInstance(typeof(GameTables), nonPublic: true)!)
        {
            Mode = () => mode,
            WeddingEnabled = () => weddingOn,
            WeddingProxyState = () => proxyState,
            HasLocalPlayer = () => true,
            User = () => new UgcUser(1, 100L, 42L),
            ToggleDialog = toggled.Add,
            CommonNotice = notices.Add,
            SendWeddingProfileKey = k => sentWeddingKey = k,
            SendUploadFailed = () => failedSent++,
            ReadFileAsync = (_, done) => pendingRead = done,
            Post = (body, done) => { postedBody = body; pendingPost = done; return true; },
        };

        // FolderOf(10) matches stringidinterface.cpp:269
        Assert.That(UgcManager.FolderOf(UgcManager.WeddingProfileKind), Is.EqualTo(@".\Custom\WeddingProfile"));

        // Mode 1 refuses with 0x2e7
        mode = 1;
        m.OpenWeddingProfileUpload();
        Assert.That(notices, Is.EqualTo(new[] { 0x2e7 }));
        Assert.That(m.Current, Is.Null);
        mode = 0;

        // Feature disabled refuses silently
        weddingOn = false;
        m.OpenWeddingProfileUpload();
        Assert.That(m.Current, Is.Null);
        weddingOn = true;

        // Opens kind 10 with WeddingProfileUploadViewer
        m.OpenWeddingProfileUpload();
        Assert.That(m.Current, Is.Not.Null);
        Assert.That(m.Current.Kind, Is.EqualTo(UgcManager.WeddingProfileKind));
        Assert.That(m.Current.Viewer, Is.InstanceOf<WeddingProfileUploadViewer>());
        Assert.That(m.Current.Viewer.Value, Is.EqualTo(42L));
        Assert.That(((WeddingProfileUploadViewer)m.Current.Viewer).Id, Is.EqualTo(0xaa));
        Assert.That(toggled, Is.EqualTo(new[] { UgcManager.UploadDialogId }));

        // Preview requires proxyState == 2 (married)
        proxyState = 1;
        Assert.That(m.Current.Viewer.Preview(uploadFile), Is.False, "not married: preview refused");
        proxyState = 2;
        m.Current.File = uploadFile; // simulating preview when dialog is open

        // StartUpload uses non-blocking ReadFileAsync -> Post -> SendUGCMode12 -> Unlock
        Assert.That(m.StartUpload(), Is.EqualTo(0));
        Assert.That(m.Locked, Is.True);
        Assert.That(pendingRead, Is.Not.Null, "file read delegated asynchronously");
        Assert.That(pendingPost, Is.Null, "post waits for async file read");
        // Duplicate StartUpload while async read is in flight returns 4
        Assert.That(m.StartUpload(), Is.EqualTo(4));

        // Finish async read -> builds UploadBody with kind 10 & charId 42 -> starts async Post
        pendingRead(files.Data[uploadFile.ThumbnailDir]);
        Assert.That(postedBody, Is.Not.Null);
        var br = new BinaryReader(new MemoryStream(postedBody));
        Assert.That(br.ReadInt32(), Is.EqualTo(1));      // userType
        Assert.That(br.ReadInt32(), Is.EqualTo(10));     // kind 10
        Assert.That(br.ReadInt64(), Is.EqualTo(100L));   // accountId
        Assert.That(br.ReadInt64(), Is.EqualTo(42L));    // characterId
        Assert.That(br.ReadInt64(), Is.EqualTo(0L));     // uid
        Assert.That(br.ReadInt64(), Is.EqualTo(42L));    // viewer.Value
        Assert.That(br.ReadInt64(), Is.EqualTo(8L));     // file length

        // Complete post -> deletes temp thumbnail, sends Ugc mode 12 key, unlocks & clears Current
        pendingPost("data/profiles/wedding/42/couple1.png");
        Assert.That(files.Deleted, Does.Contain(uploadFile.ThumbnailDir));
        Assert.That(sentWeddingKey, Is.EqualTo("data/profiles/wedding/42/couple1.png"));
        Assert.That(m.Locked, Is.False);
        Assert.That(m.Current, Is.Null);
        Assert.That(failedSent, Is.EqualTo(0));
    }

    [Test]
    public void WeddingProfilesType10DownloadCachesDeduplicatesAndNotifiesReady()
    {
        var cached = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var requested = new List<(string Key, string Url, string Name)>();
        var ready = new List<(long CharId, string Key)>();

        var wp = new WeddingProfiles
        {
            NoProfile = "default_profile.png",
            Host = "http://ugc.example",
            Exists = name => cached.Contains(name),
        };
        wp.DownloadRequested += (k, u, n) => requested.Add((k, u, n));
        wp.Ready += (id, k) => ready.Add((id, k));

        // Empty key -> default
        Assert.That(wp.Path(42, ""), Is.EqualTo("default_profile.png"));
        Assert.That(requested, Is.Empty);

        // Missing file -> triggers type-10 download once, returns default
        const string key = "data/profiles/wedding/42/pic.png";
        string expectedName = ProfileImages.FileName(key);
        Assert.That(wp.Path(42, key), Is.EqualTo("default_profile.png"));
        Assert.That(wp.Path(99, key), Is.EqualTo("default_profile.png"));
        Assert.That(requested.Count, Is.EqualTo(1), "in-flight download deduplicated");
        Assert.That(requested[0].Url, Is.EqualTo("http://ugc.example/" + key));
        Assert.That(requested[0].Name, Is.EqualTo(expectedName));

        // Download finishes -> notifies all waiting characters and resolves path
        cached.Add(expectedName);
        wp.Downloaded(key, true);
        Assert.That(ready, Is.EqualTo(new[] { (42L, key), (99L, key) }));
        string path = wp.Path(42, key);
        Assert.That(path, Is.EqualTo("./Custom/Download/WeddingProfile/" + expectedName));
        Assert.That(WeddingProfiles.FileOfPath(path), Is.EqualTo(expectedName));
        Assert.That(WeddingProfiles.FileOfPath("./Custom/Download/Profile/" + expectedName), Is.Null);

        // A failed download leaves Version (the answer stays the default), so a Version-keyed asker does not restart it
        const string missing = "data/profiles/wedding/43/gone.png";
        wp.Path(43, missing);
        int v = wp.Version;
        wp.Downloaded(missing, false);
        Assert.That(wp.Version, Is.EqualTo(v), "failed download");
        Assert.That(wp.Path(43, missing), Is.EqualTo("default_profile.png"));
    }

    [Test]
    public void ReadUploadFileDistinguishesMissingFromZeroByteAndOversized()
    {
        // CSoapClient::UploadPendingUgc (soapclient.cpp:124-130): missing -> null (file.Open),
        // 0 bytes or >= 0x100000 -> empty array so UploadPending reports error 0xd2 instead of success
        string dir = Path.Combine(Path.GetTempPath(), "ms2_ugc_upload_read_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string missing = Path.Combine(dir, "missing.png");
            string empty = Path.Combine(dir, "empty.png");
            string exactCap = Path.Combine(dir, "cap.png");
            string valid = Path.Combine(dir, "ok.png");
            File.WriteAllBytes(empty, Array.Empty<byte>());
            File.WriteAllBytes(exactCap, new byte[ProfileImages.MaxUploadSize]);
            File.WriteAllBytes(valid, new byte[] { 0x89, 0x50, 0x4E, 0x47 });

            Assert.That(ProfileImages.ReadUploadFile(missing), Is.Null);
            var emptyBytes = ProfileImages.ReadUploadFile(empty);
            Assert.That(emptyBytes, Is.Not.Null);
            Assert.That(emptyBytes, Is.Empty);
            var capBytes = ProfileImages.ReadUploadFile(exactCap);
            Assert.That(capBytes, Is.Not.Null);
            Assert.That(capBytes, Is.Empty);
            Assert.That(ProfileImages.ReadUploadFile(valid), Is.EqualTo(new byte[] { 0x89, 0x50, 0x4E, 0x47 }));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [TestCase(0)]
    [TestCase(ProfileImages.MaxUploadSize)]
    public void AsyncUploadZeroByteOrOversizedFailsWith0xd2AndNeverSendsMode12(int length)
    {
        var files = new FakeFiles();
        string imgPath = UgcManager.WeddingProfileFolder + "\\couple.png";
        var uploadFile = new UgcUploadFile();
        uploadFile.Set(imgPath, "couple.png", 10, 10);
        files.Data[imgPath] = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
        files.Data[uploadFile.ThumbnailDir] = new byte[] { 1, 2, 3, 4 };

        string sentWeddingKey = null;
        int failedSent = 0;
        int postCalls = 0;
        Action<byte[]> pendingRead = null;

        var m = new UgcManager(files, (GameTables)Activator.CreateInstance(typeof(GameTables), nonPublic: true)!)
        {
            Mode = () => 0,
            WeddingEnabled = () => true,
            WeddingProxyState = () => 2,
            HasLocalPlayer = () => true,
            User = () => new UgcUser(1, 100L, 42L),
            SendWeddingProfileKey = k => sentWeddingKey = k,
            SendUploadFailed = () => failedSent++,
            ReadFileAsync = (_, done) => pendingRead = done,
            Post = (_, _) => { postCalls++; return true; },
        };

        m.OpenWeddingProfileUpload();
        m.Current.File = uploadFile;
        Assert.That(m.StartUpload(), Is.EqualTo(0));
        Assert.That(pendingRead, Is.Not.Null);

        pendingRead(length == 0 ? Array.Empty<byte>() : new byte[length]);
        Assert.That(postCalls, Is.EqualTo(0), "must not POST invalid-size file");
        Assert.That(sentWeddingKey, Is.Null, "must not send Ugc mode 12 on 0-byte / >= 1 MiB file");
        Assert.That(failedSent, Is.EqualTo(1), "must send upload-failed (mode 0) on 0xd2");
        Assert.That(m.Locked, Is.False);
        Assert.That(m.Current, Is.Null);
    }
}
