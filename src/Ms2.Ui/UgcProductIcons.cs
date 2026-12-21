using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// Bounded UGC product icon download and cache coordinator for <c>UIMeratMarketDialog::FillProductRow</c>
/// (<c>uimeratmarketdialog.cpp:1612-1645</c>) and <c>UIBlueprintMarketDialog</c> (<c>uiblueprintmarketdialog.cpp:486-495</c>).
/// Ports <c>CUgcManager::FUN_1418841f0</c> (kind <c>0xc9</c>), <c>CUgcManager::FUN_141885d20</c> (kind <c>0xd1</c>),
/// <c>CUgcManager::DownloadItemIcon</c> (<c>ugcmanager_4.cpp:1964-2004</c>), and the icon path helpers
/// (<c>FUN_141027880</c>, <c>FUN_141027a20</c>, <c>IsItemIconPath</c>, <c>IsBlueprintIconPath</c>,
/// <c>GetDownloadFilePath</c>, <c>ugcimagepath.cpp:206-372</c>; <c>CUgcItemLook::GetLocalPath</c>, <c>ugcdef.cpp:1508</c>).
/// <list type="bullet">
/// <item>Deduplicates in-flight and queued requests per <c>(kind, iconKey)</c> so redraws trigger zero extra downloads.</item>
/// <item>Caps concurrent downloads (<see cref="MaxInFlight"/>) and pending queue length (<see cref="MaxQueued"/>), draining
/// queued entries as in-flight downloads finish so an 18-card market page loads completely without flooding the server.</item>
/// <item>Remembers failed keys in a bounded set (<see cref="MaxFailed"/>) cleared on logout so broken URLs are not re-fetched
/// on every redraw or tab switch.</item>
/// </list>
/// </summary>
public sealed class UgcProductIcons
{
    /// <summary>CUgcManager::FUN_1418841f0 download kind for UGC item icons.</summary>
    public const int ItemIconKind = 0xc9;

    /// <summary>CUgcManager::FUN_141885d20 download kind for UGC blueprint icons.</summary>
    public const int BlueprintIconKind = 0xd1;

    /// <summary>CUgcManager::FUN_1418859f0 (ugcmanager_4.cpp:1933) download kind for a blueprint's image: the look url itself,
    /// in the blueprint folder (GetDownloadFilePath(9), ugcimagepath.cpp:358).</summary>
    public const int BlueprintImageKind = 9;

    /// <summary>FUN_141027d30(0xc9) movie-facing folder (<c>ugcimagepath.cpp:280</c>).</summary>
    public const string ItemIconFolder = "./Custom/Download/Icon";

    /// <summary>FUN_141027d30(0xd1) movie-facing folder (<c>ugcimagepath.cpp:319</c>).</summary>
    public const string BlueprintIconFolder = "./Custom/Download/Blueprint";

    /// <summary>Maximum concurrent UGC product icon HTTP downloads in flight.</summary>
    public const int MaxInFlight = 4;

    /// <summary>Maximum queued icon downloads waiting for an in-flight slot.</summary>
    public const int MaxQueued = 64;

    /// <summary>Maximum failed icon keys remembered per session to prevent retry storms on redraw.</summary>
    public const int MaxFailed = 256;

    /// <summary>Maximum GPU textures held per icon kind in the service LRU cache.</summary>
    public const int TextureCacheSize = 128;

    /// <summary>DAT_143accfc0: UGC web server base URL (Ugc mode 0x11).</summary>
    public string Host { get; set; } = "";

    /// <summary>CommonResource m_strDefaultMeratmarketImagePath (<c>DEFAULT_MERATMARKET_IMAGE_PATH</c>, <c>commonresource.cpp:104</c>).</summary>
    public string DefaultIconPath { get; set; } = "";

    /// <summary><c>_access</c> check on the local download folder: <c>(kind, safeFileName) -&gt; exists</c>.</summary>
    public Func<int, string, bool> Exists = (_, _) => false;

    /// <summary>Raised when a bounded download should begin: <c>(kind, iconKey, fullUrl, safeFileName)</c>.</summary>
    public event Action<int, string, string, string> DownloadRequested;

    /// <summary>Raised on <see cref="Clear"/> so the service cancels in-flight HTTP requests and drops partial files.</summary>
    public event Action CancelRequested;

    /// <summary>Raised when an icon finishes downloading (or is found on disk when dequeued): <c>(kind, iconKey, moviePath)</c>.</summary>
    public event Action<int, string, string> Ready;

    /// <summary>Session generation incremented on <see cref="Clear"/> to reject late completions from aborted downloads.</summary>
    public int Generation { get; private set; }

