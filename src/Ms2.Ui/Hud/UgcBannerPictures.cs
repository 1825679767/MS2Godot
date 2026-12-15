using Ms2.Formats.World;
using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// The pictures on the field's UGC banners (CUgcManager, ugcmanager_4.cpp): the banner registrations (m_mapBanner), the picture
/// each banner object shows on its "Index00MeshName" mesh (FUN_141888770, :2409), the banner picture downloads
/// (DownloadBannerImage @0x141884af0, :1748; CUgcDownloadBanner, ugcmanager_2.cpp:674-700) and the rolling images
/// (FUN_14188c6f0 @0x14188c6f0, :3315). The world layer draws <see cref="PictureChanged"/>; this class holds no textures.
/// </summary>
public sealed class UgcBannerPictures
{
    /// <summary>GetDownloadFilePath's kind of a registered banner picture (FUN_141887dc0, :2325).</summary>
    public const int BannerFileKind = 3;
    /// <summary>GetDownloadFilePath's kind of a rolling image (ApplyOrDownloadRollingBanner @0x14188c5b0, :3301).</summary>
    public const int RollingFileKind = 0xce;

    /// <summary>What a banner object's decal shows.</summary>
    public enum Source : byte
    {
        /// <summary>The mesh's own decal, cached by CacheBannerObjectTextures (GetObjectTexture, :2312).</summary>
        Own,
        /// <summary>m_spDefaultTexture, CommonResource DEFAULT_BLIND_BANNER_PATH (ctor, :557-559; FUN_1418885b0, :2393).</summary>
        Default,
        /// <summary>A downloaded file of <see cref="Picture.Kind"/> named <see cref="Picture.Name"/>.</summary>
        File,
    }

    public readonly record struct Picture(Source Source, int Kind = 0, string Name = null)
    {
        public static readonly Picture Own = new(Source.Own);
        public static readonly Picture Default = new(Source.Default);
    }

    /// <summary>_access(GetDownloadFilePath(kind, name), 0) == 0: the downloaded file is on disk.</summary>
    public Func<int, string, bool> Exists = (_, _) => false;
    /// <summary>WorldService::GetBannerEntity(id) != 0: the field has the banner object.</summary>
    public Func<int, bool> HasEntity = _ => false;
    /// <summary>BlindManager::IsBlockedId(2, uid): the player blinded the upload.</summary>
    public Func<ulong, bool> Blinded = _ => false;
    /// <summary>m_spDefaultTexture != 0.</summary>
    public Func<bool> HasDefault = () => false;
    /// <summary>WorldService::GetFieldId.</summary>
    public Func<int> FieldId = () => 0;
    /// <summary>GetRandomRange(count, 0): a number in [0, count).</summary>
    public Func<int, int> Random = n => System.Random.Shared.Next(n);

    /// <summary>FUN_141888770 on a banner: the world layer draws <see cref="Picture"/> on the banner's decal mesh.</summary>
    public event Action<int, Picture> PictureChanged;
    /// <summary>PushDownload of a banner picture (kind 3) or a rolling image (kind 0xce): kind, the url key, the file name.
    /// <see cref="Downloaded"/> answers it.</summary>
    public event Action<int, string, string> DownloadRequested;

    /// <summary>The banner table (CFieldBannerData) FUN_14188c6f0 reads the field's banners from.</summary>
    public FieldBannerTable Banners { get; set; }
    readonly Dictionary<int, UgcRegistBanner> registered = new();
    readonly Dictionary<int, Picture> shown = new();
    readonly List<UgcBannerRollingImage> rolling = new();
    // CUgcDownloadDown::Push (ugcmanager_2.cpp:1474-1558): one download per url; CUgcDownloadBanner keeps the first push's param
    // (copied only for a new download, :1554) and its first post (AddProxy returns once m_spPost is set, :660);
    // CUgcDownloadBannerRollingImage's AddProxy (:1195-1205) keeps the last id list.
    readonly Dictionary<string, UgcRegistBanner> bannerDownloads = new(StringComparer.Ordinal);
    readonly Dictionary<string, IReadOnlyList<int>> rollingDownloads = new(StringComparer.Ordinal);
    readonly HashSet<string> refetched = new(StringComparer.Ordinal);

