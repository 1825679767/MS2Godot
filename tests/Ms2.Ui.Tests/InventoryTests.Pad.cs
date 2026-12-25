using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Pad;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The bag used with the pad alone.</summary>
public partial class InventoryTests
{
    static PadFocus PadOn(IPadWindow window)
    {
        var f = new PadFocus();
        f.Enter(window);
        PadWalk.Rest(f);
        return f;
    }

    [Test, GameData]
    public void EveryPadPlaceOfTheBagIsThePartTheMouseFindsThere()
    {
        Packs();
        var (n, _, _, _) = NativeDragBag(96, _ => Array.Empty<EquipItem>());
        var parts = new PadParts();
        ((IPadWindow)n).ListPlaces(parts);
        Assert.That(parts.Count, Is.GreaterThan(BagWindow.ShownSlots + 4));
        for (int i = 0; i < parts.Count; i++)
        {
            var hit = n.Window.HitTest(parts[i].MiddleX, parts[i].MiddleY);
            Assert.That((hit.Part, hit.Index), Is.EqualTo(((BagPart)parts[i].Kind, parts[i].Index)), parts[i].ToString());
        }
    }

    /// <summary>The focus shows the item's tooltip; without the pad's focus it is gone, and the resting mouse does not bring it back.</summary>
    [Test, GameData]
    public void TheFocusedItemHasItsTooltip()
    {
        Packs();
        var (n, _, _, o) = NativeDragBag(48, m => Named(m, 1) is { Length: > 0 } ids ? new[] { Bag(ids[0], 60, 0, 1) } : Array.Empty<EquipItem>());
        o.Clear();
        var f = PadOn(n);
        n.Player.Tick();
        Assert.That((n.Window.Hover.Part, n.Window.Hover.Index), Is.EqualTo((BagPart.Slot, 0)));
        Assert.That(o.Count(x => x == "createTooltip"), Is.EqualTo(1), string.Join(" ", o));
        f.Move(1, 0);
        n.Player.Tick();
        Assert.That(n.Window.Hover.Index, Is.EqualTo(1));
        f.Hide();
        Assert.That(n.Window.Hover.Part, Is.EqualTo(BagPart.None));
        Assert.That(n.Player.RT.Errors, Is.Empty);
    }

    /// <summary>What was worn comes into the slot of what is put on: the focus stands on it, with its tooltip.</summary>
    [Test, GameData]
    public void AnotherItemInTheFocusedSlotHasItsTooltip()
    {
        Packs();
        var book = new ItemBook();
        int[] ids = null;
        var (n, c, _, o) = NativeDragBag(48, m => (ids = Named(m, 2)) is { Length: > 1 } ? new[] { Bag(ids[0], 60, 0, 1), Bag(ids[1], 61, 1, 1) } : Array.Empty<EquipItem>(), book);
        void Run() { for (int i = 0; i < 5; i++) { n.Player.Tick(); c.Process(); n.Advance(0.033); } }
        PadOn(n);
        Run();
        o.Clear();
        book.Apply(new ItemMessage.Move(60, 1, 61, 0));
        Run();
        Assert.That(o.LastOrDefault(x => x.EndsWith("Tooltip")), Is.EqualTo("createTooltip"), string.Join(" ", o));
    }

    /// <summary>Another item comes into the focused slot in the moment of the press: the press was for the one before.</summary>
    [TestCase(PadAct.Confirm), TestCase(PadAct.Lift)]
    [GameData]
    public void APressIsNotForTheItemThatJustCame(PadAct act)
    {
        Packs();
        var book = new ItemBook();
        int[] ids = null;
        var (n, c, _, _) = NativeDragBag(48, m => (ids = Named(m, 2)) is { Length: > 1 } ? new[] { Bag(ids[0], 60, 0, 1), Bag(ids[1], 61, 1, 1) } : Array.Empty<EquipItem>(), book);
        var f = PadOn(n);
        book.Apply(new ItemMessage.Move(60, 1, 61, 0));
        c.Process();
        Assert.That((n.Window.ItemAt(0), f.Act(act), f.Lifted), Is.EqualTo((61L, false, (string)null)));
        PadWalk.Rest(f);
        Assert.That(f.Act(act), Is.True, "seen, it is taken");
    }

