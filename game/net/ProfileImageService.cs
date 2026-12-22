using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using FileAccess = Godot.FileAccess;
using HttpClient = Godot.HttpClient;
using Ms2.Formats.Text;

namespace Ms2Godot.Net;

/// <summary>
/// The files behind <see cref="ProfileImages"/> and <see cref="GuildMarks"/>: the client's download folders (Custom/Download/Profile,
/// Custom/Download/Guild) are user://ugc/profile/ and user://ugc/guild/, a requested key is fetched from the web host with an HttpRequest (CUgcDownloadProfile), and the
/// upload (CSoapClient::UploadUgcFile) posts to the host's urq.aspx. One node for the run, under the live session; the
/// pictures' paths work without it (every key then stays on the default image).
/// </summary>
public sealed partial class ProfileImageService : Node
{
    /// <summary>The download folder.</summary>
    public const string Dir = "user://ugc/profile/";

    /// <summary>The guild mark folder (Custom/Download/Guild, GetGuildMarkPath @0x141029440).</summary>
    public const string GuildDir = "user://ugc/guild/";

    /// <summary>The guild house poster folder (Custom/Download/Guild/Poster, GetGuildPosterPath @0x1410298b0).</summary>
    public const string PosterDir = "user://ugc/guildposter/";

    /// <summary>The wedding profile folder (Custom/Download/WeddingProfile, GetWeddingProfileImagePath @0x141029090).</summary>
    public const string WeddingDir = "user://ugc/weddingprofile/";

    /// <summary>The UGC item icon folder (Custom/Download/Icon, FUN_141027d30(0xc9)).</summary>
    public const string IconDir = "user://ugc/icon/";

    /// <summary>The UGC blueprint icon folder (Custom/Download/Blueprint, FUN_141027d30(0xd1)).</summary>
    public const string BlueprintIconDir = "user://ugc/blueprint/";

    /// <summary>The UGC item folder (Custom/Download/Item, FUN_141027d30(2/7)): the cube and mount looks (<see cref="CubeLooks"/>).</summary>
    public const string ItemDir = "user://ugc/item/";

    /// <summary>The field banner picture folder (GetDownloadFilePath(3): .\Custom\Download, FUN_141027d30(3), ugcimagepath.cpp:271;
    /// a folder of its own here so the download root holds only folders): the registered pictures' look files.</summary>
    public const string FieldBannerDir = "user://ugc/fieldbanner/";

    /// <summary>The field banners' rolling image folder (GetDownloadFilePath(0xce): .\Custom\Download\BannderAd,
    /// ugcimagepath.cpp:313), the advertisement banners' folder (<see cref="BannerImageService.Dir"/>) as in the client.</summary>
    public const string RollingBannerDir = BannerImageService.Dir;

    static ProfileImages images;
    static GuildMarks marks;
    static WeddingProfiles wedding;
    static UgcProductIcons productIcons;
    static CubeLooks looks;
    static ProfileImageService instance;
    static long partSeq;
    // a texture the cache lets go has its wrapper disposed (a view still showing it holds the engine texture itself)
    static readonly LruCache<string, ImageTexture> textures = new(ProfileImages.TextureCacheSize, StringComparer.OrdinalIgnoreCase, t => t?.Dispose());
    static readonly LruCache<string, ImageTexture> markTextures = new(ProfileImages.TextureCacheSize, StringComparer.OrdinalIgnoreCase, t => t?.Dispose());
    static readonly LruCache<string, ImageTexture> posterTextures = new(ProfileImages.TextureCacheSize, StringComparer.OrdinalIgnoreCase, t => t?.Dispose());
    static readonly LruCache<string, ImageTexture> weddingTextures = new(ProfileImages.TextureCacheSize, StringComparer.OrdinalIgnoreCase, t => t?.Dispose());
    static readonly LruCache<string, ImageTexture> iconTextures = new(UgcProductIcons.TextureCacheSize, StringComparer.OrdinalIgnoreCase, t => t?.Dispose());
    static readonly LruCache<string, ImageTexture> blueprintIconTextures = new(UgcProductIcons.TextureCacheSize, StringComparer.OrdinalIgnoreCase, t => t?.Dispose());
    static readonly LruCache<string, ImageTexture> lookTextures = new(ProfileImages.TextureCacheSize, StringComparer.OrdinalIgnoreCase, t => t?.Dispose());
    static readonly LruCache<string, ImageTexture> fieldBannerTextures = new(ProfileImages.TextureCacheSize, StringComparer.OrdinalIgnoreCase, t => t?.Dispose());
    static readonly LruCache<string, ImageTexture> rollingBannerTextures = new(ProfileImages.TextureCacheSize, StringComparer.OrdinalIgnoreCase, t => t?.Dispose());

    /// <summary>The longest upload answer read (a key and a code, ProfileImages.ParseUploadReply).</summary>
    const int MaxReplySize = 64 << 10;

    /// <summary>The longest compressed ranking answer read (CSoapClient::RequestGameRanking, irrq.aspx).</summary>
    const int MaxRankingReplySize = 4 << 20;

    /// <summary>The run's paths and downloads; the default image is read from the data on first use.</summary>
    public static ProfileImages Images => images ??= New();

    /// <summary>The run's guild mark paths and downloads (CUgcDownloadGuildMark); the no-guild image is read from the data on
    /// first use, the host is the profile pictures' (one DAT_143accfc0).</summary>
    public static GuildMarks Marks => marks ??= NewMarks();

    /// <summary>The run's wedding profile paths and type-10 downloads (CUgcDownloadWeddingProfile, ugcmanager_2.cpp:803).</summary>
    public static WeddingProfiles Wedding => wedding ??= NewWedding();

    /// <summary>The run's Meret Market UGC product icon downloads (CUgcManager::FUN_1418841f0 / FUN_141885d20, kinds 0xc9 / 0xd1).</summary>
    public static UgcProductIcons ProductIcons => productIcons ??= NewProductIcons();

    /// <summary>The run's item look loads (CUgcDownloadCube type 2 and CUgcDownloadRidee type 7, sharing Custom/Download/Item);
    /// the host is the profile pictures' (one DAT_143accfc0).</summary>
    public static CubeLooks Looks => looks ??= NewLooks();

    static CubeLooks NewLooks()
    {
        var cl = new CubeLooks { Exists = name => name.Length > 0 && FileAccess.FileExists(ItemDir + name) };
        cl.DownloadRequested += (key, url, name, local) =>
        {
            if (instance == null) { Looks.Downloaded(key, false); return; }
            if (local) instance.LoadLook(key, name);
            else instance.Fetch(Looks.Host, ItemDir, key, url, name, lookTextures, ok => Looks.Downloaded(key, ok), group: instance.lookGroup, look: true);
        };
        return cl;
    }

    static ProfileImages New()
    {
        var im = new ProfileImages { Exists = name => name.Length > 0 && FileAccess.FileExists(Dir + name) };
        im.NoProfile = CommonResource("DEFAULT_PROFILE_IMAGE_PATH");
        im.DownloadRequested += (key, url, name) =>
            instance?.Fetch(Images.Host, Dir, key, url, name, textures, ok => Images.Downloaded(key, ok));
        return im;
    }

