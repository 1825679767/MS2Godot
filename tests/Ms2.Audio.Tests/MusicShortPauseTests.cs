using System.Collections.Concurrent;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Audio.Tests;

/// <summary>
/// The Sound tab's shorter pause between songs (<see cref="MusicController.SkipLongPauses"/>, <see cref="MusicLongPause"/>),
/// over every cue of MS2Sound.fev in both data sets. The client's schedule is the reference: a controller that never heard of
/// the option, walked as the client's callback walks it.
/// </summary>
[NonParallelizable]
[DataFixture]
public class MusicShortPauseTests
{
    const int Steps = 10;

    /// <summary>The longest quiet a song may have with the option on (the songs' own endings and starts reach 7.4 s).</summary>
    const double MostQuiet = 8.0;

    static SoundLibrary Library()
    {
        var dir = Path.Combine(DataSets.Dir(), "Sound");
        if (!File.Exists(Path.Combine(dir, "MS2Sound.fev"))) Assert.Ignore("no Sound/MS2Sound.fev under the data");
        return SoundLibrary.Shared(dir);
    }

    static MusicCue[] Cues(SoundLibrary lib) =>
        lib.Fev.CueIds.OrderBy(i => i).Select(lib.Fev.GetMusicCue).Where(c => c.Segments.Count > 0).ToArray();

    static readonly ConcurrentDictionary<SoundLibrary, Dictionary<int, bool>> measured = new();   // by library: a memo of its files

    /// <summary>Every segment a cue can reach, measured as the field player measures it.</summary>
    static Dictionary<int, bool> Pauses(SoundLibrary lib) => measured.GetOrAdd(lib, static l =>
    {
        var segs = Cues(l).SelectMany(l.CueSegments).DistinctBy(s => s.Id).ToArray();
        var found = new ConcurrentDictionary<int, bool>();
        Parallel.ForEach(segs, new ParallelOptions { MaxDegreeOfParallelism = 4 },
            s => found[s.Id] = MusicLongPause.Measure(l.ResolveSegment(s)));
        return new Dictionary<int, bool>(found);
    });

    static MusicController Controller(SoundLibrary lib, bool on)
    {
        var mc = new MusicController(lib.Fev) { SkipLongPauses = on };
        foreach (var (id, pause) in Pauses(lib)) mc.SetLongPause(id, pause);
        return mc;
    }

    /// <summary>The segments a cue plays and parameter 5 as each one plays; -1 where the music ends.</summary>
    static List<(int Seg, float Param)> Walk(MusicController mc, int cue, float param, int steps = Steps)
    {
        mc.ResetMusicState();
        var path = new List<(int, float)>();
        if (!mc.PlayFieldBgm(new FieldBgmSpec(BgmId: cue, BgmParam: MusicController.IntermissionParamId, BgmValue: param))) return path;
        for (int i = 0; i < steps; i++)
        {
            mc.OnSegmentStarted();
            mc.TryGetMusicParameter(MusicController.IntermissionParamId, out float p5);
            path.Add((mc.CurrentSegment.Id, p5));
            var peeked = mc.PeekNextSegment();
            Assert.That(mc.AdvanceSegment(), Is.SameAs(peeked), $"cue {cue}: the segment read ahead is the one that plays");
            if (peeked == null) { path.Add((-1, 0f)); break; }
        }
        return path;
    }

    [Test]
    [GameData]
    public void OffEveryCuePlaysTheClientsSchedule()
    {
        var lib = Library();
        var client = new MusicController(lib.Fev);
        var off = Controller(lib, on: false);
        foreach (var cue in Cues(lib))
            foreach (float param in new[] { 0f, 10f })
                Assert.That(Walk(off, cue.Id, param), Is.EqualTo(Walk(client, cue.Id, param)), $"cue {cue.Id} from {param}");
        Assert.That(off.TryBeginMeasure(Cues(lib)[0].Segments[0]), Is.False, "off reads no sample");
    }

