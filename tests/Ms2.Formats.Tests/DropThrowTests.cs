using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Where a dropped item is thrown: CDropItem::SetState(1) (dropitem.cpp:425-640) with its rays FUN_14147a500 against a floor, a
/// wall, a ledge and no ground at all, and the sources that change the throw (interact object, money tree field, box npc).
/// </summary>
[DataFixture]
public class DropThrowTests
{
    /// <summary>A world of one floor at <paramref name="z"/>, or where <paramref name="solid"/> says there is one.</summary>
    internal static DropRay Floor(float z, System.Func<Vector3, bool> solid = null) => (from, dir, length) =>
    {
        if (dir.Z >= 0f || from.Z < z) return null;
        float t = (z - from.Z) / dir.Z;
        if (length > 0f && t > length) return null;
        var hit = from + dir * t;
        return solid == null || solid(hit) ? hit : null;
    };

    /// <summary>A wall all round the drop at <paramref name="radius"/> from (100, 200), over <paramref name="floor"/>.</summary>
    static DropRay Walled(float radius, DropRay floor) => (from, dir, length) =>
    {
        float planar = new Vector2(dir.X, dir.Y).Length();
        if (planar < 0.5f) return floor(from, dir, length);
        float t = radius / planar;
        return length > 0f && t > length ? null : from + dir * t;
    };

    static readonly Vector3 Packet = new(100, 200, 50);

    static DropConstants K() => new() { TargetZ = 100, MaxLength = 300, MoneyMaxLength = 400, PickUpVel = 400, PickUpGravity = -200, MoneyTreeHeight = 300f, MoneyTreeBase = 150f, MoneyTreeRandom = 200 };
    static DropStyle Style() => new ItemDropTable(XElement.Parse("<ms2><dropStyle><v typeID='1' bias='55.0' /></dropStyle></ms2>")).Style(1);

    static DropMotion Throw(DropRay ray, int id = 12345, DropLaunch? launch = null, bool meso = false)
    {
        var m = new DropMotion(K(), Style(), id, false);
        m.Launch(DropMotion.Created70(Packet), launch ?? DropLaunch.Default, false, meso, ray);
        return m;
    }

    static float Out(DropMotion m) => new Vector2(m.Target.X - Packet.X, m.Target.Y - Packet.Y).Length();

    [Test]
    public void AWallStopsTheThrow30BeforeIt()
    {
        for (int id = 1; id < 50; id++)
        {
            var open = Throw(Floor(50f), id);
            var walled = Throw(Walled(45f, Floor(50f)), id);
            Assert.That(Out(open), Is.InRange(49.9f, 150.1f), "base 50 + a random part below 100");
            Assert.That(Out(walled), Is.EqualTo(15f).Within(0.05f), $"drop {id}: the wall is at 45");
            Assert.That(walled.State, Is.EqualTo(DropMotion.FlyOut));
        }
    }

    [Test]
    public void AWallBehindTheTargetChangesNothing() =>
        Assert.That(Throw(Walled(400f, Floor(50f))).Target, Is.EqualTo(Throw(Floor(50f)).Target));

    [Test]
    public void AThrowOverALedgeFallsBackToTheGroundUnderTheDrop()
    {
        // ground only within 40 of the drop: every throw goes 50 or more
        bool Near(Vector3 p) => new Vector2(p.X - Packet.X, p.Y - Packet.Y).Length() < 40f;
        for (int id = 1; id < 50; id++)
        {
            var m = Throw(Floor(50f, Near), id);
            Assert.That(Out(m), Is.EqualTo(0f), $"drop {id} lands under itself, not beyond the ledge");
            Assert.That(m.Target.Z, Is.EqualTo(105f).Within(0.01f), "the hit + bias 55, without the 5 of the throw's own probe");
            Assert.That((m.Arc.Gravity, m.Arc.FlightScale), Is.EqualTo((-9.8f, 5f)));
        }
    }

    [Test]
    public void AGroundDeeperThanTheThrowsHeightIsALedge()
    {
        // the ray down starts 85 above the drop's place and is 185 long: 30 below the packet's z is the last ground it finds
        Assert.That(Out(Throw(Floor(21f))), Is.GreaterThan(49f));
        Assert.That(Out(Throw(Floor(19f))), Is.EqualTo(0f));
    }

    [Test]
    public void WithNothingBelowTheFourCornersAreTried()
    {
        float side = 75f / System.MathF.Sqrt(2f);
        // solid only on the third corner's side (-x, -y); the throw of this id does not reach it
        bool Corner(Vector3 p) => Vector2.Distance(new(p.X, p.Y), new(Packet.X - side, Packet.Y - side)) < 5f;
        var m = Throw(Floor(50f, Corner));
        Assert.That(m.State, Is.EqualTo(DropMotion.FlyOut));
        Assert.That(m.Target.X, Is.EqualTo(Packet.X - side).Within(0.01f));
        Assert.That(m.Target.Y, Is.EqualTo(Packet.Y - side).Within(0.01f));
    }

