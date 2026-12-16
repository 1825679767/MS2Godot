namespace Ms2.Ui;

/// <summary>
/// The client's wedding profile picture paths and type-10 downloads (GetWeddingProfileImagePath @0x141029090 and
/// FUN_1410291d0 @0x1410291d0, ugcimagepath.cpp:447-474; CUgcManager::DownloadWeddingProfileImage @0x141884f10,
/// ugcmanager_4.cpp:1796; CUgcDownloadWeddingProfile, ugcmanager_2.cpp:803-856), without direct file I/O: the host
/// checks <see cref="Exists"/>, fetches a requested key (<see cref="DownloadRequested"/>) off-thread and reports
/// completion via <see cref="Downloaded"/>.
/// </summary>
public sealed class WeddingProfiles
{
    /// <summary>GetWeddingProfileImagePath's folder (@0x141029090, ugcimagepath.cpp:452).</summary>
    public const string Folder = "./Custom/Download/WeddingProfile";

    /// <summary>CommonResource m_strNoProfile (table/commonresource.xml DEFAULT_PROFILE_IMAGE_PATH).</summary>
    public string NoProfile { get => noProfile; set { noProfile = value; Version++; } }
    string noProfile = "";

    /// <summary>DAT_143accfc0: the web host downloads come from (Ugc mode 0x11).</summary>
    public string Host { get => host; set { host = value; Version++; } }
    string host = "";

    /// <summary>Version counter incremented when cache state changes.</summary>
    public int Version { get; private set; }

    /// <summary>_waccess on GetDownloadFilePath(10, key): whether the file is already in the download folder.</summary>
    public Func<string, bool> Exists = _ => false;

    /// <summary>A type-10 download to start: key, full download URL, and plain file name.</summary>
    public event Action<string, string, string> DownloadRequested;

    /// <summary>CUgcDownloadWeddingProfile::ProcessResult (@0x141871c60, ugcmanager_2.cpp:838): raised on success for each
    /// character that requested the key so UIWeddingDialog refreshes via SetOwnProfile.</summary>
    public event Action<long, string> Ready;

    readonly Dictionary<string, List<long>> pending = new(StringComparer.Ordinal);

    /// <summary>GetDownloadFilePath(10, key)'s file name (FUN_141027490).</summary>
    public static string FileName(string key) => ProfileImages.FileName(key);

    /// <summary>GetWeddingProfileImagePath (@0x141029090, ugcimagepath.cpp:447): NoProfile for empty key, else folder/fileName.</summary>
    public string WeddingProfilePath(string key) =>
        string.IsNullOrEmpty(key) ? NoProfile : Folder + "/" + FileName(key);

    /// <summary>GetCacheKey (@0x141027200) outside CN: "{host}/{key}".</summary>
    public string DownloadUrl(string key) => Host + "/" + key;

    /// <summary>
    /// FUN_1410291d0 (@0x1410291d0, ugcimagepath.cpp:457-474): empty key gives NoProfile; cached file gives
    /// <see cref="WeddingProfilePath"/>; missing file starts a type-10 download (<see cref="Download"/>) and returns NoProfile.
    /// </summary>
    public string Path(long characterId, string key)
    {
        if (string.IsNullOrEmpty(key)) return NoProfile;
        if (Exists(FileName(key))) return WeddingProfilePath(key);
        Download(characterId, key);
        return NoProfile;
    }

    /// <summary>CUgcManager::DownloadWeddingProfileImage (@0x141884f10, ugcmanager_4.cpp:1796): deduplicates per key.</summary>
    public void Download(long characterId, string key)
    {
        if (string.IsNullOrEmpty(key) || FileName(key).Length == 0) return;
        if (pending.TryGetValue(key, out var ids)) { if (!ids.Contains(characterId)) ids.Add(characterId); return; }
        pending[key] = new List<long> { characterId };
        DownloadRequested?.Invoke(key, DownloadUrl(key), FileName(key));
    }

    /// <summary>CUgcDownloadWeddingProfile::ProcessResult (@0x141871c60, ugcmanager_2.cpp:838).</summary>
    public void Downloaded(string key, bool ok)
    {
        if (key == null || !pending.Remove(key, out var ids)) return;
        if (!ok) return;    // a failed one leaves Version, as ProfileImages.Downloaded does
        Version++;
        foreach (var id in ids) Ready?.Invoke(id, key);
    }

    /// <summary>Extracts the plain file name if <paramref name="path"/> is under Custom/Download/WeddingProfile/.</summary>
    public static string FileOfPath(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        var p = path.Replace('\\', '/');
        const string folder = "custom/download/weddingprofile/";
        int at = p.IndexOf(folder, StringComparison.OrdinalIgnoreCase);
        if (at < 0) return null;
        var file = p[(at + folder.Length)..];
        return file.Length == 0 || file.Contains('/') ? null : file;
    }
}
