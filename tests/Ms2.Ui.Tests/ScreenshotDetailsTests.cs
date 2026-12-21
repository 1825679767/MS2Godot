using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public sealed class ScreenshotDetailsTests
{
    static readonly DateTimeOffset Shot = new(2026, 12, 7, 9, 5, 3, TimeSpan.FromHours(9));

    /// <summary>A 1x1 grey PNG: signature, IHDR, IDAT, IEND, each with its CRC from <see cref="ScreenshotDetails.Crc32"/>.</summary>
    static byte[] TinyPng()
    {
        var b = new List<byte> { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a };
        Chunk(b, "IHDR", new byte[] { 0, 0, 0, 1, 0, 0, 0, 1, 8, 0, 0, 0, 0 });
        Chunk(b, "IDAT", new byte[] { 0x78, 0x9c, 0x63, 0x60, 0x00, 0x00, 0x00, 0x02, 0x00, 0x01 });
        Chunk(b, "IEND", Array.Empty<byte>());
        return b.ToArray();
    }

    static void Chunk(List<byte> b, string type, byte[] data)
    {
        Be(b, (uint)data.Length);
        var t = Encoding.ASCII.GetBytes(type);
        b.AddRange(t);
        b.AddRange(data);
        Be(b, ScreenshotDetails.Crc32(ScreenshotDetails.Crc32(0xffffffffu, t), data) ^ 0xffffffffu);
    }

    static void Be(List<byte> b, uint v) { b.Add((byte)(v >> 24)); b.Add((byte)(v >> 16)); b.Add((byte)(v >> 8)); b.Add((byte)v); }

    static uint ReadBe(byte[] b, int at) => (uint)(b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]);

    /// <summary>Every chunk of <paramref name="png"/> (type, data) after checking its CRC.</summary>
    static List<(string Type, byte[] Data)> Chunks(byte[] png)
    {
        var list = new List<(string, byte[])>();
        int pos = 8;
        while (pos < png.Length)
        {
            int len = (int)ReadBe(png, pos);
            var type = new byte[4];
            Array.Copy(png, pos + 4, type, 0, 4);
            var data = new byte[len];
            Array.Copy(png, pos + 8, data, 0, len);
            uint crc = ScreenshotDetails.Crc32(ScreenshotDetails.Crc32(0xffffffffu, type), data) ^ 0xffffffffu;
            Assert.That(ReadBe(png, pos + 8 + len), Is.EqualTo(crc), "chunk CRC");
            list.Add((Encoding.ASCII.GetString(type), data));
            pos += 12 + len;
        }
        Assert.That(pos, Is.EqualTo(png.Length));
        return list;
    }

    [Test]
    public void Crc32_MatchesThePngIendConstant()
    {
        // every PNG ends 00 00 00 00 49 45 4E 44 AE 42 60 82: the CRC of "IEND" with no data
        Assert.That(ScreenshotDetails.Crc32(0xffffffffu, "IEND"u8) ^ 0xffffffffu, Is.EqualTo(0xae426082u));
    }

    [Test]
    public void AddPngText_PutsOneITxtChunkPerEntryBeforeIend()
    {
        var png = TinyPng();
        var place = new ScreenshotPlace("Lith Harbor", 2000062, 3, Shot);
        var outPng = ScreenshotDetails.AddPngText(png, ScreenshotDetails.Entries(place));
        var chunks = Chunks(outPng);
        Assert.That(chunks.ConvertAll(c => c.Type), Is.EqualTo(new[] { "IHDR", "IDAT", "iTXt", "iTXt", "iTXt", "iTXt", "iTXt", "iTXt", "IEND" }));
        var text = new Dictionary<string, string>();
        foreach (var (type, data) in chunks)
        {
            if (type != "iTXt") continue;
            int k = Array.IndexOf(data, (byte)0);
            Assert.That(data[k + 1], Is.EqualTo(0), "uncompressed");
            Assert.That(data[k + 2], Is.EqualTo(0), "method 0");
            Assert.That(data[k + 3], Is.EqualTo(0), "empty language tag");
            Assert.That(data[k + 4], Is.EqualTo(0), "empty translated keyword");
            text[Encoding.Latin1.GetString(data, 0, k)] = Encoding.UTF8.GetString(data, k + 5, data.Length - k - 5);
        }
        Assert.That(text["Title"], Is.EqualTo("Lith Harbor (channel 3)"));
        Assert.That(text["Creation Time"], Is.EqualTo("2026-12-07T09:05:03+09:00"));
        Assert.That(text["Software"], Is.EqualTo("MS2Godot"));
        Assert.That(text["Map"], Is.EqualTo("Lith Harbor"));
        Assert.That(text["Map Id"], Is.EqualTo("2000062"));
        Assert.That(text["Channel"], Is.EqualTo("3"));
        // the image chunks are byte-same
        Assert.That(outPng.AsSpan(0, png.Length - 12).SequenceEqual(png.AsSpan(0, png.Length - 12)), Is.True);
        Assert.That(outPng.AsSpan(outPng.Length - 12).SequenceEqual(png.AsSpan(png.Length - 12)), Is.True);
    }

    [Test]
    public void AddPngText_KeepsNonAsciiMapNamesAsUtf8()
    {
        // a Korean map name (U+D2B8 U+B9AC U+C544, "Tria") stays whole
        string name = "\ud2b8\ub9ac\uc544";   // "Tria"
        var outPng = ScreenshotDetails.AddPngText(TinyPng(), new[] { new KeyValuePair<string, string>("Map", name) });
        var data = Chunks(outPng).Find(c => c.Type == "iTXt").Data;
        Assert.That(Encoding.UTF8.GetString(data, 4 + 4, data.Length - 8), Is.EqualTo(name));
    }

    [Test]
    public void AddPngText_LeavesOtherBytesAlone()
    {
        var notPng = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20 };
        Assert.That(ScreenshotDetails.AddPngText(notPng, ScreenshotDetails.Entries(new ScreenshotPlace("a", 1, 1, Shot))), Is.SameAs(notPng));
        var truncated = TinyPng()[..^12];   // no IEND
        Assert.That(ScreenshotDetails.AddPngText(truncated, ScreenshotDetails.Entries(new ScreenshotPlace("a", 1, 1, Shot))), Is.SameAs(truncated));
    }

    [Test]
    public void Entries_OfflineHaveNoChannelAndNoMapGivesNoTitle()
    {
        var offline = ScreenshotDetails.Entries(new ScreenshotPlace("Tria", 2000001, 0, Shot));
        Assert.That(offline.ConvertAll(e => e.Key), Is.EqualTo(new[] { "Title", "Creation Time", "Software", "Map", "Map Id" }));
        Assert.That(offline[0].Value, Is.EqualTo("Tria"));
        var none = ScreenshotDetails.Entries(new ScreenshotPlace("", 0, 2, Shot));
        Assert.That(none.ConvertAll(e => e.Key), Is.EqualTo(new[] { "Creation Time", "Software", "Channel" }));
    }

    [Test]
    public void AddJpegComment_GoesAfterTheAppSegments()
    {
        // SOI, APP0 (JFIF, 16 bytes), DQT start ... EOI
        var jpg = new byte[] { 0xff, 0xd8, 0xff, 0xe0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 1, 0, 1, 0, 0,
            0xff, 0xdb, 0x00, 0x03, 0x00, 0xff, 0xd9 };
        var place = new ScreenshotPlace("Lith Harbor", 2000062, 3, Shot);
        var outJpg = ScreenshotDetails.AddJpegComment(jpg, ScreenshotDetails.CommentText(place));
        Assert.That(outJpg[20], Is.EqualTo(0xff));
        Assert.That(outJpg[21], Is.EqualTo(0xfe), "COM right after APP0");
        int len = outJpg[22] << 8 | outJpg[23];
        string text = Encoding.UTF8.GetString(outJpg, 24, len - 2);
        Assert.That(text, Is.EqualTo("Title: Lith Harbor (channel 3); Creation Time: 2026-12-07T09:05:03+09:00; Software: MS2Godot; "
            + "Map: Lith Harbor; Map Id: 2000062; Channel: 3"));
        Assert.That(outJpg.AsSpan(0, 20).SequenceEqual(jpg.AsSpan(0, 20)), Is.True);
        Assert.That(outJpg.AsSpan(22 + len).SequenceEqual(jpg.AsSpan(20)), Is.True);
        var notJpg = new byte[] { 1, 2, 3, 4 };
        Assert.That(ScreenshotDetails.AddJpegComment(notJpg, "x"), Is.SameAs(notJpg));
        Assert.That(ScreenshotDetails.AddJpegComment(jpg, ""), Is.SameAs(jpg));
    }

    [TestCase("Lith Harbor", "Lith-Harbor")]
    [TestCase("a/b:c*d?e", "a-b-c-d-e")]
    [TestCase("  ..Henesys..  ", "Henesys")]
    [TestCase("Line\nbreak\ttab", "Line-break-tab")]
    [TestCase("", "")]
    [TestCase("???", "")]
    public void FileNamePart_DropsCharactersNoFileSystemTakes(string name, string part) =>
        Assert.That(ScreenshotDetails.FileNamePart(name), Is.EqualTo(part));

    [Test]
    public void FileNamePart_CutsLongNamesWithoutSplittingSurrogates()
    {
        string longName = new string('a', ScreenshotDetails.MaxNamePart - 1) + "\U0001F600tail";
        string part = ScreenshotDetails.FileNamePart(longName);
        Assert.That(part.Length, Is.LessThanOrEqualTo(ScreenshotDetails.MaxNamePart));
        Assert.That(char.IsHighSurrogate(part[^1]), Is.False);
        Assert.That(part, Is.EqualTo(new string('a', ScreenshotDetails.MaxNamePart - 1)));
    }

    [Test]
    public void FileName_AddsTheMapBeforeTheExtension()
    {
        var t = new DateTime(2026, 12, 7, 9, 5, 3);
        Assert.That(ScreenshotDetails.FileName(t, 4, false, "Lith Harbor"), Is.EqualTo("20261207_090503_04_Lith-Harbor.jpg"));
        Assert.That(ScreenshotDetails.FileName(t, 4, true, "Lith Harbor"), Is.EqualTo("20261207_090503_04_Lith-Harbor.png"));
        // no map: the client's own name
        Assert.That(ScreenshotDetails.FileName(t, 4, false, ""), Is.EqualTo(SceneGameHotkeys.FormatScreenshotFileName(t, 4)));
    }

    [Test]
    public void ShiftScreenshot_TakesTheSceneOnlyShotWhenTheOptionGivesAHandler()
    {
        Func<int, long, bool> isBound = (k, a) => k == 0xb7 && a == SceneGameHotkeys.ScreenshotAction;
        int shots = 0, sceneShots = 0;
        // Shift + key, handler given: the scene-only shot
        Assert.That(SceneGameHotkeys.TryHandle(0xb7, false, false, false, 0, 0, isBound, null, null, () => shots++,
            shiftDown: true, takeScreenshotWithoutUi: () => sceneShots++), Is.True);
        Assert.That((shots, sceneShots), Is.EqualTo((0, 1)));
        // no Shift: the normal shot
        Assert.That(SceneGameHotkeys.TryHandle(0xb7, false, false, false, 0, 0, isBound, null, null, () => shots++,
            shiftDown: false, takeScreenshotWithoutUi: () => sceneShots++), Is.True);
        Assert.That((shots, sceneShots), Is.EqualTo((1, 1)));
        // option off (no handler): Shift changes nothing, as before
        Assert.That(SceneGameHotkeys.TryHandle(0xb7, false, false, false, 0, 0, isBound, null, null, () => shots++,
            shiftDown: true, takeScreenshotWithoutUi: null), Is.True);
        Assert.That((shots, sceneShots), Is.EqualTo((2, 1)));
        // input blocked: neither
        Assert.That(SceneGameHotkeys.TryHandle(0xb7, false, false, true, 0, 0, isBound, null, null, () => shots++,
            shiftDown: true, takeScreenshotWithoutUi: () => sceneShots++), Is.False);
        Assert.That((shots, sceneShots), Is.EqualTo((2, 1)));
    }

    // the cost per shot (once per key press, on the pool thread): a 1920x1080 PNG's worth of IDAT
    [Test]
    public void DetailsCostOneCopyOfTheFilePerShot()
    {
        var b = new List<byte> { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a };
        Chunk(b, "IHDR", new byte[] { 0, 0, 7, 0x80, 0, 0, 4, 0x38, 8, 2, 0, 0, 0 });
        Chunk(b, "IDAT", new byte[3 * 1024 * 1024]);
        Chunk(b, "IEND", Array.Empty<byte>());
        byte[] png = b.ToArray();
        var place = new ScreenshotPlace("Tria", 2000001, 3, new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero));
        ScreenshotDetails.WithDetails(png, true, place);
        long before = GC.GetAllocatedBytesForCurrentThread();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        const int shots = 20;
        byte[] last = null;
        for (int i = 0; i < shots; i++) last = ScreenshotDetails.WithDetails(png, true, place);
        double ms = sw.Elapsed.TotalMilliseconds / shots;
        long perShot = (GC.GetAllocatedBytesForCurrentThread() - before) / shots;
        TestContext.Out.WriteLine($"details on a {png.Length} B PNG: {ms:F2} ms, {perShot} B per shot");
        Assert.That(Chunks(last).Count(c => c.Type == "iTXt"), Is.EqualTo(6));
        Assert.That(perShot, Is.LessThan(2L * png.Length + 64 * 1024), "the output file and the stream's buffer, nothing per byte");
    }

    [Test]
    public void AFailedSaveGivesItsNumberBack()
    {
        var t = new ScreenshotTurns();
        Assert.That(t.Take(), Is.EqualTo(0));
        int failed = t.Take();
        t.GiveBack(failed);
        Assert.That(t.Take(), Is.EqualTo(failed), "the next shot reuses the failed shot's number: no gap in the names");
    }

    [Test]
    public void ANumberALaterShotPassedStaysTaken()
    {
        var t = new ScreenshotTurns();
        int failed = t.Take();
        int later = t.Take();
        t.GiveBack(failed);
        Assert.That(t.Take(), Is.EqualTo(later + 1), "a later shot holds a higher number, so the failed one is not reused");
    }

    [Test]
    public void OneSceneCaptureRunsAtATime()
    {
        var t = new ScreenshotTurns();
        Assert.That(t.TryBeginCapture(), Is.True);
        Assert.That(t.TryBeginCapture(), Is.False, "a second press while the first capture runs is dropped");
        t.EndCapture();
        Assert.That(t.TryBeginCapture(), Is.True, "the next press after the end captures again");
    }
}
