using System.Xml.Linq;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIArcadeMainDialog (client/ms2/uiarcademaindialog.cpp, UI id 0x4efd, type name "ArcadeMainDialog", movie uiarcademaindialog): the
/// arcade minigame lobby. Nine game buttons (m_game1..m_game9) list the games of Table/arcadeGame.xml (<see cref="ArcadeGame.MainList"/>:
/// by sortingOrder then id, event arcades only while the event is open, at most nine), the unused buttons read
/// "s_arcade_game_preparing" and are disabled. The picked game shows its ranking board (m_rankingInfo: name, description, the ten
/// best rows, the own best score, the banner) and the enter button (m_enter) sends PlayArcade mode 10 (FUN_140ef7b00) after the dead,
/// busy and same-field checks. The movie calls only the UIDialog callbacks (the buttons are ASButtons the controller listens to).
/// The dialog object outlives its movie: the region and own scores of PlayArcade mode 9 are kept while it is closed
/// (<see cref="OnPlayArcade"/>) and cleared at scene leave (<see cref="ClearScores"/>, UISceneGame::vfunc_49).
/// Ranking rows come from <see cref="CreateInGameRankingSource"/> (CGameRankingCli over POST /irrq.aspx, ids 1-5) or
/// <see cref="ParseRankingXml"/> (fallback KR XML).
/// </summary>
public sealed class ArcadeMainDialogController : UiController
{
    public const int UiId = 0x4efd;
    public override string Movie => "uiarcademaindialog";
    protected override string EntityMethod => "alignment";
    /// <summary>GetTypeName (@0x140ef5af0).</summary>
    public override string TypeName => "ArcadeMainDialog";
    /// <summary>The ctor (@0x140ef5640): SetTweenEnabled(1).</summary>
    protected override bool TweenEnabled => true;

    /// <summary>m_bannerPath.</summary>
    public const string BannerPath = "./Data/Resource/Image/Map/Arcade/";
    public const int GameCount = 9, RankRows = 10;
    /// <summary>The games with a ranking board (FUN_140ef6dd0: id 1-5).</summary>
    public const int FirstArcade = 1, LastRankedArcade = 5;
    /// <summary>The ranking is refreshed at most this often (RequestRanking @0x140ef7ea0: 600000 ms).</summary>
    public const long RankingRefreshMsec = 600000;
    /// <summary>SendPacketThrottled(&amp;packet, 10, 1000) of the enter request.</summary>
    public const int ThrottleKey = 10, ThrottleMsec = 1000;
    public const string PreparingKey = "s_arcade_game_preparing", NotMovableKey = "s_beauty_goto_map_return_warn";
    /// <summary>The notices of the enter checks (FUN_141275260(id, 1, 1)): dead, busy, already in the arcade's field.</summary>
    public const int NoticeDead = 0x279, NoticeBusy = 0x27a, NoticeSameField = 0x27b;

    /// <summary>A ranking row (m_rows: score, name) of a board.</summary>
    public readonly record struct RankRow(int Rank, string Name, int Score);

    readonly object[] buttons = new object[GameCount];   // m_buttons
    object rankView, emptyView, enter;                  // m_rankView, m_emptyView, m_enter
    readonly List<ArcadeGame> games = new();            // m_games
    int selected = -1;                                  // m_nSelected
    int region;                                         // m_nRegion
    readonly Dictionary<int, int> scores = new();       // m_scores
    readonly Dictionary<int, (int Score, string Name)[]> ranks = new();   // m_ranks
    long requestTick;                                   // m_nRequestTick
    IReadOnlyList<(int ArcadeId, IReadOnlyList<RankRow> Rows)> results;   // m_results: boards the worker handed over, not yet applied

    /// <summary>The region and own scores PlayArcade mode 9 stored.</summary>
    public int Region => region;
    public int ScoreOf(int arcadeId) => scores.TryGetValue(arcadeId, out var v) ? v : 0;
    public int Selected => selected;
    public IReadOnlyList<ArcadeGame> Games => games;
    /// <summary>The ranking requests started (RequestRanking past its guards).</summary>
    public int RankingRequests { get; private set; }

    /// <summary>The rows of the shown board: (score, name) of rank 1..10.</summary>
    public (int Score, string Name)[] BoardOf(int arcadeId) => Board(arcadeId);

