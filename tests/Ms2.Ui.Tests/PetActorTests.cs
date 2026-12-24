using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>CPet::FUN_140b10150 (the pet option hide, unit_140b0f4c0_petactor.cpp:390) and FUN_140b10c80 (the name, :595).</summary>
[DataFixture]
public class PetActorTests
{
    /// <summary>The idle sub 0x11 plays "Revive_A" (StateIdlePet::PlayReviveAnimation, stateidle.cpp:974-979) by name, so a pet whose
    /// body has no sequence of that name shows nothing: the whole list of the pet rows (the summonable pets and the battle pets
    /// of the table) counted by whether the model has it, and every pet that does is read from its KFM.</summary>
    [Test]
    [GameData]
    public void SomePetModelsHaveTheReviveSequenceAndTheRestShowNothing()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var pets = new PetDataTable(packs);
        var npcs = new NpcTable(packs);
        var entries = new Dictionary<string, string>();
        foreach (var e in packs.List("Resource/Model/Npc"))
            if (e.EndsWith(".kfm", StringComparison.OrdinalIgnoreCase)) entries[Path.GetFileNameWithoutExtension(e).ToLowerInvariant()] = e;
        int checkedPets = 0, withIt = 0;
        foreach (var id in pets.Ids)
        {
            var row = npcs.Find((int)pets.Find(id).NpcId);
            if (row?.Kfm == null || !entries.TryGetValue(row.Kfm.ToLowerInvariant(), out var entry)) continue;
            checkedPets++;
            if (KfmFile.Load(packs, "Resource/Model/Npc", entry).ByName(PetActor.ReviveSequence) != null) withIt++;
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: {checkedPets} pets with a model, {withIt} have {PetActor.ReviveSequence}");
        Assert.That(checkedPets, Is.GreaterThan(0));
        Assert.That(withIt, Is.GreaterThan(0), "no pet model has the sequence: the name is wrong");
    }

    /// <summary>Every pet a map can bring (table/petspawninfo.xml) and every other taming pet of the pet table: a wild one, whose
    /// packet carries no name, has a tag wherever its npc row asks for one. The npc name table has none of them, so the row's name
    /// alone would give no tag. The spawn list also names pets that were never released: they have no row in the pet table (and no
    /// name), so there is nothing to spawn.</summary>
    [Test]
    [GameData]
    public void EveryWildPetHasATagWithItsPetTableName()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var npcs = new NpcTable(packs, "en");
        var spawned = GameStrings.Parse(packs.Read("Xml", "table/petspawninfo.xml")).Root.Elements("SpawnInfo")
            .Select(e => (int)e.Attribute("petID")).ToHashSet();
        int unreleased = spawned.RemoveWhere(id => tables.Pets.Find((uint)id) == null);
        Assert.That(spawned, Does.Contain(61000002).And.Count.GreaterThan(20));
        var wild = spawned.Concat(tables.Pets.Ids.Where(id => tables.Pets.Find(id).TamingGroupId != 0).Select(id => (int)id)).Distinct().Order().ToList();
        string prefix = tables.Common("s_pet_tamingnpc_default_perfix_name"), full = tables.Common("s_pet_tamingnpc_max_perfix_name");
        int tagged = 0, rowNamed = 0, withoutTag = 0;
        var untagged = new List<string>();
        foreach (int id in wild)
        {
            var row = npcs.Find((int)tables.Pets.Find((uint)id).NpcId);
            if (row == null) { untagged.Add($"{id}: no npc row"); continue; }
            if (!row.Nametag) { withoutTag++; continue; }
            if (!string.IsNullOrEmpty(row.Name)) rowNamed++;
            string petName = tables.StringTableText(PetActor.PetNameTable, id);
            string name = PetActor.TagName(row.Name, row.Nametag, true, "", petName, 0, false, tables.Common);
            string max = PetActor.TagName(row.Name, row.Nametag, true, "", petName, 0, true, tables.Common);
            if (petName.Length == 0 || name == null || !name.Contains(petName) || !name.Contains(prefix) || !max.Contains(petName) || !max.Contains(full))
                untagged.Add($"{id}: '{petName}' '{name}' '{max}'");
            else tagged++;
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: {wild.Count} wild pets ({spawned.Count} in the spawn list, {unreleased} more of it without a pet row), {tagged} tagged, {rowNamed} named by their npc row, {withoutTag} with a row without a tag; missing: {string.Join("; ", untagged)}");
        Assert.That(untagged, Is.Empty);
        Assert.That(withoutTag, Is.Zero);
    }

