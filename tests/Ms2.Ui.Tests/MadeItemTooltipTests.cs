using Ms2.Formats.World;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;
using static Ms2.Ui.Tests.DungeonRoomPanelTests;

namespace Ms2.Ui.Tests;

/// <summary>The tooltip of an item the dungeon rooms preview, made from its data alone (needs MS2_DATA).</summary>
[DataFixture]
public class MadeItemTooltipTests
{
    /// <summary>
    /// A made CItem has its constant option (FUN_14052b130 -> CItemStatus::GenerateOptions -> CItemOptionTable::CreateOption), so the
    /// tooltip's main stat row shows the weapon's base attack, not 0. Every previewed weapon whose constant option has an attack: the row's
    /// minimum is not "0" (and holds the value where it is under a thousand).
    /// </summary>
    [Test]
    [GameData]
    public void AMadeWeaponsTooltipShowsItsConstantAttack()
    {
        var t = Tables();
        var model = new UiModel(t);
        var seen = new HashSet<int>();
        int weapons = 0;
        foreach (var room in t.DungeonRooms.RoomList)
            foreach (bool boxes in new[] { false, true })
                foreach (var entry in DungeonRoomInfoPanel.PreviewItems(t, room, 10, 60, null, boxes))
                {
                    if (boxes && entry.Rank == 0) continue;               // a global drop row without PackageUIShowGrade: only the debug keys list the boxes of a room with a preview row
                    if (!seen.Add(entry.ItemId)) continue;
                    var item = Item.Create(t.Items, entry.ItemId, entry.Rank);
                    var d = item?.Data;
                    if (d == null || d.Type != 1 || !(d.EquipSubtype is >= 0x1e and <= 0x22 or >= 0x32 and <= 0x38) || d.ConstantId == 0) continue;
                    if (!t.ItemOptions.HasConstantSource(d)) continue;      // no row for its code and no pick row: nothing to resolve from
                    var c = t.ItemOptions.ConstantOptions(d, item.Rarity);
                    int min = c.HasValue ? c.Value.Stat.GetValueOrDefault(0x1b) : 0;
                    Assert.That(min, Is.GreaterThan(0), $"item {entry.ItemId} rank {item.Rarity} min attack");
                    var tip = new ItemTooltip(model, 0x200);
                    Assert.That(tip.Fill(item), Is.True);
                    var row = (Dictionary<string, object>) tip.Data["statDescription"];
                    weapons++;
                    Assert.That((string) row["min"], Is.Not.EqualTo("0"), "item " + entry.ItemId + " min attack " + min);
                    if (min < 1000) Assert.That((string) row["min"], Does.Contain(min.ToString()), "item " + entry.ItemId);
                }
        TestContext.Out.WriteLine($"previewed weapons with a constant attack: {weapons}");
        if (weapons == 0) Assert.Ignore("this data previews no weapon with a constant attack");
    }

    /// <summary>
    /// A made pet has level 1 (m_cc of the CItem constructor @0x140523983), so its constant options show what they are: at level 1 the step
    /// per level counts no time. Every pet item whose tooltip lists a constant option, against the same pet with a record of level 1 and of 2.
    /// </summary>
    [Test]
    [GameData]
    public void AMadePetsConstantOptionsAreThoseOfLevelOne()
    {
        var t = Tables();
        var model = new UiModel(t);
        int pets = 0, grow = 0;
        foreach (var id in t.Pets.Ids)
        {
            if (t.Pets.Find(id) is not { } row || t.Items.Get((int)row.GetItemId()) is not { IsPetItem: true } d) continue;
            var made = Item.Create(d, 4);
            if (t.ItemOptions.ConstantOptionValues(d, made.Rarity).Count == 0) continue;
            string At(int level)
            {
                var it = Item.Create(d, 4);
                it.Record = new ItemTooltip(model, 0).MadeRecord(it);
                it.Record.PetLevel = level;
                return new ItemTooltip(model, 0).OptionDescription(it);
            }
            Assert.That(new ItemTooltip(model, 0).OptionDescription(made), Is.EqualTo(At(1)), "pet item " + d.Id);
            pets++;
            if (At(2) != At(1)) grow++;
        }
        TestContext.Out.WriteLine($"{pets} pets, {grow} of them with an option that grows");
        Assert.That(grow, Is.GreaterThan(0));
    }

