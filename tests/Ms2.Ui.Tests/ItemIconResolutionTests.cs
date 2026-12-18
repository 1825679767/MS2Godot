using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Net.Packets;
using Ms2.Ui.ChatEmoticons;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Item icon resolution across KMS and GMS2 data:
/// KMS CItemData::GetIconPath (@0x14053fdd0, itemdata.cpp:2070) reads property@slotIcon (itemdatastruct.cpp:1131) and
/// WriteItemInfo (@0x140f324f0, unit_140f32290_charactercustomizepayloadwriters.cpp:136) calls GetIconPath().
/// GMS2 ItemProperty::Load (@0x140351960) reads slotIcon (+0x48, @0x140351b42) and slotIconCustom (+0x50, @0x140351b55);
/// the GMS2 item slot writer (@0x14052d170, branch @0x14052d2ad -> @0x140343b10) picks slotIconCustom when property@type == 1
/// and first slot is HR/FD/FA/empty, while WriteItemInfo (@0x1408415e0, @0x1408416b3) always reads slotIconCustom.
/// </summary>
[DataFixture]
public class ItemIconResolutionTests
{
    static XElement MakeItemEnv(int type, string slot, string slotIcon, string slotIconCustom = null)
    {
        var prop = new XElement("property", new XAttribute("type", type));
        if (slotIcon != null) prop.Add(new XAttribute("slotIcon", slotIcon));
        if (slotIconCustom != null) prop.Add(new XAttribute("slotIconCustom", slotIconCustom));
        var env = new XElement("environment", prop);
        if (slot != null) env.Add(new XElement("slots", new XElement("slot", new XAttribute("name", slot))));
        return env;
    }

    [Test]
    public void SyntheticCustomizeOutfitAndRegularItemsFollowClientRules()
    {
        // GMS2 customize hair (type 1, slot HR): slotIcon="icon0.png", real slotIconCustom
        var hair = ItemData.Load(10200140, MakeItemEnv(1, "HR", "icon0.png", "./Data/Resource/Image/item/icon/customize/10200140.png"));
        hair.FillGms2File();
        Assert.That(hair.IconPath, Is.EqualTo("./Data/Resource/Image/item/icon/customize/10200140.png"));

        // GMS2 starter outfit (type 1, slot CL): general IconPath keeps slotIcon per @0x14052d170 -> @0x140343b10
        var top = ItemData.Load(11400001, MakeItemEnv(1, "CL", "./Data/Resource/Image/item/icon/11400001.png", "./Data/Resource/Image/item/icon/Customize/11400001.png"));
        top.FillGms2File();
        Assert.That(top.IconPath, Is.EqualTo("./Data/Resource/Image/item/icon/11400001.png"));

        // GMS2 regular item: real slotIcon, placeholder slotIconCustom="icon0.png"
        var sword = ItemData.Load(13200028, MakeItemEnv(1, "RH", "./Data/Resource/Image/item/icon/13200028.png", "icon0.png"));
        sword.FillGms2File();
        Assert.That(sword.IconPath, Is.EqualTo("./Data/Resource/Image/item/icon/13200028.png"));

        // KMS item (no slotIconCustom): empty slotIcon falls back to id; non-dot wraps into item/icon/{0}.png
        var kmsEmpty = ItemData.Load(20000001, MakeItemEnv(2, "", ""));
        Assert.That(kmsEmpty.IconPath, Is.EqualTo("./Data/Resource/Image/item/icon/20000001.png"));

        var kmsNamed = ItemData.Load(20000002, MakeItemEnv(2, "", "20000001"));
        Assert.That(kmsNamed.IconPath, Is.EqualTo("./Data/Resource/Image/item/icon/20000001.png"));
    }

    /// <summary>
    /// KMS data never reads slotIconCustom (the KMS client parses it and nothing consumes it): a KMS hair item that carries a
    /// real slotIconCustom still resolves from slotIcon in general slots and in the WriteItemInfo path, while the same
    /// attributes on a GMS2 item file resolve from slotIconCustom.
    /// </summary>
    [Test]
    public void CustomIconIsGatedByTheGms2ItemFileNotByTheAttributes()
    {
        var env = () => MakeItemEnv(1, "HR", "hair/10200140.png", "custom/10200140.png");
        var kms = ItemData.Load(10200140, env());
        Assert.That(kms.IsCustomizeIconItem, Is.False);
        Assert.That(kms.IconPath, Is.EqualTo(ItemIcon.Path(10200140, "hair/10200140.png")));
        Assert.That(kms.CustomIconPath, Is.EqualTo(kms.IconPath));

        var gms2 = ItemData.Load(10200140, env());
        gms2.FillGms2File();
        Assert.That(gms2.IsCustomizeIconItem, Is.True);
        Assert.That(gms2.IconPath, Is.EqualTo(ItemIcon.Path(10200140, "custom/10200140.png")));
        Assert.That(gms2.CustomIconPath, Is.EqualTo(gms2.IconPath));
    }

