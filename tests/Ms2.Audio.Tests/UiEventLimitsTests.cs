using Ms2.Audio;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Audio.Tests;

/// <summary>
/// The UI sounds under their FMOD event limits (<see cref="UiEventLimits"/>): a character voice line of a system sound (PC_*,
/// the trophy and title rewards' voice) is an event of one instance that just fails, so claiming rewards fast plays one voice line
/// at a time and the others are dropped, as in the client; over every system sound row of the KR data (MS2_DATA) and the NA data
/// (MS2_GMS2_DATA) an event started one time more than its max playbacks in one instant keeps exactly its max sounding.
/// </summary>
[DataFixture]
public class UiEventLimitsTests
{
    static FevEvent Voice => new() { MaxPlaybacks = 1, MaxPlaybacksBehavior = EffectVoiceSlots.JustFail, Priority = 128 };

    // a sound's instance is held for its length plus the backstop, or until its owner (the player's Finished, a stop) releases it
    const double Held = 1.5 + UiEventLimits.Backstop;

    [Test]
    public void RapidVoiceLinesLeaveOneSounding()
    {
        var limits = new UiEventLimits();
        var ev = Voice;
        var tickets = new List<int>();
        // eight claims within 0.4 s, each line 1.5 s long
        for (int i = 0; i < 8; i++) tickets.Add(limits.Admit(ev, 1, Held, false, i * 0.05));
        Assert.That(tickets.Count(t => t != 0), Is.EqualTo(1), "one line plays, the rest fail");
        Assert.That(tickets[0], Is.Not.Zero, "the first plays");
        Assert.That(limits.SoundingOf(ev, 0.4), Is.EqualTo(1));
        Assert.That(limits.Failed, Is.EqualTo(7));
        // the line is still playing past its length when its player has not ended (a mixer behind the clock): still one
        Assert.That(limits.Admit(ev, 1, Held, false, 1.6), Is.Zero, "the line's own end frees its instance, not the clip length");
        // the line's player ended: the next claim plays
        limits.Release(tickets[0]);
        Assert.That(limits.Admit(ev, 1, Held, false, 1.7), Is.Not.Zero);
    }

    [Test]
    public void AdmitReleaseAdmitAtTheSameInstantPlays()
    {
        var limits = new UiEventLimits();
        var ev = Voice;
        int a = limits.Admit(ev, 1, Held, false, 5);
        Assert.That(a, Is.Not.Zero);
        Assert.That(limits.Admit(ev, 1, Held, false, 5), Is.Zero, "the instance is held");
        limits.Release(a);
        Assert.That(limits.SoundingOf(ev, 5), Is.Zero, "released: nothing of the event sounds, at the same instant");
        Assert.That(limits.Admit(ev, 1, Held, false, 5), Is.Not.Zero, "and the next claim plays with no time step");
    }

    [Test]
    public void ALineWhoseEndNeverCameFreesItsEventAtTheBackstop()
    {
        var limits = new UiEventLimits();
        var ev = Voice;
        Assert.That(limits.Admit(ev, 1, Held, false, 0), Is.Not.Zero);
        Assert.That(limits.Admit(ev, 1, Held, false, 1.5 + UiEventLimits.Backstop - 0.1), Is.Zero);
        Assert.That(limits.Admit(ev, 1, Held, false, Held + 0.1), Is.Not.Zero);
    }

    [Test]
    public void AReleasedTicketReleasedAgainFreesNothingElse()
    {
        var limits = new UiEventLimits();
        var ev = Voice;
        int a = limits.Admit(ev, 1, Held, false, 0);
        limits.Release(a);
        int b = limits.Admit(ev, 1, Held, false, 0);
        limits.Release(a);   // the first sound's late Finished
        Assert.That(limits.Sounding(b, 0.1), Is.True, "a stale release does not free the newer sound");
        Assert.That(limits.Admit(ev, 1, Held, false, 0.1), Is.Zero);
    }

    [Test]
    public void AnotherEventPlaysBesideAVoiceLine()
    {
        var limits = new UiEventLimits();
        Assert.That(limits.Admit(Voice, 1, 5, false, 0), Is.Not.Zero);
        Assert.That(limits.Admit(Voice, 1, 5, false, 0.1), Is.Not.Zero, "an event of its own");
        Assert.That(limits.Admit(null, 1, 5, false, 0.2), Is.Not.Zero, "a sound with no event is not limited");
        Assert.That(limits.Admit(null, 1, 5, false, 0.3), Is.Not.Zero);
    }

