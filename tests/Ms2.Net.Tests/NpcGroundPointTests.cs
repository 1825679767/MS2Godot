using System.Numerics;
using Ms2.Net.Replay;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// NpcGroundPoint: an npc's ground point (PCBase::vfunc_93's downward ray, pcbase.cpp:2458-2476) is the first ground straight
/// under its position however far down, zero over no ground; a cube-path magic aims at it (magicdata.cpp:1468-1480).
/// </summary>
public class NpcGroundPointTests
{
    /// <summary>One floor at <see cref="Top"/> under x in [0, 1000); none elsewhere.</summary>
    sealed class Floor : INpcGroundProbe
    {
        public float Top = 150f;
        public int Calls;
        public bool Down(float x, float y, float top, float bottom, out float z)
        {
            Calls++;
            z = Top;
            return x >= 0f && x < 1000f && Top <= top && Top >= bottom;
        }
    }

    [Test]
    public void AnNpcsGroundPointIsTheGroundStraightUnderItAndZeroOverNone()
    {
        var floor = new Floor();
        var g = new NpcGroundPoint();
        Assert.That(g.Under(new Vector3(100, 20, 153), floor), Is.EqualTo(new Vector3(100, 20, 150)),
            "an npc standing on the floor has its ground point under its feet");
        Assert.That(g.Under(new Vector3(200, 20, 3150), floor), Is.EqualTo(new Vector3(200, 20, 150)),
            "a flying npc far over the floor still has the floor under it (the client's ray has no end)");
        Assert.That(g.Under(new Vector3(2000, 20, 153), floor), Is.EqualTo(Vector3.Zero), "no ground under the npc: zero");
        Assert.That(g.Under(new Vector3(100, 20, 153), null), Is.EqualTo(Vector3.Zero), "no field ground yet: zero");
    }

    [Test]
    public void AnNpcThatHasNotMovedKeepsItsPointWithoutANewRay()
    {
        var floor = new Floor();
        var g = new NpcGroundPoint();
        var p = new Vector3(100, 20, 153);
        g.Under(p, floor);
        int calls = floor.Calls;
        Assert.That(g.Under(p, floor), Is.EqualTo(new Vector3(100, 20, 150)));
        Assert.That(floor.Calls, Is.EqualTo(calls), "the same position reads no new ray");
        floor.Top = 120f;
        Assert.That(g.Under(p + new Vector3(1, 0, 0), floor), Is.EqualTo(new Vector3(101, 20, 120)), "a moved npc reads again");
        var miss = new Vector3(5000, 0, 10);
        g.Under(miss, floor); calls = floor.Calls;
        g.Under(miss, floor);
        Assert.That(floor.Calls, Is.EqualTo(calls + 1), "a miss is not kept: the field's ground may come later");
    }
}
