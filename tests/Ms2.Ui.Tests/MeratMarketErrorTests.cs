using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The refused market requests (CMeratMarketMan::OnErrorReply, meratmarketman.cpp:2804-2905).</summary>
public class MeratMarketErrorTests
{
    static MeratMarketError Error(int code, byte kind = 0, byte blueprint = 0) => new(kind, code, default, 0, blueprint);

    /// <summary>What one code does: "box"/"notice" with the text's id (and its number), and the other effects.</summary>
    static List<string> Run(int code, byte kind = 0, byte blueprint = 0)
    {
        var did = new List<string>();
        var errors = new MeratMarketErrors
        {
            Text = id => id is 0xa0c or 0xa06 or 0xa29 ? $"{id:x} {{0}}" : id == 0x688 ? "688 {0} {1}" : id.ToString("x"),
            TextKey = key => key,
            ProtectionTime = () => 7,
            ShowBox = t => did.Add("box " + t),
            Notice = t => did.Add("notice " + t),
            PlaySound = k => did.Add("sound " + k),
            LackMerat = () => did.Add("lack"),
            ClearTagInputs = () => did.Add("tags"),
            ClearSearchInput = b => did.Add(b ? "blueprint input" : "market input"),
            EndPurchases = () => did.Add("end"),
        };
        errors.OnError(Error(code, kind, blueprint));
        return did;
    }

    [TestCase(0x89, "notice 43", "sound system_notice_error_warningBag")]
    [TestCase(0x88, "lack")]
    [TestCase(0x7c, "notice a0c 124")]
    [TestCase(0x68, "notice a0c 104")]
    [TestCase(0x6a, "notice 88")]
    [TestCase(0x99, "box 9f1")]
    [TestCase(0x98, "box a3f")]
    [TestCase(0x7d, "box a05")]
    [TestCase(0x82, "box a06 130")]
    [TestCase(0x77, "box a0e")]
    [TestCase(0x8e, "box a0d")]
    [TestCase(0x8f, "box a0d")]
    [TestCase(0x8d, "box 444")]
    [TestCase(0x8a, "box a09")]
    [TestCase(0x8b, "tags", "box a0a")]
    [TestCase(0x8c, "box a0b")]
    [TestCase(0x79, "box a29 100")]
    [TestCase(0x9a, "box a07")]
    [TestCase(0xb9, "box a07")]
    [TestCase(0x9b, "box a08")]
    [TestCase(0xad, "market input", "box 8b7")]
    [TestCase(0xaa, "notice s_meratmarket_error_search_ing")]
    [TestCase(0xb6, "notice 688 7 5a7")]
    [TestCase(0xbc)]
    [TestCase(0x01, "notice a0c 1")]
    [TestCase(0x4d2, "notice a0c 1234")]
    public void EveryCodeShowsItsOwnText(int code, params string[] expected) => Assert.That(Run(code), Is.EqualTo(expected));

    /// <summary>The global client's numbers are other ones from 0x8c on: an unnamed error shows the number the server sent.</summary>
    [Test]
    public void AnUnnamedErrorShowsTheServersNumber()
    {
        var shown = new List<string>();
        new MeratMarketErrors { Text = id => id.ToString("x") + " {0}", Notice = shown.Add }.OnError(Error(0xc8) with { WireCode = 0xc4 });
        var queue = new MeratPurchaseQueue { Text = id => id.ToString("x") + " {0}" };
        shown.Add(queue.ErrorText(0xc8, new MeratPurchaseQueue.Pending { State = 0xc8, WireState = 0xc4 }));
        shown.Add(queue.ErrorText(0xc8, new MeratPurchaseQueue.Pending { State = 0xc8 }));
        Assert.That(shown, Is.EqualTo(new[] { "a0c 196", "9f2 196", "9f2 200" }));
    }

    /// <summary>A run of several purchases ends with its own refusal; a refused search, listing or profit request leaves it running.</summary>
    [TestCase(0x1e, true)]
    [TestCase(0x0d, false)]
    [TestCase(0x12, false)]
    [TestCase(0x17, false)]
    [TestCase(0x1b, false)]
    [TestCase(0x1c, false)]
    public void OnlyARefusedPurchaseEndsThePurchaseRun(byte kind, bool ends) =>
        Assert.That(Run(0x99, kind), Is.EqualTo(ends ? new[] { "box 9f1", "end" } : new[] { "box 9f1" }));

