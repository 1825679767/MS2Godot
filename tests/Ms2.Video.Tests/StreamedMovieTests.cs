using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Video;
using Ms2.Video.Mpeg1;
using Ms2.Video.Usm;
using NUnit.Framework;
using static Ms2.Video.Tests.Synthetic;

namespace Ms2.Video.Tests;

/// <summary>A movie read from its file as it plays (an item film in a tooltip) is the one read whole, picture for picture, and costs
/// what is shown of it.</summary>
[DataFixture]
public class StreamedMovieTests
{
    /// <summary>A stream in memory that says what was read of it and whether it was closed.</summary>
    sealed class Watched(byte[] data) : MemoryStream(data, false)
    {
        public long Taken;
        public bool Closed;
        public override int Read(byte[] buffer, int offset, int count) { int n = base.Read(buffer, offset, count); Taken += n; return n; }
        public override int Read(Span<byte> buffer)
        {
            int n = (int)Math.Min(buffer.Length, Length - Position);
            GetSpan((int)Position, n).CopyTo(buffer);
            Position += n;
            Taken += n;
            return n;
        }
        ReadOnlySpan<byte> GetSpan(int at, int n) => data.AsSpan(at, n);
        protected override void Dispose(bool disposing) { Closed = true; base.Dispose(disposing); }
    }

    /// <summary>A byte array handed out in pieces of random sizes.</summary>
    sealed class Pieces(byte[] data, int seed, int most) : IStreamPieces
    {
        Random random = new(seed);
        int at, next;
        public int Next() { at += next; return next = Math.Min(random.Next(1, most + 1), data.Length - at); }
        public void Read(Span<byte> to) => data.AsSpan(at, next).CopyTo(to);
        public void Restart() { at = next = 0; random = new(seed); }
    }

    static Picture[] Pictures(int n) => Enumerable.Range(0, n).Select(i => new Picture(40 + i * 5, 90 + i, 200 - i)).ToArray();

    static void Same(YuvFrame got, YuvFrame want, string what)
    {
        if (want == null) { Assert.That(got, Is.Null, what); return; }
        Assert.That(got, Is.Not.Null, what);
        Assert.That((got.Width, got.Height, got.LumaStride, got.ChromaStride, got.Time), Is.EqualTo((want.Width, want.Height, want.LumaStride, want.ChromaStride, want.Time)), what);
        Assert.That(got.Y.AsSpan().SequenceEqual(want.Y) && got.Cb.AsSpan().SequenceEqual(want.Cb) && got.Cr.AsSpan().SequenceEqual(want.Cr), Is.True, what);
    }

    static void SameFile(UsmFile got, UsmFile want, string what)
    {
        Assert.That(got.Audio.Count, Is.EqualTo(want.Audio.Count), what);
        for (int i = 0; i < want.Audio.Count; i++)
        {
            Assert.That((got.Audio[i].Channel, got.Audio[i].Length, got.Audio[i].DataChunks), Is.EqualTo((want.Audio[i].Channel, want.Audio[i].Length, want.Audio[i].DataChunks)), what);
            Assert.That(got.Audio[i].Data.AsSpan(0, got.Audio[i].Length).SequenceEqual(want.Audio[i].Data.AsSpan(0, want.Audio[i].Length)), Is.True, what + ": sound");
        }
        Assert.That(got.Subtitles, Is.EqualTo(want.Subtitles), what);
        Assert.That(got.Directory?.RowCount, Is.EqualTo(want.Directory?.RowCount), what);
    }

