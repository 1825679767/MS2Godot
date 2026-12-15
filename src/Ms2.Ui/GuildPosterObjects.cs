namespace Ms2.Ui;

/// <summary>
/// The guild house posters (CInteractGuildPosterObject, kind 7): the picture a poster shows is the file the guild keeps for the
/// poster's house poster id (CGuildInfo::FUN_1404d2220, the "records" of the guild packets), taken from the kind 8 download folder
/// ("./Custom/Download/Guild/Poster", GetGuildPosterPath @0x1410298b0) and set as decal map 0 of the poster's picture mesh
/// (CUgcManager::FUN_141888770, the same draw as a ranking board's, see <c>FieldRankingBoards</c>).
/// <list type="bullet">
/// <item><see cref="UpdateGuildPoster"/> is CGuildManager::UpdateGuildPoster (@0x1413baef0, guildmanager.cpp:997-1007): every poster
/// object whose row's housePosterId is the id updates (the feature gate is the book's, <see cref="GuildBook.UpdateGuildPoster"/>).</item>
/// <item><see cref="Start"/> is vfunc_1 (@0x141402d60, interactobject.cpp:1589-1598): a registered poster updates once, with the
/// guild house feature (0x5b) on.</item>
/// <item><see cref="UpdatePoster"/> is @0x141402eb0 (interactobject.cpp:1616-1635): a key the blind list holds (type 5) takes the
/// default texture; any other key draws its file once the file is there (FUN_141403180, :1637-1651), else the poster keeps its
/// own decal.</item>
/// <item>A file that is not there is fetched (<see cref="Download"/>, CUgcManager::DownloadGuildPoster @0x1418851e0,
/// ugcmanager_4.cpp:1835-1847, the call of FUN_1410299f0 @0x1410299f0, ugcimagepath.cpp:523-543); its end updates the posters of
/// its house poster id again (<see cref="Downloaded"/>).</item>
/// <item>The poster upload's preview and its undo (CUgcViewerGuildPoster vfunc_3 / vfunc_4, <see cref="ShowFile"/> and
/// <see cref="Restore"/>).</item>
/// </list>
/// A missing or empty key draws nothing, as in the client: FUN_1410299f0 then returns CommonResource m_strNoGuild (+0x98,
/// commonResource.xml DEFAULT_GUILD_MARK_IMAGE_PATH = "./Data/Resource/Image/Guild/default.png" on both data sets), but that file
/// exists only packed in Image.m2d, so FUN_141403180's <c>_waccess</c> fails (interactobject.cpp:1645) and the poster keeps its
/// own decal until the file is in.
/// </summary>
public sealed class GuildPosterObjects
{
    /// <summary>GetGuildPosterPath's folder (@0x1410298b0).</summary>
    public const string Folder = "./Custom/Download/Guild/Poster";

    /// <summary>CInteractGuildPosterObject::vfunc_5: the kind of a guild poster object.</summary>
    public const byte PosterKind = 7;

    /// <summary>CInteractGuildPosterObject::vfunc_1's feature (IsFeatureEnabled(0x5b), the guild house).</summary>
    public const int HouseFeature = 0x5b;

    /// <summary>The guild's poster key of a house poster id (CGuildInfo::FUN_1404d2220), "" for none.</summary>
    public Func<int, string> PosterKey = _ => "";

    /// <summary>BlindManager::IsBlocked(5, key).</summary>
    public Func<string, bool> Blocked = _ => false;

    /// <summary>_waccess on GetDownloadFilePath(8, key): whether the poster's file name is in the download folder.</summary>
    public Func<string, bool> Exists = _ => false;

    /// <summary>CFeatureManager::IsFeatureEnabled.</summary>
    public Func<int, bool> FeatureEnabled = _ => false;

    /// <summary>A poster's picture: the object and the file under <see cref="Folder"/> to draw, or "" for the default texture
    /// (a blocked key: <c>GetDefaultTexture</c>).</summary>
    public event Action<LiveInteractObject, string> PictureChanged;