    /// <summary>Neither data set has string 0xa0b: the box names the description's and the tags' case.</summary>
    [Test]
    public void ABannedDescriptionOrTagIsNamedWithoutItsOwnText()
    {
        var boxes = new List<string>();
        new MeratMarketErrors { Text = id => id == 0xa0b ? "" : id.ToString("x"), ShowBox = boxes.Add }.OnError(Error(0x8c));
        Assert.That(boxes, Is.EqualTo(new[] { "a09\na0a" }));
    }

    [Test]
    public void ARefusedWordLeavesTheInputOfItsOwnWindow() =>
        Assert.That(Run(0xad, 0x1c, 1), Is.EqualTo(new[] { "blueprint input", "box 8b7" }));

    static MeratProduct Product(int id) => new() { Kind = 0, Key = new MeratKey(id, 0) };

    [TestCase(0x1b, true)]
    [TestCase(0x1c, true)]
    [TestCase(0x1d, true)]
    [TestCase(0x20, true)]
    [TestCase(0x21, true)]
    [TestCase(0x68, true)]
    [TestCase(0x69, true)]
    [TestCase(0x0d, false)]
    [TestCase(0x12, false)]
    [TestCase(0x17, false)]
    [TestCase(0x1e, false)]
    public void ARefusedSearchEmptiesTheListOfItsWindow(byte kind, bool clears)
    {
        foreach (byte blueprint in new byte[] { 0, 1 })
        {
            var held = new MeratHeldProducts();
            held.Apply(new MeretMarketBrowse { Mode = 0x1b, Page = 1, Count = 1, Total = 1, Products = { Product(1) } });
            held.Apply(new MeretMarketBrowse { Mode = 0x1c, Page = 1, Count = 1, Total = 1, Products = { Product(2) } });
            Assert.That((held.SearchProducts.Count, held.BlueprintProducts.Count), Is.EqualTo((1, 1)));
            var pages = new List<(int, int, int, int, bool)>();
            var errors = new List<int>();
            held.SearchResultArrived += (page, first, last, total, end) => pages.Add((page, first, last, total, end));
            held.ErrorReceived += e => errors.Add(e.Code);
            held.Apply(new MeretMarketBrowse { Mode = 0x00, Error = Error(0xaa, kind, blueprint) });
            Assert.That(held.SearchProducts.Count, Is.EqualTo(clears && blueprint == 0 ? 0 : 1));
            Assert.That(held.BlueprintProducts.Count, Is.EqualTo(clears && blueprint == 1 ? 0 : 1));
            Assert.That(pages, Is.EqualTo(clears && blueprint == 0 ? new[] { (1, 0, 0, 0, false) } : Array.Empty<(int, int, int, int, bool)>()));
            Assert.That(errors, Is.EqualTo(new[] { 0xaa }));
        }
    }

    /// <summary>The HUD listens itself, for as long as it lives; no window has to be open.</summary>
    [Test]
    public void TheHudListensWithNoMarketOpen()
    {
        Assert.That(HudSource.File("HudScene.cs"), Does.Contain("        WatchMeratMarketErrors();").And.Contain("        UnwatchMeratMarketErrors();"));
        Assert.That(HudSource.File("HudScene.MeratMarketErrors.cs"), Does.Contain("namespace Ms2Godot.Ui;"));
        string body = HudSource.Body("HudScene.MeratMarketErrors.cs", "void WatchMeratMarketErrors(");
        Assert.That(body, Does.Contain("live.MeratHeld.ErrorReceived += errors.OnError"));
        foreach (string slot in new[] { "Text", "TextKey", "ProtectionTime", "ShowBox", "Notice", "PlaySound", "LackMerat", "ClearTagInputs", "ClearSearchInput", "EndPurchases" })
            Assert.That(body, Does.Match(@"\b" + slot + " = "), slot);
    }
}

/// <summary>Every text of the table but 0xa0b is in both data sets, with a place for the number where one is passed.</summary>
[DataFixture]
public class MeratMarketErrorDataTests
{
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void EveryTextExists(string variable)
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var missing = new List<string>();
        foreach (int id in new[] { 0x43, 0x88, 0x444, 0x688, 0x5a7, 0x8b7, 0x9f1, 0xa05, 0xa06, 0xa07, 0xa08, 0xa09, 0xa0a, 0xa0c, 0xa0d, 0xa0e, 0xa29, 0xa3f })
            if (string.IsNullOrEmpty(tables.Common(id))) missing.Add(id.ToString("x"));
        if (string.IsNullOrEmpty(tables.Common("s_meratmarket_error_search_ing"))) missing.Add("search_ing");
        Assert.That(missing, Is.Empty);
        foreach (int id in new[] { 0xa0c, 0xa29, 0x688 }) Assert.That(tables.Common(id), Does.Contain("{0}"), id.ToString("x"));
    }
}
