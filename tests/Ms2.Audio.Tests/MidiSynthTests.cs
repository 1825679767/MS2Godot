using System.Diagnostics;
using Ms2.Audio;
using NUnit.Framework;

namespace Ms2.Audio.Tests;

public sealed class MidiSynthTests
{
    [Test]
    public void ProgramChangeRemapsClientPrograms()
    {
        // CMidiMessage::ProgramChange (midimessage.cpp:71-80): 0x29->0x28, 0x2b->0x2a, 0x4c->0x4b
        Assert.That((MidiMessage.ProgramChange(0, 0x29) >> 8) & 0xff, Is.EqualTo(0x28));
        Assert.That((MidiMessage.ProgramChange(2, 0x2b) >> 8) & 0xff, Is.EqualTo(0x2a));
        Assert.That((MidiMessage.ProgramChange(5, 0x4c) >> 8) & 0xff, Is.EqualTo(0x4b));
        Assert.That((MidiMessage.ProgramChange(1, 0x00) >> 8) & 0xff, Is.EqualTo(0x00));
        Assert.That(MidiMessage.ProgramChange(3, 0x29) & 0xff, Is.EqualTo(0xc3));
    }

    [Test]
    public void NoteOnProducesAudiblePcmAndNoteOffDecaysToSilence()
    {
        var synth = new MidiSynth();
        synth.SendShort(MidiMessage.ProgramChange(0, 0));
        synth.SendShort(MidiMessage.SetVolume(0, 127));
        synth.SendShort(MidiMessage.NoteOn(0, 60, 100));

        var buf = new float[1024 * 2];
        synth.Mix(buf, 1024);
        Assert.That(synth.ActiveVoiceCount, Is.EqualTo(1));
        Assert.That(synth.LastPeak, Is.GreaterThan(0.05f), "NoteOn must produce audible PCM");

        synth.SendShort(MidiMessage.NoteOff(0, 60, 0));
        for (int i = 0; i < 60; i++) synth.Mix(buf, 1024);
        Assert.That(synth.ActiveVoiceCount, Is.EqualTo(0), "NoteOff must release and free the voice");
        Assert.That(synth.LastPeak, Is.LessThan(0.001f));
    }

    [Test]
    public void SustainPedalHoldsNoteUntilReleased()
    {
        var synth = new MidiSynth();
        synth.SendShort(MidiMessage.ProgramChange(0, 16)); // organ (sustained)
        synth.SendShort(MidiMessage.SetVolume(0, 127));
        synth.SendShort(MidiMessage.ControlChange(0, 64, 127));
        synth.SendShort(MidiMessage.NoteOn(0, 64, 100));
        synth.SendShort(MidiMessage.NoteOff(0, 64, 0));

        var buf = new float[1024 * 2];
        for (int i = 0; i < 30; i++) synth.Mix(buf, 1024);
        Assert.That(synth.ActiveVoiceCount, Is.EqualTo(1), "sustain pedal holds note after NoteOff");
        Assert.That(synth.LastPeak, Is.GreaterThan(0.05f));

        synth.SendShort(MidiMessage.ControlChange(0, 64, 0));
        for (int i = 0; i < 30; i++) synth.Mix(buf, 1024);
        Assert.That(synth.ActiveVoiceCount, Is.EqualTo(0), "releasing sustain frees held note");
    }

    [Test]
    public void PercussionChannelNineRendersDrumsAndRespectsTrackEnable()
    {
        var output = new MidiOutput();
        output.SendMessage(9, MidiMessage.SetVolume(9, 127));
        output.SetTrack(7, new[]
        {
            new MidiEvent(100, MidiMessage.NoteOn(9, 36, 100)),
            new MidiEvent(200, MidiMessage.NoteOn(9, 38, 100)),
        });
        output.StartTimer();

        Assert.That(output.OnTimer(100), Is.EqualTo(1));
        var buf = new float[512 * 2];
        output.Mix(buf, 512);
        Assert.That(output.Synth.LastPeak, Is.GreaterThan(0.05f));

        // Disable percussion track before second hit: past event is consumed without sounding (midimessage.cpp:257-262)
        output.SetTrackEnabled(7, false);
        Assert.That(output.OnTimer(200), Is.EqualTo(0));
        Assert.That(output.HasPendingEvents, Is.False);
    }

    [Test]
    public void TrackGainScalesOnlyThatTracksNoteOnVelocity()
    {
        var sent = new List<uint>();
        var output = new MidiOutput(customSink: m => sent.Add(m));
        uint hit = MidiMessage.NoteOn(9, 38, 100), off = MidiMessage.NoteOff(9, 38, 0);
        output.SetTrack(7, new[] { new MidiEvent(100, hit), new MidiEvent(150, off) });
        output.SetTrack(8, new[] { new MidiEvent(100, hit) });
        output.SetTrackGain(7, 0.5f);
        Assert.That(output.OnTimer(200), Is.EqualTo(3));
        Assert.That(sent, Is.EqualTo(new[] { MidiMessage.NoteOn(9, 38, 50), off, hit }), "track 7 at half velocity, its note-off and track 8 unchanged");

        // the gain stays when the track's score is replaced; a removed and re-made track starts at 1
        sent.Clear();
        output.SetTrack(7, new[] { new MidiEvent(300, hit) });
        output.OnTimer(300);
        Assert.That(sent, Is.EqualTo(new[] { MidiMessage.NoteOn(9, 38, 50) }));
        sent.Clear();
        output.RemoveTrack(7);
        output.SetTrack(7, new[] { new MidiEvent(400, hit) });
        output.OnTimer(400);
        Assert.That(sent, Is.EqualTo(new[] { hit }));

        // a scaled velocity below 1 is not sent (a velocity 0 note-on would be a note-off); 1 = as scored
        Assert.That(MidiOutput.ScaleNoteOn(hit, 0f), Is.EqualTo(0u));
        Assert.That(MidiOutput.ScaleNoteOn(hit, 0.005f), Is.EqualTo(0u));
        Assert.That(MidiOutput.ScaleNoteOn(hit, 1f), Is.EqualTo(hit));
        Assert.That(MidiOutput.ScaleNoteOn(off, 0.5f), Is.EqualTo(off));
        Assert.That(MidiOutput.ScaleNoteOn(MidiMessage.SetVolume(9, 100), 0.5f), Is.EqualTo(MidiMessage.SetVolume(9, 100)));
    }