    /// <summary>DAT_143accfc0: the host the downloads come from (Ugc mode 0x11), the profile pictures' and guild marks' one.</summary>
    public Func<string> Host = () => "";

    /// <summary>A download to start (CUgcDownloadDown::Push of a type 8 param): the key, its url and the file name to keep it under.</summary>
    public event Action<string, string, string> DownloadRequested;

    /// <summary>An upload's preview on a poster (CUgcViewerGuildPoster::vfunc_3 -> FUN_141403180): the object and the thumbnail path.</summary>
    public event Action<LiveInteractObject, string> PreviewShown;

    /// <summary>The downloads under way by key (CUgcDownloadDown::m_mapAll), each with the house poster id its proxy holds.</summary>
    readonly Dictionary<string, int> pending = new(StringComparer.Ordinal);

    /// <summary>The field's objects (WorldService::GetInteractObjectsByCategory(7) reads them).</summary>
    public Func<IReadOnlyList<LiveInteractObject>> Objects = () => Array.Empty<LiveInteractObject>();

    /// <summary>FUN_141027600 (@0x141027600, ugcimagepath.cpp:184): a key of 6 parts split on "/" gives "{1}{2}_{3}_{5}", any
    /// other "". The key is the server's: a name that is not one plain file name (<see cref="UgcPaths.SafeFileName"/>) is "".</summary>
    public static string FileName(string key)
    {
        var parts = (key ?? "").Split('/');
        if (parts.Length != 6) return "";
        string name = parts[1] + parts[2] + "_" + parts[3] + "_" + parts[5];
        return UgcPaths.SafeFileName(name) ? name : "";
    }

    /// <summary>GetGuildPosterPath (@0x1410298b0): "" for an empty key, else the download folder's file.</summary>
    public static string PosterPath(string key) => string.IsNullOrEmpty(key) ? "" : Folder + "/" + FileName(key);

    /// <summary>The key's file name if <paramref name="path"/> is one of <see cref="PosterPath"/>'s, else null.</summary>
    public static string FileOfPath(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        var p = path.Replace('\\', '/');
        const string folder = "custom/download/guild/poster/";
        int at = p.IndexOf(folder, StringComparison.OrdinalIgnoreCase);
        if (at < 0) return null;
        var file = p[(at + folder.Length)..];
        return file.Length == 0 || file.Contains('/') ? null : file;
    }

    /// <summary>
    /// FUN_1410299f0 (@0x1410299f0, ugcimagepath.cpp:523-543): the picture path for a poster key. An empty key gives "" (the
    /// client's no-guild image, which no decal draws). A file that is there gives <see cref="PosterPath"/>; one that is not starts
    /// its download when <paramref name="download"/> is set (<see cref="Download"/>) and gives "".
    /// </summary>
    public string Path(string key, int index, bool download)
    {
        if (string.IsNullOrEmpty(key)) return "";
        if (Exists(FileName(key))) return PosterPath(key);
        if (download) Download(key, index);
        return "";
    }

    /// <summary>
    /// CUgcManager::DownloadGuildPoster (@0x1418851e0): a type 8 download of the key (the param's url), the proxy holding the house
    /// poster id. CUgcDownloadDown::Push (@ugcmanager_2.cpp:1474) keeps one download per url: a key already being fetched only
    /// takes the new proxy (CUgcDownloadGuildPoster::AddProxy @0x141872550 keeps the last one). A key without a file name fetches
    /// nothing (MakePath @0x141872630 leaves no file to write). The proxy's guild id and object name are not read again
    /// (ProcessResult reads the index alone), so they are not kept.
    /// </summary>
    public void Download(string key, int index)
    {
        if (string.IsNullOrEmpty(key) || FileName(key).Length == 0) return;
        bool fetching = pending.ContainsKey(key);
        pending[key] = index;
        if (!fetching) DownloadRequested?.Invoke(key, Host() + "/" + key, FileName(key));
    }

