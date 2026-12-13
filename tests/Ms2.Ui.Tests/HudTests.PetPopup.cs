using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class HudTests
{
    [Test]
    [GameData]
    public void FieldPetMenuListsThePetItemsAndAnswersThem()
    {
        // FUN_141a8ab90's pet branch (uipartydialog.cpp:3781-3808): the own summoned pet opens with flags 0xc00, another
        // player's with 0x440, both in mode 1 as kind 5; FUN_141a83810 lists 0x400 AddRequestPetMenu (0x1f9), 0x800
        // FUN_141a84a90 (0x1fa) and 0x40 the report (0x1f5, kind != 1 and online)
        var m = Model();
        var sent = new List<Ms2.Net.Wire.IOutPacket>();
        var c = new PopupMenuController
        {
            SelfCharacterId = 12, ProfileImagePath = (_, _) => "", PlayerInField = _ => true, WorldToMovie = w => (w.X, w.Y),
            MenuHeightOffset = () => 0,
        };
        c.Send = sent.Add;
        var h = Load(c, m);
        int ownOpened = 0, unsummoned = 0;
        c.OpenOwnPet += () => ownOpened++;
        c.UnsummonOwnPet += () => unsummoned++;
        PopupMenuTarget Pet() => new() { Name = "Pet", Level = 10, World = new(50, 60, 0) };

        var own = new PopupPetInfo(7, 12, "Me", 0x1111);
        c.OpenOnFieldPet(500, true, Pet(), own);
        Assert.That(c.IsClosed, Is.False);
        Assert.That(c.Items, Is.EqualTo(new[] { PopupMenuController.ViewPet, PopupMenuController.UnsummonPet }));
        Assert.That(c.Pet, Is.EqualTo(own));
        Assert.That(c.MenuKind, Is.EqualTo(PopupMenuController.PetMenuKind));
        // the same pet again: nothing
        c.OpenOnFieldPet(500, true, Pet(), own);
        Assert.That(c.IsClosed, Is.False);
        // SendRequestPet on the own pet (m_1a8.m_08 == the own character id): the own pet window, no packet
        c.OnCallback("MenuItemClick", new object[] { (uint)PopupMenuController.ViewPet });
        Assert.That(ownOpened, Is.EqualTo(1));
        Assert.That(sent.OfType<PetViewOtherRequest>(), Is.Empty);
        c.OpenOnFieldPet(500, true, Pet(), own);
        c.OnCallback("MenuItemClick", new object[] { (uint)PopupMenuController.UnsummonPet });
        Assert.That(unsummoned, Is.EqualTo(1));
        c.ClosePopup();

        // another player's pet: 0x1f9 then the report; 0x1f9 sends RequestPet 0x10 with the owner and the pet uid
        c.OpenOnFieldPet(501, false, Pet(), new PopupPetInfo(8, 4002, "Other", 0x2222));
        Assert.That(c.Items, Is.EqualTo(new[] { PopupMenuController.ViewPet, PopupMenuController.Report }));
        c.OnCallback("MenuItemClick", new object[] { (uint)PopupMenuController.ViewPet });
        Assert.That(sent.OfType<PetViewOtherRequest>().Single(), Is.EqualTo(new PetViewOtherRequest(4002, 0x2222)));
        Assert.That(ownOpened, Is.EqualTo(1));

        // a character menu after it keeps no pet info; no name opens nothing
        c.OpenOnFieldPc(99, 2, new PopupMenuTarget { Name = "Other", CharacterId = 4002, Alive = true, World = new(100, 200, 0) });
        Assert.That(c.Pet, Is.Null);
        Assert.That(c.MenuKind, Is.EqualTo(PopupMenuController.FieldPcMenuKind));   // m_110 = 10 (uipartydialog.cpp:3778)
        c.ClosePopup();
        c.OpenOnFieldPet(502, false, new PopupMenuTarget(), new PopupPetInfo(8, 4002, "Other", 0x2222));
        Assert.That(c.IsClosed, Is.True);
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void PopupMenuEscapeClosesTheOpenMenuAndTakesTheKey()
    {
        // UIPopUpMenu::vfunc_13 (uipartydialog.cpp:1874): Esc with the list shown closes the menu and returns 1, so the
        // field's Esc (the system menu) does not run; a closed menu leaves the key to the rest
        var m = Model();
        var c = new PopupMenuController
        {
            SelfCharacterId = 12, ProfileImagePath = (_, _) => "", PlayerInField = _ => true, WorldToMovie = w => (w.X, w.Y),
            MenuHeightOffset = () => 0,
        };
        var h = Load(c, m);
        Assert.That(c.EscapeKey(), Is.False);
        c.OpenOnFieldPet(500, true, new PopupMenuTarget { Name = "Pet", Level = 10, World = new(50, 60, 0) }, new PopupPetInfo(7, 12, "Me", 0x1111));
        Assert.That(c.IsClosed, Is.False);
        Assert.That(c.EscapeKey(), Is.True);
        Assert.That(c.IsClosed, Is.True);
        Assert.That(c.EscapeKey(), Is.False);
        Assert.That(h.RT.Errors, Is.Empty);
    }
}
