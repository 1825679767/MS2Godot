using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class HudTests
{
    /// <summary>UIGuildDialog::OnAcceptGuildMemeberPopupMenu (uiguilddialog.cpp:1379) through FUN_141a7f090: no local player or no
    /// name opens nothing; else OpenFromCharName with flags 0x3f3fe (the name's items, the character online).</summary>
    [Test]
    [GameData]
    public void TheRequestMenuOpensByNameWithTheGuildRequestFlags()
    {
        var m = Model();
        var c = new PopupMenuController { SelfCharacterId = 12, ProfileImagePath = (id, code) => $"{id}:{code}", Guild = GuildDialogTests.InGuild() };
        var h = Load(c, m);
        Assert.That(h.RT.Errors, Is.Empty);
        c.OpenForGuildRequest(100, 200, 77, "Asker", null);                    // no local player: nothing
        Assert.That(c.IsClosed, Is.True);
        c.OpenForGuildRequest(100, 200, 77, "Asker", m.Player);
        Assert.That(c.IsClosed, Is.False);
        Assert.That((c.InfoString, c.Target.Name, c.Target.CharacterId, c.Target.ByName, c.Target.Online),
            Is.EqualTo(("", "Asker", 77L, true, true)));
        TestContext.Out.WriteLine($"{DataSets.Name} items: {string.Join(",", c.Items.Select(i => $"0x{i:x}"))}");
        Assert.That(c.Items, Does.Contain(PopupMenuController.ViewCharacter));
        c.ClosePopup();
        c.OpenForGuildRequest(100, 200, 77, "", m.Player);                     // no name: nothing
        Assert.That(c.IsClosed, Is.True);
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>UIMeratMarketDialog::OnRightClickSeller (uimeratmarketdialog.cpp:4399): a seller in the field opens the field player's
    /// menu, another one the menu of the name alone, both with menu type 5.</summary>
    [Test]
    [GameData]
    public void TheMarketSellerMenuOpensForTheFieldPlayerOrTheName()
    {
        var m = Model();
        var c = new PopupMenuController
        {
            SelfCharacterId = 12, ProfileImagePath = (id, code) => $"{id}:{code}",
            FieldUser = id => id switch
            {
                78 => new Ms2.Net.Packets.UserBlock { CharacterId = 78, Name = "Nearby", Level = 41 },
                12 => new Ms2.Net.Packets.UserBlock { AccountId = 9012, CharacterId = 12, Name = "Me", Level = 50 },   // the own proxy
                _ => null,
            },
        };
        var h = Load(c, m);
        c.OpenForMarketSeller(100, 200, 0, "Seller", m.Player);
        Assert.That(c.IsClosed, Is.True, "no character id");
        c.OpenForMarketSeller(100, 200, 77, "Seller", m.Player);
        Assert.That((c.IsClosed, c.Target.Name, c.Target.CharacterId, c.Target.ByName, c.MenuKind), Is.EqualTo((false, "Seller", 0L, true, 5)));
        c.ClosePopup();
        c.OpenForMarketSeller(100, 200, 78, "Seller", m.Player);
        Assert.That((c.IsClosed, c.Target.Name, c.Target.CharacterId, c.Target.ByName, c.MenuKind), Is.EqualTo((false, "Nearby", 78L, false, 5)));
        c.ClosePopup();
        c.OpenForMarketSeller(100, 200, 12, "Me", m.Player);
        Assert.That((c.IsClosed, c.Target.Name, c.Target.CharacterId, c.AccountId, c.MenuKind), Is.EqualTo((false, "Me", 12L, 9012L, 5)),
            "the own listing opens the proxy's menu too");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>OnSearchGuildMasterPopupMenu (uiguilddialog.cpp:1313) opens the same 0x4e39 menu as the join requests, by the master's
    /// name and character id.</summary>
    [Test]
    [GameData]
    public void TheMasterMenuOpensByNameWithTheGuildRequestFlags()
    {
        var m = Model();
        var c = new PopupMenuController { SelfCharacterId = 12, ProfileImagePath = (id, code) => $"{id}:{code}", Guild = GuildDialogTests.InGuild() };
        var h = Load(c, m);
        c.OpenForGuildMaster(100, 200, 555, "Boss", null);                     // no local player: nothing
        Assert.That(c.IsClosed, Is.True);
        c.OpenForGuildMaster(100, 200, 555, "Boss", m.Player);
        Assert.That(c.IsClosed, Is.False);
        Assert.That((c.Target.Name, c.Target.CharacterId, c.Target.ByName), Is.EqualTo(("Boss", 555L, true)));
        Assert.That(c.Items, Does.Contain(PopupMenuController.ViewCharacter));
        Assert.That(h.RT.Errors, Is.Empty);
    }
}
