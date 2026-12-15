using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The published-project subs of Ugd (0x27-0x2D): request layouts as the server's UgdHandler reads them, and the answers.</summary>
public class UgdPublishPacketTests
{
    static byte[] Bytes(Action<ByteWriter> write)
    {
        var w = new ByteWriter();
        write(w);
        return w.Buffer.AsSpan(0, w.Length).ToArray();
    }

    static byte[] BytesOf(Ms2.Net.Wire.IOutPacket p) => Bytes(p.Write);

    static UgdReply Read(Action<ByteWriter> write) => UgdReply.Read(new ByteReader(Bytes(write)));

    static void Entry(ByteWriter w, long id, string name, bool hidden = false, bool cleared = false, byte score = 0)
    {
        w.WriteLong(id); w.WriteInt(2);
        w.WriteUnicodeString(name); w.WriteUnicodeString("A short hall"); w.WriteUnicodeString("Author");
        w.WriteInt(120); w.WriteInt(340); w.WriteInt(6); w.WriteShort(417); w.WriteInt(9); w.WriteLong(1_800_000_000);
        w.WriteBool(hidden); w.WriteBool(cleared); w.WriteByte(score);
    }

    [Test]
    public void Publish_WritesTheProjectIdAndTheDescription()
    {
        Assert.That(BytesOf(new UgdPublishRequest(7, "Jump")), Is.EqualTo(Bytes(w => { w.WriteShort(0x27); w.WriteLong(7); w.WriteUnicodeString("Jump"); })));
        Assert.That(BytesOf(new UgdPublishRequest(7, null)), Is.EqualTo(Bytes(w => { w.WriteShort(0x27); w.WriteLong(7); w.WriteUnicodeString(""); })));
    }

    [Test]
    public void Browse_WritesTheSortThePageAndTheSearch()
    {
        Assert.That(BytesOf(new UgdBrowseRequest(UgdBrowseSort.TopRated, 3, "hall")),
            Is.EqualTo(Bytes(w => { w.WriteShort(0x28); w.WriteByte(1); w.WriteInt(3); w.WriteUnicodeString("hall"); })));
        Assert.That(BytesOf(new UgdBrowseRequest(UgdBrowseSort.Mine, 0, "")),
            Is.EqualTo(Bytes(w => { w.WriteShort(0x28); w.WriteByte(3); w.WriteInt(0); w.WriteUnicodeString(""); })));
    }

    [Test]
    public void PlayRateReportWithdrawHide_WriteTheEntryAndTheirByte()
    {
        Assert.That(BytesOf(new UgdPlayRequest(9)), Is.EqualTo(Bytes(w => { w.WriteShort(0x29); w.WriteLong(9); })));
        Assert.That(BytesOf(new UgdRateRequest(9, 4)), Is.EqualTo(Bytes(w => { w.WriteShort(0x2A); w.WriteLong(9); w.WriteByte(4); })));
        Assert.That(BytesOf(new UgdReportRequest(9, UgdReportReason.Spam)), Is.EqualTo(Bytes(w => { w.WriteShort(0x2B); w.WriteLong(9); w.WriteByte(4); })));
        Assert.That(BytesOf(new UgdWithdrawRequest(9)), Is.EqualTo(Bytes(w => { w.WriteShort(0x2C); w.WriteLong(9); })));
        Assert.That(BytesOf(new UgdHideRequest(9, true)), Is.EqualTo(Bytes(w => { w.WriteShort(0x2D); w.WriteLong(9); w.WriteBool(true); })));
        Assert.That(BytesOf(new UgdHideRequest(9, false)), Is.EqualTo(Bytes(w => { w.WriteShort(0x2D); w.WriteLong(9); w.WriteBool(false); })));
        Assert.That((ushort)new UgdHideRequest(9, true).Op, Is.EqualTo((ushort)0xAE));
    }

