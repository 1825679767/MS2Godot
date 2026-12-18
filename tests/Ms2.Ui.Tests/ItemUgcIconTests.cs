using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// CItem::GetIconPath (@0x140528590, item.cpp:2318-2335) for a UGC item: a look whose m_n30 is set (CItemUgc::FUN_1406320e0)
/// answers before the gem; CUgcItemLook::FUN_1408934f0 (ugcdef.cpp:1570: uid 1 or state 1) keeps the item data's icon, else
/// CUgcItemLook::GetLocalPath (@0x140892ec0) gives the "./Custom/Download/Icon/" (or Blueprint) file of the design's icon.
/// <see cref="Item.UgcIconOnDisk"/> (ours) shows the data icon while that file is still downloading.
/// Non-parallel: the tests set the static <see cref="Item.UgcIconOnDisk"/> hook.
/// </summary>
[DataFixture]
[NonParallelizable]
public class ItemUgcIconTests
{
    const string DataIcon = "./Data/Resource/Image/item/icon/11400607.png";
    const string ItemUrl = "item/ms2/01/11400607/48.m2u";
    const string ItemLocal = "./Custom/Download/Icon/ms201_11400607_48.png";

    Func<UgcLook, bool> savedHook;

    [SetUp] public void SaveHook() { savedHook = Item.UgcIconOnDisk; Item.UgcIconOnDisk = null; }
    [TearDown] public void RestoreHook() => Item.UgcIconOnDisk = savedHook;

    static ItemData TopData()
    {
        var env = new XElement("environment",
            new XElement("property", new XAttribute("type", 1), new XAttribute("slotIcon", DataIcon)),
            new XElement("slots", new XElement("slot", new XAttribute("name", "CL"))));
        return ItemData.Load(11400607, env);
    }

    static Item UgcTop(UgcLook look, bool hasUgc = true)
    {
        var it = Item.Create(TopData(), 1);
        it.Record = new EquipItem { Id = 11400607, Uid = 900, HasUgc = hasUgc, Ugc = look };
        return it;
    }

    static UgcLook Look(string url, byte flag30 = 1, long uid = 48, byte state = 0) =>
        new() { Uid = uid, Url = url, Flag30 = flag30, State = state };

    [Test]
    public void UgcLookWithFlagShowsTheDesignIconPath()
    {
        Assert.That(UgcTop(Look(ItemUrl)).GetIconPath(null), Is.EqualTo(ItemLocal));
        Assert.That(UgcTop(Look("blueprint/ms2/01/900/900.png")).GetIconPath(null),
            Is.EqualTo("./Custom/Download/Blueprint/ms201_900_900_icon.png"));
        Assert.That(UgcTop(Look("itemicon/ms2/01/11400607/48.png")).GetIconPath(null), Is.EqualTo(ItemLocal));
        // GetLocalPath of a look with no url or an unknown one is "" (the client then draws no icon).
        Assert.That(UgcTop(Look("")).GetIconPath(null), Is.EqualTo(""));
        Assert.That(UgcTop(Look("other/ms2/01/1/1.m2u")).GetIconPath(null), Is.EqualTo(""));
    }

    [Test]
    public void TemplateLookAndNoLookKeepTheDataIcon()
    {
        Assert.That(UgcTop(Look(ItemUrl, flag30: 0)).GetIconPath(null), Is.EqualTo(DataIcon), "m_n30 0");
        Assert.That(UgcTop(Look(ItemUrl, uid: 1)).GetIconPath(null), Is.EqualTo(DataIcon), "uid 1");
        Assert.That(UgcTop(Look(ItemUrl, state: 1)).GetIconPath(null), Is.EqualTo(DataIcon), "state 1");
        Assert.That(UgcTop(Look(ItemUrl), hasUgc: false).GetIconPath(null), Is.EqualTo(DataIcon), "no ugc block");
        Assert.That(UgcTop(null).GetIconPath(null), Is.EqualTo(DataIcon), "null look");
        Assert.That(Item.Create(TopData(), 1).GetIconPath(null), Is.EqualTo(DataIcon), "no record");
        // m_n30 2 still answers by the look (FUN_1406320e0 is m_n30 != 0).
        Assert.That(UgcTop(Look(ItemUrl, flag30: 2)).GetIconPath(null), Is.EqualTo(ItemLocal));
    }

    [Test]
    public void UgcLookAnswersBeforeTheGem()
    {
        var it = UgcTop(Look(ItemUrl));
        it.Record.GemType = 11;
        it.Record.GemPetId = 12345;
        Assert.That(it.GetIconPath(null), Is.EqualTo(ItemLocal));
    }

