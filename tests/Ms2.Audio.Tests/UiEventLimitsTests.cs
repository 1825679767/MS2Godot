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

    [Test]
    public void RapidVoiceLinesLeaveOneSounding()
    {
        var limits = new UiEventLimits();
        var ev = Voice;
        var tickets = new List<int>();
        // eight claims within 0.4 s, each line 1.5 s long
        for (int i = 0; i < 8; i++) tickets.Add(limits.Admit(ev, 1, 1.5, false, i * 0.05));
        Assert.That(tickets.Count(t => t != 0), Is.EqualTo(1), "one line plays, the rest fail");
        Assert.That(tickets[0], Is.Not.Zero, "the first plays");
        Assert.That(limits.SoundingOf(ev, 0.4), Is.EqualTo(1));
        Assert.That(limits.Failed, Is.EqualTo(7));
        // the line ended: the next claim plays
        Assert.That(limits.Admit(ev, 1, 1.5, false, 1.6), Is.Not.Zero);
    }

    [Test]
    public void AStoppedVoiceLineFreesItsEvent()
    {
        var limits = new UiEventLimits();
        var ev = Voice;
        int a = limits.Admit(ev, 1, 5, false, 0);
        Assert.That(limits.Admit(ev, 1, 5, false, 1), Is.Zero);
        limits.Release(a);
        Assert.That(limits.Sounding(a, 1.5), Is.False);
        Assert.That(limits.Admit(ev, 1, 5, false, 2), Is.Not.Zero);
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
}
