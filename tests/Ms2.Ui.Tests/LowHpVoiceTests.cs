using Ms2.Audio;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The own Stat packet's health sounds (CSceneStateGame::OnStat, scenestategame.cpp:9465-9476).</summary>
public class LowHpVoiceTests
{
    static LowHpVoice.Health Hp(long now, long max) => new(max, max, now);

    // through or onto 30 % on the way down; 30 % of 100 is a little over 30 as a float, so 30 of 100 is under it already
    [TestCase(1000, 299, 1000, LowHpVoice.DangerSound)]
    [TestCase(301, 299, 1000, LowHpVoice.DangerSound)]
    [TestCase(301, 300, 1000, LowHpVoice.DangerSound)]
    [TestCase(300, 299, 1000, LowHpVoice.DangerSound)]
    [TestCase(1000, 1, 1000, LowHpVoice.DangerSound)]
    [TestCase(31, 30, 100, LowHpVoice.DangerSound)]
    [TestCase(30, 29, 100, LowHpVoice.StaysLowSound)]
    // under it before: only the second sound, which has no row; the voice is not repeated on more damage or a small heal
    [TestCase(299, 200, 1000, LowHpVoice.StaysLowSound)]
    [TestCase(100, 200, 1000, LowHpVoice.StaysLowSound)]
    // over it, unchanged, back over it, dead, revived
    [TestCase(1000, 301, 1000, null)]
    [TestCase(299, 299, 1000, null)]
    [TestCase(200, 600, 1000, null)]
    [TestCase(1000, 0, 1000, null)]
    [TestCase(0, 1000, 1000, null)]
    public void TheVoicePlaysOnTheWayDownThroughThirtyPercent(long before, long now, long max, string sound) =>
        Assert.That(LowHpVoice.SoundFor(Hp(before, max), Hp(now, max)), Is.EqualTo(sound));

    [Test]
    public void AChangedMaximumIsTheNewThreshold()
    {
        // the client compares both values with 30 % of the new maximum
        Assert.That(LowHpVoice.SoundFor(Hp(500, 1000), Hp(500, 2000)), Is.EqualTo(LowHpVoice.StaysLowSound), "500 was under 600 already");
        Assert.That(LowHpVoice.SoundFor(Hp(600, 1000), Hp(600, 2000)), Is.EqualTo(LowHpVoice.DangerSound), "exactly on it");
        Assert.That(LowHpVoice.SoundFor(Hp(900, 1000), Hp(900, 2000)), Is.Null);
    }

    /// <summary>The health as the packets bring it: the new character's own values are the start, so entering a map with low health
    /// is silent; a Stat without the health changes nothing.</summary>
    [Test]
    public void OnlyAStatWithTheHealthPlays()
    {
        var me = new MyCharacter();
        string Apply(byte stat, params long[] v)
        {
            var before = LowHpVoice.Health.Of(me);
            me.Apply(new PlayerStat(1, new Dictionary<byte, long[]> { [stat] = v }));
            return LowHpVoice.SoundFor(before, LowHpVoice.Health.Of(me));
        }
        me.Stats0[PlayerStat.Health] = me.Stats1[PlayerStat.Health] = 1000; me.Stats2[PlayerStat.Health] = 900;   // FieldAddUser
        Assert.That(Apply(PlayerStat.Spirit, 100, 100, 5), Is.Null);
        Assert.That(Apply(PlayerStat.Health, 1000, 1000, 250), Is.EqualTo(LowHpVoice.DangerSound));
        Assert.That(Apply(PlayerStat.Stamina, 100, 100, 5), Is.Null);
        Assert.That(Apply(PlayerStat.Health, 1000, 1000, 250), Is.Null);
        Assert.That(Apply(PlayerStat.Health, 1000, 1000, 800), Is.Null);
        Assert.That(Apply(PlayerStat.Health, 1000, 1000, 250), Is.EqualTo(LowHpVoice.DangerSound), "a second crossing");
    }

    [Test]
    public void TheOwnStatPacketPlaysIt()
    {
        string body = HudSource.Body("../net/LiveSession.LowHpVoice.cs", " OnOwnStat(");
        int before = body.IndexOf("Health.Of(Me)", StringComparison.Ordinal), apply = body.IndexOf("Me.Apply(st)", StringComparison.Ordinal);
        int play = body.IndexOf("UiSound.Play(sound)", StringComparison.Ordinal);
        Assert.That(before, Is.GreaterThan(0));
        Assert.That(apply, Is.GreaterThan(before));
        Assert.That(play, Is.GreaterThan(apply));
        Assert.That(HudSource.File("../net/LiveSession.cs"), Does.Contain("if (own) OnOwnStat(PlayerStat.Read(p.Reader()));"));
    }
}

/// <summary>The voice's row on both data sets: every job has its own line for each gender; the second sound has no row.</summary>
[NonParallelizable]
[DataFixture]
public class LowHpVoiceDataTests
{
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void EveryJobAndGenderHasItsOwnLine(string variable)
    {
        using var packs = new PackSet(DataSets.Dir());
        var table = SystemSoundTable.Parse(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", "table/systemsound.xml")));
        int[] jobs = { 1, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110 };
        var lines = new HashSet<string>();
        foreach (int job in jobs)
            for (int gender = 0; gender <= 1; gender++)
            {
                string path = table.Resolve(LowHpVoice.DangerSound, gender, job);
                Assert.That(path, Does.Contain(gender == 0 ? "/Voice/ko/Normal/Male/" : "/Voice/ko/Normal/Female/"), $"job {job}");
                lines.Add(path);
            }
        Assert.That(lines, Has.Count.EqualTo(jobs.Length * 2));
        Assert.That(table.Find(LowHpVoice.StaysLowSound), Is.Null);
    }
}
