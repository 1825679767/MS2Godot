using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The links of the three item box windows reach the windows the client's OpenDialog opens: the shop link box's yes the Merat
/// market 0x4ec1 (uiitemlulluboxdialog.cpp:341, uiitemgachaboxdialog.cpp:483, the pet box @0x140e4fc50) and the Lullu box's item
/// break button dialog 0x4e8d (uiitemlulluboxdialog.cpp:325).
/// </summary>
public class ItemBoxDialogLinkSiteTests
{
    [TestCase("LulluBox", "ItemLulluBoxDialogController")]
    [TestCase("GachaBox", "ItemGachaBoxDialogController")]
    [TestCase("PetBox", "ItemPetBoxDialogController")]
    public void TheShopLinkOpensTheMeratMarket(string file, string controller) =>
        Assert.That(Hook(file), Does.Match(@"if \(id == " + controller + @"\.ShopLinkDialogId\) OpenMeratMarket\(\);"));

    [Test]
    public void TheLulluBoxItemBreakButtonOpensTheItemBreakWindow() =>
        Assert.That(Hook("LulluBox"), Does.Match(
            @"if \(id == ItemLulluBoxDialogController\.ItemBreakDialogId\) OpenInteractDialog\(""ItemBreakDialog"", """"\);"),
            "opens it and keeps an open one, never a toggle");

    /// <summary>The OpenDialog hook the window's controller is given, up to the line that ends it.</summary>
    static string Hook(string file)
    {
        var text = File.ReadAllText(Path.Combine(GameDir(), "ui", $"HudScene.{file}.cs")).Replace("\r\n", "\n");
        var m = Regex.Match(text, @"^            OpenDialog = id =>(.*?)^            \},?$|^            OpenDialog = id =>[^\n]*$",
            RegexOptions.Singleline | RegexOptions.Multiline);
        Assert.That(m.Success, Is.True, file + " gives the controller an OpenDialog");
        return m.Value;
    }

    static string GameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Formats")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game");
        Assert.Ignore("source tree not found");
        return null!;
    }
}
