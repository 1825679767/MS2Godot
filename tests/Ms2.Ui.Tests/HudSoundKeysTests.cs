using Ms2.Audio;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// <see cref="UiSound.HudKeys"/>, the system sounds the game decodes ahead at each field open, on the data of MS2_DATA and
/// of MS2_GMS2_DATA: every key is a row that resolves to an event with waves for either gender, and every wave is a short
/// one (the game's kept-stream limit, 256 KB of PCM), but for the low health voice, which goes by the job and has longer
/// waves (the heavy gunner's: 627 KB). The list is a small bounded read-ahead: 10 waves, 841 KB of PCM on both data sets,
/// and at most 861 KB for the voice of one gender and job.
/// </summary>
[NonParallelizable]
[DataFixture]
public class HudSoundKeysTests
{
    /// <summary>The game's UiAudio.KeptStreamBytes.</summary>
    const int KeptStreamBytes = 256 * 1024;
    /// <summary>The danger voice's longest wave has its own bound: the heavy gunner's is over the kept-stream limit.</summary>
    const int VoiceBytes = 1024 * 1024;

    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void TheHudKeysAreASmallReadAhead(string variable)
    {
        var d = DataSets.Dir();
        using var packs = new PackSet(d);
        var table = SystemSoundTable.Parse(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", "table/systemsound.xml")));
        bool kr = TablePath.Region(e => packs.Exists("Xml", e)) == "kr";
        var lib = new SoundLibrary(System.IO.Path.Combine(d, "Sound"), kr ? 0 : 2);
        Assert.That(UiSound.HudKeys, Does.Contain(LowHpVoice.DangerSound), "the voice plays in a fight: it is decoded before one");
        int[] jobs = { 1, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110 };
        var common = new Dictionary<string, long>();                          // the keys that do not go by the job
        var voice = new Dictionary<(int, int), Dictionary<string, long>>();   // the danger voice by gender and job
        foreach (var key in UiSound.HudKeys)
            for (int gender = 0; gender <= 1; gender++)
            foreach (int job in key == LowHpVoice.DangerSound ? jobs : new[] { 1 })
            {
                var path = table.Resolve(key, gender, job, false);
                Assert.That(path, Is.Not.Null.And.Not.Empty, $"{key} gender {gender}");
                var clips = lib.ResolveEventClips(path);
                Assert.That(clips, Is.Not.Null.And.Not.Empty, $"{key}: {path}");
                foreach (var c in clips)
                {
                    long pcm = (long)(c.Seconds * c.Frequency * System.Math.Max(1, c.Channels) * 2);
                    Assert.That(pcm, Is.LessThanOrEqualTo(key == LowHpVoice.DangerSound ? VoiceBytes : KeptStreamBytes), $"{key}: {c.Name}");
                    var waves = common;
                    if (key == LowHpVoice.DangerSound && !voice.TryGetValue((gender, job), out waves)) voice[(gender, job)] = waves = new();
                    waves[c.Name] = pcm;
                }
            }
        long bytes = common.Values.Sum(), most = voice.Values.Max(v => v.Values.Sum());
        TestContext.Out.WriteLine($"{variable}: {UiSound.HudKeys.Length} keys, {common.Count} waves, {bytes / 1024} KB of PCM; the danger voice " +
                                  string.Join(", ", voice.Select(v => $"{v.Key}: {v.Value.Count} waves {v.Value.Values.Sum() / 1024} KB max {v.Value.Values.Max() / 1024}")));
        Assert.That(common.Count, Is.LessThanOrEqualTo(64));
        Assert.That(bytes + most, Is.LessThanOrEqualTo(8 << 20), "one character's read-ahead");
    }
}