    [Test]
    public void ATagIsRuledOutOnlyWhenThePetsAndTheRowsNamesAreBothEmpty()
    {
        string Common(string key) => key == "s_pet_tamingnpc_name" ? "{0} {1}" : key == "s_pet_tamingnpc_max_perfix_name" ? "Docile" : "Hungry";
        Assert.That(PetActor.TagName(null, true, true, "", "Slime", 0, false, Common), Is.EqualTo("Hungry Slime"));
        Assert.That(PetActor.TagName(null, true, true, "", "Slime", 0, true, Common), Is.EqualTo("Docile Slime"));
        Assert.That(PetActor.TagName(null, true, true, "", "Slime", 9, false, Common), Is.EqualTo("Slime"), "an owned pet");
        Assert.That(PetActor.TagName(null, true, true, "Bibi", "Slime", 9, false, Common), Is.EqualTo("Bibi"), "a named one");
        Assert.That(PetActor.TagName("Row", true, true, "", "", 0, false, Common), Is.EqualTo("Row"));
        Assert.That(PetActor.TagName(null, true, true, "", "", 0, false, Common), Is.Null);
        Assert.That(PetActor.TagName("Row", false, true, "", "Slime", 0, false, Common), Is.Null, "a row without a name tag");
        Assert.That(PetActor.TagName("Row", true, false, null, null, 0, false, Common), Is.EqualTo("Row"), "a plain npc");
        Assert.That(PetActor.TagName("", true, false, null, null, 0, false, Common), Is.Null);
    }

    [Test]
    public void ThePetTombSoundNeedsTheFlagThePetItsShowingAndTheOwner()
    {
        Assert.That(PetActor.TombSound, Is.EqualTo("ms2sound/sound/system/02100201"));
        Assert.That(PetActor.RemoveSound, Is.EqualTo("ms2sound/sound/system/02100200"));
        Assert.That(PetActor.TombSoundPlays(true, 100, true, true), Is.True);
        Assert.That(PetActor.TombSoundPlays(false, 100, true, true), Is.False);
        Assert.That(PetActor.TombSoundPlays(true, 0, true, true), Is.False);
        Assert.That(PetActor.TombSoundPlays(true, 100, false, true), Is.False);
        Assert.That(PetActor.TombSoundPlays(true, 100, true, false), Is.False);
    }

    [Test]
    public void APetIsAlwaysOnTheFriendlyTeamWhateverItsSkinRow()
    {
        // CPet::vfunc_116 returns 1; a plain npc keeps its row's friendly (0 a monster, 2 a talk npc)
        Assert.That(PetActor.Team, Is.EqualTo(1));
        Assert.That(PetActor.TeamOf(true, 0), Is.EqualTo(1));
        Assert.That(PetActor.TeamOf(true, 2), Is.EqualTo(1));
        Assert.That(PetActor.TeamOf(false, 0), Is.EqualTo(0));
        Assert.That(PetActor.TeamOf(false, 2), Is.EqualTo(2));
    }

    [Test]
    public void APetWithoutAnOwnerIsNeverHiddenByTheOptions()
    {
        for (int bits = 0; bits < 16; bits++)
            Assert.That(PetActor.Hidden(false, (bits & 1) != 0, (bits & 2) != 0, (bits & 4) != 0, (bits & 8) != 0), Is.False, $"bits {bits}");
    }

    [Test]
    public void HideMyPetHidesTheOwnPetsOnlyAndTheOthersSwitchTheOthers()
    {
        Assert.That(PetActor.Hidden(true, true, true, false, false), Is.True);
        Assert.That(PetActor.Hidden(true, false, true, false, false), Is.False);
        Assert.That(PetActor.Hidden(true, false, false, true, false), Is.True);
        Assert.That(PetActor.Hidden(true, true, false, true, false), Is.False);
        Assert.That(PetActor.Hidden(true, true, false, false, false), Is.False);
    }

    [Test]
    public void AHideReasonHidesAPetWithAnOwnerWhateverTheOptions()
    {
        for (int bits = 0; bits < 8; bits++)
            Assert.That(PetActor.Hidden(true, (bits & 1) != 0, (bits & 2) != 0, (bits & 4) != 0, true), Is.True, $"bits {bits}");
    }

    [Test]
    public void TheOthersSwitchIsShowOnlyMyPetOnKmsAndHideOtherPetOnGms2()
    {
        Assert.That(PetActor.HideOtherPets(false, true, false), Is.True);
        Assert.That(PetActor.HideOtherPets(false, false, true), Is.False);
        Assert.That(PetActor.HideOtherPets(true, false, true), Is.True);
        Assert.That(PetActor.HideOtherPets(true, true, false), Is.False);
    }

    [Test]
    public void ShowOnlyMyPetOnGms2KeepsAnotherPcsPetDrawnButSilent()
    {
        bool hidden = PetActor.Hidden(true, false, false, PetActor.HideOtherPets(true, true, false), false);
        Assert.That(hidden, Is.False);
        Assert.That(PetActor.Shown(hidden, false, true), Is.False);
        Assert.That(PetActor.Shown(hidden, true, true), Is.True);
        Assert.That(PetActor.Shown(true, true, false), Is.False);
        Assert.That(PetActor.Shown(false, false, false), Is.True);
    }

