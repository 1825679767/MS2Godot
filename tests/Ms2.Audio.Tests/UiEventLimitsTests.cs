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

    [Test]
    public void AnImmediateStopInvokesTheOwnersStopOnce()
    {
        var limits = new UiEventLimits();
        var ev = new FevEvent { MaxPlaybacks = 3, MaxPlaybacksBehavior = EffectVoiceSlots.JustFail, Priority = 128 };
        int stops = 0;
        int a = limits.Admit(ev, 1, 5, false, 0);
        limits.Bind(a, () => stops++);
        Assert.That(limits.Stop(a, false, 1), Is.GreaterThanOrEqualTo(0), "the slot to stop");
        Assert.That(stops, Is.EqualTo(1), "the owner's stop ran");
        Assert.That(limits.Sounding(a, 1.1), Is.False);
        Assert.That(limits.Stop(a, false, 1.1), Is.EqualTo(-1), "a second stop of the same ticket finds nothing");
        Assert.That(stops, Is.EqualTo(1), "and does not stop again");
        // a doNotStop stop stays bound until it is due, then runs once through StopDue
        int b = limits.Admit(ev, 1, 50, false, 2);
        limits.Bind(b, () => stops++);
        Assert.That(limits.Stop(b, true, 2), Is.EqualTo(-1));
        Assert.That(stops, Is.EqualTo(1));
        limits.StopDue(2 + EffectVoiceSlots.DoNotStopSeconds + 0.1);
        Assert.That(stops, Is.EqualTo(2));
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
        var lib = new SoundLibrary(soundDir, AudioData.IsKr(packs) ? voice : DataSets.VoiceLanguage(soundDir));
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
    /// The client has one FMOD event system, so a system sound and a 3D effect sound of the same event share its instances, and
    /// here they share one pool (<see cref="UiEventLimits"/>, which the UI's players and FieldAudio's 3D voices both take their
    /// instances and voices from). This counts the events that matter for that: the system sound events (every row, gender and
    /// job) that an effect/*.xml soundEvent part also names. There are 35 such parts of 29 events on both data sets (the goldChest
    /// voices, the fishing and notice sounds, system_Taxi_Arrive); 28 events just fail, 1 (system_Taxi_Arrive, max 3) just fails
    /// if quietest, and none steals, so on today's data only the pool's count and its just-fail rows reach the shared events.
    /// </summary>
    [DataCase("MS2_DATA", 0)]
    [DataCase("MS2_GMS2_DATA", 2)]
    [GameData]
    public void SystemSoundEventsAnEffectAlsoPlaysShareOnePool(string variable, int voice)
    {
        var d = DataSets.Dir();
        var soundDir = Path.Combine(d, "Sound");
        if (!File.Exists(Path.Combine(soundDir, "MS2Sound.fev"))) Assert.Ignore($"no Sound/MS2Sound.fev under {variable}");
        using var packs = new PackSet(d);
        var table = SystemSoundTable.Parse(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", "table/systemsound.xml")));
        var lib = new SoundLibrary(soundDir, AudioData.IsKr(packs) ? voice : DataSets.VoiceLanguage(soundDir));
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
        var shared = new HashSet<FevEvent>();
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
                if (ev != null && system.TryGetValue(ev, out var key)) { both.Add($"{key}: {part.SoundGroup}/{part.SoundEvent} in {entry}"); shared.Add(ev); }
            }
        }
        TestContext.Progress.WriteLine($"{variable}: {system.Count} system sound events, {effects} effect files, {both.Count} effect sound parts of a system sound event");
        var byBehavior = shared.GroupBy(e => e.MaxPlaybacksBehavior).OrderBy(g => g.Key).Select(g => $"behavior {g.Key}: {g.Count()}");
        TestContext.Progress.WriteLine($"{variable}: {shared.Count} shared events by max playbacks behavior: {string.Join(", ", byBehavior)}");
        Assert.That(system.Count, Is.GreaterThan(100));
        Assert.That(effects, Is.GreaterThan(100));
        Assert.That(both.Count, Is.EqualTo(35), "the effect parts of a system sound event: " + string.Join("\n", both.Take(40)));
        Assert.That(shared.Count, Is.EqualTo(29), "the distinct events both paths play");
        Assert.That(shared.Count(e => e.MaxPlaybacksBehavior == EffectVoiceSlots.JustFail), Is.EqualTo(28));
        Assert.That(shared.Count(e => e.MaxPlaybacksBehavior == EffectVoiceSlots.JustFailIfQuietest), Is.EqualTo(1));
        Assert.That(shared.Count(e => e.MaxPlaybacksBehavior is EffectVoiceSlots.StealOldest or EffectVoiceSlots.StealNewest or EffectVoiceSlots.StealQuietest),
            Is.Zero, "no shared event steals (the pool's steal rows are held by the tests below)");
    }

    // "UI" and "3D" below are two owners of one pool: each binds its own stop and is stopped by a steal made by the other.

    [Test]
    public void AStealOldestEventTakesTheOtherPathsSound()
    {
        var limits = new UiEventLimits();
        var ev = new FevEvent { MaxPlaybacks = 1, MaxPlaybacksBehavior = EffectVoiceSlots.StealOldest, Priority = 128 };
        int uiStops = 0, fieldStops = 0;
        int ui = limits.Start(ev, 1, 0, 5, false, out bool stolen);
        Assert.That(ui, Is.Not.Zero);
        Assert.That(stolen, Is.False);
        limits.Bind(ui, () => uiStops++);
        int field = limits.Start(ev, 1, 1, 6, false, out stolen);
        Assert.That(field, Is.Not.Zero);
        Assert.That(stolen, Is.True);
        Assert.That(uiStops, Is.EqualTo(1), "the UI's stop ran: the field's sound took the UI sound's instance");
        limits.Bind(field, () => fieldStops++);
        // and the other way round: a UI sound steals the field's
        int ui2 = limits.Start(ev, 1, 2, 7, false, out stolen);
        Assert.That(ui2, Is.Not.Zero);
        Assert.That(fieldStops, Is.EqualTo(1));
        Assert.That(uiStops, Is.EqualTo(1), "the first UI sound's stop does not run twice");
        Assert.That(limits.SoundingOf(ev, 2.5), Is.EqualTo(1));
        Assert.That(limits.SlotOf(ui), Is.EqualTo(-1), "a stolen ticket names nothing");
    }

    [Test]
    public void AJustFailIfQuietestEventSharedByBothPathsStealsTheQuietest()
    {
        var limits = new UiEventLimits();
        var ev = new FevEvent { MaxPlaybacks = 3, MaxPlaybacksBehavior = EffectVoiceSlots.JustFailIfQuietest, Priority = 128 };
        var stopped = new List<float>();
        var held = new List<(int Ticket, int Slot)>();
        foreach (float audibility in new[] { 0.3f, 0.2f, 0.4f })   // three quiet holds of the field's
        {
            float a = audibility;
            int t = limits.Start(ev, a, 0, 10, false, out _);
            Assert.That(t, Is.Not.Zero);
            limits.Bind(t, () => stopped.Add(a));
        }
        int loud = limits.Start(ev, 1, 1, 10, false, out bool stolen);   // a UI sound, louder than every hold
        Assert.That(loud, Is.Not.Zero, "a UI sound louder than the quietest takes its instance");
        Assert.That(stolen, Is.True);
        Assert.That(stopped, Is.EqualTo(new[] { 0.2f }), "the quietest hold of the other path is stopped");
        // a sound quieter than all the three now sounding (0.3, 0.4, 1) fails and stops nothing
        Assert.That(limits.Start(ev, 0.1f, 2, 10, false, out stolen), Is.Zero, "just fail if quietest: the new one is the quietest");
        Assert.That(stolen, Is.False);
        Assert.That(stopped.Count, Is.EqualTo(1));
        Assert.That(limits.SoundingOf(ev, 2.5), Is.EqualTo(3));
    }

    [Test]
    public void ThePoolHasOneHundredVoicesAndFiftyLoopsAcrossBothPaths()
    {
        var limits = new UiEventLimits();
        var important = new FevEvent { Priority = 128 };
        var unimportant = new FevEvent { Priority = 200 };
        var stops = new int[2];
        var order = new List<int>();
        for (int i = 0; i < EffectVoiceSlots.ClientChannels; i++)
        {
            int owner = i % 2;   // 0 UI, 1 field, alternating
            int t = limits.Start(important, 1, 0, 100, false, out _);
            Assert.That(t, Is.Not.Zero, $"sound {i} takes a free voice");
            order.Add(owner);
            int n = i;
            limits.Bind(t, () => { stops[order[n]]++; });
        }
        Assert.That(limits.SoundingCount(1), Is.EqualTo(EffectVoiceSlots.ClientChannels), "100 voices in all, not 100 each");
        Assert.That(limits.Start(unimportant, 1, 1, 100, false, out _), Is.Zero, "the 101st, less important than every sounding one, fails");
        int hundredFirst = limits.Start(important, 1, 1, 100, false, out bool stolen);
        Assert.That(hundredFirst, Is.Not.Zero, "the 101st of equal importance takes the oldest sound's voice");
        Assert.That(stolen, Is.True);
        Assert.That(stops[0] + stops[1], Is.EqualTo(1));
        Assert.That(stops[0], Is.EqualTo(1), "the oldest sound was the UI's (the first start)");
        Assert.That(limits.SoundingCount(1.5), Is.EqualTo(EffectVoiceSlots.ClientChannels));

        // 50 loops in all, whoever owns them; the 51st takes the oldest looping voice
        var loops = new UiEventLimits();   // unimportant (priority 200) is less important than important (128)
        var loopStops = new List<int>();
        var loopTickets = new List<int>();
        for (int i = 0; i < loops.MaxLooping; i++)
        {
            int t = loops.Start(important, 1, 0, 0, true, out _);
            Assert.That(t, Is.Not.Zero);
            int n = i;
            loops.Bind(t, () => loopStops.Add(n));
            loopTickets.Add(t);
        }
        Assert.That(loops.MaxLooping, Is.EqualTo(EffectVoiceSlots.ClientChannels / 2));
        Assert.That(loops.Looping, Is.EqualTo(50));
        int fiftyFirst = loops.Start(important, 1, 1, 0, true, out stolen);
        Assert.That(fiftyFirst, Is.Not.Zero);
        Assert.That(stolen, Is.True, "the 51st looping sound takes a looping voice");
        Assert.That(loopStops, Is.EqualTo(new[] { 0 }), "the oldest looping sound is stopped");
        Assert.That(loops.Looping, Is.EqualTo(50), "still 50");
        // a one-shot never takes a looping voice: 50 are free
        for (int i = 0; i < 50; i++) Assert.That(loops.Start(important, 1, 2, 100, false, out _), Is.Not.Zero);
        // every voice holds a sound now: a less important one-shot fails, an equal one takes a one-shot's voice, never a looping one
        Assert.That(loops.Start(unimportant, 1, 2, 100, false, out _), Is.Zero);
        Assert.That(loops.Start(important, 1, 2, 100, false, out stolen), Is.Not.Zero);
        Assert.That(stolen, Is.True);
        Assert.That(loops.Looping, Is.EqualTo(50), "the 50 loops keep their voices");
        Assert.That(loopStops, Is.EqualTo(new[] { 0 }), "no looping sound was stopped by a one-shot");
    }

    [Test]
    public void AFieldThatLeavesFreesOnlyItsOwnSlots()
    {
        var limits = new UiEventLimits();
        var ev = new FevEvent { MaxPlaybacks = 4, MaxPlaybacksBehavior = EffectVoiceSlots.JustFail, Priority = 128 };
        var field = new List<int>();   // the slots the field's sounds hold
        var uiTickets = new List<int>();
        for (int i = 0; i < 4; i++)
        {
            bool loops = i == 2;
            int t = limits.Start(ev, 1, 0, 10, loops, out _);
            if (i % 2 == 0) field.Add(limits.SlotOf(t)); else uiTickets.Add(t);
        }
        Assert.That(limits.Looping, Is.EqualTo(1));
        // the field leaves: every slot it holds is freed (a looping one too), the UI's sounds stay
        foreach (int slot in field) limits.Free(slot);
        Assert.That(limits.Looping, Is.Zero, "the field's loop is gone");
        Assert.That(limits.SoundingOf(ev, 1), Is.EqualTo(2), "the UI's two sounds still hold their instances");
        foreach (int t in uiTickets) Assert.That(limits.Sounding(t, 1), Is.True);
        Assert.That(limits.Start(ev, 1, 1, 10, false, out _), Is.Not.Zero, "a freed instance is free again");
        Assert.That(limits.Start(ev, 1, 1, 10, false, out _), Is.Not.Zero);
        Assert.That(limits.Start(ev, 1, 1, 10, false, out _), Is.Zero, "and the event's four are taken again");
    }
}
