using Ms2.Audio;
using NUnit.Framework;

namespace Ms2.Audio.Tests;

/// <summary>
/// table/triggervoice.xml (SoundPropertyMgr::LoadTriggerVoice, TriggerVoiceProperty::GetVoice) and the length of the voice a cinematic
/// talk names (CSoundService::GetSoundLength), which sets how long the line stays (uicutscenecinematic.cpp FUN_141909880): a key maps to
/// the voice bank's tag by the player's gender and job group, never to the key itself.
/// </summary>
[DataFixture]
public class TriggerVoiceTableTests
{
    const string Xml = """
        <ms2>
          <voice key="plain" byGender="0" byJob="0" defaultSound="plain_npc" />
          <voice key="gender" byGender="1" byJob="0" defaultSound="gender_m,gender_f" />
          <voice key="genderOne" byGender="1" byJob="0" defaultSound="only_m" />
          <voice key="job" byGender="1" byJob="1" defaultSound="" Job10="k_m,k_f" Job20="b_m" />
          <voice key="split" byGender="0" byJob="0" defaultSound=",a,,b" />
        </ms2>
        """;

    [Test]
    public void TheVoiceIsChosenByGenderAndJobGroupAsGetVoiceDoes()
    {
        var t = TriggerVoiceTable.Parse(Xml);
        Assert.That(t.Count, Is.EqualTo(5));
        Assert.That(t.Find("plain").Voice(0, 10), Is.EqualTo("plain_npc"));
        Assert.That(t.Find("plain").Voice(1, 10), Is.EqualTo("plain_npc"), "one sound: the first for either gender");
        Assert.That(t.Find("plain").Voice(2, 10), Is.Null, "a gender of 2 or more has none");
        Assert.That(t.Find("gender").Voice(0, 10), Is.EqualTo("gender_m"));
        Assert.That(t.Find("gender").Voice(1, 10), Is.EqualTo("gender_f"));
        Assert.That(t.Find("genderOne").Voice(0, 10), Is.Null, "byGender needs exactly two sounds");
        Assert.That(t.Find("job").Voice(1, 10), Is.EqualTo("k_f"));
        Assert.That(t.Find("job").Voice(0, 20), Is.Null, "a byGender job list needs two sounds too");
        Assert.That(t.Find("job").Voice(0, 30), Is.Null, "no list for the job group");
        Assert.That(t.Find("split").Voice(1, 10), Is.EqualTo("b"), "Tokenize drops the empty parts");
        Assert.That(t.Find("missing"), Is.Null);
        Assert.That(t.Find("PLAIN"), Is.Null, "the key's case is kept");
    }

    [Test]
    [GameData]
    [DataCase("MS2_DATA", 2037, 286, 160)]
    [DataCase("MS2_GMS2_DATA", 2037, 286, 160)]
    public void EveryVoiceKeyGivesATagAndTheBanksGiveItsLength(string variable, int keys, int byGender, int empty)
    {
        var packs = AudioData.DataPacks();
        var t = TriggerVoiceTable.Parse(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", "table/triggervoice.xml")));
        Assert.That(t.Count, Is.EqualTo(keys));
        Assert.That(t.Keys.Count(k => t.Find(k).ByGender), Is.EqualTo(byGender));
        // the rows with a sound give a voice for a job group of each gender; the rest list no sound at all (a line never recorded)
        var none = t.Keys.Where(k => TriggerVoiceTable.JobGroups.All(j => t.Find(k).Voice(0, j) == null && t.Find(k).Voice(1, j) == null)).ToList();
        Assert.That(none, Has.Count.EqualTo(empty));
        Assert.That(none.All(k => t.Find(k).Sounds.Count == 0 && t.Find(k).JobSounds.Values.All(l => l.Count == 0)), Is.True, "only rows without any sound give none");

        var dir = Path.Combine(DataSets.Dir(), "Sound");
        if (!File.Exists(Path.Combine(dir, "MS2Sound.fev"))) Assert.Ignore($"{variable} has no Sound/MS2Sound.fev");
        var lib = new SoundLibrary(dir, voiceLanguage: DataSets.VoiceLanguage(dir));
        int tags = 0, asKey = 0, lengths = 0;
        foreach (var k in t.Keys.Except(none))
        {
            var tag = t.Find(k).Voice(0, 10) ?? t.Find(k).Voice(0, TriggerVoiceTable.JobGroups.First(j => t.Find(k).Voice(0, j) != null));
            if (lib.HasVoiceTag(k)) asKey++;
            if (!lib.HasVoiceTag(tag)) continue;
            tags++;
            if (lib.VoiceTagLength(tag) > 0) lengths++;
        }
        TestContext.Out.WriteLine($"{variable}: {keys} keys, {tags} tags in the banks, {lengths} with a length, {asKey} keys that are tags themselves");
        Assert.That(tags, Is.GreaterThan(keys / 2), "most keys map to a tag of the voice banks");
        Assert.That(lengths, Is.EqualTo(tags), "every tag the banks have has a length");
        Assert.That(asKey, Is.LessThan(tags), "the key itself is not the tag");
        Assert.That(lib.VoiceTagLength("no such tag"), Is.EqualTo(-1));
    }
}

/// <summary>
/// CEffectService::PlayTriggerVoice plays the tag as the programmer sound of "MS2Sound/Sound/Voice/ko" "1" through FUN_1411a5110 at
/// the local player (effectservice.cpp:1432-1438): the voice's clip is that event's, with its playback limits and its 2D mode, so
/// the placement drives the skip check only and FMOD neither attenuates nor pans it.
/// </summary>
[DataFixture]
public class TriggerVoiceEventTests
{
    [Test]
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void AVoiceTagPlaysAsTheTriggerVoiceEventsSound(string variable)
    {
        var dir = Path.Combine(DataSets.Dir(), "Sound");
        if (!File.Exists(Path.Combine(dir, "MS2Sound.fev"))) Assert.Ignore($"{variable} has no Sound/MS2Sound.fev");
        var lib = new SoundLibrary(dir, voiceLanguage: DataSets.VoiceLanguage(dir));
        var ev = lib.Fev.FindEvent(SoundLibrary.TriggerVoiceEvent, SoundLibrary.TriggerVoiceGroup);
        Assert.That(ev, Is.Not.Null);
        Assert.That(ev.Is3D, Is.False, "the trigger voice event is 2D (its mode has FMOD_2D)");
        var packs = AudioData.DataPacks();
        var t = TriggerVoiceTable.Parse(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", "table/triggervoice.xml")));
        string tag = t.Keys.Select(k => t.Find(k).Voice(0, 10)).FirstOrDefault(lib.HasVoiceTag);
        Assert.That(tag, Is.Not.Null, "a key whose voice the banks have");
        var clip = lib.ResolveVoiceTag(tag);
        Assert.That(clip.Event, Is.SameAs(ev), "the clip plays the event, so its voice takes the event's playback limits");
        Assert.That(clip.Is2D, Is.True, "neither attenuated nor panned wherever it is placed");
        Assert.That(clip.Volume, Is.EqualTo(ev.Volume * ev.CategoryBelowTop).Within(1e-6));
        Assert.That(clip.Loops, Is.False);
        Assert.That(clip.Category, Is.GreaterThanOrEqualTo(0), "the event's category (EmotionVoice)");
        TestContext.Out.WriteLine($"{variable}: {tag} -> {clip.Name}, event {ev.FullPath} 2D, max playbacks {ev.MaxPlaybacks}, category {ev.Category}");
    }
}
