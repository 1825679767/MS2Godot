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

    [Test]
    public void ThePetTombSoundNeedsTheFlagThePetItsShowingAndTheOwner()
    {
        Assert.That(PetActor.TombSound, Is.EqualTo("ms2sound/sound/system/02100201"));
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