    readonly HashSet<(int Kind, string Key)> inFlight = new();
    readonly Queue<(int Kind, string Key, string FileName)> queued = new();
    readonly HashSet<(int Kind, string Key)> queuedSet = new();
    readonly Queue<(int Kind, string Key)> failedOrder = new();
    readonly HashSet<(int Kind, string Key)> failed = new();

    public int InFlightCount => inFlight.Count;
    public int QueuedCount => queued.Count;

    /// <summary>IsItemIconPath (@0x141027bb0, ugcimagepath.cpp:239).</summary>
    public static bool IsItemIconPath(string path) =>
        !string.IsNullOrEmpty(path)
        && path.Contains("itemicon/", StringComparison.Ordinal)
        && path.Contains(".png", StringComparison.Ordinal);

    /// <summary>IsBlueprintIconPath (@0x141027c70, ugcimagepath.cpp:251).</summary>
    public static bool IsBlueprintIconPath(string path) =>
        !string.IsNullOrEmpty(path)
        && path.Contains("blueprint/", StringComparison.Ordinal)
        && path.Contains("_icon.png", StringComparison.Ordinal);

    /// <summary>FUN_141027880 (@0x141027880, ugcimagepath.cpp:206): maps an item look URL to its itemicon PNG key.</summary>
    public static string ItemIconKey(string lookUrl)
    {
        if (string.IsNullOrEmpty(lookUrl)) return "";
        if (IsItemIconPath(lookUrl)) return lookUrl;
        if (!lookUrl.Contains("item/", StringComparison.Ordinal) || !lookUrl.Contains(".m2u", StringComparison.Ordinal))
            return "";
        return lookUrl.Replace("item/", "itemicon/", StringComparison.Ordinal).Replace(".m2u", ".png", StringComparison.Ordinal);
    }

    /// <summary>FUN_141027a20 (@0x141027a20, ugcimagepath.cpp:223): maps a blueprint look URL to its _icon.png key.</summary>
    public static string BlueprintIconKey(string lookUrl)
    {
        if (string.IsNullOrEmpty(lookUrl)) return "";
        if (IsBlueprintIconPath(lookUrl)) return lookUrl;
        if (!lookUrl.Contains("blueprint/", StringComparison.Ordinal) || !lookUrl.Contains(".png", StringComparison.Ordinal))
            return "";
        return lookUrl.Replace(".png", "_icon.png", StringComparison.Ordinal);
    }

    /// <summary>Maps a look URL to its remote key for <paramref name="kind"/> (<c>0xc9</c>, <c>0xd1</c>, or <c>9</c>: the url itself).</summary>
    public static string IconKey(int kind, string lookUrl) => kind switch
    {
        ItemIconKind => ItemIconKey(lookUrl),
        BlueprintIconKind => BlueprintIconKey(lookUrl),
        BlueprintImageKind => lookUrl ?? "",
        _ => "",
    };

    /// <summary>FUN_141027490 on the mapped icon key, validated as a safe plain filename.</summary>
    public static string FileName(int kind, string lookUrl)
    {
        string key = IconKey(kind, lookUrl);
        return key.Length == 0 ? "" : ProfileImages.FileName(key);
    }

    /// <summary>Movie-facing path for a safe file name of <paramref name="kind"/> (<c>GetDownloadFilePath</c>, <c>ugcimagepath.cpp:353-366</c>).</summary>
    public static string MoviePath(int kind, string fileName)
    {
        if (string.IsNullOrEmpty(fileName) || !UgcPaths.SafeFileName(fileName)) return "";
        string folder = kind switch
        {
            ItemIconKind => ItemIconFolder,
            BlueprintIconKind or BlueprintImageKind => BlueprintIconFolder,
            _ => "",
        };
        return folder.Length == 0 ? "" : folder + "/" + fileName;
    }

    /// <summary>CUgcItemLook::GetLocalPath (@0x140892ec0, ugcdef.cpp:1508): local movie-facing icon path of a look.</summary>
    public static string LocalPath(UgcLook look)
    {
        if (look == null || look.Flag30 == 0 || string.IsNullOrEmpty(look.Url)) return "";
        if (look.Url.Contains("item/", StringComparison.Ordinal) || IsItemIconPath(look.Url))
            return MoviePath(ItemIconKind, FileName(ItemIconKind, look.Url));
        if (look.Url.Contains("blueprint/", StringComparison.Ordinal))
            return MoviePath(BlueprintIconKind, FileName(BlueprintIconKind, look.Url));
        return "";
    }

