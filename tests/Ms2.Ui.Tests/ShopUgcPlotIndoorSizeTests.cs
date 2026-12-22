using System.Xml.Linq;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// FUN_1418ffba0 (uicommon.cpp:1183-1209) and FUN_1408a0d30 (ugcmapdata_1.cpp:221): NPC shop resolves the player's
/// plot indoor size from UgcMapTable group 1 of plotId (m_nField1c) and compares it against the UGCMapPackage item's
/// indoorSizeType to decide whether the mismatch agreement box (0x1f) is required.
/// </summary>
[DataFixture]
public sealed class ShopUgcPlotIndoorSizeTests
{
    static ResponseCubeHomeInfo MakeHomeInfo(int plotId, long homeId) =>
        new(1, plotId, 0, 0, "", homeId, 0, 0, 0);

    static ItemData MakePackageItem(string pkgName)
    {
        var d = new ItemData { Id = 20000001, FunctionName = "UGCMapPackage", FunctionParameter = pkgName };
        d.FunctionArgs.Add(pkgName);
        return d;
    }

    [Test]
    public void ResolveUgcHomeMatchesAndFlagsMismatchedPackageSize()
    {
        var maps = new UgcMapTable(new Dictionary<int, XDocument>
        {
            [62000001] = XDocument.Parse("<ugcmap><group no=\"1\" indoorSizeType=\"small\"/></ugcmap>"),
            [62000002] = XDocument.Parse("<ugcmap><group no=\"1\" indoorSizeType=\"large\"/></ugcmap>"),
        });

        var home = new OwnHome();
        home.Apply(MakeHomeInfo(plotId: 62000001, homeId: 100), localObjectId: 1, out _);

        var shop = new ShopController
        {
            UgcHome = () => ShopController.UgcHomeState.From(home, maps),
            PackageIndoorSize = d => d.FunctionArgs[0] == "pkg_small" ? "small" : "large",
        };

        var smallState = shop.UgcHome();
        Assert.That(smallState.Known, Is.True);
        Assert.That(smallState.PlotId, Is.EqualTo(62000001));
        Assert.That(smallState.PlotIndoorSize, Is.EqualTo("small"));
        Assert.That(smallState.HasNoHome, Is.False);

        Assert.That(shop.NeedsUgcAgreement(MakePackageItem("pkg_small")), Is.False);
        Assert.That(shop.NeedsUgcAgreement(MakePackageItem("pkg_large")), Is.True);

        // Moving home to a large plot flips the match/mismatch result.
        home.Apply(MakeHomeInfo(plotId: 62000002, homeId: 100), localObjectId: 1, out _);
        Assert.That(shop.NeedsUgcAgreement(MakePackageItem("pkg_small")), Is.True);
        Assert.That(shop.NeedsUgcAgreement(MakePackageItem("pkg_large")), Is.False);
    }

    [Test]
    public void ResolveUgcHomeHandlesNoInfoAndNoPlot()
    {
        var maps = new UgcMapTable(new Dictionary<int, XDocument>
        {
            [62000001] = XDocument.Parse("<ugcmap><group no=\"1\" indoorSizeType=\"small\"/></ugcmap>"),
        });
        var home = new OwnHome();
        var shop = new ShopController
        {
            UgcHome = () => ShopController.UgcHomeState.From(home, maps),
            PackageIndoorSize = _ => "small",
        };

        // GetUGCMapInfo() == 0 -> returns 0 (no agreement needed)
        Assert.That(shop.NeedsUgcAgreement(MakePackageItem("pkg_small")), Is.False);

        // Has a home (HomeExpiry != 0) but PlotId == 0 -> agreement required (uicommon.cpp:1205)
        home.Apply(MakeHomeInfo(plotId: 0, homeId: 42), localObjectId: 1, out _);
        Assert.That(shop.UgcHome().PlotIndoorSize, Is.Null);
        Assert.That(shop.NeedsUgcAgreement(MakePackageItem("pkg_small")), Is.True);

        // HasNoHome (HomeExpiry == 0) and PlotId == 0 -> no agreement required
        home.Apply(MakeHomeInfo(plotId: 0, homeId: 0), localObjectId: 1, out _);
        Assert.That(shop.NeedsUgcAgreement(MakePackageItem("pkg_small")), Is.False);
    }