    /// <summary>Every kind of read gives over pieces what it gives over the whole stream, wherever the pieces are cut.</summary>
    [Test]
    public void TheBitReaderAnswersTheSameOverPieces()
    {
        var random = new Random(5);
        for (int round = 0; round < 200; round++)
        {
            // zeros and ones, so start codes stand everywhere, over the pieces' ends too
            var data = new byte[random.Next(0, 3000)];
            for (int i = 0; i < data.Length; i++) data[i] = random.Next(4) switch { 0 => 1, 1 => (byte)random.Next(256), _ => 0 };
            var whole = new BitBuffer(data);
            var cut = new BitBuffer(new Pieces(data, round, random.Next(1, 400)));
            for (int step = 0; step < 300; step++)
            {
                int kind = random.Next(9), n = random.Next(1, 32);
                (long, long) Do(BitBuffer b)
                {
                    long before = b.BitIndex, value = 0;
                    switch (kind)
                    {
                        case 0: case 1: case 2: value = b.Read(n); break;
                        case 3: value = b.NextStartCode(); break;
                        case 4: value = b.HasStartCode(n % 3); break;
                        case 5: b.Align(); value = b.Read(8); break;
                        case 6: b.Skip(n); value = b.Read(3); break;
                        case 7: value = b.PeekNonZero(n) ? 1 : 0; break;
                        case 8:
                            b.Align();
                            var h = new HashCode();
                            var part = b.UpToStartCode();
                            h.AddBytes(part);
                            h.Add(part.Length);
                            value = h.ToHashCode();
                            break;
                    }
                    return (value, 0);
                }
                Assert.That(Do(cut), Is.EqualTo(Do(whole)), $"round {round}, step {step}, kind {kind}");
                if (step % 97 == 96) { whole.Rewind(); cut.Rewind(); }
            }
            cut.Close();
            Assert.That(cut.Has(1), Is.False);
        }
    }

    [TestCase(7)]
    [TestCase(37)]
    [TestCase(100_000)]
    public void AMovieReadAsItPlaysGivesTheSamePictures(int chunk)
    {
        var usm = MakeUsm(MakeMpeg1(8, 8, Pictures(20)), VideoHeader(16, 16, 10, 1, 20, 8), chunk);
        var file = new Watched(usm);
        var got = UsmVideo.Open(file);
        var want = UsmVideo.Open(usm);
        Assert.That((got.Width, got.Height, got.FrameRate, got.FrameCount, got.Duration, got.HasAudio),
            Is.EqualTo((want.Width, want.Height, want.FrameRate, want.FrameCount, want.Duration, want.HasAudio)));
        for (int round = 0; round < 3; round++)
        {
            for (int i = 0; i < 21; i++) Same(got.Next(), want.Next(), $"round {round}, picture {i}");
            Assert.That(got.Ended, Is.True);
            got.Rewind();
            want.Rewind();
        }
        Same(got.Next(), want.Next(), "before the close");
        Assert.That(file.Closed, Is.False);
        got.Dispose();
        Assert.That(file.Closed, Is.True);
        Assert.That(got.Next(), Is.Null, "a closed movie is at its end");
    }

    [Test]
    public void TheSoundIsReadAtTheOpening()
    {
        var sound = new byte[3001];
        new Random(3).NextBytes(sound);
        var usm = MakeUsm(MakeMpeg1(8, 8, Pictures(4)), VideoHeader(16, 16, 10, 1, 4, 8), 37, sound);
        // the directory of a movie with sound names it: a third row
        using var got = UsmVideo.Open(new Watched(WithoutDirectory(usm)));
        Assert.That(got.HasAudio, Is.True);
        SameFile(got.File, UsmVideo.Open(WithoutDirectory(usm)).File, "sound");
        Assert.That(got.File.Audio[0].Data, Is.EqualTo(sound));
    }

