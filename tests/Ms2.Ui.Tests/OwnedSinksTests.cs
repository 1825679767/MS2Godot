using System;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public class OwnedSinksTests
{
    class Session { public Action<int> Sink; }

    [Test]
    public void AReleasedSceneClearsItsCallbackAndNeverANewerScenes()
    {
        var s = new Session();
        var first = new OwnedSinks();
        Action<int> a = _ => { };
        first.Own(v => s.Sink = v, () => s.Sink, a);
        Assert.That(s.Sink, Is.SameAs(a));
        first.ReleaseAll();
        Assert.That(s.Sink, Is.Null, "the freed scene's callback is gone");

        // the next scene is built before the old one leaves the tree
        var old = new OwnedSinks();
        old.Own(v => s.Sink = v, () => s.Sink, a);
        var next = new OwnedSinks();
        Action<int> b = _ => { };
        next.Own(v => s.Sink = v, () => s.Sink, b);
        old.ReleaseAll();
        Assert.That(s.Sink, Is.SameAs(b), "the old scene's exit keeps the new scene's callback");
        next.ReleaseAll();
        Assert.That(s.Sink, Is.Null);
    }

    [Test]
    public void ReleaseAllClearsEverySinkOfTheScene()
    {
        var s = new Session();
        Func<bool> run = () => true;
        Func<bool> state = null;
        Action<int> a = _ => { };
        var owner = new OwnedSinks();
        owner.Own(v => s.Sink = v, () => s.Sink, a);
        owner.Own(v => state = v, () => state, run);
        owner.ReleaseAll();
        Assert.That(s.Sink, Is.Null);
        Assert.That(state, Is.Null, "a Func sink is released the same way");
    }

    [Test]
    public void ACallbackThatIsAlwaysCalledGetsItsDefaultBack()
    {
        Func<int, bool> sink = _ => false, none = _ => false, mine = _ => true, newer = _ => true;
        var old = new OwnedSinks();
        old.Own(v => sink = v, () => sink, mine, none);
        Assert.That(sink, Is.SameAs(mine));
        old.ReleaseAll();
        Assert.That(sink, Is.SameAs(none), "never null: its reader calls it without a test");

        old.Own(v => sink = v, () => sink, mine, none);
        var next = new OwnedSinks();
        next.Own(v => sink = v, () => sink, newer, none);
        old.ReleaseAll();
        Assert.That(sink, Is.SameAs(newer), "the default never replaces a newer scene's callback");
    }

    [Test]
    public void ReleasingTwiceKeepsALaterOwnersCallback()
    {
        var s = new Session();
        Action<int> a = _ => { }, b = _ => { };
        var old = new OwnedSinks();
        old.Own(v => s.Sink = v, () => s.Sink, a);
        old.ReleaseAll();
        var next = new OwnedSinks();
        next.Own(v => s.Sink = v, () => s.Sink, b);
        old.ReleaseAll();
        Assert.That(s.Sink, Is.SameAs(b), "the second release of the old scene is a no-op");
        Assert.That(old.Count, Is.Zero);
    }
}
