using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The rankings window 0x4f24 (UIGameRankingDialog, uigamerankingdialog.cpp) on its movie (needs MS2_DATA): the categories of
/// Table/gameRankingCategory.xml with their subs, the list, the tab bar and the rank info line.</summary>
[DataFixture]
public class GameRankingDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static void Setup()
    {
        var d = DataSets.Dir();
        packs ??= TestData.Packs(d);
        src ??= TestData.Movies(packs);
        tables ??= GameTables.Shared(packs, "en");
    }

    static (UiHost Host, Runtime Run) Load(UiController c)
    {
        Setup();
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, new UiModel(tables)) { ClientStageW = 1920, ClientStageH = 1080 };
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 3; i++) p.Tick();
        return (h, rt);
    }

    static GameRankingDialogController Make(List<string> calls = null)
    {
        Setup();
        return new GameRankingDialogController
        {
            Tables = tables,
            FeatureEnabled = _ => true,
            MemberPopup = (x, y, a, c, n) => calls?.Add($"popup {x} {y} {a} {c} {n}"),
        };
    }

    static int Length(UiHost h, object list) => Rt.ToInt32(h.Get(h.Get(list, "dataProvider"), "length"));

    /// <summary>The movie functions the dialog calls and the children it reads are the movie's own.</summary>
    [Test, GameData]
    public void TheMovieHasTheFunctionsAndChildrenTheDialogUses()
    {
        var c = Make();
        var (h, rt) = Load(c);
        foreach (var n in new[] { "setList", "setButtonPage", "setRankInfo", "showSearchResult" })
            Assert.That(h.Has(h.Entity, n), Is.True, n);
        foreach (var n in new[] { "m_mainCategory", "m_tab", "m_items", "m_searchInput" })
            Assert.That(h.Child(n), Is.Not.Null, n);
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>LoadGameRankingCategory + AddCategory: the table's rows; a category with subs is followed by its subs with the ids id + 10k,
    /// each with the parent's type; every id is unique and every top category has a name.</summary>
    [Test, GameData]
    public void TheCategoriesAreTheTableRowsWithTheirSubs()
    {
        var c = Make();
        var cats = c.Categories;
        Assert.That(cats.Count(x => x.Parent == 0), Is.GreaterThan(3), "the table's categories");
        Assert.That(cats.Select(x => x.Id), Is.Unique);
        Assert.That(cats.Where(x => x.Parent == 0).Select(x => x.Label), Has.None.Empty);
        Assert.That(cats.Any(x => x.Type == 1 && x.Parent == 0), Is.True, "the guild category (no feature, no subs)");
        foreach (var p in cats.Where(x => x.Parent == 0))
        {
            var subs = cats.Where(x => x.Parent == p.Id).ToList();
            for (int i = 0; i < subs.Count; i++)
            {
                Assert.That(subs[i].Id, Is.EqualTo(p.Id + 10 * (i + 1)), $"sub {i} of {p.Id}");
                Assert.That(subs[i].Type, Is.EqualTo(p.Type));
            }
        }
        // the jobs of type 3 (dark stream): 10..80 always, never 0 or 1
        if (cats.FirstOrDefault(x => x.Type == 3 && x.Parent == 0) is { } dark)
            Assert.That(cats.Where(x => x.Parent == dark.Id).Select(x => x.Sub).Take(8), Is.EqualTo(new[] { 10, 20, 30, 40, 50, 60, 70, 80 }));
    }

    /// <summary>OnLoadComplete: the first category is picked (its first sub when it has subs), the list is set and selects it.</summary>
    [Test, GameData]
    public void TheLoadSetsTheListAndSelectsTheFirstCategory()
    {
        var c = Make();
        var (h, _) = Load(c);
        var head = c.Categories[0];
        int expected = c.Categories.Any(x => x.Parent == head.Id) ? head.Id + 10 : head.Id;
        Assert.That(c.CategoryId, Is.EqualTo(expected));
        var list = h.Child("m_mainCategory");
        Assert.That(Rt.ToInt32(h.Get(list, "selectedIndex")), Is.EqualTo(c.Categories.ToList().FindIndex(x => x.Id == expected)));
    }

    /// <summary>Without feature 0x3f the load fills nothing.</summary>
    [Test, GameData]
    public void WithoutTheFeatureTheLoadFillsNothing()
    {
        var c = Make();
        c.FeatureEnabled = id => id != GameRankingDialogController.Feature;
        Load(c);
        Assert.That(c.CategoryId, Is.EqualTo(0));
    }

    /// <summary>SelectCategory before the open (the guild window's ranking button) picks the category the load shows.</summary>
    [Test, GameData]
    public void ACategoryPickedBeforeTheOpenIsKept()
    {
        var c = Make();
        c.SelectCategory(1, 0);
        int guild = c.Categories.First(x => x.Type == 1).Id;
        Assert.That(c.CategoryId, Is.EqualTo(guild));
        Load(c);
        Assert.That(c.CategoryId, Is.EqualTo(guild));
    }

    /// <summary>The dark stream result window's ranking button (OnViewRanking: SelectCategory(3, 0)) lands on a category of type 3.</summary>
    [Test, GameData]
    public void TheDarkStreamRankingButtonPicksACategoryOfType3()
    {
        var c = Make();
        c.SelectCategory(DarkStreamResultDialogController.RankingCategory, 0);
        var dark = c.Categories.FirstOrDefault(x => x.Type == DarkStreamResultDialogController.RankingCategory);
        if (dark == null) Assert.Ignore("this data set has no category of type 3");
        Assert.That(c.CategoryId, Is.EqualTo(dark.Id).Or.EqualTo(dark.Id + 10), "the category, or its first sub (+10)");
    }

    /// <summary>onSelectMainCategory on the guild category fills the tab bar with its one trophy tab; onChangeTab sets the rank info
    /// (type 1, no rank, the description).</summary>
    [Test, GameData]
    public void SelectingTheGuildCategoryFillsItsTabAndRankInfo()
    {
        var c = Make();
        var (h, rt) = Load(c);
        int guild = c.Categories.First(x => x.Type == 1).Id;
        Assert.That(c.OnCallback("onSelectMainCategory", new object[] { guild }), Is.True);
        Assert.That(c.CategoryId, Is.EqualTo(guild));
        Assert.That(c.TabsOf(1).Count, Is.EqualTo(1));
        Assert.That(c.TabsOf(1)[0].Label, Is.EqualTo(tables.Common("s_gameranking_tab_guild_trophy")));
        Assert.That(Length(h, h.Child("m_tab")), Is.EqualTo(1));
        Assert.That(c.OnCallback("onChangeTab", new object[] { 0 }), Is.True);
        var info = c.LastRankInfo;
        Assert.That(info["type"], Is.EqualTo(1));
        Assert.That(info["recommender"], Is.EqualTo(false));
        Assert.That(info["rankText"], Is.EqualTo(tables.Common("s_gameranking_tab_no_rank")));
        Assert.That((string)info["desc"], Is.Not.Empty);
        Assert.That(c.Page, Is.EqualTo(1));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>A boss category's tabs are the three boss tabs; its rank info carries the room's icon.</summary>
    [Test, GameData]
    public void ABossRoomHasTheThreeBossTabsAndItsIcon()
    {
        var c = Make();
        var (h, _) = Load(c);
        var room = c.Categories.FirstOrDefault(x => x.Type is 7 or 8 or 9 or 0xb or 0xc or 0xf or 0x11 && x.Parent != 0);
        if (room == null) Assert.Ignore("no boss ranking room in this data");
        c.OnCallback("onSelectMainCategory", new object[] { room.Id });
        Assert.That(Length(h, h.Child("m_tab")), Is.EqualTo(3));
        c.OnCallback("onChangeTab", new object[] { 1 });
        Assert.That(c.LastRankInfo["iconPath"], Is.EqualTo(room.Image));
        Assert.That(c.LastRankInfo.ContainsKey("rankText"), Is.False, "the hall of fame tab has no own rank key");
    }

    /// <summary>The row callbacks: the member popup and the home visit with the decimal ids; no rows, no tooltip.</summary>
    [Test, GameData]
    public void TheRowCallbacksPassTheIds()
    {
        var calls = new List<string>();
        var c = Make(calls);
        var (h, _) = Load(c);
        (long, long, string) home = default;
        c.HomeVisitRequested += (a, ch, n) => home = (a, ch, n);
        Assert.That(c.OnCallback("onRankingMemberPopupMenu", new object[] { 10.0, 20.0, "123", "18446744073709551615", "n" }), Is.True);
        Assert.That(calls, Is.EqualTo(new[] { "popup 10 20 123 -1 n" }));
        Assert.That(c.OnCallback("onMoveHome", new object[] { "5", "", "r" }), Is.True);
        Assert.That(home, Is.EqualTo((5L, 0L, "r")));
        Assert.That(c.GetTooltip(new object[] { "m_pbname", 0, 0xc }), Is.Null);
    }

    /// <summary>The game menu's season filter (CGameMenuItem::IsVisible, gameeventmanagercli.cpp:357-360): the world champion entry
    /// 52 (filterType season, filterValue WorldChampion in the KMS gameMenu.xml) shows only while CSeasonDataTable::GetCurrent of the
    /// WorldChampion type has a season.</summary>
    [Test, GameData]
    public void TheWorldChampionMenuEntryShowsOnlyDuringASeason()
    {
        Setup();
        GameMenuItem entry = null;
        var menu = GameMenuTable.Load(packs, _ => true);
        foreach (var top in menu.TopItems())
            foreach (var c in top.Children)
                if (c.Id == 52) entry = c;
        if (entry != null) Assert.That((entry.FilterType, entry.FilterValue), Is.EqualTo(("season", "WorldChampion")), "gameMenu.xml child WorldChampion");
        entry ??= new GameMenuItem { Id = 52, FilterType = "season", FilterValue = "WorldChampion" };

        var table = tables.SeasonTable("WorldChampion");
        SeasonDataTable.Season s = null;
        foreach (var x in table.All) if (x.LocalStart != 0 && x.LocalEnd > x.LocalStart) { s = x; break; }
        Assert.That(s, Is.Not.Null, "SeasonData_WorldChampion.xml has a dated season in both data sets");
        const long zone = 0;
        Assert.That(GameMenuController.SeasonFilterPasses(tables, entry, s.Start(zone), zone), Is.True, "in season " + s.Id);
        Assert.That(GameMenuController.SeasonFilterPasses(tables, entry, 1, zone), Is.False, "before every season");
        Assert.That(GameMenuController.SeasonFilterPasses(tables, new GameMenuItem { FilterType = "attendGift" }, s.Start(zone), zone), Is.False);
    }

    static byte[] ZlibReply(int type, int result, string ts, Action<BinaryWriter> body)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(type);
        w.Write(result);
        byte[] tsBytes = System.Text.Encoding.Unicode.GetBytes(ts);
        w.Write(tsBytes.Length);
        w.Write(tsBytes);
        body(w);
        w.Flush();
        return GameRankingCodec.Deflate(ms.ToArray());
    }

    static void WriteWide(BinaryWriter w, string s)
    {
        byte[] b = System.Text.Encoding.Unicode.GetBytes(s ?? "");
        w.Write(b.Length);
        w.Write(b);
    }

    /// <summary>Selecting User Trophy requests board (0x18) + personal (0x16); delivery fills m_items, sets button page,
    /// updates own rankText, paginates to page 2, and handles search hit and search miss (showSearchResult 0).</summary>
    [Test, GameData]
    public void UserTrophyBoardFetchesRowsPersonalRankPaginationAndSearch()
    {
        Setup();
        long now = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        const string ts = "2026-12-06 12:00:00";
        var sentTypes = new List<(int Type, string Search)>();
        var cli = new GameRankingClient
        {
            Now = () => now,
            ZoneOffset = () => 0,
            User = () => (1, 100L, 200L),
            PostWeb = (reqBytes, done) =>
            {
                int type = BitConverter.ToInt32(reqBytes, 0);
                int len = BitConverter.ToInt32(reqBytes, 40);
                string search = len > 0 ? System.Text.Encoding.Unicode.GetString(reqBytes, 44, len) : "";
                sentTypes.Add((type, search));
                if (type == 0x18 && search == "")
                {
                    done(0, ZlibReply(0x18, 1, ts, w =>
                    {
                        w.Write(12);
                        for (int i = 1; i <= 12; i++)
                        {
                            w.Write(i); w.Write(200L + i); WriteWide(w, "Hero" + i); WriteWide(w, "");
                            w.Write(500 - i); w.Write(0); w.Write(0); w.Write(0);
                        }
                    }));
                }
                else if (type == 0x16)
                {
                    done(0, ZlibReply(0x16, 0, ts, w => w.Write(3)));
                }
                else if (type == 0x18 && search == "Nobody")
                {
                    done(0, ZlibReply(0x18, 1, ts, w => w.Write(0)));
                }
            },
        };

        var c = Make();
        c.Now = () => now;
        c.ZoneOffset = () => 0;
        c.RankingClient = cli;
        cli.RowsArrived += c.OnRowsDelivered;
        cli.PersonalArrived += c.OnPersonalDelivered;
        cli.SearchArrived += c.OnSearchDelivered;

        var (h, rt) = Load(c);
        int userTrophy = c.Categories.First(x => x.Type == 2).Id;
        c.OnCallback("onSelectMainCategory", new object[] { userTrophy });
        c.OnCallback("onChangeTab", new object[] { 0 });
        cli.Update();

        Assert.That(sentTypes.Select(x => x.Type), Does.Contain(0x18).And.Contain(0x16));
        Assert.That(c.LastButtonPage, Is.EqualTo((1, 12)));
        Assert.That(c.Rows, Has.Count.EqualTo(10));
        Assert.That(Length(h, h.Child("m_items")), Is.EqualTo(10));
        Assert.That(c.LastRankInfo["rankText"], Is.EqualTo(Ms2.Quest.ClientFormat.Format(tables.Common("s_gameranking_tab_my_rank"), 3)));

        // Page 2 shows remaining 2 rows
        c.OnCallback("OnChangePageRequest", new object[] { 2 });
        Assert.That(c.Rows, Has.Count.EqualTo(2));
        Assert.That(c.Rows[0].Rank, Is.EqualTo(11));
        Assert.That(Length(h, h.Child("m_items")), Is.EqualTo(2));

        // Cached search hit
        c.OnCallback("onSearch", new object[] { "Hero4" });
        cli.Update();
        Assert.That(c.LastSearchResult, Is.EqualTo(1));
        Assert.That(c.Rows, Has.Count.EqualTo(1));
        Assert.That(c.Rows[0].Name, Is.EqualTo("Hero4"));

        // Search miss triggers web request and shows 0 ("no result")
        c.OnCallback("onSearch", new object[] { "Nobody" });
        cli.Update();
        Assert.That(c.LastSearchResult, Is.EqualTo(0));
        Assert.That(c.Rows, Is.Empty);
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>Guild Trophy formats guild rank text and Tick refreshes the page once a missing guild mark arrives.</summary>
    [Test, GameData]
    public void GuildTrophyShowsGuildRankAndRefreshesMissingMarksOnTick()
    {
        Setup();
        long now = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        const string ts = "2026-12-06 12:00:00";
        bool markReady = false;
        int markPathCalls = 0;
        var cli = new GameRankingClient
        {
            Now = () => now,
            ZoneOffset = () => 0,
            User = () => (1, 10L, 20L),
            GuildId = () => 500L,
            PostWeb = (reqBytes, done) =>
            {
                int type = BitConverter.ToInt32(reqBytes, 0);
                if (type == 0x0e)
                    done(0, ZlibReply(0x0e, 0, ts, w =>
                    {
                        w.Write(1);
                        w.Write(1); w.Write(500L); WriteWide(w, "MapleGuild"); WriteWide(w, "guildmark/ms2/01/500/1.png"); WriteWide(w, "Boss");
                        w.Write(999); w.Write(333); w.Write(333); w.Write(333);
                    }));
                else if (type == 0x0c)
                    done(0, ZlibReply(0x0c, 0, ts, w => w.Write(2)));
            },
        };

        var c = Make();
        c.Now = () => now;
        c.ZoneOffset = () => 0;
        c.RankingClient = cli;
        c.GuildName = () => "MapleGuild";
        c.GuildMarkPath = (_, img) => { markPathCalls++; return img; };
        c.GuildMarkExists = _ => markReady;
        cli.RowsArrived += c.OnRowsDelivered;
        cli.PersonalArrived += c.OnPersonalDelivered;

        var (h, rt) = Load(c);
        int guild = c.Categories.First(x => x.Type == 1).Id;
        c.OnCallback("onSelectMainCategory", new object[] { guild });
        c.OnCallback("onChangeTab", new object[] { 0 });
        cli.Update();

        Assert.That(c.LastRankInfo["rankText"], Is.EqualTo(Ms2.Quest.ClientFormat.Format(tables.Common("s_gameranking_tab_guild_rank"), "MapleGuild", 2)));
        int beforeTick = markPathCalls;
        Assert.That(beforeTick, Is.GreaterThanOrEqualTo(1));

        // While mark is not on disk, Tick does not re-render; once ready, Tick refreshes the page
        c.Tick();
        Assert.That(markPathCalls, Is.EqualTo(beforeTick));
        markReady = true;
        c.Tick();
        Assert.That(markPathCalls, Is.EqualTo(beforeTick + 1));
        Assert.That(Length(h, h.Child("m_items")), Is.EqualTo(1));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>Boss Hall of Fame (0x51 BossKillRecord) populates party members and builds the m_pbname tooltip.</summary>
    [Test, GameData]
    public void BossKillRecordBuildsPartyTooltip()
    {
        Setup();
        long now = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        const string ts = "2026-12-06 12:00:00";
        var cli = new GameRankingClient
        {
            Now = () => now,
            ZoneOffset = () => 0,
            User = () => (1, 10L, 20L),
            PostWeb = (reqBytes, done) =>
            {
                int type = BitConverter.ToInt32(reqBytes, 0);
                if (type == 0x51)
                    done(0, ZlibReply(0x51, 0, ts, w =>
                    {
                        w.Write(1);
                        w.Write(1); w.Write(1L); w.Write(301L); w.Write(23200007); w.Write(125); WriteWide(w, ts);
                        w.Write(2);
                        w.Write(301L); WriteWide(w, "LeaderA"); WriteWide(w, ""); w.Write(70); w.Write(10);
                        w.Write(302L); WriteWide(w, "HelperB"); WriteWide(w, ""); w.Write(68); w.Write(20);
                    }));
            },
        };

        var c = Make();
        c.Now = () => now;
        c.ZoneOffset = () => 0;
        c.RankingClient = cli;
        cli.RowsArrived += c.OnRowsDelivered;

        var (_, rt) = Load(c);
        var room = c.Categories.FirstOrDefault(x => x.Type is 7 or 8 or 9 or 0xf or 0x11 && x.Parent != 0);
        if (room == null) Assert.Ignore("no boss ranking room in this data");
        c.OnCallback("onSelectMainCategory", new object[] { room.Id });
        c.OnCallback("onChangeTab", new object[] { 1 });
        cli.Update();

        Assert.That(c.Rows, Has.Count.EqualTo(1));
        Assert.That(c.Rows[0].PartyLeaderName, Is.EqualTo("LeaderA"));
        var tip = c.GetTooltip(new object[] { "m_pbname", 0, room.Type });
        Assert.That(tip, Is.Not.Null);
        string text = (string)tip["text"];
        Assert.That(text, Does.Contain("LeaderA").And.Contain("HelperB"));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>Tick gates missing-mark disk checks behind ImageVersion (ProfileImages.Version + GuildMarks.Version) so idle frames make zero Exists calls.</summary>
    [Test, GameData]
    public void TickSkipsExistsChecksUntilImageVersionChanges()
    {
        Setup();
        var marks = new GuildMarks();
        int v0 = marks.Version;
        marks.Host = "http://cdn.example";
        Assert.That(marks.Version, Is.EqualTo(v0 + 1));
        marks.NoGuild = "default.png";
        Assert.That(marks.Version, Is.EqualTo(v0 + 2));
        marks.Download(77L, "data/guild/mark/77/m.png");
        marks.Downloaded("data/guild/mark/77/m.png", true);
        Assert.That(marks.Version, Is.EqualTo(v0 + 3));

        long now = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        const string ts = "2026-12-06 12:00:00";
        var cli = new GameRankingClient
        {
            Now = () => now,
            ZoneOffset = () => 0,
            User = () => (1, 10L, 20L),
            GuildId = () => 77L,
            PostWeb = (reqBytes, done) =>
            {
                int type = BitConverter.ToInt32(reqBytes, 0);
                if (type == 0x0e)
                    done(0, ZlibReply(0x0e, 0, ts, w =>
                    {
                        w.Write(1);
                        w.Write(1); w.Write(77L); WriteWide(w, "MapleGuild"); WriteWide(w, "data/guild/mark/77/m.png"); WriteWide(w, "Leader");
                        w.Write(1200); w.Write(1); w.Write(2); w.Write(3);
                    }));
                else if (type == 0x0c)
                    done(0, ZlibReply(0x0c, 0, ts, w => w.Write(1)));
            },
        };

        bool markReady = false;
        int existsCalls = 0;
        int markPathCalls = 0;
        int version = 10;
        var c = Make();
        c.Now = () => now;
        c.ZoneOffset = () => 0;
        c.RankingClient = cli;
        c.GuildName = () => "MapleGuild";
        c.GuildMarkPath = (_, _) => { markPathCalls++; return markReady ? "./Custom/Download/Guild/mark.png" : ""; };
        c.GuildMarkExists = _ => { existsCalls++; return markReady; };
        c.ImageVersion = () => version;
        cli.RowsArrived += c.OnRowsDelivered;
        cli.PersonalArrived += c.OnPersonalDelivered;

        var (_, rt) = Load(c);
        int guild = c.Categories.First(x => x.Type == 1).Id;
        c.OnCallback("onSelectMainCategory", new object[] { guild });
        c.OnCallback("onChangeTab", new object[] { 0 });
        cli.Update();

        existsCalls = 0;
        int beforeTickPaths = markPathCalls;
        for (int i = 0; i < 5; i++) c.Tick();
        Assert.That(existsCalls, Is.EqualTo(1), "Tick must check Exists only once while ImageVersion is unchanged");
        Assert.That(markPathCalls, Is.EqualTo(beforeTickPaths));

        // Bumping version with markReady = true triggers the refresh once
        markReady = true;
        version++;
        c.Tick();
        Assert.That(markPathCalls, Is.EqualTo(beforeTickPaths + 1));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The survival board's row tooltip (type 0xd) tells the last game and the wins, not a party.</summary>
    [Test, GameData]
    public void SurvivalRowTooltipTellsTheLastGameAndTheWins()
    {
        Setup();
        const string ts = "2026-12-06 12:00:00";
        var cli = new GameRankingClient
        {
            Now = () => new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(),
            ZoneOffset = () => 0,
            User = () => (1, 10L, 20L),
            FormatLastPlayed = _ => "3 days",
            PostWeb = (reqBytes, done) =>
            {
                int type = BitConverter.ToInt32(reqBytes, 0);
                if (type is >= 0xab and <= 0xae)
                    done(0, ZlibReply(type, 0, ts, w =>
                    {
                        w.Write(1); w.Write(1); w.Write(109L); WriteWide(w, "Surv"); WriteWide(w, "");
                        w.Write(4); w.Write(0L); w.Write(1450); w.Write(0); w.Write(12); w.Write(0); w.Write(0); w.Write(0L); WriteWide(w, ts);
                    }));
            },
        };
        var c = Make();
        c.Now = cli.Now;
        c.ZoneOffset = () => 0;
        c.RankingClient = cli;
        cli.RowsArrived += c.OnRowsDelivered;
        var (_, rt) = Load(c);
        // the texts are in the global data, the board in the Korean data: without the texts its rows list the party as before
        bool texts = !string.IsNullOrEmpty(tables.Common("s_gameranking_survivalinfo_win_count"));
        string info = GameRankingDialogController.SurvivalInfo(new GameRankingRow { Wins = 12, LastPlayed = "3 days" }, tables.Common);
        if (texts) Assert.That(info, Does.Contain("3 days").And.Contain("12"));
        else Assert.That(info, Is.Null);
        var board = c.Categories.FirstOrDefault(x => x.Type == 0xd);
        TestContext.Out.WriteLine($"{DataSets.Name}: survival board {board != null}, its texts {texts}");
        if (board == null) return;
        c.OnCallback("onSelectMainCategory", new object[] { board.Id });
        cli.Update();
        if (c.Rows.Count == 0) { c.OnCallback("onChangeTab", new object[] { 1 }); cli.Update(); }
        Assert.That(c.Rows, Has.Count.EqualTo(1));
        var text = (string)c.GetTooltip(new object[] { "m_pbname", 0, 0xd })["text"];
        if (texts) Assert.That(text, Does.Contain("3 days").And.Contain("12"));
        else Assert.That(text, Does.StartWith(tables.Common("s_gameranking_party_member") ?? ""));
        Assert.That(rt.Errors, Is.Empty);
    }
}
