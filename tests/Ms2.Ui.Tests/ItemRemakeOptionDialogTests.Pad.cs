using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Pad;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Changing attributes with the pad alone, over the window's real controller.</summary>
public partial class ItemRemakeOptionDialogTests
{
    static void PadOn(PadFocus f, RemakePart part, int index = 0)
    {
        f.Tick(0, 0, 0, 0.016);
        Assert.That(f.StandOn((int)part, index), Is.True, $"{part} {index} is a place");
        PadWalk.Rest(f);
        f.Act(PadAct.Confirm);
    }

    [GameData]
    [Test]
    public void ThePadReachesEveryPlaceOfTheAttributeWindow([Values] bool gms2)
    {
        var r = new Rig(gms2, native: true);
        for (int i = 0; i < 40; i++) r.AddGood(41 + i);
        r.Open();
        var f = PadWalk.On(r.N);
        Assert.That(((RemakePart)f.At.Kind, f.At.Index), Is.EqualTo((RemakePart.Item, 0)));
        long uid = EnchantWindowState.UidOf(r.N.Window.Items[0]);
        void Check()
        {
            PadWalk.Rest(f);
            foreach (var p in PadWalk.Places(r.N)) Assert.That(r.N.Window.HitTest(p.MiddleX, p.MiddleY), Is.EqualTo(new RemakeHit((RemakePart)p.Kind, p.Index)));
            PadWalk.ReachesAll(f);
            PadWalk.CostsNothing(f);
        }
        Check();
        r.C.OnCallback("onSelectItem", new object[] { uid.ToString() });
        if (!gms2) r.Accept(uid);
        r.Run(60);
        Assert.That(r.N.Window.Phase, Is.EqualTo(RemakePhase.Chosen));
        Assert.That(((IPadWindow)r.N).FirstPlace, Is.EqualTo(((int)RemakePart.Chosen, 0)), "with an item chosen in the bag it begins on that one");
        Check();
        r.C.OnCallback("onClickRemake", new object[] { uid.ToString(), -1.0 });
        r.Rolled(uid);
        r.Run(130);
        if (r.N.Window.Phase == RemakePhase.Choice) Check();
    }

    /// <summary>The change is asked and sent once; then one of the two sets is marked, and keeping it is asked with its name.</summary>
    [GameData]
    [Test]
    public void ThePadChangesOnceAndKeepsTheSetItNames([Values] bool changed)
    {
        var r = new Rig(native: true);
        r.AddGood(41);
        r.Open();
        var f = PadWalk.On(r.N);
        PadOn(f, RemakePart.Item);
        f.Act(PadAct.Confirm);
        Assert.That(r.Sent, Has.Count.EqualTo(1));
        r.Accept(41);
        r.Run(60);
        PadOn(f, RemakePart.Change);
        Assert.That((f.Menu.Open, f.Menu.At, r.Sent.Count), Is.EqualTo((true, 0, 0)));
        f.Act(PadAct.Confirm);
        Assert.That((f.Menu.Open, r.Sent.Count), Is.EqualTo((false, 0)), "it begins on no");
        PadOn(f, RemakePart.Change);
        f.Move(0, 1);
        for (int i = 0; i < 5; i++) { f.Act(PadAct.Confirm); f.Tick(0, 0, 0, 0.016); }
        Assert.That((r.Sent.Count, r.Boxes.Count), Is.EqualTo((1, 0)), "one change for one yes");
        r.Rolled(41);
        r.Run(130);
        Assert.That(r.N.Window.Phase, Is.EqualTo(RemakePhase.Choice));
        f.Act(PadAct.Confirm);
        Assert.That((f.Menu.Open, r.Sent.Count), Is.EqualTo((false, 1)), "the button has become another one in this moment");
        if (changed) PadOn(f, RemakePart.Set, 1);
        PadOn(f, RemakePart.Change);
        Assert.That((f.Menu.Open, f.Menu.Title, r.Sent.Count), Is.EqualTo((true, r.N.Window.SetName(changed ? 1 : 0), 1)));
        Assert.That(r.N.Window.SetName(0), Is.Not.EqualTo(r.N.Window.SetName(1)).And.Not.Empty);
        f.Move(0, 1);
        for (int i = 0; i < 5; i++) { f.Act(PadAct.Confirm); f.Tick(0, 0, 0, 0.016); }
        Assert.That(r.Sent, Has.Count.LessThanOrEqualTo(2));
        if (changed) Assert.That(Hex(r.Sent[1]), Is.EqualTo(Hex(ChangeAttributesRequest.Apply(41))));
    }

    /// <summary>The bag's button brings another item while the question for the first is open.</summary>
    [GameData]
    [Test]
    public void AYesIsNotForAnotherItem()
    {
        var r = new Rig(native: true);
        r.AddGood(41); r.AddGood(42);
        r.Open();
        r.Pick(0);
        r.Accept(41);
        r.Run(60);
        var f = PadWalk.On(r.N);
        PadOn(f, RemakePart.Change);
        Assert.That(f.Menu.Open, Is.True);
        f.Move(0, 1);
        r.Pick(1);
        r.Accept(42);
        r.Run(2);
        f.Act(PadAct.Confirm);
        Assert.That(r.Sent, Is.Empty);
        f.Tick(0, 0, 0, 0.016);
        f.Act(PadAct.Confirm);
        Assert.That((f.Menu.Open, r.Sent.Count), Is.EqualTo((false, 0)));
    }
}