    /// <summary>CGameEventValueArcadeOpen::Get(id): an event arcade is listed only while its event is open.</summary>
    public Func<int, bool> ArcadeOpen = _ => false;
    /// <summary>CSeasonDataTable::GetCurrentID(4): the arcade season region.</summary>
    public Func<int> SeasonRegion = () => 0;
    /// <summary>The local player: MyPC exists, IsDead(), vfunc_65() (busy), and the current field id (DAT_143ab2870). Null without a player.</summary>
    public Func<(bool Dead, bool Busy, int FieldId)?> Player = () => null;
    /// <summary>FUN_1418fe060: the map can be changed.</summary>
    public Func<bool> Movable = () => true;
    /// <summary>FUN_141275260(id, 1, 1): a system notice by id.</summary>
    public Action<int> Notice = _ => { };
    /// <summary>FUN_140d73c60: shows a box.</summary>
    public Action<MessageBoxData> ShowBox = _ => { };
    /// <summary>SendPacketThrottled's send.</summary>
    public Action<IOutPacket> Send = _ => { };
    public Func<long> NowMsec = () => Environment.TickCount64;
    public PacketThrottle Throttle = new();
    /// <summary>The ranking worker (OnRequestRankingFromInGameRanking / OnRequestRanking): starts the request and calls the delivery
    /// with the boards (arcade id, rows) when it is done. Null = no ranking service.</summary>
    public Action<Action<IReadOnlyList<(int ArcadeId, IReadOnlyList<RankRow> Rows)>>> RankingSource;
    /// <summary>Detaches any active ranking callback subscription. The owner calls it when it drops the dialog object for good (the
    /// client's dtor waits for the worker); an unload keeps it, as the worker outlives the movie.</summary>
    public Action DetachRankingSource;
    /// <summary>The ranking address (m_strUrl, "api:/rank/arcade" expanded) is not empty.</summary>
    public Func<bool> HasRankingUrl = () => true;
    /// <summary>FUN_141924680: opens this dialog.</summary>
    public Action OpenRequested = () => { };

    /// <summary>UIArcadeMainDialog::ClearScores (@0x140ef6920): region 0, no scores. UISceneGame::vfunc_49 calls it at scene leave.</summary>
    public void ClearScores()
    {
        region = 0;
        scores.Clear();
    }

    /// <summary>ClearRanks (@0x140ef7e70).</summary>
    public void ClearRanks() => ranks.Clear();