    [Test]
    [GameData]
    public void OnTheLongPausesAreGoneAndEveryOtherCueIsUnchanged()
    {
        var lib = Library();
        var pauses = Pauses(lib);
        var client = new MusicController(lib.Fev);
        var on = Controller(lib, on: true);
        var quiet = new ConcurrentDictionary<int, (double Lead, double Trail)>();
        var changed = new List<int>();
        double worst = 0;
        int worstCue = 0;
        foreach (var cue in Cues(lib))
        {
            var was = Walk(client, cue.Id, 0f, Steps * 2);
            var now = Walk(on, cue.Id, 0f, Steps);
            Assert.That(now, Is.EqualTo(was.Where(s => s.Seg < 0 || !pauses[s.Seg]).Take(now.Count)), $"cue {cue.Id}: the same segments and parameters without the pauses");
            if (!was.Exists(s => s.Seg >= 0 && pauses[s.Seg]))
            {
                Assert.That(now, Is.EqualTo(was.Take(now.Count)), $"cue {cue.Id} has no long pause");
                continue;
            }
            changed.Add(cue.Id);
            Parallel.ForEach(now.Where(s => s.Seg >= 0).Select(s => s.Seg).Distinct().Where(s => !quiet.ContainsKey(s)).ToArray(),
                new ParallelOptions { MaxDegreeOfParallelism = 4 }, s => quiet[s] = Edges(lib.ResolveSegment(lib.Fev.GetMusicSegment(s))));
            for (int i = 1; i < now.Count && now[i].Seg >= 0; i++)
            {
                double gap = quiet[now[i - 1].Seg].Trail + quiet[now[i].Seg].Lead;
                if (gap > worst) (worst, worstCue) = (gap, cue.Id);
            }
        }
        TestContext.Out.WriteLine($"{changed.Count} cues lose their long pause; longest quiet left {worst:F2} s (cue {worstCue})");
        Assert.That(changed, Has.Count.GreaterThanOrEqualTo(51));
        Assert.That(changed, Has.No.Member(102).And.No.Member(113), "authored bridges of 2.5 and 5.0 s");
        Assert.That(worst, Is.GreaterThan(0).And.LessThan(MostQuiet));
    }

    /// <summary>The seconds a segment is quiet (50 ms under -60 dBFS rms) at its start and at its end.</summary>
    static (double Lead, double Trail) Edges(SoundClip clip)
    {
        var stream = MpegStream.Open(clip.Mp3);
        int step = stream.Rate / 20;
        var buf = new float[step * 2];
        var cursor = new MpegStreamCursor(stream, 0, false);
        double lead = 0;
        while (!cursor.Ended && Quiet(cursor, buf, step)) lead = (double)cursor.Position / stream.Rate;
        cursor.Seek(Math.Max(0, stream.Frames - 15L * stream.Rate));
        long loud = cursor.Position;
        while (!cursor.Ended)
            if (!Quiet(cursor, buf, step)) loud = cursor.Position;
        return (lead, (double)(stream.Frames - loud) / stream.Rate);
    }

    static bool Quiet(MpegStreamCursor cursor, float[] buf, int step)
    {
        int n = cursor.Read(buf, step);
        double sum = 0;
        for (int i = 0; i < n * 2; i++) sum += buf[i] * buf[i];
        return Math.Sqrt(sum / Math.Max(1, n * 2)) < 0.001;
    }

    [Test]
    [GameData]
    public void TheRuleReadsTheSampleNotItsName()
    {
        var lib = Library();
        var pauses = Pauses(lib);
        SoundClip Clip(int cue, int at) =>
            lib.ResolveSegment(lib.Fev.GetMusicSegment(Walk(new MusicController(lib.Fev), cue, 0f)[at].Seg));

        var pause = Clip(35, 1);
        Assert.That(pause.Seconds, Is.GreaterThan(30));
        Assert.That(MusicLongPause.Measure(pause), Is.True);
        Assert.That(MusicLongPause.Measure(Clip(35, 0)), Is.False, "the song");
        Assert.That(MusicLongPause.Measure(null), Is.False);

        var brief = Clip(102, 0);
        Assert.That(brief.Seconds, Is.LessThan(MusicLongPause.MinSeconds));
        Assert.That(MusicLongPause.Measure(brief), Is.False);
        Assert.That(brief.PayloadRead, Is.False, "too short by its header: its samples are not read");

        foreach (var cue in Cues(lib))
        {
            var start = lib.Fev.GetMusicSegment(cue.StartSegmentId) ?? cue.Segments[0];
            Assert.That(pauses[start.Id], Is.False, $"cue {cue.Id} starts with music");
        }
    }