    public UgcBannerPictures(FieldBannerTable banners) => Banners = banners;

    /// <summary>The CommonResource key of m_spDefaultTexture's file (commonresource.cpp:103, +0xb0; CUgcManager ctor,
    /// ugcmanager_4.cpp:557-559).</summary>
    public const string DefaultPictureKey = "DEFAULT_BLIND_BANNER_PATH";
    const string ImageArchive = "Resource/Image";

    /// <summary>The image archive entry of the default blind picture's path ("Resource/Image/..."), or (null, null).</summary>
    public static (string Archive, string Entry) DefaultPictureEntry(string path)
    {
        if (string.IsNullOrEmpty(path)) return (null, null);
        string entry = path.Replace('\\', '/').ToLowerInvariant();
        const string prefix = "resource/image/";
        int at = entry.IndexOf(prefix, StringComparison.Ordinal);
        return at < 0 ? (null, null) : (ImageArchive, entry[(at + prefix.Length)..]);
    }

    /// <summary>GetRegistBanner: the kept registration of the banner, or null.</summary>
    public UgcRegistBanner Registered(int bannerId) => registered.TryGetValue(bannerId, out var b) ? b : null;

    /// <summary>The picture the banner shows now; <see cref="Picture.Own"/> when nothing was put on it.</summary>
    public Picture Shown(int bannerId) => shown.TryGetValue(bannerId, out var p) ? p : Picture.Own;

    /// <summary>Every banner with a picture put on it this field.</summary>
    public IReadOnlyDictionary<int, Picture> AllShown => shown;

    /// <summary>The rolling images of the last banners-loaded packet (m_rollingImages).</summary>
    public IReadOnlyList<UgcBannerRollingImage> RollingImages => rolling;

    /// <summary>FUN_141027490 (ugcimagepath.cpp:173): "a/b/c/d/e" -> "bc_d_e"; any other part count gives "". A name that is
    /// not a plain file name (<see cref="UgcPaths.SafeFileName"/>: "..", a separator, a drive) gives "" too, as
    /// <see cref="ProfileImages"/>' names do: the file layer refuses it, so nothing is fetched for it.</summary>
    public static string BannerFileName(string key)
    {
        if (string.IsNullOrEmpty(key)) return "";
        var p = key.Split('/');
        return p.Length == 5 ? Safe(p[1] + p[2] + "_" + p[3] + "_" + p[4]) : "";
    }

    /// <summary>FUN_141027770 (ugcimagepath.cpp:195): "a/b/c" -> "c"; any other part count, or a name that is not a plain
    /// file name, gives "".</summary>
    public static string RollingFileName(string url)
    {
        if (string.IsNullOrEmpty(url)) return "";
        var p = url.Split('/');
        return p.Length == 3 ? Safe(p[2]) : "";
    }

    static string Safe(string name) => UgcPaths.SafeFileName(name) ? name : "";

    /// <summary>The banners-loaded packet's handler (@0x14188eb30, :3697-3751): the rolling images, every registration through
    /// <see cref="Register"/> (:3734), then the rolling images on the banners nobody registered (FUN_14188c6f0, :3751).</summary>
    public void Loaded(IReadOnlyList<UgcBannerRollingImage> images, IReadOnlyList<(long BannerId, UgcRegistBanner Banner)> regs)
    {
        rolling.Clear();
        if (images != null) rolling.AddRange(images);
        if (regs != null)
            foreach (var (id, banner) in regs) Register((int)id, banner);
        ShowRollingImages();
    }

