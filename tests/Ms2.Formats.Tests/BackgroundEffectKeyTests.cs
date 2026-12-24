using System.Numerics;
using System.Text;
using Ms2.Formats.Model;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary><see cref="BackgroundEffectKey"/>: the effects a model's "bgEffect_" text keys play, and the camera shake of a
/// landing tombstone.</summary>
[DataFixture]
public class BackgroundEffectKeyTests
{
    [Test]
    public void OnlyABgEffectKeyNamesAFile()
    {
        Assert.That(BackgroundEffectKey.File("bgEffect_CH/Common/Eff_Tomb_Regen.xml"), Is.EqualTo("CH/Common/Eff_Tomb_Regen.xml"));
        foreach (string other in new[] { null, "", "end", "bgEffect_", "bgeffect_a.xml", "x bgEffect_a.xml" })
            Assert.That(BackgroundEffectKey.File(other), Is.Null, other);
    }

    /// <summary>Both plain tombs have one key, at the start of the regen; its effect has one shake, 0.3 s after the key. Each
    /// graphics quality has a distance to the tomb past which it is not made, wherever on the map the tomb stands (the original
    /// measures from the map's origin).</summary>
    [Test, GameData]
    public void ALandingTombShakesTheCameraNearIt()
    {
        using var packs = NifEnv.Open().Item1;
        var table = new EffectTable(packs);
        string option = Encoding.UTF8.GetString(packs.Read("Xml", "table/effectoption.xml"));
        var into = new List<EffectPart>();
        int tombs = 0;
        var at = new Vector3(4050, -12300, 900);   // a tomb far from the origin
        foreach (string kfm in packs.List("Resource/Model/Map").Where(e => e.Contains("/breakable/tomb/") && e.EndsWith("_ani.kfm")).ToList())
        {
            string xml = KfCompanionKeys.XmlEntry(kfm);
            if (!packs.Exists("Resource/Model/Map", xml)) continue;
            var found = KfCompanionKeys.Parse(PackXml.Parse(packs.Read("Resource/Model/Map", xml)))
                .SelectMany(kf => kf.Value.Select(k => (Kf: kf.Key, k.time, File: BackgroundEffectKey.File(k.text)))).Where(k => k.File != null).ToList();
            Assert.That(found, Has.Count.EqualTo(1), xml);
            Assert.That((found[0].Kf.EndsWith("_Regen_A"), found[0].time), Is.EqualTo((true, 0.0)), xml);
            var parts = table.Get(found[0].File);
            Assert.That(parts, Is.Not.Null, found[0].File);
            for (int quality = 0; quality < 5; quality++)
            {
                var skip = EffectSkipTable.Parse(option, quality);
                float view = skip.ViewDistance(EffectSkipTable.RowVibrate, BackgroundEffectKey.Kind);
                Assert.That(view, Is.InRange(1500f, 3000f), $"quality {quality}");
                BackgroundEffectKey.Shakes(parts, skip, at, at + new Vector3(0, view - 1, 0), 1, into);
                Assert.That(into.Select(p => (p.TypeId, p.StartDelay, p.Duration, p.VibrateAmplitude)),
                    Is.EqualTo(new[] { (EffectSkipTable.TypeVibrate, 0.3f, 0.3f, 12f) }), $"{xml} quality {quality}, near");
                Assert.That(BackgroundEffectKey.Shakes(parts, skip, at, at + new Vector3(view + 1, 0, 0), 1, into), Is.Empty, $"{xml} quality {quality}, far");
                Assert.That(BackgroundEffectKey.Shakes(parts, skip, at, Vector3.Zero, 1, into), Is.Empty, $"{xml} quality {quality}, a player at the map's origin");
            }
            tombs++;
        }
        Assert.That(tombs, Is.EqualTo(2), "the plain and the dark tomb");
    }
}
