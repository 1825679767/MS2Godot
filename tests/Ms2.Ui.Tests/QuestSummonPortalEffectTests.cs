using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>CQuestManager::OnQuest mode 0x12 (questmanager_2.cpp:1125-1141): the portal effect's key and transform.</summary>
[DataFixture]
public class QuestSummonPortalEffectTests
{
    [Test]
    public void TheEffectSitsOneAboveThePortalWithItsRotation()
    {
        var xf = QuestSummonPortalEffect.Placement(new Vec3(100, 200, 300), new Vec3(0, 0, 90));
        Assert.That((xf.T.X, xf.T.Y, xf.T.Z), Is.EqualTo((100.0, 200.0, 301.0)));
        Assert.That(xf.S, Is.EqualTo(1f));
        var want = DummyWorld.EulerXyz(0, 0, 90);
        for (int i = 0; i < 9; i++) Assert.That(xf.R[i], Is.EqualTo(want[i]).Within(1e-9), $"R[{i}]");
        // a quarter turn about z: x maps to y (Gamebryo's transposed rotation: row 0 = (cos, sin, 0))
        Assert.That(xf.R[0], Is.EqualTo(0).Within(1e-6));
        Assert.That(xf.R[1], Is.EqualTo(1).Within(1e-6));
    }

    [Test]
    public void NoRotationIsTheIdentity()
    {
        var xf = QuestSummonPortalEffect.Placement(default, default);
        Assert.That(xf.T.Z, Is.EqualTo(1.0));
        for (int i = 0; i < 9; i++) Assert.That(xf.R[i], Is.EqualTo(i % 4 == 0 ? 1.0 : 0.0).Within(1e-9));
    }

    [Test, GameData]
    public void TheCommonResourceKeyNamesAnEffectFile()
    {
        using var packs = new PackSet(DataSets.Dir());
        string name = GameTables.Shared(packs, "en").CommonResource(QuestSummonPortalEffect.CommonKey);
        Assert.That(name, Is.Not.Empty, "CommonResource EFFECT_SUMMON_PORTAL");
        Assert.That(new EffectTable(packs).Get(name).Count, Is.GreaterThan(0), $"effect file {name}");
    }
}
