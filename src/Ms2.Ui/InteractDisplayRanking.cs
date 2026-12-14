using Ms2.Formats.World;
using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// The ranking boards' fill (CInteractDisplayImage, interactobject.cpp:1105-1380): when a display image object is made
/// (vfunc_1 @0x141400670) with content 0x32 on and feature 0x3f (InGameRank) enabled, GetURLFromGameRanking (@0x141401c20) reads
/// the row's rank from its indirect url, takes the board's row of that rank from CGameRankingCli (asking the web server for the
/// board when it is not cached, then up to five more looks one second apart), and QueueRankEntry hands it to ApplyRankEntry
/// (@0x141401380) on the main thread: the name, rank and score the guild flag tooltip shows, and the picture the board draws on its
/// decal mesh (the guild's mark for type 1 and 3, the character's profile picture for 2, 4 and 5; FUN_1414017b0).
/// The client's worker thread waits on Sleep(1000); here a board that arrives within the same five seconds is taken when the
/// ranking client delivers it (<see cref="GameRankingClient.BoardCached"/>), one that arrives later is dropped as the thread would.
/// STILL-OPEN: the KR route without feature 0x3f (GetURLFromIndirectURL @0x141401920, a WinHttp GET of the expanded indirect url)
/// is not ported; <see cref="InteractDisplayImage.ApplyXml"/> reads its answer.
/// </summary>
public sealed class InteractDisplayRanking
{
    /// <summary>GetURLFromGameRanking's five Sleep(1000) looks after the request.</summary>
    public const long WaitMs = 5000;

    /// <summary>The entity property naming the mesh the picture is drawn on (CUgcManager::FUN_141888770 reads "Index00MeshName"
    /// and finds the scene graph's object of that name, ugcmanager_4.cpp:2409-2436).</summary>
    public const string DecalMeshProperty = "Index00MeshName";

    /// <summary>An interact object entity with a decal mesh name: a display image's ranking board or a guild poster (both get
    /// their picture through CUgcManager::FUN_141888770). The field draws that mesh apart from the other copies of its model, so
    /// each one can show its own picture.</summary>
    public static bool IsBoard(FieldEntity e) =>
        e != null && LiveInteractObjects.IsInteractEntity(e) && !string.IsNullOrEmpty(e.Get(DecalMeshProperty));

    readonly GameRankingClient cli;
    readonly Func<long> nowMs;
    readonly List<(LiveInteractObject Obj, GameRankingKey Key, int Rank, long Until)> waiting = new();
    // the boards given a row: whose picture (a guild's mark or a character's profile picture) and its key, for the download's end
    readonly List<(LiveInteractObject Obj, bool Mark, long Owner, string Key)> shown = new();
    bool watching;

    /// <summary>FUN_141029590(guild id, key, name, ""): the guild mark's path (<see cref="GuildMarks.Path"/>).</summary>
    public Func<long, string, string> GuildMarkPath = (_, _) => "";
    /// <summary>FUN_141028be0(character id, key, 1, name): the profile picture's path (<see cref="ProfileImages.Path"/>).</summary>
    public Func<long, string, string> ProfileImagePath = (_, _) => "";
    /// <summary>FUN_1414017b0(path): the board draws the picture at the path on its decal mesh (when the file is there).</summary>
    public event Action<LiveInteractObject, string> PictureChanged;

    public InteractDisplayRanking(GameRankingClient cli, Func<long> nowMs)
    {
        this.cli = cli;
        this.nowMs = nowMs;
    }

    /// <summary>The boards waiting for the web server's answer.</summary>
    public int Waiting => waiting.Count;

    /// <summary>GetURLFromGameRanking's switch: the display image type's ranking board (CGameRankingCli::BuildKey's board):
    /// 1 the guild trophy board 1, 2 the character trophy board 2, 3 the guild score board 5, 4 the build point board 6, 5 the
    /// character score board 4; any other 0.</summary>
    public static int BoardOf(int displayType) => displayType switch
    {
        1 => 1,
        2 => 2,
        3 => 5,
        4 => 6,
        5 => 4,
        _ => 0,
    };

    /// <summary>GetURLFromGameRanking: the one character after "rank=" in the indirect url, less '0' (a url without "rank="
    /// reads the character at 4, as Find's -1 plus the tag's length does).</summary>
    public static int RankOf(string indirectUrl)
    {
        string url = indirectUrl ?? "";
        int at = url.IndexOf("rank=", StringComparison.Ordinal) + "rank=".Length;
        return at < url.Length ? url[at] - '0' : -'0';
    }