    static byte[] WithoutDirectory(byte[] usm) => usm[(8 + (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(usm.AsSpan(4)))..];

    /// <summary>A file that is no movie, or one cut off, ends as the whole read does, and is closed.</summary>
    [Test]
    public void ABrokenFileIsClosedAndACutOneEndsEarly()
    {
        foreach (var bad in new[] { Array.Empty<byte>(), new byte[100], MakeUsm(new byte[64], VideoHeader(16, 16, 60, 1, 0, 8)) })
        {
            var file = new Watched(bad);
            Assert.That(UsmVideo.Open(file), Is.Null);
            Assert.That(file.Closed, Is.True);
        }
        var usm = MakeUsm(MakeMpeg1(8, 8, Pictures(20)), VideoHeader(16, 16, 10, 1, 20, 8));
        var half = usm[..(usm.Length / 2)];
        using var got = UsmVideo.Open(new Watched(half));
        var want = UsmVideo.Open(half);
        YuvFrame w;
        do Same(got.Next(), w = want.Next(), "cut"); while (w != null);
    }

    /// <summary>A film that is opened, shown for a few pictures and let go reads those pictures of its file, and once such a film was
    /// shown the next allocates next to nothing; the whole file and its joined copy were made for each before.</summary>
    [Test, NonParallelizable]
    public void AFilmPassedByCostsItsFirstPictures()
    {
        // a film of 2 MB: pictures padded out with zeros between them, as an encoder stuffs them
        var usm = Padded(400, 5000);
        Assert.That(usm.Length, Is.GreaterThan(2_000_000));
        long Pass(out long taken)
        {
            var file = new Watched(usm);
            long before = GC.GetAllocatedBytesForCurrentThread();
            var v = UsmVideo.Open(file);
            for (int i = 0; i < 4; i++) Assert.That(v.Next(), Is.Not.Null);
            v.Dispose();
            taken = file.Taken;
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Pass(out _);
        Pass(out _);
        long bytes = Pass(out long read);
        TestContext.Out.WriteLine($"{bytes} bytes allocated, {read} read of {usm.Length}");
        Assert.That(read, Is.LessThan(60_000));
        Assert.That(bytes, Is.LessThan(20_000));
    }

    /// <summary>A film of one picture to a chunk, each chunk filled up to <paramref name="size"/> bytes.</summary>
    static byte[] Padded(int pictures, int size)
    {
        var o = new MemoryStream();
        var es = MakeMpeg1(8, 8, Pictures(8));
        var small = MakeUsm(es, VideoHeader(16, 16, 10, 1, pictures, 8), chunk: es.Length);
        int first = 0;                          // up to the first picture chunk: directory, header, its end mark
        for (int i = 0; i < 3; i++) first += 8 + (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(small.AsSpan(first + 4));
        o.Write(small.AsSpan(0, first));
        for (int i = 0; i < pictures; i += 8)
        {
            o.Write(Chunk("@SFV", 0, 0, es));
            for (int k = 0; k < 8; k++) o.Write(Chunk("@SFV", 0, 0, new byte[size]));
        }
        return o.ToArray();
    }

    /// <summary>The playback that owns its movie closes it from the worker, at the film's end and when it is let go in the middle; the
    /// one that does not leaves it open.</summary>
    [Test]
    public void ThePlaybackClosesTheMovieItOwns()
    {
        var usm = MakeUsm(MakeMpeg1(8, 8, Pictures(12)), VideoHeader(16, 16, 10, 1, 12, 8));
        bool Within(Func<bool> done)
        {
            for (var end = Environment.TickCount64 + 5000; Environment.TickCount64 < end; Thread.Sleep(1))
                if (done()) return true;            // asked once more it would take another picture
            return false;
        }

        var file = new Watched(usm);
        var loop = new VideoPlayback(UsmVideo.Open(file), loop: true, owns: true);
        Assert.That(loop.WaitFirstFrame(5000), Is.True);
        Assert.That(file.Closed, Is.False);
        loop.End();
        Assert.That(Within(() => file.Closed), Is.True, "let go");

        file = new Watched(usm);
        var once = new VideoPlayback(UsmVideo.Open(file), loop: false, owns: true);
        var want = UsmVideo.Open(usm);
        for (int i = 0; i < 12; i++)
        {
            YuvFrame f = null;
            Assert.That(Within(() => (f = once.Update(i * 0.1 + 1e-6)) != null), Is.True, $"picture {i}");
            Assert.That(f.Y, Is.EqualTo(want.Next().Y), $"picture {i}: the file's end does not take back the frames still to show");
        }
        Assert.That(Within(() => { once.Update(10); return once.Finished; }), Is.True);
        Assert.That(file.Closed, Is.True, "at its end");
        once.End();

        file = new Watched(usm);
        var kept = UsmVideo.Open(file);
        new VideoPlayback(kept, loop: false).Dispose();
        Assert.That(file.Closed, Is.False);
        kept.Dispose();
    }

    /// <summary>A film's file that fails at a read, as one on a drive that is taken away.</summary>
    sealed class Failing(byte[] data, int reads) : MemoryStream(data, false)
    {
        public int Reads;
        public bool Closed;
        void Count() { if (++Reads > reads) throw new IOException("gone"); }
        public override int Read(byte[] buffer, int offset, int count) { Count(); return base.Read(buffer, offset, count); }
        public override int Read(Span<byte> buffer)
        {
            Count();
            int n = (int)Math.Min(buffer.Length, Length - Position);
            data.AsSpan((int)Position, n).CopyTo(buffer);
            Position += n;
            return n;
        }
        protected override void Dispose(bool disposing) { Closed = true; base.Dispose(disposing); }
    }

    /// <summary>A film gives back every picture buffer it took: at its end (a film that does not loop has one in hand then), let go in
    /// the middle, and when its file fails under it.</summary>
    [Test, NonParallelizable]
    public void AFilmGivesBackEveryPictureItTook([Values("end", "middle", "broken")] string how)
    {
        const int held = 8;                     // more than one film of two pictures ahead has in use
        var usm = MakeUsm(MakeMpeg1(8, 8, Pictures(12)), VideoHeader(16, 16, 10, 1, 12, 8), chunk: 40);
        var whole = new Failing(usm, int.MaxValue);
        using (var v = UsmVideo.Open(whole)) while (v.Next() != null) { }

        for (int i = 0; i < 20; i++) FramePool.Take(16, 16, 16, 16, 8, 8);
        for (int i = 0; i < held; i++) FramePool.Return(new YuvFrame(16, 16, 16, 16, 8, 8));
        Assert.That(FramePool.Count(16, 16), Is.EqualTo(held));

        var p = new VideoPlayback(UsmVideo.Open(new Failing(usm, how == "broken" ? whole.Reads * 3 / 4 : int.MaxValue)), loop: false, depth: 2, owns: true);
        int shown = 0;
        for (var end = Environment.TickCount64 + 5000; !p.Finished && Environment.TickCount64 < end && !(how == "middle" && shown == 5); Thread.Sleep(1))
            if (p.Update(shown * 0.1 + 1e-6) != null) shown++;
        Assert.That(shown, how == "end" ? Is.EqualTo(12) : Is.InRange(3, 11));
        p.End();
        for (var end = Environment.TickCount64 + 5000; FramePool.Count(16, 16) != held && Environment.TickCount64 < end;) Thread.Sleep(1);
        Assert.That(FramePool.Count(16, 16), Is.EqualTo(held));
    }

    /// <summary>A file that fails at any read of the opening is closed, and what was taken to read it is given back.</summary>
    [Test, NonParallelizable]
    public void AFileThatFailsWhileItOpensLeavesNothingBehind()
    {
        var usm = MakeUsm(MakeMpeg1(8, 8, Pictures(4)), VideoHeader(16, 16, 10, 1, 4, 8), chunk: 40);
        var whole = new Failing(usm, int.MaxValue);
        UsmVideo.Open(whole).Dispose();
        int opening = whole.Reads;
        long most = 0;
        for (int round = 0; round < 6; round++)
            for (int reads = 0; reads < opening; reads++)
            {
                var file = new Failing(usm, reads);
                long before = GC.GetAllocatedBytesForCurrentThread();
                Assert.That(() => UsmVideo.Open(file), Throws.InstanceOf<IOException>(), $"after {reads} reads");
                if (round > 0) most = Math.Max(most, GC.GetAllocatedBytesForCurrentThread() - before);
                Assert.That(file.Closed, Is.True, $"after {reads} reads");
            }
        TestContext.Out.WriteLine($"{opening} reads, {most} bytes at most");
        Assert.That(most, Is.LessThan(50_000), "the 64 KB window is not made again");
    }

    /// <summary>A stream cut anywhere comes to its end: one that broke off right behind a picture's start code gave its last picture
    /// without end.</summary>
    [Test]
    public void AStreamCutAnywhereEnds()
    {
        const int pictures = 20;
        var es = MakeMpeg1(8, 8, Enumerable.Range(0, pictures).Select(i => new Picture(40 + i * 5, 90, 200, Predicted: i % 2 == 1)).ToArray());
        for (int cut = 0; cut <= es.Length; cut++)
            foreach (var d in new[] { new Mpeg1Decoder(es, cut), new Mpeg1Decoder(new Pieces(es[..cut], cut, 50)) })
            {
                int n = 0;
                while (n <= pictures && d.Decode() != null) n++;
                Assert.That(d.HasEnded, Is.True, $"cut at {cut} of {es.Length}");
                d.Close();
            }
    }

    /// <summary>Films started and ended one over the other never show a picture of another: a frame goes back only when its film is
    /// through with it.</summary>
    [Test]
    public void FilmsThatFollowEachOtherKeepTheirOwnPictures()
    {
        var films = Enumerable.Range(0, 4).Select(n => MakeUsm(MakeMpeg1(8, 8, Enumerable.Range(0, 10).Select(i => new Picture(30 + n * 50, 100 + n, 150 + n)).ToArray()),
            VideoHeader(16, 16, 10, 1, 10, 8))).ToArray();
        Parallel.For(0, 4, n =>
        {
            for (int round = 0; round < 60; round++)
            {
                var p = new VideoPlayback(UsmVideo.Open(new Watched(films[n])), loop: true, owns: true);
                Assert.That(p.WaitFirstFrame(5000), Is.True);
                for (int k = 0; k < 6; k++)
                    if (p.Update(k * 0.1) is { } f)
                        Assert.That((f.Y.All(b => b == 30 + n * 50), f.Cb.All(b => b == 100 + n), f.Cr.All(b => b == 150 + n)), Is.EqualTo((true, true, true)));
                p.End();
            }
        });
    }

    /// <summary>Every item film of the data, and the movies with sound or subtitles among the common ones up to 40 MB: the stream from the
    /// pack gives the elementary stream, the header, the sound and the subtitles the whole read gives; every tenth decodes to the same
    /// first pictures, and starts over.</summary>
    [Test]
    [GameData]
    public void EveryItemFilmStreamsAsItReads()
    {
        using var packs = new PackSet(DataSets.Dir());
        int films = 0, withSound = 0, withText = 0;
        var entries = MovieFiles.ArchivesOf(DataSets.Dir()).Where(a => !a.EndsWith("Emotion", StringComparison.Ordinal)).SelectMany(archive => packs.List(archive)
            .Where(n => n.EndsWith(".usm", StringComparison.OrdinalIgnoreCase)).OrderBy(n => n, StringComparer.Ordinal).Select((entry, i) => (archive, entry, i))).ToArray();
        Parallel.ForEach(entries, new ParallelOptions { MaxDegreeOfParallelism = 4 }, e =>
        {
            var (archive, entry, index) = e;
            using var stream = packs.OpenRead(archive, entry);
            Assert.That(stream.CanSeek, Is.True, entry);
            if (!archive.EndsWith("Item", StringComparison.Ordinal) && stream.Length > 40 << 20) return;
            var bytes = packs.Read(archive, entry);
            Assert.That(stream.Length, Is.EqualTo(bytes.Length), entry);
            var want = UsmVideo.Open(bytes);
            using var got = UsmVideo.Open(stream);
            Assert.That(got == null, Is.EqualTo(want == null), entry);
            if (want == null) return;
            Interlocked.Increment(ref films);
            if (want.HasAudio) Interlocked.Increment(ref withSound);
            if (want.File.Subtitles.Count > 0) Interlocked.Increment(ref withText);
            Assert.That((got.Width, got.Height, got.FrameRate, got.FrameCount, got.Decoder.IntraDcPrecision),
                Is.EqualTo((want.Width, want.Height, want.FrameRate, want.FrameCount, want.Decoder.IntraDcPrecision)), entry);
            SameFile(got.File, want.File, entry);

            using var pieces = new UsmReader(packs.OpenRead(archive, entry));
            pieces.Follow(want.Stream.Channel);
            var data = want.Stream.Data.AsSpan(0, want.Stream.Length);
            var room = new byte[1 << 20];
            int at = 0;
            for (int n; (n = pieces.Next()) > 0; at += n)
            {
                pieces.Read(room.AsSpan(0, n));
                if (at + n > data.Length || !room.AsSpan(0, n).SequenceEqual(data.Slice(at, n))) Assert.Fail($"{entry}: the pictures' bytes from {at}");
            }
            Assert.That(at, Is.EqualTo(data.Length), entry);

            if (index % 10 != 0) return;
            for (int round = 0; round < 2; round++)
            {
                for (int i = 0; i < 25; i++) Same(got.Next(), want.Next(), $"{entry}, picture {i}");
                got.Rewind();
                want.Rewind();
            }
        });
        TestContext.Out.WriteLine($"{films} films, {withSound} with sound, {withText} with subtitles");
        Assert.That(films, Is.GreaterThan(200));
        Assert.That(withSound, Is.GreaterThan(0));
        Assert.That(withText, Is.GreaterThan(0));
    }
}