    /// <summary>
    /// Package rows (ASObj::FUN_1409c5bd0, GMS2 @0x14052d170 branch @0x14052d2ad): a customize item's row gets itemSkin 0 (it
    /// draws the custom icon), any other skin item keeps the skin badge.
    /// </summary>
    [Test]
    [GameData("gms2")]
    public void Gms2PackageRowOfACustomizeItemHasNoSkinBadge()
    {
        using var packs = new PackSet(DataSets.Dir());
        var tables = new GameTables(packs);
        var model = new UiModel(tables);
        var hair = tables.Items.Get(10200001);
        Assume.That(hair is { HasSkinType: true, IsCustomizeIconItem: true }, "GMS2 hair 10200001 is a customize item with a skin type");
        var top = tables.Items.Get(11400021);
        Assume.That(top is { HasSkinType: true, IsCustomizeIconItem: false }, "a skin item that is no customize item");

        var product = new Ms2.Net.Packets.MeratPremiumProduct { Type = 3 };
        product.LimitProducts.Add(new Ms2.Net.Packets.MeratPremiumProduct { ItemId = 10200001, Quantity = 1, Grade = 1 });
        product.LimitProducts.Add(new Ms2.Net.Packets.MeratPremiumProduct { ItemId = 11400021, Quantity = 1, Grade = 1 });
        var tip = new ItemTooltip(model, 0x20);
        Assert.That(tip.FillLimitedBundle(product, false), Is.True);
        var rows = ((List<object>)tip.Data["itemPackageList"]).Cast<Dictionary<string, object>>().ToList();
        Assert.That(rows, Has.Count.EqualTo(2));
        Assert.That(rows[0]["itemSkin"], Is.EqualTo(false));
        Assert.That(rows[0]["iconPath"], Is.EqualTo(hair.CustomIconPath));
        Assert.That(rows[1]["itemSkin"], Is.EqualTo(true));
    }

    /// <summary>
    /// GMS2 customize hair (10200140), starter outfit (11400001) and regular weapon (13200028) resolve to their
    /// client icon paths across ItemData, Item, ItemSlot, ItemTooltip, CreateLook and ItemColoringPayload.BuildBeautyItemInfo.
    /// Companion KMS test: <see cref="KmsCustomizeAndRegularItemsKeepSlotIcon"/>.
    /// </summary>
    [Test]
    [GameData("gms2")]
    public void Gms2CustomizeOutfitAndRegularItemsResolveExpectedIcons()
    {
        using var packs = new PackSet(DataSets.Dir());
        var tables = new GameTables(packs);
        var model = new UiModel(tables);
        var images = new HashSet<string>(packs.List("Resource/Image").Select(e => e.Replace('\\', '/')), StringComparer.OrdinalIgnoreCase);

        bool ImageExists(string path) =>
            !string.IsNullOrEmpty(path) &&
            ChatEmoticonTable.ResourceImageEntry(path) is { Length: > 0 } rel &&
            images.Contains(rel.Replace('\\', '/'));

        // Customize hair: slotIcon="icon0.png", slotIconCustom="./Data/Resource/Image/item/icon/customize/10200140.png"
        var hair = tables.Items.Get(10200140);
        Assert.That(hair, Is.Not.Null);
        Assert.That(hair.SlotIcon, Is.EqualTo("icon0.png"));
        Assert.That(hair.IconPath, Is.EqualTo("./Data/Resource/Image/item/icon/customize/10200140.png"));
        Assert.That(ImageExists(hair.IconPath), Is.True, "GMS2 hair customize icon exists in Resource/Image");

        var beautyFields = ItemColoringPayload.BuildBeautyItemInfo(tables, 10200140);
        Assert.That(beautyFields, Is.Not.Null);
        Assert.That((string)beautyFields.First(f => f.Name == "iconpath").Value,
            Is.EqualTo("./Data/Resource/Image/item/icon/customize/10200140.png"));

        var hairItem = Item.Create(hair, 1);
        Assert.That(hairItem.GetIconPath(tables), Is.EqualTo(hair.IconPath));
        var hairTip = new ItemTooltip(model, 0x20);
        Assert.That(hairTip.Fill(hairItem), Is.True);
        Assert.That(hairTip.Data["iconPath"], Is.EqualTo(hair.IconPath));
        var hairById = new ItemTooltip(model, 0x20);
        Assert.That(hairById.FillById(10200140, hair.Rank), Is.True);
        Assert.That(hairById.Data["iconPath"], Is.EqualTo(hair.IconPath));
        var hairSlot = new List<(string Name, object Value)>();
        Assert.That(ItemSlot.Build(hairSlot, hairItem, false, 1, model), Is.True);
        Assert.That(hairSlot.First(f => f.Name == "iconPath").Value, Is.EqualTo(hair.IconPath));

        // Starter outfit (slot CL): regular slots keep slotIcon; WriteItemInfo uses slotIconCustom
        var top = tables.Items.Get(11400001);
        Assert.That(top, Is.Not.Null);
        Assert.That(top.IconPath, Is.EqualTo("./Data/Resource/Image/item/icon/11400001.png"));
        Assert.That(ImageExists(top.IconPath), Is.True);
        var topBeauty = ItemColoringPayload.BuildBeautyItemInfo(tables, 11400001);
        string topCustom = (string)topBeauty.First(f => f.Name == "iconpath").Value;
        Assert.That(topCustom, Is.EqualTo("./Data/Resource/Image/item/icon/Customize/11400001.png"));
        Assert.That(ImageExists(topCustom), Is.True);

        // Regular weapon: slotIconCustom="icon0.png", keeps slotIcon everywhere
        var sword = tables.Items.Get(13200028);
        Assert.That(sword, Is.Not.Null);
        Assert.That(sword.IconPath, Is.EqualTo(sword.SlotIcon));
        Assert.That(ImageExists(sword.IconPath), Is.True);

        // Character create look (WriteItemInfo @0x1408415e0)
        var createLook = new Ms2Godot.Ui.Create.CreateLook(packs, Ms2Godot.Look.ColorPalettes.Of(packs), "en");
        Assert.That(createLook.IconPath(10200140), Is.EqualTo("./Data/Resource/Image/item/icon/customize/10200140.png"));
        Assert.That(createLook.IconPath(11400001), Is.EqualTo("./Data/Resource/Image/item/icon/Customize/11400001.png"));
        Assert.That(createLook.IconPath(13200028), Is.EqualTo(sword.SlotIcon));
    }