    /// <summary>FUN_140ef7d30 (@0x140ef7d30, forwarded by OnPlayArcade): mode 9 keeps the region (when not 0) and the own score of each
    /// arcade (ids above 6 are skipped).</summary>
    public void OnPlayArcade(PlayArcadeMessage m)
    {
        if (m.Mode != PlayArcadeMessage.Ranking) return;
        if (m.Region != 0) region = m.Region;
        foreach (var s in m.Scores)
            if (s.ArcadeId <= 6) scores[s.ArcadeId] = s.Score;
    }

    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Host.Child("m_closeButton") is { } x) Click(x, Close);   // BindCloseButton
        rankView = Host.Child("m_rankingInfo");
        emptyView = Host.Child("m_rankingEmpty");
        for (int i = 0; i < GameCount; i++)
        {
            int index = i;
            buttons[i] = Host.Child("m_game" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (buttons[i] != null) Click(buttons[i], () => OnGameButton(index));
        }
        enter = rankView == null ? null : Host.Child("m_enter", rankView);
        if (enter != null) Click(enter, OnEnterButton);
        var t = Model.Tables;
        games.Clear();
        int n = 0;
        foreach (var g in ArcadeGame.MainList(t))
        {
            if (games.Count >= GameCount) break;
            if (g.IsEvent && !ArcadeOpen(g.Id)) continue;
            games.Add(g);
            if (buttons[n] is { } b)
            {
                Host.Set(b, "label", t.StringTableText(0x20, g.Id));
                Host.Invoke(b, "setImage", BannerPath, g.Banner);
                if (Host.Child("m_eventBand", b) is { } band) Host.SetVisible(band, g.IsEvent);
                if (g.TargetField == 0) Host.Set(b, "enabled", false);
            }
            n++;
        }
        for (int i = n; i < GameCount; i++)
        {
            if (buttons[i] is not { } b) continue;
            Host.Set(b, "label", t.Common(PreparingKey) ?? "");
            Host.Set(b, "enabled", false);
            if (Host.Child("m_eventBand", b) is { } band) Host.SetVisible(band, false);
        }
        if (SeasonRegion() != region)
            SendRaw(new PlayArcadeRegionRequest());
        RequestRanking();
        // vfunc_72 (@0x140ef65f0) on the first frame of the new movie: boards a worker handed over while the movie was away are
        // applied now and the kept selection's board drawn (FUN_140ef67f0, then FUN_140ef6dd0)
        if (results != null) { var r = results; results = null; ApplyRanking(r); }
    }

    void Click(object button, Action action) =>
        Host.Invoke(button, "addEventListener", "buttonClick", (Func<object[], object>)(_ => { action(); return null; }), false, 0, false);

    /// <summary>vfunc_26 (@0x140ef6750): UIDialog's, then the buttons, rank view, empty view and enter dropped. The worker, the
    /// region, the scores, the boards, the selection and the request tick stay with the dialog object.</summary>
    protected internal override void OnUnload()
    {
        for (int i = 0; i < GameCount; i++) buttons[i] = null;
        rankView = emptyView = enter = null;
    }

    /// <summary>FUN_140ef6960 (@0x140ef6960): the clicked game button is selected (the previous one cleared) and its board shown.</summary>
    public void OnGameButton(int index)
    {
        if (index < 0 || index >= GameCount || buttons[index] == null) return;
        if (selected >= 0 && selected < GameCount && buttons[selected] != null) Host.Set(buttons[selected], "selected", false);
        Host.Set(buttons[index], "selected", true);
        selected = index;
        MergeRecords();
    }

    /// <summary>FUN_140ef6a60 (@0x140ef6a60): enter. Nothing without a picked game or a local player; when the map cannot be changed a
    /// box (type 1) asks first (its yes, nResult 0, enters), else it enters at once.</summary>
    public void OnEnterButton()
    {
        if (selected < 0 || selected >= games.Count) return;
        var g = games[selected];
        if (Player() == null) return;
        if (!Movable())
        {
            var box = MessageBoxQueue.Create(1, Model.Tables.Common(NotMovableKey) ?? "", null, "");
            if (box == null) return;
            box.Append(g.Id);
            box.Callback = (result, b) =>   // FUN_140ef7ab0
            {
                if (result != 0) return true;
                Enter(b.ArgInt(0, 0));
                return true;
            };
            ShowBox(box);
        }
        else Enter(g.Id);
    }

    /// <summary>FUN_140ef7b00 (@0x140ef7b00): the arcade must be in the table; a dead player (0x279), a busy one (0x27a) or one already
    /// in the arcade's field (0x27b) gets a notice; else PlayArcade mode 10 with the id goes out, throttled (10, 1000).</summary>
    public bool Enter(int arcadeId)
    {
        var g = ArcadeGame.MainList(Model.Tables).Cast<ArcadeGame?>().FirstOrDefault(x => x!.Value.Id == arcadeId);
        if (g == null) return false;
        if (Player() is not { } p) return false;
        if (p.Dead) { Notice(NoticeDead); return false; }
        if (p.Busy) { Notice(NoticeBusy); return false; }
        if (p.FieldId == g.Value.TargetField) { Notice(NoticeSameField); return false; }
        var packet = new PlayArcadeEnterRequest(arcadeId);
        Throttle.Send(packet, ThrottleKey, ThrottleMsec, NowMsec(), SendRaw);
        return true;
    }

    void SendRaw(IOutPacket p)
    {
        Send(p);
    }

    /// <summary>RequestRanking (@0x140ef7ea0): at most once per 600000 ms and only with the address; the worker starts (the in-game
    /// ranking service, or the web ranking), the delivery is <see cref="Deliver"/>.</summary>
    public void RequestRanking()
    {
        long now = NowMsec();
        if ((uint)now < (uint)(requestTick + RankingRefreshMsec)) return;
        if (!HasRankingUrl()) return;
        requestTick = now;
        if (RankingSource == null) return;
        RankingRequests++;
        RankingSource(Deliver);
    }

    /// <summary>AddRankingResult (@0x140ef8040) and the poll vfunc_72 (@0x140ef65f0): the worker's boards. The poll runs per frame of the
    /// open movie, so an open dialog applies them at once; a closed one keeps them (m_results) for its next load.</summary>
    public void Deliver(IReadOnlyList<(int ArcadeId, IReadOnlyList<RankRow> Rows)> boards)
    {
        if (boards == null || boards.Count == 0) return;
        if (Host?.Entity == null || IsClosed) { results = boards; return; }
        ApplyRanking(boards);
    }

    /// <summary>FUN_140ef8380 (@0x140ef8380) and the poll vfunc_72 after it: a board set replaces every board (empty set: nothing), each
    /// row goes to its rank's place, then the shown board is rebuilt.</summary>
    public void ApplyRanking(IReadOnlyList<(int ArcadeId, IReadOnlyList<RankRow> Rows)> boards)
    {
        if (boards == null || boards.Count == 0) return;
        ClearRanks();
        foreach (var (id, rows) in boards)
        {
            if (rows == null) continue;
            foreach (var r in rows)
                if (r.Rank >= 1 && r.Rank <= RankRows) Board(id)[r.Rank - 1] = (r.Score, r.Name ?? "");
        }
        MergeRecords();
    }

    (int Score, string Name)[] Board(int id)
    {
        if (!ranks.TryGetValue(id, out var rows)) ranks[id] = rows = new (int, string)[RankRows].Select(_ => (0, "")).ToArray();
        return rows;
    }

    /// <summary>FUN_140ef6dd0 (@0x140ef6dd0): for the shown game (id 1-5) whose best record (the npc holders of
    /// arcadeGameRecord.xml) beats the board's tenth score, the records and the board's rows with a score are merged, sorted
    /// descending (score, then name) and the best ten are stored back; then the board is drawn.</summary>
    void MergeRecords()
    {
        if (selected < 0 || selected >= games.Count) return;
        var g = games[selected];
        if (g.Id <= 0 || g.Id >= 6) return;
        var records = ArcadeGame.Records(Model.Tables, g.Id);
        if (records.Count > 0)
        {
            int npcScore = records[^1].Score;   // records.rbegin(): the last (lowest) record
            var board = Board(g.Id);
            if (npcScore > board[9].Score)
            {
                foreach (var row in board)
                    if (row.Score > 0) records.Add((row.Score, row.Name));
                records.Sort((a, b) => b.Score != a.Score ? b.Score.CompareTo(a.Score) : string.CompareOrdinal(b.Name, a.Name));
                for (int j = 0; j < records.Count && j < RankRows; j++) board[j] = (records[j].Score, records[j].Name);
            }
        }
        ShowBoard();
    }

    /// <summary>Streamer mode switched: the shown game's rows again.</summary>
    public override void OnStreamerModeChanged()
    {
        if (!IsClosed && Host?.Entity != null) ShowBoard();
    }

    /// <summary>FUN_140ef7230 (@0x140ef7230): the rank view shown, the empty view hidden, the game's name and description (string
    /// tables 0x20 and 0x21), the ten rows (name, score, rank icon frame i+1), the own best score and the banner.</summary>
    void ShowBoard()
    {
        if (Host?.Entity == null || IsClosed || selected < 0 || selected >= games.Count) return;
        var g = games[selected];
        if (g.Id <= 0 || g.Id >= 6 || rankView == null) return;
        var t = Model.Tables;
        Host.SetVisible(rankView, true);
        if (emptyView != null) Host.SetVisible(emptyView, false);
        Text(rankView, "m_gameName", t.StringTableText(0x20, g.Id));
        Text(rankView, "m_gameDesc", t.StringTableText(0x21, g.Id));
        var board = Board(g.Id);
        var holders = IsStreamerMode ? ArcadeGame.Records(t, g.Id) : null;   // the npc holders are no players
        for (int i = 0; i < RankRows; i++)
        {
            if (Host.Child("m_rank" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), rankView) is not { } row) continue;
            Text(row, "m_charName", holders != null && holders.Contains(board[i]) ? board[i].Name : ShownName(board[i].Name));
            Text(row, "m_score", ScoreText(board[i].Score));
            if (Host.Child("m_rankIcon", row) is { } icon) Host.Invoke(icon, "gotoAndStop", i + 1);
        }
        if (Host.Child("m_myRank", rankView) is { } mine) Text(mine, "m_score", ScoreText(ScoreOf(g.Id)));
        Host.Invoke(Host.Entity, "setImage", BannerPath, g.Banner);   // m_30->Invoke: the object's own movie (+0x30)
    }

    void Text(object parent, string name, string text)
    {
        if (Host.Child(name, parent) is { } f) Host.Set(f, "text", text);
    }

    /// <summary>
    /// UIArcadeMainDialog::OnRequestRankingFromInGameRanking (@0x140ef87e0, uiarcademaindialog.cpp:720-764) +
    /// RequestRanking gates (:601-607): builds keys (10, i, 0, region) for arcade ids 1..5, requests any uncached board
    /// through <paramref name="client"/>, and delivers the collected rows without blocking the main thread.
    /// </summary>
    public static Action<Action<IReadOnlyList<(int ArcadeId, IReadOnlyList<RankRow> Rows)>>> CreateInGameRankingSource(
        GameRankingClient client, Func<int> seasonRegion) =>
        CreateInGameRankingSource(client, seasonRegion, out _);

    /// <summary>
    /// Overload returning a <paramref name="detach"/> delegate that immediately unsubscribes any in-flight
    /// <see cref="GameRankingClient.BoardCached"/> listener when the dialog closes or unloads.
    /// </summary>
    public static Action<Action<IReadOnlyList<(int ArcadeId, IReadOnlyList<RankRow> Rows)>>> CreateInGameRankingSource(
        GameRankingClient client, Func<int> seasonRegion, out Action detach)
    {
        Action<GameRankingKey> activeHandler = null;
        detach = () =>
        {
            if (activeHandler != null && client != null)
            {
                client.BoardCached -= activeHandler;
                activeHandler = null;
            }
        };
        return deliver =>
        {
            if (client == null || deliver == null) return;
            if (client.ContentShutdown() || !client.FeatureEnabled(GameRankingClient.Feature)) return;
            if (activeHandler != null) { client.BoardCached -= activeHandler; activeHandler = null; }

            int currentRegion = seasonRegion?.Invoke() ?? 0;
            var toRequest = new List<GameRankingKey>();
            var remaining = new Dictionary<GameRankingKey, int>();
            var collected = new Dictionary<int, IReadOnlyList<RankRow>>();

            for (int id = FirstArcade; id <= LastRankedArcade; id++)
            {
                var key = client.BuildKey(10, id, 0, currentRegion);
                var cached = ReadRows(client, key);
                if (cached != null)
                {
                    if (cached.Count > 0) collected[id] = cached;
                }
                else
                {
                    remaining[key] = id;
                    toRequest.Add(key);
                }
            }

            if (collected.Count > 0)
                deliver(collected.Select(kv => (kv.Key, kv.Value)).ToList());

            if (remaining.Count == 0) return;

            Action<GameRankingKey> handler = null;
            handler = arrivedKey =>
            {
                if (!remaining.Remove(arrivedKey, out int arcadeId)) return;
                var rows = ReadRows(client, arrivedKey);
                if (rows is { Count: > 0 })
                {
                    collected[arcadeId] = rows;
                    deliver(collected.Select(kv => (kv.Key, kv.Value)).ToList());
                }
                if (remaining.Count == 0)
                {
                    client.BoardCached -= handler;
                    if (ReferenceEquals(activeHandler, handler)) activeHandler = null;
                }
            };
            activeHandler = handler;
            client.BoardCached += handler;
            foreach (var key in toRequest)
                client.Request(client.NewParam(key));
        };

        static IReadOnlyList<RankRow> ReadRows(GameRankingClient c, GameRankingKey key)
        {
            var rows = new List<GameRankingRow>();
            if (!c.Read(key, 1, rows, "", true)) return null;
            var list = new List<RankRow>(rows.Count);
            foreach (var r in rows) list.Add(new RankRow(r.Rank, r.Name, (int)r.Point));
            return list;
        }
    }

    /// <summary>
    /// UIArcadeMainDialog::ParseRankingXml (@0x140ef80f0, uiarcademaindialog.cpp:628-656): parses the legacy KR web XML
    /// (&lt;ms2&gt;&lt;arcade id="1..5"&gt;&lt;info name score rank/&gt;&lt;/arcade&gt;&lt;/ms2&gt;) into boards.
    /// </summary>
    public static IReadOnlyList<(int ArcadeId, IReadOnlyList<RankRow> Rows)> ParseRankingXml(string xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return Array.Empty<(int, IReadOnlyList<RankRow>)>();
        XElement root;
        try { root = XDocument.Parse(xml).Root; }
        catch (System.Xml.XmlException) { return Array.Empty<(int, IReadOnlyList<RankRow>)>(); }
        if (root == null || root.Name.LocalName != "ms2") return Array.Empty<(int, IReadOnlyList<RankRow>)>();
        var result = new List<(int, IReadOnlyList<RankRow>)>();
        foreach (var arcade in root.Elements("arcade"))
        {
            if (!int.TryParse((string)arcade.Attribute("id"), out int id) || id <= 0 || id >= 6) continue;
            var rows = new List<RankRow>();
            foreach (var info in arcade.Elements("info"))
            {
                if (!int.TryParse((string)info.Attribute("rank"), out int rank) || rank <= 0) continue;
                int.TryParse((string)info.Attribute("score"), out int score);
                string name = (string)info.Attribute("name") ?? "";
                rows.Add(new RankRow(rank, name, score));
            }
            if (rows.Count > 0) result.Add((id, rows));
        }
        return result;
    }

    /// <summary>FUN_140763e10: a number with the thousands separators.</summary>
    public static string ScoreText(int score) => NumberText.Group(score.ToString(System.Globalization.CultureInfo.InvariantCulture));
}
