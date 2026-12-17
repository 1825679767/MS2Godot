using System.Diagnostics;
using Ms2.Audio;
using NUnit.Framework;

namespace Ms2.Audio.Tests;

/// <summary>
/// The field music resolves a segment (<see cref="SoundLibrary.ResolveSegment"/>) on the main thread and makes it ready on a
/// pool thread. The resolve reads no payload: the pool thread's first <see cref="SoundClip.Mp3"/> read does, the same bytes
/// as the bank's payload. Before, the resolve read the whole payload in the frame (BGM4's 230 s login loop is 4.5 MB: 40 to
/// 53 ms frames at a field's first music). The next segment of a chain is made ready when its predecessor enters its last
/// <see cref="MusicPlaybackGuard.PredecodeLeadSeconds"/> seconds, so the read plus the frame scan must fit well inside that lead.
/// </summary>
[NonParallelizable]
[DataFixture]
public class MusicSegmentPayloadTests
{
    static SoundLibrary Library()
    {
        var dir = Path.Combine(DataSets.Dir(), "Sound");
        if (!File.Exists(Path.Combine(dir, "MS2Sound.fev"))) Assert.Ignore($"no Sound/MS2Sound.fev under {DataSets.Var}");
        return SoundLibrary.Shared(dir);
    }

    /// <summary>The music segments that resolve, largest payload first.</summary>
    static List<(MusicSegment Seg, FsbSample Sample)> BySize(SoundLibrary lib) => lib.Fev.MusicSegments
        .Where(s => !string.IsNullOrEmpty(s.Bank) && lib.ResolveSegment(s) != null)
        .Select(s => (s, lib.Bank(s.Bank).Samples[s.Index]))
        .OrderByDescending(x => x.Item2.DataSize).ThenBy(x => x.s.Id).ToList();

    [Test, GameData]
    public void ResolvingASegmentReadsNoPayload()
    {
        var lib = Library();
        var list = BySize(lib);
        Assert.That(list, Is.Not.Empty);
        var read = list.Select(x => lib.ResolveSegment(x.Seg)).Where(c => c.PayloadRead).Select(c => c.Name).ToList();
        Assert.That(read, Is.Empty, "segments whose resolve read the payload");

        // the first read is the bank's payload, byte for byte: the same amount read as before, only not in the resolve
        var (seg, sample) = list[0];
        var clip = lib.ResolveSegment(seg);
        var mp3 = clip.Mp3;
        Assert.That(clip.PayloadRead, Is.True);
        Assert.That(mp3.LongLength, Is.EqualTo(sample.DataSize), $"segment {seg.Id} {clip.Name}");
        Assert.That(mp3, Is.EqualTo(lib.Bank(seg.Bank).ReadPayload(sample)), $"segment {seg.Id} {clip.Name}");
        TestContext.Progress.WriteLine($"{DataSets.Var}: {list.Count} segments, none read at resolve; largest segment {seg.Id} {clip.Name} {sample.DataSize / 1048576.0:0.00} MB");
    }

    /// <summary>
    /// The pool thread's work for the five largest payloads (the payload read, now there, and <see cref="MpegStream.Open"/>,
    /// the frame scan a streamed segment plays from) takes under a quarter of the predecode lead each, so the next segment
    /// of a chain is ready before its predecessor ends (no gap at the change) and a cue's first segment starts as soon as before.
    /// </summary>
    [Test, GameData]
    public void TheLargestSegmentsAreReadyWellInsideThePredecodeLead()
    {
        var lib = Library();
        double limitMs = MusicPlaybackGuard.PredecodeLeadSeconds * 1000 / 4;
        var lines = new List<string>();
        double worst = 0;
        foreach (var (seg, sample) in BySize(lib).Take(5))
        {
            var clip = lib.ResolveSegment(seg);
            var watch = Stopwatch.StartNew();
            var stream = MpegStream.Open(clip.Mp3);
            double ms = watch.Elapsed.TotalMilliseconds;
            Assert.That(stream, Is.Not.Null, $"segment {seg.Id} {clip.Name}");
            Assert.That(stream.Seconds + 1e-9, Is.GreaterThanOrEqualTo(clip.Seconds), $"segment {seg.Id} {clip.Name}");
            worst = Math.Max(worst, ms);
            lines.Add($"  segment {seg.Id} {clip.Name}: {sample.DataSize / 1048576.0:0.00} MB, {stream.Seconds:0.0} s, read + open {ms:0.0} ms");
        }
        TestContext.Progress.WriteLine($"{DataSets.Var}: worst {worst:0.0} ms of {limitMs:0} ms\n{string.Join("\n", lines)}");
        Assert.That(worst, Is.LessThan(limitMs));
    }

