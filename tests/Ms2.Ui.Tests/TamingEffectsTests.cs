using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// CPet::UpdateTamingEffects (@0x140b10510, unit_140b0f4c0_petactor.cpp:479) as <see cref="TamingBarController.UpdateTamingEffects"/>
/// runs it after a SyncPetTamingPoint: the grade's trap area effect on a wild pet the local player tames, the other-user
/// effect for anyone else's, none on an owned pet or a pet with no tamer, and the max point effect for the local tamer.
/// </summary>
public class TamingEffectsTests
{
    const int Self = 3, Other = 9;

    sealed class Rig
    {
        public readonly TamingBarController C;
        public readonly List<(int Id, string Name)> Spawned = new();
        public readonly List<int> Stopped = new();
        int next = 100;

        public Rig(string otherUser = "")
        {
            C = new TamingBarController
            {
                SelfObjectId = () => Self, MaxPoint = 10000,
                TrapAreaEffectEasy = "easy.xml", TrapAreaEffectNormal = "normal.xml", TrapAreaEffectHard = "hard.xml",
                TrapAreaEffectOtherUser = otherUser, MaxPointEffect = "max.xml",
            };
            C.SpawnEffect = (_, name) => { Spawned.Add((++next, name)); return next; };
            C.StopEffect = id => Stopped.Add(id);
        }

        public void Sync(TamingBarController.Actor a, int kind, long point)
        {
            C.SetKind(a, kind);
            C.SetTamingPoint(a, point);
            C.UpdateTamingEffects(a);
        }
    }

    static TamingBarController.Actor Wild(int rank = 80) =>
        new() { ObjectId = 600, GradeFx = TamingBarController.CalcTamingPetRank(rank) };

    [Test]
    public void WildPet_HasNoEffectBeforeAnyoneTamesIt()
    {
        var g = new Rig();
        g.C.UpdateTamingEffects(Wild());
        Assert.That(g.Spawned, Is.Empty);
    }

    [TestCase(10, "easy.xml")]
    [TestCase(80, "normal.xml")]
    [TestCase(95, "hard.xml")]
    public void WildPet_TheLocalPlayerTames_GetsItsGradesTrapAreaEffectOnce(int rank, string effect)
    {
        var g = new Rig();
        var a = Wild(rank);
        g.Sync(a, Self, 500);
        g.Sync(a, Self, 1500);
        Assert.That(g.Spawned, Is.EqualTo(new[] { (101, effect) }));
        Assert.That(a.FxOther, Is.EqualTo(101));
        Assert.That(g.Stopped, Is.Empty);
    }

    [Test]
    public void WildPet_AnotherPlayerTames_GetsTheOtherUserEffect_EmptyMeansNone()
    {
        var none = new Rig();
        var a = Wild();
        none.Sync(a, Other, 500);
        Assert.That(none.Spawned, Is.Empty);
        Assert.That(a.FxOther, Is.Zero);

        var named = new Rig("other.xml");
        var b = Wild();
        named.Sync(b, Other, 500);
        Assert.That(named.Spawned, Is.EqualTo(new[] { (101, "other.xml") }));
    }

    [Test]
    public void OwnedPet_GetsNoTrapAreaEffect()
    {
        var g = new Rig();
        var a = Wild();
        a.OwnerId = 77;
        g.Sync(a, Self, 500);
        Assert.That(g.Spawned, Is.Empty);
    }

    [Test]
    public void TrapAreaEffect_StopsWhenTheTamerGoes()
    {
        var g = new Rig();
        var a = Wild();
        g.Sync(a, Self, 500);
        g.Sync(a, 0, 0);
        Assert.That(g.Stopped, Is.EqualTo(new[] { 101 }));
        Assert.That(a.FxOther, Is.Zero);
    }

    [Test]
    public void MaxPointEffect_ForTheLocalTamerOnly_StopsBelowTheMaximum()
    {
        var g = new Rig();
        var a = Wild();
        g.Sync(a, Self, 10000);
        Assert.That(g.Spawned, Is.EqualTo(new[] { (101, "max.xml"), (102, "normal.xml") }));
        Assert.That(a.FxMax, Is.EqualTo(101));
        g.Sync(a, Self, 9000);
        Assert.That(g.Stopped, Is.EqualTo(new[] { 101 }));
        Assert.That(a.FxMax, Is.Zero);

        var other = new Rig();
        var b = Wild();
        other.Sync(b, Other, 10000);
        Assert.That(other.Spawned, Is.Empty);
    }

    [Test]
    public void Teardown_StopsBothEffects()
    {
        var g = new Rig();
        var a = Wild();
        g.Sync(a, Self, 10000);
        g.C.StopTamingEffects(a);
        Assert.That(g.Stopped, Is.EquivalentTo(new[] { 101, 102 }));
        Assert.That((a.FxOther, a.FxMax), Is.EqualTo((0, 0)));
    }

    [TestCase(0, "")]
    [TestCase(1, "easy.xml")]
    [TestCase(2, "normal.xml")]
    [TestCase(3, "hard.xml")]
    [TestCase(4, "")]
    public void TrapAreaEffect_IsTheGradesEffect(int grade, string effect) =>
        Assert.That(new Rig().C.TrapAreaEffect(grade), Is.EqualTo(effect));
}
