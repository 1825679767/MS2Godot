using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Audio.Tests;

/// <summary>An effect's 2D event plays at its own volume wherever it is: CSoundEventEffect sets its position and starts it with
/// no range check (CSoundEventEffect::vfunc_4 @0x141777370, soundeventmgr.cpp:597-610), and FMOD neither attenuates nor pans a
/// 2D event, so the quietest voice choice sees its gain at any distance (<see cref="SoundClip.AudibilityAt"/>).</summary>
[DataFixture]
public class TwoDEventSoundTests
{
    [Test]
    public void TwoDEventIsHeardAtItsGainAnywhere()
    {
        var twoD = new SoundClip { Event = new FevEvent { Is3D = false } };
        foreach (float d in new[] { 0f, 299f, 2999f, 3000f, 20000f })
            Assert.That(twoD.AudibilityAt(0.8f, d), Is.EqualTo(0.8f), $"2D at {d}");
        var noEvent = new SoundClip();   // no event: the inverse distance from the default 300 / 3000 range
        Assert.That(noEvent.AudibilityAt(0.8f, 600), Is.EqualTo(0.4f).Within(1e-6f));
        Assert.That(noEvent.AudibilityAt(0.8f, 3000), Is.Zero);
    }

    /// <summary>The effects' soundEvent parts that resolve to a 2D event: none has a curve (so the voice takes the 2D branch),
    /// and the quest aura's start sound is one, heard at its gain 5000 units away. The library has the voice language the
    /// game uses for the data's region (GameOptions.Voice: Korean for KMS, English for GMS2, which ships only the English
    /// voice banks); with GMS2's voice parts resolved the census grows past the Korean-language count.</summary>
    [DataCase("MS2_DATA", 0)]
    [DataCase("MS2_GMS2_DATA", 2)]
    [GameData]
    public void EffectTwoDEventsHaveNoCurve(string env, int voice)
    {
        var data = DataSets.Dir();
        var packs = AudioData.Packs(data);
        var lib = new SoundLibrary(Path.Combine(data, "Sound"), voice);
        var effects = new EffectTable(packs);
        var parts = packs.List("Xml").Where(e => e.StartsWith("effect/", StringComparison.Ordinal) && e.EndsWith(".xml", StringComparison.Ordinal))
            .SelectMany(e => effects.Get(e["effect/".Length..]) ?? [])
            .Where(p => p.Type == "soundEvent" && !string.IsNullOrEmpty(p.SoundEvent))
            .Select(p => p.SoundGroup == null ? p.SoundEvent : p.SoundGroup + "/" + p.SoundEvent).ToList();
        var (resolved, twoD, withCurve) = Census(lib, parts);
        TestContext.Out.WriteLine($"{env} ({lib.LanguageName}): {parts.Count} soundEvent parts, {resolved} resolved, {twoD} to a 2D event, {withCurve} of them with a curve");
        Assert.That(twoD, Is.GreaterThan(100));
        Assert.That(withCurve, Is.Zero);
        if (voice != 0)
        {
            int korean = Census(new SoundLibrary(Path.Combine(data, "Sound")), parts).Resolved;
            TestContext.Out.WriteLine($"{env} (Korea): {korean} resolved");
            Assert.That(resolved, Is.GreaterThan(korean), "the region's voice language resolves the voice parts");
        }
        var aura = effects.Get("ch/quest/eff_quest_fullaura_gray_start.xml").First(p => p.Type == "soundEvent");
        var auraClip = AudioData.AnyClip(lib, aura.SoundGroup == null ? aura.SoundEvent : aura.SoundGroup + "/" + aura.SoundEvent);
        Assert.That(auraClip.Is2D, Is.True);
        Assert.That(auraClip.AudibilityAt(1, 5000), Is.EqualTo(1f));
    }

    /// <summary>The low-time clock's effect (commonresource.xml timeLimit) has no owner and no transform: the timer dialogs start it
    /// with CEffectService::FUN_1411a49c0 (effectservice.cpp:1253, uitimerdialog.cpp:77-80), so CSoundEventEffect::vfunc_3
    /// (@0x141776760, soundeventmgr.cpp:456) roots its sound at the world origin, as ours does. Its one sound is a 2D event
    /// that is not attached to a node, so it is heard at its own gain however far the player is from the origin.</summary>
    [DataCase("MS2_DATA", 0)]
    [DataCase("MS2_GMS2_DATA", 2)]
    [GameData]
    public void TheLowTimeClockSoundIsATwoDEventHeardFarFromTheOrigin(string env, int voice)
    {
        var data = DataSets.Dir();
        var packs = AudioData.Packs(data);
        var lib = new SoundLibrary(Path.Combine(data, "Sound"), voice);
        var common = System.Text.Encoding.UTF8.GetString(packs.Read("Xml", "table/commonresource.xml"));
        var name = System.Text.RegularExpressions.Regex.Match(common, "<timeLimit\\s+value=\"([^\"]+)\"",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase).Groups[1].Value;
        var sounds = (new EffectTable(packs).Get(name) ?? []).Where(p => p.Type == "soundEvent").ToList();
        Assert.That(sounds, Has.Count.EqualTo(1), env);
        Assert.That(sounds[0].AttachToNode, Is.False, env);
        var clip = AudioData.AnyClip(lib, sounds[0].SoundGroup == null ? sounds[0].SoundEvent : sounds[0].SoundGroup + "/" + sounds[0].SoundEvent);
        Assert.That(clip, Is.Not.Null, env);
        Assert.That(clip.Is2D, Is.True, env);
        Assert.That(clip.AudibilityAt(1, 20000), Is.EqualTo(1f), env);
    }

    static (int Resolved, int TwoD, int WithCurve) Census(SoundLibrary lib, List<string> events)
    {
        int resolved = 0, twoD = 0, withCurve = 0;
        foreach (var ev in events)
        {
            var clip = AudioData.AnyClip(lib, ev);
            if (clip == null) continue;
            resolved++;
            if (!clip.Is2D) continue;
            twoD++;
            if (clip.Rolloff != null) withCurve++;
        }
        return (resolved, twoD, withCurve);
    }
}