    /// <summary>
    /// A cue's start (<see cref="SoundLibrary.ResolveCueStart"/>) opens the banks of every segment the cue can reach off the
    /// calling thread, so the later segments' resolves (the predecode, on the main thread) open none: before, a cue whose
    /// segments sit in two banks (BGM2's Tria, BGM3's bridge) read the second bank's sample table in the frame of the
    /// predecode. Each cue on a fresh library (no bank open yet).
    /// </summary>
    [Test, GameData]
    public void ACuesStartOpensTheBanksOfItsLaterSegments()
    {
        var dir = Path.Combine(DataSets.Dir(), "Sound");
        var shared = Library();
        bool onDisk(string bank)
        {
            try { return shared.Bank(bank) != null; }
            catch (FileNotFoundException) { return false; }
        }
        int cues = 0, multi = 0;
        var late = new List<string>();
        foreach (var id in shared.Fev.CueIds.OrderBy(i => i))
        {
            var cue = shared.Fev.GetMusicCue(id);
            var start = shared.Fev.GetMusicSegment(cue.StartSegmentId) ?? cue.Segments.FirstOrDefault();
            if (start == null) continue;
            var lib = new SoundLibrary(dir);
            if (lib.ResolveCueStart(cue, start) == null) continue;
            cues++;
            Assert.That(lib.CueBanksOpening.Wait(TimeSpan.FromSeconds(30)), Is.True, $"cue {cue.Id}: its banks did not open");
            var named = lib.CueSegments(cue).Select(s => s.Bank).Where(b => !string.IsNullOrEmpty(b))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var notOpen = named.Where(b => !lib.BankOpen(b)).ToList();   // checked before onDisk opens any on the shared library
            if (named.Count(onDisk) > 1) multi++;
            late.AddRange(notOpen.Where(onDisk).Select(b => $"cue {cue.Id} ({cue.Name}): {b}"));
        }
        TestContext.Progress.WriteLine($"{DataSets.Var}: {cues} cues started, {multi} reach segments in more than one bank");
        Assert.That(cues, Is.GreaterThan(0));
        Assert.That(late, Is.Empty, "banks a cue's later segment would open at its resolve");
    }