    /// <summary>CUgcDownloadGuildPoster::ProcessResult (@0x141872730, ugcmanager_2.cpp:959-964): on success (m_nResult 0)
    /// CGuildManager::UpdateGuildPoster(the proxy's index, 0), gated on the guild house feature as that function is. A failed
    /// download updates nothing; the key can be asked for again.</summary>
    public void Downloaded(string key, bool ok)
    {
        if (key == null || !pending.Remove(key, out int index)) return;
        if (ok && FeatureEnabled(HouseFeature)) UpdateGuildPoster(index, false);
    }

    /// <summary>WorldService::FindProp(name) as a guild poster (the dynamic_cast of CUgcViewerGuildPoster's vfunc_3 / vfunc_4), null
    /// for none.</summary>
    LiveInteractObject FindPoster(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        var all = Objects();
        for (int i = 0; i < all.Count; i++)
            if (all[i].Kind == PosterKind && all[i].Name == name) return all[i];
        return null;
    }

    /// <summary>CUgcViewerGuildPoster::vfunc_3's draw (@0x1418a21e0, ugcviewerequip.cpp:969-993): the poster of that name shows the
    /// thumbnail (FUN_141403180: an object with an entity and a path that is not empty).</summary>
    public void ShowFile(string name, string thumbnailPath)
    {
        if (string.IsNullOrEmpty(thumbnailPath) || FindPoster(name) is not { Entity: not null } o) return;
        PreviewShown?.Invoke(o, thumbnailPath);
    }

    /// <summary>CUgcViewerGuildPoster::vfunc_4 (@0x1418a2520, ugcviewerequip.cpp:996-1002): the poster of that name updates again
    /// (UpdatePoster(1)). Deviation: a poster with no key or no file yet draws nothing there in the client, so a cancelled
    /// preview stayed on it until the field reloaded; here it goes back to its own decal.</summary>
    public void Restore(string name)
    {
        if (FindPoster(name) is { Entity: not null } o && !UpdatePoster(o, true)) PictureChanged?.Invoke(o, "");
    }

    /// <summary>CGuildManager::UpdateGuildPoster's loop (@0x1413baef0): the posters of the field with this house poster id.</summary>
    public void UpdateGuildPoster(int posterId, bool show)
    {
        var all = Objects();
        for (int i = 0; i < all.Count; i++)
        {
            var o = all[i];
            if (o.Kind != PosterKind || HousePosterId(o) != posterId) continue;
            UpdatePoster(o, show);
        }
    }

    /// <summary>CInteractGuildPosterObject::vfunc_1 (@0x141402d60): every poster of the field updates once, with the guild house on.</summary>
    public void Start(IReadOnlyList<LiveInteractObject> objects)
    {
        if (objects == null || !FeatureEnabled(HouseFeature)) return;
        for (int i = 0; i < objects.Count; i++)
            if (objects[i].Kind == PosterKind) UpdatePoster(objects[i], true);
    }

    /// <summary>CInteractGuildPosterObject::GetHousePosterId (@0x141402e60): the row's housePosterId, 0 without a row.</summary>
    public static int HousePosterId(LiveInteractObject o) => o?.Row?.HousePosterId ?? 0;

    /// <summary>CInteractGuildPosterObject::UpdatePoster (@0x141402eb0): nothing without the object's entity. True when the
    /// poster was drawn (the default texture or a file).</summary>
    public bool UpdatePoster(LiveInteractObject o, bool show)
    {
        if (o?.Entity == null) return false;
        string key = PosterKey(HousePosterId(o)) ?? "";
        // FUN_1410299f0 runs first (it asks for the download), then the blind list is read
        string file = Path(key, HousePosterId(o), show);
        if (Blocked(key)) { PictureChanged?.Invoke(o, ""); return true; }
        if (FileOfPath(file) == null) return false;                       // FUN_141403180: only a file that is there
        PictureChanged?.Invoke(o, file);
        return true;
    }
}