    static string Common(string key) => key switch
    {
        "s_pet_tamingnpc_name" => "{0} {1}",
        "s_pet_tamingnpc_default_perfix_name" => "wild",
        "s_pet_tamingnpc_max_perfix_name" => "tame",
        _ => "",
    };

    [Test]
    public void TheTagTakesThePacketsNameThenTheTablesName()
    {
        Assert.That(PetActor.TagText("Rex", "Table", true, 7, false, Common), Is.EqualTo("Rex"));
        Assert.That(PetActor.TagText("", "Table", true, 7, false, Common), Is.EqualTo("Table"));
        Assert.That(PetActor.TagText(null, "Table", true, 7, false, Common), Is.EqualTo("Table"));
    }

    [Test]
    public void NoNameOrARowWithoutANameTagLeavesTheRowsTag()
    {
        Assert.That(PetActor.TagText("", "", true, 7, false, Common), Is.Null);
        Assert.That(PetActor.TagText(null, null, true, 7, false, Common), Is.Null);
        Assert.That(PetActor.TagText("Rex", "Table", false, 7, false, Common), Is.Null);
    }

    [Test]
    public void APetWithoutAnOwnerIsAWildOrTamedTamingNpc()
    {
        Assert.That(PetActor.TagText("Rex", "", true, 0, false, Common), Is.EqualTo("wild Rex"));
        Assert.That(PetActor.TagText("Rex", "", true, 0, true, Common), Is.EqualTo("tame Rex"));
    }

    /// <summary>CPet::vfunc_89 (@0x140b0fca0): the pet row's nameTagOffsetY is on every pet's tag, and a worn pet skin gem's row
    /// replaces it when the table has one. Every pet row of the table, and every row as the gem's, on both data sets.</summary>
    [Test]
    [GameData]
    public void ThePetRowSetsTheTagOffsetAndTheWornSkinGemsRowReplacesIt()
    {
        var pets = new PetDataTable(TestData.Packs(DataSets.Dir()));
        var ids = pets.Ids.ToList();
        Assert.That(ids, Is.Not.Empty);
        Assert.That(ids.Select(i => pets.Find(i).NameTagOffsetY).Distinct().Count(), Is.GreaterThan(1), "the rows differ, so the offset is worth reading");
        uint other = ids.First(i => pets.Find(i).NameTagOffsetY != pets.Find(ids[0]).NameTagOffsetY);
        foreach (var id in ids)
        {
            Assert.That(PetActor.TagRowOffset(pets, (int)id, 0), Is.EqualTo(pets.Find(id).NameTagOffsetY), $"pet {id}");
            Assert.That(PetActor.TagRowOffset(pets, (int)id, (int)other), Is.EqualTo(pets.Find(other).NameTagOffsetY), $"pet {id} in skin {other}");
            Assert.That(PetActor.TagRowOffset(pets, (int)id, -5), Is.EqualTo(pets.Find(id).NameTagOffsetY), $"pet {id}: a skin id with no row keeps its own");
        }
        Assert.That(PetActor.TagRowOffset(pets, -5, 0), Is.EqualTo(0f), "no row of its own");
        Assert.That(PetActor.TagRowOffset(pets, -5, (int)other), Is.EqualTo(pets.Find(other).NameTagOffsetY));
        Assert.That(PetActor.TagRowOffset(null, 1, 2), Is.EqualTo(0f));
    }

    /// <summary>PC::GetPetSkinGem: the worn type 11 gem's pet id, only while the PC can use the item.</summary>
    [Test]
    public void TheWornPetSkinGemGivesItsPetId()
    {
        bool canUse = true;
        var g = new Ms2.Ui.Hud.GemEquip(new Ms2.Ui.Hud.ChatBalloonController(), new Ms2.Ui.Hud.ChatBalloonController.Actor { ObjectId = 7, IsPc = true }) { CanUse = _ => canUse };
        Assert.That(g.WornPetSkinId(), Is.EqualTo(0));
        g.Equip(PetActor.PetSkinGemType, new Ms2.Ui.Hud.GemEquip.Gem(1, 5) { Record = new Ms2.Net.Packets.EquipItem { GemPetId = 77 } });
        Assert.That(g.WornPetSkinId(), Is.EqualTo(77));
        canUse = false;
        Assert.That(g.WornPetSkinId(), Is.EqualTo(0));
        canUse = true;
        g.Remove(PetActor.PetSkinGemType);
        Assert.That(g.WornPetSkinId(), Is.EqualTo(0));
    }
}
