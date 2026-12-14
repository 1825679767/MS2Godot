using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>GetItemDisplayName (@0x141425950, itemugcmesh.cpp:1014) behind the chat item link of an item that is not held.</summary>
[DataFixture]
public class ChatItemDisplayNameTests
{
    const int PetItemId = 61000159;

    [Test, GameData]
    public void APetItemNotHeldIsLinkedByItsPetsFormattedName()
    {
        var (c, _, m, _, _) = HudTests.ChatWindow();
        var t = m.Tables;
        if (t.Items.Get(PetItemId) is not { IsPetItem: true } d) { Assert.Ignore($"no pet item {PetItemId} in this data"); return; }
        string pet = t.ItemName(d.PetId);
        string format = t.Pets.TypeOf((uint)d.PetId) == 1 ? t.Common(0xcd6) : t.Common(0xcd5);
        Assert.That(format, Does.Contain("{0}"));

        string link = c.Browser.ItemLink(PetItemId, 1, 9);

        Assert.That(t.ItemDisplayName(PetItemId), Is.EqualTo(format.Replace("{0}", pet)));
        Assert.That(link, Does.Contain("[" + format.Replace("{0}", pet) + "]"));
    }

    [Test, GameData]
    public void AnItemThatIsNotAPetItemKeepsItsName()
    {
        var (_, _, m, _, _) = HudTests.ChatWindow();
        Assert.That(m.Tables.ItemDisplayName(15000001), Is.EqualTo(m.Tables.ItemName(15000001)));
    }
}