    /// <summary>
    /// Companion KMS test for <see cref="Gms2CustomizeOutfitAndRegularItemsResolveExpectedIcons"/>: KMS hair and regular items
    /// resolve identically to raw CItemData::GetIconPath (property@slotIcon only).
    /// </summary>
    [Test]
    [GameData("kms")]
    public void KmsCustomizeAndRegularItemsKeepSlotIcon()
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the KMS slot icon paths (GMS2 customize items have their own icon files)");
        using var packs = new PackSet(DataSets.Dir());
        var tables = new GameTables(packs);
        var images = new HashSet<string>(packs.List("Resource/Image").Select(e => e.Replace('\\', '/')), StringComparer.OrdinalIgnoreCase);

        bool ImageExists(string path) =>
            !string.IsNullOrEmpty(path) &&
            ChatEmoticonTable.ResourceImageEntry(path) is { Length: > 0 } rel &&
            images.Contains(rel.Replace('\\', '/'));

        var hair = tables.Items.Get(10200001);
        Assert.That(hair, Is.Not.Null);
        Assert.That(hair.IconPath, Is.EqualTo(ItemIcon.Path(10200001, hair.SlotIcon)));
        Assert.That(ImageExists(hair.IconPath), Is.True);

        var beautyFields = ItemColoringPayload.BuildBeautyItemInfo(tables, 10200001);
        Assert.That(beautyFields, Is.Not.Null);
        Assert.That((string)beautyFields.First(f => f.Name == "iconpath").Value, Is.EqualTo(hair.IconPath));
    }

    /// <summary>
    /// Whole-list sweep of every item on both data sets: verifies that every resolved icon path matches the client rule,
    /// KMS results are 100% unchanged from raw property@slotIcon, and GMS2 customize items resolve from slotIconCustom with
    /// zero unresolved "icon0.png" paths when a real slotIconCustom exists.
    /// </summary>
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void WholeListItemIconSweep(string env)
    {
        using var packs = new PackSet(DataSets.DirOf(env));
        var tables = new GameTables(packs);
        var images = new HashSet<string>(packs.List("Resource/Image").Select(e => e.Replace('\\', '/')), StringComparer.OrdinalIgnoreCase);

        bool ImageExists(string path) =>
            !string.IsNullOrEmpty(path) &&
            ChatEmoticonTable.ResourceImageEntry(path) is { Length: > 0 } rel &&
            images.Contains(rel.Replace('\\', '/'));

        var xmlList = packs.List("Xml").ToList();
        bool isKms = xmlList.Any(x => x.StartsWith("itemdata/", StringComparison.Ordinal));
        var rows = new List<(int Id, string RawCustom)>();

        if (isKms)
        {
            foreach (var entry in xmlList)
            {
                if (!entry.StartsWith("itemdata/", StringComparison.Ordinal) || !entry.EndsWith(".xml", StringComparison.Ordinal)) continue;
                var stem = entry.AsSpan(9, entry.Length - 13);
                if (stem.Length != 3 || !int.TryParse(stem, NumberStyles.None, CultureInfo.InvariantCulture, out _)) continue;
                using var r = XmlRows.Open(packs.Read("Xml", entry));
                r.MoveToContent();
                if (r.IsEmptyElement) continue;
                r.Read();
                while (r.NodeType != System.Xml.XmlNodeType.EndElement && !r.EOF)
                {
                    if (r.NodeType != System.Xml.XmlNodeType.Element) { r.Read(); continue; }
                    if (r.LocalName != "item") { r.Skip(); continue; }
                    var el = (XElement)XNode.ReadFrom(r);
                    if (int.TryParse((string)el.Attribute("id"), out int id) &&
                        FeatureElements.SelectEnvironment(packs, el) is { } picked)
                        rows.Add((id, (string)picked.Element("property")?.Attribute("slotIconCustom") ?? ""));
                }
            }
        }
        else
        {
            foreach (var entry in xmlList)
            {
                if (!entry.StartsWith("item/", StringComparison.Ordinal) || !entry.EndsWith(".xml", StringComparison.Ordinal)) continue;
                int slash = entry.LastIndexOf('/');
                var stem = entry.AsSpan(slash + 1, entry.Length - slash - 5);
                if (!int.TryParse(stem, NumberStyles.None, CultureInfo.InvariantCulture, out int id)) continue;
                var doc = PackXml.Parse(packs.Read("Xml", entry));
                if (doc.Root != null && FeatureElements.SelectEnvironment(packs, doc.Root) is { } picked)
                    rows.Add((id, (string)picked.Element("property")?.Attribute("slotIconCustom") ?? ""));
            }
        }

        int total = 0, missing = 0, customizeFixed = 0, customizeMissing = 0, customOnlyExist = 0, kmsChanged = 0;
        var seen = new HashSet<int>();
        var brokenCustomize = new List<int>();
        var brokenBeauty = new List<int>();

        foreach (var (id, rawCustom) in rows)
        {
            if (!seen.Add(id)) continue;
            var d = tables.Items.Get(id);
            if (d == null) continue;
            total++;

            string rawSlotPath = ItemIcon.Path(id, d.SlotIcon);
            bool hasCustom = rawCustom.Length > 0 && !string.Equals(rawCustom, "icon0.png", StringComparison.OrdinalIgnoreCase);
            bool isCustomize = d.Type == 1 && d.FirstSlot is "HR" or "FD" or "FA" or "";

            if (isKms)
            {
                if (d.IconPath != rawSlotPath) kmsChanged++;
                if (isCustomize)
                {
                    var beauty = ItemColoringPayload.BuildBeautyItemInfo(tables, id);
                    if (beauty == null || (string)beauty.First(f => f.Name == "iconpath").Value != rawSlotPath)
                        kmsChanged++;
                }
            }
            else if (isCustomize && hasCustom)
            {
                if (d.IconPath != rawCustom) brokenCustomize.Add(id);
                if (ImageExists(d.IconPath)) customizeFixed++; else customizeMissing++;
                var beauty = ItemColoringPayload.BuildBeautyItemInfo(tables, id);
                if (beauty == null || (string)beauty.First(f => f.Name == "iconpath").Value != rawCustom)
                    brokenBeauty.Add(id);
            }
            else if (!isCustomize && hasCustom)
            {
                Assert.That(d.IconPath, Is.EqualTo(rawSlotPath), $"non-customize item {id} must keep slotIcon for general slots");
                var beauty = ItemColoringPayload.BuildBeautyItemInfo(tables, id);
                string beautyIcon = beauty != null ? (string)beauty.First(f => f.Name == "iconpath").Value : "";
                if (beautyIcon != rawCustom) brokenBeauty.Add(id);
                if (ImageExists(beautyIcon)) customOnlyExist++;
            }

            if (!ImageExists(d.IconPath)) missing++;
        }

        TestContext.Out.WriteLine($"{env}: total={total}, missing={missing}, customizeFixed={customizeFixed}, customizeMissing={customizeMissing}, customOutfitExist={customOnlyExist}, kmsChanged={kmsChanged}");
        Assert.That(total, Is.GreaterThan(30000));
        Assert.That(brokenCustomize, Is.Empty);
        Assert.That(brokenBeauty, Is.Empty);
        if (isKms)
        {
            Assert.That(kmsChanged, Is.EqualTo(0), "KMS item icon paths must not change");
        }
        else
        {
            Assert.That(customizeFixed, Is.EqualTo(645), "645 of 677 GMS2 customize items resolve to existing icons");
            Assert.That(customOnlyExist, Is.EqualTo(140), "all 140 GMS2 starter outfit WriteItemInfo icons exist");
            Assert.That(missing, Is.EqualTo(747), "GMS2 misses drop from 1418 to 773 (712 missing explicit + 32 missing customize + 29 icon0.png without custom), then to 747: 26 of the 29 placeholder rows fall back to item/icon/{id}.png, which the pack ships");
        }
    }

    /// <summary>
    /// GMS2 item rows that name no icon carry slotIcon="icon0.png" (the ItemProperty constructor's default, @0x1403516a0): that is
    /// "no icon", so the path falls back to item/icon/{id}.png instead of naming item/icon/icon0.png.png. A KMS row keeps the
    /// client's rule (the value is a file name there).
    /// </summary>
    [Test]
    public void Gms2PlaceholderSlotIconFallsBackToTheItemId()
    {
        var ring = ItemData.Load(10500001, MakeItemEnv(1, "ER", "icon0.png", "icon0.png"));
        ring.FillGms2File();
        Assert.That(ring.IconPath, Is.EqualTo("./Data/Resource/Image/item/icon/10500001.png"));
        Assert.That(ring.CustomIconPath, Is.EqualTo(ring.IconPath));

        var noSlot = ItemData.Load(10500002, MakeItemEnv(1, null, "ICON0.PNG"));
        noSlot.FillGms2File();
        Assert.That(noSlot.IconPath, Is.EqualTo("./Data/Resource/Image/item/icon/10500002.png"));

        var kms = ItemData.Load(10500001, MakeItemEnv(1, "ER", "icon0.png"));
        Assert.That(kms.IconPath, Is.EqualTo("./Data/Resource/Image/item/icon/icon0.png.png"));
    }

    /// <summary>
    /// Whole list: every item of the data set (itemdata files and per-item files) through ItemData.IconPath. No path names the
    /// placeholder; the paths missing from the Image pack are all rows whose named file the data does not ship. Counts go to
    /// the test output; before the fix GMS2 had 29 placeholder paths (27 with an {id}.png in the pack).
    /// </summary>
    [Test]
    [GameData]
    public void NoItemIconNamesThePlaceholderFile()
    {
        using var packs = new PackSet(DataSets.Dir());
        var table = new ItemDataTable(packs);
        var files = packs.List("Xml").Where(n => n.StartsWith("itemdata/") && n.EndsWith(".xml")).Select(n => int.Parse(n.AsSpan(9, n.Length - 13))).ToList();
        var ids = files.SelectMany(f => Enumerable.Range(f * 100000, 100000)).Concat(ItemDataTable.PerItemIndex(packs.List("Xml")).Keys).Distinct();
        const string root = "./Data/Resource/Image/";
        bool Has(string path)
        {
            var entry = path.StartsWith(root) ? path[root.Length..] : path;
            return packs.Exists("Resource/Image", entry) || packs.FindByFileName("Resource/Image", System.IO.Path.GetFileName(entry)) != null;
        }
        int total = 0, missing = 0;
        var placeholder = new List<int>();
        var missingByDir = new SortedDictionary<string, int>();
        foreach (var id in ids)
        {
            if (table.Get(id) is not { } d) continue;
            total++;
            var path = d.IconPath;
            if (path.EndsWith("/icon0.png.png", StringComparison.OrdinalIgnoreCase) || path.EndsWith("/icon0.png", StringComparison.OrdinalIgnoreCase)) placeholder.Add(id);
            if (Has(path)) continue;
            missing++;
            var dir = System.IO.Path.GetDirectoryName(path.Replace('\\', '/'));
            missingByDir[dir] = missingByDir.GetValueOrDefault(dir) + 1;
        }
        TestContext.Out.WriteLine($"item icons {DataSets.Name}: items {total}, placeholder paths {placeholder.Count}, missing from the Image pack {missing} (file not shipped): "
            + string.Join(", ", missingByDir.Select(k => $"{k.Key}={k.Value}")));
        Assert.That(placeholder, Is.Empty, "items whose icon path names the placeholder file");
    }
}