    /// <summary>
    /// A cue's first segment is read ahead before its start (<see cref="SoundLibrary.ReadAheadCueStart"/>: the login music
    /// at the process start, a field's music at the start of its load) and the next cue start takes that clip, its payload
    /// read, so the pool work of the cue start (the frame scan) finishes inside the frame that starts it (the login screen's
    /// build, the field's load end). Before, the cue start's pool work read the payload (up to 4.3 MB) and missed that
    /// frame's end; the music waited out the next, long frame. The read ahead is the cue start's one read (the same bytes)
    /// for the next cue start only: a start without one reads at its own decode, and a read ahead of another cue is dropped
    /// there. A read ahead after a cue start (a field's, after the login music started) is taken by the next start; before,
    /// only the process's first cue start took one. The cue whose start segment has the largest payload, on a fresh library.
    /// </summary>
    [Test, GameData]
    public void TheNextCueStartTakesItsSegmentReadAhead()
    {
        var dir = Path.Combine(DataSets.Dir(), "Sound");
        var shared = Library();
        MusicSegment Start(MusicCue c) => shared.Fev.GetMusicSegment(c.StartSegmentId) ?? c.Segments.FirstOrDefault();
        var cues = shared.Fev.CueIds.Select(id => shared.Fev.GetMusicCue(id))
            .Where(c => c != null && Start(c) is { } s && shared.ResolveSegment(s) != null)
            .OrderByDescending(c => shared.Bank(Start(c).Bank).Samples[Start(c).Index].DataSize).ThenBy(c => c.Id).ToList();
        Assert.That(cues, Has.Count.GreaterThan(1));
        var (cue, other) = (cues[0], cues.First(c => Start(c).Id != Start(cues[0]).Id));
        var start = Start(cue);
        var sample = shared.Bank(start.Bank).Samples[start.Index];

        var lib = new SoundLibrary(dir);
        var watch = Stopwatch.StartNew();
        lib.ReadAheadCueStart(cue.Id);
        double readMs = watch.Elapsed.TotalMilliseconds;
        var clip = lib.ResolveCueStart(cue, start);
        Assert.That(clip.PayloadRead, Is.True, $"cue {cue.Id}: its start segment {start.Id} was not read ahead");
        Assert.That(clip.Mp3, Is.EqualTo(lib.Bank(start.Bank).ReadPayload(sample)), $"segment {start.Id} {clip.Name}");
        watch.Restart();
        Assert.That(MpegStream.Open(clip.Mp3), Is.Not.Null);
        double openMs = watch.Elapsed.TotalMilliseconds;
        Assert.That(lib.ResolveCueStart(cue, start).PayloadRead, Is.False, "the read ahead is for the next cue start only");

        // a field's music: read ahead after the login music's start, taken by the next start
        var otherStart = Start(other);
        lib.ReadAheadCueStart(other.Id);
        var next = lib.ResolveCueStart(other, otherStart);
        Assert.That(next.PayloadRead, Is.True, $"cue {other.Id}: a read ahead after a cue start was not taken by the next one");
        Assert.That(next.Mp3, Is.EqualTo(lib.Bank(otherStart.Bank).ReadPayload(shared.Bank(otherStart.Bank).Samples[otherStart.Index])),
            $"segment {otherStart.Id} {next.Name}");

        // a read ahead of another cue is dropped at the next cue start, and not kept for a later one
        lib.ReadAheadCueStart(other.Id);
        Assert.That(lib.ResolveCueStart(cue, start).PayloadRead, Is.False, "another cue's segment read ahead taken");
        Assert.That(lib.ResolveCueStart(other, otherStart).PayloadRead, Is.False, "the dropped read ahead kept");
        TestContext.Progress.WriteLine($"{DataSets.Var}: cue {cue.Id} segment {start.Id} {clip.Name} {sample.DataSize / 1048576.0:0.00} MB, " +
            $"read ahead (with the bank open) {readMs:0.0} ms, frame scan at the cue start {openMs:0.0} ms; next cue {other.Id} {next.Name}");
    }

