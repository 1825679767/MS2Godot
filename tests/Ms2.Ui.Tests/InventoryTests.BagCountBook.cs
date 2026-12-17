using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class InventoryTests
{
    // The per frame bag readers (the quick slot item key, the rps ticket, the guide item condition) read the live item book through
    // the ItemBook overloads: the book's struct enumerator, so a call allocates nothing. The same read over book.All as an
    // IEnumerable boxes the enumerator (40 B per call).

    static long AllocatedBy(Action call)
    {
        for (int i = 0; i < 4; i++) call();                       // warm up: JIT, caches
        return Alloc.Least(() => { for (int i = 0; i < 100; i++) call(); }) / 100;
    }

    [Test]
    [GameData]
    public void TheItemBookCountsAllocateNothingAndCountTheSame()
    {
        Packs();
        var table = NewModel().Tables.Items;
        int id = PlainItemId(table);
        var (_, book) = BagOf(7,
            new EquipItem { Id = id, Uid = 72, InventorySlot = 0, Amount = 2, Rarity = 1, ExpiryTime = Now - 10 },
            new EquipItem { Id = id, Uid = 71, InventorySlot = 1, Amount = 3, Rarity = 1 },
            new EquipItem { Id = id, Uid = 73, InventorySlot = 2, Amount = 4, Rarity = 2 });
        Assert.That(InventoryCount.ById(book, table, id, 0, Me, Now), Is.EqualTo(InventoryCount.ById(book.All, table, id, 0, Me, Now)).And.EqualTo(7));
        Assert.That(InventoryCount.ById(book, table, id, 2, Me, Now), Is.EqualTo(4));
        Assert.That(AllocatedBy(() => InventoryCount.ById(book, table, id, 0, Me, Now)), Is.EqualTo(0), "ById over the item book");

        var tags = TagTable(out int tag, out int key);
        var (_, tagged) = BagOf(key / 10000000,
            new EquipItem { Id = key, Uid = 62, InventorySlot = 0, Amount = 2, Rarity = 1, ExpiryTime = Now - 10 },
            new EquipItem { Id = key, Uid = 61, InventorySlot = 1, Amount = 3, Rarity = 1 });
        Assert.That(InventoryCount.ByTag(tagged, tags, tag, 0, Me, Now), Is.EqualTo(3));
        Assert.That(AllocatedBy(() => InventoryCount.ByTag(tagged, tags, tag, 0, Me, Now)), Is.EqualTo(0), "ByTag over the item book");
    }

    /// <summary>FUN_140a5e5c0 (inventory.cpp:671): the first item of the id and exactly the rarity that the character can use.</summary>
    [Test]
    [GameData]
    public void TheFirstItemOfAnIdAndRaritySkipsOneTheCharacterCannotUse()
    {
        Packs();
        var table = NewModel().Tables.Items;
        int id = PlainItemId(table);
        var (_, book) = BagOf(7,
            new EquipItem { Id = id, Uid = 81, InventorySlot = 0, Amount = 9, Rarity = 1, ExpiryTime = Now - 10 },
            new EquipItem { Id = id, Uid = 82, InventorySlot = 1, Amount = 8, Rarity = 1, Transfer = new ItemTransfer { HasBinding = true, BindingId = Other } },
            new EquipItem { Id = id, Uid = 83, InventorySlot = 2, Amount = 7, Rarity = 2 },
            new EquipItem { Id = id, Uid = 84, InventorySlot = 3, Amount = 6, Rarity = 1 });
        Assert.That(InventoryCount.FirstByIdAndRarity(book, table, id, 1, Me, Now)?.Uid, Is.EqualTo(84L), "expired and other-bound skipped");
        Assert.That(InventoryCount.FirstByIdAndRarity(book, table, id, 2, Me, Now)?.Uid, Is.EqualTo(83L), "exactly the rarity");
        Assert.That(InventoryCount.FirstByIdAndRarity(book, table, id, 3, Me, Now), Is.Null);
        Assert.That(InventoryCount.FirstByIdAndRarity(book, table, 0, 1, Me, Now), Is.Null);
    }

    [Test]
    [GameData]
    public void CanUseEnforcesPcBangVipWeddingScoreAndSkinLayerChecks()
    {
        // PC::CanUseItem (@0x14165c720, pc.cpp:4683-4707) & CItem::FUN_140528980 (item.cpp:1717-1738)
        Packs();
        var table = NewModel().Tables.Items;
        int pcBangId = 0, vipId = 0, weddingId = 0, customScoreId = 0, presetScoreId = 0, plainId = 0;
        IEnumerable<int> AllIds()
        {
            var perItem = Ms2.Formats.World.PerItemFiles.Index(Packs());
            if (perItem.Count > 0)
            {
                var ids = new List<int>(perItem.Keys);
                ids.Sort();
                foreach (int i in ids) yield return i;
                yield break;
            }
            var rx = new System.Text.RegularExpressions.Regex(@"^itemdata/(\d+)\.xml$");
            foreach (var entry in Packs().List("Xml"))
            {
                if (!rx.IsMatch(entry)) continue;
                foreach (var el in Ms2.Formats.Text.PackXml.Parse(Packs().Read("Xml", entry)).Root.Elements("item"))
                    if (int.TryParse((string)el.Attribute("id"), out int i)) yield return i;
            }
        }
        foreach (int id in AllIds())
        {
            var d = table.Get(id);
            if (d == null || d.IsPetItem || d.HasMaidId) continue;
            if (d.IsScoreItem)
            {
                if (d.CustomNote && customScoreId == 0) customScoreId = id;
                else if (!d.CustomNote && presetScoreId == 0) presetScoreId = id;
                continue;
            }
            int flags = (d.PCBang ? 1 : 0) + (d.Vip ? 1 : 0) + (d.Wedding ? 1 : 0);
            if (flags > 1) continue;
            if (d.PCBang && pcBangId == 0) pcBangId = id;
            else if (d.Vip && vipId == 0) vipId = id;
            else if (d.Wedding && weddingId == 0) weddingId = id;
            else if (flags == 0 && plainId == 0) plainId = id;
            if (pcBangId != 0 && vipId != 0 && weddingId != 0 && customScoreId != 0 && presetScoreId != 0 && plainId != 0) break;
        }
        Assert.That(pcBangId, Is.Not.Zero);
        Assert.That(vipId, Is.Not.Zero);
        Assert.That(weddingId, Is.Not.Zero);
        Assert.That(plainId, Is.Not.Zero);

        var pc = new PcItemUse.Pc { CharacterId = Me, ServerTime = () => Now, LayerActive = false };

        // PC bang
        var pcBang = new EquipItem { Id = pcBangId, Uid = 1, Amount = 1 };
        Assert.That(InventoryCount.CanUse(pcBang, table, Me, Now), Is.False, "PCBang refused without PC state");
        Assert.That(InventoryCount.CanUse(pcBang, table, Me, Now, pc), Is.False, "PCBang refused when grade 0");
        pc.PcBangGrade = 1;
        Assert.That(InventoryCount.CanUse(pcBang, table, Me, Now, pc), Is.True, "PCBang allowed when grade > 0");

        // VIP
        var vip = new EquipItem { Id = vipId, Uid = 2, Amount = 1 };
        Assert.That(InventoryCount.CanUse(vip, table, Me, Now), Is.False, "VIP refused without PC state");
        Assert.That(InventoryCount.CanUse(vip, table, Me, Now, pc), Is.False, "VIP refused when premium expired");
        pc.PremiumTime = Now + 3600;
        Assert.That(InventoryCount.CanUse(vip, table, Me, Now, pc), Is.True, "VIP allowed when premium active");

        // Wedding
        var wedding = new EquipItem { Id = weddingId, Uid = 3, Amount = 1 };
        Assert.That(InventoryCount.CanUse(wedding, table, Me, Now), Is.False, "wedding refused without PC state");
        Assert.That(InventoryCount.CanUse(wedding, table, Me, Now, pc), Is.False, "wedding refused when state 0");
        pc.WeddingState = 3;
        Assert.That(InventoryCount.CanUse(wedding, table, Me, Now, pc), Is.True, "wedding allowed when state in 2..4");

        // Skin layer 2 (CItem::FUN_14052a170 == 2 && !CEquipment::IsLayerActive, pc.cpp:4704 -> WornEquips.OutfitShown)
        var layer2 = new EquipItem { Id = plainId, Uid = 4, Amount = 1, Variant = 2 };
        Assert.That(InventoryCount.CanUse(layer2, table, Me, Now), Is.False, "layer 2 refused without PC state");
        pc.LayerActive = WornEquips.OutfitShown(true, 0, 0, Now);
        Assert.That(InventoryCount.CanUse(layer2, table, Me, Now, pc), Is.False, "layer 2 refused when feature 0x8e on and codi inactive");
        pc.LayerActive = WornEquips.OutfitShown(false, 0, 0, Now);
        Assert.That(InventoryCount.CanUse(layer2, table, Me, Now, pc), Is.True, "layer 2 allowed when feature 0x8e off (GMS2 NA) even with CodiStart 0");
        pc.LayerActive = WornEquips.OutfitShown(true, 1, Now + 3600, Now);
        Assert.That(InventoryCount.CanUse(layer2, table, Me, Now, pc), Is.True, "layer 2 allowed when codi active");

        // Owner bind consistency with PcItemUse.OwnerBindOk (CItemBinding::FUN_140634790): HasBinding with BindingId 0 does not match Me
        var boundZero = new EquipItem { Id = plainId, Uid = 14, Amount = 1, Transfer = new ItemTransfer { HasBinding = true, BindingId = 0 } };
        Assert.That(InventoryCount.CanUse(boundZero, table, Me, Now), Is.False, "HasBinding with BindingId 0 refused for Me (pc == null)");
        Assert.That(InventoryCount.CanUse(boundZero, table, Me, Now, pc), Is.False, "HasBinding with BindingId 0 refused for Me (pc != null)");

        // Score items (CItem::FUN_140528980, item.cpp:1724-1736)
        if (presetScoreId != 0)
        {
            var zeroUses = new EquipItem { Id = presetScoreId, Uid = 5, Amount = 1, RemainUses = 0 };
            var hasUses = new EquipItem { Id = presetScoreId, Uid = 6, Amount = 1, RemainUses = 1 };
            Assert.That(InventoryCount.CanUse(zeroUses, table, Me, Now), Is.False, "preset score with 0 uses");
            Assert.That(InventoryCount.CanUse(zeroUses, table, Me, Now, pc), Is.False, "preset score with 0 uses (pc)");
            Assert.That(InventoryCount.CanUse(hasUses, table, Me, Now, pc), Is.True, "preset score with 1 use");
        }
        if (customScoreId != 0)
        {
            var emptyBlank = new EquipItem { Id = customScoreId, Uid = 7, Amount = 1, HasMusic = true, MusicWriter = "", MusicState = 0, RemainUses = 0 };
            var nullWriter = new EquipItem { Id = customScoreId, Uid = 17, Amount = 1, HasMusic = true, MusicWriter = null, MusicState = 0, RemainUses = 0 };
            var badState = new EquipItem { Id = customScoreId, Uid = 8, Amount = 1, HasMusic = true, MusicWriter = "Author", MusicState = 2, RemainUses = 5 };
            var spent = new EquipItem { Id = customScoreId, Uid = 9, Amount = 1, HasMusic = true, MusicWriter = "Author", MusicState = 1, RemainUses = 0 };
            var playable = new EquipItem { Id = customScoreId, Uid = 10, Amount = 1, HasMusic = true, MusicWriter = "Author", MusicState = 1, RemainUses = 3 };
            Assert.That(InventoryCount.CanUse(emptyBlank, table, Me, Now, pc), Is.True, "blank custom score allowed");
            Assert.That(InventoryCount.CanUse(nullWriter, table, Me, Now), Is.True, "null MusicWriter treated as empty (pc == null)");
            Assert.That(InventoryCount.CanUse(nullWriter, table, Me, Now, pc), Is.True, "null MusicWriter treated as empty (pc != null)");
            Assert.That(InventoryCount.CanUse(badState, table, Me, Now, pc), Is.False, "custom score state > 1 refused");
            Assert.That(InventoryCount.CanUse(spent, table, Me, Now, pc), Is.False, "written custom score with 0 uses refused");
            Assert.That(InventoryCount.CanUse(playable, table, Me, Now, pc), Is.True, "written custom score with uses and state 1 allowed");
        }

        // InventoryView.CanUseItem hook + 0 B allocation with Pc
        var (view, book) = BagOf(7, vip);
        Assert.That(InventoryCount.ById(book, table, vipId, 0, Me, Now, pc), Is.EqualTo(1));
        Assert.That(AllocatedBy(() => InventoryCount.ById(book, table, vipId, 0, Me, Now, pc)), Is.EqualTo(0), "ById with Pc allocates 0 B");
        view.CanUseItem = e => PcItemUse.CanUseItem(e, table.Get(e.Id), pc);
        Assert.That(InventoryCount.ById(view, table, vipId, 0), Is.EqualTo(1));
        pc.PremiumTime = Now - 1;
        Assert.That(InventoryCount.ById(view, table, vipId, 0), Is.EqualTo(0));
    }
}
