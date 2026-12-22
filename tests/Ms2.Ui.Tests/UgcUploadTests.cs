using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The profile picture's upload (CUgcManager, ugcmanager_4.cpp): the folder's scan, the rows, the upload and its
/// answer, the terms box's tag, and the image headers (UgcImageInfo).</summary>
public class UgcUploadTests
{
    sealed class FakeFiles : IUgcFiles
    {
        public readonly List<UgcFileEntry> Entries = new();
        public readonly Dictionary<string, (int, int)?> Sizes = new();
        public readonly HashSet<string> OnDisk = new();
        public readonly Dictionary<string, byte[]> Data = new();
        public readonly List<string> Thumbnails = new(), Deleted = new(), Cleared = new(), Edited = new(), Calls = new();

        public IEnumerable<UgcFileEntry> List(string folder) => Entries;
        // ".\Custom\Thumbnail\a.png" and ".\Custom\Thumbnail/a.png" are one file
        static string N(string p) => p.Replace('/', '\\');
        public bool Exists(string path) => OnDisk.Contains(N(path));
        public long? WriteTime(string path) => null;
        public (int Width, int Height)? ImageSize(string path) => Sizes.TryGetValue(path, out var s) ? s : null;
        public int MakeThumbnail(string src, string dst, int size) { Thumbnails.Add($"{src}>{dst}@{size}"); OnDisk.Add(N(dst)); return 0; }
        public int ConvertTexture(string src, string dst, int size, bool png)
        {
            Calls.Add($"ConvertTexture:{src}>{dst}@{size}:png={png}");
            OnDisk.Add(N(dst));
            Data[N(dst)] = UgcUploadFormat.BuildDds(size, size, UgcUploadFormat.GetMipLevels(size, size), true, new byte[16]);
            return 0;
        }
        public int ConvertBanner(string src, string dst, int maxWidth, int maxHeight)
        {
            Calls.Add($"ConvertBanner:{src}>{dst}@{maxWidth}x{maxHeight}");
            OnDisk.Add(N(dst));
            Data[N(dst)] = new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0d, 0x0a, 0x1a, 0x0a };
            return 0;
        }
        public int ConvertIcon(string src, string dst, int size)
        {
            Calls.Add($"ConvertIcon:{src}>{dst}@{size}");
            OnDisk.Add(N(dst));
            Data[N(dst)] = new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0d, 0x0a, 0x1a, 0x0a, (byte)size };
            return 0;
        }
        public int CompressM2u(string src, string dst)
        {
            Calls.Add($"CompressM2u:{src}>{dst}");
            if (!Data.TryGetValue(N(src), out var raw)) return 0x53;
            OnDisk.Add(N(dst));
            Data[N(dst)] = UgcUploadFormat.CompressZlib(raw);
            return 0;
        }
        public void DeleteFiles(string folder) => Cleared.Add(folder);
        public bool Copy(string src, string dst) => false;
        public byte[] Read(string path) => Data.TryGetValue(N(path), out var d) ? d : null;
        public void Delete(string path) { Deleted.Add(path); OnDisk.Remove(N(path)); }
        public void OpenFolder(string folder) { }
        public void OpenInEditor(string path) => Edited.Add(path);
        public void PickImage(string dir, string filter, Action<string> picked) => picked("");

        public void Add(string name, long created, (int, int)? size, bool dir = false, string folder = UgcManager.ImageFolder)
        {
            Entries.Add(new UgcFileEntry(name, created, created, dir));
            Sizes[folder + "\\" + name] = size;
            OnDisk.Add(folder + "\\" + name);
        }
    }

    static GameTables Tables() => (GameTables)Activator.CreateInstance(typeof(GameTables), nonPublic: true)!;

    static (UgcManager, FakeFiles) Manager()
    {
        var files = new FakeFiles();
        var m = new UgcManager(files, Tables()) { HasLocalPlayer = () => true, InField = () => true, User = () => new UgcUser(1, 100, 200) };
        return (m, files);
    }

    [Test]
    public void ScanKeepsReadableImagesNewestFirst()
    {
        var (m, files) = Manager();
        files.Add("b.png", 10, (64, 64));
        files.Add("a.PNG", 10, (64, 64));        // the extension lowercased; equal times by name
        files.Add("new.jpg", 30, (64, 64));
        files.Add("c.dds", 20, (64, 64));
        files.Add("big.png", 40, (1025, 10));    // over UGCImgUploadSizeLimit
        files.Add("bad.png", 50, null);           // no image
        files.Add("d.bmp", 60, (64, 64));         // not .dds / .png / .jpg
        files.Add("sub.png", 70, (64, 64), dir: true);
        m.RefreshLocalFiles(UgcManager.ProfileKind);
        Assert.That(Enumerable.Range(0, m.FileCount).Select(i => m.GetFile(i).Name), Is.EqualTo(new[] { "new.jpg", "c.dds", "a.PNG", "b.png" }));
        Assert.That(files.Cleared, Is.EqualTo(new[] { UgcManager.ThumbnailFolder }));

        m.RefreshLocalFiles(UgcManager.ProfileKind);    // the same list: the thumbnails stay
        Assert.That(files.Cleared, Has.Count.EqualTo(1));
    }

    [Test]
    public void RowsMakeMissingThumbnails()
    {
        var (m, files) = Manager();
        files.Add("a.png", 2, (64, 64));
        files.Add("b.png", 1, (64, 64));
        m.RefreshLocalFiles(UgcManager.ProfileKind);
        var rows = m.Rows(16, 0);
        Assert.That(rows.Select(r => r["fileName"]), Is.EqualTo(new[] { "a.png", "b.png" }));
        Assert.That(rows[0]["imgPath"], Is.EqualTo("./Custom/Thumbnail/a.png"));
        Assert.That(files.Thumbnails, Is.EqualTo(new[]
        {
            UgcManager.ImageFolder + "\\a.png>" + UgcManager.ThumbnailFolder + "\\a.png@107",
            UgcManager.ImageFolder + "\\b.png>" + UgcManager.ThumbnailFolder + "\\b.png@107",
        }));
        m.Rows(16, 0);      // on disk now: not made again
        Assert.That(files.Thumbnails, Has.Count.EqualTo(2));
        Assert.That(m.Rows(16, 1).Select(r => r["fileName"]), Is.EqualTo(new[] { "b.png" }));
    }

    [Test]
    public void ModeOneRefusesTheUpload()
    {
        var (m, _) = Manager();
        var notices = new List<int>();
        m.Mode = () => 1;
        m.CommonNotice = notices.Add;
        m.OpenProfileUpload();
        Assert.That(notices, Is.EqualTo(new[] { 0x2e7 }));
        Assert.That(m.Current, Is.Null);
    }

    [Test]
    public void OpenProfileUploadTogglesTheDialog()
    {
        var (m, _) = Manager();
        var toggled = new List<int>();
        var closed = new List<int>();
        m.ToggleDialog = toggled.Add;
        m.CloseDialog = closed.Add;
        m.OpenProfileUpload();
        Assert.That(toggled, Is.EqualTo(new[] { 0x4e56 }));
        Assert.That(closed, Is.EqualTo(new[] { 0x4e69, 0x4e70 }));
        Assert.That(m.Current.Kind, Is.EqualTo(5));
        Assert.That(m.Current.Viewer, Is.InstanceOf<ProfileUploadViewer>());
        Assert.That(m.Current.Viewer.Value, Is.EqualTo(200));
    }

    [Test]
    public void UploadPostsTheThumbnailAndSendsTheAnswerText()
    {
        var (m, files) = Manager();
        files.Add("a.png", 1, (64, 64));
        m.OpenProfileUpload();
        m.RefreshLocalFiles(5);
        m.Current.File = m.GetFile(0);
        string thumb = m.GetFile(0).ThumbnailDir;
        files.Data[thumb.Replace('/', '\\')] = new byte[] { 1, 2, 3 };
        byte[] posted = null;
        Action<string> answer = null;
        m.Post = (body, done) => { posted = body; answer = done; return true; };
        var keys = new List<string>();
        int failed = 0;
        m.SendProfileKey = keys.Add;
        m.SendUploadFailed = () => failed++;

        Assert.That(m.StartUpload(), Is.EqualTo(0));
        Assert.That(m.Locked, Is.True);
        Assert.That(posted, Is.EqualTo(ProfileImages.UploadBody(1, 5, 100, 200, 0, 200, new byte[] { 1, 2, 3 })));
        Assert.That(m.StartUpload(), Is.EqualTo(4));        // locked while the post is out

        answer("data/profiles/avatar/200/x.png");           // the text is sent whatever the answer's code was
        Assert.That(keys, Is.EqualTo(new[] { "data/profiles/avatar/200/x.png" }));
        Assert.That(files.Deleted, Is.EqualTo(new[] { thumb }));
        Assert.That(failed, Is.EqualTo(0));
        Assert.That(m.Current, Is.Null);
        Assert.That(m.Locked, Is.False);
    }

    [Test]
    public void UploadErrorsUnlock()
    {
        var (m, files) = Manager();
        files.Add("a.png", 1, (64, 64));
        m.OpenProfileUpload();
        Assert.That(m.StartUpload(), Is.EqualTo(0xb));      // no file picked
        Assert.That(m.Current, Is.Null);

        int failed = 0;
        m.SendUploadFailed = () => failed++;
        m.OpenProfileUpload();
        m.RefreshLocalFiles(5);
        m.Current.File = m.GetFile(0);
        files.Data[m.GetFile(0).ThumbnailDir.Replace('/', '\\')] = new byte[0x100000];
        Assert.That(m.StartUpload(), Is.EqualTo(0));        // 0xd2 comes as the post's answer
        Assert.That(failed, Is.EqualTo(1));
        Assert.That(m.Current, Is.Null);

        m.OpenProfileUpload();
        m.RefreshLocalFiles(5);
        m.Current.File = m.GetFile(0);
        files.Data[m.GetFile(0).ThumbnailDir.Replace('/', '\\')] = new byte[] { 1 };
        m.Post = (_, _) => false;                           // not SOAP mode 2
        m.StartUpload();
        Assert.That(failed, Is.EqualTo(2));
        Assert.That(m.Locked, Is.False);
    }

    [Test]
    public void ResultMessagesSkipZeroAndBlock()
    {
        Assert.That(UgcManager.ResultMessage(0), Is.EqualTo(""));
        Assert.That(UgcManager.ResultMessage(0x7a), Is.EqualTo(""));
    }

    [Test]
    public void PaintOpensOnlyPngAndJpg()
    {
        var (m, files) = Manager();
        files.Add("a.dds", 2, (64, 64));
        files.Add("b.png", 1, (64, 64));
        var notices = new List<int>();
        m.CommonNotice = notices.Add;
        m.RefreshLocalFiles(5);
        // OpenFileInPaint (ugcmanager_4.cpp:1358): false without a file or for another type with the notice, true once opened
        Assert.That(m.OpenFileInPaint(0), Is.False);
        Assert.That(m.OpenFileInPaint(1), Is.True);
        Assert.That(m.OpenFileInPaint(7), Is.False, "no such file");
        Assert.That(notices, Is.EqualTo(new[] { 0x2de }));
        Assert.That(files.Edited, Is.EqualTo(new[] { UgcManager.ImageFolder + "\\b.png" }));
        Assert.That(m.OpenFileInPaint(0, false), Is.True, "without the notice the type is not tested");
        Assert.That(notices, Has.Count.EqualTo(1));
    }

    [Test]
    public void TermsTagGivesTheCheckBox()
    {
        Assert.That(MessageBoxQueue.TermsAgreed("terms,checkbox0:true"), Is.True);
        Assert.That(MessageBoxQueue.TermsAgreed("terms,checkbox0:false"), Is.False);
        Assert.That(MessageBoxQueue.TermsAgreed("terms"), Is.False);
        Assert.That(MessageBoxQueue.TermsAgreed("noexist"), Is.False);
    }

    // ---- UgcImageInfo -----------------------------------------------------------------------------------------------

    static (int, int)? Size(byte[] b) => UgcImageInfo.Size(new MemoryStream(b));

    [Test]
    public void PngSizeFromIhdr()
    {
        var b = new byte[33];
        new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R',
            0, 0, 1, 0, 0, 0, 0, 0x6b }.CopyTo(b, 0);
        Assert.That(Size(b), Is.EqualTo((256, 107)));
    }

    [Test]
    public void DdsSizeFromHeader()
    {
        var b = new byte[128];
        "DDS "u8.ToArray().CopyTo(b, 0);
        BitConverter.GetBytes(124).CopyTo(b, 4);
        BitConverter.GetBytes(64).CopyTo(b, 12);      // height
        BitConverter.GetBytes(512).CopyTo(b, 16);     // width
        Assert.That(Size(b), Is.EqualTo((512, 64)));
    }

    [Test]
    public void JpegSizeFromTheFirstFrame()
    {
        var b = new List<byte> { 0xff, 0xd8 };
        b.AddRange(new byte[] { 0xff, 0xe0, 0, 4, 0, 0 });                 // APP0
        b.AddRange(new byte[] { 0xff, 0xc4, 0, 3, 0 });                    // DHT: not a frame
        b.AddRange(new byte[] { 0xff, 0xc2, 0, 11, 8, 0x01, 0x2c, 0x00, 0xc8, 1, 1, 0x11, 0 });     // SOF2: 300 high, 200 wide
        Assert.That(Size(b.ToArray()), Is.EqualTo((200, 300)));
    }

    [Test]
    public void OtherFilesHaveNoSize()
    {
        Assert.That(Size(new byte[] { 0x42, 0x4d, 0, 0, 0, 0, 0, 0 }), Is.Null);
        Assert.That(Size(new byte[] { 0x89, (byte)'P' }), Is.Null);
        Assert.That(Size(new byte[] { 0xff, 0xd8, 0xff, 0xda, 0, 2 }), Is.Null);
    }

    /// <summary>SaveUgcThumbnailImage (ugcmanager_1.cpp:914): 0xc without the player, 0x16 for a failed write, else
    /// Custom\Image\cmr_&lt;time&gt;.png and its icon.</summary>
    [Test]
    public void TheCameraSnapshotIsSavedUnderTheImageFolderWithItsIcon()
    {
        var (m, files) = Manager();
        var writes = new List<string>();
        bool ok = false;
        m.Now = () => 1733480000;
        m.SaveBuffer = (path, l, t, r, b) => { writes.Add($"{path}:{l},{t},{r},{b}"); if (ok) files.OnDisk.Add(path); return ok; };
        Assert.That(m.SaveUgcThumbnailImage(1, 2, 11, 22), Is.EqualTo((0x16, (string)null)), "the write failed");
        ok = true;
        Assert.That(m.SaveUgcThumbnailImage(1, 2, 11, 22), Is.EqualTo((0, "cmr_1733480000.png")));
        Assert.That(writes[1], Is.EqualTo(@".\Custom\Image\cmr_1733480000.png:1,2,11,22"));
        Assert.That(files.Thumbnails, Has.Count.EqualTo(1).And.Some.StartsWith(@".\Custom\Image\cmr_1733480000.png>"), "ConvertIconFile");
        m.HasLocalPlayer = () => false;
        Assert.That(m.SaveUgcThumbnailImage(1, 2, 11, 22).Result, Is.EqualTo(0xc), "no local player");
        Assert.That(writes, Has.Count.EqualTo(2));
    }

    // ---- the guild mark (OpenGuildMarkUpload @0x14187ffe0, kind 6: the game server takes it first) ----------------------

    static (UgcManager, FakeFiles, List<UgcUploadCtrl> Sent, List<UgcUploadCtrl> Confirmed) GuildMark(long guildId = 77)
    {
        var (m, files) = Manager();
        var sent = new List<UgcUploadCtrl>();
        var confirmed = new List<UgcUploadCtrl>();
        m.GuildId = () => guildId;
        m.SendUpload = sent.Add;
        m.SendConfirm = confirmed.Add;
        m.OpenGuildMarkUpload();
        return (m, files, sent, confirmed);
    }

    [Test]
    public void OpenGuildMarkUploadNeedsAGuild()
    {
        var (m, _, _, _) = GuildMark(0);
        Assert.That(m.Current, Is.Null);
        var (g, _, _, _) = GuildMark();
        Assert.That((g.Current.Kind, g.Current.Dialog), Is.EqualTo((6, 0x4e56)));
        Assert.That(g.Current.Viewer, Is.InstanceOf<GuildMarkUploadViewer>());
        Assert.That(g.Current.Viewer.Value, Is.EqualTo(77));
    }

    [Test]
    public void GuildMarkGoesToTheGameServerFirstThenPostsThenConfirms()
    {
        var (m, files, sent, confirmed) = GuildMark();
        files.Add("mark.png", 1, (64, 64), folder: UgcManager.FolderOf(6));
        m.RefreshLocalFiles(6);
        m.Current.File = m.GetFile(0);
        files.Data[m.GetFile(0).ThumbnailDir.Replace('/', '\\')] = new byte[] { 1, 2, 3 };
        byte[] posted = null;
        Action<string> answer = null;
        m.Post = (body, done) => { posted = body; answer = done; return true; };

        Assert.That(m.StartUpload(), Is.EqualTo(0));
        Assert.That(sent, Has.Count.EqualTo(1), "SendUGCMode1 before any post");
        Assert.That(posted, Is.Null);
        Assert.That(m.Locked, Is.True);

        Assert.That(m.OnUploadAccepted(6, 0x2a, "42"), Is.EqualTo(0));
        Assert.That((m.Current.Uid, m.Current.Name, m.Current.UploadType), Is.EqualTo((0x2aL, "42", 1)));
        Assert.That(posted, Is.Not.Null, "the thumbnail is posted once the server took the upload");

        answer("ugc/guild/42.png");
        Assert.That(confirmed, Has.Count.EqualTo(1), "SendUGCMode3 with the posted path");
        Assert.That(confirmed[0].Path, Is.EqualTo("ugc/guild/42.png"));
        Assert.That(m.Locked, Is.True, "locked until the mode 4 answer");

        Assert.That(m.OnUploadPath(6, 0x2a, "ugc/guild/42.png"), Is.EqualTo(0));
        Assert.That((m.Locked, m.Current), Is.EqualTo((false, (UgcUploadCtrl)null)));
    }

    [Test]
    public void GuildMarkAnswersOfAnotherKindOrUidAreRefused()
    {
        var (m, files, _, _) = GuildMark();
        files.Add("mark.png", 1, (64, 64), folder: UgcManager.FolderOf(6));
        m.RefreshLocalFiles(6);
        m.Current.File = m.GetFile(0);
        m.StartUpload();
        Assert.That(m.OnUploadAccepted(5, 0x2a, "42"), Is.EqualTo(0x5b));
        Assert.That(m.Current, Is.Null, "a nonzero result unlocks and clears");

        (m, files, _, _) = GuildMark();
        files.Add("mark.png", 1, (64, 64), folder: UgcManager.FolderOf(6));
        m.RefreshLocalFiles(6);
        m.Current.File = m.GetFile(0);
        m.StartUpload();
        m.Post = (_, _) => true;
        files.Data[m.GetFile(0).ThumbnailDir.Replace('/', '\\')] = new byte[] { 1 };
        m.OnUploadAccepted(6, 0x2a, "42");
        Assert.That(m.OnUploadPath(6, 0x2b, ""), Is.EqualTo(0x5c));
        Assert.That(m.Current, Is.Null);
    }

    // ---- the guild poster (OpenGuildPosterUpload @0x141880230, kind 8: the game server takes it first) ------------------

    [Test]
    public void OpenGuildPosterUploadTakesTheObjectNameAndPosterIndexWithoutTheBlockCheck()
    {
        var (m, _) = Manager();
        var notices = new List<int>(); var toggled = new List<int>();
        m.CommonNotice = notices.Add; m.ToggleDialog = toggled.Add;
        m.Mode = () => 1;
        m.GuildId = () => 77;
        m.OpenGuildPosterUpload("poster_a", 3);
        Assert.That((notices.Single(), m.Current), Is.EqualTo((0x2e7, (UgcUploadCtrl)null)), "mode 1: notice 0x2e7");
        m.Mode = () => 0;
        m.DialogOpen = id => id == UgcManager.UploadDialogId;
        m.OpenGuildPosterUpload("poster_a", 3);
        Assert.That(m.Current, Is.Null, "OpenExclusiveUploadDialog refuses an open 0x4e56");
        m.DialogOpen = _ => false;
        m.GuildId = () => 0;
        m.OpenGuildPosterUpload("poster_a", 3);
        Assert.That(m.Current, Is.Null, "no guild");
        m.GuildId = () => 77;
        m.ActionBlocked = _ => true;
        m.OpenGuildPosterUpload("poster_a", 3);
        Assert.That((m.Current.Kind, m.Current.Dialog), Is.EqualTo((8, 0x4e56)), "no blocked action check, unlike the mark");
        Assert.That(toggled, Is.EqualTo(new[] { 0x4e56 }));
        var v = (GuildPosterUploadViewer) m.Current.Viewer;
        Assert.That((v.GuildId, v.Name, v.Index, v.Value, v.Id), Is.EqualTo((77L, "poster_a", 3, 0L, 0x6b)));
    }

    [Test]
    public void TheGuildPosterViewerPreviewsOnItsPosterAndGoesToTheGameServerFirst()
    {
        var (m, files) = Manager();
        var shown = new List<(string, string)>(); var restored = new List<string>(); var sent = new List<UgcUploadCtrl>();
        m.GuildPosterPreview = (n, p) => shown.Add((n, p));
        m.GuildPosterRestore = restored.Add;
        m.SendUpload = sent.Add;
        m.GuildId = () => 77;
        m.OpenGuildPosterUpload("poster_a", 3);
        files.Add("poster.png", 1, (64, 64), folder: UgcManager.FolderOf(8));
        m.RefreshLocalFiles(8);
        var file = m.GetFile(0);
        var v = m.Current.Viewer;
        m.GuildId = () => 0;
        Assert.That(v.Preview(file), Is.False, "no guild");
        m.GuildId = () => 77;
        Assert.That(v.Preview(null), Is.False);
        Assert.That(v.Preview(file), Is.True);
        Assert.That(m.Current.File, Is.SameAs(file));
        Assert.That(shown, Is.EqualTo(new[] { ("poster_a", file.ThumbnailPath) }), "FUN_141403180(thumbnail) on FindProp(name)");
        v.Restore();
        Assert.That(restored, Is.EqualTo(new[] { "poster_a" }));

        Assert.That(m.StartUpload(), Is.EqualTo(0));
        Assert.That(sent.Single().Viewer, Is.SameAs(v), "SendUGCMode1 before any post (kind 8 is server first)");
        Assert.That(m.Current.PrepareUploadByKind(files), Is.EqualTo(0));
        Assert.That(m.Current.Result, Is.EqualTo(file.ThumbnailDir), "kind 8 posts the 107x107 thumbnail");
    }

    [Test]
    public void GuildMarkBlockedUploadSendsNothing()
    {
        var (m, files, sent, _) = GuildMark();
        files.Add("mark.png", 1, (64, 64), folder: UgcManager.FolderOf(6));
        m.RefreshLocalFiles(6);
        m.Current.File = m.GetFile(0);
        m.ActionBlocked = a => a == UgcManager.UploadAction;
        Assert.That(m.StartUpload(), Is.EqualTo(0x7a));
        Assert.That(sent, Is.Empty);
        Assert.That(m.Locked, Is.False);
    }

    [Test]
    public void ItemUploadRunsServerPacketThenChainedIconThenM2uThenConfirm()
    {
        // CUgcManager::SendItemUpload (@0x141881b90, ugcmanager_4.cpp:1110), PrepareUploadByKind (ugcviewerequip.cpp:1501),
        // UploadPendingUgc (soapclient.cpp:99): SendUGCMode1 -> Mode 2 -> HTTP icon (0xc9) -> HTTP m2u (kind 1) -> SendUGCMode3 -> Mode 4.
        var (m, files) = Manager();
        var events = new List<string>();
        var pendingAnswers = new Queue<Action<string>>();
        var postedBodies = new List<byte[]>();
        m.SendUpload = c =>
        {
            var iv = (UgcItemViewer)c.Viewer;
            events.Add($"mode1:kind={c.Kind},id={iv.ItemId},count={iv.Count},name={iv.Name},price={iv.Price},flags={iv.Flags}");
        };
        m.SendConfirm = c => events.Add($"mode3:uid={c.Uid},path={c.Path}");
        m.Post = (body, done) =>
        {
            postedBodies.Add(body);
            // UploadBody writes i32 kind at byte offset 4
            int kind = BitConverter.ToInt32(body, 4);
            long extra = BitConverter.ToInt64(body, 32);
            events.Add($"http:kind=0x{kind:x},extra={extra}");
            pendingAnswers.Enqueue(done);
            return true;
        };

        Assert.That(m.OpenEquipUpload(), Is.True);
        files.Add("shirt.png", 1, (512, 512), folder: UgcManager.FolderOf(1));
        m.RefreshLocalFiles(1);
        m.Current.Kind = 1;
        m.Current.Viewer = new UgcItemViewer(m, 1, 11300001, 42);
        m.Current.File = m.GetFile(0);
        // Capture file exists on disk (e.g. from thumbnail capture) so chained icon upload 0xc9 runs first
        files.OnDisk.Add(UgcManager.UploadIconPath);
        files.Data[UgcManager.UploadIconPath] = new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0d, 0x0a, 0x1a, 0x0a };

        Assert.That(m.SendItemUpload(1, 2, "MyShirt", 500, 1), Is.EqualTo(1));
        Assert.That(events, Is.EqualTo(new[] { "mode1:kind=1,id=11300001,count=2,name=MyShirt,price=500,flags=1" }));
        Assert.That(postedBodies, Is.Empty, "no HTTP post before server mode 2");

        Assert.That(m.OnUploadAccepted(1, 0x1234, "guid"), Is.EqualTo(0));
        // Chained 48x48 icon posted first, with Viewer.Value == ItemId (11300001, ugcviewerequip.cpp:1305)
        Assert.That(events, Has.Count.EqualTo(2));
        Assert.That(events[1], Is.EqualTo("http:kind=0xc9,extra=11300001"));
        Assert.That(files.Calls, Does.Contain($"ConvertTexture:{UgcManager.FolderOf(1)}\\shirt.png>{UgcManager.UploadDdsPath}@512:png=False"));
        Assert.That(files.Calls, Does.Contain($"CompressM2u:{UgcManager.UploadDdsPath}>{UgcManager.UploadM2uPath}"));
        Assert.That(files.Deleted, Does.Contain(UgcManager.UploadDdsPath), "temp .dds deleted after .m2u compress");

        // Icon HTTP upload completes -> main .m2u upload starts
        pendingAnswers.Dequeue()("itemicon/ms2/01/11300001/4660.png");
        Assert.That(events, Has.Count.EqualTo(3));
        Assert.That(events[2], Is.EqualTo("http:kind=0x1,extra=11300001"));
        // Verify payload starts with RFC 1950 zlib stream (after 48-byte UploadBody header)
        Assert.That(UgcUploadFormat.IsZlib(postedBodies[1].AsSpan(48)), Is.True);

        // Main HTTP upload completes -> SendUGCMode3 confirm with main answer path
        pendingAnswers.Dequeue()("item/ms2/01/11300001/4660.m2u");
        Assert.That(events, Has.Count.EqualTo(4));
        Assert.That(events[3], Is.EqualTo("mode3:uid=4660,path=item/ms2/01/11300001/4660.m2u"));
        Assert.That(m.Locked, Is.True);

        Assert.That(m.OnUploadPath(1, 0x1234, "item/ms2/01/11300001/4660.m2u"), Is.EqualTo(0));
        Assert.That((m.Locked, m.Current), Is.EqualTo((false, (UgcUploadCtrl)null)));
    }

    [Test]
    public void BlueprintUploadSavesIconThenUploadsChainedIconAndBannerPng()
    {
        // SaveIconImage (@0x14186cc30, ugcmanager_1.cpp:1013) + FUN_14188ff10 (ugcmanager_4.cpp:3931) + ConvertBanner (384x240 PNG)
        var (m, files) = Manager();
        var events = new List<string>();
        var answers = new Queue<Action<string>>();
        var bag = new Ms2.Net.Packets.EquipItem { Id = 35200000, Uid = 9001, HasUgc = true, Blueprint = new Ms2.Net.Packets.UgcBlueprint() };
        m.FindItem = uid => uid == 9001 ? bag : null;
        m.SendUpload = c =>
        {
            var bv = (UgcBlueprintImageViewer)c.Viewer;
            events.Add($"mode1:kind={c.Kind},bp={bv.BlueprintUid},item={bv.ItemUid},id={bv.ItemId},name={bv.Name}");
        };
        m.SendConfirm = c => events.Add($"mode3:uid={c.Uid},path={c.Path}");
        m.Post = (body, done) =>
        {
            int kind = BitConverter.ToInt32(body, 4);
            long extra = BitConverter.ToInt64(body, 32);
            events.Add($"http:kind=0x{kind:x},extra={extra}");
            answers.Enqueue(done);
            return true;
        };

        files.Add("icon.png", 1, (128, 128));
        files.Add("banner.png", 2, (800, 600));
        Assert.That(m.SaveIconImage(UgcManager.ImageFolder + "\\icon.png"), Is.EqualTo(0));
        Assert.That(files.Calls, Does.Contain($"ConvertIcon:{UgcManager.ImageFolder}\\icon.png>{UgcManager.UploadIconPath}@48"));

        var viewer = new UgcBlueprintImageViewer(m) { Name = "Cozy" };
        var ctrl = new UgcUploadCtrl { Kind = UgcManager.BlueprintKind, Dialog = UgcManager.BlueprintDialogId, Viewer = viewer, User = m.User() };
        m.RefreshLocalFiles(UgcManager.BlueprintKind);
        ctrl.File = m.GetFile(0);   // banner.png (newest)
        m.SetCurrentUpload(ctrl);

        Assert.That(m.OnBlueprintCreated(true, 9001, new Ms2.Net.Packets.UgcBlueprint { Uid = 777 }), Is.True);
        Assert.That(events, Is.EqualTo(new[] { "mode1:kind=9,bp=777,item=9001,id=35200000,name=Cozy" }));

        Assert.That(m.OnUploadAccepted(9, 555, "bp555"), Is.EqualTo(0));
        Assert.That(files.Calls, Does.Contain($"ConvertBanner:{UgcManager.ImageFolder}\\banner.png>{UgcManager.ConvertFolder}\\banner.png@384x240"));
        Assert.That(events[1], Is.EqualTo("http:kind=0xd1,extra=777"));

        answers.Dequeue()("blueprint/ms2/01/555/555_icon.png");
        Assert.That(events[2], Is.EqualTo("http:kind=0x9,extra=777"));

        answers.Dequeue()("blueprint/ms2/01/555/555.png");
        Assert.That(events[3], Is.EqualTo("mode3:uid=555,path=blueprint/ms2/01/555/555.png"));
    }

    /// <summary>FUN_14188ff10 (ugcmanager_4.cpp:3952): the accepted blueprint goes on the bag item (SetBlueprint), so that item's
    /// blueprint uid is the new one whatever the item add carried, and a later edit of it sends that uid.</summary>
    [Test]
    public void TheAcceptedBlueprintGoesOnTheBagItem()
    {
        var (m, _) = Manager();
        var bag = new Ms2.Net.Packets.EquipItem { Id = 35200000, Uid = 9001, HasUgc = true, Blueprint = new Ms2.Net.Packets.UgcBlueprint { Uid = 5 } };
        m.FindItem = uid => uid == 9001 ? bag : null;
        m.SendUpload = _ => { };
        var viewer = new UgcBlueprintImageViewer(m);
        m.SetCurrentUpload(new UgcUploadCtrl { Kind = UgcManager.BlueprintKind, Dialog = UgcManager.BlueprintDialogId, Viewer = viewer, User = m.User() });
        var bp = new Ms2.Net.Packets.UgcBlueprint { Uid = 777, Length = 10, Width = 10, Height = 5, CharacterName = "Ann" };
        Assert.That(m.OnBlueprintCreated(true, 9001, bp), Is.True);
        Assert.That(bag.Blueprint, Is.SameAs(bp));
        Assert.That(bag.Blueprint.Uid, Is.EqualTo(777L), "Item.BlueprintUid reads it");
        Assert.That((viewer.BlueprintUid, viewer.ItemUid, viewer.ItemId), Is.EqualTo((777L, 9001L, 35200000)));
    }

    /// <summary>FUN_14188ff10's exceptions 2 and 5: an item not in the bag, or one without a UGC block, closes dialog 0x4f7b with
    /// "error add blueprint" and sets nothing.</summary>
    [Test]
    public void ABlueprintForAnItemWithoutAUgcBlockIsAnError()
    {
        var (m, _) = Manager();
        var plain = new Ms2.Net.Packets.EquipItem { Id = 35200000, Uid = 9001 };
        m.FindItem = uid => uid == 9001 ? plain : null;
        var closed = new List<int>(); var notices = new List<string>();
        m.CloseDialog = closed.Add; m.Notice = notices.Add;
        m.SendUpload = _ => Assert.Fail("no upload");
        m.SetCurrentUpload(new UgcUploadCtrl { Kind = UgcManager.BlueprintKind, Dialog = UgcManager.BlueprintDialogId, Viewer = new UgcBlueprintImageViewer(m), User = m.User() });
        Assert.That(m.OnBlueprintCreated(true, 9001, new Ms2.Net.Packets.UgcBlueprint { Uid = 777 }), Is.False);
        Assert.That(m.OnBlueprintCreated(true, 9002, new Ms2.Net.Packets.UgcBlueprint { Uid = 777 }), Is.False);
        Assert.That(plain.Blueprint, Is.Null);
        Assert.That(closed, Is.EqualTo(new[] { UgcManager.BlueprintDialogId, UgcManager.BlueprintDialogId }));
        Assert.That(notices, Is.EqualTo(new[] { "error add blueprint", "error add blueprint" }));
    }

    /// <summary>The server's side of a paid item design: the price goes at Mode 1, the item comes with the confirm (Mode 3),
    /// a failed post (Mode 0) gives the price back. Posts are answered by the test.</summary>
    sealed class PaidUploads
    {
        public readonly UgcManager M;
        public readonly FakeFiles Files;
        public int Price, Items, Refunds, Cancelled;
        public Action<string> Answer;
        public bool Open = true;

        public PaidUploads()
        {
            (M, Files, _) = ItemUpload();
            M.DialogOpen = id => Open && id == UgcManager.EquipDialogId;
            M.SendUpload = _ => Price += 500;
            M.SendConfirm = _ => Items++;
            M.SendUploadFailed = () => { Refunds++; Price -= 500; };
            M.CancelPosts = () => Cancelled++;
            M.Post = (_, done) => { Answer = done; return true; };
        }

        public void Make() => Assert.That(M.SendItemUpload(1, 1, "A", 500, 0), Is.EqualTo(1));
        public void Accept() => Assert.That(M.OnUploadAccepted(1, 10, "10"), Is.EqualTo(0));
        /// <summary>The design window's Close (vfunc_67 @0x141b3cea0): closed, then OnUploadResult(0x4e69).</summary>
        public void CloseWindow() { Open = false; M.OnUploadResult(UgcManager.EquipDialogId); }
        public void AnswerPosts(string text = "item/ms2/01/11300001/10.m2u")
        {
            for (int i = 0; i < 3 && Answer != null; i++) { var a = Answer; Answer = null; a(text); }
        }
        public (int, int) Money => (Price, Items);
    }

    [Test]
    public void ClosingTheDesignWindowWhileThePaidImagePostsStillConfirms()
    {
        // CUgcManager::OnUploadResult (@0x141880ec0, ugcmanager_4.cpp:960-985) drops the upload only when m_nType == 0
        var p = new PaidUploads();
        p.Make();
        p.Accept();
        p.CloseWindow();
        Assert.That((p.Cancelled, p.M.Locked), Is.EqualTo((0, true)));
        p.AnswerPosts();
        Assert.That((p.Money, p.Cancelled), Is.EqualTo(((500, 1), 0)));
        p.M.OnUploadPath(1, 10, "item/ms2/01/11300001/10.m2u");
        Assert.That((p.M.Locked, p.M.Current), Is.EqualTo((false, (UgcUploadCtrl)null)));
    }

    [Test]
    public void ClosingTheDesignWindowWhileThePaidImageIsPreparedStillConfirms()
    {
        var p = new PaidUploads();
        Action<UgcPrepareOutcome> prepared = null;
        p.M.PrepareUploadAsync = (_, _, _, done) => prepared = done;
        p.Make();
        p.Accept();
        p.CloseWindow();
        prepared(new UgcPrepareOutcome(0, UgcManager.UploadM2uPath, null));
        p.AnswerPosts();
        Assert.That(p.Money, Is.EqualTo((500, 1)));
    }

    [Test]
    public void AFailedPostAfterTheWindowClosedTellsTheServerOnce()
    {
        var p = new PaidUploads();
        p.Make();
        p.Accept();
        p.CloseWindow();
        p.M.OnUploaded(p.M.Current, 1, "");
        Assert.That((p.Money, p.Refunds, p.M.Locked), Is.EqualTo(((0, 0), 1, false)));
    }

    [Test]
    public void ClosingTheDesignWindowBeforeTheServersAnswerKeepsThePaidUpload()
    {
        // a deviation: the client drops an upload of type 0 here, which loses the price Mode 1 took
        var p = new PaidUploads();
        p.Make();
        p.CloseWindow();
        Assert.That((p.M.Locked, p.M.Current != null), Is.EqualTo((true, true)));
        p.Accept();
        p.AnswerPosts();
        Assert.That((p.Money, p.Cancelled), Is.EqualTo(((500, 1), 0)));
    }

    [Test]
    public void ClosingTheDesignWindowBeforeMakeDropsTheUpload()
    {
        var p = new PaidUploads();
        p.CloseWindow();
        Assert.That((p.M.Locked, p.M.Current, p.Money), Is.EqualTo((false, (UgcUploadCtrl)null, (0, 0))));
    }

    [Test]
    public void AFailedPostOfAnUploadClosedBeforeTheServersAnswerTellsTheServerOnce()
    {
        var p = new PaidUploads();
        p.Make();
        p.CloseWindow();
        p.M.Post = (_, _) => false;
        p.Accept();
        Assert.That((p.Money, p.Refunds, p.M.Locked), Is.EqualTo(((0, 0), 1, false)));
    }

    [Test]
    public void ARefusalThatClosesTheWindowDropsTheUpload()
    {
        // FUN_14188f450's 0x8b closes the design window; nothing was taken, so the upload goes as in the client
        var p = new PaidUploads();
        p.M.CloseDialog = id => { if (id == UgcManager.EquipDialogId && p.Open) p.CloseWindow(); };
        p.M.SendUpload = _ => { };
        p.Make();
        p.M.OnUploadError(1, 0x8b);
        Assert.That((p.M.Locked, p.M.Current, p.Money), Is.EqualTo((false, (UgcUploadCtrl)null, (0, 0))));
    }

    [TestCase(false), TestCase(true)]
    public void AnUploadTheServerNeverAnswersIsReleasedOnceItsWindowIsClosed(bool confirmed)
    {
        // some servers refuse Mode 1 with a notice only; an open window keeps its upload, a running post is never dropped
        var p = new PaidUploads();
        long now = 5;
        p.M.Clock = () => now;
        p.Make();
        if (confirmed)
        {
            p.Accept();
            now += 60_000;      // a slow post
            p.CloseWindow();
            p.M.Update();
            Assert.That(p.M.Locked, Is.True, "a post runs");
            p.AnswerPosts();
            Assert.That(p.Money, Is.EqualTo((500, 1)));
        }
        now += UgcManager.AnswerWaitMs - 1;
        if (!confirmed) { p.M.Update(); p.CloseWindow(); }
        p.M.Update();
        Assert.That(p.M.Locked, Is.True, "still waiting");
        now++;
        p.M.Update();
        Assert.That((p.M.Locked, p.M.Current), Is.EqualTo((false, (UgcUploadCtrl)null)));
        Assert.That(p.M.OpenEquipUpload(), Is.True);
    }

    [Test]
    public void NoOpenReplacesALockedUpload()
    {
        // SetCurrentUpload (@0x141882450, ugcmanager_4.cpp:1263-1267) asserts while m_bLocked: every open keeps the paid upload
        var opens = new (string Name, Action<UgcManager> Run)[]
        {
            ("profile", m => m.OpenProfileUpload()), ("wedding", m => m.OpenWeddingProfileUpload()),
            ("guild mark", m => m.OpenGuildMarkUpload()), ("guild poster", m => m.OpenGuildPosterUpload("poster", 0)),
            ("item design", m => m.OpenEquipUpload()), ("next item design", m => m.BeginUpload()),
            ("set", m => m.SetCurrentUpload(new UgcUploadCtrl { Kind = UgcManager.BlueprintKind })), ("clear", m => m.SetCurrentUpload(null)),
            ("in dialog", m => m.ShowUploadInDialog(new UgcUploadCtrl { Kind = UgcManager.BlueprintKind })),
        };
        Assert.Multiple(() =>
        {
            foreach (bool accepted in new[] { false, true })
                foreach (var (name, run) in opens)
                {
                    var p = new PaidUploads();
                    int windows = 0;
                    p.M.GuildId = () => 7;
                    p.M.WeddingEnabled = () => true;
                    p.M.BlueprintFeatureOn = () => true;
                    p.M.ToggleDialog = _ => windows++;
                    p.M.CloseDialog = _ => windows++;
                    p.Make();
                    if (accepted) p.Accept();
                    var paid = p.M.Current;
                    p.Open = false;
                    run(p.M);
                    Assert.That((p.M.Current == paid, windows), Is.EqualTo((true, 0)), $"{name}, accepted {accepted}");
                    if (p.M.Current != paid) continue;
                    if (!accepted) p.Accept();
                    p.AnswerPosts();
                    Assert.That(p.Money, Is.EqualTo((500, 1)), $"{name}, accepted {accepted}");
                }
        });
    }

    [Test]
    public void ASecondMakeWhileTheFirstIsLockedPaysNothing()
    {
        var p = new PaidUploads();
        p.Make();
        p.M.StartUpload();
        p.Accept();
        p.M.StartUpload();
        p.CloseWindow();
        p.M.StartUpload();
        p.AnswerPosts();
        Assert.That(p.Money, Is.EqualTo((500, 1)));
    }

    [TestCase(false), TestCase(true)]
    public void AServerChangeEndsTheUploadTheOldServerTook(bool accepted)
    {
        // the staged item is the old session's: a confirm on the next server would name nothing, and the lock must not stay
        var p = new PaidUploads();
        p.Make();
        if (accepted) p.Accept();
        p.M.OnServerLeft();
        Assert.That((p.M.Locked, p.M.Current), Is.EqualTo((false, (UgcUploadCtrl)null)));
        p.CloseWindow();
        p.AnswerPosts();
        Assert.That(p.Items, Is.EqualTo(0));
        Assert.That(p.M.OpenEquipUpload(), Is.True);
    }

    [Test]
    public void AServerChangeLeavesADirectUploadAndAnUnsentDesign()
    {
        var p = new PaidUploads();
        p.M.OnServerLeft();
        Assert.That(p.M.Current, Is.Not.Null);

        var (m, files) = Manager();
        files.Add("a.png", 1, (64, 64));
        m.OpenProfileUpload();
        m.RefreshLocalFiles(UgcManager.ProfileKind);
        m.Current.File = m.GetFile(0);
        files.Data[m.GetFile(0).ThumbnailDir.Replace('/', '\\')] = new byte[] { 1, 2, 3 };
        Action<string> answer = null;
        var keys = new List<string>();
        m.Post = (_, done) => { answer = done; return true; };
        m.SendProfileKey = keys.Add;
        Assert.That(m.StartUpload(), Is.EqualTo(0));
        m.OnServerLeft();
        Assert.That(m.Locked, Is.True);
        answer("data/profiles/avatar/200/x.png");
        Assert.That(keys, Has.Count.EqualTo(1));
    }

    [Test]
    public void ALogoutDropsTheRunningUploadAndItsLateAnswer()
    {
        // the connection goes with the scene: no confirm could be sent
        var p = new PaidUploads();
        p.Make();
        p.Accept();
        p.M.CancelAll();
        Assert.That((p.Cancelled, p.M.Locked, p.M.Current), Is.EqualTo((1, false, (UgcUploadCtrl)null)));
        p.AnswerPosts();
        Assert.That(p.Items, Is.EqualTo(0));
    }

    [Test]
    public void ItemDesignUploadAsksTheGameServerFirstWithTheItemIdAsItsValue()
    {
        // StartUpload (FUN_141882020, ugcmanager_4.cpp:1160-1215): an item viewer of a server-first kind goes to SendUGCMode1
        // first; the viewer's value is the item id (CUgcViewerEquip, ugcviewerequip.cpp:1305); the Mode 2 answer posts.
        var (m, files) = Manager();
        int sent = 0, posts = 0;
        m.SendUpload = _ => sent++;
        m.Post = (_, _) => { posts++; return true; };
        Assert.That(m.OpenEquipUpload(), Is.True);
        files.Add("shirt.png", 1, (512, 512), folder: UgcManager.FolderOf(1));
        m.RefreshLocalFiles(1);
        m.Current.Kind = 1;
        var viewer = new UgcItemViewer(m, 1, 11300001, 42);
        m.Current.Viewer = viewer;
        m.Current.File = m.GetFile(0);
        Assert.That(viewer.Value, Is.EqualTo(11300001));
        Assert.That(m.StartUpload(), Is.EqualTo(0));
        Assert.That((sent, posts, m.Locked), Is.EqualTo((1, 0, true)));
        Assert.That(m.OnUploadAccepted(1, 10, "10"), Is.EqualTo(0));
        Assert.That(posts, Is.EqualTo(1));
    }

    /// <summary>An item design upload over a 512x512 file, with the Mode 1 sends counted.</summary>
    static (UgcManager, FakeFiles, List<string> Mode1) ItemUpload()
    {
        var (m, files) = Manager();
        var mode1 = new List<string>();
        m.SendUpload = c => mode1.Add(((UgcItemViewer)c.Viewer).Name);
        Assert.That(m.OpenEquipUpload(), Is.True);
        files.Add("shirt.png", 1, (512, 512), folder: UgcManager.FolderOf(1));
        m.RefreshLocalFiles(1);
        m.Current.Kind = 1;
        m.Current.Viewer = new UgcItemViewer(m, 1, 11300001, 42);
        m.Current.File = m.GetFile(0);
        return (m, files, mode1);
    }

    [Test]
    public void ServerUploadErrorsKeepTheItemUploadForARetry()
    {
        // FUN_14188f450 (ugcmanager_4.cpp:3805-3870) ends with UnlockUpload (:1236-1247: m_bLocked = 0 only), so a banned
        // name (0x7c) or a lack of mesos (0x13) leaves the design dialog's upload in place and Make sends Mode 1 again.
        var (m, _, mode1) = ItemUpload();
        int closes = 0;
        m.CloseDialog = _ => closes++;
        var current = m.Current;
        foreach (byte error in new byte[] { 0x7c, 0x13 })
        {
            Assert.That(m.SendItemUpload(1, 1, "Name" + error, 0, 0), Is.EqualTo(1));
            m.OnUploadError(1, error);
            Assert.That((m.Locked, m.Current), Is.EqualTo((false, current)));
        }
        Assert.That(m.SendItemUpload(1, 1, "Retry", 0, 0), Is.EqualTo(1));
        Assert.That(mode1, Is.EqualTo(new[] { "Name124", "Name19", "Retry" }));
        Assert.That(closes, Is.EqualTo(0));
    }

    [Test]
    public void LackOfMeratAndPropertyProtectionErrorsDoNotCloseTheDialogs()
    {
        // FUN_14188f450: 0x83 is CUIService::FUN_141add1f0 (ShowLackMeratAsk, uiservice.cpp:1101) and 0x87 a system notice
        // of 0x688 (ugcmanager_4.cpp:3840-3851); only 0x8b and the default close 0x4e69 / 0x4e70 / 0x4f7b.
        var (m, _, _) = ItemUpload();
        int closes = 0, defaults = 0;
        var notices = new List<string>();
        m.CloseDialog = _ => closes++;
        m.CommonNotice = _ => defaults++;
        m.Notice = notices.Add;
        m.OnUploadError(1, 0x83);
        m.OnUploadError(1, 0x87);
        Assert.That((closes, defaults, notices.Count), Is.EqualTo((0, 0, 1)));
        Assert.That(m.Current, Is.Not.Null);
        m.OnUploadError(1, 0x99);
        Assert.That((closes, defaults), Is.EqualTo((3, 1)));
    }

    [Test]
    public void LackOfMeratErrorAsksToBuyMerat()
    {
        var (m, _, _) = ItemUpload();
        int asks = 0;
        m.LackMeratAsk = () => asks++;
        m.OnUploadError(1, 0x83);
        Assert.That(asks, Is.EqualTo(1));
    }

    [Test]
    public void ASecondMakeWhileTheUploadIsLockedSendsNothingAndKeepsIt()
    {
        // A second Make before Mode 2 (or between Mode 3 and Mode 4) is refused with no result: the client would take
        // ShowUploadResult(4)'s unlock and clear (ugcmanager_4.cpp:1149-1153, 1172-1174, 1302-1331) and drop the paid upload.
        var (m, _, mode1) = ItemUpload();
        int results = 0;
        m.SendUploadFailed = () => results++;
        var current = m.Current;
        Assert.That(m.SendItemUpload(1, 1, "A", 0, 0), Is.EqualTo(1));
        Assert.That(m.SendItemUpload(1, 1, "A", 0, 0), Is.EqualTo(0));
        Assert.That((m.Locked, m.Current, mode1.Count), Is.EqualTo((true, current, 1)));
        m.Post = (_, done) => { done("item/ms2/01/11300001/10.m2u"); return true; };
        Assert.That(m.OnUploadAccepted(1, 10, "10"), Is.EqualTo(0));
        Assert.That(m.SendItemUpload(1, 1, "A", 0, 0), Is.EqualTo(0));   // waiting for Mode 4
        Assert.That((m.Locked, m.Current, mode1.Count, results), Is.EqualTo((true, current, 1, 0)));
        Assert.That(m.OnUploadPath(1, 10, "item/ms2/01/11300001/10.m2u"), Is.EqualTo(0));
    }

    [Test]
    public void TheStagedFileIsReadOffTheMainThreadAndACancelledReadIsDropped()
    {
        // UploadPendingUgc (soapclient.cpp:108-195) reads the staged file; here through ReadFileAsync, never IUgcFiles.Read
        // on the main thread, and a read that lands after a cancel posts nothing.
        var (m, _, _) = ItemUpload();
        var reads = new List<string>();
        Action<byte[]> pending = null;
        int posts = 0;
        m.ReadFileAsync = (path, done) => { reads.Add(path); pending = done; };
        m.Post = (_, _) => { posts++; return true; };
        Assert.That(m.SendItemUpload(1, 1, "A", 0, 0), Is.EqualTo(1));
        Assert.That(m.OnUploadAccepted(1, 10, "10"), Is.EqualTo(0));
        Assert.That((reads, posts), Is.EqualTo((new List<string> { UgcManager.UploadM2uPath }, 0)));
        m.CancelAll();
        pending(new byte[] { 0x78, 0x9c, 1 });
        Assert.That(posts, Is.EqualTo(0));

        var (m2, _, _) = ItemUpload();
        m2.ReadFileAsync = (path, done) => pending = done;
        m2.Post = (_, _) => { posts++; return true; };
        m2.SendItemUpload(1, 1, "B", 0, 0);
        m2.OnUploadAccepted(1, 11, "11");
        Assert.That(posts, Is.EqualTo(0));
        pending(new byte[] { 0x78, 0x9c, 1 });
        Assert.That(posts, Is.EqualTo(1));
    }

    [Test]
    public void UploadFormatHelpersMatchClientSizesAndHeaders()
    {
        // ConvertBanner (ugcmanager_1.cpp:588-600): fit inside 384x240 preserving aspect ratio
        Assert.That(UgcUploadFormat.FitBanner(200, 100), Is.EqualTo((200, 100)));
        Assert.That(UgcUploadFormat.FitBanner(768, 480), Is.EqualTo((384, 240)));
        Assert.That(UgcUploadFormat.FitBanner(1000, 200), Is.EqualTo((384, 76)));
        Assert.That(UgcUploadFormat.FitBanner(200, 480), Is.EqualTo((100, 240)));
        // GetMipLevels (ugcmanager_1.cpp:740)
        Assert.That(UgcUploadFormat.GetMipLevels(512, 512), Is.EqualTo(10));
        // BuildDds 128-byte DXT5 header + RFC 1950 zlib stream
        var dds = UgcUploadFormat.BuildDds(512, 512, 10, true, new byte[32]);
        Assert.That(dds.Length, Is.EqualTo(128 + 32));
        Assert.That(System.Text.Encoding.ASCII.GetString(dds, 0, 4), Is.EqualTo("DDS "));
        Assert.That(System.Text.Encoding.ASCII.GetString(dds, 84, 4), Is.EqualTo("DXT5"));
        var z = UgcUploadFormat.CompressZlib(dds);
        Assert.That(UgcUploadFormat.IsZlib(z), Is.True);
    }

    [Test]
    public void Dxt5EncodedTextureRoundTripsThroughM2uAndLookDds()
    {
        const int size = 256;
        var rgba = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int q = (y * size + x) * 4;
                rgba[q] = (byte)x;
                rgba[q + 1] = (byte)y;
                rgba[q + 2] = (byte)((x ^ y) & 0xff);
                rgba[q + 3] = 255;
            }
        int mips = UgcUploadFormat.GetMipLevels(size, size);
        var surface = Ms2.Formats.Pixels.Dxt5Encoder.EncodeMipChain(rgba, size, size, mipmaps: mips > 1);
        var dds = UgcUploadFormat.BuildDds(size, size, mips, dxt5: true, surface);
        var m2u = UgcUploadFormat.CompressZlib(dds);
        Assert.That(UgcUploadFormat.IsZlib(m2u), Is.True);
        var back = CubeLooks.LookDds(m2u);
        Assert.That(back, Is.EqualTo(dds));
        Assert.That(Ms2.Formats.Pixels.DdsPixels.IsBlockCompressed(back), Is.True);
        Assert.That(Ms2.Formats.Pixels.DdsMipChain.IsShort(back), Is.False);
    }

    [TestCase(13, 9)]
    [TestCase(5, 4)]
    [TestCase(4, 3)]
    [TestCase(3, 3)]
    public void EncodeDxt5DdsReturns0x40ForNonMultipleOfFourDimensions(int w, int h)
    {
        // CUgcImageConverter::Convert (@0x14186b430, ugcmanager_1.cpp:716-718): D3D9 CreateTexture fails with 0x40
        var rgba = new byte[w * h * 4];
        Assert.That(UgcUploadFormat.EncodeDxt5Dds(rgba, w, h, out var dds), Is.EqualTo(0x40));
        Assert.That(dds, Is.Null);
    }

    [Test]
    public void EncodeDxt5DdsSucceedsForFourAlignedDimensionsAndRejectsShortBuffer()
    {
        Assert.That(UgcUploadFormat.EncodeDxt5Dds(new byte[16], 4, 4, out var shortDds), Is.EqualTo(0x49));
        Assert.That(shortDds, Is.Null);

        var rgba = new byte[16 * 16 * 4];
        for (int i = 0; i < rgba.Length; i += 4) { rgba[i] = 40; rgba[i + 1] = 120; rgba[i + 2] = 220; rgba[i + 3] = 255; }
        Assert.That(UgcUploadFormat.EncodeDxt5Dds(rgba, 16, 16, out var dds), Is.EqualTo(0));
        Assert.That(dds, Is.Not.Null);
        Assert.That(Ms2.Formats.Pixels.DdsPixels.IsBlockCompressed(dds), Is.True);
        Assert.That(Ms2.Formats.Pixels.DdsMipChain.IsShort(dds), Is.False);
    }

    [Test]
    public void PrepareUploadAsyncKeepsMainThreadSmallAndProducesIdentical512ItemUpload()
    {
        const int size = UgcUploadFormat.ItemTextureSize; // 512x512 (kinds 1, 2, 7)
        var rgba = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int q = (y * size + x) * 4;
                rgba[q] = (byte)(x & 0xff);
                rgba[q + 1] = (byte)(y & 0xff);
                rgba[q + 2] = (byte)((x + y) & 0xff);
                rgba[q + 3] = 255;
            }
        Assert.That(UgcUploadFormat.EncodeDxt5Dds(rgba, size, size, out var expectedDds), Is.EqualTo(0));
        var expectedM2u = UgcUploadFormat.CompressZlib(expectedDds);

        var (m, files) = Manager();
        string src = UgcManager.FolderOf(1) + "\\item.png";
        files.OnDisk.Add(src);
        var posted = new List<byte[]>();
        var confirmed = new List<UgcUploadCtrl>();
        Action<string> webAnswer = null;
        Task<UgcPrepareOutcome> workerTask = null;
        Action<UgcPrepareOutcome> deliver = null;

        m.SendUpload = _ => { };
        m.SendConfirm = confirmed.Add;
        m.Post = (body, cb) => { posted.Add(body); webAnswer = cb; return true; };
        m.PrepareUploadAsync = (ctrl, _, _, done) =>
        {
            deliver = done;
            workerTask = Task.Run(() =>
            {
                int err = UgcUploadFormat.EncodeDxt5Dds(rgba, size, size, out var dds);
                if (err != 0) return new UgcPrepareOutcome(err, "", null);
                var m2u = UgcUploadFormat.CompressZlib(dds);
                files.Data[UgcManager.UploadM2uPath] = m2u;
                files.OnDisk.Add(UgcManager.UploadM2uPath);
                return new UgcPrepareOutcome(0, UgcManager.UploadM2uPath, null);
            });
        };

        Assert.That(m.OpenEquipUpload(), Is.True);
        var ctrl = m.Current;
        ctrl.Kind = 1;
        ctrl.Viewer = new UgcItemViewer(m, 1, 11300001, 0);
        var file = new UgcUploadFile();
        file.Set(src, "item.png", 1, 1);
        ctrl.File = file;
        Assert.That(m.StartUpload(), Is.EqualTo(0));

        // Main-thread OnUploadAccepted queues the worker and returns immediately without blocking on 512x512 DXT5 encode
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int acceptRc = m.OnUploadAccepted(1, 99, "99");
        sw.Stop();
        Assert.That(acceptRc, Is.EqualTo(0));
        Assert.That(sw.ElapsedMilliseconds, Is.LessThan(20), "main-thread OnUploadAccepted must not run 512x512 encode synchronously");
        Assert.That(workerTask, Is.Not.Null);
        Assert.That(posted, Is.Empty, "nothing posted until worker finishes and delivers on main thread");
        Assert.That(m.Locked, Is.True);
        Assert.That(m.StartUpload(), Is.EqualTo(4), "second upload refused while worker prepares");

        var outcome = workerTask.GetAwaiter().GetResult();
        deliver(outcome);

        Assert.That(ctrl.Result, Is.EqualTo(UgcManager.UploadM2uPath));
        Assert.That(posted, Has.Count.EqualTo(1));
        Assert.That(posted[0][^expectedM2u.Length..], Is.EqualTo(expectedM2u), "off-thread upload bytes match sync encode bit-for-bit");
        webAnswer("0,item/ms2/01/11300001/99.m2u");
        Assert.That(confirmed, Is.EqualTo(new[] { ctrl }));
    }

    [Test]
    public void PrepareUploadAsyncPropagatesClientErrorsAndDropsStaleCompletions()
    {
        var (m, files) = Manager();
        string src = UgcManager.FolderOf(1) + "\\item.png";
        files.OnDisk.Add(src);
        int posted = 0;
        Action<UgcPrepareOutcome> deliver = null;
        m.SendUpload = _ => { };
        m.Post = (_, _) => { posted++; return true; };
        m.PrepareUploadAsync = (_, _, _, done) => deliver = done;

        // Error code propagation (0x40): unlocks and clears upload without posting
        Assert.That(m.OpenEquipUpload(), Is.True);
        m.Current.Kind = 1;
        m.Current.Viewer = new UgcItemViewer(m, 1, 11300001, 0);
        var f = new UgcUploadFile();
        f.Set(src, "item.png", 1, 1);
        m.Current.File = f;
        Assert.That(m.StartUpload(), Is.EqualTo(0));
        Assert.That(m.OnUploadAccepted(1, 100, "100"), Is.EqualTo(0));
        deliver(new UgcPrepareOutcome(0x40, "", null));
        Assert.That(posted, Is.EqualTo(0));
        Assert.That(m.Locked, Is.False);
        Assert.That(m.Current, Is.Null);

        // CancelAll while worker is in flight drops stale completion
        Assert.That(m.OpenEquipUpload(), Is.True);
        m.Current.Kind = 1;
        m.Current.Viewer = new UgcItemViewer(m, 1, 11300001, 0);
        m.Current.File = f;
        Assert.That(m.StartUpload(), Is.EqualTo(0));
        Assert.That(m.OnUploadAccepted(1, 101, "101"), Is.EqualTo(0));
        m.CancelAll();
        deliver(new UgcPrepareOutcome(0, UgcManager.UploadM2uPath, null));
        Assert.That(posted, Is.EqualTo(0));
        Assert.That(m.Locked, Is.False);
    }

    [Test]
    public void WriteStagedBytesSkipsWriteWhenCancelledAndPreservesNewerUploadFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ms2_ugc_staged_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "upload.m2u");
            var gate = new object();
            int gen = 1;
            byte[] newer = { 0x78, 0x9c, 0x22, 0x33 };
            byte[] stale = { 0x78, 0x9c, 0x99, 0x88 };

            // Current generation writes cleanly
            Assert.That(UgcUploadFormat.WriteStagedBytes(gate, () => Volatile.Read(ref gen) != 1, newer, path, 0x55), Is.EqualTo(0));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(newer));

            // After cancel bumps generation, a stale worker skips the write and never overwrites the shared file
            lock (gate) Interlocked.Increment(ref gen);
            Assert.That(UgcUploadFormat.WriteStagedBytes(gate, () => Volatile.Read(ref gen) != 1, stale, path, 0x55), Is.EqualTo(0xd));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(newer));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Test]
    public void ReadValidatedImageRejectsBadOrOversizedHeadersWithoutReadingWholeFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ms2_ugc_hdr_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            // 4 MiB non-image file: header check rejects without reading the 4 MiB body
            string junk = Path.Combine(dir, "junk.png");
            using (var fs = File.Create(junk)) fs.SetLength(4 << 20);
            long alloc0 = GC.GetAllocatedBytesForCurrentThread();
            Assert.That(UgcUploadFormat.ReadValidatedImage(junk, 4096, out var junkBytes, out var junkKind), Is.False);
            long junkAlloc = GC.GetAllocatedBytesForCurrentThread() - alloc0;
            Assert.That(junkBytes, Is.Null);
            Assert.That(junkKind, Is.EqualTo(UgcImageInfo.Kind.None));
            Assert.That(junkAlloc, Is.LessThan(64 * 1024), "non-image file rejected on header without reading 4 MiB");

            // 4 MiB file with PNG signature claiming 8192x8192 (> 4096 cap)
            string huge = Path.Combine(dir, "huge.png");
            using (var fs = File.Create(huge))
            {
                fs.SetLength(4 << 20);
                fs.Position = 0;
                byte[] hdr = { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0d, 0x0a, 0x1a, 0x0a, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R', 0, 0, 0x20, 0, 0, 0, 0x20, 0 };
                fs.Write(hdr);
            }
            long alloc1 = GC.GetAllocatedBytesForCurrentThread();
            Assert.That(UgcUploadFormat.ReadValidatedImage(huge, 4096, out var hugeBytes, out var hugeKind), Is.False);
            long hugeAlloc = GC.GetAllocatedBytesForCurrentThread() - alloc1;
            Assert.That(hugeBytes, Is.Null);
            Assert.That(hugeKind, Is.EqualTo(UgcImageInfo.Kind.None));
            Assert.That(hugeAlloc, Is.LessThan(64 * 1024), "oversized PNG rejected on header without reading 4 MiB");

            // Valid 64x64 PNG header + payload reads cleanly
            string good = Path.Combine(dir, "good.png");
            byte[] png = { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0d, 0x0a, 0x1a, 0x0a, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R', 0, 0, 0, 64, 0, 0, 0, 64, 8, 6, 0, 0, 0 };
            File.WriteAllBytes(good, png);
            Assert.That(UgcUploadFormat.ReadValidatedImage(good, 4096, out var goodBytes, out var goodKind), Is.True);
            Assert.That(goodKind, Is.EqualTo(UgcImageInfo.Kind.Png));
            Assert.That(goodBytes, Is.EqualTo(png));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Test]
    public void OnItemLookChangedUpdatesCurrentItemViewerUid()
    {
        // CUgcManager::OnItemLookChanged (@0x14188e5b0, ugcmanager_4.cpp:3663-3664) -> m_spViewer->vfunc_12(itemUid)
        var (m, _) = Manager();
        Assert.DoesNotThrow(() => m.OnItemLookChanged(12345));

        Assert.That(m.OpenEquipUpload(), Is.True);
        var viewer = new UgcItemViewer(m, 1, 11300001, 0);
        m.Current.Viewer = viewer;
        Assert.That(viewer.ItemUid, Is.EqualTo(0));

        m.OnItemLookChanged(987654321L);
        Assert.That(viewer.ItemUid, Is.EqualTo(987654321L));

        // Reset path: ending upload clears Current so subsequent look changes do not mutate old viewers
        m.CancelAll();
        m.OnItemLookChanged(111L);
        Assert.That(viewer.ItemUid, Is.EqualTo(987654321L));
    }
}
