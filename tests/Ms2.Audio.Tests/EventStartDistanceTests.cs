using Ms2.Audio;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Audio.Tests;

/// <summary>
/// A sound instance's +6 is its length on its layer's parameter, not a volume (<see cref="FevEvent.DefStartDistances"/>). The
/// numbers are the game's own FMOD Designer runtime (fmod_event.dll and fmodex.dll from the client folder) playing MS2Sound.fev
/// with the "(distance)" parameter set as the client's set3DListenerAttributes makes it (soundservice.cpp:975-999): the
/// channel volume of the taxi's honk Ride_Claxon (System/02100036, the car taxi's arrival effect) is 1 times its curve, and it
/// does not start 720 or more away; a male npc voice (Voice/ko/Normal/Male/90140030) the same way within 834.
/// </summary>
[DataFixture]
[NonParallelizable]
public class EventStartDistanceTests
{
    const string Honk = "MS2Sound/Sound/System/02100036", Voice = "MS2Sound/Sound/Voice/ko/Normal/Male/90140030";

    static SoundLibrary Library()
    {
        var d = DataSets.Dir();
        var soundDir = Path.Combine(d, "Sound");
        if (!File.Exists(Path.Combine(soundDir, "MS2Sound.fev"))) Assert.Ignore($"no Sound/MS2Sound.fev under {DataSets.Var}");
        return new SoundLibrary(soundDir, AudioData.IsKr(AudioData.Packs(d)) ? 0 : 2);
    }

    static SoundClip Clip(SoundLibrary lib, string path) => AudioData.AnyClip(lib, path) ?? throw new AssertionException($"{path} plays nothing");

    /// <summary>What a started sound is heard at: its own volume, its category's slider, its curve; 0 when it does not start
    /// there.</summary>
    static float Heard(SoundClip clip, float distance, float slider) =>
        clip.StartsAt(distance) ? clip.Volume * slider * clip.Rolloff.GainAt(distance) : 0f;

    /// <summary><see cref="Heard"/> without the direct occlusion, which FMOD puts on the channel's 3D occlusion and not on the
    /// channel volume the probe reads (Channel::getVolume): FMOD's channel volume times the category's volume.</summary>
    static float ChannelVolume(SoundClip clip, float distance, float slider) =>
        Heard(clip, distance, slider) / (1 - clip.Rolloff.OcclusionAt(distance));

    /// <summary>The probe's channel volumes of the honk (category volume 1). Before, the clip played at 0.19 of them, everywhere.</summary>
    [Test]
    [GameData]
    public void TheTaxiHonkPlaysAtItsEventVolumeAndStartsWithin715()
    {
        var clip = Clip(Library(), Honk);
        Assert.That(clip.Volume, Is.EqualTo(1f).Within(1e-4f), "the honk's own volume (the event's 1, the probe's channel volume at 0)");
        Assert.That(clip.StartsFrom, Is.EqualTo(0f).Within(1e-3f));
        Assert.That(clip.StartsTo, Is.EqualTo(0.19071f * 3750f).Within(0.5f), "the end of its start range: length 0.1907 of 0..3750");
        foreach (var (d, want) in new[] { (0f, 1f), (100f, 0.9956f), (360f, 0.9471f), (500f, 0.9020f), (700f, 0.8194f), (710f, 0.8148f) })
            Assert.That(ChannelVolume(clip, d, 1f), Is.EqualTo(want).Within(0.002f), $"heard at {d}");
        foreach (var d in new[] { 720f, 900f, 1000f, 1711f, 2582f, 3000f })
            Assert.That(Heard(clip, d, 1f), Is.Zero, $"FMOD does not start it {d} away");
    }

    /// <summary>The category slider scales it as the client's EventCategory::setVolume does (<see cref="SoundMix.Gain"/>).</summary>
    [DataCase("MS2_DATA", 0.56f)]
    [DataCase("MS2_DATA", 0.25f)]
    [DataCase("MS2_GMS2_DATA", 0.56f)]
    [DataCase("MS2_GMS2_DATA", 1f)]
    [GameData]
    public void TheHonkFollowsItsCategorySlider(string variable, float slider)
    {
        var clip = Clip(Library(), Honk);
        var mix = new SoundMix();
        mix.SetCategoryVolume(clip.Category, slider);
        Assert.That(clip.Category, Is.GreaterThanOrEqualTo(0), "the honk has a category slot");
        Assert.That(ChannelVolume(clip, 360f, mix.Gain(clip.Category)), Is.EqualTo(0.9471f * slider).Within(0.002f));
        Assert.That(Heard(clip, 1711f, mix.Gain(clip.Category)), Is.Zero, "the camera of the first report, 1711 away: FMOD starts nothing");
    }