    /// <summary>The download kind and remote icon key of a look's local icon, by <see cref="LocalPath"/>'s cases (an "item/" url:
    /// <c>0xc9</c>, a "blueprint/" url: <c>0xd1</c>); <c>(0, "")</c> when the look has none.</summary>
    public static (int Kind, string Key) IconOf(UgcLook look)
    {
        if (look == null || look.Flag30 == 0 || string.IsNullOrEmpty(look.Url)) return (0, "");
        int kind = look.Url.Contains("item/", StringComparison.Ordinal) || IsItemIconPath(look.Url) ? ItemIconKind
            : look.Url.Contains("blueprint/", StringComparison.Ordinal) ? BlueprintIconKind : 0;
        string key = kind == 0 ? "" : IconKey(kind, look.Url);
        return key.Length == 0 ? (0, "") : (kind, key);
    }

    /// <summary>
    /// Ours, for <c>Item.UgcIconOnDisk</c>: true when the look's local icon file (<see cref="LocalPath"/>) is on disk; else the
    /// download is queued as CUgcManager::DownloadItemIcon does (<see cref="Request"/>: only for m_n30 1, deduplicated and
    /// bounded) and false, so the slot keeps the item data's icon until <see cref="Ready"/>.
    /// </summary>
    public bool OnDisk(UgcLook look)
    {
        var (kind, key) = IconOf(look);
        if (kind == 0) return false;
        string name = ProfileImages.FileName(key);
        if (name.Length > 0 && Exists(kind, name)) return true;
        Request(look, kind, out _, out _);
        return false;
    }

    /// <summary>
    /// CItem::ReadFromStream (item.cpp:2672-2686): an item read with a design whose local path is set asks its icon
    /// (CUgcManager::FUN_1418841f0 -&gt; DownloadItemIcon kind 0xc9, a blueprint item FUN_141885880 -&gt; kind 0xd1); a template
    /// look (uid 1 or state 1, CUgcItemLook::FUN_1408934f0) keeps the data icon and asks nothing.
    /// </summary>
    public void AskRead(EquipItem it)
    {
        if (it is { HasUgc: true, Ugc: { Flag30: not 0 } look } && look.Uid != 1 && look.State != 1) OnDisk(look);
    }

    /// <summary>The own worn gear and outfit lists, each item read through CItem::ReadFromStream with the own field entry
    /// (FieldAddUser's equip block, scenestategame.cpp:11263): <see cref="AskRead"/> for each, so a worn design's icon is
    /// asked at load and not when its slot is first drawn.</summary>
    public void AskWorn(MyCharacter me)
    {
        if (me == null) return;
        AskEach(me.Equips);
        AskEach(me.Outfit2);
    }

    void AskEach(IReadOnlyList<EquipItem> items)
    {
        if (items == null) return;
        for (int i = 0; i < items.Count; i++) AskRead(items[i]);
    }

    /// <summary>Extracts the safe file name and kind (<c>0xc9</c> or <c>0xd1</c>) from a movie path under
    /// <c>Custom/Download/Icon/</c> or <c>Custom/Download/Blueprint/</c>, else null.</summary>
    public static string FileOfPath(string path, out int kind)
    {
        kind = 0;
        if (string.IsNullOrEmpty(path)) return null;
        string p = path.Replace('\\', '/');
        const string iconFolder = "custom/download/icon/";
        int at = p.IndexOf(iconFolder, StringComparison.OrdinalIgnoreCase);
        if (at >= 0)
        {
            string name = p[(at + iconFolder.Length)..];
            if (UgcPaths.SafeFileName(name)) { kind = ItemIconKind; return name; }
            return null;
        }
        const string bpFolder = "custom/download/blueprint/";
        at = p.IndexOf(bpFolder, StringComparison.OrdinalIgnoreCase);
        if (at >= 0)
        {
            string name = p[(at + bpFolder.Length)..];
            if (UgcPaths.SafeFileName(name)) { kind = BlueprintIconKind; return name; }
            return null;
        }
        return null;
    }

    /// <summary>GetCacheKey (@0x141027200) outside CN: <c>{Host}/{iconKey}</c>.</summary>
    public string DownloadUrl(string iconKey)
    {
        if (string.IsNullOrEmpty(Host) || string.IsNullOrEmpty(iconKey)) return "";
        return Host.TrimEnd('/') + "/" + iconKey.TrimStart('/');
    }