    [Test]
    public void ReportReasons_AreOneToFive()
    {
        Assert.That(Enum.GetValues<UgdReportReason>().Select(r => (int)r), Is.EqualTo(new[] { 1, 2, 3, 4, 5 }));
    }

    [Test]
    public void PublishAndPlayReplies_ReadTheIdAndTheVersion()
    {
        foreach (short sub in new short[] { 0x27, 0x29 })
        {
            var m = Read(w => { w.WriteShort(sub); w.WriteByte(0); w.WriteLong(11); w.WriteInt(3); });
            Assert.That((m.Sub, m.Ok, m.Id, m.Version, m.Malformed), Is.EqualTo((sub, true, 11L, 3, false)));
        }
    }

    [Test]
    public void BrowseReply_ReadsEveryEntryField()
    {
        var m = Read(w =>
        {
            w.WriteShort(0x28); w.WriteByte(0); w.WriteByte(3); w.WriteInt(1); w.WriteInt(12); w.WriteInt(2);
            Entry(w, 5, "Hall", hidden: true);
            Entry(w, 6, "Maze", cleared: true, score: 4);
        });
        Assert.That((m.Ok, m.Malformed, m.Sort, m.Page, m.Total, m.Entries.Count), Is.EqualTo((true, false, UgdBrowseSort.Mine, 1, 12, 2)));
        Assert.That(m.Entries[0], Is.EqualTo(new UgdPublishedEntry(5, 2, "Hall", "A short hall", "Author", 120, 340, 6, 417, 9, 1_800_000_000, true, false, 0)));
        Assert.That((m.Entries[1].Id, m.Entries[1].Hidden, m.Entries[1].ClearedByMe, m.Entries[1].MyScore), Is.EqualTo((6L, false, true, (byte)4)));
    }

    [Test]
    public void BrowseReply_AnEmptyPage_IsOk()
    {
        var m = Read(w => { w.WriteShort(0x28); w.WriteByte(0); w.WriteByte(0); w.WriteInt(0); w.WriteInt(0); w.WriteInt(0); });
        Assert.That((m.Ok, m.Malformed, m.Entries.Count, m.Total), Is.EqualTo((true, false, 0, 0)));
    }

    [Test]
    public void RateReportWithdrawHideReplies_ReadTheirBodies()
    {
        var rate = Read(w => { w.WriteShort(0x2A); w.WriteByte(0); w.WriteLong(9); w.WriteInt(7); w.WriteShort(386); });
        Assert.That((rate.Id, rate.RatingCount, rate.Average100, rate.Malformed), Is.EqualTo((9L, 7, (short)386, false)));
        Assert.That(Read(w => { w.WriteShort(0x2B); w.WriteByte(0); w.WriteLong(9); }).Id, Is.EqualTo(9L));
        Assert.That(Read(w => { w.WriteShort(0x2C); w.WriteByte(0); w.WriteLong(9); }).Id, Is.EqualTo(9L));
        var hide = Read(w => { w.WriteShort(0x2D); w.WriteByte(0); w.WriteLong(9); w.WriteBool(true); });
        Assert.That((hide.Id, hide.Hidden, hide.Malformed), Is.EqualTo((9L, true, false)));
    }

    [Test]
    public void EveryRefusalCode_OfEveryPublishedSub_HasNoBody()
    {
        for (byte code = 1; code <= 22; code++)
            for (short sub = 0x27; sub <= 0x2D; sub++)
            {
                byte c = code; short s = sub;
                var m = Read(w => { w.WriteShort(s); w.WriteByte(c); });
                Assert.That((m.Sub, m.Code, m.Ok, m.Malformed, m.Id, m.Entries.Count), Is.EqualTo((s, c, false, false, 0L, 0)), $"sub {s:x} code {c}");
            }
    }