    [Test]
    public void TheRaysAreCastOnlyByTheThrow()
    {
        int rays = 0;
        DropRay Counted(DropRay r) => (from, dir, length) => { rays++; return r(from, dir, length); };
        var m = Throw(Counted(Floor(50f)));
        Assert.That(rays, Is.EqualTo(2), "one along the throw, one down");
        for (int i = 0; i < 900; i++) m.Advance(0.016f, null);
        Assert.That(m.State, Is.EqualTo(DropMotion.Rest));
        Assert.That(rays, Is.EqualTo(2), "none while it flies and rests");
        rays = 0;
        Throw(Counted((_, _, _) => null));
        Assert.That(rays, Is.EqualTo(7), "no ground anywhere");
    }

    [Test]
    public void AnInteractObjectsRowGivesHeightAndDistance()
    {
        var row = new InteractObjectRow { DropHeight = 150, DropDistance = 150 };
        var l = DropLaunch.Of(null, row);
        Assert.That((l.Height, l.DistanceBase, l.DistanceRandom, l.Speed), Is.EqualTo((150f, 150f, 100u, 100f)));
        l = DropLaunch.Of(null, new InteractObjectRow { DropHeight = 150 });
        Assert.That((l.Height, l.DistanceBase), Is.EqualTo((150f, 50f)), "a distance of 0 keeps the default");
        var npc = new NpcRow { DropHeight = 20f, FireVelocity = 80f };
        Assert.That(DropLaunch.Of(npc, row).Height, Is.EqualTo(20f), "an npc source comes first");
    }

    [Test]
    public void TheMoneyTreeFieldsThrowHighAndFar()
    {
        Assert.That(new[] { 80000003, 80000004, 80000005, 80000007, 2000062 }.Where(DropLaunch.IsMoneyTreeField), Is.EqualTo(new[] { 80000004, 80000007 }));
        var l = DropLaunch.Of(null, null, K());
        Assert.That((l.Height, l.DistanceBase, l.DistanceRandom), Is.EqualTo((300f, 150f, 200u)));
        for (int id = 1; id < 50; id++) Assert.That(Out(Throw(Floor(50f), id, l)), Is.InRange(149.9f, 350.1f));
    }

    [Test]
    public void ABoxNpcThrowsItsMesoTowardsItsOwner()
    {
        var l = DropLaunch.Default;
        l.BoxCentre = new Vector3(100, 200, 130); l.OwnerPosition = new Vector3(100, 900, 50);
        for (int id = 1; id < 50; id++)
        {
            var m = Throw(Floor(50f), id, l);
            Assert.That(m.Arc.Origin, Is.EqualTo(l.BoxCentre.Value), "from the middle of the npc's box");
            Assert.That(m.Target.X, Is.EqualTo(100f).Within(0.05f));
            Assert.That(m.Target.Y, Is.InRange(249.9f, 350.1f), "towards the owner");
        }
        // the owner straight above or below: the client takes y
        l.OwnerPosition = new Vector3(100, 200, 500);
        Assert.That(Throw(Floor(50f), 7, l).Target.Y, Is.GreaterThan(249f));
    }

    [Test, GameData]
    public void TheDataHasTheDropFieldsOfInteractObjectsAndTheMoneyTree()
    {
        using var packs = new PackSet(DataSets.Dir());
        var rows = InteractObjectTable.Shared(packs).Rows.ToList();
        var seen = new Dictionary<(int, int), int>();
        foreach (var r in rows) seen[(r.DropHeight, r.DropDistance)] = seen.GetValueOrDefault((r.DropHeight, r.DropDistance)) + 1;
        TestContext.Out.WriteLine($"{DataSets.Name}: " + string.Join(", ", seen.OrderByDescending(p => p.Value).Select(p => $"{p.Key.Item1}/{p.Key.Item2} x{p.Value}")));
        Assert.That(seen.GetValueOrDefault((150, 0)), Is.GreaterThan(1000));
        Assert.That(seen.Keys.Count(k => k.Item2 != 0), Is.GreaterThan(5));
        var c = DropConstants.From(new ClientConstants(packs, r => r.Elements("v")));
        Assert.That((c.MoneyTreeHeight, c.MoneyTreeBase, c.MoneyTreeRandom), Is.EqualTo((300f, 150f, 200u)));
    }
}
