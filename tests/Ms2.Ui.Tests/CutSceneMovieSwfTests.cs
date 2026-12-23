using System.Text.RegularExpressions;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The cut scene movie pane's swf movies (uicutscenemovie, needs MS2_DATA): UICutSceneMovie::PlaySwf calls the movie's
/// playSwfMovie(path), the movie's Loader loads the second movie, and at its last frame the movie calls onSwfStop (Exit).</summary>
[DataFixture]
public class CutSceneMovieSwfTests
{
    static readonly Regex SceneMovie = new(@"<action\s+name=""PlaySceneMovie""[^>]*?fileName=[""'](?<f>[^""']*\.swf)[""']", RegexOptions.IgnoreCase);
    internal static readonly string[] NotShipped = { "Royal_IshuraRemember.swf", "Starlight_expedition.swf", "Kritias_EpicCutScene_second_01.swf" };

    internal static (PackSet packs, MovieSource src) Open()
    {
        var packs = TestData.Packs(DataSets.Dir());
        return (packs, TestData.SweepSource(packs, "uicutscenemovie"));   // the caller's: the scene movies it plays go with it
    }

    internal static SortedSet<string> SwfPaths(PackSet packs)
    {
        var set = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in packs.List("Xml").Where(n => n.StartsWith("trigger/", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".xml")))
        {
            var text = System.Text.Encoding.UTF8.GetString(packs.Read("Xml", n));
            if (!text.Contains(".swf", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (Match m in SceneMovie.Matches(text)) set.Add(m.Groups["f"].Value);
        }
        return set;
    }

    /// <summary>Opens the pane (the movie plus its controller) as the HUD does. <paramref name="started"/> runs before the movie loads,
    /// as the HUD's pane opens after the movie's Start.</summary>
    internal static (CutSceneMovieController c, CutSceneMovie state, Runtime rt, Player p, List<IOutPacket> sent) Pane(MovieSource src, PackSet packs, Action<CutSceneMovie> started = null)
    {
        var sent = new List<IOutPacket>();
        var state = new CutSceneMovie(sent.Add);
        started?.Invoke(state);
        var c = new CutSceneMovieController(state);
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
        return (c, state, rt, p, sent);
    }

    [Test]
    [GameData]
    public void ABlackstarMovieLoadsAndReachesItsEnd()
    {
        var (packs, src) = Open();
        var (c, state, rt, p, sent) = Pane(src, packs);
        Assert.That(c.Loaded, Is.True, "the movie's CutSceneMovie entity is there");
        state.Start("Cut_Blackstar_Crash.swf", 7);
        c.Play(state.Path);
        int ticks = 0;
        for (; ticks < 6000 && c.SwfStops == 0; ticks++) p.Tick();
        Assert.That(rt.Errors, Is.Empty);
        Assert.That(c.SwfStops, Is.EqualTo(1), $"the movie stopped itself after {ticks} frames");
        Assert.That(sent, Has.Count.EqualTo(1), "Exit with a cut scene id sends the trigger request");
        TestContext.Out.WriteLine($"Cut_Blackstar_Crash stopped after {ticks} frames");
    }

    /// <summary>The field left while the swf plays (its trigger with it): at the last frame, a black one, the pane goes by itself. It waited
    /// for the left field's stop, so the screen stayed black until a relog.</summary>
    [Test]
    [GameData]
    public void AMovieOfALeftFieldGoesAtItsLastFrame()
    {
        var (packs, src) = Open();
        var (c, state, rt, p, sent) = Pane(src, packs);
        state.Start("Cut_Blackstar_Crash.swf", 1);
        c.Play(state.Path);
        for (int i = 0; i < 60; i++) p.Tick();
        state.FieldLeft();
        Assert.That(state.IsPlaying, Is.True);
        for (int i = 0; i < 6000 && c.SwfStops == 0; i++) p.Tick();
        Assert.That((c.SwfStops, state.IsPlaying, sent.Count), Is.EqualTo((1, false, 0)));
        bool gone = false;
        c.HideComplete += () => gone = true;
        c.Stop();                                   // the HUD's, on the state's stop
        for (int i = 0; i < 300 && !gone; i++) p.Tick();
        Assert.That(gone, Is.True, "the pane's hide ran to its end");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>Whole list: every swf movie the trigger scripts play loads into the pane's Loader, draws (the Loader holds a
    /// display list) and reaches its last frame, where the movie calls onSwfStop; the pane's Exit sends the request once. The
    /// ones the data set does not ship (NotShipped) load nothing: the client's loader gets an error and the pane waits.</summary>
    [Test]
    [GameData]
    public void EveryTriggerSwfMovieLoadsAndReachesItsEnd()
    {
        var (packs, src) = Open();
        var paths = SwfPaths(packs);
        Assert.That(paths, Is.Not.Empty);
        var bad = new List<string>();
        foreach (var path in paths)
        {
            var gfx = Path.ChangeExtension(Path.GetFileName(path), ".gfx").ToLowerInvariant();
            var shipped = packs.FindByFileName("Resource/Gfx", gfx) != null;
            if (!shipped && !NotShipped.Contains(path, StringComparer.OrdinalIgnoreCase)) bad.Add($"{path}: not shipped and not in the known list");
            var (c, state, rt, p, sent) = Pane(TestData.SweepSource(packs, path), packs);
            state.Start(path, 9);
            c.Play(path);
            int ticks = 0;
            for (; ticks < 20000 && c.SwfStops == 0; ticks++) p.Tick();
            var content = Rt.IsNullish(c.Host.Get(c.Host.Get(c.Host.Entity, "m_swfLoader"), "content")) ? "no content" : "content";
            TestContext.Out.WriteLine($"{path}: {(shipped ? "shipped" : "not shipped")}, stops {c.SwfStops} after {ticks} frames, {content}, errors {rt.Errors.Count}{(shipped ? $", movie {Ms2.Swf.SwfMovie.Parse(packs.Read("Resource/Gfx", packs.FindByFileName("Resource/Gfx", gfx))).FrameRate} fps, pane {p.FrameRate} fps" : "")}");
            if (!shipped) { if (c.SwfStops != 0) bad.Add($"{path}: not shipped but stopped"); continue; }
            if (c.SwfStops != 1) bad.Add($"{path}: no onSwfStop in {ticks} frames");
            else if (sent.Count != 1) bad.Add($"{path}: {sent.Count} sends");
            if (rt.Errors.Count > 0) bad.Add($"{path}: {rt.Errors.Count} errors, e.g. {rt.Errors[0]}");
        }
        Assert.That(bad, Is.Empty, string.Join("\n", bad));
    }

    /// <summary>Whole list. The client's Scaleform runs every timeline of a movie on the one FrameTime of its level-0 movie
    /// (MovieImpl::SetLevelMovie, sfr_gfx_01i.cpp:3177; Advance, :4061-4104), main.gfx's 60 here. The pane's controller plays the loaded
    /// swf at its own rate on the sound's clock (<see cref="CutSceneMovieController.StepSwf"/>), so the pane holds the swf's own length,
    /// which is its sound's length within a third of a second (the Blackstar GMS2 sound is 0.30 s shorter than its frames). The end
    /// path is the client's: the movie's onPlayEnterFrame at currentFrame == totalFrames calls onSwfStop, and Exit sends the one
    /// Trigger request, on the host frame after the last own frame.</summary>
    [Test]
    [GameData]
    public void EverySwfCutSceneHoldsItsOwnLengthAndStopsAtItsSoundEnd()
    {
        var (packs, src) = Open();
        var bad = new List<string>();
        int checkedCount = 0;
        foreach (var path in SwfPaths(packs))
        {
            var entry = packs.FindByFileName("Resource/Gfx", Path.ChangeExtension(Path.GetFileName(path), ".gfx").ToLowerInvariant());
            if (entry == null) continue;
            var swf = Ms2.Swf.SwfMovie.Parse(packs.Read("Resource/Gfx", entry));
            // the drive's precondition: only the main timeline moves (a sprite of more frames would stay at the pane's rate)
            foreach (var ch in swf.Characters.Values)
                if (ch.Kind == Ms2.Swf.CharKind.Sprite && (ch.Timeline?.FrameCount ?? 0) > 1) bad.Add($"{path}: sprite {ch.Id} has {ch.Timeline.FrameCount} frames");
            var (c, state, rt, p, sent) = Pane(TestData.SweepSource(packs, path), packs);
            state.Start(path, 9);
            c.Play(path);
            c.SwfFrameRate = swf.FrameRate;
            int ticks = 0;
            double step = 1.0 / p.FrameRate;
            for (; ticks < 20000 && c.SwfStops == 0; ticks++) { p.Tick(); c.StepSwf(step); }
            double hold = ticks * step, own = swf.FrameCount / swf.FrameRate;
            double sound = Ms2.Audio.SwfStreamDecoder.Decode(swf)?.Seconds ?? 0;
            TestContext.Out.WriteLine($"{path}: {swf.FrameCount} frames at {swf.FrameRate} fps ({own:F2} s), sound {sound:F2} s, pane holds {hold:F2} s at {p.FrameRate} fps");
            // the Loader's content arrives on the tick after playSwfMovie; the stop comes on the host frame after the last own frame
            if (c.SwfStops != 1 || hold < own || hold > own + 3 * step) bad.Add($"{path}: stopped {c.SwfStops} after {hold:F3} s, expected {own:F3}..{own + 3 * step:F3}");
            if (sound > 0 && Math.Abs(hold - sound) > 0.35 + 3 * step) bad.Add($"{path}: holds {hold:F2} s, its sound is {sound:F2} s");
            if (sent.Count != 1 || sent[0] is not CutSceneExitTrigger { CutSceneId: 9 }) bad.Add($"{path}: {sent.Count} sends at the stop");
            if (rt.Errors.Count > 0) bad.Add($"{path}: {rt.Errors.Count} errors, e.g. {rt.Errors[0]}");
            // and only the last frame has a script: a frame the drive jumps over runs none
            if ((c.Host.Get(c.Host.Entity, "m_swfLoader") as AsLoader)?.content is not AsMovieClip content) bad.Add($"{path}: no loaded content");
            else foreach (int f in content.FrameScripts.Keys)
                    if (f < content.totalFrames - 1) bad.Add($"{path}: a frame script on frame {f} of {content.totalFrames}");
            checkedCount++;
        }
        Assert.That(checkedCount, Is.GreaterThan(0));
        Assert.That(bad, Is.Empty, string.Join("\n", bad));
    }

    static (CutSceneMovieController c, CutSceneMovie state, Runtime rt, Player p, List<IOutPacket> sent, Ms2.Swf.SwfMovie swf) Blackstar()
    {
        var (packs, src) = Open();
        var path = SwfPaths(packs).First(s => s.Contains("Blackstar", StringComparison.OrdinalIgnoreCase));
        var entry = packs.FindByFileName("Resource/Gfx", Path.ChangeExtension(Path.GetFileName(path), ".gfx").ToLowerInvariant());
        var swf = Ms2.Swf.SwfMovie.Parse(packs.Read("Resource/Gfx", entry));
        var (c, state, rt, p, sent) = Pane(src, packs);
        state.Start(path, 9);
        c.Play(path);
        c.SwfFrameRate = swf.FrameRate;
        return (c, state, rt, p, sent, swf);
    }

    /// <summary>The skip still works on an own-rate swf: the box's yes (Exit) sends the Trigger request while the movie plays, the
    /// server's stop hides the pane, and the movie's hide tween ends it (onHideComplete) with no swf stop of its own.</summary>
    [Test]
    [GameData]
    public void AnOwnRateSwfCutSceneStillSkipsAndHides()
    {
        var (c, state, rt, p, sent, swf) = Blackstar();
        double step = 1.0 / p.FrameRate;
        for (int i = 0; i < 5 * p.FrameRate; i++) { p.Tick(); c.StepSwf(step); }
        var content = (c.Host.Get(c.Host.Entity, "m_swfLoader") as AsLoader)?.content as AsMovieClip;
        Assert.That(content, Is.Not.Null);
        Assert.That(content.Frame, Is.InRange((int)(4.9 * swf.FrameRate), (int)(5.1 * swf.FrameRate)), "5 s in at the swf's own rate");
        state.Exit();
        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That(sent[0], Is.InstanceOf<CutSceneExitTrigger>());
        int hidden = 0;
        c.HideComplete += () => hidden++;
        state.Stop();
        c.Stop();
        Assert.That(c.Hiding, Is.True);
        for (int i = 0; i < 10 * p.FrameRate && hidden == 0; i++) { p.Tick(); c.StepSwf(step); }
        Assert.That(hidden, Is.EqualTo(1), "onHideComplete ends the pane");
        Assert.That(c.SwfStops, Is.Zero);
        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The sound sync is the client's AudioMaster one (sfr_gfx_08e.cpp:413-433). A sound that leads by more than 0.1 s moves
    /// the picture to it at once; a smaller drift does not. A picture that leads keeps its clock (the host moves the sound to it), so
    /// the pane never waits. After the sound's end the clock runs on the real delta to the last frame.</summary>
    [Test]
    [GameData]
    public void TheOwnRateClockCatchesUpALeadingSoundAndNeverWaitsForALateOne()
    {
        var (c, state, rt, p, sent, swf) = Blackstar();
        double step = 1.0 / p.FrameRate;
        for (int i = 0; i < 2 * p.FrameRate; i++) { p.Tick(); c.StepSwf(step); }
        var content = (c.Host.Get(c.Host.Entity, "m_swfLoader") as AsLoader)?.content as AsMovieClip;
        Assert.That(content, Is.Not.Null);
        Assert.That(c.SwfDriven, Is.True);
        // (a) the sound leads by 0.5 s: the clock and the frame jump to it
        double clock = c.SwfClock;
        p.Tick(); c.StepSwf(step, clock + 0.5);
        Assert.That(c.SwfClock, Is.EqualTo(clock + 0.5).Within(1e-9));
        Assert.That(content.Frame, Is.EqualTo((int)((clock + 0.5) * swf.FrameRate + 1e-6)), "the picture catches up at once");
        // (b) a drift under 0.1 s either way: the clock runs on the real delta
        foreach (double drift in new[] { 0.05, -0.05 })
        {
            clock = c.SwfClock;
            p.Tick(); c.StepSwf(step, clock + drift);
            Assert.That(c.SwfClock, Is.EqualTo(clock + step).Within(1e-9), $"drift {drift}");
        }
        // (c) the picture leads by 1 s (a late or stalled sound): the clock and the frame keep moving, nothing goes back
        clock = c.SwfClock;
        int frame = content.Frame;
        for (int i = 0; i < 30; i++) { p.Tick(); c.StepSwf(step, clock - 1.0); }
        Assert.That(c.SwfClock, Is.EqualTo(clock + 30 * step).Within(1e-6), "the picture does not wait for the sound");
        Assert.That(content.Frame, Is.GreaterThanOrEqualTo(frame + 29));
        // (d) the sound has ended: the real delta to the last frame, then the movie's own stop
        double left = (swf.FrameCount - 1) / swf.FrameRate - c.SwfClock;
        int ticks = 0;
        for (; ticks < 20000 && c.SwfStops == 0; ticks++) { p.Tick(); c.StepSwf(step, -1); }
        Assert.That(c.SwfStops, Is.EqualTo(1));
        Assert.That(ticks * step, Is.InRange(left, left + 3 * step), "the last frame comes on the real clock");
        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The drive's own code allocates nothing. Over 1000 real frames of the movie (one GotoFrame per step), the steps cost what
    /// the same 1000 GotoFrames cost alone: the frame build's new display objects on the few frames that place them, and 0 B on every
    /// other frame.</summary>
    [Test]
    [GameData]
    public void TheOwnRateStepAllocatesNothingBeyondTheFramesItBuilds()
    {
        // the thread's allocation counter also moves with a collection another test thread triggers in the middle of the 1000 frames
        // (a one-off 64 B on the first run in a process, 41 KB in a full parallel run), and the drive's own code allocates nothing on
        // any run: the lowest of five runs is the drive's cost without that noise
        var (stepBytes, stepFrames, first, last, frames) = Lowest(true);
        var (baseBytes, baseFrames, _, _, _) = Lowest(false);
        TestContext.Out.WriteLine($"frames {first}..{last} of {frames}: the step {stepBytes} B on {stepFrames} frames, GotoFrame alone {baseBytes} B on {baseFrames} frames");
        Assert.That(last - first, Is.InRange(999, 1001), "one frame per step");
        // a few hundred bytes of the whole run move with the tiered JIT's timing (8072 and 8312 B were both seen for the same code); an
        // allocation in the step would cost 24 B or more on each of the 1000 frames, and show in the allocating frame count too
        Assert.That(stepBytes, Is.LessThanOrEqualTo(baseBytes + 512));
        Assert.That(stepFrames, Is.LessThanOrEqualTo(baseFrames));

        static (long bytes, int allocating, int first, int last, int frames) Lowest(bool step)
        {
            var best = Measure(step);
            for (int i = 0; i < 4; i++) { var m = Measure(step); if (m.bytes < best.bytes) best = m; }
            return best;
        }

        static (long bytes, int allocating, int first, int last, int frames) Measure(bool step)
        {
            var (c, state, rt, p, sent, swf) = Blackstar();
            double dt = 1.0 / swf.FrameRate;
            for (int i = 0; i < 30; i++) { p.Tick(); c.StepSwf(1.0 / p.FrameRate); }
            var content = (c.Host.Get(c.Host.Entity, "m_swfLoader") as AsLoader)?.content as AsMovieClip;
            for (int i = 0; i < 100; i++) c.StepSwf(dt);
            int first = content.Frame, allocating = 0;
            long bytes = 0;
            for (int i = 0; i < 1000; i++)
            {
                long b0 = GC.GetAllocatedBytesForCurrentThread();
                if (step) c.StepSwf(dt); else c.Host.Player.GotoFrame(content, content.Frame + 1);
                long d = GC.GetAllocatedBytesForCurrentThread() - b0;
                bytes += d;
                if (d != 0) allocating++;
            }
            return (bytes, allocating, first, content.Frame, swf.FrameCount);
        }
    }

    /// <summary>Whole list (order D): every shipped swf cut scene has the stream sound the client's sound renderer plays: a
    /// SoundStreamHead (ADPCM or MP3) with one SoundStreamBlock per frame, and the decode is PCM as long as the blocks say, not silent.</summary>
    [Test]
    [GameData]
    public void EveryTriggerSwfMovieHasAStreamSoundThatDecodes()
    {
        var (packs, _) = Open();
        var bad = new List<string>();
        int n = 0;
        foreach (var path in SwfPaths(packs))
        {
            var gfx = Path.ChangeExtension(Path.GetFileName(path), ".gfx").ToLowerInvariant();
            if (packs.FindByFileName("Resource/Gfx", gfx) is not { } e) continue;
            var movie = Ms2.Swf.SwfMovie.Parse(packs.Read("Resource/Gfx", e));
            var s = movie.SoundStream;
            if (s == null) { bad.Add($"{path}: no stream sound"); continue; }
            if (s.Codec != 1 && s.Codec != 2) bad.Add($"{path}: codec {s.Codec}");
            // one block per frame from the first block's frame (0 or 5 here) on; the last frames (at most 18 here, 0.3 s) carry none
            int first = s.Blocks[0].Frame, last = s.Blocks[^1].Frame;
            if (first is < 0 or > 5 || last - first + 1 != s.Blocks.Count || movie.FrameCount - (last + 1) is < 0 or > 60)
                bad.Add($"{path}: {s.Blocks.Count} blocks (frames {first}..{last}) for {movie.FrameCount} frames");
            var pcm = Ms2.Audio.SwfStreamDecoder.Decode(movie);
            double want = (double)(s.Blocks[0].Frame + s.Blocks.Count) * s.SamplesPerFrame / s.Rate;     // laid out from frame 0
            if (pcm == null) { bad.Add($"{path}: decodes to nothing"); continue; }
            int peak = pcm.Samples.Length == 0 ? 0 : pcm.Samples.Max(v => Math.Abs((int)v));
            if (Math.Abs(pcm.Seconds - want) > 0.25)     // an MP3 decode adds its frame padding
                bad.Add($"{path}: {pcm.Seconds:F2} s, the blocks say {want:F2} s");
            if (peak < 100) bad.Add($"{path}: silent (peak {peak})");
            n++;
            TestContext.Out.WriteLine($"{path}: {(s.Codec == 1 ? "ADPCM" : "MP3")} {s.Rate} Hz x{(s.Stereo ? 2 : 1)}, {s.Blocks.Count} blocks from frame {s.Blocks[0].Frame} of {movie.FrameCount} frames, {pcm.Seconds:F2} s, peak {peak}");
        }
        Assert.That(n, Is.GreaterThan(0));
        Assert.That(bad, Is.Empty, string.Join("\n", bad));
    }

    /// <summary>Whole list (order E): the client samples every DefineShape bitmap fill linearly, whatever the SWF's smooth flag says
    /// (FillStyleSwfReader::Read @0x14265adf0, sfr_gfx_08s2.cpp:457-459 maps 0x40..0x43 to Sample_Linear); only a morph shape's
    /// 0x42/0x43 stay Sample_Point (ReadMorphFillStyle @0x14265fbb0, sfr_gfx_08s3.cpp:385-386). The layout of every shipped swf cut
    /// scene therefore carries no point sampled fill. The point sampled fills made the movies blocky at a window below the
    /// 1920x1080 stage (the 1280x720 images are drawn at 0.698 at 1280x720).</summary>
    [Test]
    [GameData]
    public void EveryTriggerSwfMovieSamplesItsBitmapFillsLinearlyAsTheClientDoes()
    {
        Assert.That(Ms2.Swf.FillSampling.Linear(0x40, false) && Ms2.Swf.FillSampling.Linear(0x41, false)
            && Ms2.Swf.FillSampling.Linear(0x42, false) && Ms2.Swf.FillSampling.Linear(0x43, false), "regular shapes: all four linear");
        Assert.That(Ms2.Swf.FillSampling.Linear(0x42, true) || Ms2.Swf.FillSampling.Linear(0x43, true), Is.False, "morph shapes: 0x42/0x43 are point");
        var (packs, _) = Open();
        var bad = new List<string>();
        int fills = 0;
        foreach (var path in SwfPaths(packs))
        {
            var gfx = Path.ChangeExtension(Path.GetFileName(path), ".gfx").ToLowerInvariant();
            if (packs.FindByFileName("Resource/Gfx", gfx) is not { } e) continue;
            var movie = Ms2.Swf.SwfMovie.Parse(packs.Read("Resource/Gfx", e));
            int n = 0, point = 0;
            foreach (var c in movie.Characters.Values)
                foreach (var f in c.BitmapFills ?? new List<Ms2.Swf.BitmapFill>()) { n++; if (!f.Smooth) point++; }
            fills += n;
            TestContext.Out.WriteLine($"{path}: {n} bitmap fills, {point} point sampled");
            if (point > 0) bad.Add($"{path}: {point} of {n} bitmap fills are point sampled");
        }
        Assert.That(fills, Is.GreaterThan(0));
        Assert.That(bad, Is.Empty, string.Join("\n", bad));
    }

    /// <summary>PlaySwf (@0x141910110, uicutscenemovie.cpp:411-413) hands the movie <c>m_b00 ? 0 : GetMovieVolume()</c>.</summary>
    [Test]
    public void TheMovieVolumeIsZeroWhenMutedAndTheMovieStepTimesTheMainStepOtherwise()
    {
        var o = new Ms2.Formats.Options.GameOption.Sound { MainSoundStep = 8, MovieSoundStep = 5 };
        Assert.That(o.EffectiveMovieVolume, Is.EqualTo(0.4f).Within(1e-6));
        o.MuteAll = true;
        Assert.That(o.EffectiveMovieVolume, Is.EqualTo(0f));
        o.MuteAll = false; o.MovieSoundStep = 0;
        Assert.That(o.EffectiveMovieVolume, Is.EqualTo(0f));
    }

    /// <summary>The cut scene movie sets its volume once at play (uicutscenemovie.cpp:397, :413) and never reads the hud video's mute
    /// (UIVideoContents::SetVideoMuted, uiupperhuddialog.cpp:1144), which a lost window focus sets and a regained one leaves
    /// (windowservice.cpp:801-831): a cut scene after an alt-tab keeps its volume.</summary>
    [Test]
    public void TheCutSceneVolumeIgnoresTheHudVideoMuteAnAltTabLeaves()
    {
        var o = new Ms2.Formats.Options.GameOption.Sound { MainSoundStep = 8, MovieSoundStep = 5 };
        var mix = new Ms2.Formats.Options.SoundMix();
        mix.AppDeactivated(o);
        mix.AppActivated(o);
        Assert.That(mix.MovieMuted, Is.True, "the hud video stays muted after the focus is back");
        Assert.That(o.EffectiveMovieVolume, Is.EqualTo(0.4f).Within(1e-6));
    }
}
