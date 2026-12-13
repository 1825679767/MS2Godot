using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class InventoryTests
{
    [Test]
    [GameData]
    public void EveryOpenWebPageItemOpensItsAddressInTheBrowserOfItsKind()
    {
        // OpenWebPage @0x140d21d70 (itemfunctiondispatch.cpp:1217): word 0 the address, word 1 the kind: "maview" the in-game
        // browser, else the external one; always handled, nothing sent.
        var ids = ItemsOfFunction("OpenWebPage");
        if (ids.Count == 0) Assert.Ignore("the data has no OpenWebPage item");
        foreach (int id in ids)
        {
            var (c, _, item, sent, boxes, raised) = UseSetup("OpenWebPage", id);
            var opened = new List<(string, bool)>();
            c.OpenWebPageHost = (url, inGame) => opened.Add((url, inGame));
            Assert.That(c.UseItem(item, true), Is.True, $"item {id}");
            var args = item.Data.FunctionArgs;
            Assert.That(opened, Is.EqualTo(new[] { (args.Count > 0 ? args[0] : "", args.Count > 1 && args[1] == "maview") }), $"item {id}");
            Assert.That((sent.Count, boxes.Count, raised.Count), Is.EqualTo((0, 0, 0)), $"item {id}");
        }
        TestContext.Out.WriteLine($"OpenWebPage items checked: {ids.Count}");
    }

    [Test]
    [GameData]
    public void OpenWebPageWithoutTheBrowserHostTakesTheOldNotice()
    {
        var ids = ItemsOfFunction("OpenWebPage");
        if (ids.Count == 0) Assert.Ignore("the data has no OpenWebPage item");
        var (c, _, item, sent, boxes, raised) = UseSetup("OpenWebPage", ids[0]);
        c.UseItem(item, true);
        Assert.That((raised, sent.Count, boxes.Count), Is.EqualTo((new[] { "notifySlotUse" }, 0, 0)));
    }
}
