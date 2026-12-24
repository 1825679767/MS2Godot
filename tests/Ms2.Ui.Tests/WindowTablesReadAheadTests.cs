using Ms2.Formats.Pack;
using Ms2.Ui.Shop;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The first open of the shop, market, character and skill windows parses no table: the field's loading step has read them on a
/// worker (GameTables.ReadWindowTables). A parse of the smallest of these files allocates far more than the limit here.
/// </summary>
[DataFixture]
public class WindowTablesReadAheadTests
{
    const long Limit = 16 * 1024;

    static (string Name, Action Read)[] Reads(PackSet packs, GameTables t) => new (string, Action)[]
    {
        ("ShopCategoryTable", () => ShopCategoryTable.Of(packs)),
        ("ShopTitle", () => t.ShopTitle(1)),
        ("CategoryName", () => t.CategoryName(1)),
        ("TextColor", () => t.Items.TextColor(1)),
        ("TagItemId", () => t.Items.TagItemId("Meso")),
        ("BlackMarket", () => _ = t.BlackMarket),
        ("BlackMarketSearchable", () => _ = t.BlackMarketSearchable),
        ("ColorPalettes", () => _ = t.ColorPalettes),
        ("NpcTitle", () => t.NpcTitle(1)),
        ("NametagSymbolTitle", () => t.NametagSymbolTitle(1)),
        ("AutoDistributeTable", () => AutoDistributeTable.Load(packs)),
        ("NumberLanguageFor", () => t.NumberLanguageFor(0)),
    };

    [Test]
    [GameData]
    public void AWindowsFirstOpen_ParsesNoTable()
    {
        var packs = new PackSet(DataSets.Dir());
        var tables = new GameTables(packs, "en");
        var failed = new List<string>();
        var worker = new Thread(() => tables.ReadWindowTables((what, read) =>
        {
            try { read(); }
            catch (Exception e) { failed.Add($"{what}: {e.Message}"); }
        }));
        worker.Start();
        worker.Join();
        Assert.That(failed, Is.Empty);
        Assert.Multiple(() =>
        {
            foreach (var (name, read) in Reads(packs, tables))
            {
                long at = GC.GetAllocatedBytesForCurrentThread();
                read();
                Assert.That(GC.GetAllocatedBytesForCurrentThread() - at, Is.LessThan(Limit), name);
            }
        });
    }
}