    static GuildMarks NewMarks()
    {
        var gm = new GuildMarks { Exists = name => name.Length > 0 && FileAccess.FileExists(GuildDir + name) };
        gm.NoGuild = CommonResource("DEFAULT_GUILD_MARK_IMAGE_PATH");
        gm.DownloadRequested += (key, url, name) =>
            instance?.Fetch(Marks.Host, GuildDir, key, url, name, markTextures, ok => Marks.Downloaded(key, ok));
        return gm;
    }

    /// <summary>CUgcManager::DownloadGuildPoster (@0x1418851e0, ugcmanager_4.cpp:1835): the poster key's file into
    /// <see cref="PosterDir"/> (from the guild mark host, the same UGC download host); <paramref name="done"/> gets whether it
    /// is in, also at once when there is no service.</summary>
    public static void FetchPoster(string key, string url, string name, Action<bool> done)
    {
        if (instance == null) { done(false); return; }
        instance.Fetch(Marks.Host, PosterDir, key, url, name, posterTextures, done);
    }

    /// <summary>The folder of a field banner picture's kind (<see cref="Ms2.Ui.Hud.UgcBannerPictures.BannerFileKind"/> or
    /// <see cref="Ms2.Ui.Hud.UgcBannerPictures.RollingFileKind"/>), null for any other.</summary>
    public static string FieldBannerFolder(int kind) =>
        kind == Ms2.Ui.Hud.UgcBannerPictures.BannerFileKind ? FieldBannerDir : kind == Ms2.Ui.Hud.UgcBannerPictures.RollingFileKind ? RollingBannerDir : null;

    /// <summary>Whether a field banner picture's file is in its folder (the client's _access on GetDownloadFilePath).</summary>
    public static bool FieldBannerExists(int kind, string name) =>
        name.Length > 0 && FieldBannerFolder(kind) is { } dir && Ms2.Ui.UgcPaths.SafeFileName(name) && FileAccess.FileExists(dir + name);

    /// <summary>CUgcManager::DownloadBannerImage (@0x141885020, ugcmanager_4.cpp:1748; a registered banner's look file, type 3)
    /// and DownloadRollingBanner (:1900, a rolling image, 0xce): the key's file from the UGC download host (the profile
    /// pictures', one DAT_143accfc0) into its folder, decoded on a worker (a registered picture as a look, CUgcDownloadBanner
    /// reads the m2u's DDS; a rolling image as PNG or JPEG) and cached; <paramref name="done"/> gets whether it is in.</summary>
    public static void FetchFieldBanner(int kind, string key, string name, Action<bool> done)
    {
        if (instance == null || FieldBannerFolder(kind) is not { } dir) { done(false); return; }
        instance.Fetch(Images.Host, dir, key, Images.DownloadUrl(key), name, CacheOf(dir), done,
            group: instance.fieldBannerGroup, look: kind == Ms2.Ui.Hud.UgcBannerPictures.BannerFileKind);
    }

    /// <summary>The field's banner pictures go with the field (FUN_1418894d0 on the field teardown, worldservice_1.cpp:10100)
    /// and at the logout: their textures leave the cache (a banner still drawing one keeps its engine texture), and their
    /// downloads and decodes still running are dropped (a late one is not cached and reports nothing: the registrations'
    /// downloads start again from the next field's banners-loaded packet, <see cref="Ms2.Ui.Hud.UgcBannerPictures.FieldLeft"/>).</summary>
    public static void ReleaseFieldBanners()
    {
        instance?.Cancel(instance.fieldBannerGroup);
        fieldBannerTextures.Clear();
        rollingBannerTextures.Clear();
    }

    static WeddingProfiles NewWedding()
    {
        var wp = new WeddingProfiles { Exists = name => name.Length > 0 && FileAccess.FileExists(WeddingDir + name) };
        wp.NoProfile = CommonResource("DEFAULT_PROFILE_IMAGE_PATH");
        wp.DownloadRequested += (key, url, name) =>
            instance?.Fetch(Wedding.Host, WeddingDir, key, url, name, weddingTextures, ok => Wedding.Downloaded(key, ok));
        return wp;
    }

    static UgcProductIcons NewProductIcons()
    {
        var pi = new UgcProductIcons
        {
            Exists = (kind, name) => name.Length > 0 && FileAccess.FileExists(ProductIconDir(kind) + name),
            DefaultIconPath = CommonResource("DEFAULT_MERATMARKET_IMAGE_PATH"),
        };
        pi.DownloadRequested += (kind, key, url, name) =>
        {
            int iconGen = pi.Generation;
            instance?.Fetch(ProductIcons.Host, ProductIconDir(kind), key, url, name, ProductIconCache(kind),
                ok => ProductIcons.Downloaded(kind, key, ok, iconGen), group: instance.productIconGroup);
        };
        pi.CancelRequested += () => instance?.CancelProductIconDownloads();
        return pi;
    }

    /// <summary>The download folder of a product icon kind: the blueprint folder for a blueprint icon (0xd1) and a blueprint's image
    /// (9, GetDownloadFilePath ugcimagepath.cpp:358), else the item icon folder.</summary>
    static bool InBlueprintDir(int kind) => kind is UgcProductIcons.BlueprintIconKind or UgcProductIcons.BlueprintImageKind;
    static string ProductIconDir(int kind) => InBlueprintDir(kind) ? BlueprintIconDir : IconDir;
    static LruCache<string, ImageTexture> ProductIconCache(int kind) => InBlueprintDir(kind) ? blueprintIconTextures : iconTextures;

    /// <summary>The field banners' default picture (commonresource DEFAULT_BLIND_BANNER_PATH, CUgcManager's default texture), "" when the
    /// data has none.</summary>
    public static string BannerBlindDefaultPath => CommonResource(Ms2.Ui.Hud.UgcBannerPictures.DefaultPictureKey);

