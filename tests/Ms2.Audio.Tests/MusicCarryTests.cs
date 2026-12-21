using System.IO;
using Ms2.Audio;
using NUnit.Framework;

namespace Ms2.Audio.Tests;

/// <summary>
/// Session music continuity across field changes (<see cref="MusicCarryState"/>), matching CSoundEventMgr's
/// process-wide music engine (soundeventmgr.cpp:1151-1203, 1369-1386):
/// parked non-looping intro segments chain into their loops while loading, in-flight decodes do not block carrying,
/// and per-frame parked ticking allocates zero bytes.
/// </summary>
[DataFixture]
public class MusicCarryTests
{
    [Test]
    public void CanCarryAllowsInFlightDecodesAndQueuedSteps()
    {
        Assert.That(MusicCarryState.CanCarry(anyVoiceHeld: true, activeSlotBusy: true, decodesRunning: 1, queuedDecodes: 0, hasVoiceHost: true), Is.True,
            "a playing voice with a predecode in flight must still be carried across a field move");
        Assert.That(MusicCarryState.CanCarry(anyVoiceHeld: true, activeSlotBusy: true, decodesRunning: 0, queuedDecodes: 2, hasVoiceHost: true), Is.True,
            "a playing voice with decoded steps queued must still be carried across a field move");
        Assert.That(MusicCarryState.CanCarry(anyVoiceHeld: false, activeSlotBusy: true, decodesRunning: 1, queuedDecodes: 0, hasVoiceHost: true), Is.True,
            "an active slot mid-decode must carry its sink across a rapid field move");
        Assert.That(MusicCarryState.CanCarry(anyVoiceHeld: true, activeSlotBusy: true, decodesRunning: 0, queuedDecodes: 0, hasVoiceHost: false), Is.False,
            "without a voice host (quit), music stays with its field");
        Assert.That(MusicCarryState.CanCarry(anyVoiceHeld: false, activeSlotBusy: false, decodesRunning: 0, queuedDecodes: 0, hasVoiceHost: true), Is.False,
            "idle music with no playing voice and no busy slot is not carried");
    }

    [Test]
    [GameData]
    public void ParkedLoginIntroChainsIntoLoopAndCrossfadesIntoTria()
    {
        var dir = Path.Combine(DataSets.Dir(), "Sound");
        var fev = SoundLibrary.Shared(dir).Fev;
        var ctrl = new MusicController(fev);
        var crossfade = new MusicCrossfade();
        var guard = new MusicPlaybackGuard();

        // Cue 15: BGM_Login_Reminisce (5.0 s non-looping intro -> looping main segment)
        Assert.That(ctrl.PlayMusic(15, 0f, MusicController.DefaultPriority, force: true), Is.True);
        var intro = ctrl.CurrentSegment;
        Assert.That(intro, Is.Not.Null);
        Assert.That(MusicController.IsUnconditionalSelfLoop(intro), Is.False, "login cue starts with a non-looping intro");

        var (slot, _, _) = crossfade.BeginTransition(ctrl.CurrentCue.CrossfadeMs, hasActiveAudio: false);
        Assert.That(slot, Is.GreaterThanOrEqualTo(0));
        guard.OnSegmentPlaying(5.04, isSelfLoop: false);
        ctrl.OnSegmentStarted();

        // Parked during a field load: entering the last 2 s triggers predecode of the loop segment
        var early = MusicCarryState.TickParked(crossfade, guard, 0.016f, activePosition: 2.0, activePlaying: true, gateHold: false);
        Assert.That(early.PredecodeNext, Is.False);
        var lead = MusicCarryState.TickParked(crossfade, guard, 0.016f, activePosition: 3.2, activePlaying: true, gateHold: false);
        Assert.That(lead.PredecodeNext, Is.True, "parked intro triggers predecode inside end lead");
        var nextPeek = ctrl.PeekNextSegment();
        Assert.That(nextPeek, Is.Not.Null);

        // Intro finishes while still parked during the load -> chains into the loop segment
        var action = MusicCarryState.OnParkedSlotFinished(currentCue: true, guard);
        Assert.That(action, Is.EqualTo(MusicCarryState.ParkedAction.AdvanceActive));
        var loopSeg = ctrl.AdvanceSegment();
        Assert.That(loopSeg, Is.Not.Null);
        Assert.That(loopSeg.Id, Is.EqualTo(nextPeek.Id));
        Assert.That(MusicController.IsUnconditionalSelfLoop(loopSeg), Is.True, "chained segment is the self-looping main theme");

        var (loopSlot, _, _) = crossfade.BeginTransition(0, hasActiveAudio: crossfade.Busy(crossfade.ActiveSlot));
        Assert.That(loopSlot, Is.EqualTo(slot));
        guard.OnSegmentPlaying(230.4, isSelfLoop: true);
        ctrl.OnSegmentStarted();

        // Field load finishes and prompts Tria (cue 35): active loop is live, so Tria crossfades cleanly
        Assert.That(ctrl.PlayMusic(35, 0f, MusicController.DefaultPriority, force: false), Is.True);
        var triaCue = ctrl.CurrentCue;
        Assert.That(triaCue.CrossfadeMs, Is.GreaterThan(0));
        var (triaSlot, _, isCrossfading) = crossfade.BeginTransition(triaCue.CrossfadeMs, hasActiveAudio: crossfade.Busy(crossfade.ActiveSlot));
        Assert.That(triaSlot, Is.GreaterThanOrEqualTo(0));
        Assert.That(isCrossfading, Is.True, "Tria BGM must crossfade out of the chained parked loop");
    }

