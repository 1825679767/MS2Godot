using System.Numerics;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public sealed class InstrumentAudioTests
{
    sealed class SpyInstrumentSound : IInstrumentSound
    {
        public readonly List<(int Slot, int Program)> Programs = new();
        public readonly List<(int Slot, int Msg)> Notes = new();
        public readonly List<(int Slot, int Volume)> Volumes = new();
        public readonly List<(int Slot, (uint TimeMs, uint Message)[] Events)> ChannelTracks = new();
        public readonly List<(int Key, (uint TimeMs, uint Message)[] Events)> PercussionTracks = new();
        public readonly List<(int Key, bool Enabled)> TrackEnables = new();
        public readonly List<(int Key, float Gain)> TrackGains = new();
        public int TimerStarts, TimerStops, ClearAlls, ChannelClears;

        public void ProgramChange(int slot, int program) => Programs.Add((slot, program));
        public void NoteMessage(int slot, int message) => Notes.Add((slot, message));
        public void ClearChannel(int slot) => ChannelClears++;
        public void RemoveTrack(int key) { }
        public void PlayScore(int slot, byte kind, string text, int startTick) { }
        public void SetChannelTrack(int slot, ReadOnlySpan<(uint TimeMs, uint Message)> events) => ChannelTracks.Add((slot, events.ToArray()));
        public void SetTrack(int key, ReadOnlySpan<(uint TimeMs, uint Message)> events) => PercussionTracks.Add((key, events.ToArray()));
        public void SetTrackEnabled(int key, bool enabled) => TrackEnables.Add((key, enabled));
        public void SetTrackGain(int key, float gain) => TrackGains.Add((key, gain));
        public void SetVolume(int slot, int volume) => Volumes.Add((slot, volume));
        public void StartTimer() => TimerStarts++;
        public void StopTimer() => TimerStops++;
        public void ClearAll() => ClearAlls++;
    }

    [Test]
    public void ScoreStartParsesMmlDurationIntoScorePlayStartedEndTick()
    {
        int gotStart = 0, gotEnd = 0;
        var m = new InstrumentManager
        {
            LocalObjectId = () => 5,
            ClientTick = () => 1000,
            ServerTick = () => 1000,
        };
        m.ScorePlayStarted += (s, e) => { gotStart = s; gotEnd = e; };
        m.OnMapEntered();
        m.EnterPcState();

        // t120 c4 d4 e4 f4 -> 4 quarter notes = 2000 ms (start = 1000 + 300 = 1300, end = 3300)
        m.OnPacket(new InstrumentMessage.ScoreStart(1, 0, 5, default, 1000, 0, 0, false, "t120 c4 d4 e4 f4"));
        Assert.That(gotStart, Is.EqualTo(1300));
        Assert.That(gotEnd, Is.GreaterThan(gotStart), "ScoreStart must compute end tick from parsed MML events");
    }

    static int LastVolume(SpyInstrumentSound sound, int slot) => sound.Volumes.FindLast(v => v.Slot == slot).Volume;

    [Test]
    public void OtherPlayersVolumeScalesOnlyOtherPerformers()
    {
        var sound = new SpyInstrumentSound();
        float other = 1f;
        var m = new InstrumentManager
        {
            Sound = sound,
            LocalObjectId = () => 1,
            LocalPosition = () => Vector3.Zero,
            ClientTick = () => 1000,
            ServerTick = () => 1000,
            BaseInstrumentVolume = () => 100,
            OtherPlayersScale = () => other,
            ListenInRadius = 900f,
            ListenOutRadius = 2200f,
        };
        m.OnMapEntered();
        m.EnterPcState();
        m.OnPacket(new InstrumentMessage.ScoreStart(1, 0, 1, default, 1000, 0, 0, false, "c4"));    // own piano
        m.OnPacket(new InstrumentMessage.ScoreStart(1, 7, 9, default, 1000, 0, 0, false, "c4"));    // another player's piano
        m.OnPacket(new InstrumentMessage.ScoreStart(1, 8, 10, default, 1000, 0, 38, false, "c4"));  // another player's drums
        int own = m.SlotOf(0), theirs = m.SlotOf(7);
        Assert.That(own, Is.Not.EqualTo(InstrumentManager.NoSlot));
        Assert.That(theirs, Is.Not.EqualTo(InstrumentManager.NoSlot).And.Not.EqualTo(own));
        Assert.That(LastVolume(sound, own), Is.EqualTo(100));
        Assert.That(LastVolume(sound, theirs), Is.EqualTo(100), "100 % = the client's volume");
        Assert.That(sound.TrackGains.FindLast(g => g.Key == 8).Gain, Is.EqualTo(1f));

        other = 0.4f;
        m.UpdateVolume(false);
        Assert.That(LastVolume(sound, own), Is.EqualTo(100), "the player's own instrument keeps its volume");
        Assert.That(LastVolume(sound, theirs), Is.EqualTo(40));
        Assert.That(sound.TrackGains[^1], Is.EqualTo((8, 0.4f)), "another player's drums share channel 9: a track gain");
        Assert.That(LastVolume(sound, InstrumentManager.DrumSlot), Is.EqualTo(100), "channel 9's volume stays (the own drums use it too)");

        int gains = sound.TrackGains.Count;
        m.UpdateVolume(false);
        Assert.That(sound.TrackGains.Count, Is.EqualTo(gains), "no resend without a change");

        other = 1f;
        m.UpdateVolume(false);
        Assert.That(LastVolume(sound, theirs), Is.EqualTo(100));
        Assert.That(sound.TrackGains[^1], Is.EqualTo((8, 1f)));
    }

    [Test]
    public void DistanceVolumeFollowsClientRolloffScaleVolumeAndConcertOverride()
    {
        var sound = new SpyInstrumentSound();
        var me = Vector3.Zero;
        bool concert = false;
        bool blocked = false;
        var m = new InstrumentManager
        {
            Sound = sound,
            LocalObjectId = () => 1,
            LocalPosition = () => me,
            BaseInstrumentVolume = () => 100,
            InMusicConcert = () => concert,
            IsBlocked = id => blocked && id == 9,
            ListenInRadius = 900f,
            ListenOutRadius = 2200f,
        };

        // Remote reed/pipe instrument (GM program 0x45 -> ScaleVolume 0.8x, instrumentmanager.cpp:1354) at origin
        m.OnPacket(new InstrumentMessage.Program(1, 9, new Vector3(0, 0, 0), 0x45, 0));
        Assert.That(sound.Volumes[^1], Is.EqualTo((1, 80)), "within InRadius: 100 * 0.8 = 80");

        // Halfway between 900 and 2200 (dist 1550): ratio = 0.5 -> vol = 50 -> scaled = 40
        me = new Vector3(1550, 0, 0);
        m.UpdateVolume(false);
        Assert.That(sound.Volumes[^1], Is.EqualTo((1, 40)));

        // Beyond OutRadius (dist 2500): volume 0
        me = new Vector3(2500, 0, 0);
        m.UpdateVolume(false);
        Assert.That(sound.Volumes[^1], Is.EqualTo((1, 0)));

        // Concert hall overrides distance rolloff (WorldService::FUN_141bcb150, instrumentmanager.cpp:1291)
        concert = true;
        m.UpdateVolume(false);
        Assert.That(sound.Volumes[^1], Is.EqualTo((1, 80)));

        // Buddy block still silences even in concert hall (instrumentmanager.cpp:1286-1291)
        blocked = true;
        m.UpdateVolume(false);
        Assert.That(sound.Volumes[^1], Is.EqualTo((1, 0)));

        // Percussion track enables/disables at midpoint (inR + outR) / 2 = 1550 (instrumentmanager.cpp:1340)
        concert = false; blocked = false; me = new Vector3(1600, 0, 0);
        m.OnPacket(new InstrumentMessage.ScoreStart(1, 2, 10, Vector3.Zero, 0, 0, 38, false, "c4"));
        Assert.That(sound.TrackEnables[^1], Is.EqualTo((2, false)));
        me = new Vector3(1500, 0, 0);
        m.UpdateVolume(false);
        Assert.That(sound.TrackEnables[^1], Is.EqualTo((2, true)));
    }

    [Test]
    public void MusicDuckingFollowsAddRefAndReleaseWithOptionAndVolumeReapply()
    {
        var order = new List<string>();
        bool offBgm = true;
        var m = new InstrumentManager
        {
            LocalObjectId = () => 1,
            OffBgmWhilePlayInstrument = () => offBgm,
            ReapplySoundVolumes = () => order.Add("reapply"),
            MusicDuck = on => order.Add(on ? "fadeout" : "fadein"),
        };

        m.AddFlags(1);
        Assert.That(m.Refs, Is.EqualTo(1));
        Assert.That(order, Is.EqualTo(new[] { "fadeout" }));

        // Second ref does not re-trigger fadeout
        m.AddFlags(2);
        Assert.That(m.Refs, Is.EqualTo(2));
        Assert.That(order, Is.EqualTo(new[] { "fadeout" }));

        // Release ref 2->1 reapplies volumes without fadein
        order.Clear();
        m.RemoveFlags(2);
        Assert.That(m.Refs, Is.EqualTo(1));
        Assert.That(order, Is.EqualTo(new[] { "reapply" }));

        // Release ref 1->0 reapplies volumes FIRST then triggers fadein (instrumentmanager.cpp:1420-1422)
        order.Clear();
        m.RemoveFlags(1);
        Assert.That(m.Refs, Is.EqualTo(0));
        Assert.That(order, Is.EqualTo(new[] { "reapply", "fadein" }));

        // With OffBgmWhilePlayInstrument=false, no fadeout/fadein fires
        order.Clear();
        offBgm = false;
        m.AddFlags(1);
        m.RemoveFlags(1);
        Assert.That(order, Is.EqualTo(new[] { "reapply" }));
    }

    [Test]
    public void StopMidScoreKeepsSlot0UntilServerPacket4ThenRestoresBgm()
    {
        var sound = new SpyInstrumentSound();
        var order = new List<string>();
        var m = new InstrumentManager
        {
            Sound = sound,
            LocalObjectId = () => 5,
            ClientTick = () => 1000,
            ServerTick = () => 1000,
            OffBgmWhilePlayInstrument = () => true,
            ReapplySoundVolumes = () => order.Add("reapply"),
            MusicDuck = on => order.Add(on ? "fadeout" : "fadein"),
        };
        m.OnMapEntered();
        m.EnterPcState();

        m.OnPacket(new InstrumentMessage.ScoreStart(1, 0, 5, default, 1000, 0, 0, false, "c4"));
        Assert.That(m.Refs, Is.EqualTo(1));
        Assert.That(m.Performing, Is.True);
        Assert.That(order, Is.EqualTo(new[] { "fadeout" }));

        // Local Stop silences channel 0 immediately but keeps slot 0 until server type 4 arrives (instrumentmanager.cpp:518-528)
        m.Stop();
        Assert.That(sound.ChannelClears, Is.GreaterThan(0));
        Assert.That(m.SlotOf(0), Is.EqualTo(0));

        // Server replies with PlayInstrument type 4 (ScoreEnded: true) -> OnPerformEnd -> Release restores BGM
        m.OnPacket(new InstrumentMessage.Stop(0, 5, ScoreEnded: true));
        Assert.That(m.Refs, Is.EqualTo(0));
        Assert.That(m.Performing, Is.False);
        Assert.That(m.Remote, Is.False);
        Assert.That(m.SlotOf(0), Is.EqualTo(InstrumentManager.NoSlot));
        Assert.That(order[^2..], Is.EqualTo(new[] { "reapply", "fadein" }));
    }

    [Test]
    public void StopMidScoreWithoutPacket4RestoresBgmOnTimeout()
    {
        var order = new List<string>();
        int tick = 1000;
        var m = new InstrumentManager
        {
            LocalObjectId = () => 5,
            ClientTick = () => tick,
            ServerTick = () => 1000,
            LocalStopTimeoutMs = 2000,
            OffBgmWhilePlayInstrument = () => true,
            ReapplySoundVolumes = () => order.Add("reapply"),
            MusicDuck = on => order.Add(on ? "fadeout" : "fadein"),
        };
        m.OnMapEntered();
        m.EnterPcState();

        m.OnPacket(new InstrumentMessage.ScoreStart(1, 0, 5, default, 1000, 0, 0, false, "c4"));
        Assert.That(m.Refs, Is.EqualTo(1));
        m.Stop();

        tick = 2500;
        m.Update();
        Assert.That(m.Refs, Is.EqualTo(1), "not timed out yet");

        tick = 3000;
        m.Update();
        Assert.That(m.Refs, Is.EqualTo(0));
        Assert.That(m.Performing, Is.False);
        Assert.That(m.SlotOf(0), Is.EqualTo(InstrumentManager.NoSlot));
        Assert.That(order[^2..], Is.EqualTo(new[] { "reapply", "fadein" }));
    }

    [Test]
    public void OnMapLeftMidFadeCancelsBgmFadeOutAndRestoresVolume()
    {
        long fadeNow = 1000;
        var mix = new SoundMix();
        mix.SetCategoryVolume(2, 0.75f);
        var fades = new SoundFades(mix, () => fadeNow);

        var m = new InstrumentManager
        {
            LocalObjectId = () => 5,
            ClientTick = () => 1000,
            ServerTick = () => 1000,
            OffBgmWhilePlayInstrument = () => true,
            MusicDuck = on => { if (on) fades.StartFadeOut(2, 300); else fades.StartFadeIn(2, 5000); },
            ReapplySoundVolumes = () =>
            {
                fades.Cancel(2);
                mix.SetCategoryVolume(2, 0.75f);
            },
        };
        m.OnMapEntered();
        m.EnterPcState();

        m.OnPacket(new InstrumentMessage.ScoreStart(1, 0, 5, default, 1000, 0, 0, false, "c4"));
        fadeNow = 1100;
        fades.Update();
        Assert.That(mix.MusicVolume, Is.LessThan(0.75f), "fade-out in progress");

        // Map leave mid-fade cancels the category 2 fade and restores option volume
        m.OnMapLeft();
        Assert.That(m.Refs, Is.EqualTo(0));
        Assert.That(m.Performing, Is.False);
        Assert.That(mix.MusicVolume, Is.EqualTo(0.75f));

        // Subsequent fade ticks in the new field must NOT overwrite BGM back to 0.0
        fadeNow = 1600;
        fades.Update();
        Assert.That(mix.MusicVolume, Is.EqualTo(0.75f));
    }

    [Test]
    public void RemoteActorRemovedWithoutPacket4ReleasesSlotAndRestoresBgm()
    {
        var order = new List<string>();
        var m = new InstrumentManager
        {
            LocalObjectId = () => 5,
            ClientTick = () => 1000,
            ServerTick = () => 1000,
            OffBgmWhilePlayInstrument = () => true,
            ReapplySoundVolumes = () => order.Add("reapply"),
            MusicDuck = on => order.Add(on ? "fadeout" : "fadein"),
        };
        m.OnMapEntered();

        // Remote melodic performer (owner 9, key 7) and remote percussion performer (owner 10, key 8)
        m.OnPacket(new InstrumentMessage.ScoreStart(1, 7, 9, default, 1000, 0, 0, false, "c4"));
        m.OnPacket(new InstrumentMessage.ScoreStart(1, 8, 10, default, 1000, 0, 38, false, "c4"));
        Assert.That(m.Refs, Is.EqualTo(2));
        Assert.That(m.ActiveSlotCount, Is.EqualTo(2));

        // Owner 9 despawns without packet 4 -> slot removed, Refs 2 -> 1
        m.OnActorRemoved(9);
        Assert.That(m.Refs, Is.EqualTo(1));
        Assert.That(m.SlotOf(7), Is.EqualTo(InstrumentManager.NoSlot));

        // Owner 10 despawns without packet 4 -> percussion slot removed, Refs 1 -> 0, BGM restored
        order.Clear();
        m.OnActorRemoved(10);
        Assert.That(m.Refs, Is.EqualTo(0));
        Assert.That(m.ActiveSlotCount, Is.EqualTo(0));
        Assert.That(order[^2..], Is.EqualTo(new[] { "reapply", "fadein" }));
    }

    [Test]
    public void UpdateWithZeroActiveSlotsDoesNoVolumeOrPositionWork()
    {
        int posCalls = 0, concertCalls = 0, volCalls = 0;
        var m = new InstrumentManager
        {
            LocalObjectId = () => 5,
            LocalPosition = () => { posCalls++; return Vector3.Zero; },
            InMusicConcert = () => { concertCalls++; return false; },
            BaseInstrumentVolume = () => { volCalls++; return 100; },
        };

        for (int i = 0; i < 60; i++) m.Update();
        Assert.That(posCalls, Is.EqualTo(0));
        Assert.That(concertCalls, Is.EqualTo(0));
        Assert.That(volCalls, Is.EqualTo(0));
    }

    [Test]
    public void PlayScoreTextAndFileScheduleMidiEventsAndMotionEventsZeroAllocPerFrame()
    {
        var sound = new SpyInstrumentSound();
        var speeds = new List<(int Owner, float Speed)>();
        var motions = new List<(int Owner, int Level)>();
        int tick = 1000;
        var m = new InstrumentManager
        {
            Sound = sound,
            LocalObjectId = () => 5,
            ClientTick = () => tick,
            ServerTick = () => 1000,
            ActorInPlayState = _ => true,
            SetActorAnimSpeed = (o, s) => speeds.Add((o, s)),
            SetActorMotionLevel = (o, l) => motions.Add((o, l)),
            ReadScoreXml = name => name == "demo.ms2mml" ? "<ms2><harmony chord=\"t120 p180 m2 c4 d4\" /><harmony chord=\"e4 f4\" /></ms2>" : null,
        };
        m.OnMapEntered();
        m.EnterPcState();

        // Kind 0: XML score file with tempo P180 (180/120 = 1.5x) and motion M2
        m.OnPacket(new InstrumentMessage.ScoreStart(0, 0, 5, Vector3.Zero, 1000, 0, 0, false, "demo.ms2mml"));
        Assert.That(sound.ChannelTracks, Has.Count.EqualTo(1));
        Assert.That(sound.ChannelTracks[0].Events.Length, Is.EqualTo(8), "4 notes x (NoteOn + NoteOff)");
        // P180 before first note clamps to nNow (instrumentmanager.cpp:809-810) and fires in PlayEvents immediately
        Assert.That(speeds, Is.EqualTo(new[] { (5, 1.5f) }));
        Assert.That(motions, Is.Empty, "M2 waits until score start tick (1300)");

        tick = 1300;
        m.Update();
        Assert.That(motions, Is.EqualTo(new[] { (5, 2) }));

        // Per-frame Update() allocates 0 bytes (3 rounds, minimum, to exclude one-shot tiered-JIT promotion)
        long least = long.MaxValue;
        for (int round = 0; round < 3; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 600; i++)
            {
                tick += 16;
                m.Update();
            }
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(least, Is.EqualTo(0), "InstrumentManager.Update() must allocate 0 bytes per frame");

        // Stop resets anim speed to 1.0f (instrumentmanager.cpp:1012)
        m.OnPacket(new InstrumentMessage.Stop(0, 5, true));
        Assert.That(speeds[^1], Is.EqualTo((5, 1.0f)));
    }

    [Test]
    public void PlaceBlockedRefusesNoteOnPlayScoreAndPlayEnsemble()
    {
        var notices = new List<int>();
        int sounds = 0;
        var sent = new List<Ms2.Net.Wire.IOutPacket>();
        var inst = Item.Create(new ItemData { Id = 1, Type = 1 }, 1); inst.Uid = 10;
        var score = Item.Create(new ItemData { Id = 2, Type = 0xc }, 1); score.Uid = 20;
        score.Record = new EquipItem { Id = 2, Uid = 20, RemainUses = 3 };
        var m = new InstrumentManager
        {
            LocalObjectId = () => 5,
            InParty = () => true,
            PlaceBlocked = () => true,
            FindItem = u => u == 10 ? inst : u == 20 ? score : null,
            CategoryOfInstrument = _ => new InstrumentTable.Category(1, 0, 0, "o4"),
            NoticeById = notices.Add,
            NotThisPlaceSound = () => sounds++,
            Send = sent.Add,
        };
        m.SetInstrument(1, 10);
        m.SetEnsemble(true);
        sent.Clear();

        Assert.That(m.NoteOn(60), Is.False);
        Assert.That(m.PlayScore(20), Is.False);
        Assert.That(m.PlayEnsemble(20), Is.False);
        Assert.That(sent, Is.Empty);
        Assert.That(notices, Is.EqualTo(new[] { 0x62, 0x62, 0x62 }));
        Assert.That(sounds, Is.EqualTo(3));
    }

    [Test]
    public void SustainPedalIsSuppressedOnReedAndPipePrograms()
    {
        var sound = new SpyInstrumentSound();
        var m = new InstrumentManager { Sound = sound, LocalObjectId = () => 1 };
        m.OnMapEntered();

        // Program 0x45 (0x40..0x4f): CC 0x40 skipped (instrumentmanager.cpp:819-820)
        m.PlayScoreText("s1 c4 s0", 1000, 0x45, 0, 0, 0, 1);
        Assert.That(sound.ChannelTracks[^1].Events.Count(e => (e.Message & 0xf0) == 0xb0), Is.EqualTo(0));

        // Program 0 (piano): CC 0x40 emitted
        m.PlayScoreText("s1 c4 s0", 1000, 0, 0, 0, 0, 1);
        Assert.That(sound.ChannelTracks[^1].Events.Count(e => (e.Message & 0xf0) == 0xb0), Is.EqualTo(2));
    }

    [Test]
    public void StopIsReentrancySafeWhenClosedCallbackReentersStop()
    {
        var m = new InstrumentManager { LocalObjectId = () => 1 };
        int closedCalls = 0;
        m.Closed += () => { closedCalls++; m.Stop(); };
        m.SetInstrument(1, 10);
        m.EnterPcState();
        m.Stop();
        Assert.That(closedCalls, Is.EqualTo(1));
        Assert.That(m.InstrumentSelected, Is.False);
    }

    [Test]
    public void PlayScoreFileParsesUtf8BomXml()
    {
        var sound = new SpyInstrumentSound();
        var m = new InstrumentManager
        {
            Sound = sound,
            LocalObjectId = () => 1,
            ClientTick = () => 1000,
            ReadScoreXml = _ => "\uFEFF<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<ms2><harmony chord=\"t120 c4 d4 e4\" /></ms2>",
        };
        m.OnMapEntered();

        int end = m.PlayScoreFile("35000001.xml", 1000, 0, 0, 0, 0, 1);
        Assert.That(end, Is.GreaterThan(1000), "BOM-prefixed MusicScore XML must parse instead of throwing XmlException");
        Assert.That(sound.ChannelTracks, Has.Count.EqualTo(1));
        Assert.That(sound.ChannelTracks[0].Events.Count(e => (e.Message & 0xf0) == 0x90), Is.EqualTo(3));
    }
}