    [Test]
    [GameData]
    public void TheSwitchTakesEffectAtTheSongsEndOrDuringThePause()
    {
        var lib = Library();
        var mc = Controller(lib, on: false);
        mc.PlayFieldBgm(new FieldBgmSpec(BgmId: 35, BgmParam: MusicController.IntermissionParamId, BgmValue: 0f));
        mc.OnSegmentStarted();
        var song = mc.CurrentSegment;
        var pause = mc.PeekNextSegment();
        Assert.That(mc.IsLongPause(pause), Is.True);

        // during the song: only what follows it changes, both ways
        mc.SkipLongPauses = true;
        Assert.That(mc.CurrentSegment, Is.SameAs(song));
        Assert.That(mc.ShouldLeavePause, Is.False, "the song plays to its end");
        Assert.That(mc.PeekNextSegment(), Is.SameAs(song));
        mc.SkipLongPauses = false;
        Assert.That(mc.PeekNextSegment(), Is.SameAs(pause));

        // during the pause: it is left for the song, whose own end still finds the pause
        Assert.That(mc.AdvanceSegment(), Is.SameAs(pause));
        mc.OnSegmentStarted();
        Assert.That(mc.ShouldLeavePause, Is.False, "off: the pause plays");
        mc.SkipLongPauses = true;
        Assert.That(mc.ShouldLeavePause, Is.True);
        Assert.That(mc.AdvanceSegment(), Is.SameAs(song));
        mc.OnSegmentStarted();
        Assert.That(mc.ShouldLeavePause, Is.False);

        // songs in a row without the pause, then off again: the pause is back at the song's end
        for (int i = 0; i < 3; i++)
        {
            Assert.That(mc.AdvanceSegment(), Is.SameAs(song));
            mc.OnSegmentStarted();
        }
        mc.SkipLongPauses = false;
        Assert.That(mc.AdvanceSegment(), Is.SameAs(pause));
        mc.OnSegmentStarted();
        Assert.That(mc.AdvanceSegment(), Is.SameAs(song));
    }

    [Test]
    [GameData]
    public void AnUnmeasuredPauseAndAFadingCueKeepTheirPause()
    {
        var lib = Library();
        var mc = new MusicController(lib.Fev) { SkipLongPauses = true };
        mc.PlayFieldBgm(new FieldBgmSpec(BgmId: 35, BgmParam: MusicController.IntermissionParamId, BgmValue: 0f));
        mc.OnSegmentStarted();
        var song = mc.CurrentSegment;
        var pause = mc.PeekNextSegment();
        Assert.That(pause, Is.Not.SameAs(song), "not measured yet: the pause plays");
        Assert.That(mc.TryBeginMeasure(pause), Is.True);
        Assert.That(mc.TryBeginMeasure(pause), Is.False, "measured once");
        Assert.That(mc.TryBeginMeasure(null), Is.False);
        Assert.That(mc.PeekNextSegment(), Is.SameAs(pause), "still measuring");
        mc.SetLongPause(pause.Id, MusicLongPause.Measure(lib.ResolveSegment(pause)));
        Assert.That(mc.PeekNextSegment(), Is.SameAs(song));
        Assert.That(mc.NextSegmentOf(song), Is.SameAs(pause), "a voice that fades out goes on into its own pause");

        Assert.That(Alloc.Least(() =>
        {
            for (int i = 0; i < 1000; i++)
            {
                _ = mc.PeekNextSegment();
                _ = mc.ShouldLeavePause;
                _ = mc.TryBeginMeasure(song) && mc.TryBeginMeasure(pause);
            }
        }), Is.EqualTo(0), "per frame");
    }
}
