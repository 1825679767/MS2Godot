using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The item tooltip's enchant text and dye swatch (ItemTooltip.Extras.cs) on real tables (needs MS2_DATA).</summary>
[NonParallelizable]   // the tooltip draw sets process-wide hooks
[DataFixture]
public class ItemTooltipExtrasTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();

    static PackSet Packs()
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
        }
        return packs;
    }

    static UiModel NewModel() => new(new GameTables(Packs(), "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(Packs(), f) };

    static ItemTooltip Tip(UiModel m, EquipItem r)
    {
        var tip = new ItemTooltip(m, 0x200);
        tip.Fill(Ms2.Ui.Hud.InventoryController.ToItem(r, m.Tables.Items));
        return tip;
    }

    const int IntroMagicianCoat = 12200436;

    [Test]
    [GameData]
    public void EnchantableCoatShowsCanBeEnchanted()
    {
        var m = NewModel();
        m.HasLocalPlayer = true;
        var r = new EquipItem { Id = IntroMagicianCoat, Uid = 1, Rarity = 1, Amount = 1 };
        var tip = Tip(m, r);
        Assert.That(tip.Data["itemDamage"], Is.EqualTo(m.Tables.Common(0x959)));
        // the Chinese files have no English texts: there the whole line without its tags
        string line = DataSets.Name == "cms2" ? System.Text.RegularExpressions.Regex.Replace(m.Tables.Common(0x959), "<[^>]*>", "").Trim() : "Can Be Enchanted";
        Assert.That(line, Is.Not.Empty);
        if (DataSets.Name != "cms2") Assert.That(m.Tables.Common(0x959), Does.Contain(line));
        var shown = TooltipTests.Draw(tip.Data);
        TestContext.WriteLine("drawn: " + string.Join(" | ", shown));
        Assert.That(shown, Has.Some.Contains(line));

        // a fail stack adds s_itemenchant_fail_stack_count below it
        r.Enchant.FailStack = 3;
        var text = (string)Tip(m, r).Data["itemDamage"];
        Assert.That(text, Does.StartWith(m.Tables.Common(0x959) + "\n"));
        Assert.That(text, Does.Contain("3"));
    }

    [Test]
    [GameData]
    public void ItemMovieIsTheDataMovieEvenWhenEmpty()
    {
        var m = NewModel();
        m.HasLocalPlayer = true;
        // itemdata/113.xml: 11300002 shows the 11300048 movie; the coat has none
        Assert.That(Tip(m, new EquipItem { Id = 11300002, Uid = 3, Rarity = 1, Amount = 1 }).Data["itemMovie"], Is.EqualTo("Item/11300048.usm"));
        Assert.That(Tip(m, new EquipItem { Id = IntroMagicianCoat, Uid = 4, Rarity = 1, Amount = 1 }).Data["itemMovie"], Is.EqualTo(""));
        // flag 0x40 leaves it out
        var tip = new ItemTooltip(m, 0x40);
        tip.Fill(Ms2.Ui.Hud.InventoryController.ToItem(new EquipItem { Id = 11300002, Uid = 5, Rarity = 1, Amount = 1 }, m.Tables.Items));
        Assert.That(tip.Data.ContainsKey("itemMovie"), Is.False);
    }

    [Test]
    [GameData]
    public void ItemStatusSetListsTheSetPiecesAndParts()
    {
        var m = NewModel();
        m.HasLocalPlayer = true;
        // setiteminfo.xml: set 15123101 lists 11300451 and four more pieces; parts at 2 (str), 4 (pap) and 5 (pen)
        var arr = (List<object>)Tip(m, new EquipItem { Id = 11300451, Uid = 6, Rarity = 1, Amount = 1 }).Data["itemStatusSet"];
        Assert.That(arr, Has.Count.EqualTo(1));
        var text = (string)arr[0];
        Assert.That(text, Does.Contain(m.Tables.SetItemName(15123101)));
        foreach (int id in new[] { 11300451, 11400397, 11500317, 11600392, 11700419 })
            Assert.That(text, Does.Contain(m.Tables.ItemName(id)), id.ToString());
        Assert.That(text, Does.Not.Contain("ffffff"), "nothing worn");
        // an item no set lists sets no itemStatusSet
        Assert.That(Tip(m, new EquipItem { Id = IntroMagicianCoat, Uid = 7, Rarity = 1, Amount = 1 }).Data.ContainsKey("itemStatusSet"), Is.False);
    }

    [Test]
    [GameData]
    public void ItemStatusSetOfAnInstallItemListsItsUgcMapSet()
    {
        var m = NewModel();
        var t = m.Tables;
        // the first install item (by id) whose housing row names a set UGCMapSetItem.xml has
        var row = t.Housing.Rows.Where(r => t.UgcMapSetItems.Get(r.SetItemId) != null && !t.SetItems.HasSetItem(r.ItemId))
            .OrderBy(r => r.ItemId).FirstOrDefault();
        if (row == null) Assert.Ignore("no install item names a UGC map set");
        var set = t.UgcMapSetItems.Get(row.SetItemId);
        var tip = new ItemTooltip(m, 0);
        Assert.That(tip.FillById(row.ItemId, 1), Is.True);
        var arr = (List<object>)tip.Data["itemStatusSet"];
        Assert.That(arr, Has.Count.EqualTo(2));
        Assert.That((string)arr[0], Does.Contain(t.UgcMapSetItemName((int)row.SetItemId)));
        string body = (string)arr[1];
        // s_tooltip_itemoption_ugcmap_setitem_row ("&nbsp;x3<font color='#{0:x}'>{1}\n</font>") with 0xffffff: white
        Assert.That(body, Does.StartWith("&nbsp;&nbsp;&nbsp;<font color='#ffffff'>" + t.ItemName((int)set.Pieces.Keys.First()) + "\n</font>"));
        int at = -1;
        foreach (uint id in set.Pieces.Keys)                                    // one row per piece, in piece id order
        {
            int next = body.IndexOf(t.ItemName((int)id), at + 1, StringComparison.Ordinal);
            Assert.That(next, Is.GreaterThan(at), id.ToString());
            at = next;
        }
        // the same block from the item tooltip's set block, as no set lists the item
        var data = t.Items.Get(row.ItemId);
        var tip2 = new ItemTooltip(m, 0x200);
        tip2.Fill(Item.Create(data, 1));
        Assert.That(tip2.Data["itemStatusSet"], Is.EqualTo(arr));
        // an item with neither a set nor a housing row has none
        var plain = new ItemTooltip(m, 0);
        Assert.That(plain.FillById(IntroMagicianCoat, 1), Is.True);
        Assert.That(plain.Data.ContainsKey("itemStatusSet"), Is.False);
    }

    [Test]
    [GameData]
    public void ItemStatusSetWithNoOwnerUsesTheLocalPlayersEquipment()
    {
        var m = NewModel();
        m.HasLocalPlayer = true;
        // the local player wears 11400397, a piece of set 15123101; a tooltip with no owner shows it worn
        int limit = m.Tables.Items.Get(11300451).GenderLimit;
        byte gender = (byte)(limit is 0 or 1 ? limit : 0);
        m.LocalPlayer = () => new PcInfo { Gender = gender, Equips = new[] { new EquipItem { Id = 11400397, Uid = 1, Slot = EquipSlot.CL, Rarity = 1 } } };
        var r = new EquipItem { Id = 11300451, Uid = 6, Rarity = 1, Amount = 1 };
        var text = (string)((List<object>)Tip(m, r).Data["itemStatusSet"])[0];
        Assert.That(text, Does.Contain("ffffff"), "the local player's piece is worn");
        // a binding owner's name (the game dictionary sets one) still reads the local player: the item has no object id
        var tip = new ItemTooltip(m, 0) { Owner = (5, "other") };
        tip.Fill(Ms2.Ui.Hud.InventoryController.ToItem(r, m.Tables.Items));
        Assert.That((string)((List<object>)tip.Data["itemStatusSet"])[0], Is.EqualTo(text));
        // another player's equipment (OwnerEquipment set, wearing nothing) replaces it
        tip = new ItemTooltip(m, 0) { Owner = (5, "other"), OwnerEquipment = WornEquipment.Of(new PcInfo { Gender = gender, Equips = Array.Empty<EquipItem>() }, m.Tables.Items), OwnerGender = gender };
        tip.Fill(Ms2.Ui.Hud.InventoryController.ToItem(r, m.Tables.Items));
        Assert.That((string)((List<object>)tip.Data["itemStatusSet"])[0], Is.Not.EqualTo(text));
    }

    [Test]
    [GameData]
    public void ItemSocketListsGemsEmptyAndLockedSlots()
    {
        var m = NewModel();
        m.HasLocalPlayer = true;
        // three slots, two open: a gem (itemgemstoneupgrade.xml IconId export_socket_b07) and an empty one
        var r = new EquipItem { Id = IntroMagicianCoat, Uid = 8, Rarity = 1, Amount = 1 };
        r.Socket.MaxSlot = 3;
        r.Socket.Gems.Add(new SocketGem { GemId = 40200001 });
        r.Socket.Gems.Add(null);
        string text = (string)Tip(m, r).Data["itemSocket"];
        string lockRow = m.Tables.Common("s_tooltip_itemoption_socket_row_lock");
        string emptyRow = m.Tables.Common("s_tooltip_itemoption_socket_row_empty");
        TestContext.Out.WriteLine(text);
        Assert.That(text, Does.Contain("export_socket_b07"));
        Assert.That(text, Does.Contain(emptyRow + lockRow), "the empty open slot, then the locked one");
        // no max slot: no member
        Assert.That(Tip(m, new EquipItem { Id = IntroMagicianCoat, Uid = 9, Rarity = 1, Amount = 1 }).Data.ContainsKey("itemSocket"), Is.False);
    }

    [Test]
    [GameData]
    public void BoxItemListsItsContentsForTheLocalPlayer()
    {
        var m = NewModel();
        var d = m.Tables.Items.Get(20300327);
        Assume.That(d, Is.Not.Null);
        Assert.That((d.Type, d.FunctionName), Is.EqualTo((0x19, "OpenItemBox")));
        EquipItem Box(long uid) => new EquipItem { Id = 20300327, Uid = uid, Rarity = 1, Amount = 1 };
        // no local player: no list (FUN_1409d5920 needs GetLocalPlayer)
        Assert.That(Tip(m, Box(30)).Data.ContainsKey("itemPackageList"), Is.False);
        m.HasLocalPlayer = true;
        m.Player.JobGroup = 10;
        var tip = Tip(m, Box(31));
        Assert.That(tip.Data["tooltip"], Is.EqualTo("export_common_tooltip_kindsItemPackage"));
        var rows = (List<object>)tip.Data["itemPackageList"];
        Assert.That(rows, Is.Not.Empty);
        foreach (Dictionary<string, object> r in rows)
        {
            TestContext.Out.WriteLine(string.Join(", ", r.Select(kv => kv.Key + "=" + kv.Value)));
            Assert.That((string)r["itemName"], Is.Not.Empty);
            Assert.That(r.ContainsKey("itemGrade") && r.ContainsKey("iconPath") && r.ContainsKey("itemPiece"), Is.True);
        }
        // an item that is no box has no list
        Assert.That(Tip(m, new EquipItem { Id = 11300000, Uid = 32, Rarity = 1, Amount = 1 }).Data.ContainsKey("itemPackageList"), Is.False);
    }

    [Test]
    [GameData]
    public void ItemMergeMarksTheTopRangeAndTheMax()
    {
        var m = NewModel();
        m.HasLocalPlayer = true;
        int pap = m.Tables.ItemOptions.FindStatByName("pap");
        Assert.That(pap, Is.Not.EqualTo(-1));
        // itemMergeOptionBase.xml mergeOption 37000013 part 13 (the material 37000017 is type 19 subtype 1 with param1
        // 37000013, so the part is
        // the earring's equip subtype): pap min 2, ten steps to 19, so the whole range is 3..19 and the top range 11..19
        string Merge(int v)
        {
            var r = new EquipItem { Id = 11300000, Uid = 10, Rarity = 1, Amount = 1 };
            r.Options.MergeId = 37000017;
            r.Options.Stat[4][pap] = v;
            var tip = Tip(m, r);
            return tip.Data.TryGetValue("itemMerge", out var t) ? (string)t : null;
        }
        string color = m.Tables.Common("s_word_stat_max_color"), max = m.Tables.Common("s_word_stat_max");
        Assert.That(color, Is.Not.Empty);
        Assert.That(max[(max.LastIndexOf('}') + 1)..], Is.Not.Empty);
        string low = Merge(5), mid = Merge(12), top = Merge(19);
        TestContext.Out.WriteLine(low + "\n" + mid + "\n" + top);
        Assert.That(low, Does.StartWith(m.Tables.Common("s_tooltip_itemoption_kinds_merge")));
        string colorHead = color.Split('{')[0], maxTail = max[(max.LastIndexOf('}') + 1)..];
        Assert.That(low, Does.Not.Contain(colorHead));
        Assert.That(mid, Does.Contain(colorHead));
        Assert.That(mid, Does.Not.Contain(maxTail));
        Assert.That(top, Does.Contain(maxTail));
        // without a group 4 option there is no member
        Assert.That(Tip(m, new EquipItem { Id = 11300000, Uid = 11, Rarity = 1, Amount = 1 }).Data.ContainsKey("itemMerge"), Is.False);
    }

    [Test]
    [GameData]
    public void ExpiringItemCannotBeEnchanted()
    {
        var m = NewModel();
        m.HasLocalPlayer = true;
        var item = Ms2.Ui.Hud.InventoryController.ToItem(new EquipItem { Id = IntroMagicianCoat, Uid = 2, Rarity = 1, Amount = 1 }, m.Tables.Items);
        item.ExpiryTime = 1;   // CItem::FUN_140525c60
        var tip = new ItemTooltip(m, 0x200);
        tip.Fill(item);
        Assert.That(tip.Data["itemDamage"], Is.EqualTo(m.Tables.Common(0x94e)));
        Assert.That(m.Tables.Common(0x94e), Is.Not.Empty);
    }

    [Test]
    [GameData]
    public void DyedCoatHasNoSwatchWithoutTheColoursStringKey()
    {
        var m = NewModel();
        m.HasLocalPlayer = true;
        // the coat's colour head: its model 12200008's (palette 10) in KMS, the item file's (palette 5) in GMS2
        var gm = m.Tables.ItemModels.ForItem(m.Tables.Items.Get(IntroMagicianCoat));
        bool kr = DataRows.IsKr(Packs());
        if (kr) Assert.That(gm.Palette, Is.EqualTo(10));
        Assert.That(gm.Palette, Is.Not.Zero);
        var c = m.Tables.ColorPalettes.BySN(gm.Palette, 7);
        Assert.That(c, Is.Not.Null);
        if (kr)
        {
            Assert.That((c.Ch0, c.Ch2, c.Visible, c.ColorSN, c.PaletteId), Is.EqualTo((0xffef7091u, 0xff994252u, 0xffe4768bu, 7, 10)));
            // the KMS colorpalette.xml has no stringKey: FUN_1409d3010 returns before the member
            Assert.That(c.StringKey, Is.EqualTo(0));
        }
        m.FeatureEnabledByName = Enable0xb7(m);
        var r = new EquipItem { Id = IntroMagicianCoat, Uid = 4, Rarity = 1, Amount = 1 };
        r.Color = new EquipColor(default, default, default, 7, gm.Palette);
        // the member only where the colour names a string (the GMS2 palettes have stringKeys)
        Assert.That(Tip(m, r).Data.ContainsKey("customizeColorData"), Is.EqualTo(c.StringKey != 0));
    }

    static Func<string, bool> Enable0xb7(UiModel m)
    {
        var baseline = m.FeatureEnabledByName;
        string name = FeatureTable.Names[0xb7 - 1];
        return f => f == name || baseline(f);
    }

    /// <summary>GMS2's table/na/colorpalette_achieve.xml row for palette 10 colour 7.</summary>
    const string NaPalette = "<ms2><colorPalette id=\"10\"><color colorSN=\"7\" ch0=\"0xffef7091\" ch1=\"0xff994252\" ch2=\"0xff994252\" palette=\"0xffe4768b\" stringKey=\"10000008\" /></colorPalette></ms2>";

    [Test]
    [GameData]
    public void DyedCoatShowsItsColourWhereThePaletteNamesIt()
    {
        var m = NewModel();
        m.HasLocalPlayer = true;
        m.Tables.ColorPalettes = ColorPaletteTable.Parse(System.Xml.Linq.XElement.Parse(NaPalette));
        var r = new EquipItem { Id = IntroMagicianCoat, Uid = 5, Rarity = 1, Amount = 1 };
        r.Color = new EquipColor(default, default, default, 7, 10);
        try
        {
            // feature 0xb7 off: no member
            if (!m.IsFeatureEnabled(0xb7)) Assert.That(Tip(m, r).Data.ContainsKey("customizeColorData"), Is.False);
            m.FeatureEnabledByName = Enable0xb7(m);
            // stringcolorpalette.xml's rows carry feature="NaColorSystem": the client's string table keeps them only where that feature is on (GMS2 data)
            Assume.That(LobbyFeatures.IsEnabledByName(Packs(), FeatureTable.Names[0xb7 - 1]), "the data's NaColorSystem feature is off");
            var tip = Tip(m, r);
            var obj = (Dictionary<string, object>)tip.Data["customizeColorData"];
            Assert.That(obj["desc"], Is.EqualTo("Pink"));
            var color = (Dictionary<string, object>)obj["color"];
            Assert.That(color["realColor"], Is.EqualTo(0xffef7091u));
            Assert.That(color["visibleColor"], Is.EqualTo(0xffe4768bu));
            Assert.That(color["ch2Color"], Is.EqualTo(0xff994252u));
            Assert.That(color.ContainsKey("realColor2"), Is.False);
            Assert.That((color["colorSN"], color["paletteID"]), Is.EqualTo((7, 10u)));
            var shown = TooltipTests.Draw(tip.Data);
            TestContext.WriteLine("drawn: " + string.Join(" | ", shown));
            Assert.That(shown, Has.Some.Contains("Pink"));

            // no dye on the item (palette 0), or a colour SN the palette lacks: no member
            r.Color = new EquipColor(default, default, default, 7, 0);
            Assert.That(Tip(m, r).Data.ContainsKey("customizeColorData"), Is.False);
            r.Color = new EquipColor(default, default, default, 8, 10);
            Assert.That(Tip(m, r).Data.ContainsKey("customizeColorData"), Is.False);
        }
        finally { m.Tables.ColorPalettes = null; }
    }

    [Test]
    public void TransformTableKeepsEachItemsLowestEnchantLevel()
    {
        var doc = System.Xml.Linq.XDocument.Parse("""
            <ms2>
              <transform inputRank="4" inputEnchantLevel="12" inputSlot="1,2" inputItemId="100,200" output1Id="9" output1Rank="1" output1Count="1"/>
              <transform inputRank="4" inputEnchantLevel="10" inputSlot="1" inputItemId="200" output1Id="9" output1Rank="1" output1Count="1"/>
              <transform inputRank="4" inputEnchantLevel="5" inputSlot="1" inputItemId="300" output1Id="0" output1Rank="1" output1Count="1"/>
              <transform inputRank="4" inputEnchantLevel="7" inputSlot="1" inputItemId="400" output1Id="9" output1Rank="1" output1Count="1"/>
            </ms2>
            """);
        var t = new ItemEnchantTransformTable(doc, _ => true);
        Assert.That(t.LowestLimitLevel(100), Is.EqualTo(12));
        Assert.That(t.LowestLimitLevel(200), Is.EqualTo(10));
        Assert.That(t.LowestLimitLevel(300), Is.EqualTo(5));   // set before the bad output stops the load
        Assert.That(t.LowestLimitLevel(400), Is.EqualTo(0));   // after it
        Assert.That(t.LowestLimitLevel(1), Is.EqualTo(0));
    }

    [Test]
    [GameData]
    public void TransformLineFollowsCanBeEnchanted()
    {
        var m = NewModel();
        m.HasLocalPlayer = true;
        TestContext.WriteLine($"feature 0xa6: {m.IsFeatureEnabled(0xa6)}");
        if (!m.IsFeatureEnabled(0xa6)) Assert.Ignore("feature 0xa6 is off in this data");
        int id = 0; uint level = 0;
        foreach (int i in m.Tables.EnchantTransform.ItemIds.OrderBy(i => i))
            if (m.Tables.Items.Get(i) is { IsEquipItem: true, HasSkinType: false } && (level = m.Tables.EnchantTransform.LowestLimitLevel(i)) != 0) { id = i; break; }
        if (id == 0) Assert.Ignore("no item has transform rows");
        var text = (string)Tip(m, new EquipItem { Id = id, Uid = 3, Rarity = 4, Amount = 1 }).Data["itemDamage"];
        TestContext.WriteLine($"{id} level {level}: {text}");
        Assert.That(text, Does.Contain(level.ToString()));
        Assert.That(text, Does.Contain("\n"));
    }

    [Test]
    [GameData]
    public void ExtractionLineCountsTheTriesLeft()
    {
        var m = NewModel();
        m.HasLocalPlayer = true;
        int id = m.Tables.Extraction.ItemIds.OrderBy(i => i).FirstOrDefault(i => m.Tables.Items.Get(i) != null);
        if (id == 0) Assert.Ignore("no itemExtraction row with item data");
        uint scrolls = m.Tables.Extraction.ScrollCount(id).Value;
        // a made item's count is 1 (the table has its row)
        var made = new ItemTooltip(m, 0x200);
        made.Fill(Item.Create(m.Tables.Items, id, 1));
        var text = (string)made.Data["itemDamage"];
        TestContext.WriteLine($"{id} scrolls {scrolls}: {text}");
        Assert.That(text, Does.EndWith(Ms2.Quest.ClientFormat.Format(m.Tables.Common("s_itemextraction_trycount"), 1u, scrolls)));
        var used = (string)Tip(m, new EquipItem { Id = id, Uid = 4, Rarity = 1, Amount = 1, GlamorForges = 0 }).Data["itemDamage"];
        TestContext.WriteLine("used up: " + used);
        Assert.That(used, Does.EndWith(m.Tables.Common("s_itemextraction_invalid")));
        Assert.That(m.Tables.Common("s_itemextraction_invalid"), Is.Not.Empty);
    }

    /// <summary>The first equipment id of the item data whose environment sets a repack limit, with transfer type 3 or 5.</summary>
    static int FirstRepackItem(UiModel m)
    {
        var rx = new System.Text.RegularExpressions.Regex("<item id=\"(\\d+)\"");
        bool anyKms = false;
        for (int f = 0; f < 1000; f++)
        {
            string entry = $"itemdata/{f:000}.xml";
            if (!Packs().Exists("Xml", entry)) continue;
            anyKms = true;
            string text = System.Text.Encoding.UTF8.GetString(Packs().Read("Xml", entry));
            if (!text.Contains("rePackingLimitCount=\"")) continue;
            foreach (System.Text.RegularExpressions.Match x in rx.Matches(text))
                if (m.Tables.Items.Get(int.Parse(x.Groups[1].Value)) is { RePackingLimitCount: > 0, TransferType: 3 or 5, IsPetItem: false } d)
                    return d.Id;
        }
        if (anyKms) return 0;
        foreach (var (id, entry) in ItemDataTable.PerItemIndex(Packs().List("Xml")).OrderBy(kv => kv.Key))
        {
            string text = System.Text.Encoding.UTF8.GetString(Packs().Read("Xml", entry));
            if (!text.Contains("rePackingLimitCount=\"")) continue;
            if (m.Tables.Items.Get(id) is { RePackingLimitCount: > 0, IsPetItem: false } d && ItemTradeRules.IsTradeCounted(d))
                return d.Id;
        }
        return 0;
    }

    /// <summary>The first item id of the item data (file order on KMS, id order on GMS2 per-item files) the predicate passes.</summary>
    static int FirstItem(UiModel m, Func<ItemData, bool> pass)
    {
        var rx = new System.Text.RegularExpressions.Regex("<item id=\"(\\d+)\"");
        bool anyKms = false;
        for (int f = 0; f < 1000; f++)
        {
            string entry = $"itemdata/{f:000}.xml";
            if (!Packs().Exists("Xml", entry)) continue;
            anyKms = true;
            string text = System.Text.Encoding.UTF8.GetString(Packs().Read("Xml", entry));
            foreach (System.Text.RegularExpressions.Match x in rx.Matches(text))
                if (m.Tables.Items.Get(int.Parse(x.Groups[1].Value)) is { } d && pass(d))
                    return d.Id;
        }
        if (anyKms) return 0;
        foreach (int id in ItemDataTable.PerItemIndex(Packs().List("Xml")).Keys.OrderBy(k => k))
            if (m.Tables.Items.Get(id) is { } d && pass(d))
                return d.Id;
        return 0;
    }

    [Test]
    [GameData]
    public void RemakeLineNeedsOptionsInTheSlotGroup()
    {
        var m = NewModel();
        m.HasLocalPlayer = true;
        int id = FirstItem(m, d => !d.IsPetItem && !d.RemakeDisable && d.LevelLimit >= 0x32 && d.Rank is 0 or >= 4
            && d.EquipSubtype is 0xc or (>= 0xd and <= 0x16));
        Assert.That(id, Is.Not.Zero, "no remakeable equipment");
        var r = new EquipItem { Id = id, Uid = 6, Rarity = 4, Amount = 1, RemakeCount = 3 };
        string before = Tip(m, r).Data.TryGetValue("itemDamage", out var t0) ? (string)t0 : "";
        Assert.That(before, Does.Not.Contain(Ms2.Quest.ClientFormat.Format(m.Tables.Common(0xbf9), 3)));
        r.Options.Stat[2][1] = 10;
        var text = (string)Tip(m, r).Data["itemDamage"];
        TestContext.WriteLine($"{id}: {text}");
        Assert.That(text, Does.Contain(Ms2.Quest.ClientFormat.Format(m.Tables.Common(0xbf9), 3)));
        var flagged = new ItemTooltip(m, 0x400);
        flagged.Fill(Ms2.Ui.Hud.InventoryController.ToItem(r, m.Tables.Items));
        Assert.That((string)flagged.Data["itemDamage"], Does.Contain(m.Tables.Common(0xbfa)));
        Assert.That(m.Tables.Common(0xbf9), Is.Not.Empty);
    }

    [Test]
    [GameData]
    public void DyeLineWithFlag4AddsTheUnwornLine()
    {
        var m = NewModel();
        m.HasLocalPlayer = true;
        int id = FirstItem(m, d => d.ItemPreset != 0 && m.Tables.ItemModels.ForItem(d) is { ColorEnabled: true, Palette: not 0, MultiColor: false } gm
            && gm.DefaultColor(0) < 0);
        Assert.That(id, Is.Not.Zero, "no customizable item without a default colour");
        var r = new EquipItem { Id = id, Uid = 11, Rarity = 1, Amount = 1 };
        var item = Ms2.Ui.Hud.InventoryController.ToItem(r, m.Tables.Items);
        string dye = m.Tables.Common(0x9b7);
        // a tooltip that knows no worn items is not of a worn one
        var none = new ItemTooltip(m, 4);
        Assert.That(none.SetCustomizeColor(item), Is.True);
        Assert.That(none.Data["customizeColor"], Is.EqualTo(m.Tables.Common(0x9b8) + "\n" + dye));
        var unworn = new ItemTooltip(m, 4) { OwnerWearsUid = _ => false };
        Assert.That(unworn.SetCustomizeColor(item), Is.True);
        TestContext.WriteLine($"{id}: {unworn.Data["customizeColor"]}");
        Assert.That(unworn.Data["customizeColor"], Is.EqualTo(m.Tables.Common(0x9b8) + "\n" + dye));
        var worn = new ItemTooltip(m, 4) { OwnerWearsUid = uid => uid == 11 };
        Assert.That(worn.SetCustomizeColor(item), Is.True);
        Assert.That(worn.Data["customizeColor"], Is.EqualTo(dye));
        Assert.That(m.Tables.Common(0x9b8), Is.Not.Empty);
    }

    [Test]
    [GameData]
    public void RepackLineCountsWhatIsLeft()
    {
        var m = NewModel();
        m.HasLocalPlayer = true;
        TestContext.WriteLine($"feature 0x38: {m.IsFeatureEnabled(0x38)}");
        if (!m.IsFeatureEnabled(0x38)) Assert.Ignore("feature 0x38 is off in this data");
        int id = FirstRepackItem(m);
        Assert.That(id, Is.Not.Zero, "no item with a repack limit");
        var d = m.Tables.Items.Get(id);
        var r = new EquipItem { Id = id, Uid = 5, Rarity = 4, Amount = 1 };
        var text = (string)Tip(m, r).Data["itemDamage"];
        TestContext.WriteLine($"{id} limit {d.RePackingLimitCount} consume {d.RePackingItemConsumeCount}: {text}");
        Assert.That(text, Does.StartWith(Ms2.Quest.ClientFormat.Format(m.Tables.Common("s_item_repacking_limit_count"),
            d.RePackingLimitCount, d.RePackingItemConsumeCount)));
        r.Transfer.Max = d.RePackingLimitCount;
        text = (string)Tip(m, r).Data["itemDamage"];
        TestContext.WriteLine("used up: " + text);
        Assert.That(text, Does.StartWith(m.Tables.Common("s_item_repacking_disable")));
        r.Transfer.HasBinding = true;
        text = Tip(m, r).Data.TryGetValue("itemDamage", out var v) ? (string)v : "";
        Assert.That(text, Does.Not.Contain(m.Tables.Common("s_item_repacking_disable")));
    }

    [Test]
    [GameData]
    public void FunctionPackageListsBeautyCouponsAndRemakeScrollItems()
    {
        var m = NewModel();
        EquipItem It(int id, long uid) => new EquipItem { Id = id, Uid = uid, Rarity = 1, Amount = 1 };
        var beauty = m.Tables.Items.Get(20500001);
        Assume.That(beauty, Is.Not.Null);
        Assert.That((beauty.FunctionName, beauty.FunctionArgInt(0, 0)), Is.EqualTo(("ItemChangeBeauty", 601)));
        // no local player: no list (FUN_1409d7900 needs GetLocalPlayer)
        Assert.That(Tip(m, It(20500001, 40)).Data.ContainsKey("itemPackageList"), Is.False);
        m.HasLocalPlayer = true;
        m.Player.JobGroup = 10;
        var tip = Tip(m, It(20500001, 41));
        Assert.That(tip.Data["tooltip"], Is.EqualTo("export_common_tooltip_kindsItemPackage"));
        var coupons = m.Tables.BeautyCoupons.CouponsOf(601).Where(c => m.Tables.Items.Get((int)c) != null).ToList();
        var rows = ((List<object>)tip.Data["itemPackageList"]).Cast<Dictionary<string, object>>().ToList();
        Assert.That(rows, Is.Not.Empty);
        Assert.That(rows.Count, Is.LessThanOrEqualTo(coupons.Count));
        foreach (var r in rows) TestContext.Out.WriteLine(string.Join(", ", r.Select(kv => kv.Key + "=" + kv.Value)));
        // a remake scroll lists the items of its scroll row the job group may wear, at the row's first rank
        var scroll = m.Tables.RemakeScroll(10000001);
        Assert.That(scroll, Is.Not.Null);
        var expected = scroll.Items.Select(i => m.Tables.Items.Get((int)i))
            .Where(d => d != null && d.IsJobAllowed(10) && d.IsJobRecommended(10)).ToList();
        var stip = Tip(m, It(31000183, 42));
        if (expected.Count == 0) Assert.That(stip.Data.ContainsKey("itemPackageList"), Is.False);
        else
        {
            var srows = ((List<object>)stip.Data["itemPackageList"]).Cast<Dictionary<string, object>>().ToList();
            Assert.That(srows.Count, Is.EqualTo(expected.Count));
            int rank = scroll.Ranks.Length == 0 ? 1 : (int)scroll.Ranks[0];
            Assert.That(srows.Select(r => r["itemGrade"]), Is.All.EqualTo(rank));
        }
        TestContext.Out.WriteLine($"scroll 10000001: {scroll.Items.Length} items, {expected.Count} for job group 10");
    }

    [Test]
    [GameData]
    public void MaidContractShowsTheMaidSpecialtyAndSalary()
    {
        var m = NewModel();
        var d = m.Tables.Items.Get(50800001);
        Assume.That(d, Is.Not.Null);
        Assert.That(d.MaidId, Is.EqualTo(11000512));
        string specialty = m.Tables.MaidSpecialty(11000512);
        var info = m.Tables.MaidInfo(11000512);
        Assert.That(specialty, Is.Not.Null);
        Assert.That(info, Is.Not.Null);
        var tip = Tip(m, new EquipItem { Id = 50800001, Uid = 50, Rarity = 1, Amount = 1 });
        var row = (Dictionary<string, object>)tip.Data["statDescription"];
        string text = (string)row["text"];
        TestContext.Out.WriteLine($"salary {info.Value.SalaryType}/{info.Value.Salary}: {text}");
        Assert.That(row["type"], Is.EqualTo(0));
        Assert.That(text, Does.Contain(specialty));
        Assert.That(text, Does.Contain(info.Value.SalaryType == 0 ? "export_common_icon_meso" : "export_common_icon_merat"));
        Assert.That(text, Does.Contain(NumberText.Group(info.Value.Salary.ToString())));
        // an item without a maid id keeps its own statDescription
        Assert.That(m.Tables.MaidInfo(0), Is.Null);
    }

    /// <summary>Six maid contracts (50800031..36) name a maid with no MaidProperty row, no MaidPropertyString desc and no
    /// salary in either data set; SetMaidInfo returns before its row (astooltip.cpp:822-840), so the tooltip keeps the item's
    /// own text: these contracts never offer a maid.</summary>
    [Test]
    [GameData]
    public void MaidContractWithoutAMaidRowShowsNoMaidLine()
    {
        var m = NewModel();
        var contracts = new (int Item, int Maid)[]
        {
            (50800031, 11000760), (50800032, 11000761), (50800033, 11000798),
            (50800034, 11000799), (50800035, 11000796), (50800036, 11000797),
        };
        int seen = 0;
        foreach (var (item, maid) in contracts)
        {
            var d = m.Tables.Items.Get(item);
            if (d == null) continue;
            seen++;
            Assert.That(d.MaidId, Is.EqualTo(maid), $"{item}");
            Assert.That(m.Tables.MaidInfo(maid), Is.Null, $"{maid}: no MaidProperty row");
            Assert.That(m.Tables.MaidNpcId(maid), Is.Null);
            Assert.That(m.Tables.MaidSpecialty(maid), Is.Null, $"{maid}: no desc row");
            Assert.That(m.Tables.MaidDesc(maid), Is.Null);
            var tip = Tip(m, new EquipItem { Id = item, Uid = 70 + seen, Rarity = 1, Amount = 1 });
            string text = tip.Data.TryGetValue("statDescription", out var v) && v is Dictionary<string, object> row ? row["text"] as string : v as string;
            Assert.That(text ?? "", Does.Not.Contain("export_common_icon_meso").And.Not.Contain("export_common_icon_merat"), $"{item}: no maid salary line");
        }
        Assert.That(seen, Is.EqualTo(contracts.Length), "every contract is in the item data");
    }

    [Test]
    [GameData]
    public void GemstoneTooltipShowsItsLevel()
    {
        var m = NewModel();
        int gem = Enumerable.Range(40200001, 400).FirstOrDefault(i => m.Tables.Items.Get(i) is { IsGemstone: true } && m.Tables.GemstoneUpgrades.Level(i) > 0);
        Assume.That(gem, Is.Not.Zero);
        var tip = Tip(m, new EquipItem { Id = gem, Uid = 60, Rarity = 1, Amount = 1 });
        Assert.That(tip.Data["gemstoneLevel"], Is.EqualTo(m.Tables.GemstoneUpgrades.Level(gem)));
        Assert.That(Tip(m, new EquipItem { Id = 11300000, Uid = 61, Rarity = 1, Amount = 1 }).Data.ContainsKey("gemstoneLevel"), Is.False);
    }

    [Test]
    [GameData]
    public void BreakableItemListsItsBreakIngredients()
    {
        var m = NewModel();
        var t = m.Tables;
        int id = Enumerable.Range(11300001, 3000).FirstOrDefault(i => t.Items.Get(i) != null && !t.GachaBoxes.HasBox(i)
            && t.BreakIngredients.BreakItem(i) is { } r && r.Any(x => t.Items.Get(x.ItemId) is { } d && (d.IsPieceItem || d.Type == 0x14 || d.Type == 0xf)));
        Assume.That(id, Is.Not.Zero);
        var item = new EquipItem { Id = id, Uid = 62, Rarity = 1, Amount = 1 };
        Assert.That(Tip(m, item).Data.ContainsKey("itemBreakIngredientList"), Is.False);     // no break manager: no list
        m.CanBreakItem = _ => false;
        Assert.That(Tip(m, item).Data.ContainsKey("itemBreakIngredientList"), Is.False);
        m.CanBreakItem = _ => true;
        var rows = (List<object>)Tip(m, item).Data["itemBreakIngredientList"];
        Assert.That(rows, Is.Not.Empty);
    }

    [Test]
    [GameData]
    public void DesignedItemThatCannotBeRegisteredShowsTheUgcMarketLimit()
    {
        var m = NewModel();
        m.HasLocalPlayer = true;
        ItemTooltip Fill(ItemData d, Ms2.Net.Packets.EquipItem r = null)
        {
            var tip = new ItemTooltip(m, 0x200);
            var it = Item.Create(d, 1);
            it.Record = r;
            tip.Fill(it);
            return tip;
        }
        var shut = new ItemData { Id = 11300000, UccMesh = "m" };
        Assert.That(Fill(shut).Data["ugcItemLimitRegister"], Is.EqualTo(m.Tables.Common(0x9b9)));
        var open = new ItemData { Id = 11300000, UccMesh = "m", EnableRegisterMeratMarket = true };
        Assert.That(Fill(open).Data.ContainsKey("ugcItemLimitRegister"), Is.False);
        var ugc = new Ms2.Net.Packets.EquipItem { Id = 11300000, Uid = 63, HasUgc = true, Ugc = new Ms2.Net.Packets.UgcLook { Uid = 5 } };
        Assert.That(Fill(shut, ugc).Data["ugcItemLimitRegister"], Is.EqualTo(m.Tables.Common(0x9b9)));
        Assert.That(Fill(new ItemData { Id = 11300000 }).Data.ContainsKey("ugcItemLimitRegister"), Is.False);
        m.HasLocalPlayer = false;
        Assert.That(Fill(shut).Data.ContainsKey("ugcItemLimitRegister"), Is.False);
    }

    [Test]
    [GameData]
    public void SuperWorldChatItemPreviewsItsChatLine()
    {
        var m = NewModel();
        var tip = new ItemTooltip(m, 0x200);
        tip.Fill(Item.Create(m.Tables.Items.Get(20800001), 1));          // SuperWorldChat "20800001,3,ff66fa"
        var p = (Dictionary<string, object>)tip.Data["previewSuperWorldChat"];
        Assert.That(p["colorIdx"], Is.EqualTo(3u));
        Assert.That(p["text"], Is.EqualTo(Ms2.Quest.ClientFormat.Format(m.Tables.Common("s_html_chat_super_preview"),
            "export_super_icon20800001", 0xff66fau, m.Tables.ItemName(20800001))));
        var plain = new ItemTooltip(m, 0x200);
        plain.Fill(Item.Create(m.Tables.Items.Get(11300000) ?? new ItemData { Id = 11300000 }, 1));
        Assert.That(plain.Data.ContainsKey("previewSuperWorldChat"), Is.False);
    }

    [Test]
    [GameData]
    public void PetAtTheMaxLevelShowsItsEvolutionGauge()
    {
        var m = NewModel();
        string pets = FeatureTable.Names[0xeb - 1];
        var on = m.FeatureEnabledByName;
        m.FeatureEnabledByName = f => f == pets || on(f);
        ItemTooltip Fill(int level, int rarity, int petLevel, int point)
        {
            var tip = new ItemTooltip(m, 0x200);
            var it = Item.Create(new ItemData { Id = 60000001, Type = 0xb, LevelLimit = level }, 1);
            it.Rarity = rarity;
            it.Record = new EquipItem { Id = 60000001, PetLevel = petLevel, PetEvolutionPoint = point };
            tip.Fill(it);
            return tip;
        }
        Assert.That(m.Tables.PetMaxLevel, Is.EqualTo(50u));
        var t = Fill(70, 4, 50, 30);                                   // petEvolution.xml level 70 Grade4 = 40
        Assert.That(t.Data["petEvolution"], Is.EqualTo(m.Tables.Common("s_pet_tooltip_evolution_point") + "gauge:\n\n"));
        Assert.That(t.Data["petEvolutionGauge"], Is.EqualTo("30 / 40"));
        Assert.That(t.Data["petEvolutionPercent"], Is.EqualTo(75u));
        Assert.That(Fill(70, 4, 49, 30).Data.ContainsKey("petEvolution"), Is.False);     // under the max level
        Assert.That(Fill(50, 4, 50, 30).Data.ContainsKey("petEvolution"), Is.False);     // Grade4 = 0 at level 50
        Assert.That(Fill(55, 1, 50, 30).Data.ContainsKey("petEvolution"), Is.False);     // no row for level 55
        Assert.That(Fill(70, 5, 50, 30).Data.ContainsKey("petEvolution"), Is.False);     // grade 5 is 0
        Assert.That(m.Tables.PetEvolution(70, 6), Is.EqualTo(0u));
        m.FeatureEnabledByName = f => f != pets && on(f);
        Assert.That(Fill(70, 4, 50, 30).Data.ContainsKey("petEvolution"), Is.False);     // feature 0xeb off
    }

    [Test]
    [GameData]
    public void GachaCoinTooltipShowsItsBoxSeason()
    {
        // KR: 22201001 is box 1001001's coin; other locales use their own randomBoxSeason<Locale> column (GMS2 NA box 1001001 has none)
        var m = NewModel();
        var (coin, box, season) = UiDataRows.SeasonCoin(Packs()) ?? throw new AssertionException("no gacha box shows a season in this data");
        if (UiDataRows.IsKr(Packs())) Assert.That((coin, box), Is.EqualTo((22201001, 1001001)));
        var tip = new ItemTooltip(m, 0x200);
        tip.Fill(Item.Create(m.Tables.Items, coin, 0));
        Assert.That(tip.Data["itemSeason"], Is.EqualTo(season).And.EqualTo(m.Tables.GachaBoxes.SeasonText(box)).And.Not.Empty);
        var plain = new ItemTooltip(m, 0x200);
        plain.Fill(Item.Create(m.Tables.Items, 20300327, 0));
        Assert.That(plain.Data.ContainsKey("itemSeason"), Is.False);
        // whole list: every box's coin item shows its box's season where the box shows it on the icon, else none
        var root = Ms2.Formats.World.GameStrings.Parse(Packs().Read("Xml", "table/gacha_info.xml")).Root;
        int coins = 0, seasons = 0;
        foreach (var id in root.Elements("randomBox").Select(e => ItemData.Atoi((string)e.Attribute("coinItemID") ?? "")).Distinct())
        {
            if (m.Tables.Items.Get(id) == null) continue;
            var t = new ItemTooltip(m, 0x200);
            t.Fill(Item.Create(m.Tables.Items, id, 0));
            int b = m.Tables.GachaBoxes.RandomBoxIdByCoinItem(id);
            Assert.That(t.Data.TryGetValue("itemSeason", out var v) ? v : null,
                Is.EqualTo(m.Tables.GachaBoxes.IsSeasonNumberOnIcon(b) ? m.Tables.GachaBoxes.SeasonText(b) : null), $"coin {id} box {b}");
            coins++;
            if (v is string { Length: > 0 }) seasons++;
        }
        TestContext.WriteLine($"{coins} coin items, {seasons} with a season");
        Assert.That(seasons, Is.GreaterThan(10));
    }

    [Test]
    [GameData]
    public void UnlimitedEnchantedItemShowsItsLevel()
    {
        var m = NewModel();
        var it = Item.Create(m.Tables.Items, 11300000, 0);
        var tip = new ItemTooltip(m, 0x200);
        tip.Fill(it);
        Assert.That(tip.Data.ContainsKey("unlimited"), Is.False);
        it.UnlimitedEnchantLevel = 3;
        tip = new ItemTooltip(m, 0x200);
        tip.Fill(it);
        Assert.That(tip.Data["unlimited"], Is.EqualTo(3));
    }

    [Test]
    [GameData]
    public void QuestItemTooltipNamesItsQuests()
    {
        var m = NewModel();
        m.Quests = Ms2.Quest.QuestTable.Load(Packs(), new[] { "en" }, "KR", m.FeatureEnabledByName);
        var named = m.Quests.Quests.Where(q => m.Quests.QuestName(q.Id).Length != 0).Take(2).ToArray();
        Assert.That(named, Has.Length.EqualTo(2));
        var links = new List<QuestItemLink>();
        m.QuestItemLinks = _ => links;
        m.HasLocalPlayer = true;
        var it = Item.Create(m.Tables.Items, 20800001, 0);
        ItemTooltip Fill(int flags)
        {
            var tip = new ItemTooltip(m, flags);
            tip.Fill(it);
            return tip;
        }
        string With(string key, Ms2.Quest.QuestData q) =>
            Ms2.Quest.ClientFormat.Format(m.Tables.Common(key) ?? "", m.Quests.QuestName(q.Id), q.Level);
        string Info(string quests) => Ms2.Quest.ClientFormat.Format(m.Tables.Common("s_msg_tooltip_quest_info") ?? "", quests);

        links.Add(new QuestItemLink(named[0].Id, 1, 0));
        links.Add(new QuestItemLink(named[1].Id, 2, 0));
        var t = Fill(0x80);
        Assert.That(t.Data["itemQuestInfo"], Is.EqualTo(Info(With("s_msg_tooltip_quest_name_progress", named[0]) + ", "
            + With("s_msg_tooltip_quest_name_complete", named[1]))));
        Assert.That(t.Data["questProgress"], Is.EqualTo(1));
        Assert.That(t.Data.ContainsKey("questBeginAble"), Is.False);

        links.Clear();
        links.Add(new QuestItemLink(named[0].Id, 0, 0));
        links.Add(new QuestItemLink(named[1].Id, 0, 1));                // an equip quest adds its line
        t = Fill(0x400);
        Assert.That(t.Data["itemQuestInfo"], Is.EqualTo(Info(With("s_msg_tooltip_quest_name", named[0])) + "\n"
            + m.Tables.Common("s_msg_tooltip_equip_quest_info")));
        Assert.That(t.Data["questBeginAble"], Is.EqualTo(1));

        links.RemoveAt(0);                                              // equip quest only: its line alone, state 2 = no flag
        links[0] = new QuestItemLink(named[1].Id, 2, 1);
        t = Fill(0x1000);
        Assert.That(t.Data["itemQuestInfo"], Is.EqualTo(m.Tables.Common("s_msg_tooltip_equip_quest_info")));
        Assert.That(t.Data.ContainsKey("questBeginAble") || t.Data.ContainsKey("questProgress"), Is.False);

        Assert.That(Fill(0x200).Data.ContainsKey("itemQuestInfo"), Is.False);           // not a bag / quest tooltip flag
        m.HasLocalPlayer = false;
        Assert.That(Fill(0x80).Data.ContainsKey("itemQuestInfo"), Is.False);            // no local player
        Assert.That(ItemTooltip.QuestItemState(Array.Empty<QuestItemLink>()), Is.EqualTo(4));
    }

    [Test]
    [GameData]
    public void ItemTooltipByIdFillsFromTheItemData()
    {
        var m = NewModel();
        m.HasLocalPlayer = true;
        var tip = new ItemTooltip(m, 0);
        Assert.That(tip.FillById(11300451, 3), Is.True);
        var d = m.Tables.Items.Get(11300451);
        Assert.That(tip.Data["tooltip"], Is.EqualTo("export_common_tooltip_kindsItem"));
        Assert.That(tip.Data["itemName"], Is.EqualTo(m.Tables.ItemName(11300451)));
        Assert.That(tip.Data["itemGrade"], Is.EqualTo(3));
        Assert.That(tip.Data["tooltipAlign"], Is.EqualTo(5));
        Assert.That(tip.Data["iconPath"], Is.EqualTo(d.IconPath));
        Assert.That(tip.Data["itemMovie"], Is.EqualTo(d.Movie));
        Assert.That(tip.Data.ContainsKey("extraDescription"), Is.True);         // with a local player
        Assert.That(tip.Data.ContainsKey("itemDescription") && tip.Data.ContainsKey("itemGuideDescription"), Is.True);
        // the same rows as the item tooltip of a new item where the two agree (Item.Create takes the data's rank when nonzero:
        // KR 4, GMS2 has no property@rank so the given 3 stays; the by-id tooltip shows the rank it is given)
        int dataRank = UiDataRows.Int(UiDataRows.ItemPart(Packs(), 11300451, "property"), "rank");
        if (UiDataRows.IsKr(Packs())) Assert.That(dataRank, Is.EqualTo(4));
        var it = Item.Create(m.Tables.Items, 11300451, 3);
        Assert.That(it.Rarity, Is.EqualTo(dataRank != 0 ? dataRank : 3));
        tip = new ItemTooltip(m, 0);
        tip.FillById(11300451, it.Rarity);
        var full = new ItemTooltip(m, 0);
        full.Fill(it);
        // not "statDescription": the by-id form shows the string table's main description only (FUN_1409d6120), while a made item's tooltip
        // reads its constant option as the base stat (a made CItem has the option group, FUN_14052b130)
        foreach (var key in new[] { "itemKinds", "itemCash", "itemSkin", "itemPiece", "itemPetSkin", "extraDescription" })
            Assert.That(tip.Data.ContainsKey(key) ? Json(tip.Data[key]) : null,
                Is.EqualTo(full.Data.ContainsKey(key) ? Json(full.Data[key]) : null), key);

        tip = new ItemTooltip(m, 0x40);
        Assert.That(tip.FillById(11300451, 0), Is.True);
        Assert.That(tip.Data["itemGrade"], Is.EqualTo(1));                      // rank 0 shows grade 1
        Assert.That(tip.Data.ContainsKey("itemMovie"), Is.False);               // flag 0x40: no movie
        Assert.That(tip.Data["tooltipAlign"], Is.EqualTo(7));
        int missing = UiDataRows.MissingItemId(m.Tables.Items);
        if (UiDataRows.IsKr(Packs())) Assert.That(missing, Is.EqualTo(1));
        Assert.That(new ItemTooltip(m, 0).FillById(missing, 1), Is.False);      // no data
    }

    /// <summary>
    /// GMS2 GetEnchantStatText (GMS2_64 @0x1403acbc0) and StatusValue: sums Stat[0] + Stat[1], multiplies by float
    /// OptionRates/StatRate, formats s_word_stat_increase_near_zero when truncated to 0, and includes the bonus in the
    /// headline statDescription. Companion KMS test: <see cref="RemakeLineNeedsOptionsInTheSlotGroup"/> / TooltipTests.
    /// </summary>
    [Test]
    [GameData("gms2")]
    public void Gms2EnchantedItemTooltipUsesOptionRatesAndBaseStats()
    {
        var m = NewModel();
        m.HasLocalPlayer = true;
        var rec = new EquipItem { Id = 11300451, Uid = 10, Rarity = 3, Amount = 1, Options = ItemOptions.ForGms2() };
        rec.Options.Stat[0][0x14] = 150;
        rec.Options.Stat[1][0x14] = 50;
        rec.Enchant.Level = 1;
        rec.Enchant.Options[0x14] = 0;
        rec.Enchant.OptionRates[0x14] = 0.05f;
        var tip = Tip(m, rec);
        string status = (string)tip.Data["itemStatus"];
        string plus10 = Ms2.Quest.ClientFormat.Format(m.Tables.ItemOptions.StatValueText(0x14), 10);
        string nearZero = Ms2.Quest.ClientFormat.Format(m.Tables.Common("s_word_stat_increase_near_zero"), m.Tables.StatName(0x14));
        Assert.That(status, Does.Contain(plus10));
        Assert.That(status, Does.Not.Contain(nearZero));
        var desc = (Dictionary<string, object>)tip.Data["statDescription"];
        // the static group is in the row too (@0x140538520). 1.05 is just below itself as a single, and the client cuts 209.99999 to 209
        Assert.That((string)desc["min"], Is.EqualTo("209"));
        Assert.That((string)desc["max"], Is.EqualTo("209"));

        // Limit break with float StatRate also scales (Stat[0] + Stat[1]) * rate in headline stat
        rec.LimitBreak.Level = 1;
        rec.LimitBreak.Stat[0x14] = 0;
        rec.LimitBreak.StatRate[0x14] = 0.05f;
        var lbTip = Tip(m, rec);
        var lbDesc = (Dictionary<string, object>)lbTip.Data["statDescription"];
        Assert.That((string)lbDesc["min"], Is.EqualTo("220"));
        Assert.That((string)lbDesc["max"], Is.EqualTo("220"));

        // Small base stat where (long)(base * rate) == 0 emits s_word_stat_increase_near_zero
        var tiny = new EquipItem { Id = 11300451, Uid = 11, Rarity = 3, Amount = 1, Options = ItemOptions.ForGms2() };
        tiny.Options.Stat[0][0x14] = 10;
        tiny.Enchant.Level = 1;
        tiny.Enchant.Options[0x14] = 0;
        tiny.Enchant.OptionRates[0x14] = 0.05f;
        Assert.That((string)Tip(m, tiny).Data["itemStatus"], Does.Contain(nearZero));
    }

    static string Json(object v) => System.Text.Json.JsonSerializer.Serialize(v);
}