    /// <summary>
    /// ApplyRankEntry (@0x141401380, interactobject.cpp:1252-1287): the row's guild name, character name and rank, and its
    /// point (CGameRankingData +0x08's low int) as every score; then the picture's path by the display type: the guild's mark
    /// (type 1, 3) or the character's profile picture without a download fallback (2, 4, 5). The path, or "" for none.
    /// </summary>
    public static string ApplyRankEntry(InteractDisplayImage d, int displayType, GameRankingRow row,
                                        Func<long, string, string> guildMarkPath, Func<long, string, string> profilePath)
    {
        if (d == null || row == null) return "";
        int score = unchecked((int)row.Point);
        d.GuildName = row.GuildName ?? "";
        d.GuildRank = row.Rank;
        d.GuildTrophy = score;
        d.GuildScore = score;
        d.CharName = row.Name ?? "";
        d.CharTrophy = score;
        d.CharRank = row.Rank;
        d.CharBuildPoint = score;
        d.CharScore = score;
        return displayType switch
        {
            1 or 3 => guildMarkPath(row.GuildId, row.Image ?? "") ?? "",
            2 or 4 or 5 => profilePath(row.CharacterId, row.Image ?? "") ?? "",
            _ => "",
        };
    }

    /// <summary>vfunc_1's start: every display image object of the field (the others are skipped).</summary>
    public void StartAll(IReadOnlyList<LiveInteractObject> objects)
    {
        for (int i = 0; i < objects.Count; i++) Start(objects[i]);
    }

    /// <summary>vfunc_1 (@0x141400670) for one object: content 0x32 on and feature 0x3f, then GetURLFromGameRanking.</summary>
    public void Start(LiveInteractObject o)
    {
        if (o == null || o.Kind != InteractObjectMessage.KindDisplayImage || o.Row is not { } row) return;
        if (cli == null || cli.ContentShutdown() || !cli.FeatureEnabled(GameRankingClient.Feature)) return;
        int board = BoardOf(row.DisplayUrlType);
        int rank = RankOf(row.DisplayIndirectUrl);
        var key = cli.BuildKey(board, 0, 0, 0);
        if (cli.GetData(key, rank, true) is { } cached) { Apply(o, cached); return; }
        cli.Request(cli.NewParam(key));     // refused while the same board is asked for already; the looks still run
        if (!watching) { cli.BoardCached += OnBoardCached; watching = true; }
        waiting.Add((o, key, rank, nowMs() + WaitMs));
    }

    /// <summary>The five looks' end: a board not in by then gives up (the thread returns without QueueRankEntry).</summary>
    public void Tick()
    {
        if (waiting.Count == 0) return;
        long now = nowMs();
        for (int i = waiting.Count - 1; i >= 0; i--)
            if (now >= waiting[i].Until) waiting.RemoveAt(i);
    }

    void OnBoardCached(GameRankingKey key)
    {
        long now = nowMs();
        for (int i = 0; i < waiting.Count; i++)
        {
            var w = waiting[i];
            if (!w.Key.Equals(key)) continue;
            if (now >= w.Until) continue;
            if (cli.GetData(key, w.Rank, false) is not { } row) continue;
            waiting.RemoveAt(i--);
            Apply(w.Obj, row);
        }
    }

    void Apply(LiveInteractObject o, GameRankingRow row)
    {
        var d = o.Display;
        int type = o.Row.DisplayUrlType;
        string path = ApplyRankEntry(d, type, row, GuildMarkPath, ProfileImagePath);
        if (path.Length == 0) return;
        bool mark = type is 1 or 3;
        shown.Add((o, mark, mark ? row.GuildId : row.CharacterId, row.Image ?? ""));
        d.Picture = path;
        PictureChanged?.Invoke(o, path);
    }

    /// <summary>
    /// A picture's download ended (CUgcDownloadGuildMark / CUgcDownloadProfile ProcessResult): each board showing that guild's
    /// mark or that character's picture gets its path again, now the file's, and draws it (the download's end calls
    /// FUN_1414017b0 with the downloaded file). <paramref name="mark"/>: a guild mark (<see cref="GuildMarks.Ready"/>), else a
    /// profile picture (<see cref="ProfileImages.Ready"/>).
    /// </summary>
    public void PictureArrived(bool mark, long owner, string key)
    {
        for (int i = 0; i < shown.Count; i++)
        {
            var s = shown[i];
            if (s.Mark != mark || s.Owner != owner || !string.Equals(s.Key, key, StringComparison.Ordinal)) continue;
            string path = (mark ? GuildMarkPath(owner, key) : ProfileImagePath(owner, key)) ?? "";
            if (path.Length == 0) continue;
            s.Obj.Display.Picture = path;
            PictureChanged?.Invoke(s.Obj, path);
        }
    }

    /// <summary>The field leaves: its objects' threads end with them.</summary>
    public void Clear()
    {
        waiting.Clear();
        shown.Clear();
        if (watching) { cli.BoardCached -= OnBoardCached; watching = false; }
    }
}