    [Test, GameData]
    public void ThePadCarriesAnItemToAnotherSlot()
    {
        Packs();
        var (n, c, _, _) = NativeDragBag(48, m => Named(m, 1) is { Length: > 0 } ids ? new[] { Bag(ids[0], 60, 0, 1) } : Array.Empty<EquipItem>());
        var stage = new UiStage();
        var sent = new List<string>();
        c.View.RequestMove = (uid, slot) => sent.Add($"{uid} to {slot}");
        stage.Add(c.Host, () => (0, 0), () => 0);
        n.Join(stage);
        var f = PadOn(n);
        Assert.That(f.Act(PadAct.Lift), Is.True);
        f.Move(1, 0); f.Move(0, 1);
        Assert.That(sent, Is.Empty);
        f.Act(PadAct.Confirm);
        Assert.That(sent, Is.EqualTo(new[] { $"60 to {BagWindow.Columns + 1}" }), "one move");
        f.Act(PadAct.Lift);
        Assert.That(sent, Has.Count.EqualTo(1), "nothing on the empty slot");
    }

    /// <summary>One cheap piece is sold by the original with the click alone: with the pad it is asked, once, and begins on no.</summary>
    [Test, GameData]
    public void ACheapSaleIsAskedAndAHeldConfirmSellsNothing()
    {
        Packs();
        var (_, shop) = ShopTests.Load(NewModel());
        var sent = new List<IOutPacket>();
        shop.Send = sent.Add;
        var book = new ItemBook();
        var (n, c, _, _) = NativeDragBag(48, m => Named(m, 1) is { Length: > 0 } ids ? new[] { Bag(ids[0], 60, 0, 1) } : Array.Empty<EquipItem>(), book);
        c.Shop = () => shop;
        c.DialogHead = () => ShopController.UiId;
        c.View.ServerTime = shop.ServerTime = () => 1_000;
        var item = c.FindItem(60);
        if (item == null) Assert.Ignore("no named item");
        item.Data.ShopSell = true; item.Data.SellPrices = new List<long> { 5 };
        var f = PadOn(n);
        Assert.That(((IPadWindow)n).WordFor(f.At), Is.EqualTo(c.MainOffer(item).Label));
        Assert.That(c.MainOffer(item).Act, Is.EqualTo(BagMain.Sell));
        f.Act(PadAct.Confirm);
        Assert.That((f.Menu.Open, f.Menu.At, sent.Count), Is.EqualTo((true, 0, 0)));
        f.Act(PadAct.Confirm);
        Assert.That((f.Menu.Open, sent.Count), Is.EqualTo((false, 0)), "no");
        f.Act(PadAct.Confirm); f.Move(0, 1); f.Act(PadAct.Confirm);
        Assert.That(sent, Is.EqualTo(new[] { new ShopSellRequest(60, 1) }));
    }

    [Test, GameData]
    public void ADropFromTheListIsAskedFirst()
    {
        Packs();
        var (n, c, _, _) = NativeDragBag(48, m => Named(m, 1) is { Length: > 0 } ids ? new[] { Bag(ids[0], 60, 0, 1) } : Array.Empty<EquipItem>());
        var sent = new List<string>();
        c.View.RequestDrop = (uid, count) => sent.Add($"{uid} x{count}");
        c.FloorBelow = () => true;
        if (c.FindItem(60) is not { } item) { Assert.Ignore("no named item"); return; }
        var f = PadOn(n);
        f.Act(PadAct.Menu);
        int drop = f.Menu.Lines.FindIndex(l => l.Label == "s_ms2godot_bag_drop");
        Assert.That(drop, Is.EqualTo(f.Menu.Lines.Count - 1), "the last line");
        f.Move(0, -1);
        f.Act(PadAct.Confirm);
        Assert.That(sent, Is.Empty);
        if (c.CanDragOut(item) != 1) return;    // this data's item cannot lie on the ground: its own box says so
        Assert.That((f.Menu.Open, f.Menu.At), Is.EqualTo((true, 0)));
        f.Move(0, 1);
        f.Act(PadAct.Confirm);
        Assert.That(sent, Has.Count.EqualTo(1));
    }

    [Test, GameData]
    public void AFrameWithTheFocusOnTheBagCostsNoMemory()
    {
        Packs();
        var (n, _, _, _) = NativeDragBag(96, _ => Array.Empty<EquipItem>());
        var f = PadOn(n);
        void Frames() { for (int i = 0; i < 200; i++) f.Tick(0, 0, 0, 0.016); }
        Frames();
        long before = GC.GetAllocatedBytesForCurrentThread();
        Frames();
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
    }
}