    [Test]
    public void PolyphonyIsBoundedAndClearAllFreesEveryVoice()
    {
        var output = new MidiOutput();
        output.SendMessage(0, MidiMessage.SetVolume(0, 127));
        for (int i = 0; i < 200; i++)
            output.SendMessage(i % 8, MidiMessage.NoteOn(i % 8, 24 + (i % 72), 100));

        Assert.That(output.Synth.ActiveVoiceCount, Is.LessThanOrEqualTo(MidiSynth.MaxVoices));
        Assert.That(output.Synth.ActiveVoiceCount, Is.GreaterThan(0));

        output.ClearAll();
        Assert.That(output.Synth.ActiveVoiceCount, Is.EqualTo(0));
        Assert.That(output.HasPendingEvents, Is.False);
        Assert.That(output.TimerRunning, Is.False);
    }

    [Test]
    public void TwoMinuteScorePlaybackAllocatesZeroBytesPerFrameAndRunsFast()
    {
        // Build a dense 2-minute (120,000 ms) 3-part polyphonic score: 3 simultaneous voices changing every 250 ms = 1440 notes (2880 MIDI events)
        var events = new List<MidiEvent>(3000);
        int[] chord = { 60, 64, 67, 72, 62, 65, 69, 74 };
        for (uint t = 0; t < 120_000; t += 250)
        {
            int idx = (int)((t / 250) % 5);
            for (int v = 0; v < 3; v++)
            {
                int note = chord[idx + v];
                events.Add(new MidiEvent(t, MidiMessage.NoteOn(0, note, 96)));
                events.Add(new MidiEvent(t + 240, MidiMessage.NoteOff(0, note, 0)));
            }
        }

        var output = new MidiOutput();
        output.SendMessage(0, MidiMessage.ProgramChange(0, 0));
        output.SendMessage(0, MidiMessage.SetVolume(0, 127));
        output.SetChannelTrack(0, events.ToArray());
        output.StartTimer();

        const int framesPerTick = 735; // 44100 / 60 fps
        const int totalFrames = 120 * 60; // 7200 frames = 2 minutes
        var mixBuf = new float[framesPerTick * 2];

        // Warm-up JIT before measuring allocations
        output.OnTimer(0);
        output.Mix(mixBuf, framesPerTick);

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        long t0 = Stopwatch.GetTimestamp();
        float maxPeak = 0f;
        for (int frame = 1; frame < totalFrames; frame++)
        {
            uint nowMs = (uint)((frame * 1000L) / 60L);
            output.OnTimer(nowMs);
            output.Mix(mixBuf, framesPerTick);
            if (output.Synth.LastPeak > maxPeak) maxPeak = output.Synth.LastPeak;
        }
        long elapsedTicks = Stopwatch.GetTimestamp() - t0;
        long allocTotal = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        double msPerFrame = (elapsedTicks * 1000.0 / Stopwatch.Frequency) / (totalFrames - 1);
        double bytesPerFrame = (double)allocTotal / (totalFrames - 1);

        TestContext.Progress.WriteLine($"2-min score ({events.Count} events, {totalFrames} frames): {msPerFrame:F4} ms/frame, {bytesPerFrame:F2} B/frame (total {allocTotal} B), peak={maxPeak:F3}");

        Assert.That(maxPeak, Is.GreaterThan(0.1f), "2-minute score must produce audio");
        Assert.That(allocTotal, Is.EqualTo(0), "scheduling and mixing a 2-minute score must allocate 0 bytes");
        Assert.That(msPerFrame, Is.LessThan(2.0), "mixing cost must stay well within frame budget");

        output.ClearAll();
        Assert.That(output.Synth.ActiveVoiceCount, Is.EqualTo(0));
    }

    [Test]
    public void TwentyPlayStopLifecycleLeavesZeroActiveVoicesAndNoPendingEvents()
    {
        var output = new MidiOutput();
        var buf = new float[512 * 2];
        for (int cycle = 0; cycle < 20; cycle++)
        {
            uint t0 = (uint)(1000 + cycle * 100);
            output.SendMessage(0, MidiMessage.ProgramChange(0, cycle % 16));
            output.SendMessage(0, MidiMessage.SetVolume(0, 127));
            output.SetChannelTrack(0, new[]
            {
                new MidiEvent(t0, MidiMessage.NoteOn(0, 60 + (cycle % 12), 100)),
                new MidiEvent(t0 + 40, MidiMessage.NoteOff(0, 60 + (cycle % 12), 0)),
            });
            output.StartTimer();
            Assert.That(output.OnTimer(t0), Is.EqualTo(1));
            output.Mix(buf, 512);
            Assert.That(output.Synth.ActiveVoiceCount, Is.GreaterThan(0));
            Assert.That(output.Synth.LastPeak, Is.GreaterThan(0.01f));

            output.ClearAll();
            Assert.That(output.Synth.ActiveVoiceCount, Is.EqualTo(0));
            Assert.That(output.HasPendingEvents, Is.False);
            Assert.That(output.TimerRunning, Is.False);
        }
    }
}