    [Test]
    [GameData]
    public void AnNpcVoicePlaysAtItsEventVolumeAndStartsWithin834()
    {
        var clip = Clip(Library(), Voice);
        // The event's volume is 1 (the probe's channel volume at 0); the clip carries its sub-category's 0.708 on top, which
        // FMOD puts on the category and not on the channel (the probe's audibility 0.5957 = 0.708 x 0.8414).
        Assert.That(clip.Volume, Is.EqualTo(0.708f).Within(0.001f), "the event's 1 times its sub-category's 0.708");
        Assert.That(clip.StartsTo, Is.EqualTo(0.27802f * 3000f).Within(0.5f));
        Assert.That(ChannelVolume(clip, 500f, 1f) / clip.Volume, Is.EqualTo(0.7803f).Within(0.002f));
        Assert.That(Heard(clip, 5000f, 1f), Is.Zero);
    }

    /// <summary>A 2D event's distance parameter is never moved, and a simple event has none: they start anywhere.</summary>
    [Test]
    [GameData]
    public void TwoDAndSimpleEventsStartAnywhere()
    {
        var fev = Library().Fev;
        int twoD = 0, simple = 0;
        foreach (var ev in fev.AllEvents)
        {
            if (ev.Defs.Length == 0 || ev.Is3D && ev.MaxDistance > 0) continue;
            if (!ev.Is3D) twoD++; else simple++;
            foreach (var r in ev.DefStartDistances)
                Assert.That(r, Is.EqualTo((float.NegativeInfinity, float.PositiveInfinity)), ev.FullPath);
        }
        Assert.That(twoD, Is.GreaterThan(0));
    }

    /// <summary>
    /// Every event whose first sound starts only within a distance (the whole list of sounds the fix changes): before, each
    /// played at its length times its volume at every distance; now at its volume, started only within the range. Printed by
    /// group with the loop ones; the honk is among them. A loop outside its range is silent in FMOD and comes back when the
    /// listener does (the probe: System/02100055 and Skill/Assassin/04400011), so its curve ends where its range does
    /// (<see cref="DistanceRolloff.PlaysTo"/>).
    /// </summary>
    [Test]
    [GameData]
    public void EveryEventWithAStartDistance()
    {
        var lib = Library();
        var fev = lib.Fev;
        var byGroup = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        int count = 0, loops = 0, startNotZero = 0;
        foreach (var ev in fev.AllEvents)
        {
            if (ev.Defs.Length == 0) continue;
            var (from, to) = ev.DefStartDistances[0];
            if (float.IsPositiveInfinity(to) && float.IsNegativeInfinity(from)) continue;
            count++;
            if (ev.DefLoops[0])
            {
                loops++;
                var clip = Clip(lib, ev.FullPath);
                Assert.That(clip.Rolloff.PlaysTo, Is.EqualTo(to), $"{ev.FullPath}: its curve ends where its range does");
                Assert.That(clip.Rolloff.GainAt(to + 1f), Is.Zero, $"{ev.FullPath}: silent past its range");
                Assert.That(clip.Rolloff.GainAt(MathF.Max(from, ev.MinDistance) + 1f), Is.GreaterThan(0f), $"{ev.FullPath}: heard inside");
            }
            if (from > ev.MinDistance) startNotZero++;
            var parts = ev.Group.Split('/');
            string g = string.Join('/', parts.Skip(2).Take(parts.Length > 3 && parts[2] == "Voice" ? 4 : 1));
            if (!byGroup.TryGetValue(g, out var list)) byGroup[g] = list = new();
            list.Add($"{ev.Name} {from:F0}..{to:F0} of {ev.MaxDistance:F0} (was x{(to - from) / (ev.MaxDistance - ev.MinDistance):F3}){(ev.DefLoops[0] ? " loops" : "")}");
        }
        TestContext.Progress.WriteLine($"{DataSets.Var}: {count} events start only within a distance ({loops} loop, {startNotZero} start past their min)");
        foreach (var (g, list) in byGroup)
            TestContext.Progress.WriteLine($"  {g}: {list.Count}: {string.Join("; ", list.Take(list.Count > 40 ? 6 : 40))}{(list.Count > 40 ? " ..." : "")}");
        Assert.That(byGroup.Values.SelectMany(l => l).Any(e => e.StartsWith("02100036 ", StringComparison.Ordinal)), Is.True, "the honk");
        Assert.That(loops, Is.EqualTo(2), "the two loops of the probe");
        Assert.That(count, Is.GreaterThan(100));
    }
}