    [Test]
    [GameData]
    public void EveryNonLoopingIntroCueChainsWhileParked()
    {
        var dir = Path.Combine(DataSets.Dir(), "Sound");
        var fev = SoundLibrary.Shared(dir).Fev;
        int checkedCues = 0, chainedCues = 0;
        foreach (int cueId in fev.CueIds)
        {
            var ctrl = new MusicController(fev);
            if (!ctrl.PlayMusic(cueId, 0f, MusicController.DefaultPriority, force: true)) continue;
            var first = ctrl.CurrentSegment;
            if (first == null || MusicController.IsUnconditionalSelfLoop(first)) continue;
            checkedCues++;
            var crossfade = new MusicCrossfade();
            var guard = new MusicPlaybackGuard();
            crossfade.BeginTransition(0, hasActiveAudio: false);
            guard.OnSegmentPlaying(5.0, isSelfLoop: false);
            ctrl.OnSegmentStarted();
            var tick = MusicCarryState.TickParked(crossfade, guard, 0.016f, activePosition: 3.5, activePlaying: true, gateHold: false);
            Assert.That(tick.PredecodeNext, Is.True, $"cue {cueId} parked end-lead predecode");
            var peek = ctrl.PeekNextSegment();
            var action = MusicCarryState.OnParkedSlotFinished(currentCue: true, guard);
            Assert.That(action, Is.EqualTo(MusicCarryState.ParkedAction.AdvanceActive), $"cue {cueId} advances while parked");
            var next = ctrl.AdvanceSegment();
            if (peek != null)
            {
                Assert.That(next, Is.Not.Null, $"cue {cueId} parked advance matches peeked segment");
                Assert.That(next.Id, Is.EqualTo(peek.Id));
                chainedCues++;
            }
        }
        Assert.That(checkedCues, Is.GreaterThan(0));
        TestContext.Out.WriteLine($"Parked intro sweep: {checkedCues} non-looping-intro cues checked, {chainedCues} chained to a follow-up segment");
    }

