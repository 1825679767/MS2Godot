using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public class PadRadialTests
{
    static PadRadialEntry Slot(int i) => new(PadRadialKind.QuickSlot, i, "slot " + i, "");
    static PadRadialEntry Emote(int id) => new(PadRadialKind.Emote, id, "emote " + id, "");

    [TestCase(0f, 1f, 8, 0)]
    [TestCase(1f, 1f, 8, 1)]
    [TestCase(1f, 0f, 8, 2)]
    [TestCase(1f, -1f, 8, 3)]
    [TestCase(0f, -1f, 8, 4)]
    [TestCase(-1f, -1f, 8, 5)]
    [TestCase(-1f, 0f, 8, 6)]
    [TestCase(-1f, 1f, 8, 7)]
    [TestCase(-0.2f, 1f, 8, 0)]        // just left of up is still the top sector
    [TestCase(1f, 0f, 4, 1)]
    [TestCase(0f, -1f, 3, 2)]          // 3 sectors: up, lower right, lower left; straight down sits on the edge, clockwise
    [TestCase(-1f, 0f, 1, 0)]
    public void TheStickPicksTheSectorItLeansInto(float x, float y, int count, int want) =>
        Assert.That(PadRadial.SectorOf(x, y, count, PadRadial.PickRadius), Is.EqualTo(want));

    [Test]
    public void AStickNearTheCentrePicksNothing()
    {
        Assert.That(PadRadial.SectorOf(0.3f, 0.3f, 8, PadRadial.PickRadius), Is.EqualTo(-1));
        Assert.That(PadRadial.SectorOf(1f, 0f, 0, PadRadial.PickRadius), Is.EqualTo(-1));
    }

    [Test]
    public void TheSectorDirectionsGoClockwiseFromUp()
    {
        var (x0, y0) = PadRadial.DirectionOf(0, 8);
        var (x2, y2) = PadRadial.DirectionOf(2, 8);
        Assert.That(x0, Is.EqualTo(0f).Within(1e-5f));
        Assert.That(y0, Is.EqualTo(-1f).Within(1e-5f));         // screen y down: up is -1
        Assert.That(x2, Is.EqualTo(1f).Within(1e-5f));
        Assert.That(y2, Is.EqualTo(0f).Within(1e-5f));
        for (int i = 0; i < 8; i++)
            Assert.That(PadRadial.SectorOf(PadRadial.DirectionOf(i, 8).X, -PadRadial.DirectionOf(i, 8).Y, 8, 0.5f), Is.EqualTo(i));
    }

    [Test]
    public void GroupsSpreadOverPagesOfEight()
    {
        var r = new PadRadial();
        r.BeginFill();
        for (int i = 0; i < 11; i++) r.Add(PadRadial.GroupQuickSlots, Slot(i));
        for (int i = 0; i < 3; i++) r.Add(PadRadial.GroupEmotes, Emote(90200001 + i));
        r.Add(PadRadial.GroupQuickSlots, Slot(20));   // out of group order: dropped
        Assert.That(r.Open(), Is.True);
        Assert.That(r.PageCount, Is.EqualTo(3));
        Assert.That(r.PageEntryCount, Is.EqualTo(8));
        Assert.That(r.PageInGroup(), Is.EqualTo((0, 2)));
        Assert.That(r.TurnPage(1), Is.True);
        Assert.That(r.PageEntryCount, Is.EqualTo(3));
        Assert.That(r.PageEntry(2), Is.EqualTo(Slot(10)));
        Assert.That(r.PageInGroup(), Is.EqualTo((1, 2)));
        Assert.That(r.TurnPage(1), Is.True);
        Assert.That(r.PageGroup, Is.EqualTo(PadRadial.GroupEmotes));
        Assert.That(r.PageInGroup(), Is.EqualTo((0, 1)));
        Assert.That(r.TurnPage(1), Is.True);
        Assert.That(r.Page, Is.EqualTo(0), "turning past the last page wraps");
        Assert.That(r.TurnPage(-1), Is.True);
        Assert.That(r.Page, Is.EqualTo(2));
    }

    [Test]
    public void ItOpensOnTheLastUsedGroupAndNotWithoutEntries()
    {
        var r = new PadRadial();
        r.BeginFill();
        Assert.That(r.Open(), Is.False);
        Assert.That(r.IsOpen, Is.False);
        r.Add(PadRadial.GroupQuickSlots, Slot(0));
        r.Add(PadRadial.GroupEmotes, Emote(1));
        Assert.That(r.Open(PadRadial.GroupEmotes), Is.True);
        Assert.That(r.PageGroup, Is.EqualTo(PadRadial.GroupEmotes));
        r.Close();
        Assert.That(r.Open(PadRadial.GroupCalls), Is.True, "a group without entries opens the first page");
        Assert.That(r.Page, Is.EqualTo(0));
    }

    [Test]
    public void ReleaseUsesThePickAndALetGoStickKeepsIt()
    {
        var r = new PadRadial();
        r.BeginFill();
        for (int i = 0; i < 4; i++) r.Add(PadRadial.GroupQuickSlots, Slot(i));
        r.Open();
        int v = r.Version;
        Assert.That(r.Steer(1f, 0f), Is.True);                  // right: sector 1 of 4
        Assert.That(r.Version, Is.GreaterThan(v));
        Assert.That(r.Steer(0.95f, 0.1f), Is.False, "same sector: no change, no redraw");
        Assert.That(r.Steer(0f, 0f), Is.False, "the stick back at the centre keeps the pick");
        Assert.That(r.Selected, Is.EqualTo(1));
        var used = r.Release();
        Assert.That(used, Is.EqualTo(Slot(1)));
        Assert.That(r.IsOpen, Is.False);
        Assert.That(r.Release().Kind, Is.EqualTo(PadRadialKind.None), "closed: nothing more to use");
    }

    [Test]
    public void ReleaseWithoutAPickAndTheCancelUseNothing()
    {
        var r = new PadRadial();
        r.BeginFill();
        r.Add(PadRadial.GroupQuickSlots, Slot(0));
        r.Open();
        Assert.That(r.Release().Kind, Is.EqualTo(PadRadialKind.None));
        r.Open();
        r.Steer(0f, 1f);
        r.Close();
        Assert.That(r.IsOpen, Is.False);
        Assert.That(r.Selected, Is.EqualTo(-1));
        Assert.That(r.Release().Kind, Is.EqualTo(PadRadialKind.None));
    }

    [Test]
    public void ATurnedPageDropsThePick()
    {
        var r = new PadRadial();
        r.BeginFill();
        for (int i = 0; i < 9; i++) r.Add(PadRadial.GroupQuickSlots, Slot(i));
        r.Open();
        r.Steer(0f, 1f);
        r.TurnPage(1);
        Assert.That(r.Selected, Is.EqualTo(-1));
        Assert.That(r.Steer(0f, -1f), Is.True);
        Assert.That(r.SelectedEntry, Is.EqualTo(Slot(8)), "one entry on the page: every direction picks it");
    }

    [Test]
    public void TheDefaultLeftClickRowLeavesTheButtonToTheMenuAndAnyOtherBindingWins()
    {
        Assert.That(PadRadial.ButtonFree(0), Is.True);
        Assert.That(PadRadial.ButtonFree(PadInput.LeftClickSetting), Is.True, "the default tables' row: the cursor mode's left click");
        Assert.That(PadRadial.ButtonFree(PadInput.RightClickSetting), Is.False);
        Assert.That(PadRadial.ButtonFree(KeyTable.FirstQuickSlotAction), Is.False, "a quick slot the player put on it");
    }

    [Test]
    public void PlainPadButtonsArePlainAndModifierChordsAreNot()
    {
        Assert.That(PadRadial.OnPlainButton(GamePadKeys.South), Is.True);
        Assert.That(PadRadial.OnPlainButton(GamePadKeys.DpadUp), Is.True);
        Assert.That(PadRadial.OnPlainButton(KeyTable.MakeCombineKey(0x97, GamePadKeys.South, 0xf0)), Is.False, "a modifier chord");
        Assert.That(PadRadial.OnPlainButton(0x41), Is.False, "a keyboard key");
    }

    [Test]
    public void TheOpenMenuTakesTheRightStickTheDpadSidesAndItsButtonFromTheGatedReads()
    {
        var pad = new PadInput();
        uint held = PadInput.ButtonBit(PadRadial.Button) | PadInput.ButtonBit(GamePadKeys.DpadLeft) | PadInput.ButtonBit(GamePadKeys.DpadUp);
        pad.Update(true, held, 127, 0, 127, -127);
        Assert.That(pad.RightStickX, Is.EqualTo(1f));
        Assert.That(pad.RightStickY, Is.EqualTo(1f), "the pad's up is -127, the menu's up is +1");
        Assert.That(pad.IsKeyDownGated(PadInput.RightStickRight), Is.True);
        Assert.That(pad.IsKeyDownGated(GamePadKeys.DpadLeft), Is.True);
        Assert.That(pad.WasKeyPressedGated(PadRadial.Button), Is.True);
        pad.RadialOpen = true;
        foreach (int k in new[] { PadInput.RightStickRight, PadInput.RightStickUp, GamePadKeys.DpadLeft, PadRadial.Button })
            Assert.That(pad.IsKeyDownGated(k) || pad.WasKeyPressedGated(k), Is.False, k.ToString("x"));
        Assert.That(pad.IsKeyDownGated(PadInput.LeftStickRight), Is.True, "the left stick still walks");
        Assert.That(pad.IsKeyDownGated(GamePadKeys.DpadUp), Is.True, "d-pad up and down keep their actions");
        Assert.That(pad.IsKeyDown(PadRadial.Button), Is.True, "the raw read still sees the held button");
        pad.Update(true, 0, 0, 0, 0, 0);
        Assert.That(pad.WasKeyReleasedGated(PadRadial.Button), Is.False);
        Assert.That(pad.WasKeyReleased(PadRadial.Button), Is.True);
    }
}
