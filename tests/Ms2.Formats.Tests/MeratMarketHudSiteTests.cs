using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The HUD's wiring of the merat market that has no data to test: the key handlers of the merat market (vfunc_13
/// @0x1412e9f10, uimeratmarketdialog.cpp:694), the party search (uipartysearchdialog.cpp:411), its register dialog
/// (uipartysearchregisterdialog.cpp:219) and the black market (uiblackmarketdialog.cpp:278) only answer as the top dialog of
/// their layer (DialogGates.IsTop); the field leave runs CMeratMarketMan::CloseMarketAndClearAds (uiservice.cpp:1154) after the
/// closable dialogs close; the BannerList is kept for the market (CAdBannerManagerCli::OnBannerList, adbannermanagercli.cpp:31);
/// the open market follows the held lists and my shop's register / remove / update answers.
/// </summary>
public class MeratMarketHudSiteTests
{
    static string Text(string rel) => File.ReadAllText(Path.Combine(GameDir(), rel)).Replace("\r\n", "\n");

    static string Body(string text, string signature)
    {
        int at = text.IndexOf(signature, StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThanOrEqualTo(0), signature);
        int open = text.IndexOf('{', at), depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            if (text[i] == '{') depth++;
            else if (text[i] == '}' && --depth == 0) return text[open..(i + 1)];
        }
        return text[open..];
    }

    [TestCase("ui/HudScene.MeratMarkets.cs", @"meratMarket\s+is\s+\{\s*IsClosed:\s*false\s*\}\s+mm\s*&&\s*ViewShown\(meratMarketMovie\)\s*&&\s*DialogGates\.IsTop\(MovieDialog\.Live,\s*mm\)\s*&&\s*mm\.Key\(")]
    [TestCase("ui/HudScene.PartySearch.cs", @"PartySearchOpen\s*&&\s*ViewShown\(partySearchMovie\)\s*&&\s*DialogGates\.IsTop\(MovieDialog\.Live,\s*partySearch\)")]
    [TestCase("ui/HudScene.PartySearch.cs", @"PartySearchRegisterOpen\s*&&\s*ViewShown\(partySearchRegisterMovie\)\s*&&\s*DialogGates\.IsTop\(MovieDialog\.Live,\s*partySearchRegister\)")]
    // the black market marks typed text for its name candidates before the top check (not a key answer); Enter and Tab follow it
    [TestCase("ui/HudScene.BlackMarket.cs", @"!BlackMarketOpen\s*\|\|\s*!ViewShown\(blackMarketMovie\)\)\s*return\s+false;[^{}]*?if\s*\(!DialogGates\.IsTop\(MovieDialog\.Live,\s*blackMarket\)\)\s*return\s+false;\s*if\s*\(k\.Keycode\s*==\s*Key\.Enter\)")]
    public void TheKeyHandlersAnswerOnlyAsTheTopDialog(string file, string gate)
    {
        Assert.That(Regex.IsMatch(Text(file), gate), file + ": " + gate);
    }

    [Test]
    public void TheFieldLeaveClosesTheMarketAndClearsTheAds()
    {
        var hud = Text("ui/HudScene.cs");
        Assert.That(Body(hud, "void CloseClosableDialogs()"), Does.Contain("OnSceneLeft();"), "the field unload closes as the scene leave does");
        var leave = Body(Text("ui/HudScene.DungeonReward.cs"), "void OnSceneLeft()");
        int close = leave.IndexOf("DialogGates.CloseClosable(", StringComparison.Ordinal);
        int clear = leave.IndexOf("CloseMarketAndClearAds();", StringComparison.Ordinal);
        Assert.That(close, Is.GreaterThanOrEqualTo(0));
        Assert.That(clear, Is.GreaterThan(close), "after the closable dialogs");
        Assert.That(Body(hud, "void CloseMarketAndClearAds()"), Does.Contain("MeratHeld.CloseMarketAndClearAds()"));
        // OnDialogClosed(0x4ec1) runs FinishPendingPurchases(1) with no run test: the bill closes and an unstarted queue goes
        Assert.That(Body(hud, "void CloseMarketAndClearAds()"), Does.Contain("Purchases.MarketClosed()"));
        Assert.That(Text("ui/HudScene.MeratMarkets.cs"), Does.Contain("liveShop?.Purchases.MarketClosed();"));
    }

    [Test]
    public void TheBannerListIsKeptAndTheOpenMarketFollowsTheHeldProducts()
    {
        Assert.That(Regex.IsMatch(Text("net/LiveSession.cs"), @"Inbound\.BannerList\)\)\s*\n\s*AdBanners\.Apply\(Ms2\.Net\.Packets\.BannerList\.Read\("));
        var market = Text("ui/HudScene.MeratMarkets.cs");
        Assert.That(market, Does.Contain("live.AdBanners.Running(Ms2.Ui.Shop.AdBannerStore.Merat,"));
        foreach (var (ev, call) in new[] { ("ListsArrived", "BuildItemList"), ("Registered", "OnRegisterItem"), ("Removed", "OnRemoveItem"), ("Updated", "OnUpdateItem") })
        {
            Assert.That(market, Does.Contain($"live.MeratHeld.{ev} +="), ev);
            Assert.That(market, Does.Contain($"live.MeratHeld.{ev} -="), ev + " dropped at the close");
            Assert.That(market, Does.Contain($"c.{call}("), call);
        }
        Assert.That(market, Does.Contain("gameMenu?.SetEventMark(on)"), "ShowHelper's menu mark");
    }

    /// <summary>UIMeratMarketRegisterDialog::FUN_14131ae60 (@0x14131ae60) pays through FUN_1418ff110(3, nFee, true), whose
    /// shortfall opens the ask to charge merets; a plain balance test refuses the registration without a word.</summary>
    [Test]
    public void TheRegisterFeeGoesThroughTheCheckThatOffersToChargeMerets()
    {
        string init = Body(Text("ui/HudScene.MeratMarkets.cs"), "new MeratMarketRegisterDialogController");
        Assert.That(init, Does.Match(@"HasFunds\s*=\s*fee\s*=>\s*UgcCanPay\(3,\s*fee\)"));
        Assert.That(Body(Text("ui/HudScene.cs"), "bool UgcCanPay(int payType, long amount)"), Does.Contain("ShowLackMeratAsk()"));
    }

    /// <summary>FUN_140ec0b50 asks through SendRequestCubeMode66 (@0x140ee86f0), which closes the bill first: both markets go
    /// through the session's bill.</summary>
    [TestCase("new MeratMarketDialogController")]
    [TestCase("new BlueprintMarketDialogController")]
    public void TheMarketsAskForABlueprintsBillThroughTheSessionsBill(string creation) =>
        Assert.That(Body(Text("ui/HudScene.MeratMarkets.cs"), creation), Does.Contain("live.Bill.RequestBlueprintBill(uid)"));

    /// <summary>CUgcDownloadCube::ProcessResult (@0x141870220) refreshes the open build palette; the hook goes with the palette.</summary>
    [Test]
    public void TheBuildPaletteHearsADownloadedCubeLookWhileItIsOpen()
    {
        string palette = Text("ui/HudScene.CubePalette.cs");
        Assert.That(palette, Does.Contain("Looks.Ready += OnCubePaletteLookReady;"));
        Assert.That(Body(palette, "void UnhookCubePalette()"), Does.Contain("Looks.Ready -= OnCubePaletteLookReady;"));
        Assert.That(palette, Does.Contain("cubePalette?.OnCubeLookDownloaded()"));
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