    [Test]
    public void RoutePredecodeHandlesCurrentOutgoingAndStaleGenerations()
    {
        var guard = new MusicPlaybackGuard();
        int g1 = guard.BeginCueChange();
        int g2 = guard.BeginCueChange();
        int g3 = guard.BeginCueChange();

        Assert.That(MusicCarryState.RoutePredecode(guard, g3, outgoingGeneration: g2), Is.EqualTo(MusicCarryState.DecodeRoute.Current));
        Assert.That(MusicCarryState.RoutePredecode(guard, g2, outgoingGeneration: g2), Is.EqualTo(MusicCarryState.DecodeRoute.Outgoing));
        Assert.That(MusicCarryState.RoutePredecode(guard, g1, outgoingGeneration: g2), Is.EqualTo(MusicCarryState.DecodeRoute.Drop));
    }

    [Test]
    public void TickParkedAllocatesZeroBytes()
    {
        var crossfade = new MusicCrossfade();
        var guard = new MusicPlaybackGuard();
        crossfade.BeginTransition(0, hasActiveAudio: false);
        crossfade.BeginTransition(2000, hasActiveAudio: true);
        guard.OnSegmentPlaying(60.0, isSelfLoop: false);

        // Warm up JIT
        for (int i = 0; i < 10; i++)
            MusicCarryState.TickParked(crossfade, guard, 0.001f, 1.0, activePlaying: true, gateHold: false);

        long bytes = AllocatedBytes.LeastOf(5, () =>
        {
            for (int i = 0; i < 1000; i++)
                MusicCarryState.TickParked(crossfade, guard, 0.001f, 1.0, activePlaying: true, gateHold: false);
        });
        Assert.That(bytes, Is.EqualTo(0), "parked music ticking must not allocate per frame");
    }

    [Test]
    public void MusicCarrierAndFadeOutHostAreCreatedLazilyOnLeave()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MS2Godot.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "MS2Godot.sln not found");
        string fieldAudio = File.ReadAllText(Path.Combine(dir!.FullName, "game", "audio", "FieldAudio.cs"));
        string ambient = File.ReadAllText(Path.Combine(dir.FullName, "game", "audio", "AmbientSounds.cs"));

        int adoptIdx = fieldAudio.IndexOf("void AdoptMusic()", StringComparison.Ordinal);
        int dropIdx = fieldAudio.IndexOf("public static void DropCarriedMusic()", StringComparison.Ordinal);
        Assert.That(adoptIdx, Is.GreaterThan(0));
        Assert.That(dropIdx, Is.GreaterThan(adoptIdx));
        Assert.That(fieldAudio[adoptIdx..dropIdx], Does.Not.Contain("new MusicCarrier"),
            "AdoptMusic must not eagerly construct MusicCarrier on initial field entry");
        Assert.That(fieldAudio, Does.Contain("EnsureMusicVoices()"),
            "CarryMusic must create MusicCarrier lazily on first park");

        Assert.That(ambient, Does.Not.Contain("public override void _EnterTree()\n    {\n        if ((fadeHost"),
            "AmbientSounds must not eagerly construct FadeOutHost in _EnterTree");
        Assert.That(ambient, Does.Contain("void FadeOutOnLeave()"),
            "AmbientSounds must create FadeOutHost lazily in FadeOutOnLeave");
    }

    [Test]
    public void AmbientFadeOutStartsAtFadeStartLinear()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MS2Godot.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "MS2Godot.sln not found");
        string ambient = File.ReadAllText(Path.Combine(dir!.FullName, "game", "audio", "AmbientSounds.cs"));

        int start = ambient.IndexOf("void FadeOutOnLeave()", StringComparison.Ordinal);
        int end = ambient.IndexOf("/// <summary>Set when the node left with its field", start, StringComparison.Ordinal);
        Assert.That(start, Is.GreaterThan(0));
        Assert.That(end, Is.GreaterThan(start));
        string body = ambient[start..end];
        Assert.That(body, Does.Contain("FadeStartLinear(p.VolumeDb, p.Bus)"),
            "a leaving ambient voice starts its fade at FadeStartLinear (own volume times its bus chain)");
        Assert.That(body, Does.Not.Contain("DbToLinear"),
            "FadeOutOnLeave must not compute its own start level inline: the bus chain gain would be missed");
    }
}
