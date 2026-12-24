using System.Text;
using Ms2.Net.Packets;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Byte-level request/response codec and cache tests for <see cref="GameRankingClient"/> and <see cref="GameRankingCodec"/>
/// (client/ms2/gamerankingcli.cpp and client/ms2/soapclient.cpp:176-241).
/// </summary>
public class GameRankingClientTests
{
    static void WriteWide(BinaryWriter w, string s)
    {
        byte[] bytes = Encoding.Unicode.GetBytes(s ?? "");
        w.Write(bytes.Length);
        w.Write(bytes);
    }

    static byte[] BuildReply(int type, int result, string date, Action<BinaryWriter> body)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(type);
        w.Write(result);
        WriteWide(w, date);
        body(w);
        w.Flush();
        return ms.ToArray();
    }

    /// <summary>CSoapClient::RequestGameRanking (soapclient.cpp:189-199): exact 44-byte header + UTF-16LE search bytes.</summary>
    [Test]
    public void RequestBodyMatchesClientByteLayout()
    {
        var p = new GameRankingParam
        {
            Key = new GameRankingKey(0x22, 10, 285),
            UserType = 1,
            AccountId = 7,
            CharacterId = 1001,
            TargetId = 2002,
            Search = "Abc",
        };
        byte[] body = GameRankingCodec.WriteRequest(p);
        Assert.That(body.Length, Is.EqualTo(44 + 6));
        using var r = new BinaryReader(new MemoryStream(body));
        Assert.That(r.ReadInt32(), Is.EqualTo(0x22));
        Assert.That(r.ReadInt32(), Is.EqualTo(1));
        Assert.That(r.ReadInt64(), Is.EqualTo(7L));
        Assert.That(r.ReadInt64(), Is.EqualTo(1001L));
        Assert.That(r.ReadInt64(), Is.EqualTo(2002L));
        Assert.That(r.ReadInt32(), Is.EqualTo(10));
        Assert.That(r.ReadInt32(), Is.EqualTo(285));
        int byteLen = r.ReadInt32();
        Assert.That(byteLen, Is.EqualTo(6));
        Assert.That(Encoding.Unicode.GetString(r.ReadBytes(byteLen)), Is.EqualTo("Abc"));
    }

    /// <summary>InflateBuffer (soapclient.cpp:226,437): round-trips zlib payloads and rejects empty or corrupt input.</summary>
    [Test]
    public void ZlibInflateRoundTripsAndRejectsEmptyOrCorrupt()
    {
        byte[] raw = BuildReply(0x16, 0, "2026-12-06 12:30:00", w => w.Write(42));
        byte[] compressed = GameRankingCodec.Deflate(raw);
        Assert.That(GameRankingCodec.Inflate(compressed), Is.EqualTo(raw));
        Assert.That(GameRankingCodec.Inflate(GameRankingCodec.Deflate(Array.Empty<byte>())), Is.Null);
        Assert.That(GameRankingCodec.Inflate(new byte[] { 0x00, 0x01, 0x02 }), Is.Null);
        Assert.That(GameRankingCodec.Inflate(null), Is.Null);
    }

    /// <summary>Every ranking board item reader matches gamerankingcli.cpp:956-1508 and converts into GameRankingRow.</summary>
    [Test]
    public void ParsesEveryBoardAndPersonalResponseType()
    {
        const string ts = "2026-12-06 15:20:30";
        const long zone = 0;

        // Personal MyRank (0x16 UserTrophy personal)
        var myRank = GameRankingCodec.ParseResponse(0x16, BuildReply(0x16, 0, ts, w => w.Write(7)), zone);
        Assert.That(myRank, Is.Not.Null);
        Assert.That(myRank.IsPersonal, Is.True);
        Assert.That(myRank.IsPercent, Is.False);
        Assert.That(myRank.Rank, Is.EqualTo(7));

        // Personal MyRankPercent (0xb5 WorldChampion personal, kind 2 = percent)
        var myPct = GameRankingCodec.ParseResponse(0xb5, BuildReply(0xb5, 0, ts, w => { w.Write(2); w.Write(-15); }), zone);
        Assert.That(myPct, Is.Not.Null);
        Assert.That(myPct.IsPercent, Is.True);
        Assert.That(myPct.Rank, Is.EqualTo(-15));

        // GuildTrophy (0x0e)
        var gt = GameRankingCodec.ParseResponse(0x0e, BuildReply(0x0e, 0, ts, w =>
        {
            w.Write(1);
            w.Write(1); w.Write(500L); WriteWide(w, "Knights"); WriteWide(w, "guild/emblem.png"); WriteWide(w, "Alice");
            w.Write(900); w.Write(300); w.Write(400); w.Write(200);
        }), zone);
        var gtRow = GameRankingCodec.Convert(0x0e, gt.GetPage(1).GetItem(1));
        Assert.That((gtRow.Category, gtRow.Rank, gtRow.GuildId, gtRow.GuildName, gtRow.GuildLeaderName, gtRow.Point, gtRow.Image),
            Is.EqualTo((1, 1, 500L, "Knights", "Alice", 900L, "guild/emblem.png")));

        // UserTrophy (0x18)
        var ut = GameRankingCodec.ParseResponse(0x18, BuildReply(0x18, 1, ts, w =>
        {
            w.Write(1);
            w.Write(1); w.Write(101L); WriteWide(w, "Hero"); WriteWide(w, "data/profiles/avatar/101/a.png");
            w.Write(1234); w.Write(500); w.Write(400); w.Write(334);
        }), zone);
        var utRow = GameRankingCodec.Convert(0x18, ut.GetPage(1).GetItem(1));
        Assert.That((utRow.Category, utRow.Rank, utRow.CharacterId, utRow.Name, utRow.Point),
            Is.EqualTo((2, 1, 101L, "Hero", 1234L)));

        // DarkStream (0x21)
        var ds = GameRankingCodec.ParseResponse(0x21, BuildReply(0x21, 0, ts, w =>
        {
            w.Write(1);
            w.Write(1); w.Write(102L); WriteWide(w, "Runner"); WriteWide(w, "");
            w.Write(10); w.Write(50); w.Write(850000); WriteWide(w, ts);
        }), zone);
        var dsRow = GameRankingCodec.Convert(0x21, ds.GetPage(1).GetItem(1), formatTime: _ => "2026/12/06 15:20:30");
        Assert.That((dsRow.Category, dsRow.Point, dsRow.Date), Is.EqualTo((3, 850000L, "2026/12/06 15:20:30")));

        // UserPvp (0x2b)
        var up = GameRankingCodec.ParseResponse(0x2b, BuildReply(0x2b, 0, ts, w =>
        {
            w.Write(1);
            w.Write(1); w.Write(103L); WriteWide(w, "Duelist"); WriteWide(w, "");
            w.Write(1650); w.Write(1700);
        }), zone);
        var upRow = GameRankingCodec.Convert(0x2b, up.GetPage(1).GetItem(1));
        Assert.That((upRow.Category, upRow.Point, upRow.Name), Is.EqualTo((4, 1650L, "Duelist")));

        // GuildPvp (0x35)
        var gp = GameRankingCodec.ParseResponse(0x35, BuildReply(0x35, 0, ts, w =>
        {
            w.Write(1);
            w.Write(1); w.Write(501L); WriteWide(w, "Champions"); WriteWide(w, ""); WriteWide(w, "Bob");
            w.Write(2100); w.Write(5);
        }), zone);
        var gpRow = GameRankingCodec.Convert(0x35, gp.GetPage(1).GetItem(1), pvpGradeName: g => "Grade" + g);
        Assert.That((gpRow.Category, gpRow.Point, gpRow.PvpGradeName), Is.EqualTo((5, 2100L, "Grade5")));

        // UgcMapCommendation (0x3f)
        var ugc = GameRankingCodec.ParseResponse(0x3f, BuildReply(0x3f, 0, ts, w =>
        {
            w.Write(1);
            w.Write(1); w.Write(104L); WriteWide(w, "Builder"); WriteWide(w, "");
            w.Write(88); w.Write(0); w.Write(9001L); WriteWide(w, "Cozy House");
        }), zone);
        var ugcRow = GameRankingCodec.Convert(0x3f, ugc.GetPage(1).GetItem(1));
        Assert.That((ugcRow.Category, ugcRow.Point, ugcRow.AccountId, ugcRow.HomeName),
            Is.EqualTo((6, 88L, 9001L, "Cozy House")));

        // BossKillCount (0x48)
        var bkc = GameRankingCodec.ParseResponse(0x48, BuildReply(0x48, 0, ts, w =>
        {
            w.Write(1);
            w.Write(1); w.Write(105L); WriteWide(w, "Slayer"); WriteWide(w, "");
            w.Write(23200007); w.Write(14); w.Write(0);
        }), zone);
        var bkcRow = GameRankingCodec.Convert(0x48, bkc.GetPage(1).GetItem(1));
        Assert.That((bkcRow.Category, bkcRow.Point), Is.EqualTo((7, 14L)));

        // BossKillRecord (0x51)
        var bkr = GameRankingCodec.ParseResponse(0x51, BuildReply(0x51, 0, ts, w =>
        {
            w.Write(1);
            w.Write(1); w.Write(1L); w.Write(202L); w.Write(23200007); w.Write(135); WriteWide(w, ts);
            w.Write(2);
            w.Write(201L); WriteWide(w, "MemberOne"); WriteWide(w, ""); w.Write(60); w.Write(10);
            w.Write(202L); WriteWide(w, "LeaderTwo"); WriteWide(w, ""); w.Write(70); w.Write(20);
        }), zone);
        var bkrRow = GameRankingCodec.Convert(0x51, bkr.GetPage(1).GetItem(1), formatAttackTime: (m, s) => $"{m}m {s}s");
        Assert.That((bkrRow.Category, bkrRow.PartyLeaderName, bkrRow.AttackTime, bkrRow.Members[0].Name, bkrRow.Members[1].Name),
            Is.EqualTo((7, "LeaderTwo", "2m 15s", "MemberOne", "LeaderTwo")));

        // Arcade (0x67)
        var arc = GameRankingCodec.ParseResponse(0x67, BuildReply(0x67, 0, ts, w =>
        {
            w.Write(1);
            w.Write(1); w.Write(106L); WriteWide(w, "Gamer"); WriteWide(w, "");
            w.Write(1); w.Write(4); w.Write(10); w.Write(50); w.Write(9999); WriteWide(w, ts);
        }), zone);
        var arcRow = GameRankingCodec.Convert(0x67, arc.GetPage(1).GetItem(1));
        Assert.That((arcRow.Category, arcRow.Point, arcRow.Name), Is.EqualTo((10, 9999L, "Gamer")));

        // BossDamageCount (0x70), BossDamageDate (0x79), BossDamageAmount (0x84)
        var bdc = GameRankingCodec.ParseResponse(0x70, BuildReply(0x70, 0, ts, w =>
        {
            w.Write(1); w.Write(1); w.Write(107L); WriteWide(w, "Wb"); WriteWide(w, ""); w.Write(1); w.Write(9); w.Write(0);
        }), zone);
        Assert.That(GameRankingCodec.Convert(0x70, bdc.GetPage(1).GetItem(1)).Point, Is.EqualTo(9L));

        var bdd = GameRankingCodec.ParseResponse(0x79, BuildReply(0x79, 0, ts, w =>
        {
            w.Write(1); w.Write(1); w.Write(1L); w.Write(301L); w.Write(1); w.Write(5000000L); WriteWide(w, ts);
            w.Write(1); w.Write(301L); WriteWide(w, "WbLead"); WriteWide(w, ""); w.Write(70); w.Write(30);
        }), zone);
        var bddRow = GameRankingCodec.Convert(0x79, bdd.GetPage(1).GetItem(1));
        Assert.That((bddRow.Category, bddRow.Point, bddRow.PartyLeaderName), Is.EqualTo((0xb, 5000000L, "WbLead")));

        var bda = GameRankingCodec.ParseResponse(0x84, BuildReply(0x84, 0, ts, w =>
        {
            w.Write(1); w.Write(1); w.Write(1L); w.Write(302L); w.Write(0L); w.Write(1); w.Write(0L); w.Write(0L);
            w.Write(9876543L); w.Write(0L); w.Write(55); WriteWide(w, ts);
            w.Write(1); w.Write(302L); WriteWide(w, "DmgLead"); WriteWide(w, "p.png"); w.Write(70); w.Write(40);
        }), zone);
        var bdaRow = GameRankingCodec.Convert(0x84, bda.GetPage(1).GetItem(1));
        Assert.That((bdaRow.Category, bdaRow.Point, bdaRow.RankPoint, bdaRow.Image), Is.EqualTo((0xb, 9876543L, 55, "p.png")));

        // BossRumbleCount (0x8e) and BossRumbleRecord (0x97)
        var brc = GameRankingCodec.ParseResponse(0x8e, BuildReply(0x8e, 0, ts, w =>
        {
            w.Write(1); w.Write(1); w.Write(108L); WriteWide(w, "Rumble"); WriteWide(w, ""); w.Write(1); w.Write(3); w.Write(0);
        }), zone);
        Assert.That(GameRankingCodec.Convert(0x8e, brc.GetPage(1).GetItem(1)).Point, Is.EqualTo(3L));

        var brr = GameRankingCodec.ParseResponse(0x97, BuildReply(0x97, 0, ts, w =>
        {
            w.Write(1); w.Write(1); w.Write(1L); w.Write(401L); WriteWide(w, "Solo"); WriteWide(w, "s.png");
            w.Write(65); w.Write(50); w.Write(1); w.Write(75); WriteWide(w, ts);
        }), zone);
        var brrRow = GameRankingCodec.Convert(0x97, brr.GetPage(1).GetItem(1), formatAttackTime: (m, s) => $"{m}:{s:00}");
        Assert.That((brrRow.Category, brrRow.PartyLeaderName, brrRow.AttackTime, brrRow.Members[0].Job, brrRow.Members[0].Level),
            Is.EqualTo((0xc, "Solo", "1:15", 50, 65)));

        // Survival (0xad)
        var sv = GameRankingCodec.ParseResponse(0xad, BuildReply(0xad, 0, ts, w =>
        {
            w.Write(1); w.Write(1); w.Write(109L); WriteWide(w, "Surv"); WriteWide(w, "");
            w.Write(4); w.Write(0L); w.Write(1450); w.Write(0); w.Write(12); w.Write(0); w.Write(0); w.Write(0L); WriteWide(w, ts);
        }), zone);
        var svRow = GameRankingCodec.Convert(0xad, sv.GetPage(1).GetItem(1), pvpGradeName: g => "G" + g, formatLastPlayed: t => "last " + (t != 0));
        Assert.That((svRow.Category, svRow.Point, svRow.PvpGradeName), Is.EqualTo((0xd, 1450L, "G4")));
        Assert.That((svRow.Wins, svRow.LastPlayed), Is.EqualTo((12, "last True")));

        // WorldChampion (0xb7)
        var wc = GameRankingCodec.ParseResponse(0xb7, BuildReply(0xb7, 0, ts, w =>
        {
            w.Write(1); w.Write(1); w.Write(110L); WriteWide(w, "Champ"); WriteWide(w, "");
            w.Write(0); w.Write(0L); w.Write(77777L); WriteWide(w, ts); WriteWide(w, ts);
        }), zone);
        Assert.That(GameRankingCodec.Convert(0xb7, wc.GetPage(1).GetItem(1)).Point, Is.EqualTo(77777L));

        // BossColosseum (0xcb)
        var col = GameRankingCodec.ParseResponse(0xcb, BuildReply(0xcb, 0, ts, w =>
        {
            w.Write(1); w.Write(1); w.Write(111L); WriteWide(w, "Gladiator"); WriteWide(w, "");
            w.Write(0); w.Write(0); w.Write(0L); w.Write(15); w.Write(185); w.Write(0); WriteWide(w, ts); WriteWide(w, ts);
        }), zone);
        var colRow = GameRankingCodec.Convert(0xcb, col.GetPage(1).GetItem(1), formatAttackTime: (m, s) => $"{m}:{s:00}");
        Assert.That((colRow.Category, colRow.Point, colRow.AttackTime), Is.EqualTo((0x10, 15L, "3:05")));

        // Mismatched type header or truncated buffer returns null
        Assert.That(GameRankingCodec.ParseResponse(0x18, BuildReply(0x0e, 0, ts, w => w.Write(0)), zone), Is.Null);
        Assert.That(GameRankingCodec.ParseResponse(0x18, new byte[8], zone), Is.Null);
    }

    /// <summary>BuildKey, BuildMyRankKey, RankingDay (02:00 rollover), YearMonthMinus, and OwnerId match gamerankingcli.cpp.</summary>
    [Test]
    public void BuildKeyDateRolloverAndOwnerIdMatchClient()
    {
        // 2026-01-05 01:30:00 UTC -> before 02:00, ranking day is 20260104; 1 month before is 202512.
        long before2 = new DateTimeOffset(2026, 1, 5, 1, 30, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        long after2 = new DateTimeOffset(2026, 1, 5, 2, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        Assert.That(GameRankingClient.RankingDay(before2, 0), Is.EqualTo(20260104));
        Assert.That(GameRankingClient.RankingDay(after2, 0), Is.EqualTo(20260105));
        Assert.That(GameRankingClient.YearMonthMinus(before2, 0, 1), Is.EqualTo(202512));

        long now = after2;
        long guildId = 0;
        var cli = new GameRankingClient
        {
            Now = () => now,
            ZoneOffset = () => 0,
            User = () => (1, 55L, 99L),
            GuildId = () => guildId,
        };
        Assert.That(cli.BuildKey(1, 0, 0, 0), Is.EqualTo(new GameRankingKey(0x0e, 0, 20260105)));
        Assert.That(cli.BuildMyRankKey(1, 0, 0, 0), Is.EqualTo(new GameRankingKey(0x0c, 0, 20260105)));
        Assert.That(cli.BuildKey(2, 0, 0, 0), Is.EqualTo(new GameRankingKey(0x18, 0, 20260105)));
        Assert.That(cli.BuildKey(3, 10, 0, 5), Is.EqualTo(new GameRankingKey(0x21, 10, 0)));
        Assert.That(cli.BuildKey(3, 10, 1, 5), Is.EqualTo(new GameRankingKey(0x22, 10, 5)));
        Assert.That(cli.BuildKey(6, 0, 1, 0), Is.EqualTo(new GameRankingKey(0x40, 0, 202512)));
        Assert.That(cli.BuildKey(10, 2, 0, 4), Is.EqualTo(new GameRankingKey(0x67, 2, 4)));
        Assert.That(cli.BuildKey(0xe, 10, 1, 0), Is.EqualTo(new GameRankingKey(0xb7, 0, 0)));
        Assert.That(cli.BuildMyRankKey(7, 23200007, 1, 0), Is.EqualTo(new GameRankingKey(0, 23200007, 0)));

        Assert.That(cli.OwnerId(1), Is.EqualTo(0L));
        guildId = 777L;
        Assert.That(cli.OwnerId(1), Is.EqualTo(777L));
        Assert.That(cli.OwnerId(5), Is.EqualTo(777L));
        Assert.That(cli.OwnerId(6), Is.EqualTo(55L));
        Assert.That(cli.OwnerId(2), Is.EqualTo(99L));
        Assert.That(cli.OwnerId(0xd), Is.EqualTo(99L));

        // the global client: board 0xd by the account, the others as before
        cli.IsGms2 = () => true;
        Assert.That(Enumerable.Range(0, 0x12).Where(b => cli.OwnerId(b) == 55L), Is.EqualTo(new[] { 6, 0xd }));
        Assert.That((cli.OwnerId(1), cli.OwnerId(5), cli.OwnerId(2), cli.OwnerId(0xe)), Is.EqualTo((777L, 777L, 99L, 99L)));
    }

    /// <summary>Request dedup, ReceiveWeb caching, pagination, search negative caching, OnPacket lifetimes, and Update delivery.</summary>
    [Test]
    public void RequestCachePaginationSearchAndLifetimesWorkEndToEnd()
    {
        long now = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        var pendingCallbacks = new List<(byte[] Body, Action<int, byte[]> Done)>();
        var cli = new GameRankingClient
        {
            Now = () => now,
            ZoneOffset = () => 0,
            User = () => (1, 10L, 20L),
            PostWeb = (b, cb) => pendingCallbacks.Add((b, cb)),
        };

        // InGameRank packet mode 0x1f sets lifetimes
        cli.OnPacket(new InGameRankAnswer(0x1f, true, 30, 5));
        Assert.That((cli.PersonalLifetimeSeconds, cli.BoardLifetimeMinutes), Is.EqualTo((30, 5)));

        // Deduplicate in-flight request for the same key
        var key = cli.BuildKey(2, 0, 0, 0);
        Assert.That(cli.Request(cli.NewParam(key)), Is.True);
        Assert.That(cli.Request(cli.NewParam(key)), Is.False, "second request while first is in flight is dropped");
        Assert.That(pendingCallbacks, Has.Count.EqualTo(1));

        // Deliver 12 UserTrophy rows
        byte[] reply = GameRankingCodec.Deflate(BuildReply(0x18, 0, "2026-12-06 12:00:00", w =>
        {
            w.Write(12);
            for (int i = 1; i <= 12; i++)
            {
                w.Write(i); w.Write(100L + i); WriteWide(w, "Player" + i); WriteWide(w, "");
                w.Write(1000 - i); w.Write(0); w.Write(0); w.Write(0);
            }
        }));
        GameRankingPage delivered = null;
        cli.RowsArrived += p => delivered = p;
        pendingCallbacks[0].Done(0, reply);
        Assert.That(cli.HasPending, Is.True);
        cli.Update();
        Assert.That(delivered, Is.Not.Null);
        Assert.That(delivered.Total, Is.EqualTo(12));

        // Page 1 has 10 rows, page 2 has 2 rows
        var page1 = new List<GameRankingRow>();
        var page2 = new List<GameRankingRow>();
        Assert.That(cli.Read(key, 1, page1, "", true), Is.True);
        Assert.That(cli.Read(key, 2, page2, "", true), Is.True);
        Assert.That(page1, Has.Count.EqualTo(10));
        Assert.That(page2, Has.Count.EqualTo(2));
        Assert.That(page2[0].Rank, Is.EqualTo(11));
        Assert.That(cli.GetData(key, 12, true)?.Name, Is.EqualTo("Player12"));

        // Search hit from cache sets pendingSearch
        GameRankingPage searchDelivered = null;
        cli.SearchArrived += p => searchDelivered = p;
        Assert.That(cli.Search(key, "Player5", true), Is.Not.Null);
        cli.Update();
        Assert.That(searchDelivered?.GetFirstItem()?.Rank, Is.EqualTo(5));

        // Search miss triggers web request; empty server reply merges rank-0 sentinel
        Assert.That(cli.Search(key, "Nobody", true), Is.Null);
        Assert.That(cli.Request(cli.NewParam(key, search: "Nobody")), Is.True);
        byte[] emptyReply = GameRankingCodec.Deflate(BuildReply(0x18, 0, "2026-12-06 12:00:00", w => w.Write(0)));
        pendingCallbacks[^1].Done(0, emptyReply);
        searchDelivered = null;
        cli.Update();
        Assert.That(searchDelivered, Is.Not.Null);
        Assert.That(searchDelivered.GetFirstItem()?.Rank, Is.EqualTo(0));
        // Repeated miss now hits cached sentinel
        Assert.That(cli.Search(key, "Nobody", true)?.GetFirstItem()?.Rank, Is.EqualTo(0));

        // Expiry after BoardLifetimeMinutes (5 min = 300 s) for type 0x18
        now += 300;
        Assert.That(cli.Query(key, 1, true), Is.Null);
    }

    /// <summary>ClearPersonal and Clear bump generation counters and drop personal in-flight keys so stale replies cannot pollute the next character or server.</summary>
    [Test]
    public void ClearAndClearPersonalDropStaleInFlightRepliesAndAllowRetry()
    {
        long now = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        var callbacks = new List<Action<int, byte[]>>();
        var cli = new GameRankingClient
        {
            Now = () => now,
            ZoneOffset = () => 0,
            User = () => (1, 100L, 200L),
            PostWeb = (_, done) => callbacks.Add(done),
        };
        int boardCachedCount = 0;
        cli.BoardCached += _ => boardCachedCount++;

        var myKey = cli.BuildMyRankKey(2, 0, 0, 0);
        var boardKey = cli.BuildKey(2, 0, 0, 0);
        Assert.That(cli.Request(cli.NewParam(myKey, targetId: 200L)), Is.True);
        Assert.That(cli.Request(cli.NewParam(boardKey)), Is.True);
        Assert.That(callbacks, Has.Count.EqualTo(2));

        // Character leave clears personal cache and personal in-flight keys, and bumps personalGeneration
        cli.ClearPersonal();
        Assert.That(cli.Request(cli.NewParam(myKey, targetId: 300L)), Is.True, "new character's personal request must not be blocked by stale inFlight");
        Assert.That(callbacks, Has.Count.EqualTo(3));

        // Stale reply from Character A's personal request must be ignored
        byte[] charAReply = GameRankingCodec.Deflate(BuildReply(0x16, 0, "2026-12-06 12:00:00", w => w.Write(42)));
        callbacks[0](0, charAReply);
        Assert.That(cli.QueryPrevious(myKey, false), Is.Null);
        Assert.That(cli.HasPending, Is.False);

        // New reply from Character B succeeds
        byte[] charBReply = GameRankingCodec.Deflate(BuildReply(0x16, 0, "2026-12-06 12:00:00", w => w.Write(7)));
        callbacks[2](0, charBReply);
        Assert.That(cli.QueryPrevious(myKey, false)?.Rank, Is.EqualTo(7));
        cli.Update();

        // Logout / server switch clears everything and bumps generation; stale board reply from Server A must be ignored
        cli.Clear();
        byte[] serverABoard = GameRankingCodec.Deflate(BuildReply(0x18, 0, "2026-12-06 12:00:00", w =>
        {
            w.Write(1);
            w.Write(1); w.Write(101L); WriteWide(w, "ServerAPlayer"); WriteWide(w, "");
            w.Write(999); w.Write(0); w.Write(0); w.Write(0);
        }));
        callbacks[1](0, serverABoard);
        Assert.That(cli.Query(boardKey, 1, false), Is.Null);
        Assert.That(cli.HasPending, Is.False);
        cli.Update();
        Assert.That(boardCachedCount, Is.EqualTo(0));
    }

    /// <summary>Board, personal, and negative-search caches stay bounded, sweeping expired entries first and then evicting oldest-first.</summary>
    [Test]
    public void CacheAndNegativeSearchCapsEvictExpiredThenOldestEntries()
    {
        var baseTime = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
        long now = baseTime.ToUnixTimeSeconds();
        var cli = new GameRankingClient
        {
            Now = () => now,
            ZoneOffset = () => 0,
            User = () => (1, 100L, 200L),
        };

        // Insert MaxCachedBoards + 10 distinct board keys with strictly increasing response timestamps
        int totalBoards = GameRankingClient.MaxCachedBoards + 10;
        for (int i = 0; i < totalBoards; i++)
        {
            string ts = baseTime.AddSeconds(i).ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
            var key = new GameRankingKey(0x18, 0, 20260101 + i);
            byte[] reply = GameRankingCodec.Deflate(BuildReply(0x18, 0, ts, w =>
            {
                w.Write(1);
                w.Write(1); w.Write(100L + i); WriteWide(w, "BoardHero" + i); WriteWide(w, "");
                w.Write(1000 + i); w.Write(0); w.Write(0); w.Write(0);
            }));
            cli.ReceiveWeb(cli.NewParam(key), 0, reply);
        }
        Assert.That(cli.CachedBoardCount, Is.EqualTo(GameRankingClient.MaxCachedBoards));
        for (int i = 0; i < 10; i++)
            Assert.That(cli.Query(new GameRankingKey(0x18, 0, 20260101 + i), 1, false), Is.Null, $"oldest board {i} should be evicted");
        Assert.That(cli.Query(new GameRankingKey(0x18, 0, 20260101 + totalBoards - 1), 1, false)?.Total, Is.EqualTo(1));

        // Expired-first sweep: advance clock so earlier boards expire, insert one new board, verify expired ones are swept
        cli.Clear();
        for (int i = 0; i < GameRankingClient.MaxCachedBoards; i++)
        {
            // First 5 boards are 2 hours old (expired), rest are fresh
            string ts = (i < 5 ? baseTime.AddHours(-2) : baseTime.AddSeconds(i)).ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
            var key = new GameRankingKey(0x18, 0, 20260501 + i);
            byte[] reply = GameRankingCodec.Deflate(BuildReply(0x18, 0, ts, w => w.Write(0)));
            cli.ReceiveWeb(cli.NewParam(key), 0, reply);
        }
        var extraKey = new GameRankingKey(0x18, 0, 20269999);
        cli.ReceiveWeb(cli.NewParam(extraKey), 0, GameRankingCodec.Deflate(BuildReply(0x18, 0, baseTime.AddMinutes(1).ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture), w => w.Write(0))));
        Assert.That(cli.CachedBoardCount, Is.EqualTo(GameRankingClient.MaxCachedBoards - 4), "all 5 expired boards swept when adding 1 new board");
        Assert.That(cli.Query(new GameRankingKey(0x18, 0, 20260501 + 5), 1, false), Is.Not.Null, "fresh board kept");

        // Personal cache cap: MaxCachedPersonal + 10 distinct personal keys
        int totalPersonal = GameRankingClient.MaxCachedPersonal + 10;
        for (int i = 0; i < totalPersonal; i++)
        {
            string ts = baseTime.AddSeconds(i).ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
            var key = new GameRankingKey(0x16, 0, 20260101 + i);
            cli.ReceiveWeb(cli.NewParam(key, targetId: 200L), 0, GameRankingCodec.Deflate(BuildReply(0x16, 0, ts, w => w.Write(i + 1))));
        }
        Assert.That(cli.CachedPersonalCount, Is.EqualTo(GameRankingClient.MaxCachedPersonal));
        Assert.That(cli.QueryPrevious(new GameRankingKey(0x16, 0, 20260101), false), Is.Null);
        Assert.That(cli.QueryPrevious(new GameRankingKey(0x16, 0, 20260101 + totalPersonal - 1), false)?.Rank, Is.EqualTo(totalPersonal));

        // Negative search cache cap on one response: oldest negative misses evicted, positive rows preserved
        var board = GameRankingCodec.ParseResponse(0x18, BuildReply(0x18, 0, "2026-12-06 12:00:00", w =>
        {
            w.Write(2);
            w.Write(1); w.Write(1L); WriteWide(w, "RealOne"); WriteWide(w, ""); w.Write(500); w.Write(0); w.Write(0); w.Write(0);
            w.Write(2); w.Write(2L); WriteWide(w, "RealTwo"); WriteWide(w, ""); w.Write(400); w.Write(0); w.Write(0); w.Write(0);
        }), 0);
        var emptyResp = GameRankingCodec.ParseResponse(0x18, BuildReply(0x18, 0, "2026-12-06 12:00:00", w => w.Write(0)), 0);
        int totalMisses = GameRankingResponse.MaxNegativeSearches + 10;
        for (int i = 0; i < totalMisses; i++)
            board.Merge("Miss" + i, emptyResp);
        for (int i = 0; i < 10; i++)
            Assert.That(board.Search("Miss" + i), Is.Null, $"oldest negative miss {i} should be evicted");
        Assert.That(board.Search("Miss10")?.GetFirstItem()?.Rank, Is.EqualTo(0));
        Assert.That(board.Search("Miss" + (totalMisses - 1))?.GetFirstItem()?.Rank, Is.EqualTo(0));
        Assert.That(board.Search("RealOne")?.GetFirstItem()?.Rank, Is.EqualTo(1));
        Assert.That(board.Search("RealTwo")?.GetFirstItem()?.Rank, Is.EqualTo(2));
    }

    /// <summary>ResetHudBindings releases scene-captured lookup and formatting delegates so an exited HUD is not retained on LiveSession.GameRanking.</summary>
    [Test]
    public void ResetHudBindingsReleasesSceneCapturedDelegates()
    {
        var cli = new GameRankingClient();
        int sceneHits = 0;
        var sceneSentinel = new object();
        cli.RoomLookup = id => { sceneHits += sceneSentinel.GetHashCode() == 0 ? 0 : 1; return (id, 100); };
        cli.FormatTime = unix => { sceneHits += sceneSentinel.GetHashCode() == 0 ? 0 : 1; return "scene-time-" + unix; };
        cli.FormatAttackTime = (m, s) => { sceneHits += sceneSentinel.GetHashCode() == 0 ? 0 : 1; return $"{m}:{s}"; };
        cli.PvpGradeName = g => { sceneHits += sceneSentinel.GetHashCode() == 0 ? 0 : 1; return "scene-grade-" + g; };

        cli.ResetHudBindings();

        Assert.That(cli.RoomLookup, Is.Null);
        Assert.That(cli.FormatTime.Target, Is.Null);
        Assert.That(cli.FormatAttackTime.Target, Is.Null);
        Assert.That(cli.PvpGradeName.Target, Is.Null);
        Assert.That(cli.FormatAttackTime(2, 5), Is.EqualTo("2:05"));
        Assert.That(cli.PvpGradeName(3), Is.EqualTo(""));
        Assert.That(cli.FormatTime(0), Is.Not.Null);
        Assert.That(sceneHits, Is.EqualTo(0));
    }
}