    /// <summary>FUN_141887dc0 (@0x141887dc0, ugcmanager_4.cpp:2297-2347): the same registration does nothing; none removes the
    /// key and puts the mesh's own decal back; a blinded upload goes to <see cref="Remove"/>; a picture on disk is shown and the
    /// registration kept only when the banner object exists (FUN_1418881e0, :2351-2366); otherwise the picture is downloaded.</summary>
    public void Register(int bannerId, UgcRegistBanner banner)
    {
        if (ReferenceEquals(Registered(bannerId), banner)) return;
        if (banner == null)
        {
            registered.Remove(bannerId);
            if (HasEntity(bannerId)) Show(bannerId, Picture.Own);
        }
        else if (Blinded(unchecked((ulong)banner.UploadUid)))
            Remove(bannerId);
        else
        {
            string name = BannerFileName(banner.Url);
            // GetDownloadFilePath(3, url) with a key of another part count is the folder itself: _access succeeds and the
            // texture load fails (FUN_1418881e0 -> DownloadBannerImage, whose download cannot be saved there). The key is
            // kept and nothing is drawn or fetched.
            if (name.Length == 0 || Exists(BannerFileKind, name))
            {
                if (!HasEntity(bannerId)) return;
                if (name.Length != 0) Show(bannerId, new Picture(Source.File, BannerFileKind, name));
                registered[bannerId] = banner;
            }
            else Download(banner);
        }
    }

    /// <summary>FUN_1418885b0 (@0x1418885b0, ugcmanager_4.cpp:2382-2405): removes the key; the banner object shows the default
    /// blind picture, or its own decal when there is none. UIReportDialog's OnSelectWallPoster calls it for a reported
    /// banner (uireportdialog.cpp:437-438).</summary>
    public void Remove(int bannerId)
    {
        registered.Remove(bannerId);
        if (HasEntity(bannerId)) Show(bannerId, HasDefault() ? Picture.Default : Picture.Own);
    }

    /// <summary>DownloadBannerImage (@0x141884af0, ugcmanager_4.cpp:1748-1766): an empty url fetches nothing.</summary>
    void Download(UgcRegistBanner banner)
    {
        if (string.IsNullOrEmpty(banner.Url) || !bannerDownloads.TryAdd(banner.Url, banner)) return;
        DownloadRequested?.Invoke(BannerFileKind, banner.Url, BannerFileName(banner.Url));
    }

    /// <summary>The download of <paramref name="key"/> ended. CUgcDownloadBanner::ProcessResult (ugcmanager_2.cpp:684-700): on
    /// success a new registration (the first push's type, user, upload and post, the url) goes through <see cref="Register"/>
    /// under that post's banner id; a later push of the same url while it downloads adds nothing (AddProxy, :658-671). CUgcDownloadBannerRollingImage::ProcessResult: ApplyBannerTexture
    /// (@0x141888420, :2369) on each banner of the last id list.</summary>
    public void Downloaded(int kind, string key, bool ok)
    {
        if (key == null) return;
        if (kind == BannerFileKind)
        {
            if (!bannerDownloads.Remove(key, out var first) || !ok) return;
            Register((int)first.BannerId, first with { Url = key });
        }
        else if (kind == RollingFileKind)
        {
            if (!rollingDownloads.Remove(key, out var ids) || !ok) return;
            ApplyRolling(key, ids);
        }
    }

    /// <summary>The world layer could not decode the banner's file. FUN_1418881e0 (:2357-2361): a texture that does not load
    /// downloads the registration's picture again. MS2-FUNCTIONAL: the client's texture load is synchronous; here the decode
    /// runs off the main thread and reports later. A file is fetched again once, so a file that never decodes cannot loop.
    /// ApplyBannerTexture's failed load (:2375-2377) only returns 0, so a rolling image is not fetched again.</summary>
    public void DecodeFailed(int bannerId, Picture picture)
    {
        if (picture.Source != Source.File || picture.Kind != BannerFileKind) return;
        var banner = Registered(bannerId);
        if (banner == null || BannerFileName(banner.Url) != picture.Name || !refetched.Add(picture.Name)) return;
        Download(banner);
    }

