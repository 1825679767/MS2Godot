using System.Numerics;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The loot pop's shape per source npc: CDropItem::SetState(1) (dropitem.cpp:431-451) takes the height, base distance, random range
/// and fire velocity of the owner npc's &lt;dropiteminfo&gt; (CNpcData::m_drop, npcdata.cpp:1694-1705) when InitDrop found the owner
/// npc (dropitem.cpp:244-246), else the defaults (height 0, base 50, range 100, speed 100).
/// </summary>
[DataFixture]
public class NpcDropLaunchTests
{
    static NpcRow Row(string block) =>
        NpcTable.ParseRow(XElement.Parse($"<npc id='1'><environment>{block}</environment></npc>"), System.Array.Empty<EffectDummy>());

    static DropStyle Style() => new ItemDropTable(XElement.Parse("<ms2><dropStyle><v typeID='1' bias='55.0' /></dropStyle></ms2>")).Style(1);

    static DropConstants K() => new() { TargetZ = 100, MaxLength = 300, MoneyMaxLength = 400, PickUpVel = 400, PickUpGravity = -200, RotateTime = 0.3f, RotateVel = 1, FailTime = 0.5f, FailHeight = 40 };

    /// <summary>The highest z the thrown drop reaches, and the arc it was solved to.</summary>
    static (float Peak, DropArc Arc) Throw(in DropLaunch launch)
    {
        var m = new DropMotion(K(), Style(), 12345, false);
        m.Launch(DropMotion.Created70(new Vector3(100, 200, 50)), launch, false, false, DropThrowTests.Floor(50f));
        float peak = m.Position.Z;
        for (int i = 0; i < 600 && m.State == DropMotion.FlyOut; i++) { m.Advance(0.016f, null); peak = System.Math.Max(peak, m.Position.Z); }
        return (peak, m.Arc);
    }

    [Test]
    public void ARowWithAHeightOf150ThrowsHigherThanTheDefault()
    {
        var row = Row("<dropiteminfo dropHeight='150' dropDistanceBase='100' dropDistanceRandom='50' />");
        Assert.That(row.DropHeight, Is.EqualTo(150f));
        var low = Throw(DropLaunch.Default);
        var high = Throw(DropLaunch.Of(row));
        Assert.That(high.Peak, Is.GreaterThan(low.Peak + 100f), $"150 above the default's {low.Peak}");
    }

    [Test]
    public void ARowsFireVelocityIsTheSpeedOfTheFlight()
    {
        var row = Row("<dropiteminfo dropHeight='50' dropDistanceBase='100' dropDistanceRandom='50' fireVelocity='150' />");
        Assert.That(Throw(DropLaunch.Of(row)).Arc.Speed, Is.EqualTo(150f));
        Assert.That(Throw(DropLaunch.Default).Arc.Speed, Is.EqualTo(100f));
    }

    [Test]
    public void ABaseOrRangeOfZeroKeepsTheDefaultAndAHeightOrSpeedOfZeroIsTaken()
    {
        var l = DropLaunch.Of(Row("<dropiteminfo dropHeight='0' dropDistanceBase='0' dropDistanceRandom='0' fireVelocity='0' />"));
        Assert.That((l.Height, l.DistanceBase, l.DistanceRandom, l.Speed), Is.EqualTo((0f, 50f, 100u, 0f)));
    }

    [Test]
    public void ARowWithNoBlockAndAnUnknownOwnerUseTheDefault()
    {
        var def = DropLaunch.Default;
        foreach (var l in new[] { DropLaunch.Of(Row("")), DropLaunch.Of(null) })
            Assert.That((l.Height, l.DistanceBase, l.DistanceRandom, l.Speed), Is.EqualTo((def.Height, def.DistanceBase, def.DistanceRandom, def.Speed)));
        var r = Row("<dropiteminfo dropHeight='300' />");
        Assert.That((r.DropDistanceBase, r.DropDistanceRandom, r.FireVelocity), Is.EqualTo((50f, 100, 100f)), "an absent attribute keeps the loader's default");
    }

    // the row's block as the data holds it (KMS rows carry the values on the first environment, GMS2 rows write every attribute)
    [Test]
    [GameData]
    public void TheDataRowsReadTheirDropBlock()
    {
        using var packs = new PackSet(DataSets.Dir());
        var t = new NpcTable(packs);
        int high = 0, fast = 0, far = 0, bad = 0;
        foreach (var r in t.Rows)
        {
            var l = DropLaunch.Of(r);
            if (r.DropHeight >= 150f) high++;
            if (r.FireVelocity != 100f) fast++;
            if (r.DropDistanceBase >= 140f) far++;
            if (l.Height != r.DropHeight || l.Speed != r.FireVelocity || l.DistanceBase <= 0f || l.DistanceRandom == 0) bad++;
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {t.Rows.Count()} rows, height >= 150: {high}, fireVelocity != 100: {fast}, base >= 140: {far}, inconsistent: {bad}");
        Assert.That(bad, Is.EqualTo(0));
        Assert.That(high, Is.GreaterThan(500), "the rows that pop at 150 or more (KMS2_DEV 1,790 at 150)");
    }
}