    [Test]
    public void CodesElevenToTwentyTwo_MatchTheServer()
    {
        Assert.That(new[]
        {
            UgdCode.TooOften, UgdCode.Description, UgdCode.NotCleared, UgdCode.AlreadyRated, UgdCode.Score, UgdCode.OwnEntry,
            UgdCode.AlreadyReported, UgdCode.Reason, UgdCode.Hidden, UgdCode.NotGm, UgdCode.PublishedHeld, UgdCode.Search,
        }.Select(c => (int)c), Is.EqualTo(Enumerable.Range(11, 12)));
    }

    // A short, cut or odd published answer is marked and never throws: the server's Published() writes no body for an Ok without an entry.
    [Test]
    public void AShortOrOddPublishedReply_IsMalformed_AndNeverThrows()
    {
        var cases = new (string what, Action<ByteWriter> write)[]
        {
            ("publish Ok without a body", w => { w.WriteShort(0x27); w.WriteByte(0); }),
            ("play cut in the version", w => { w.WriteShort(0x29); w.WriteByte(0); w.WriteLong(1); w.WriteShort(1); }),
            ("rate one byte over", w => { w.WriteShort(0x2A); w.WriteByte(0); w.WriteLong(1); w.WriteInt(1); w.WriteShort(500); w.WriteByte(0); }),
            ("report short", w => { w.WriteShort(0x2B); w.WriteByte(0); w.WriteInt(1); }),
            ("withdraw empty", w => { w.WriteShort(0x2C); w.WriteByte(0); }),
            ("hide without the flag", w => { w.WriteShort(0x2D); w.WriteByte(0); w.WriteLong(1); }),
            ("a refusal with a body", w => { w.WriteShort(0x2C); w.WriteByte(19); w.WriteLong(1); }),
            ("browse header only", w => { w.WriteShort(0x28); w.WriteByte(0); w.WriteByte(0); }),
            ("browse huge count", w => { w.WriteShort(0x28); w.WriteByte(0); w.WriteByte(0); w.WriteInt(0); w.WriteInt(0); w.WriteInt(1_000_000); }),
            ("browse negative count", w => { w.WriteShort(0x28); w.WriteByte(0); w.WriteByte(0); w.WriteInt(0); w.WriteInt(0); w.WriteInt(-1); }),
            ("browse a name longer than the packet", w => { w.WriteShort(0x28); w.WriteByte(0); w.WriteByte(0); w.WriteInt(0); w.WriteInt(1); w.WriteInt(1); w.WriteLong(1); w.WriteInt(1); w.WriteShort(400); }),
            ("browse a negative name length", w => { w.WriteShort(0x28); w.WriteByte(0); w.WriteByte(0); w.WriteInt(0); w.WriteInt(1); w.WriteInt(1); w.WriteLong(1); w.WriteInt(1); w.WriteShort(-2); }),
            ("browse an entry cut in the tail", w =>
            {
                w.WriteShort(0x28); w.WriteByte(0); w.WriteByte(0); w.WriteInt(0); w.WriteInt(1); w.WriteInt(1);
                w.WriteLong(1); w.WriteInt(1); w.WriteUnicodeString("a"); w.WriteUnicodeString(""); w.WriteUnicodeString("b"); w.WriteInt(1);
            }),
            ("browse fewer entries than its count", w => { w.WriteShort(0x28); w.WriteByte(0); w.WriteByte(0); w.WriteInt(0); w.WriteInt(2); w.WriteInt(2); Entry(w, 1, "a"); }),
            ("browse bytes after the last entry", w => { w.WriteShort(0x28); w.WriteByte(0); w.WriteByte(0); w.WriteInt(0); w.WriteInt(1); w.WriteInt(1); Entry(w, 1, "a"); w.WriteByte(0); }),
        };
        foreach (var (what, write) in cases)
        {
            UgdReply m = null;
            Assert.DoesNotThrow(() => m = Read(write), what);
            Assert.That((m.Malformed, m.Entries.Count, m.Id), Is.EqualTo((true, 0, 0L)), what);
        }
    }
}
