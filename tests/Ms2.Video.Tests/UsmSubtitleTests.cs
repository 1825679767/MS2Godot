using System.Buffers.Binary;
using System.Text;
using Ms2.Formats.Pack;
using Ms2.Video.Usm;
using NUnit.Framework;

namespace Ms2.Video.Tests;

/// <summary>
/// The subtitle stream (@SBT) of a usm: the client's CRI player reads its cues and hands the active one's text (a key of the usm subtitle
/// table) to the movie's onSubtitle (CriMvEasyPlayer::GetSubtitleOnTime @0x140022610, VideoProviderNetStream::SendSubtitle @0x140025990).
/// </summary>
public class UsmSubtitleStreamTests
{
    static byte[] Cue(int unit, int start, int duration, string text, bool nulTerminated = true, int channel = 0)
    {
        var t = Encoding.ASCII.GetBytes(text + (nulTerminated ? "\0\0" : ""));
        var p = new byte[20 + t.Length];
        BinaryPrimitives.WriteInt32LittleEndian(p, channel);
        BinaryPrimitives.WriteInt32LittleEndian(p.AsSpan(4), unit);
        BinaryPrimitives.WriteInt32LittleEndian(p.AsSpan(8), start);
        BinaryPrimitives.WriteInt32LittleEndian(p.AsSpan(12), duration);
        BinaryPrimitives.WriteInt32LittleEndian(p.AsSpan(16), t.Length);
        t.CopyTo(p, 20);
        return p;
    }

    static byte[] Usm(params byte[][] chunks)
    {
        var o = new MemoryStream();
        foreach (var c in chunks) o.Write(c);
        return o.ToArray();
    }

    /// <summary>A cue's channel is the first field of its payload (analyzeSubtitleInfo @0x140036f40 reads channel_no there and FUN_140036b80
    /// picks the selected channel's cues by it), not the chunk header's channel byte.</summary>
    [Test]
    public void TheCuesAreReadWithTheirTimes()
    {
        var usm = UsmFile.Read(Usm(
            Synthetic.Chunk("@SBT", 1, 0, Encoding.ASCII.GetBytes("@UTF header table")),
            Synthetic.Chunk("@SBT", 2, 0, Encoding.ASCII.GetBytes("#HEADER END     ===============\0")),
            Synthetic.Chunk("@SBT", 0, 0, Cue(1000, 1000, 4500, "first")),
            Synthetic.Chunk("@SBT", 0, 0, Cue(1000, 6500, 5000, "second", nulTerminated: false), padding: 3),
            Synthetic.Chunk("@SBT", 0, 0, Cue(1000, 0, 2000, "other channel", channel: 1)),
            Synthetic.Chunk("@SBT", 0, 1, Cue(1000, 12000, 1000, "header channel 1")),
            Synthetic.Chunk("@SBT", 0, 0, new byte[8]),      // too short for a cue
            Synthetic.Chunk("@SBT", 2, 0, Encoding.ASCII.GetBytes("#CONTENTS END   ===============\0"))));
        Assert.That(usm.Subtitles, Is.EqualTo(new[]
        {
            new UsmFile.Cue(0, 1.0, 5.5, "first"),
            new UsmFile.Cue(0, 6.5, 11.5, "second"),
            new UsmFile.Cue(1, 0.0, 2.0, "other channel"),
            new UsmFile.Cue(0, 12.0, 13.0, "header channel 1"),
        }));
        Assert.That(usm.UnknownChunks, Is.EqualTo(0), "the subtitle stream is a known stream");
    }

    /// <summary>The text is the cue's from its start to its end, "" between cues and after the last (the client sends the changed text, an
    /// empty one when a cue ends). The client's player holds one cue and takes the next in file order
    /// only once it is over (GetSubtitleOnTime @0x140022610): a cue that starts while another runs waits for it, and is skipped when its
    /// own end has passed by then.</summary>
    [Test]
    public void TheActiveCueIsTheOneRunningAtTheTime()
    {
        var usm = UsmFile.Read(Usm(
            Synthetic.Chunk("@SBT", 0, 0, Cue(1000, 1000, 4500, "a")),
            Synthetic.Chunk("@SBT", 0, 0, Cue(1000, 6500, 5000, "b")),
            Synthetic.Chunk("@SBT", 0, 0, Cue(1000, 8000, 1000, "c")),
            Synthetic.Chunk("@SBT", 0, 0, Cue(1000, 10000, 3000, "d"))));
        string At(double t) => usm.SubtitleAt(0, t);
        Assert.That(At(0.5), Is.EqualTo(""), "before the first cue");
        Assert.That(At(1.0), Is.EqualTo("a"), "a cue starts on its time");
        Assert.That(At(5.49), Is.EqualTo("a"));
        Assert.That(At(5.5), Is.EqualTo(""), "a cue ends on its end time");
        Assert.That(At(6.4), Is.EqualTo(""), "between cues");
        Assert.That(At(7.0), Is.EqualTo("b"));
        Assert.That(At(8.5), Is.EqualTo("b"), "a cue starting while another runs does not replace it");
        Assert.That(At(11.4), Is.EqualTo("b"));
        Assert.That(At(11.5), Is.EqualTo("d"), "the running cue over, the player takes the next one whose start has passed; c's end has passed too, so it is skipped");
        Assert.That(At(12.9), Is.EqualTo("d"));
        Assert.That(At(13.0), Is.EqualTo(""), "after the last cue");
    }

