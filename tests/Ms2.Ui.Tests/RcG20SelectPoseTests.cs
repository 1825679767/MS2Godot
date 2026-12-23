using Ms2.Audio;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The character select poses over the whole list: every job group of table/pcactiondata.xml with a CHARACTER_SELECT_BORE row,
/// both genders, on each data set. The keys come from the body's companion xml, which both sets have (GMS2 has no anikeyinfo/).
/// Each start of the pose throws its effect key, whose effect has exactly one voice for the owner's gender and job, with a wave
/// in the banks; the "emo_" keys name emotions of the gender's faces.
/// </summary>
[DataFixture]
public class RcG20SelectPoseTests
{
    /// <summary>The 11 jobs (UserEntry.JobCode).</summary>
    static readonly int[] Jobs = { 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110 };

    static IEnumerable<(int job, int gender, SelectPose pose)> Poses(PackSet packs)
    {
        foreach (int job in Jobs)
            for (int gender = 0; gender < 2; gender++)
                yield return (job, gender, SelectPose.For(packs, job, gender));
    }

    static List<string> Texts(SelectPose.Sequence s, string prefix) =>
        s.Keys.Select(k => k.text).Where(t => t.StartsWith(prefix, StringComparison.Ordinal)).ToList();

    [Test, GameData]
    public void EveryJobsPoseHasItsEffectAndItsFaceKeys()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var faces = new EmotionTable(packs, EmotionTable.Item);
        var noFace = new List<string>();
        int n = 0;
        foreach (var (job, gender, pose) in Poses(packs))
        {
            string who = $"job {job} gender {gender}";
            Assert.That(pose, Is.Not.Null, who);
            Assert.That(Texts(pose.Bore, "effect_"), Has.Count.EqualTo(1), who + ": the pose's effect");
            Assert.That(pose.Bore.Keys.First(k => k.text.StartsWith("effect_")).time, Is.EqualTo(0), who);
            var group = faces.CommonGroup(gender == 0 ? "malecustom" : "femalecustom");
            Assert.That(group, Is.Not.Null, who);
            foreach (var (s, named) in new[] { (pose.Bore, true), (pose.BoreIdle, false) })
            {
                // PCBase::TextKeyEvent's other keys (pcbase.cpp:997-1042), which the preview's player does not take
                foreach (string other in new[] { "ani_eff_", "run", "walk" }) Assert.That(Texts(s, other), Is.Empty, $"{who}: {s.Name}");
                var emo = Texts(s, "emo_");
                if (emo.Count == 0) { noFace.Add($"{gender} {s.Name}"); continue; }
                foreach (var e in emo)
                {
                    // the idle's key names an emotion no common group has: PCBase::FUN_14166ef10 (pcbase.cpp:3689-3698)
                    // leaves the face as it is then, so the pose's own face stays through the idle
                    var emotion = group.Find(e["emo_".Length..]);
                    Assert.That(emotion != null, Is.EqualTo(named), $"{who}: {e}");
                    if (named) Assert.That(emotion.Texture, Is.Not.Null, $"{who}: {e} changes the face");
                    n++;
                }
            }
        }
        // the data's own two poses without a face key
        Assert.That(noFace, Is.EquivalentTo(new[] { "1 Ranger_CharacterSelect_Bore_A", "1 Thief_CharacterSelect_Bore_A" }));
        TestContext.Progress.WriteLine($"{DataSets.Dir()}: {n} face keys");
    }

    [Test, GameData]
    public void EveryJobAndGenderSaysOneVoiceOfItsOwn()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var table = EffectTable.For(packs);
        var soundDir = Path.Combine(DataSets.Dir(), "Sound");
        if (!File.Exists(Path.Combine(soundDir, "MS2Sound.fev"))) Assert.Ignore($"no Sound/MS2Sound.fev under {DataSets.Dir()}");
        var lib = new SoundLibrary(soundDir, TablePath.Region(e => packs.Exists("Xml", e)) == "kr" ? 0 : 2);
        var parts = new List<EffectPart>();
        var voices = new HashSet<string>();
        int nifs = 0;
        foreach (var (job, gender, pose) in Poses(packs))
        {
            string who = $"job {job} gender {gender}";
            var owner = SelectPose.Owner(gender, job);
            foreach (var s in new[] { pose.Bore, pose.BoreIdle })
                foreach (var key in Texts(s, "effect_"))
                {
                    var effect = table.Get(SelectPose.EffectOf(key));
                    Assert.That(effect, Is.Not.Empty, $"{who}: {key}");
                    Assert.That(effect.Select(p => p.Type).Distinct(), Is.SubsetOf(new[] { "nif", "soundEvent" }), $"{who}: {key}: the kinds the player plays");
                    SelectPose.Parts(effect, owner, parts);
                    nifs += parts.Count(p => p.Type == "nif");
                    var sounds = parts.Where(p => p.Type == "soundEvent").ToList();
                    Assert.That(sounds, Has.Count.EqualTo(s == pose.Bore ? 1 : 0), $"{who}: {key}: voices");
                    foreach (var p in sounds)
                    {
                        Assert.That(p.Gender, Is.EqualTo(gender), who);
                        Assert.That(p.DoNotStop, Is.False, who + ": the voice stops with the preview");
                        string path = p.SoundGroup + "/" + p.SoundEventFor(job, false);
                        Assert.That(lib.ResolveEvent(path), Is.Not.Null, $"{who}: {path} has a wave");
                        voices.Add(path);
                    }
                }
        }
        Assert.That(voices, Has.Count.EqualTo(22), "a voice of its own for each job and gender");
        Assert.That(nifs, Is.GreaterThan(0), "the bow's, the dagger's and the rune's effects");
    }

    /// <summary>A sequence's keys are the kf's own and then the xml's, and a second character's join does not repeat them.</summary>
    [Test, GameData]
    public void TheKfsOwnKeysComeFirst()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var pose = SelectPose.For(packs, 10, 0);
        int xml = pose.Bore.Keys.Count;
        var own = new List<(double, string)> { (0, "start"), (3, "end") };
        pose.Bore.Join(own);
        pose.Bore.Join(own);
        Assert.That(pose.Bore.Keys, Has.Count.EqualTo(xml + 2));
        Assert.That(pose.Bore.Keys[1].text, Is.EqualTo("end"));
        Assert.That(SelectPose.For(packs, 10, 0).Bore.Keys, Has.Count.EqualTo(xml), "the next pose starts from the xml's");
        Assert.That(SelectPose.For(packs, 12345, 0), Is.Null, "a group without a pose");
    }
}
