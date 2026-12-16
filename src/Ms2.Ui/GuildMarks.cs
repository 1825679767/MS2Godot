namespace Ms2.Ui;

/// <summary>
/// The client's guild mark paths and downloads (FUN_141029590 and GetGuildMarkPath, ugcimagepath.cpp:476-509; CUgcManager::DownloadGuildMark
/// @0x141885090, ugcmanager_4.cpp:1820; CUgcDownloadGuildMark, ugcmanager_2.cpp:859-922), without the files: the host checks whether a
/// file is in the download folder (<see cref="Exists"/>), fetches a requested key (<see cref="DownloadRequested"/>) and reports it back
/// (<see cref="Downloaded"/>).
/// <list type="bullet">
/// <item>A key is the mark the guild packets carry: the web server's path of the picture, five parts split on "/" (the file name is
/// FUN_141027490's, as for a profile picture).</item>
/// <item>The movies are given "./Custom/Download/Guild/&lt;file name&gt;" (<see cref="MarkPath"/>) once it is in, else the caller's
/// default or the no-guild image.</item>
/// <item>A finished download raises <see cref="Ready"/> for every guild that asked for the key (CUgcDownloadGuildMark::ProcessResult
/// @0x1418720c0): the guild window, the guild battle HUD and the guild battle result set the mark again.</item>
/// <item>The ranking boards that show the guild's mark draw it too (CInteractDisplayImage::FUN_1414017b0;
/// <see cref="InteractDisplayRanking.PictureArrived"/>).</item>
/// </list>
/// </summary>
public sealed class GuildMarks
{
    /// <summary>GetGuildMarkPath's folder (@0x141029440).</summary>
    public const string Folder = "./Custom/Download/Guild";

    /// <summary>CommonResource m_strNoGuild (table/commonresource.xml DEFAULT_GUILD_MARK_IMAGE_PATH).</summary>
    public string NoGuild { get => noGuild; set { noGuild = value; Version++; } }
    string noGuild = "";
    /// <summary>DAT_143accfc0: the host the downloads come from (Ugc mode 0x11); "" before the login server sent it.</summary>
    public string Host { get => host; set { host = value; Version++; } }
    string host = "";
    /// <summary>Counts every change <see cref="Path"/>'s answer can follow (a download finished, the default image or the host set):
    /// a caller that polls per frame skips disk checks while this stays unchanged.</summary>
    public int Version { get; private set; }
    /// <summary>_waccess on GetDownloadFilePath(6, key): whether the file of this name is in the download folder.</summary>
    public Func<string, bool> Exists = _ => false;
    /// <summary>A download to start: the key, its url and the file name to keep it under.</summary>
    public event Action<string, string, string> DownloadRequested;
    /// <summary>A guild's mark is in: the guild id and the key it asked for.</summary>
    public event Action<long, string> Ready;

    readonly Dictionary<string, List<long>> pending = new(StringComparer.Ordinal);

    /// <summary>GetDownloadFilePath(6, key)'s file name: FUN_141027490, "" for a key that is not five parts.</summary>
    public static string FileName(string key) => ProfileImages.FileName(key);

    /// <summary>GetGuildMarkPath(key, 0) (@0x141029440): the download folder's file.</summary>
    public static string MarkPath(string key) => Folder + "/" + FileName(key);

    /// <summary>GetCacheKey (@0x141027200) outside CN: "{host}/{key}".</summary>
    public string DownloadUrl(string key) => Host + "/" + key;

    /// <summary>
    /// FUN_141029590 (@0x141029590): the picture to show for a guild's mark. No key: the default, else the no-guild image. A file in
    /// the download folder: its path. Else the download starts (DownloadGuildMark) and the default or the no-guild image shows.
    /// </summary>
    public string Path(long guildId, string key, string defaultPath)
    {
        string fallback = string.IsNullOrEmpty(defaultPath) ? NoGuild : defaultPath;
        if (string.IsNullOrEmpty(key)) return fallback;
        if (Exists(FileName(key))) return MarkPath(key);
        Download(guildId, key);
        return fallback;
    }

    /// <summary>
    /// CUgcManager::DownloadGuildMark (@0x141885090): a type 6 download of the key for the guild. A key already being fetched only gets
    /// the guild added (CUgcDownloadGuildMark::AddProxy @0x141871ee0), so it is fetched once. A key without a file name downloads nothing
    /// (MakePath leaves no file to write).
    /// </summary>
    public void Download(long guildId, string key)
    {
        if (string.IsNullOrEmpty(key) || FileName(key).Length == 0) return;
        if (pending.TryGetValue(key, out var ids)) { if (!ids.Contains(guildId)) ids.Add(guildId); return; }
        pending[key] = new List<long> { guildId };
        DownloadRequested?.Invoke(key, DownloadUrl(key), FileName(key));
    }

    /// <summary>CUgcDownloadGuildMark::ProcessResult (@0x1418720c0): on success (m_nResult 0) every guild that asked for the key gets
    /// <see cref="Ready"/>. A failed download raises nothing; the key can be asked for again.</summary>
    public void Downloaded(string key, bool ok)
    {
        if (key == null || !pending.Remove(key, out var ids)) return;
        if (!ok) return;    // a failed one leaves Version, as ProfileImages.Downloaded does
        Version++;
        foreach (var id in ids) Ready?.Invoke(id, key);
    }

    /// <summary>The key's file name if <paramref name="path"/> is one of <see cref="MarkPath"/>'s, else null (a poster's
    /// "Guild/Poster/" path is not a mark).</summary>
    public static string FileOfPath(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        var p = path.Replace('\\', '/');
        const string folder = "custom/download/guild/";
        int at = p.IndexOf(folder, StringComparison.OrdinalIgnoreCase);
        if (at < 0) return null;
        var file = p[(at + folder.Length)..];
        return file.Length == 0 || file.Contains('/') ? null : file;
    }
}