    [Test]
    public void PendingDownloadShowsTheDataIconUntilTheFileIsIn()
    {
        bool onDisk = false;
        var asked = new List<UgcLook>();
        Item.UgcIconOnDisk = l => { asked.Add(l); return onDisk; };
        var it = UgcTop(Look(ItemUrl));
        Assert.That(it.GetIconPath(null), Is.EqualTo(DataIcon));
        onDisk = true;
        Assert.That(it.GetIconPath(null), Is.EqualTo(ItemLocal));
        Assert.That(asked, Has.Count.EqualTo(2));
        Assert.That(asked[0], Is.SameAs(it.Record.Ugc));
        // Template and no-path looks never ask the hook.
        asked.Clear();
        UgcTop(Look(ItemUrl, uid: 1)).GetIconPath(null);
        UgcTop(Look(ItemUrl, state: 1)).GetIconPath(null);
        UgcTop(Look("")).GetIconPath(null);
        UgcTop(Look(ItemUrl, flag30: 0)).GetIconPath(null);
        Assert.That(asked, Is.Empty);
    }

    [Test]
    public void IconOfGivesKindAndKeyOfTheLocalPath()
    {
        Assert.That(UgcProductIcons.IconOf(Look(ItemUrl)), Is.EqualTo((UgcProductIcons.ItemIconKind, "itemicon/ms2/01/11400607/48.png")));
        Assert.That(UgcProductIcons.IconOf(Look("blueprint/ms2/01/900/900.png")),
            Is.EqualTo((UgcProductIcons.BlueprintIconKind, "blueprint/ms2/01/900/900_icon.png")));
        Assert.That(UgcProductIcons.IconOf(Look(ItemUrl, flag30: 0)), Is.EqualTo((0, "")));
        Assert.That(UgcProductIcons.IconOf(Look("")), Is.EqualTo((0, "")));
        Assert.That(UgcProductIcons.IconOf(Look("other/ms2/01/1/1.m2u")), Is.EqualTo((0, "")));
        Assert.That(UgcProductIcons.IconOf(null), Is.EqualTo((0, "")));
        // The key's file is the one LocalPath names.
        var (kind, key) = UgcProductIcons.IconOf(Look(ItemUrl));
        Assert.That(UgcProductIcons.MoviePath(kind, ProfileImages.FileName(key)), Is.EqualTo(ItemLocal));
    }

    [Test]
    public void OnDiskQueuesOneDownloadAndAnswersOnceTheFileIsThere()
    {
        var cached = new HashSet<(int, string)>();
        var started = new List<(int Kind, string Key)>();
        var icons = new UgcProductIcons { Host = "http://ugc.example", Exists = (k, f) => cached.Contains((k, f)) };
        icons.DownloadRequested += (k, key, _, _) => started.Add((k, key));

        var look = Look(ItemUrl);
        Assert.That(icons.OnDisk(look), Is.False);
        Assert.That(icons.OnDisk(look), Is.False, "redraw while pending");
        Assert.That(started, Is.EqualTo(new[] { (UgcProductIcons.ItemIconKind, "itemicon/ms2/01/11400607/48.png") }));

        cached.Add((UgcProductIcons.ItemIconKind, "ms201_11400607_48.png"));
        Assert.That(icons.OnDisk(look), Is.True);
        Assert.That(started, Has.Count.EqualTo(1));

        // DownloadItemIcon only downloads for m_n30 1; no path, no download.
        Assert.That(icons.OnDisk(Look("item/ms2/01/11400607/49.m2u", flag30: 2)), Is.False);
        Assert.That(icons.OnDisk(Look("")), Is.False);
        Assert.That(icons.OnDisk(Look(ItemUrl, flag30: 0)), Is.False);
        Assert.That(started, Has.Count.EqualTo(1));

        // Through the item hook: pending then the design.
        cached.Clear();
        Item.UgcIconOnDisk = icons.OnDisk;
        var it = UgcTop(Look("item/ms2/01/11400607/50.m2u"));
        Assert.That(it.GetIconPath(null), Is.EqualTo(DataIcon));
        Assert.That(started, Has.Count.EqualTo(2));
        cached.Add((UgcProductIcons.ItemIconKind, "ms201_11400607_50.png"));
        Assert.That(it.GetIconPath(null), Is.EqualTo("./Custom/Download/Icon/ms201_11400607_50.png"));
    }

    /// <summary>The own worn gear and outfit are read with the own field entry, each through CItem::ReadFromStream, which asks a
    /// design's icon (item.cpp:2672-2686): every worn design is asked at load, a template look and a plain item ask nothing.</summary>
    [Test]
    public void TheWornGearAndOutfitAskTheirDesignIconsAtLoad()
    {
        var started = new List<string>();
        var icons = new UgcProductIcons { Host = "http://ugc.example" };
        icons.DownloadRequested += (_, key, _, _) => started.Add(key);
        var me = new MyCharacter();
        me.ReplaceWorn(
            new[]
            {
                new EquipItem { Id = 11400607, Uid = 901, HasUgc = true, Ugc = Look(ItemUrl) },
                new EquipItem { Id = 11400607, Uid = 902, HasUgc = true, Ugc = Look("item/ms2/01/11400607/1.m2u", uid: 1) },
                new EquipItem { Id = 15000001, Uid = 903 },
            },
            new[]
            {
                new EquipItem { Id = 11400607, Uid = 904, HasUgc = true, Ugc = Look("item/ms2/01/11400607/60.m2u", uid: 60) },
                new EquipItem { Id = 11400607, Uid = 905, HasUgc = true, Ugc = Look("item/ms2/01/11400607/61.m2u", uid: 61, state: 1) },
            });
        icons.AskWorn(me);
        Assert.That(started, Is.EqualTo(new[] { "itemicon/ms2/01/11400607/48.png", "itemicon/ms2/01/11400607/60.png" }));
        icons.AskWorn(me);
        Assert.That(started, Has.Count.EqualTo(2), "asked again while pending");
        icons.AskWorn(null);
    }