    /// <summary>FUN_14188c6f0 (@0x14188c6f0, ugcmanager_4.cpp:3315-3359): for each banner of the field (CRBMap by id) nobody
    /// registered, its rolling image (FindRollingImageByBanner, :3249) or a random default one (GetRandomRollingImage, :3271);
    /// the banners are grouped by image url (CRBMap&lt;CString&gt;, ordinal order) and each url is shown or downloaded.</summary>
    void ShowRollingImages()
    {
        if (rolling.Count == 0) return;
        var field = (Banners ?? FieldBannerTable.Empty).GetBannersOfField(FieldId());
        if (field.Count == 0) return;
        var ids = new int[field.Count];
        for (int i = 0; i < ids.Length; i++) ids[i] = field[i].Id;
        Array.Sort(ids);
        var urls = new SortedDictionary<string, List<int>>(StringComparer.Ordinal);
        foreach (int id in ids)
        {
            if (Registered(id) != null) continue;
            var image = FindRolling(id) ?? RandomRolling();
            if (image == null) continue;
            string url = image.ImageUrl ?? "";
            if (!urls.TryGetValue(url, out var list)) urls[url] = list = new List<int>();
            list.Add(id);
        }
        foreach (var (url, list) in urls) ApplyOrDownloadRolling(url, list);
    }

    /// <summary>FindRollingImageByBanner (@0x14188c300): the image with the banner id and m_n20 == 1.</summary>
    public UgcBannerRollingImage FindRolling(int bannerId)
    {
        string target = bannerId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        foreach (var img in rolling)
        {
            if (img.Active != 1 || string.IsNullOrEmpty(img.BannerIds)) continue;
            foreach (var part in img.BannerIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (part == target) return img;
        }
        return null;
    }

    /// <summary>GetRandomRollingImage (@0x14188c430): GetRandomRange(count, 0) over the images with m_n20 == 0.</summary>
    UgcBannerRollingImage RandomRolling()
    {
        int count = 0;
        foreach (var img in rolling) if (img.Active == 0) count++;
        if (count == 0) return null;
        int pick = Random(count);
        foreach (var img in rolling)
            if (img.Active == 0 && pick-- == 0) return img;
        return null;
    }

    /// <summary>ApplyOrDownloadRollingBanner (@0x14188c5b0, :3298-3311) and DownloadRollingBanner (@0x141885770, :1900).</summary>
    void ApplyOrDownloadRolling(string url, IReadOnlyList<int> ids)
    {
        string name = RollingFileName(url);
        if (name.Length != 0 && Exists(RollingFileKind, name))
        {
            ApplyRolling(url, ids);
            return;
        }
        if (name.Length == 0) return;   // the folder path: _access succeeds, the load fails, nothing is drawn
        bool fetching = rollingDownloads.ContainsKey(url);
        rollingDownloads[url] = ids;
        if (!fetching) DownloadRequested?.Invoke(RollingFileKind, url, name);
    }

    /// <summary>ApplyBannerTexture (@0x141888420, :2369-2378): needs the banner object.</summary>
    void ApplyRolling(string url, IReadOnlyList<int> ids)
    {
        var picture = new Picture(Source.File, RollingFileKind, RollingFileName(url));
        foreach (int id in ids)
            if (HasEntity(id)) Show(id, picture);
    }

    void Show(int bannerId, Picture picture)
    {
        if (picture == Picture.Own) shown.Remove(bannerId);
        else shown[bannerId] = picture;
        PictureChanged?.Invoke(bannerId, picture);
    }

    /// <summary>The field's banner objects are gone (FUN_1418894d0, ugcmanager_4.cpp:2639, drops the cached textures): the
    /// pictures put on them are forgotten; the next field's banners-loaded packet puts them on again. The downloads still
    /// running are dropped with the field's pictures (the game layer cancels them): the next field's push of a registration
    /// whose file is not in starts its download again.</summary>
    public void FieldLeft()
    {
        shown.Clear();
        bannerDownloads.Clear();
        rollingDownloads.Clear();
    }

    /// <summary>Logout: everything goes.</summary>
    public void Clear()
    {
        registered.Clear();
        shown.Clear();
        rolling.Clear();
        bannerDownloads.Clear();
        rollingDownloads.Clear();
        refetched.Clear();
    }
}