    [Test]
    public void HudSceneShopWiresPlotAndPackageIndoorSize()
    {
        string root = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        string shopCs = File.ReadAllText(Path.Combine(root, "game", "ui", "HudScene.Shop.cs"));
        Assert.That(shopCs, Does.Contain("ShopController.UgcHomeState.From("));
        Assert.That(shopCs, Does.Contain("ShopController.ResolvePackageIndoorSize("));
        Assert.That(shopCs, Does.Not.Contain("PlotIndoorSize stays null"));
    }

    [Test]
    [GameData]
    public void RealDataResolvesPlotAndPackageIndoorSizes()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var maps = new UgcMapTable(packs);
        var packages = new UgcMapPackages(packs);

        var plotsBySize = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string entry in packs.List("Xml"))
        {
            if (!entry.StartsWith("ugcmap/", StringComparison.OrdinalIgnoreCase) || !entry.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) continue;
            string stem = Path.GetFileNameWithoutExtension(entry);
            if (!int.TryParse(stem, out int mapId) || mapId <= 0) continue;
            var g = maps.GroupOf(mapId, 1);
            if (g == null || string.IsNullOrEmpty(g.IndoorSizeType)) continue;
            plotsBySize.TryAdd(g.IndoorSizeType, mapId);
        }
        Assert.That(plotsBySize, Is.Not.Empty, "expected at least one ugcmap plot with group 1 indoorSizeType");

        ItemData pkgItem = null;
        string pkgSize = null;
        int matchingPlot = 0, mismatchedPlot = 0;
        foreach (string entry in packs.List("Xml"))
        {
            if (!entry.StartsWith("exportedugcmap/", StringComparison.OrdinalIgnoreCase) || !entry.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) continue;
            string pkgName = Path.GetFileNameWithoutExtension(entry);
            var candidate = MakePackageItem(pkgName);
            string s = ShopController.ResolvePackageIndoorSize(candidate, packages);
            if (string.IsNullOrEmpty(s)) continue;
            if (plotsBySize.TryGetValue(s, out int match))
            {
                pkgItem = candidate;
                pkgSize = s;
                matchingPlot = match;
                break;
            }
            if (pkgItem == null) { pkgItem = candidate; pkgSize = s; }
        }
        Assert.That(pkgItem, Is.Not.Null, "expected at least one exportedugcmap package with a valid indoorSizeType");
        foreach (var (sz, id) in plotsBySize)
            if (sz != pkgSize) { mismatchedPlot = id; break; }

        var home = new OwnHome();
        var shop = new ShopController
        {
            UgcHome = () => ShopController.UgcHomeState.From(home, maps),
            PackageIndoorSize = d => ShopController.ResolvePackageIndoorSize(d, packages),
        };

        if (matchingPlot != 0)
        {
            home.Apply(MakeHomeInfo(matchingPlot, homeId: 1), localObjectId: 1, out _);
            Assert.That(shop.UgcHome().PlotIndoorSize, Is.EqualTo(pkgSize));
            Assert.That(shop.NeedsUgcAgreement(pkgItem), Is.False);
        }

        Assert.That(mismatchedPlot, Is.Not.EqualTo(0), $"expected a ugcmap plot with indoorSizeType differing from '{pkgSize}'");
        home.Apply(MakeHomeInfo(mismatchedPlot, homeId: 1), localObjectId: 1, out _);
        Assert.That(shop.UgcHome().PlotIndoorSize, Is.Not.Null.And.Not.EqualTo(pkgSize));
        Assert.That(shop.NeedsUgcAgreement(pkgItem), Is.True);
    }
}