    [Test]
    public void AStealingEventStopsItsOldest()
    {
        var limits = new UiEventLimits();
        var ev = new FevEvent { MaxPlaybacks = 1, MaxPlaybacksBehavior = EffectVoiceSlots.StealOldest, Priority = 128 };
        int stops = 0;
        int a = limits.Admit(ev, 1, 5, false, 0);
        limits.Bind(a, () => stops++);
        int b = limits.Admit(ev, 1, 5, false, 1);
        Assert.That(b, Is.Not.Zero);
        Assert.That(stops, Is.EqualTo(1), "the sounding one is stopped");
        Assert.That(limits.Sounding(a, 1.1), Is.False);
        Assert.That(limits.Sounding(b, 1.1), Is.True);
    }

    [DataCase("MS2_DATA", 0)]
    [DataCase("MS2_GMS2_DATA", 2)]
    [GameData]
    public void EverySystemSoundEventKeepsItsMaxPlaybacks(string variable, int voice)
    {
        var d = DataSets.Dir();
        var soundDir = Path.Combine(d, "Sound");
        if (!File.Exists(Path.Combine(soundDir, "MS2Sound.fev"))) Assert.Ignore($"no Sound/MS2Sound.fev under {variable}");
        using var packs = new PackSet(d);
        var table = SystemSoundTable.Parse(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", "table/systemsound.xml")));
        var lib = new SoundLibrary(soundDir, AudioData.IsKr(packs) ? voice : 2);
        var seen = new HashSet<FevEvent>();
        var bad = new List<string>();
        int voiceEvents = 0, events = 0;
        double now = 0;
        foreach (var (key, p) in table.Rows)
            foreach (int gender in new[] { 0, 1 })
                foreach (int job in new[] { 1, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110 }.Concat(p.JobSounds.Keys).Distinct())
                {
                    if (table.Resolve(key, gender, job) is not { } path) continue;
                    int cut = path.LastIndexOf('/');
                    var ev = lib.Fev.FindEvent(path[(cut + 1)..], path[..cut]);
                    if (ev == null || !seen.Add(ev)) continue;
                    events++;
                    bool isVoice = key.StartsWith("PC_", StringComparison.OrdinalIgnoreCase);
                    if (isVoice) voiceEvents++;
                    var limits = new UiEventLimits();
                    now += 10;
                    int n = Math.Min(ev.MaxPlaybacks, EffectVoiceSlots.ClientChannels) + 1;
                    int played = 0;
                    for (int i = 0; i < n; i++) if (limits.Admit(ev, 1, 3, false, now) != 0) played++;
                    int sounding = limits.SoundingOf(ev, now);
                    if (sounding != Math.Min(ev.MaxPlaybacks, EffectVoiceSlots.ClientChannels))
                        bad.Add($"{key} {path}: {sounding} sounding, max {ev.MaxPlaybacks}");
                    // a voice line of one instance that just fails drops every later one
                    if (isVoice && ev.MaxPlaybacks == 1 && ev.MaxPlaybacksBehavior == EffectVoiceSlots.JustFail && played != 1)
                        bad.Add($"{key} {path}: {played} voice lines played of 2");
                }
        TestContext.Progress.WriteLine($"{variable}: {events} system sound events, {voiceEvents} character voice events, bad {bad.Count}");
        Assert.That(events, Is.GreaterThan(100));
        Assert.That(voiceEvents, Is.GreaterThan(10));
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(30)));
    }

    /// <summary>
    /// The client has one FMOD event system, so a system sound and a 3D effect sound of the same event share its instances; here
    /// the UI sounds (<see cref="UiEventLimits"/>) and the field's effect sounds (FieldAudio's voice slots) count them apart. The
    /// two pools only matter for an event both play, so this counts those: the system sound events (every row, gender and job)
    /// that an effect/*.xml soundEvent part also names. The count is not 0 (35 parts on both data sets, among them the
    /// goldChest voices and the fishing and notice sounds), so each pool counts the other's instances of the event against its
    /// max (<see cref="UiEventLimits.Peer"/>, <c>otherHeld</c> of <see cref="EffectVoiceSlots.Start"/>); the 100 voices still count
    /// apart.
    /// </summary>
    [DataCase("MS2_DATA", 0)]
    [DataCase("MS2_GMS2_DATA", 2)]
    [GameData]
    public void SystemSoundEventsAnEffectAlsoPlaysAreCounted(string variable, int voice)
    {
        var d = DataSets.Dir();
        var soundDir = Path.Combine(d, "Sound");
        if (!File.Exists(Path.Combine(soundDir, "MS2Sound.fev"))) Assert.Ignore($"no Sound/MS2Sound.fev under {variable}");
        using var packs = new PackSet(d);
        var table = SystemSoundTable.Parse(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", "table/systemsound.xml")));
        var lib = new SoundLibrary(soundDir, AudioData.IsKr(packs) ? voice : 2);
        var system = new Dictionary<FevEvent, string>();
        foreach (var (key, p) in table.Rows)
            foreach (int gender in new[] { 0, 1 })
                foreach (int job in new[] { 1, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110 }.Concat(p.JobSounds.Keys).Distinct())
                {
                    if (table.Resolve(key, gender, job) is not { } path) continue;
                    int cut = path.LastIndexOf('/');
                    if (lib.Fev.FindEvent(path[(cut + 1)..], path[..cut]) is { } ev) system.TryAdd(ev, key);
                }
        var fx = new Ms2.Formats.World.EffectTable(packs);
        var both = new SortedSet<string>(StringComparer.Ordinal);
        int effects = 0;
        foreach (var entry in packs.List("Xml"))
        {
            if (!entry.StartsWith("effect/", StringComparison.Ordinal) || !entry.EndsWith(".xml", StringComparison.Ordinal)) continue;
            var parts = fx.Get(entry["effect/".Length..]);
            if (parts == null) continue;
            effects++;
            foreach (var part in parts)
            {
                if (part.Type != "soundEvent" || string.IsNullOrEmpty(part.SoundEvent)) continue;
                var ev = part.SoundGroup == null ? lib.Fev.FindEvent(part.SoundEvent) : lib.Fev.FindEvent(part.SoundEvent, part.SoundGroup);
                if (ev != null && system.TryGetValue(ev, out var key)) both.Add($"{key}: {part.SoundGroup}/{part.SoundEvent} in {entry}");
            }
        }
        TestContext.Progress.WriteLine($"{variable}: {system.Count} system sound events, {effects} effect files, {both.Count} effect sound parts of a system sound event");
        Assert.That(system.Count, Is.GreaterThan(100));
        Assert.That(effects, Is.GreaterThan(100));
        Assert.That(both.Count, Is.EqualTo(35), "the events the two pools share: " + string.Join("\n", both.Take(40)));
    }

    [Test]
    public void AnEventsInstancesInTheOtherPoolCountAgainstItsMax()
    {
        var ev = Voice;
        var limits = new UiEventLimits { Peer = e => e == ev ? 1 : 0 };   // an effect sound holds the one instance
        Assert.That(limits.Admit(ev, 1, Held, false, 0), Is.Zero, "the effect's instance is the event's one");
        limits.Peer = _ => 0;
        int a = limits.Admit(ev, 1, Held, false, 0);
        Assert.That(a, Is.Not.Zero);
        // and the effect side: the UI's instance counts against it
        var slots = new EffectVoiceSlots(EffectVoiceSlots.ClientChannels, EffectVoiceSlots.ClientChannels / 2);
        Assert.That(slots.Start(ev, 1, EffectVoiceSlots.JustFail, 128, 1, 0, 3, out _, false, limits.SoundingOf(ev, 0)), Is.Zero);
        limits.Release(a);
        Assert.That(slots.Start(ev, 1, EffectVoiceSlots.JustFail, 128, 1, 0, 3, out _, false, limits.SoundingOf(ev, 0)), Is.Not.Zero);
        // a steal needs an instance of its own pool to take
        var steal = new FevEvent { MaxPlaybacks = 1, MaxPlaybacksBehavior = EffectVoiceSlots.StealOldest, Priority = 128 };
        Assert.That(new EffectVoiceSlots(10).Start(steal, 1, EffectVoiceSlots.StealOldest, 128, 1, 0, 3, out bool stolen, false, 1), Is.Zero);
        Assert.That(stolen, Is.False);
    }
}
