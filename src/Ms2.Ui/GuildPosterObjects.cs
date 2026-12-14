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
/// </list>
/// STILL-OPEN: CUgcManager::DownloadGuildPoster, which FUN_1410299f0 (@0x1410299f0, ugcimagepath.cpp:523-543) calls for a file that
/// is not there, has no body in the decompile, so a missing poster file is not fetched (the poster keeps its own decal until the
/// file is in the folder); the client's no-guild image for a missing file is a UI picture, not a decal texture, and is not drawn.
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
    /// FUN_1410299f0 (@0x1410299f0) without its download: the picture path for a poster key. An empty key or a file that is not
    /// there gives "" (the client's no-guild image, which no decal draws), else <see cref="PosterPath"/>.
    /// </summary>
    public string Path(string key)
    {
        if (string.IsNullOrEmpty(key)) return "";
        return Exists(FileName(key)) ? PosterPath(key) : "";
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

    /// <summary>CInteractGuildPosterObject::UpdatePoster (@0x141402eb0): nothing without the object's entity.</summary>
    public void UpdatePoster(LiveInteractObject o, bool show)
    {
        if (o?.Entity == null) return;
        string key = PosterKey(HousePosterId(o)) ?? "";
        // FUN_1410299f0 runs first (it asks for the download), then the blind list is read
        string file = Path(key);
        if (Blocked(key)) { PictureChanged?.Invoke(o, ""); return; }
        if (FileOfPath(file) != null) PictureChanged?.Invoke(o, file);   // FUN_141403180: only a file that is there
    }
}