    [Test]
    public void ClearDropsThePendingDownloadSoTheNextSessionAsksAgain()
    {
        var started = new List<string>();
        var icons = new UgcProductIcons { Host = "http://ugc.example" };
        icons.DownloadRequested += (_, key, _, _) => started.Add(key);
        var look = Look(ItemUrl);
        Assert.That(icons.OnDisk(look), Is.False);
        icons.Clear();
        Assert.That(icons.InFlightCount + icons.QueuedCount, Is.Zero);
        Assert.That(icons.OnDisk(look), Is.False);
        Assert.That(started, Has.Count.EqualTo(2));
    }

    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static PackSet Packs() => packs ??= TestData.Packs(DataSets.Dir());

    /// <summary>
    /// Whole list: every designable equip item of the data (IsEquip with a &lt;ucc mesh&gt;, HasCubeTextureMesh, the items
    /// CItem::ReadFromStream downloads the look and icon of) through each icon a slot shows: the bag cell and the equip window
    /// slot (ItemSlot.Build with InventoryController.SlotFlags and the equip flags 0x4d, SetIconPathString), the tooltip
    /// (ItemTooltip.Fill, SetItemIconPath) and the quick slot (SlotWorld.ItemIcon, Item.GetIconPath of the record). Each one
    /// shows the design's local icon once on disk, the item data's icon while it downloads, and the data icon for a template.
    /// </summary>
    [Test]
    [GameData]
    public void EveryDesignableEquipItemShowsTheDesignIconInEverySlot()
    {
        var p = Packs();
        var model = new UiModel(GameTables.Shared(p, "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(p, f), HasLocalPlayer = true };
        var tables = model.Tables;
        var ids = EmotionCastTests.ItemIds(p).Distinct().Where(id => tables.Items.Get(id) is { IsEquip: true, HasCubeTextureMesh: true }).Order().ToList();
        Assert.That(ids.Count, Is.GreaterThanOrEqualTo(20), "designable equip items in the data");
        bool onDisk = true;
        Item.UgcIconOnDisk = _ => onDisk;
        var perSlot = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var bad = new List<string>();
        long uid = 5000;
        foreach (int id in ids)
        {
            var d = tables.Items.Get(id);
            string label = d.FirstSlot.Length > 0 ? d.FirstSlot : "type " + (id / 100000).ToString(System.Globalization.CultureInfo.InvariantCulture);   // GMS2 rows: no slot here
            perSlot[label] = perSlot.GetValueOrDefault(label) + 1;
            string want = $"./Custom/Download/Icon/ms201_{id}_{uid + 1}.png";
            var rec = new EquipItem { Id = id, Uid = ++uid, Rarity = 1, Amount = 1, HasUgc = true,
                Ugc = new UgcLook { Uid = uid, Url = $"item/ms2/01/{id}/{uid}.m2u", Flag30 = 1, ItemName = "design" } };
            var item = InventoryController.ToItem(rec, tables.Items);
            if (item == null) { bad.Add($"{id}: no item"); continue; }
            string[] Shown()
            {
                var bag = new List<(string, object)>();
                var equip = new List<(string, object)>();
                ItemSlot.Build(bag, item, true, InventoryController.SlotFlags, model, model.ItemSlotSources);
                ItemSlot.Build(equip, item, true, 0x4d, model, model.ItemSlotSources);
                var tip = new ItemTooltip(model, 0x80);
                tip.Fill(item);
                return new[]
                {
                    (string)bag.Find(e => e.Item1 == "iconPath").Item2, (string)equip.Find(e => e.Item1 == "iconPath").Item2,
                    tip.Data.TryGetValue("iconPath", out var t) ? (string)t : null, Item.GetIconPath(rec, d, tables),
                };
            }
            onDisk = true;
            if (Shown() is var on && on.Any(s => s != want)) bad.Add($"{id} on disk: {string.Join(" | ", on)}");
            onDisk = false;
            if (Shown() is var pending && pending.Any(s => s != d.IconPath)) bad.Add($"{id} pending: {string.Join(" | ", pending)}");
            onDisk = true;
            rec.Ugc.State = 1;
            if (Shown() is var tmpl && tmpl.Any(s => s != d.IconPath)) bad.Add($"{id} template: {string.Join(" | ", tmpl)}");
        }
        TestContext.Out.WriteLine($"ugc icon: {ids.Count} designable equip items: {string.Join(" ", perSlot.Select(kv => kv.Key + " " + kv.Value))}");
        Assert.That(bad, Is.Empty, $"{bad.Count} of {ids.Count} items show the wrong icon");
    }
}
