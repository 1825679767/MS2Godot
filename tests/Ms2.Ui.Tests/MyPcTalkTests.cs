using System.Numerics;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public class MyPcTalkTests
{
    [Test]
    public void ATalkTurnsThePlayerToTheNpcAndEntersStateTalk()
    {
        var looks = new List<Vector3>(); var states = new List<int>();
        bool found = MyPcTalk.Start(true, false, new Vector3(10, 20, 30), looks.Add, s => { states.Add(s); return true; });
        Assert.That(found);
        Assert.That(looks, Is.EqualTo(new[] { new Vector3(10, 20, 30) }));
        Assert.That(states, Is.EqualTo(new[] { 0x16 }));
    }

    [Test]
    public void ADummyNpcIsNotLookedAtButTheStateIsStillEntered()
    {
        var looks = new List<Vector3>(); var states = new List<int>();
        Assert.That(MyPcTalk.Start(true, true, new Vector3(1, 2, 3), looks.Add, s => { states.Add(s); return true; }));
        Assert.That(looks, Is.Empty);
        Assert.That(states, Is.EqualTo(new[] { 0x16 }));
    }

    [Test]
    public void AnObjectNotOnTheFieldDoesNothing()
    {
        var looks = new List<Vector3>(); var states = new List<int>();
        Assert.That(MyPcTalk.Start(false, false, default, looks.Add, s => { states.Add(s); return true; }), Is.False);
        Assert.That(looks, Is.Empty);
        Assert.That(states, Is.Empty);
    }

    [TestCase(0x16, true)]
    [TestCase(0, false)]
    [TestCase(1, false)]
    [TestCase(0x28, false)]
    public void ResetTalkLeavesOnlyStateTalk(int state, bool leaves)
    {
        int left = 0;
        Assert.That(MyPcTalk.Reset(state, () => left++), Is.EqualTo(leaves));
        Assert.That(left, Is.EqualTo(leaves ? 1 : 0));
    }
}