    /// <summary>
    /// CUgcManager::DownloadItemIcon (@0x141885e20, ugcmanager_4.cpp:1973-2004): checks if <paramref name="look"/>'s
    /// icon is already cached on disk (returns <c>false</c> with <paramref name="iconPath"/> set to its movie path),
    /// otherwise queues a bounded download (returns <c>true</c> with <paramref name="iconPath"/> set to
    /// <see cref="DefaultIconPath"/> and <paramref name="iconKey"/> populated for matching <see cref="Ready"/>).
    /// Returns <c>false</c> with empty <paramref name="iconPath"/> when <paramref name="look"/> has no valid downloadable URL,
    /// <see cref="Host"/> is unset, the key already failed this session, or the bounded queue is full.
    /// </summary>
    public bool Request(UgcLook look, int kind, out string iconPath, out string iconKey)
    {
        iconPath = "";
        iconKey = "";
        if (look == null || look.Flag30 != 1) return false;
        return Request(kind, look.Url, out iconPath, out iconKey);
    }

    /// <summary>
    /// <see cref="Request(UgcLook, int, out string, out string)"/> on a bare url, without the look's icon flag: the kind 9
    /// blueprint image download (CUgcManager::FUN_1418859f0, ugcmanager_4.cpp:1933) only needs the url.
    /// </summary>
    public bool Request(int kind, string url, out string iconPath, out string iconKey)
    {
        iconPath = "";
        iconKey = "";
        if (string.IsNullOrEmpty(url)) return false;
        iconKey = IconKey(kind, url);
        if (iconKey.Length == 0) return false;
        string fileName = ProfileImages.FileName(iconKey);
        if (fileName.Length == 0) { iconKey = ""; return false; }

        string moviePath = MoviePath(kind, fileName);
        if (Exists(kind, fileName))
        {
            iconPath = moviePath;
            return false;
        }

        var key = (kind, iconKey);
        if (failed.Contains(key)) return false;
        if (inFlight.Contains(key) || queuedSet.Contains(key))
        {
            iconPath = DefaultIconPath;
            return true;
        }
        if (string.IsNullOrEmpty(Host)) return false;

        if (inFlight.Count < MaxInFlight)
        {
            inFlight.Add(key);
            DownloadRequested?.Invoke(kind, iconKey, DownloadUrl(iconKey), fileName);
            iconPath = DefaultIconPath;
            return true;
        }
        if (queued.Count < MaxQueued)
        {
            queued.Enqueue((kind, iconKey, fileName));
            queuedSet.Add(key);
            iconPath = DefaultIconPath;
            return true;
        }
        return false;
    }

    /// <summary>Reports completion of a requested icon download; notifies <see cref="Ready"/> on success and drains the bounded queue.</summary>
    public void Downloaded(int kind, string iconKey, bool ok) => Downloaded(kind, iconKey, ok, Generation);

    /// <summary>Reports completion of a requested icon download tagged with the <see cref="Generation"/> captured when it started;
    /// late results from a previous session (before <see cref="Clear"/>) are dropped without firing <see cref="Ready"/> or draining the queue.</summary>
    public void Downloaded(int kind, string iconKey, bool ok, int generation)
    {
        if (generation != Generation || string.IsNullOrEmpty(iconKey)) return;
        var key = (kind, iconKey);
        if (!inFlight.Remove(key)) return;
        if (ok)
        {
            string fileName = ProfileImages.FileName(iconKey);
            string moviePath = MoviePath(kind, fileName);
            if (moviePath.Length > 0) Ready?.Invoke(kind, iconKey, moviePath);
        }
        else
        {
            RememberFailed(key);
        }
        DrainQueue();
    }

    void RememberFailed((int Kind, string Key) key)
    {
        if (!failed.Add(key)) return;
        failedOrder.Enqueue(key);
        while (failedOrder.Count > MaxFailed)
        {
            var oldest = failedOrder.Dequeue();
            failed.Remove(oldest);
        }
    }

    void DrainQueue()
    {
        while (inFlight.Count < MaxInFlight && queued.Count > 0)
        {
            var (qKind, qKey, qFile) = queued.Dequeue();
            var k = (qKind, qKey);
            queuedSet.Remove(k);
            if (Exists(qKind, qFile))
            {
                string moviePath = MoviePath(qKind, qFile);
                if (moviePath.Length > 0) Ready?.Invoke(qKind, qKey, moviePath);
                continue;
            }
            if (failed.Contains(k) || inFlight.Contains(k) || string.IsNullOrEmpty(Host)) continue;
            inFlight.Add(k);
            DownloadRequested?.Invoke(qKind, qKey, DownloadUrl(qKey), qFile);
        }
    }

    /// <summary>Drops all in-flight, queued, and failed state on logout / server switch, advances <see cref="Generation"/>,
    /// and notifies <see cref="CancelRequested"/> so active HTTP requests are aborted.</summary>
    public void Clear()
    {
        Generation++;
        inFlight.Clear();
        queued.Clear();
        queuedSet.Clear();
        failedOrder.Clear();
        failed.Clear();
        CancelRequested?.Invoke();
    }
}