    /// <summary>
    /// createType 3 constant option values (ItemOptionConstant::LoadLuaValues @0x1405d3490, ItemOptionValueRef::FUN_1405ce670
    /// @0x1405ce670, itemoptiondata_2.cpp:339-1366): Featherlight Runic Blade (15400068, rank 4, subtype 0x36, optionLevel 30,
    /// recommendJobs 90, constantID 154010201) computes wapmin=285, wapmax=488, hp=38, map=6 from the client formulas, and
    /// its tooltip displays 285 and 488 instead of 0. Companion GMS2 test: <see cref="Gms2FeatherlightRunicBladeConstantOptionsLoad"/>.
    /// </summary>
    [Test]
    [GameData("kms")]
    public void CreateType3FeatherlightRunicBladeMatchesClientFormula()
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the KMS item 15400068 (option level 30) and its constant option rows");
        var t = Tables();
        var model = new UiModel(t);
        var item = Item.Create(t.Items, 15400068, 4);
        Assert.That(item, Is.Not.Null);
        Assert.That(item.Data.OptionLevel, Is.EqualTo(30));
        var c = t.ItemOptions.ConstantOptions(item.Data, 4);
        Assert.That(c.HasValue, Is.True);
        Assert.That(c.Value.Stat, Is.EqualTo(new Dictionary<int, int>
        {
            [0x1b] = 285,
            [0x1c] = 488,
            [4] = 38,
            [0x18] = 6,
        }));
        var tip = new ItemTooltip(model, 0x200);
        Assert.That(tip.Fill(item), Is.True);
        var row = (Dictionary<string, object>)tip.Data["statDescription"];
        Assert.That((string)row["min"], Is.EqualTo("285"));
        Assert.That((string)row["max"], Is.EqualTo("488"));
    }

    /// <summary>
    /// Whole list: every weapon item (equipment subtypes 0x1e-0x22 and 0x32-0x38) of the data set resolves a min and max constant attack at
    /// its rank (<see cref="ItemData.Rank"/>, else the top rank 6), or has no source for one. KMS: every weapon with a constant code that
    /// has rows resolves. GMS2: a weapon whose constant code has no row (itemoption/constant/ and rank/) and whose constantMakeType is 2
    /// takes the attack from table/itemoptionpick.xml (its optionID: the same "wapmin,1,wapmax,1" name and index pairs the KMS createType 3
    /// rows hold), 13250290 among them. The rest have no attack in the data and none is bad:
    /// "empty rows" are the skins (property skin="1", optionID 0: their code's rows hold no value, so no attack is right: do not
    /// widen the fallback to them); "no source" are weapons whose optionID is 0 or has no pick row, or whose constantMakeType is not 2.
    /// The GMS2 rule is the client's: ItemOptionData::FUN_1403540c0 (0x1403540c0) gives the optionID for make type 2, else the constant
    /// code, and CItemOptionTable::MakeGroup (0x14038d490) takes the row of just the item's grade.
    /// </summary>
    [Test]
    [GameData]
    [DataCase("MS2_DATA", 2000)]
    [DataCase("MS2_GMS2_DATA", 3000)]
    public void EveryWeaponResolvesConstantAttackOrHasNoSource(string variable, int minResolved)
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the KMS weapon counts");
        var packs = TestData.Packs(DataSets.Dir());
        var t = Tables();
        var failing = new List<string>();
        int w = 0, ok = 0, none = 0, empty = 0, notSkin = 0, noPickRow = 0;
        foreach (int id in ItemFunctionSweepTests.ItemIds(packs))
        {
            var d = t.Items.Get(id);
            if (d == null || d.Type != 1 || !(d.EquipSubtype is >= 0x1e and <= 0x22 or >= 0x32 and <= 0x38)) continue;
            w++;
            if (!t.ItemOptions.HasConstantSource(d))
            {
                none++;
                // a weapon the pick route would serve (optionID, makeType 2) with no pick row: the data's own gap, named by the report
                if (d.OptionId != 0 && d.ConstantMakeType == 2) noPickRow++;
                continue;
            }
            var c = t.ItemOptions.ConstantOptions(d, d.Rank > 0 ? d.Rank : d.IsGms2File ? 4 : 6);     // the GMS2 rows end at grade 5
            if (c.HasValue && c.Value.Stat.GetValueOrDefault(0x1b) > 0 && c.Value.Stat.GetValueOrDefault(0x1c) > 0) ok++;
            else if (c.HasValue && c.Value.Stat.Count == 0 && c.Value.Special.Count == 0)      // the data's rows for its code hold no value
            {
                empty++;
                if (!(d.Skin != 0 && d.OptionId == 0)) notSkin++;
            }
            else if (failing.Count < 20) failing.Add($"{id} (constant {d.ConstantId}, optionID {d.OptionId})");
        }
        int bad = w - ok - none - empty;
        TestContext.Out.WriteLine($"weapons {w}, resolved {ok}, no source {none}, empty rows {empty} ({notSkin} not skins), makeType 2 without a pick row {noPickRow}, bad {bad}: {string.Join(", ", failing)}");
        Assert.That(bad, Is.Zero, string.Join(", ", failing));
        Assert.That(noPickRow, Is.LessThanOrEqualTo(10), "makeType 2 weapons without a pick row stay a handful");
        Assert.That(notSkin, Is.Zero, "every weapon with empty rows is a skin");
        Assert.That(ok, Is.GreaterThanOrEqualTo(minResolved));
    }

    /// <summary>Companion GMS2 test for <see cref="CreateType3FeatherlightRunicBladeMatchesClientFormula"/>.</summary>
    [Test]
    [GameData("gms2")]
    public void Gms2FeatherlightRunicBladeConstantOptionsLoad()
    {
        var t = Tables();
        var model = new UiModel(t);
        var item = Item.Create(t.Items, 15400068, 4);
        if (item == null) Assert.Ignore("this data has no item 15400068");
        var c = t.ItemOptions.ConstantOptions(item.Data, 4);
        Assert.That(c.HasValue, Is.True);
        Assert.That(c.Value.Stat.GetValueOrDefault(0x1b), Is.GreaterThan(0));
        var tip = new ItemTooltip(model, 0x200);
        Assert.That(tip.Fill(item), Is.True);
        var row = (Dictionary<string, object>)tip.Data["statDescription"];
        Assert.That((string)row["min"], Is.Not.EqualTo("0"));
    }

    /// <summary>
    /// Whole-list check for createType 3 constant options (itemoptiondata_2.cpp:339-1366): every previewed dungeon weapon
    /// with a constantID resolves non-null constant options with a non-zero min and max attack (including every shared
    /// createType 3 constant code). Companion GMS2 test: <see cref="AMadeWeaponsTooltipShowsItsConstantAttack"/>.
    /// </summary>
    [Test]
    [GameData]
    public void EveryPreviewedWeaponResolvesCreateType3ConstantAttack()
    {
        var t = Tables();
        var seen = new HashSet<int>();
        int checkedCount = 0;
        foreach (var room in t.DungeonRooms.RoomList)
            foreach (bool boxes in new[] { false, true })
                foreach (var entry in DungeonRoomInfoPanel.PreviewItems(t, room, 10, 60, null, boxes))
                {
                    if (boxes && entry.Rank == 0) continue;               // a global drop row without PackageUIShowGrade: only the debug keys list the boxes of a room with a preview row
                    if (!seen.Add(entry.ItemId)) continue;
                    var item = Item.Create(t.Items, entry.ItemId, entry.Rank);
                    var d = item?.Data;
                    if (d == null || d.Type != 1 || !(d.EquipSubtype is >= 0x1e and <= 0x22 or >= 0x32 and <= 0x38) || d.ConstantId == 0) continue;
                    if (!t.ItemOptions.HasConstantSource(d)) continue;      // GMS2 weapons of code 1/3/4: no row to resolve from (see the whole-list sweep)
                    var c = t.ItemOptions.ConstantOptions(d, item.Rarity);
                    Assert.That(c.HasValue, Is.True, $"item {entry.ItemId} rank {item.Rarity} constantID {d.ConstantId}");
                    Assert.That(c.Value.Stat.GetValueOrDefault(0x1b), Is.GreaterThan(0), $"item {entry.ItemId} min attack");
                    Assert.That(c.Value.Stat.GetValueOrDefault(0x1c), Is.GreaterThan(0), $"item {entry.ItemId} max attack");
                    checkedCount++;
                }
        TestContext.Out.WriteLine($"previewed weapons checked (including createType 3): {checkedCount}");
        Assert.That(checkedCount, Is.GreaterThanOrEqualTo(60));
    }

    /// <summary>
    /// GMS2 item 13250290 (optionID 132010101, no row for its constant code) takes its attack from the pick table's
    /// "wapmin,1,wapmax,1" pair (see <see cref="EveryWeaponResolvesConstantAttackOrHasNoSource"/>): its tooltip showed 0 and 0.
    /// </summary>
    [Test]
    [GameData("gms2")]
    public void Gms2WeaponWithOnlyAPickRowShowsItsConstantAttack()
    {
        var t = Tables();
        var model = new UiModel(t);
        var item = Item.Create(t.Items, 13250290, 4);
        if (item == null) Assert.Ignore("this data has no item 13250290");
        Assert.That(t.ItemOptions.HasConstantSource(item.Data), Is.True);
        var c = t.ItemOptions.ConstantOptions(item.Data, 4);
        Assert.That(c.Value.Stat.GetValueOrDefault(0x1b), Is.GreaterThan(0));
        Assert.That(c.Value.Stat.GetValueOrDefault(0x1c), Is.GreaterThan(c.Value.Stat.GetValueOrDefault(0x1b)));
        var tip = new ItemTooltip(model, 0x200);
        Assert.That(tip.Fill(item), Is.True);
        var row = (Dictionary<string, object>)tip.Data["statDescription"];
        Assert.That((string)row["min"], Is.Not.EqualTo("0"));
        Assert.That((string)row["max"], Is.Not.EqualTo("0"));
    }

    /// <summary>
    /// GMS2 item 13100000 has a pick row for its optionID but constantMakeType 0, and no row for its constant code: the pick route is
    /// for constantMakeType 2 only (ItemOptionData::FUN_1403540c0, GMS2_64 0x1403540c0), so it has no source.
    /// </summary>
    [Test]
    [GameData("gms2")]
    public void Gms2WeaponWithAPickRowButMakeTypeZeroHasNoConstantSource()
    {
        var t = Tables();
        var d = t.Items.Get(13100000);
        if (d == null) Assert.Ignore("this data has no item 13100000");
        Assert.That(d.ConstantMakeType, Is.Zero);
        Assert.That(t.ItemOptions.HasPickRowIgnoringMakeType(d), Is.True, "the item has a pick row, so only its makeType leaves it without a source");
        Assert.That(t.ItemOptions.HasConstantSource(d), Is.False);
        Assert.That(t.ItemOptions.ConstantOptions(d, 4)?.Stat.GetValueOrDefault(0x1b) ?? 0, Is.Zero);
    }

    /// <summary>
    /// Whole-list sweep over every KMS item whose constantID has a createType 3 rank in table/itemoptionconstant.xml:
    /// ConstantOptions returns a non-null table (never null as before LoadLuaValues was ported) and every weapon in that
    /// set resolves positive min and max attack. Companion GMS2 test: <see cref="Gms2FeatherlightRunicBladeConstantOptionsLoad"/>.
    /// </summary>
    [Test]
    [GameData("kms")]
    public void EveryCreateType3ConstantItemResolvesWithoutNull()
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("GMS2 data has no table/itemoptionconstant.xml");
        var packs = TestData.Packs(DataSets.Dir());
        var root = GameStrings.Parse(packs.Read("Xml", "table/itemoptionconstant.xml")).Root;
        var ct3Codes = new HashSet<int>();
        foreach (var opt in root.Elements("option"))
            foreach (var r in opt.Elements("rank"))
                if ((string)r.Attribute("createType") == "3")
                    ct3Codes.Add(ItemData.Atoi((string)opt.Attribute("code") ?? "0"));
        var t = Tables();
        int items = 0, weapons = 0;
        foreach (int id in ItemFunctionSweepTests.ItemIds(packs).Distinct())
        {
            var d = t.Items.Get(id);
            if (d == null || d.ConstantId == 0 || !ct3Codes.Contains(d.ConstantId)) continue;
            int rank = d.Rank != 0 ? d.Rank : 1;
            var c = t.ItemOptions.ConstantOptions(d, rank);
            Assert.That(c.HasValue, Is.True, $"item {id} rank {rank} constantID {d.ConstantId}");
            items++;
            if (d.Type == 1 && d.EquipSubtype is >= 0x1e and <= 0x22 or >= 0x32 and <= 0x38)
            {
                Assert.That(c.Value.Stat.GetValueOrDefault(0x1b), Is.GreaterThan(0), $"weapon {id} wapmin");
                Assert.That(c.Value.Stat.GetValueOrDefault(0x1c), Is.GreaterThan(0), $"weapon {id} wapmax");
                weapons++;
            }
        }
        TestContext.Out.WriteLine($"createType 3 codes: {ct3Codes.Count}, items: {items}, weapons: {weapons}");
        Assert.That(items, Is.GreaterThanOrEqualTo(350));
    }

    /// <summary>
    /// A made item's tooltip rolls group 2 random options via CItemStatus::GenerateOptions (@0x1406306f0) ->
    /// CItemOptionTable::CreateOption (@0x1405f4ff0) with Unk_Random(0): Featherlight Runic Blade (15400068, rank 4)
    /// includes its rolled Fire Damage +4.4% (special 0x13 = 44) in itemStatus. Companion GMS2 test:
    /// <see cref="Gms2RandomOptionRollReturnsEmpty"/>.
    /// </summary>
    [Test]
    [GameData("kms")]
    public void MadeItemTooltipIncludesRolledRandomOptions()
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the KMS item 15400068's random option rows");
        var t = Tables();
        var model = new UiModel(t);
        var item = Item.Create(t.Items, 15400068, 4);
        Assert.That(item, Is.Not.Null);
        var tip = new ItemTooltip(model, 0x200);
        Assert.That(tip.Fill(item), Is.True);
        string status = (string)tip.Data["itemStatus"];
        string fireText = Ms2.Quest.ClientFormat.Format(t.ItemOptions.SpecialValueText(0x13), 4.4f);
        Assert.That(status, Does.Contain(fireText));
    }

    /// <summary>
    /// Seeded random option roll (CItemStatus::GenerateOptions @0x1406306f0 -> CItemOptionTable::CreateOption @0x1405f4ff0
    /// -> ItemOptionRandom::RollOptions @0x1405d3f70, itemoptiondata_2.cpp:1760, :2283, :2649) with Unk_Random(seed)
    /// (questmasktable.cpp:400-461): pins 15400068 (randomID 15400005, statGroup 1, SpecialAbilityGroup) for seeds 0, 1, 42,
    /// a statGroup 2 row without exclusive entries (randomID 11300001, seed 0), and a statGroup 2 exclusive-armor row
    /// (randomID 11300015, seed 0, exercising pickerArmor and pickerArmor-before-pickerSpecial precedence). Companion GMS2 test:
    /// <see cref="Gms2RandomOptionRollReturnsEmpty"/>.
    /// </summary>
    [Test]
    [GameData("kms")]
    public void SeededRandomOptionRollMatchesClientUnkRandom()
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the KMS item 15400068's random option rows");
        var t = Tables();
        var blade = t.Items.Get(15400068);
        Assert.That(blade, Is.Not.Null);

        var (s0, sp0) = t.ItemOptions.RollRandomOptions(blade, 4, seed: 0);
        Assert.That(s0, Is.EqualTo(new Dictionary<int, int> { [0x18] = 6 }));
        Assert.That(sp0, Is.EqualTo(new Dictionary<int, int> { [0x13] = 44 }));

        var (s1, sp1) = t.ItemOptions.RollRandomOptions(blade, 4, seed: 1);
        Assert.That(s1, Is.EqualTo(new Dictionary<int, int> { [1] = 18, [2] = 16 }));
        Assert.That(sp1, Is.Empty);

        var (s42, sp42) = t.ItemOptions.RollRandomOptions(blade, 4, seed: 42);
        Assert.That(s42, Is.Empty);
        Assert.That(sp42, Is.EqualTo(new Dictionary<int, int> { [0x1a] = 80, [0x13] = 44 }));

        // statGroup 2 row with no exclusive options (randomID 11300001, seed 0)
        var armor = new ItemData { Id = 11300001, RandomId = 11300001 };
        var (as0, asp0) = t.ItemOptions.RollRandomOptions(armor, 4, seed: 0);
        Assert.That(as0, Is.Empty);
        Assert.That(asp0, Is.EqualTo(new Dictionary<int, int> { [33] = 5, [37] = 12 }));

        // statGroup 2 exclusive-armor path (randomID 11300015 has 7 exclusive options in pickerArmor; seed 0 rolls str=6, darkdamagereduce=5;
        // without statGroup == 2 it would roll stat={}, special={38: 12, 31: 5})
        var exclArmor = new ItemData { Id = 11300015, RandomId = 11300015 };
        var (es0, esp0) = t.ItemOptions.RollRandomOptions(exclArmor, 4, seed: 0);
        Assert.That(es0, Is.EqualTo(new Dictionary<int, int> { [0] = 6 }));
        Assert.That(esp0, Is.EqualTo(new Dictionary<int, int> { [31] = 5 }));
    }

    /// <summary>Companion GMS2 test for <see cref="SeededRandomOptionRollMatchesClientUnkRandom"/>.</summary>
    [Test]
    [GameData("gms2")]
    public void Gms2RandomOptionRollReturnsEmpty()
    {
        var t = Tables();
        var item = t.Items.Get(15400068);
        if (item == null) Assert.Ignore("this data has no item 15400068");
        var (stat, special) = t.ItemOptions.RollRandomOptions(item, 4, seed: 0);
        Assert.That(stat, Is.Empty);
        Assert.That(special, Is.Empty);
    }
}
