using Ms2.Ui.Hud;
using Ms2.Ui.Pad;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The guild's house chosen with the pad alone.</summary>
public partial class GuildHouseWindowTests
{
    [Test, GameData]
    public void ThePadChoosesAndBuysAHouseOnce()
    {
        var b = new Bench(false);
        var f = PadWalk.On(b.Host);
        Assert.That((GuildHousePart)f.At.Kind, Is.EqualTo(GuildHousePart.Theme));
        f.Act(PadAct.TabAfter);
        Assert.That(b.C.Level, Is.EqualTo(3), "the shoulders go through the levels");
        PadWalk.Rest(f);
        foreach (var p in PadWalk.Places(b.Host))
        {
            var hit = b.Pc.HitTest(p.MiddleX, p.MiddleY);
            Assert.That((hit.Part, hit.Index), Is.EqualTo(((GuildHousePart)p.Kind, p.Index)), p.ToString());
        }
        PadWalk.ReachesAll(f);
        PadWalk.CostsNothing(f);
        Assert.That(b.Sent, Is.Empty);
        // the house changed under the button: the press was for the other one
        Assert.That(f.StandOn((int)GuildHousePart.Buy, 0), Is.True);
        PadWalk.Rest(f);
        b.Model.PickLevel(3);
        f.Act(PadAct.Confirm);
        Assert.That(b.Boxes, Is.Empty);
        PadWalk.Rest(f);
        b.Model.PickLevel(2);
        PadWalk.Rest(f);
        f.Act(PadAct.Confirm);
        Assert.That((b.Boxes.Count, b.Sent.Count), Is.EqualTo((1, 0)), "the original's question");
        b.Say(0);
        Assert.That(b.Sent, Has.Count.EqualTo(1));
        PadWalk.Rest(f);
        f.Act(PadAct.Confirm);
        Assert.That((b.Boxes.Count, b.Sent.Count), Is.EqualTo((0, 1)), "until the answer");
    }

    [Test, GameData]
    public void AMemberOnlyLooksAtTheHouses()
    {
        var b = new Bench(false, master: false);
        var f = PadWalk.On(b.Host);
        f.Act(PadAct.TabAfter);
        if (f.StandOn((int)GuildHousePart.Buy, 0)) { PadWalk.Rest(f); f.Act(PadAct.Confirm); }
        Assert.That((b.Boxes.Count, b.Sent.Count), Is.EqualTo((0, 0)));
    }
}
