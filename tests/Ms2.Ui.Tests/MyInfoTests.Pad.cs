using Ms2.Ui.Hud;
using Ms2.Ui.Pad;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The character window used with the pad alone.</summary>
public partial class MyInfoTests
{
    [Test, GameData]
    public void EveryPadPlaceOfTheCharacterWindowIsThePartTheMouseFindsThere()
    {
        Packs();
        var (n, _, _, _) = LoadNative();
        LongLists(n);
        var parts = new PadParts();
        IPadWindow pad = n;
        for (int list = 0; list < 2; list++)
        {
            pad.ListPlaces(parts);
            Assert.That(parts.Count, Is.GreaterThan(4));
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                var hit = n.Window.HitTest(p.MiddleX, p.MiddleY);
                // a point that cannot be given is no button for the mouse; its line keeps the stat's tooltip
                if ((CharacterSpot)p.Kind == CharacterSpot.StatPlus) continue;
                Assert.That((hit.Part, hit.Index), Is.EqualTo(((CharacterSpot)p.Kind, p.Index)), p.ToString());
            }
            parts.Clear();
            if (list == 0) pad.Confirm(Place(pad, CharacterSpot.Title), new PadMenu());
        }
        Assert.That(n.Window.TitlesOpen, Is.True);
        Assert.That(pad.Cancel(), Is.True, "cancel closes the list first");
        Assert.That((n.Window.TitlesOpen, pad.Cancel()), Is.EqualTo((false, false)));
    }

    static PadPart Place(IPadWindow w, CharacterSpot spot, int index = 0)
    {
        var parts = new PadParts();
        w.ListPlaces(parts);
        return parts[parts.Find((int)spot, index)];
    }

    [Test, GameData]
    public void ConfirmTakesAWornItemOff()
    {
        Packs();
        var (n, _, c, _) = LoadNative();
        var taken = new List<string>();
        var report = n.Window.Report;
        n.Window.Report = (name, args) => { taken.Add(name + " " + string.Join(",", args)); };
        int worn = Enumerable.Range(0, n.Window.SlotCount).First(i => !n.Window.LookOf(i).Item.Empty);
        int free = Enumerable.Range(0, n.Window.SlotCount).First(i => n.Window.LookOf(i).Item.Empty);
        IPadWindow pad = n;
        var f = new PadFocus();
        f.Enter(n);
        PadWalk.Rest(f);
        Assert.That(f.StandOn((int)CharacterSpot.Slot, free), Is.True);
        Assert.That((pad.WordFor(f.At), f.Act(PadAct.Confirm), taken.Count), Is.EqualTo(((string)null, false, 0)));
        f.StandOn((int)CharacterSpot.Slot, worn);
        Assert.That(pad.WordFor(f.At), Is.Not.Empty);
        f.Act(PadAct.Confirm);
        Assert.That(taken, Has.Count.EqualTo(1));
        Assert.That(taken[0], Does.Contain(n.Window.Binding(worn)));
    }

    /// <summary>Which item the slot holds is asked every frame.</summary>
    [Test, GameData]
    public void AFrameWithTheFocusOnASlotCostsNoMemory()
    {
        Packs();
        var (n, _, _, _) = LoadNative();
        var f = PadWalk.On(n);
        for (int i = 0; i < n.Window.SlotCount; i++)
            if (f.StandOn((int)CharacterSpot.Slot, i)) PadWalk.CostsNothing(f);
    }

    [Test, GameData]
    public void AnotherPlayersThingsStayOn()
    {
        Packs();
        var (n, _, _, _) = LoadNative(other: true);
        int worn = Enumerable.Range(0, n.Window.SlotCount).First(i => !n.Window.LookOf(i).Item.Empty);
        IPadWindow pad = n;
        var place = Place(pad, CharacterSpot.Slot, worn);
        Assert.That((pad.WordFor(place), pad.ItemSlot(place)), Is.EqualTo(((string)null, (string)null)));
    }
}