    /// <summary>
    /// A read ahead's token (<see cref="SoundLibrary.BeginReadAhead"/>) is taken on the main thread before the pool work is
    /// queued, so a read ahead that resolves late never keeps a clip a later start did not ask for: (a) a cue start after the
    /// token (the cue started before the pool thread ran) leaves the read ahead nothing to keep and nothing to read; (b) an
    /// earlier load's read ahead still resolving never replaces the next load's; (c) a load that ended without its cue
    /// start drops its read ahead (<see cref="SoundLibrary.DropReadAhead(long)"/>), so the next cue start reads its own, and
    /// a drop by a superseded token leaves the newer read ahead. Before, the pool work took its snapshot when it ran: (a)
    /// kept and read the clip (up to 4.3 MB held until the next cue start), (b) replaced the newer clip, and (c) had no drop.
    /// The two cues with the smallest start segments, on a fresh library.
    /// </summary>
    /// <summary>A clip's payload is read under its lock and read outside it (the double check of <see cref="SoundClip.Mp3"/>,
    /// <see cref="SoundClip.PayloadRead"/>): the field is volatile, so a reader on another thread that sees the array sees
    /// its bytes.</summary>
    [Test]
    public void TheReadPayloadIsPublishedToReadersOutsideItsLock()
    {
        var f = typeof(SoundClip).GetField("mp3", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.That(f, Is.Not.Null, "SoundClip.mp3");
        Assert.That(f!.GetRequiredCustomModifiers(), Does.Contain(typeof(System.Runtime.CompilerServices.IsVolatile)), "mp3 is volatile");
    }

    [Test, GameData]
    public void AStaleReadAheadKeepsNothing()
    {
        var dir = Path.Combine(DataSets.Dir(), "Sound");
        var shared = Library();
        MusicSegment Start(MusicCue c) => shared.Fev.GetMusicSegment(c.StartSegmentId) ?? c.Segments.FirstOrDefault();
        var cues = shared.Fev.CueIds.Select(id => shared.Fev.GetMusicCue(id))
            .Where(c => c != null && Start(c) is { } s && shared.ResolveSegment(s) != null)
            .OrderBy(c => shared.Bank(Start(c).Bank).Samples[Start(c).Index].DataSize).ThenBy(c => c.Id).ToList();
        Assert.That(cues, Has.Count.GreaterThan(1));
        var (cue, other) = (cues[0], cues.First(c => Start(c).Id != Start(cues[0]).Id));
        var (start, otherStart) = (Start(cue), Start(other));
        var lib = new SoundLibrary(dir);

        // (a) the token, then a cue start, then the pool work: nothing kept, no payload read
        long a = SoundLibrary.BeginReadAhead();
        lib.ResolveCueStart(other, otherStart);
        long reads = SoundLibrary.ReadAheadReads;
        lib.ReadAheadCueStart(cue.Id, a);
        Assert.That(SoundLibrary.ReadAheadReads, Is.EqualTo(reads), "a stale read ahead read its payload");
        Assert.That(lib.ResolveCueStart(cue, start).PayloadRead, Is.False, "a stale read ahead kept its clip");

        // (b) load A's read ahead, then load B's; A's pool work runs last and keeps nothing
        long first = SoundLibrary.BeginReadAhead();
        long second = SoundLibrary.BeginReadAhead();
        lib.ReadAheadCueStart(cue.Id, second);
        lib.ReadAheadCueStart(other.Id, first);
        Assert.That(lib.ResolveCueStart(cue, start).PayloadRead, Is.True, "an earlier load's read ahead replaced the next load's");

        // (c) a load dropped without its cue start: the next cue start reads its own
        long dropped = SoundLibrary.BeginReadAhead();
        lib.ReadAheadCueStart(cue.Id, dropped);
        SoundLibrary.DropReadAhead(dropped);
        Assert.That(lib.ResolveCueStart(cue, start).PayloadRead, Is.False, "a dropped read ahead was taken");
        long old = SoundLibrary.BeginReadAhead();
        long kept = SoundLibrary.BeginReadAhead();
        lib.ReadAheadCueStart(cue.Id, kept);
        SoundLibrary.DropReadAhead(old);
        Assert.That(lib.ResolveCueStart(cue, start).PayloadRead, Is.True, "a superseded token's drop dropped the newer read ahead");
        lib.ReadAheadCueStart(cue.Id);
        SoundLibrary.DropReadAhead();
        Assert.That(lib.ResolveCueStart(cue, start).PayloadRead, Is.False, "the session's drop left the read ahead");

        // another library's read ahead is not this library's
        new SoundLibrary(dir).ReadAheadCueStart(cue.Id);
        Assert.That(lib.ResolveCueStart(cue, start).PayloadRead, Is.False, "another library's read ahead was taken");
        TestContext.Progress.WriteLine($"{DataSets.Var}: cue {cue.Id} segment {start.Id}, other cue {other.Id} segment {otherStart.Id}");
    }
}
