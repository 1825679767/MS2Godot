using System.Text;
using System.Xml.Linq;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The ranking boards in town (GitHub #132): the interact's web open message (CSceneStateGame::OnWebOpen @0x141733140) opens the
/// rankings window on the board's category, and every board fills its rank's row (CInteractDisplayImage::GetURLFromGameRanking
/// @0x141401c20, ApplyRankEntry @0x141401380): the names, score and the picture its decal mesh draws.
/// </summary>
[DataFixture]
public class InteractDisplayRankingTests
{
    static void WriteWide(BinaryWriter w, string s)
    {
        byte[] b = Encoding.Unicode.GetBytes(s ?? "");
        w.Write(b.Length);
        w.Write(b);
    }

    static byte[] Reply(int type, Action<BinaryWriter> body)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(type); w.Write(0); WriteWide(w, "2026-12-13 12:00:00");
        body(w);
        w.Flush();
        return GameRankingCodec.Deflate(ms.ToArray());
    }

    /// <summary>A guild trophy board (0x0e) with ranks 1..3.</summary>
    static byte[] GuildTrophyReply() => Reply(0x0e, w =>
    {
        w.Write(3);
        for (int i = 1; i <= 3; i++)
        {
            w.Write(i); w.Write(500L + i); WriteWide(w, "Guild" + i); WriteWide(w, "mark" + i + ".png"); WriteWide(w, "Leader" + i);
            w.Write(1000 - i); w.Write(0); w.Write(0); w.Write(0);
        }
    });

    static LiveInteractObject Board(int id, int urlType, int rank) => new()
    {
        Kind = InteractObjectMessage.KindDisplayImage,
        Row = new InteractObjectRow { Id = id, Type = InteractObjectMessage.KindDisplayImage, DisplayUrlType = urlType,
                                      DisplayIndirectUrl = "maview:/Rank/x?rank=" + rank },
    };

    /// <summary>GetURLFromGameRanking's board per display type and the rank digit after "rank=".</summary>
    [Test]
    public void TheDisplayTypePicksTheBoardAndTheUrlTheRank()
    {
        Assert.That(new[] { 0, 1, 2, 3, 4, 5, 6 }.Select(InteractDisplayRanking.BoardOf), Is.EqualTo(new[] { 0, 1, 2, 5, 6, 4, 0 }));
        Assert.That(InteractDisplayRanking.RankOf("maview:/Rank/Guild?rank=1"), Is.EqualTo(1));
        Assert.That(InteractDisplayRanking.RankOf("http://x/y.aspx?rank=3&tp=a"), Is.EqualTo(3));
        Assert.That(InteractDisplayRanking.RankOf("rank="), Is.EqualTo(-'0'));
    }

    /// <summary>ApplyRankEntry: the names, rank and point as every score; the guild's mark for types 1 and 3, the character's
    /// profile picture for 2, 4 and 5, none for any other type.</summary>
    [Test]
    public void ApplyRankEntryFillsTheNamesScoreAndPicturePathByType()
    {
        var row = new GameRankingRow { Rank = 2, Point = 4321, GuildId = 77, GuildName = "Knights", CharacterId = 99, Name = "Hero", Image = "a.png" };
        string Mark(long g, string k) => $"guild {g} {k}";
        string Prof(long c, string k) => $"profile {c} {k}";
        for (int t = 0; t <= 6; t++)
        {
            var d = new InteractDisplayImage();
            string path = InteractDisplayRanking.ApplyRankEntry(d, t, row, Mark, Prof);
            Assert.That((d.GuildName, d.GuildRank, d.GuildTrophy, d.GuildScore, d.CharName, d.CharRank, d.CharTrophy, d.CharBuildPoint, d.CharScore),
                Is.EqualTo(("Knights", 2, 4321, 4321, "Hero", 2, 4321, 4321, 4321)), "type " + t);
            Assert.That(path, Is.EqualTo(t switch { 1 or 3 => "guild 77 a.png", 2 or 4 or 5 => "profile 99 a.png", _ => "" }), "type " + t);
        }
    }

    /// <summary>The fill on a board not cached yet: the board is asked for once for every board of the field showing it, the
    /// answer fills each board's own rank, and a feature off or content shut down fills nothing.</summary>
    [Test]
    public void BoardsAskForTheirRankingAndFillTheirRankWhenItArrives()
    {
        long ms = 0;
        var posts = new List<(byte[] Body, Action<int, byte[]> Done)>();
        var cli = new GameRankingClient
        {
            Now = () => new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(),
            ZoneOffset = () => 0,
            User = () => (1, 10L, 20L),
            PostWeb = (b, cb) => posts.Add((b, cb)),
        };
        var fill = new InteractDisplayRanking(cli, () => ms) { GuildMarkPath = (g, k) => $"./Custom/Download/Guild/{g}/{k}" };
        var changed = new List<(int Id, string Path)>();
        fill.PictureChanged += (o, p) => changed.Add((o.Row.Id, p));
        var boards = new[] { Board(50000001, 1, 1), Board(50000002, 1, 2), Board(50000003, 1, 3) };
        fill.StartAll(boards);
        Assert.That(posts, Has.Count.EqualTo(1), "one request for the three boards of the same ranking");
        Assert.That(fill.Waiting, Is.EqualTo(3));
        Assert.That(boards.All(b => b.Display.GuildName.Length == 0), Is.True);

        ms = 1200;
        posts[0].Done(0, GuildTrophyReply());
        cli.Update();
        Assert.That(fill.Waiting, Is.EqualTo(0));
        Assert.That(boards.Select(b => (b.Display.GuildName, b.Display.GuildRank, b.Display.GuildTrophy, b.Display.Picture)),
            Is.EqualTo(new[] { ("Guild1", 1, 999, "./Custom/Download/Guild/501/mark1.png"), ("Guild2", 2, 998, "./Custom/Download/Guild/502/mark2.png"),
                               ("Guild3", 3, 997, "./Custom/Download/Guild/503/mark3.png") }));
        Assert.That(changed.Select(c => c.Id), Is.EqualTo(new[] { 50000001, 50000002, 50000003 }));

        // a field entered later: the cached board fills at once, with no request
        var again = Board(50000001, 1, 2);
        fill.Start(again);
        Assert.That(posts, Has.Count.EqualTo(1));
        Assert.That(again.Display.GuildName, Is.EqualTo("Guild2"));

        // feature 0x3f off or content 0x32 shut down: vfunc_1 starts nothing
        var off = new GameRankingClient { FeatureEnabled = _ => false, PostWeb = (b, cb) => posts.Add((b, cb)) };
        new InteractDisplayRanking(off, () => 0).Start(Board(50000001, 1, 1));
        var shut = new GameRankingClient { ContentShutdown = () => true, PostWeb = (b, cb) => posts.Add((b, cb)) };
        new InteractDisplayRanking(shut, () => 0).Start(Board(50000001, 1, 1));
        Assert.That(posts, Has.Count.EqualTo(1));
    }

    /// <summary>The five looks end after five seconds: an answer that comes later fills nothing (the thread has returned).</summary>
    [Test]
    public void AnAnswerAfterTheFiveLooksFillsNothing()
    {
        long ms = 0;
        Action<int, byte[]> done = null;
        var cli = new GameRankingClient
        {
            Now = () => new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(),
            ZoneOffset = () => 0,
            PostWeb = (b, cb) => done = cb,
        };
        var fill = new InteractDisplayRanking(cli, () => ms);
        var b = Board(50000001, 1, 1);
        fill.Start(b);
        ms = InteractDisplayRanking.WaitMs;
        fill.Tick();
        Assert.That(fill.Waiting, Is.EqualTo(0));
        done(0, GuildTrophyReply());
        cli.Update();
        Assert.That(b.Display.GuildName, Is.Empty);
    }

    /// <summary>A mark not downloaded yet gives the default picture (no file, no decal); the download's end gives the boards
    /// showing that guild's mark the file's path (CUgcDownloadGuildMark::ProcessResult -> FUN_1414017b0), and no other board.</summary>
    [Test]
    public void ADownloadsEndDrawsThePictureOnTheBoardsShowingIt()
    {
        var have = new HashSet<string>();
        Action<int, byte[]> done = null;
        var cli = new GameRankingClient
        {
            Now = () => new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(),
            ZoneOffset = () => 0,
            PostWeb = (b, cb) => done = cb,
        };
        var fill = new InteractDisplayRanking(cli, () => 0)
        {
            GuildMarkPath = (g, k) => have.Contains(k) ? $"./Custom/Download/Guild/{k}" : "./data/resource/image/guild/noguild.png",
        };
        var changed = new List<(int Id, string Path)>();
        fill.PictureChanged += (o, p) => changed.Add((o.Row.Id, p));
        var first = Board(50000001, 1, 1);
        var second = Board(50000002, 1, 2);
        fill.StartAll(new[] { first, second });
        done(0, GuildTrophyReply());
        cli.Update();
        Assert.That(first.Display.Picture, Does.EndWith("noguild.png"));
        changed.Clear();

        have.Add("mark1.png");
        fill.PictureArrived(true, 501, "mark1.png");
        fill.PictureArrived(false, 501, "mark1.png");   // a profile picture of the same id and key is not the mark
        fill.PictureArrived(true, 999, "mark1.png");
        Assert.That(changed, Is.EqualTo(new[] { (50000001, "./Custom/Download/Guild/mark1.png") }));
        Assert.That(first.Display.Picture, Is.EqualTo("./Custom/Download/Guild/mark1.png"));
        Assert.That(second.Display.Picture, Does.EndWith("noguild.png"));

        fill.Clear();   // the field left: its boards are gone
        fill.PictureArrived(true, 501, "mark1.png");
        Assert.That(changed, Has.Count.EqualTo(1));
    }

    /// <summary>The whole list (needs MS2_DATA): every display image row is a board of types 1-5 with a rank 1-3, and its web
    /// open url (the one the server sends back on the interact) picks a rankings window category of its ranking.</summary>
    [Test, GameData]
    public void EveryRankingBoardRowHasABoardARankAndAUrlTheWindowOpensOn()
    {
        var d = DataSets.Dir();
        using var packs = new Ms2.Formats.Pack.PackSet(d);
        var table = InteractObjectTable.Shared(packs);
        var tables = GameTables.Shared(packs, "en");
        var rows = table.Rows.Where(r => r.Type == InteractObjectMessage.KindDisplayImage).OrderBy(r => r.Id).ToList();
        var xml = XDocument.Parse(Encoding.UTF8.GetString(packs.Read("Xml", "table/interactobject.xml")));
        var urls = new Dictionary<int, string>();
        foreach (var e in xml.Descendants("interact"))
            if (e.Element("webOpen") is { } w && int.TryParse((string)e.Attribute("id"), out int id))
                urls[id] = (string)w.Attribute("url") ?? "";
        var lines = new List<string>();
        var bad = new List<string>();
        foreach (var r in rows)
        {
            int board = InteractDisplayRanking.BoardOf(r.DisplayUrlType);
            int rank = InteractDisplayRanking.RankOf(r.DisplayIndirectUrl);
            var c = new GameRankingDialogController { Tables = tables, FeatureEnabled = _ => true };
            string url = urls.GetValueOrDefault(r.Id, "");
            c.SelectCategoryByUrl(url);
            var cat = c.Categories.FirstOrDefault(x => x.Id == c.CategoryId || x.Id + 10 == c.CategoryId);
            lines.Add($"{r.Id} type {r.DisplayUrlType} board {board} rank {rank} url {url} -> category {c.CategoryId} ({cat?.Type}/{cat?.Url})");
            if (board == 0 || rank is < 1 or > 3) bad.Add($"{r.Id}: board {board} rank {rank}");
            if (url.Length == 0 || cat == null) bad.Add($"{r.Id}: url {url} picks no category");
            else if (!url.ToLowerInvariant().Contains(cat.Url, StringComparison.Ordinal)) bad.Add($"{r.Id}: category url {cat.Url}");
        }
        TestContext.WriteLine($"{rows.Count} display image rows:\n" + string.Join("\n", lines));
        Assert.That(rows, Has.Count.EqualTo(15));
        Assert.That(bad, Is.Empty);
    }
    /// <summary>The ranking board maps (the KMS fields holding display image objects). Source: a scan of every xblock finds 87
    /// display image objects on 15 xblocks; the other 5 are locale copies (02000001_tw_tria_cn, 02000064_tw_triatown02_cn, _jp
    /// and _na, 02010002_bf_cn) that no map row loads. A board on another map shows as a display image row placed on none of
    /// these (<see cref="EveryPlacedRankingBoardNamesADecalMeshItsModelHas"/>).</summary>
    static readonly string[] BoardMaps =
    {
        "02000001_tw_tria", "02000023_tw_ellinia", "02000036_tw", "02000051_tw_perion", "02000064_tw_triatown02",
        "02000100_tw_kerningcity", "02000217_bf", "02010002_bf", "02010063_bf", "52000067_qd",
    };

    /// <summary>The whole list (needs MS2_DATA and MS2_NIFXML): every display image object placed in a field names its decal
    /// mesh (Index00MeshName, which CUgcManager::FUN_141888770 looks up by name, ugcmanager_4.cpp:2409-2436), and its model has a
    /// mesh of that name, which the field draws on its own (FieldBuilder.RankingBoardDecals) for the picture.</summary>
    [Test, GameData]
    public void EveryPlacedRankingBoardNamesADecalMeshItsModelHas()
    {
        var nx = CoupleEmotionTableTests.NifXmlPath();
        if (nx == null) Assert.Ignore("MS2_NIFXML is not set and external/nifxml is not checked out");
        var spec = new Ms2.Formats.Nif.NifSpec(nx);
        using var packs = new Ms2.Formats.Pack.PackSet(DataSets.Dir());
        var flats = new FlatLibrary(packs);
        var assets = new Ms2.Formats.Pack.AssetIndex(packs);
        var table = InteractObjectTable.Shared(packs);
        var lines = new List<string>();
        var bad = new List<string>();
        int boards = 0;
        var placed = new HashSet<int>();
        foreach (var name in BoardMaps)
        {
            var map = FieldMap.Load(packs, flats, name);
            foreach (var (e, row, id) in LiveInteractObjects.Registered(map.Entities, table))
            {
                if (row.Type != InteractObjectMessage.KindDisplayImage) continue;
                boards++;
                placed.Add(row.Id);
                string mesh = e.Get(InteractDisplayRanking.DecalMeshProperty) ?? "";
                string llid = FieldCollision.NifLlid(e);
                var (archive, entry) = assets.Resolve(llid ?? "");
                var meshes = new List<string>();
                if (archive != null && entry != null && packs.Exists(archive, entry))
                    foreach (var m in Ms2.Formats.Model.ModelData.Load(Ms2.Formats.Nif.NifFile.Load(spec, packs.Read(archive, entry))).Meshes)
                        meshes.Add(m.FileName);
                lines.Add($"{name} {row.Id} {id} flat {e.Flat?.Name} board {InteractDisplayRanking.IsBoard(e)} decal '{mesh}' model {entry}: {string.Join(",", meshes)}");
                if (!InteractDisplayRanking.IsBoard(e)) bad.Add($"{name} {id}: not a board entity");
                if (mesh.Length == 0 || !meshes.Contains(mesh)) bad.Add($"{name} {id}: decal mesh '{mesh}' not in {entry}");
            }
        }
        TestContext.WriteLine($"{boards} placed boards:\n" + string.Join("\n", lines));
        Assert.That(boards, Is.EqualTo(45));
        Assert.That(bad, Is.Empty);
        var rows = table.Rows.Where(r => r.Type == InteractObjectMessage.KindDisplayImage).Select(r => r.Id).ToList();
        Assert.That(rows, Is.Not.Empty);
        Assert.That(rows.Where(id => !placed.Contains(id)), Is.Empty, "a display image row placed on none of the board maps");
    }

    /// <summary>The guild houses (66100001_gd to 66100015_gd), which hold the guild posters.</summary>
    static readonly string[] GuildHouseMaps = Enumerable.Range(1, 15).Select(n => $"661000{n:00}_gd").ToArray();

    /// <summary>The whole list of the other decal entities (needs MS2_DATA): <see cref="InteractDisplayRanking.IsBoard"/> takes
    /// every interact object with a decal mesh name, and besides the display images those are exactly the 38 guild posters
    /// (kind 7, flats ID_19100001_/2_/3_) of the guild houses, which the client fills through the same CUgcManager::FUN_141888770.
    /// A new decal kind would get a draw group of its own unseen, so the count is pinned.</summary>
    [Test, GameData]
    public void TheOtherDecalEntitiesAreTheGuildPosters()
    {
        using var packs = new Ms2.Formats.Pack.PackSet(DataSets.Dir());
        var flats = new FlatLibrary(packs);
        var table = InteractObjectTable.Shared(packs);
        var lines = new List<string>();
        var bad = new List<string>();
        int posters = 0;
        foreach (var name in BoardMaps.Concat(GuildHouseMaps))
        {
            var map = FieldMap.Load(packs, flats, name);
            int registered = 0;
            foreach (var (e, row, id) in LiveInteractObjects.Registered(map.Entities, table))
            {
                if (!InteractDisplayRanking.IsBoard(e)) continue;
                registered++;
                if (row.Type == InteractObjectMessage.KindDisplayImage) continue;
                lines.Add($"{name} {row.Id} {id} kind {row.Type} flat {e.Flat?.Name}");
                if (row.Type == InteractObjectMessage.KindGuildPoster) posters++;
                else bad.Add($"{name} {id}: kind {row.Type} has a decal mesh name");
            }
            int decalEntities = map.Entities.Count(InteractDisplayRanking.IsBoard);
            if (decalEntities != registered) bad.Add($"{name}: {decalEntities - registered} decal entities without an interact row");
        }
        TestContext.WriteLine($"{posters} guild posters:\n" + string.Join("\n", lines));
        Assert.That(posters, Is.EqualTo(38));
        Assert.That(bad, Is.Empty);
    }
}