    /// <summary>A table/commonresource.xml value, "" when it is not there.</summary>
    static string CommonResource(string key)
    {
        try
        {
            var packs = Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);
            if (!packs.Exists("Xml", "table/commonresource.xml")) return "";
            var doc = PackXml.Parse(packs.Read("Xml", "table/commonresource.xml"));
            return (string)doc.Root?.Element(key)?.Attribute("value") ?? "";
        }
        catch (Exception e) { GD.PushWarning($"ugc images: no {key} ({e.Message})"); return ""; }
    }

    /// <summary>The service node under <paramref name="parent"/>, once.</summary>
    public static void Attach(Node parent)
    {
        if (instance != null) return;
        parent.AddChild(instance = new ProfileImageService { Name = "ProfileImages", ProcessMode = ProcessModeEnum.Always });
        _ = Images;
        _ = Marks;
        _ = Wedding;
        _ = ProductIcons;
        _ = Looks;
        // CItem::GetIconPath's UGC local path shows once its file is in; until then the item data's icon (Item.UgcIconOnDisk)
        Ms2.Ui.Items.Item.UgcIconOnDisk = UgcIconOnDisk;
    }

    static bool UgcIconOnDisk(Ms2.Net.Packets.UgcLook look) => ProductIcons.OnDisk(look);

    /// <summary>Cancels in-flight product icon downloads, clears pending/failed state, and disposes cached icon GPU textures (logout / server switch / quit).</summary>
    public static void ReleaseProductIcons()
    {
        instance?.CancelProductIconDownloads();
        productIcons?.Clear();
        iconTextures.Clear();
        blueprintIconTextures.Clear();
    }

    /// <summary>Cancels in-flight UGC item look downloads (cubes and mounts), clears pending state, and disposes cached
    /// look GPU textures (logout / server switch / quit).</summary>
    public static void ReleaseLooks()
    {
        instance?.Cancel(instance.lookGroup);
        looks?.Clear();
        lookTextures.Clear();
    }

    /// <summary>No decode is waiting at the start: processing runs only while one is (<see cref="Fetch"/> turns it on).</summary>
    public override void _Ready() => SetProcess(false);

    /// <summary>
    /// The service leaves (the quit): the images decoded and not yet taken are disposed, and a worker that has not built its
    /// image yet builds none (it checks <see cref="dropped"/> under <see cref="EngineCalls.Gate"/>, where it also hands its
    /// image over, so each image is either seen here or never made).
    /// </summary>
    public override void _ExitTree()
    {
        if (instance == this) { instance = null; Ms2.Ui.Items.Item.UgcIconOnDisk = null; }
        CancelAllRankings();
        CancelAllUploads();
        CancelAllDownloads();
        ReleaseProductIcons();
        ReleaseFieldBanners();
        ReleaseLooks();
        lock (EngineCalls.Gate)
        {
            dropped = true;
            if (!EngineCalls.Closed) foreach (var d in decoding) { d.Into.Image?.Dispose(); d.Into.Image = null; }
        }
        decoding.Clear();
        fileReads.Clear();
        uploadPrepares.Clear();
        SetProcess(false);
    }

    readonly HashSet<HttpRequest> downloadRequests = new();
    readonly HashSet<string> ownParts = new(StringComparer.Ordinal);

    /// <summary>Downloads that are cancelled together (the product icons; the field banner pictures): a cancel bumps
    /// <see cref="Gen"/>, so an answer or decode of an older one is dropped.</summary>
    sealed class DownloadGroup
    {
        public readonly HashSet<HttpRequest> Requests = new();
        public readonly HashSet<string> Parts = new(StringComparer.Ordinal);
        public int Gen;

        public void Forget()
        {
            Gen++;
            Requests.Clear();
            Parts.Clear();
        }
    }

    readonly DownloadGroup productIconGroup = new();
    readonly DownloadGroup fieldBannerGroup = new();
    readonly DownloadGroup lookGroup = new();

    void CancelProductIconDownloads() => Cancel(productIconGroup);

    void Cancel(DownloadGroup group)
    {
        foreach (var h in group.Requests)
        {
            downloadRequests.Remove(h);
            if (IsInstanceValid(h)) { h.CancelRequest(); h.QueueFree(); }
        }
        foreach (var p in group.Parts)
        {
            ownParts.Remove(p);
            if (FileAccess.FileExists(p)) DirAccess.RemoveAbsolute(p);
        }
        group.Forget();
    }

    void CancelAllDownloads()
    {
        productIconGroup.Forget();
        fieldBannerGroup.Forget();
        lookGroup.Forget();
        foreach (var h in downloadRequests)
            if (IsInstanceValid(h)) { h.CancelRequest(); h.QueueFree(); }
        downloadRequests.Clear();
        foreach (var p in ownParts)
            if (FileAccess.FileExists(p)) DirAccess.RemoveAbsolute(p);
        ownParts.Clear();
    }

    /// <summary>Set when the service left the tree (under <see cref="EngineCalls.Gate"/>): no worker builds an image after it.</summary>
    bool dropped;

    /// <summary>A worker's decoded image, handed over under <see cref="EngineCalls.Gate"/>.</summary>
    sealed class Decoded
    {
        public Image Image;
        /// <summary>The file was read and is not such a picture: it may be deleted. Unset when it could not be read.</summary>
        public bool Refused;
    }

    /// <summary>Downloaded files a worker decodes (<see cref="DecodeOffThread"/>), each with what takes its image on the main thread.</summary>
    readonly List<(System.Threading.Tasks.Task Work, Decoded Into, Action<Image> Then)> decoding = new();
    /// <summary>Off-thread file reads for UGC uploads so reading disk bytes never blocks the main thread.</summary>
    readonly List<(System.Threading.Tasks.Task<byte[]> Work, Action<byte[]> Then)> fileReads = new();
    /// <summary>Off-thread UGC upload preparations (decode, DXT5/PNG encode, zlib .m2u) so 512x512 encoding never blocks the main thread.</summary>
    readonly List<(System.Threading.Tasks.Task<Ms2.Ui.Hud.UgcPrepareOutcome> Work, Action<Ms2.Ui.Hud.UgcPrepareOutcome> Then)> uploadPrepares = new();

    /// <summary>Hands each finished decode, off-thread file read, and upload prepare to its finish (main thread); processing stops when none is left.</summary>
    public override void _Process(double delta)
    {
        for (int i = decoding.Count - 1; i >= 0; i--)
        {
            var (work, into, then) = decoding[i];
            if (!work.IsCompleted) continue;
            decoding.RemoveAt(i);
            var img = into.Image;
            into.Image = null;
            then(img);
        }
        for (int i = fileReads.Count - 1; i >= 0; i--)
        {
            if (i >= fileReads.Count) { i = fileReads.Count; continue; }
            var (work, then) = fileReads[i];
            if (!work.IsCompleted) continue;
            fileReads.RemoveAt(i);
            byte[] data = work.IsCompletedSuccessfully ? work.Result : null;
            then(data);
        }
        for (int i = uploadPrepares.Count - 1; i >= 0; i--)
        {
            if (i >= uploadPrepares.Count) { i = uploadPrepares.Count; continue; }
            var (work, then) = uploadPrepares[i];
            if (!work.IsCompleted) continue;
            uploadPrepares.RemoveAt(i);
            var outcome = work.IsCompletedSuccessfully ? work.Result : new Ms2.Ui.Hud.UgcPrepareOutcome(0x49, "", null);
            then(outcome);
        }
        if (decoding.Count == 0 && fileReads.Count == 0 && uploadPrepares.Count == 0) SetProcess(false);
    }

    /// <summary>Reads a UGC upload file on a worker thread (path validated on the main thread first) and delivers its
    /// bytes on <see cref="_Process"/>, never blocking the main thread.</summary>
    public static void ReadUgcFileAsync(string clientPath, Action<byte[]> done)
    {
        if (instance == null || !instance.IsInsideTree()) { done(null); return; }
        string g = UgcFileService.Global(clientPath);
        if (g.Length == 0) { done(null); return; }
        instance.fileReads.Add((System.Threading.Tasks.Task.Run(() => ReadUploadFile(g)), done));
        instance.SetProcess(true);
    }

    readonly object uploadWriteGate = new();

    bool UploadCancelled(int gen) => System.Threading.Volatile.Read(ref uploadGen) != gen;

    sealed record UploadPrepareJob(
        int Gen, int Kind, bool IsCn, int TextureSize,
        Ms2.Ui.Hud.UgcUser User, long Uid, string Name, int UploadType, Ms2.Ui.Hud.IUgcViewer Viewer,
        string SrcGlobal, string DstGlobal, string DstClientPath, string M2uGlobal,
        string CaptureClientPath, string CaptureGlobal, string IconGlobal);

    /// <summary>
    /// Prepares a UGC upload off the main thread (paths resolved and validated on the main thread first via
    /// <see cref="UgcFileService"/>; Godot <see cref="Image"/> decode/resize guarded by <see cref="EngineCalls.Gate"/>;
    /// DXT5 encoding, zlib .m2u compression and disk I/O outside the gate) and delivers the result on <see cref="_Process"/>.
    /// </summary>
    public static void PrepareUgcUploadAsync(Ms2.Ui.Hud.UgcUploadCtrl ctrl, string captureFile, bool isCn, Action<Ms2.Ui.Hud.UgcPrepareOutcome> done)
    {
        if (ctrl == null) { done(new Ms2.Ui.Hud.UgcPrepareOutcome(0xd, "", null)); return; }
        if (ctrl.File == null) { done(new Ms2.Ui.Hud.UgcPrepareOutcome(0xb, "", null)); return; }
        switch (ctrl.Kind)
        {
            case Ms2.Ui.Hud.UgcManager.ProfileKind:
            case Ms2.Ui.Hud.UgcManager.GuildMarkKind:
            case Ms2.Ui.Hud.UgcManager.GuildPosterKind:
            case Ms2.Ui.Hud.UgcManager.WeddingProfileKind:
                done(new Ms2.Ui.Hud.UgcPrepareOutcome(0, ctrl.File.ThumbnailDir, null));
                return;
            case 1:
            case 2:
            case Ms2.Ui.Hud.UgcManager.BannerKind:
            case 7:
            case Ms2.Ui.Hud.UgcManager.BlueprintKind:
            case Ms2.Ui.Hud.UgcManager.ItemIconKind:
            case Ms2.Ui.Hud.UgcManager.BlueprintIconKind:
                break;
            default:
                done(new Ms2.Ui.Hud.UgcPrepareOutcome(0xd, "", null));
                return;
        }
        if (instance == null || !instance.IsInsideTree()) { done(new Ms2.Ui.Hud.UgcPrepareOutcome(0xd, "", null)); return; }

        string srcGlobal = UgcFileService.Global(ctrl.File.Path);
        string dstClient, dstGlobal, m2uGlobal = "";
        int size = ctrl.Viewer?.TextureSize ?? Ms2.Ui.Hud.UgcUploadFormat.ItemTextureSize;
        if (ctrl.Kind is 1 or 2 or Ms2.Ui.Hud.UgcManager.BannerKind or 7)
        {
            dstClient = Ms2.Ui.Hud.UgcManager.UploadM2uPath;
            dstGlobal = UgcFileService.GlobalUnderRoot(Ms2.Ui.Hud.UgcManager.UploadDdsPath);
            m2uGlobal = UgcFileService.GlobalUnderRoot(Ms2.Ui.Hud.UgcManager.UploadM2uPath);
        }
        else if (ctrl.Kind == Ms2.Ui.Hud.UgcManager.BlueprintKind)
        {
            dstClient = Ms2.Ui.Hud.UgcManager.ConvertFolder + "\\" + ctrl.File.Title + ".png";
            dstGlobal = UgcFileService.GlobalUnderRoot(dstClient);
        }
        else
        {
            dstClient = Ms2.Ui.Hud.UgcManager.UploadIconPath;
            dstGlobal = UgcFileService.GlobalUnderRoot(dstClient);
        }

        string capGlobal = "", iconGlobal = "";
        if (ctrl.Kind is 1 or 2 or 7 or Ms2.Ui.Hud.UgcManager.BlueprintKind && !string.IsNullOrEmpty(captureFile))
        {
            capGlobal = UgcFileService.Global(captureFile);
            iconGlobal = UgcFileService.GlobalUnderRoot(Ms2.Ui.Hud.UgcManager.UploadIconPath);
        }

        var svc = instance;
        int gen = System.Threading.Volatile.Read(ref svc.uploadGen);
        var job = new UploadPrepareJob(
            gen, ctrl.Kind, isCn, size, ctrl.User, ctrl.Uid, ctrl.Name, ctrl.UploadType, ctrl.Viewer,
            srcGlobal, dstGlobal, dstClient, m2uGlobal, captureFile ?? "", capGlobal, iconGlobal);
        svc.uploadPrepares.Add((System.Threading.Tasks.Task.Run(() => svc.PrepareUploadOffThread(job)), done));
        svc.SetProcess(true);
    }

    Ms2.Ui.Hud.UgcPrepareOutcome PrepareUploadOffThread(UploadPrepareJob job)
    {
        if (UploadCancelled(job.Gen)) return new Ms2.Ui.Hud.UgcPrepareOutcome(0xd, "", null);
        int r;
        if (job.Kind is 1 or 2 or Ms2.Ui.Hud.UgcManager.BannerKind or 7)
        {
            if (job.SrcGlobal.Length == 0) return new Ms2.Ui.Hud.UgcPrepareOutcome(0x3d, "", null);
            if (job.DstGlobal.Length == 0) return new Ms2.Ui.Hud.UgcPrepareOutcome(0x4a, "", null);
            if (job.M2uGlobal.Length == 0) return new Ms2.Ui.Hud.UgcPrepareOutcome(0x51, "", null);
            byte[] payload;
            if (job.IsCn)
            {
                r = DecodeResizePngOffThread(job.SrcGlobal, job.TextureSize, job.TextureSize, fitBanner: false, out payload);
                if (r != 0) return new Ms2.Ui.Hud.UgcPrepareOutcome(r, "", null);
            }
            else
            {
                r = DecodeResizeRgbaOffThread(job.SrcGlobal, job.TextureSize, out var rgba, out int w, out int h);
                if (r != 0) return new Ms2.Ui.Hud.UgcPrepareOutcome(r, "", null);
                if (UploadCancelled(job.Gen)) return new Ms2.Ui.Hud.UgcPrepareOutcome(0xd, "", null);
                r = Ms2.Ui.Hud.UgcUploadFormat.EncodeDxt5Dds(rgba.AsSpan(0, w * h * 4), w, h, out payload);
                if (r != 0) return new Ms2.Ui.Hud.UgcPrepareOutcome(r, "", null);
            }
            r = WriteM2uOffThread(job.Gen, payload, job.M2uGlobal);
            if (r != 0) return new Ms2.Ui.Hud.UgcPrepareOutcome(r, "", null);
        }
        else if (job.Kind == Ms2.Ui.Hud.UgcManager.BlueprintKind)
        {
            if (job.SrcGlobal.Length == 0) return new Ms2.Ui.Hud.UgcPrepareOutcome(0x3d, "", null);
            if (job.DstGlobal.Length == 0) return new Ms2.Ui.Hud.UgcPrepareOutcome(0x4a, "", null);
            r = DecodeResizePngOffThread(job.SrcGlobal, Ms2.Ui.Hud.UgcUploadFormat.BannerMaxWidth, Ms2.Ui.Hud.UgcUploadFormat.BannerMaxHeight, fitBanner: true, out var png);
            if (r != 0) return new Ms2.Ui.Hud.UgcPrepareOutcome(r, "", null);
            r = WriteBytesOffThread(job.Gen, png, job.DstGlobal, 0x49);
            if (r != 0) return new Ms2.Ui.Hud.UgcPrepareOutcome(r, "", null);
        }
        else
        {
            if (job.SrcGlobal.Length == 0) return new Ms2.Ui.Hud.UgcPrepareOutcome(0x3d, "", null);
            if (job.DstGlobal.Length == 0) return new Ms2.Ui.Hud.UgcPrepareOutcome(0x49, "", null);
            r = DecodeResizePngOffThread(job.SrcGlobal, Ms2.Ui.Hud.UgcUploadFormat.IconSize, Ms2.Ui.Hud.UgcUploadFormat.IconSize, fitBanner: false, out var png);
            if (r != 0) return new Ms2.Ui.Hud.UgcPrepareOutcome(r, "", null);
            r = WriteBytesOffThread(job.Gen, png, job.DstGlobal, 0x49);
            if (r != 0) return new Ms2.Ui.Hud.UgcPrepareOutcome(r, "", null);
        }

        // FUN_1418a3db0 (@0x1418a3db0, ugcviewerequip.cpp:1528): chained 48x48 icon upload when capture exists
        Ms2.Ui.Hud.UgcUploadCtrl chained = null;
        if (!UploadCancelled(job.Gen) && job.CaptureGlobal.Length > 0 && job.IconGlobal.Length > 0 && System.IO.File.Exists(job.CaptureGlobal))
        {
            int ir = DecodeResizePngOffThread(job.CaptureGlobal, Ms2.Ui.Hud.UgcUploadFormat.IconSize, Ms2.Ui.Hud.UgcUploadFormat.IconSize, fitBanner: false, out var iconPng);
            if (ir == 0 && WriteBytesOffThread(job.Gen, iconPng, job.IconGlobal, 0x49) == 0)
            {
                var iconFile = new Ms2.Ui.Hud.UgcUploadFile();
                iconFile.Set(job.CaptureClientPath, "upload_i.png", 0, 0);
                chained = new Ms2.Ui.Hud.UgcUploadCtrl
                {
                    Kind = job.Kind == Ms2.Ui.Hud.UgcManager.BlueprintKind ? Ms2.Ui.Hud.UgcManager.BlueprintIconKind : Ms2.Ui.Hud.UgcManager.ItemIconKind,
                    User = job.User,
                    Uid = job.Uid,
                    Name = job.Name,
                    UploadType = job.UploadType,
                    File = iconFile,
                    Viewer = job.Viewer,
                    Result = Ms2.Ui.Hud.UgcManager.UploadIconPath,
                };
            }
        }
        return new Ms2.Ui.Hud.UgcPrepareOutcome(UploadCancelled(job.Gen) ? 0xd : 0, job.DstClientPath, chained);
    }

    static bool ReadUploadSourceImage(string srcGlobal, out byte[] bytes, out Ms2.Ui.Hud.UgcImageInfo.Kind kind) =>
        Ms2.Ui.Hud.UgcUploadFormat.ReadValidatedImage(srcGlobal, UgcFileService.MaxImageSide, out bytes, out kind);

    static Error LoadUploadImage(Image img, byte[] bytes, Ms2.Ui.Hud.UgcImageInfo.Kind kind) => kind switch
    {
        Ms2.Ui.Hud.UgcImageInfo.Kind.Png => img.LoadPngFromBuffer(bytes),
        Ms2.Ui.Hud.UgcImageInfo.Kind.Jpeg => img.LoadJpgFromBuffer(bytes),
        Ms2.Ui.Hud.UgcImageInfo.Kind.Dds => img.LoadDdsFromBuffer(Ms2.Formats.Pixels.DdsPixels.ForGodotReader(bytes)),
        _ => Error.FileUnrecognized,
    };

    int DecodeResizeRgbaOffThread(string srcGlobal, int size, out byte[] rgba, out int width, out int height)
    {
        rgba = null; width = height = 0;
        if (!ReadUploadSourceImage(srcGlobal, out var bytes, out var kind)) return 0x3d;
        lock (EngineCalls.Gate)
        {
            if (dropped || EngineCalls.Closed) return 0xd;
            using var img = new Image();
            if (LoadUploadImage(img, bytes, kind) != Error.Ok || img.IsEmpty()) return 0x3d;
            if (img.IsCompressed() && img.Decompress() != Error.Ok) return 0x3f;
            img.Convert(Image.Format.Rgba8);
            if (size > 0 && (img.GetWidth() != size || img.GetHeight() != size))
                img.Resize(size, size, Image.Interpolation.Trilinear);
            width = img.GetWidth();
            height = img.GetHeight();
            rgba = img.GetData();
            return rgba != null && width > 0 && height > 0 && rgba.Length >= width * height * 4 ? 0 : 0x49;
        }
    }

    int DecodeResizePngOffThread(string srcGlobal, int targetW, int targetH, bool fitBanner, out byte[] png)
    {
        png = null;
        if (!ReadUploadSourceImage(srcGlobal, out var bytes, out var kind)) return 0x3d;
        lock (EngineCalls.Gate)
        {
            if (dropped || EngineCalls.Closed) return 0xd;
            using var img = new Image();
            if (LoadUploadImage(img, bytes, kind) != Error.Ok || img.IsEmpty()) return 0x3d;
            if (img.IsCompressed() && img.Decompress() != Error.Ok) return 0x3f;
            img.Convert(Image.Format.Rgba8);
            int w = targetW, h = targetH;
            if (fitBanner) (w, h) = Ms2.Ui.Hud.UgcUploadFormat.FitBanner(img.GetWidth(), img.GetHeight(), targetW, targetH);
            if (fitBanner && (w <= 0 || h <= 0)) return 0x3d;
            if (w > 0 && h > 0 && (img.GetWidth() != w || img.GetHeight() != h))
                img.Resize(w, h, Image.Interpolation.Trilinear);
            png = img.SavePngToBuffer();
            return png != null && png.Length > 0 ? 0 : 0x49;
        }
    }

    int WriteBytesOffThread(int gen, byte[] data, string dstGlobal, int failCode) =>
        Ms2.Ui.Hud.UgcUploadFormat.WriteStagedBytes(uploadWriteGate, () => UploadCancelled(gen), data, dstGlobal, failCode);

    int WriteM2uOffThread(int gen, byte[] raw, string m2uGlobal)
    {
        if (UploadCancelled(gen)) return 0xd;
        try
        {
            var m2u = Ms2.Ui.Hud.UgcUploadFormat.CompressZlib(raw);
            return WriteBytesOffThread(gen, m2u, m2uGlobal, 0x55);
        }
        catch (Exception) { return 0x55; }
    }

    /// <summary>The downloaded picture of a file name, or null while it is not there.</summary>
    public static Texture2D Texture(string name) => Load(Dir, name, textures);

    /// <summary>The downloaded guild mark of a file name, or null while it is not there.</summary>
    public static Texture2D MarkTexture(string name) => Load(GuildDir, name, markTextures);

    /// <summary>The cached picture of a file name in a download folder (<see cref="Dir"/>, <see cref="GuildDir"/> or
    /// <see cref="WeddingDir"/>); a cache lookup only, nothing is read.</summary>
    public static bool TryCached(string dir, string name, out Texture2D t)
    {
        t = null;
        if (CacheOf(dir) is not { } cache || !Ms2.Ui.UgcPaths.SafeFileName(name) || !cache.TryGetValue(name, out var it)) return false;
        t = it;
        return true;
    }

    /// <summary><see cref="Load"/> off the main thread: a file already in the download folder is decoded on a worker (as
    /// <see cref="Fetch"/> decodes a download) and cached on the main thread, then <paramref name="done"/> says whether the
    /// picture is cached now (a <see cref="FieldBannerDir"/> file is decoded as a look). A file that is not such a picture is
    /// deleted, as Load does; one that cannot be read now stays.</summary>
    public static void Warm(string dir, string name, Action<bool> done)
    {
        var s = instance;
        if (s == null || !s.IsInsideTree() || CacheOf(dir) is not { } cache || !Ms2.Ui.UgcPaths.SafeFileName(name)) { done(false); return; }
        if (cache.TryGetValue(name, out _)) { done(true); return; }
        string g = FileAccess.FileExists(dir + name) ? UnderUgc(dir + name) : null;
        if (g == null) { done(false); return; }
        var into = new Decoded();
        // a registered field banner's file is a look (the m2u's DDS, as CUgcDownloadBanner reads it)
        var work = dir == FieldBannerDir ? s.DecodeLook(g, into) : System.Threading.Tasks.Task.Run(() => s.DecodeOffThread(g, into));
        bool fieldBanner = dir == FieldBannerDir || dir == RollingBannerDir;
        int gen = s.fieldBannerGroup.Gen;
        s.decoding.Add((work, into, img =>
        {
            // the field's banner pictures were released while this decoded (ReleaseFieldBanners): not cached, no answer
            if (fieldBanner && gen != s.fieldBannerGroup.Gen) { img?.Dispose(); return; }
            bool ok = img != null;
            if (ok) cache.Set(name, ImageTexture.CreateFromImage(img));
            else if (into.Refused && FileAccess.FileExists(dir + name)) DirAccess.RemoveAbsolute(dir + name);
            img?.Dispose();
            done(ok);
        }));
        s.SetProcess(true);
    }

    static LruCache<string, ImageTexture> CacheOf(string dir) =>
        dir == Dir ? textures : dir == GuildDir ? markTextures : dir == PosterDir ? posterTextures : dir == WeddingDir ? weddingTextures
        : dir == FieldBannerDir ? fieldBannerTextures : dir == RollingBannerDir ? rollingBannerTextures : null;

    /// <summary>The downloaded wedding profile picture of a file name, or null while it is not there.</summary>
    public static Texture2D WeddingTexture(string name) => Load(WeddingDir, name, weddingTextures);

    /// <summary>The downloaded UGC product icon of a kind (0xc9 item, 0xd1 blueprint) and file name, or null while absent.</summary>
    public static Texture2D ProductIconTexture(int kind, string name) => Load(ProductIconDir(kind), name, ProductIconCache(kind));

    /// <summary>The decoded cube look of a file name (<see cref="CubeLooks.FileName"/>), or null while it is not loaded: a
    /// look is only read off the main thread (<see cref="CubeLooks.Download"/>, whose <see cref="CubeLooks.Ready"/> says when
    /// it is in), as CUgcDownloadLoad reads it on its own thread.</summary>
    public static Texture2D LookTexture(string name) =>
        Ms2.Ui.UgcPaths.SafeFileName(name) && lookTextures.TryGetValue(name, out var t) ? t : null;

    /// <summary>CUgcDownloadLoad for a look already in the folder (DownloadCubeLook's bLocal): decoded on a worker, its texture
    /// cached on the main thread; a file that is not a look is deleted, so the next ask downloads it again (one that cannot be read now stays).</summary>
    void LoadLook(string key, string name)
    {
        string g = Ms2.Ui.UgcPaths.SafeFileName(name) ? UnderUgc(ItemDir + name) : null;
        if (g == null) { Looks.Downloaded(key, false); return; }
        int gen = lookGroup.Gen;
        var into = new Decoded();
        decoding.Add((DecodeLook(g, into), into, img =>
        {
            if (gen != lookGroup.Gen) { img?.Dispose(); return; }
            bool ok = img != null;
            if (ok) lookTextures.Set(name, ImageTexture.CreateFromImage(img));
            else if (into.Refused && FileAccess.FileExists(ItemDir + name)) DirAccess.RemoveAbsolute(ItemDir + name);
            img?.Dispose();
            GD.Print($"ugc images: {(ok ? "loaded" : "not a look")} {key}");
            Looks.Downloaded(key, ok);
        }));
        SetProcess(true);
    }

    /// <summary>A file already in the folder (a download of this run or an earlier one): read and decoded here, at most
    /// <see cref="ProfileImages.MaxDownloadSize"/> bytes and <see cref="ProfileImages.MaxPictureSide"/> pixels each way (a
    /// fresh download is decoded off the main thread by <see cref="Fetch"/> and is in the cache already). A file that is not
    /// such a picture is deleted, so the next ask downloads it again; one that cannot be read now stays.</summary>
    static Texture2D Load(string dir, string name, LruCache<string, ImageTexture> cache)
    {
        if (!Ms2.Ui.UgcPaths.SafeFileName(name)) return null;
        if (cache.TryGetValue(name, out var t)) return t;
        if (!FileAccess.FileExists(dir + name)) return null;
        string g = UnderUgc(dir + name);
        if (g == null) return null;
        var bytes = ProfileImages.ReadPicture(g, out bool refused);
        using var img = bytes == null ? null : Decode(bytes);
        if (img == null)
        {
            if (refused || bytes != null) DirAccess.RemoveAbsolute(dir + name);
            return null;
        }
        var tex = ImageTexture.CreateFromImage(img);
        cache.Set(name, tex);
        return tex;
    }

    /// <summary>The file system path of a user:// file in a download folder; null when a symbolic link or junction under
    /// user://ugc/ would lead it elsewhere (<see cref="Ms2.Ui.UgcPaths.ResolveUnder"/>): nothing is read or written there.</summary>
    static string UnderUgc(string userPath) =>
        Ms2.Ui.UgcPaths.ResolveUnder(ProjectSettings.GlobalizePath(Ms2.Ui.UgcPaths.Root), ProjectSettings.GlobalizePath(userPath));

    /// <summary>CSoapClient::UploadPendingUgc (soapclient.cpp:124-130): preserves 0-byte / &gt;= 1 MiB as empty array (0xd2)
    /// distinct from missing/unopenable file (null).</summary>
    static byte[] ReadUploadFile(string path) => ProfileImages.ReadUploadFile(path);

    /// <summary>A downloaded file's image on a worker into <paramref name="into"/>: the capped read and the header check make no
    /// engine call and run outside the gate; the image is built and handed over under <see cref="EngineCalls.Gate"/> while
    /// the quit has not closed it and the service has not left (none after).</summary>
    void DecodeOffThread(string path, Decoded into)
    {
        var bytes = ProfileImages.ReadPicture(path, out into.Refused);
        if (bytes == null) return;
        var kind = PictureKind(bytes);
        if (kind == UgcImageInfo.Kind.None) { into.Refused = true; return; }
        lock (EngineCalls.Gate)
        {
            if (dropped || EngineCalls.Closed) return;
            into.Image = Decode(bytes, kind);
            into.Refused = into.Image == null;
        }
    }

    /// <summary>A cube look's decode on a worker (CUgcDownloadLoad's own thread), the one entry for a downloaded look and for one
    /// already in the folder.</summary>
    System.Threading.Tasks.Task DecodeLook(string g, Decoded into) => System.Threading.Tasks.Task.Run(() => DecodeLookOffThread(g, into));

    /// <summary>A cube look's texture on a worker into <paramref name="into"/>: the capped read and the look's DDS cut out of
    /// it (<see cref="CubeLooks.LookDds"/>) make no engine call and run outside the gate; the image is loaded through the
    /// header fix and handed over under <see cref="EngineCalls.Gate"/> while the quit has not closed it and the service has
    /// not left (none after).</summary>
    void DecodeLookOffThread(string path, Decoded into)
    {
        var bytes = ProfileImages.ReadPicture(path, out into.Refused);
        if (bytes == null) return;
        var dds = CubeLooks.LookDds(bytes);
        if (dds == null) { into.Refused = true; return; }
        lock (EngineCalls.Gate)
        {
            if (dropped || EngineCalls.Closed) return;
            var img = new Image();
            if (img.LoadDdsFromBuffer(Ms2.Formats.Pixels.DdsPixels.ForGodotReader(dds)) == Error.Ok && !img.IsEmpty()) into.Image = img;
            else { img.Dispose(); into.Refused = true; }
        }
    }

    /// <summary>The kind of a downloaded picture: PNG or JPEG whose header claims no more than
    /// <see cref="ProfileImages.MaxPictureSide"/> pixels each way, else None (nothing is decoded).</summary>
    static UgcImageInfo.Kind PictureKind(byte[] bytes) =>
        UgcImageInfo.Decodable(bytes, ProfileImages.MaxPictureSide) is var kind && kind is UgcImageInfo.Kind.Png or UgcImageInfo.Kind.Jpeg ? kind : UgcImageInfo.Kind.None;

    /// <summary>A downloaded picture's image (<see cref="PictureKind"/>), else null (nothing decoded).</summary>
    static Image Decode(byte[] bytes) => PictureKind(bytes) is var kind && kind != UgcImageInfo.Kind.None ? Decode(bytes, kind) : null;

    static Image Decode(byte[] bytes, UgcImageInfo.Kind kind)
    {
        var img = new Image();
        var err = kind == UgcImageInfo.Kind.Png ? img.LoadPngFromBuffer(bytes) : img.LoadJpgFromBuffer(bytes);
        if (err == Error.Ok && !img.IsEmpty()) return img;
        img.Dispose();
        return null;
    }

    /// <summary>
    /// A key's download into <paramref name="dir"/> (a .part file renamed when complete); <paramref name="done"/> gets
    /// whether the file is in. No <paramref name="host"/> (the caller's, which built <paramref name="url"/>) or a name that is
    /// not a plain file name: failed at once. The request runs on its own thread and stops at
    /// <see cref="ProfileImages.MaxDownloadSize"/>; the body is decoded on a worker (<see cref="Decode"/>), and only a
    /// picture is kept: its texture goes into <paramref name="cache"/> on the main thread before <paramref name="done"/>.
    /// </summary>
    void Fetch(string host, string dir, string key, string url, string name, LruCache<string, ImageTexture> cache, Action<bool> done, DownloadGroup group = null, bool look = false)
    {
        if (string.IsNullOrEmpty(host) || Ms2.Ui.UgcPaths.FileUnder(dir, name) == null) { done(false); return; }
        string part = Ms2.Ui.UgcPaths.PartFileUnder(dir, name, System.Environment.ProcessId, System.Threading.Interlocked.Increment(ref partSeq));
        string targetGlobal = UnderUgc(dir + name);
        if (part == null || targetGlobal == null || UnderUgc(part) == null) { done(false); return; }
        DirAccess.MakeDirRecursiveAbsolute(dir);
        int gen = group?.Gen ?? 0;
        var http = new HttpRequest { DownloadFile = part, Timeout = 20, BodySizeLimit = ProfileImages.MaxDownloadSize, UseThreads = true };
        downloadRequests.Add(http);
        ownParts.Add(part);
        group?.Requests.Add(http);
        group?.Parts.Add(part);
        AddChild(http);
        http.RequestCompleted += (result, code, _, _) =>
        {
            downloadRequests.Remove(http);
            group?.Requests.Remove(http);
            http.QueueFree();
            if (!IsInstanceValid(this) || !IsInsideTree() || (group != null && gen != group.Gen))
            {
                group?.Parts.Remove(part);
                if (ownParts.Remove(part) && FileAccess.FileExists(part)) DirAccess.RemoveAbsolute(part);
                return;
            }
            if (result != (long)HttpRequest.Result.Success || code != 200 || !FileAccess.FileExists(part))
            {
                Finish(null, $"download failed ({(HttpRequest.Result)result}, {code})");
                return;
            }
            string g = ProjectSettings.GlobalizePath(part);
            var into = new Decoded();
            var task = look ? DecodeLook(g, into) : System.Threading.Tasks.Task.Run(() => DecodeOffThread(g, into));
            decoding.Add((task, into, img => Finish(img, look ? "not a look" : "not a picture")));
            SetProcess(true);
        };
        if (http.Request(url) != Error.Ok)
        {
            downloadRequests.Remove(http);
            group?.Requests.Remove(http);
            group?.Parts.Remove(part);
            if (ownParts.Remove(part) && FileAccess.FileExists(part)) DirAccess.RemoveAbsolute(part);
            http.QueueFree();
            done(false);
        }

        void Finish(Image img, string why)
        {
            group?.Parts.Remove(part);
            ownParts.Remove(part);
            if (group != null && gen != group.Gen)
            {
                img?.Dispose();
                if (FileAccess.FileExists(part)) DirAccess.RemoveAbsolute(part);
                return;
            }
            bool renamed = img != null && DirAccess.RenameAbsolute(part, dir + name) == Error.Ok;
            // CUgcDownloadCtrl::OnFailure / Downloading (src/ms2/client/ms2/ugcmanager_2.cpp:389-430): accept an
            // already-present readable target when a racing download finished first, gated on non-empty regular size.
            bool ok = img != null && (renamed || Ms2.Ui.UgcPaths.IsValidCachedFile(targetGlobal, ProfileImages.MaxDownloadSize));
            if (ok) cache.Set(name, ImageTexture.CreateFromImage(img));
            img?.Dispose();
            if (!renamed && FileAccess.FileExists(part)) DirAccess.RemoveAbsolute(part);
            GD.Print($"ugc images: {(ok ? "downloaded" : why)} {key}");
            done(ok);
        }
    }

    readonly HashSet<HttpRequest> uploadRequests = new();
    int uploadGen;

    /// <summary>Cancels all in-flight UGC upload POST requests, drops pending off-thread file reads and upload prepares, and invalidates pending retry timers (logout, server switch, quit).</summary>
    public static void CancelUploads() => instance?.CancelAllUploads();

    void CancelAllUploads()
    {
        lock (uploadWriteGate) System.Threading.Interlocked.Increment(ref uploadGen);
        fileReads.Clear();
        uploadPrepares.Clear();
        foreach (var h in uploadRequests)
            if (IsInstanceValid(h)) { h.CancelRequest(); h.QueueFree(); }
        uploadRequests.Clear();
        if (decoding.Count == 0 && fileReads.Count == 0 && uploadPrepares.Count == 0) SetProcess(false);
    }

    /// <summary>
    /// CSoapClient::UploadUgcFile in SOAP mode 2: the body posted to urq.aspx off-thread up to 3 times, 500 ms apart,
    /// while the answer is code 5 (no answer) or 6 (not two fields); <paramref name="done"/> gets the last answer's text
    /// and the upload buffer reference is released as soon as the final request completes or fails.
    /// </summary>
    public static bool Post(byte[] body, Action<string> done)
    {
        var url = Images.UploadUrl;
        if (instance == null || url == null) return false;
        instance.Post(url, body, 3, System.Threading.Volatile.Read(ref instance.uploadGen), (_, text) => done(text));
        return true;
    }

    void Post(string url, byte[] body, int tries, int gen, Action<int, string> done)
    {
        if (gen != System.Threading.Volatile.Read(ref uploadGen) || !IsInsideTree()) { body = null; return; }
        var http = new HttpRequest { Timeout = 20, BodySizeLimit = MaxReplySize, UseThreads = true };
        uploadRequests.Add(http);
        AddChild(http);
        byte[] retryBody = tries > 1 ? body : null;
        http.RequestCompleted += (result, code, _, reply) =>
        {
            uploadRequests.Remove(http);
            http.QueueFree();
            if (gen != uploadGen || !IsInstanceValid(this) || !IsInsideTree()) { retryBody = null; return; }
            var (c, text) = result == (long)HttpRequest.Result.Success ? ProfileImages.ParseUploadReply(reply) : (5, "");
            if ((c == 5 || c == 6) && tries > 1 && retryBody != null)
            {
                var nextBody = retryBody;
                retryBody = null;
                GD.Print($"profile images: upload answer {code} '{System.Text.Encoding.UTF8.GetString(reply ?? Array.Empty<byte>())}', trying again");
                TreeTimers.After(GetTree(), 0.5, () =>
                {
                    var sendBody = nextBody;
                    nextBody = null;
                    if (gen != uploadGen || !IsInstanceValid(this) || !IsInsideTree()) { sendBody = null; return; }
                    Post(url, sendBody, tries - 1, gen, done);
                }, ignoreTimeScale: true);
                return;
            }
            retryBody = null;
            done(c, text);
        };
        var err = http.RequestRaw(url, new[] { "Content-Type: application/octet-stream" }, HttpClient.Method.Post, body);
        body = null;    // drop local ref once handed to RequestRaw (retryBody kept only if tries > 1)
        if (err != Error.Ok)
        {
            retryBody = null;
            uploadRequests.Remove(http);
            http.QueueFree();
            if (gen != uploadGen || !IsInstanceValid(this) || !IsInsideTree()) return;
            done(5, "");
        }
    }

    readonly HashSet<HttpRequest> rankingRequests = new();
    int rankingGen;

    /// <summary>Cancels all in-flight ranking POST requests and invalidates pending retry timers (logout, server switch, quit).</summary>
    public static void CancelRankings() => instance?.CancelAllRankings();

    void CancelAllRankings()
    {
        rankingGen++;
        foreach (var h in rankingRequests)
            if (IsInstanceValid(h)) { h.CancelRequest(); h.QueueFree(); }
        rankingRequests.Clear();
    }

    /// <summary>
    /// CSoapClient::RequestGameRanking (@0x141770670, soapclient.cpp:204-221): posts the binary request body off-thread to
    /// m_strPath + "irrq.aspx" up to 3 times, 500 ms apart on failure, delivering (0, compressedReply) on HTTP 200 or
    /// (0xc, null) otherwise.
    /// </summary>
    public static bool PostRanking(byte[] body, Action<int, byte[]> done)
    {
        var url = Images.RankingUrl;
        if (instance == null || url == null) { done(0xc, null); return false; }
        instance.PostBinary(url, body, 3, instance.rankingGen, done);
        return true;
    }

    void PostBinary(string url, byte[] body, int tries, int gen, Action<int, byte[]> done)
    {
        if (gen != rankingGen || !IsInsideTree()) return;
        var http = new HttpRequest { Timeout = 20, BodySizeLimit = MaxRankingReplySize, UseThreads = true };
        rankingRequests.Add(http);
        AddChild(http);
        http.RequestCompleted += (result, code, _, reply) =>
        {
            rankingRequests.Remove(http);
            http.QueueFree();
            if (gen != rankingGen || !IsInstanceValid(this) || !IsInsideTree()) return;
            if (result == (long)HttpRequest.Result.Success && code == 200)
            {
                done(0, reply);
                return;
            }
            if (tries > 1)
            {
                TreeTimers.After(GetTree(), 0.5, () =>
                {
                    if (gen != rankingGen || !IsInstanceValid(this) || !IsInsideTree()) return;
                    PostBinary(url, body, tries - 1, gen, done);
                }, ignoreTimeScale: true);
                return;
            }
            done(0xc, null);
        };
        if (http.RequestRaw(url, new[] { "Content-Type: application/octet-stream" }, HttpClient.Method.Post, body) != Error.Ok)
        { rankingRequests.Remove(http); http.QueueFree(); done(0xc, null); }
    }
}
