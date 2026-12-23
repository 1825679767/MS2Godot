using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The account block manager (CBlockManager, blockmanager.cpp; CBlockChecker, blockchecker.cpp): the AdminBlock
/// packet's ops, the records per kind, the action table, the message ids and the notices and boxes. Texts are the string ids
/// with the format's fields, so no language's strings.</summary>
public class BlockBookTests
{
    static readonly long T0 = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero).ToUnixTimeSeconds();
    static readonly long T1 = new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero).ToUnixTimeSeconds();

    sealed class Rig
    {
        public readonly BlockBook Book;
        public readonly List<string> Notices = new();
        public readonly List<MessageBoxData> Boxes = new();
        public long Now = T0 + 10;
        public bool Kr;

        public Rig()
        {
            Book = new BlockBook
            {
                ServerNow = () => Now, ZoneOffset = () => 0, Notice = Notices.Add, ShowBox = Boxes.Add, RegionKr = () => Kr,
                Common = id => id switch
                {
                    0x432 or 0x438 => "#" + id.ToString("x") + " {0}/{1}/{2} {3}:{4}:{5}",
                    0x437 or 0x43c or 0x43e => "#" + id.ToString("x") + " {0}/{1}/{2} {3}:{4}:{5} - {6}/{7}/{8} {9}:{10}:{11} {12}",
                    0x450 => "{0}/{1}/{2} {3}:{4}:{5} - {6}/{7}/{8} {9}:{10}:{11}",
                    0x435 or 0x43a => "#" + id.ToString("x") + " {0}",
                    _ => "#" + id.ToString("x"),
                },
                CommonByKey = k => k + " {0}|{1}",
            };
        }
    }

    /// <summary>The account blocks come with the login, before a HUD shows the notices: they show once, with the HUD's strings,
    /// when it does; the blocks themselves count at once.</summary>
    [Test]
    public void NoticesBeforeTheChatLogIsThereShowWithIt()
    {
        var r = new Rig();
        var strings = r.Book.Common;
        r.Book.Notice = null;
        r.Book.Common = _ => null;
        r.Book.Apply(new AdminBlockPacket.Blocks(new[] { Block(1, 2), Block(2, 4), Block(3, 10) }));
        Assert.That(r.Book.FindBlockedAction(33), Is.Not.Null);
        r.Book.ShowHeldNotices();
        r.Book.Common = strings;
        r.Book.Notice = r.Notices.Add;
        r.Book.ShowHeldNotices();
        r.Book.ShowHeldNotices();
        Assert.That(r.Notices, Is.EqualTo(new[] { "#434", "#439", "s_admin_block_cash_out 3|5" }));
    }

    static AccountBlock Block(long id, int kind, string reason = "r") => new(id, kind, 0, reason, T0, T1);

    /// <summary>The client's sets (IsBlockedAction @0x1401ca7a0's switch), restated per kind.</summary>
    static readonly Dictionary<int, int[]> ClientSets = new()
    {
        [1] = new[] { 1 }, [9] = new[] { 1 },
        [2] = new[] { 2, 3, 4, 5, 8, 9, 10, 11, 13, 14, 15, 16, 33 },
        [3] = new[] { 7, 8 },
        [4] = new[] { 3, 4, 5, 8, 9, 10, 11, 13, 14, 15, 16, 33 },
        [5] = new[] { 20, 32, 33, 34, 35, 37, 38, 39, 40 },
        [6] = new[] { 2 }, [7] = new[] { 11 },
        [8] = new[] { 17, 18, 19, 20, 30, 31, 32, 33, 34, 35, 37, 38 },
        [10] = new[] { 6, 20, 32, 34, 36, 37, 39 },
    };

    static int ClientMessageId(int type, int action)
    {
        if (type == 2) return action == 2 ? 0x433 : 0x432;
        if (type is 4) return 0x432;
        if (type is 8) return 0x452;
        var plain = new Dictionary<int, int>
        {
            [1] = 1089, [2] = 1090, [3] = 1094, [4] = 1093, [5] = 1091, [33] = 1092, [7] = 1095, [8] = 1096, [9] = 1097,
            [10] = 1098, [11] = 1099, [13] = 1100, [14] = 1101, [15] = 1102, [16] = 1103,
        };
        if (plain.TryGetValue(action, out int id)) return id;
        return action is 20 or 32 or 34 or 35 or 37 or 38 or 39 or 40 ? 0x451 : 0x453;
    }

    [Test]
    public void EveryKindAndActionMatchesTheClientTables()
    {
        // whole list: kinds -1..11 x actions -1..44 (the bit set holds 43 actions; a kind outside 1..10 blocks nothing)
        int pairs = 0, blocked = 0, wrong = 0;
        for (int type = -1; type <= 11; type++)
        for (int action = -1; action <= 44; action++)
        {
            pairs++;
            bool want = ClientSets.TryGetValue(type, out var set) && set.Contains(action);
            bool got = BlockBook.IsBlockedAction(type, action);
            if (got) blocked++;
            if (got != want || BlockBook.MessageId(type, action) != ClientMessageId(type, action))
            {
                wrong++;
                TestContext.Progress.WriteLine($"mismatch kind {type} action {action}: {got} {BlockBook.MessageId(type, action):x}");
            }
        }
        TestContext.Progress.WriteLine($"block table: {pairs} (kind, action) pairs, {blocked} blocked, {wrong} mismatched");
        Assert.That((pairs, blocked, wrong), Is.EqualTo((13 * 46, 59, 0)));
    }

    static ByteReader Reader(Action<ByteWriter> body)
    {
        var w = new ByteWriter();
        body(w);
        return new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray());
    }

    static void WriteBlock(ByteWriter w, long id, int kind, string reason, long start, long expiry)
    {
        w.WriteLong(id); w.WriteInt(kind); w.WriteLong(77); w.WriteUnicodeString(reason); w.WriteLong(start); w.WriteLong(expiry);
    }

    [Test]
    public void ThePacketOpsDecodeAsTheClientReadsThem()
    {
        // OnBlockPacket (blockmanager.cpp:85): u8 op; 0 = i32 n + n AccountBlockInfo; 1 = i64 id; 2 = (int) i64 id, i32, i64, i32
        var blocks = AdminBlockPacket.Read(Reader(w =>
        {
            w.WriteByte(0); w.WriteInt(2);
            WriteBlock(w, 5, 2, "spam", T0, T1);
            WriteBlock(w, 6, 10, "", T0, T1);
        }));
        Assert.That(blocks, Is.InstanceOf<AdminBlockPacket.Blocks>());
        var r = ((AdminBlockPacket.Blocks) blocks).Records;
        Assert.That(r, Is.EqualTo(new[] { new AccountBlock(5, 2, 77, "spam", T0, T1), new AccountBlock(6, 10, 77, "", T0, T1) }));
        Assert.That(r[0].ToString(), Does.Not.Contain("spam"), "the log text leaves the reason out");

        var none = AdminBlockPacket.Read(Reader(w => { w.WriteByte(0); w.WriteInt(-3); }));
        Assert.That(((AdminBlockPacket.Blocks) none).Records, Is.Empty, "a count below 1 reads none");

        Assert.That(AdminBlockPacket.Read(Reader(w => { w.WriteByte(1); w.WriteLong(0x1_0000_0005); })),
            Is.EqualTo(new AdminBlockPacket.Removed(0x1_0000_0005)));
        Assert.That(AdminBlockPacket.Read(Reader(w => { w.WriteByte(2); w.WriteLong(0x1_0000_0005); w.WriteInt(2); w.WriteLong(T1); w.WriteInt(-3); })),
            Is.EqualTo(new AdminBlockPacket.Expiry(5, 2, T1, -3)), "the id is kept as an i32");
        Assert.That(AdminBlockPacket.Read(Reader(w => w.WriteByte(9))), Is.EqualTo(new AdminBlockPacket.Other(9)));
    }

    [Test]
    public void TheBlocksOpKeepsOneRecordPerKindAndTellsKinds2And4And10()
    {
        // op 0: Set each, then kind 2 -> notice 0x434, 4 -> 0x439, 10 -> s_admin_block_cash_out with the month and day after
        // the expiry (AddDays(1)); other kinds say nothing; a kind outside 1..10 is not kept
        var g = new Rig();
        g.Book.Apply(new AdminBlockPacket.Blocks(new[] { Block(1, 2), Block(2, 4), Block(3, 10), Block(4, 3), Block(5, 11), Block(6, 0) }));
        Assert.That(g.Notices, Is.EqualTo(new[] { "#434", "#439", "s_admin_block_cash_out 3|5" }));
        Assert.That(Enumerable.Range(0, 12).Select(k => g.Book.Record(k)?.Id ?? 0), Is.EqualTo(new long[] { 0, 0, 1, 4, 2, 0, 0, 0, 0, 0, 3, 0 }));

        g.Book.Apply(new AdminBlockPacket.Blocks(new[] { Block(9, 2) }));
        Assert.That(g.Book.Record(2).Id, Is.EqualTo(9), "a second block of a kind replaces the first");
    }

    [Test]
    public void ExpiryAndRemoveFollowTheChecker()
    {
        var g = new Rig();
        g.Book.Apply(new AdminBlockPacket.Blocks(new[] { Block(1, 2), Block(2, 4) }));
        g.Notices.Clear();

        // op 2: a live block takes the new expiry; delta < 0 tells type 2 (0x435) / 4 (0x43a) the days taken off
        g.Book.Apply(new AdminBlockPacket.Expiry(1, 2, T1 + 100, -2));
        g.Book.Apply(new AdminBlockPacket.Expiry(2, 4, T1 + 200, -1));
        g.Book.Apply(new AdminBlockPacket.Expiry(2, 4, T1 + 300, 5));
        g.Book.Apply(new AdminBlockPacket.Expiry(2, 3, T1 + 400, -1));
        Assert.That(g.Notices, Is.EqualTo(new[] { "#435 2", "#43a 1" }));
        Assert.That((g.Book.Record(2).Expiry, g.Book.Record(4).Expiry), Is.EqualTo((T1 + 100, T1 + 400)));

        // the server clock past the expiry: FindBlockedAction finds nothing and SetExpiry leaves the expired record
        Assert.That(g.Book.FindBlockedAction(2)?.Id, Is.EqualTo(1));
        g.Now = T1 + 101;
        Assert.That(g.Book.FindBlockedAction(2), Is.Null);
        Assert.That(g.Book.FindBlockedAction(3)?.Id, Is.EqualTo(2), "kind 4 still blocks action 3");
        g.Book.SetExpiry(1, T1 + 999);
        Assert.That(g.Book.Record(2).Expiry, Is.EqualTo(T1 + 100), "an expired block keeps its expiry");
        Assert.That((g.Book.BlockedMessage(2), g.Book.Blocked(2), g.Boxes.Count), Is.EqualTo(((string) null, false, 0)));

        // op 1 removes expired or not
        g.Book.Apply(new AdminBlockPacket.Removed(1));
        g.Book.Apply(new AdminBlockPacket.Removed(2));
        Assert.That((g.Book.Record(2), g.Book.Record(4)), Is.EqualTo(((AccountBlock) null, (AccountBlock) null)));
        g.Book.Apply(new AdminBlockPacket.Blocks(new[] { Block(3, 7) }));
        g.Book.Clear();
        Assert.That(g.Book.FindBlockedAction(11), Is.Null);
    }

    [Test]
    public void TheNoticeOfEachKindIsTheClientsBox()
    {
        // ShowBlockNotice (blockmanager.cpp:175): 2 / 4 dated 0x10 boxes, 5 the KR "externalBlock" box or a dated one,
        // any other kind the plain box of GetBlockActionMessage (0x432 / 0x438 with the expiry's parts)
        var g = new Rig();
        g.Book.Apply(new AdminBlockPacket.Blocks(new[] { Block(1, 2, "spam"), Block(2, 5, "trade"), Block(3, 3) }));

        Assert.That(g.Book.Blocked(2), Is.True);
        var b = g.Boxes[^1];
        Assert.That((b.Type, b.Title, b.Msg), Is.EqualTo((0x10, "#436", "#437 2026/1/2 3:4:5 - 2026/3/4 5:6:7 spam")));

        Assert.That(g.Book.Blocked(40), Is.True);
        b = g.Boxes[^1];
        Assert.That((b.Type, b.Title, b.Msg), Is.EqualTo((0x10, "#43d", "#43e 2026/1/2 3:4:5 - 2026/3/4 5:6:7 trade")));
        g.Kr = true;
        Assert.That(g.Book.Blocked(40), Is.True);
        b = g.Boxes[^1];
        Assert.That((b.Type, b.Title, b.Msg, b.Extra, string.Join(",", b.Args)), Is.EqualTo((1, "#43f", "#440", "externalBlock", "block_transfer")));

        Assert.That(g.Book.Blocked(7), Is.True);
        b = g.Boxes[^1];
        Assert.That((b.Type, b.Msg), Is.EqualTo((0, "#447")), "kind 3: the plain box of action 7's id (1095)");
        Assert.That(g.Book.BlockedBox(13), Is.True);
        Assert.That(g.Boxes[^1].Msg, Is.EqualTo("#432 2026/3/4 5:6:7"), "kind 2, action 13: 0x432 with the expiry");
        Assert.That(g.Book.BlockedMessage(2), Is.EqualTo("#433"));
        Assert.That(g.Book.Blocked(1), Is.False);
        Assert.That(g.Boxes, Has.Count.EqualTo(5));

        Assert.That(g.Book.SpanText(g.Book.Record(2)), Is.EqualTo("2026/1/2 3:4:5 - 2026/3/4 5:6:7"));
        Assert.That(g.Book.BlockedSpanLine(3), Is.EqualTo("#4462026/1/2 3:4:5 - 2026/3/4 5:6:7"), "0x446 + FUN_140a2fcd0");
        Assert.That(g.Book.BlockedSpanLine(1), Is.Null);
    }

    [Test]
    public void TheUploadBlockShowsTheBoxThenTheResultLine()
    {
        // CUgcManager: OpenProfileUpload (:734) shows FUN_140a30ad0 and stops; ShowUploadResult (:1332) on 0x7a adds the
        // 0x446 + span chat line
        var g = new Rig();
        g.Book.Apply(new AdminBlockPacket.Blocks(new[] { Block(1, 3) }));
        var lines = new List<string>();
        var m = new UgcManager(null, null)
        {
            ActionBlocked = a => g.Book.FindBlockedAction(a) != null, BlockBox = a => g.Book.BlockedBox(a),
            BlockSpanLine = g.Book.BlockedSpanLine, ChatLine = lines.Add, Mode = () => 0,
        };
        m.OpenGuildMarkUpload();
        Assert.That((g.Boxes.Count, g.Boxes[0].Msg), Is.EqualTo((1, "#448")), "kind 3 blocks action 8 (1096)");
        m.OpenProfileUpload();
        Assert.That((g.Boxes.Count, m.Current?.Kind), Is.EqualTo((1, (int?) UgcManager.ProfileKind)), "kind 3 does not block action 3");
        m.ShowUploadResult(0x7a);
        Assert.That(lines, Is.Empty, "0x7a with no block on action 3: no line");

        // the server refuses with 0x7a while a kind 2 block holds action 3: the 0x446 line with the span
        m.OpenProfileUpload();
        Assert.That(m.Current, Is.Not.Null);
        g.Book.Apply(new AdminBlockPacket.Blocks(new[] { Block(2, 2) }));
        g.Notices.Clear();
        m.ShowUploadResult(0x7a);
        Assert.That(lines, Is.EqualTo(new[] { "#4462026/1/2 3:4:5 - 2026/3/4 5:6:7" }));
        m.OpenProfileUpload();
        Assert.That((g.Boxes.Count, g.Boxes[^1].Msg), Is.EqualTo((2, "#432 2026/3/4 5:6:7")), "kind 2, action 3: 0x432 + expiry");
    }
}