    /// <summary>A channel shows only its own cues, by the channel in the cue's payload (FUN_140036b80); the header's channel byte is not it.</summary>
    [Test]
    public void AChannelShowsOnlyItsOwnCues()
    {
        var usm = UsmFile.Read(Usm(
            Synthetic.Chunk("@SBT", 0, 0, Cue(1000, 1000, 4000, "a")),
            Synthetic.Chunk("@SBT", 0, 0, Cue(1000, 0, 100000, "x", channel: 1)),
            Synthetic.Chunk("@SBT", 0, 1, Cue(1000, 6000, 2000, "h"))));
        Assert.That(usm.SubtitleAt(0, 0.5), Is.EqualTo(""), "the other channel's cue is not shown on channel 0");
        Assert.That(usm.SubtitleAt(0, 2.0), Is.EqualTo("a"));
        Assert.That(usm.SubtitleAt(0, 7.0), Is.EqualTo("h"), "a header channel byte of 1 does not move the cue off channel 0");
        Assert.That(usm.SubtitleAt(1, 12.0), Is.EqualTo("x"), "the other channel's cue");
        Assert.That(usm.SubtitleAt(1, 7.0), Is.EqualTo("x"));
        Assert.That(usm.SubtitleAt(2, 3.0), Is.EqualTo(""), "a channel without cues");
    }

    [Test]
    public void AMovieWithoutSubtitlesHasNone()
    {
        var usm = UsmFile.Read(Usm(Synthetic.Chunk("@SFV", 1, 0, Synthetic.VideoHeader(16, 16, 30, 1, 1, 8))));
        Assert.That(usm.Subtitles, Is.Empty);
        Assert.That(usm.SubtitleAt(0, 1.0), Is.EqualTo(""));
    }

}

[DataFixture]
public class UsmSubtitleDataTests
{
    /// <summary>The opening cut scene movie: the KMS2 data carries its captions in the picture (no subtitle stream), the GMS2 and the Chinese data have a clean picture
    /// and the 28 captions as a subtitle stream whose keys the usm subtitle table translates. The expectation follows the data's own locale
    /// (table/kr is the KMS data), not the variable that named the folder: a GMS2 run sets MS2_DATA to the GMS2 data too.</summary>
    [Test]
    [GameData]
    public void TheOpeningMovieSubtitles()
    {
        var data = DataSets.Dir();
        if (MovieFiles.ArchivesOf(data).Length == 0) Assert.Ignore($"{DataSets.Var}: no movie archives");
        using var packs = new PackSet(data);
        string region = TablePath.Region(e => packs.Exists("Xml", e));
        bool kms = region == "kr", cn = region == "cn";
        var (archive, entry) = MovieFiles.Find(packs, "Common_Opening.usm");
        Assert.That(entry, Is.Not.Null);
        var video = UsmVideo.Open(packs.Read(archive, entry));
        Assert.That(video, Is.Not.Null);
        var subs = video.File.Subtitles;
        Assert.That(subs.Count, Is.EqualTo(kms ? 0 : 28), $"region {region}");
        if (kms) return;
        Assert.That((subs[0].Text, subs[0].Start, subs[0].End), Is.EqualTo(("Common_Opening_caption1", cn ? 1.5 : 1.0, cn ? 5.0 : 5.5)));
        Assert.That((subs[^1].Text, subs[^1].Start), Is.EqualTo(("Common_Opening_caption28", cn ? 185.5 : 184.5)));
        Assert.That(subs.All(c => c.Channel == 0 && c.End > c.Start && c.Text.StartsWith("Common_Opening_caption")), Is.True);
        Assert.That(video.File.SubtitleAt(0, 2.0), Is.EqualTo("Common_Opening_caption1"));
        Assert.That(video.File.SubtitleAt(0, 0.5), Is.EqualTo(""));
    }
}
