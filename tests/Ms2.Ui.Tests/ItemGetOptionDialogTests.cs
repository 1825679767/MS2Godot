using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>UIItemGetOptionDialog (uiitemgetoptiondialog.cpp) over its movie (needs MS2_DATA): the load from the character's
/// auto-loot options, the check boxes and the grade row, the features' hidden boxes, the OK's copy and save.</summary>
[DataFixture]
public class ItemGetOptionDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static void Packs()
    {
        if (packs != null) return;
        var d = DataSets.Dir();
        packs = TestData.Packs(d);
        src = TestData.Movies(packs);
    }

    static (ItemGetOptionDialogController c, UiHost host, GameOption.AutoLoot saved, List<string> saves) Open(GameOption.AutoLoot saved, Func<int, bool> feature = null, bool cn = false)
    {
        Packs();
        var saves = new List<string>();
        var c = new ItemGetOptionDialogController { Saved = () => saved, SaveCharacterSettings = () => saves.Add("save"), Feature = feature ?? (_ => true), RegionCn = () => cn };
        if (!DataMovies.Held(packs, c.Movie)) Assert.Ignore("no " + c.Movie + " in this data");
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var host = new UiHost(p, c, new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true });
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        return (c, host, saved, saves);
    }

    static bool Selected(UiHost h, string child) => Rt.ToBoolean(h.Get(h.Child(child), "selected"));

    [Test]
    [GameData]
    public void TheBoxesAndTheGradeRowShowTheSavedOptions()
    {
        // OnLoadInit -> LoadOptions (mode 1: the character's), OnLoadComplete: SetSelected per box, the grade's row
        var saved = new GameOption.AutoLoot { Equip = true, Consume = false, Etc = true, Meso = true, Merat = false, Token = true, Other = false, GemStone = true, Pet = false, EquipGrade = 4 };
        var (c, h, _, saves) = Open(saved);
        foreach (var (child, want) in new[] { ("m_equip", true), ("m_consume", false), ("m_etc", true), ("m_meso", true), ("m_merat", false),
                     ("m_token", true), ("m_other", false), ("m_gemstone", true), ("m_pet", false) })
            Assert.That(Selected(h, child), Is.EqualTo(want), child);
        Assert.That(Rt.ToInt32(h.Get(h.Child("m_equipRank"), "selectedIndex")), Is.EqualTo(3), "grade 4: row 3");
        Assert.That(saves, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheChecksAndTheRankEditACopyThatOkSavesIntoTheCharactersOptions()
    {
        var saved = new GameOption.AutoLoot();
        var (c, h, _, saves) = Open(saved);
        Assert.That(c.OnCallback("OnCheckEquip", new object[] { true }), Is.True);
        c.OnCallback("OnCheckMeso", new object[] { true });
        c.OnCallback("onCheckPet", new object[] { false });
        c.OnCallback("OnCheckOther", Array.Empty<object>());
        Assert.That(c.OnCallback("onChangeEquipRank", new object[] { 5 }), Is.True);
        Assert.That((saved.Equip, saved.Meso, saved.Pet, saved.EquipGrade), Is.EqualTo((false, false, true, 1)), "nothing changes before OK");
        Assert.That(c.OnCallback("OnClickOk", Array.Empty<object>()), Is.True);
        Assert.That((saved.Equip, saved.Meso, saved.Pet, saved.Other, saved.EquipGrade), Is.EqualTo((true, true, false, false, 6)));
        Assert.That(saves, Is.EqualTo(new[] { "save" }));
        c.OnCallback("onChangeEquipRank", new object[] { 9 });
        Assert.That(c.Options.EquipGrade, Is.EqualTo(1), "a row past the six grades is grade 1");
        Assert.That(c.OnCallback("OnClickSomething", Array.Empty<object>()), Is.False);
    }

    [Test]
    [GameData]
    public void TheFeaturesHideThePetAndGemBoxesAndCnHidesMerat()
    {
        // vfunc_46: no 0x8d -> m_pet hidden and disabled; no 0x2e -> m_gemstone hidden; IsRegionCN -> m_merat hidden
        var (_, h, _, _) = Open(new GameOption.AutoLoot(), id => id != 0x8d && id != 0x2e, cn: true);
        bool Visible(string n) => Rt.ToBoolean(h.Get(h.Child(n), "visible"));
        Assert.That((Visible("m_pet"), Rt.ToBoolean(h.Get(h.Child("m_pet"), "enabled")), Visible("m_gemstone"), Visible("m_merat"), Visible("m_equip")),
            Is.EqualTo((false, false, false, false, true)));
    }

    [Test]
    [GameData]
    public void PetModeLoadsThePetFlagsAndSendsThemOnOk()
    {
        // mode 0: LoadOptions reads the pet manager's info flags; OK -> RequestPet 6 with the dialog's flags
        Packs();
        var saved = new GameOption.AutoLoot { Equip = true };
        var flags = new Ms2.Formats.World.PetLoot(Meso: true, Merat: true, Etc: false, Token: true, Equip: false, Consume: true,
            GemStone: true, OtherDrops: true, EquipRarity: 4, PetItem: false);
        var c = new ItemGetOptionDialogController { Mode = 0, Saved = () => saved, PetFlags = () => flags };
        var sent = new List<Ms2.Net.Packets.PetFlags>(); c.SendPetFlags = sent.Add;
        c.LoadOptions();
        var o = c.Options;
        Assert.That((o.Meso, o.Merat, o.Etc, o.Token, o.Equip, o.Consume, o.GemStone, o.Other, o.EquipGrade, o.Pet),
            Is.EqualTo((true, true, false, true, false, true, true, true, 4, false)), "every flag from the pet's info, not the saved options");
        c.ApplyOptions();
        Assert.That(saved.Equip, Is.True, "mode 0 leaves the character's options alone");
        Assert.That(sent.Single(), Is.EqualTo(new Ms2.Net.Packets.PetFlags(1, 1, 0, 1, 0, 1, 1, 1, 4, 0)), "meso, merat, etc, token, equip, consume, gemstone, other, grade, pet");
        c.Options.Etc = true; c.Options.Pet = true; c.Options.Other = false; c.Options.EquipGrade = 6;
        c.ApplyOptions();
        Assert.That(sent.Last(), Is.EqualTo(new Ms2.Net.Packets.PetFlags(1, 1, 1, 1, 0, 1, 1, 0, 6, 1)), "the edited options go out");
    }

    [Test]
    public void PetModeSendsTheConstructorValueForAFlagTheClientSkips()
    {
        // ApplyOptions leaves merat (CN), gemstone (no 0x2e) and the pet item (no 0x8c) at Unk_PetFlags' 1; the mode-1 dialog never sends
        var off = new ItemGetOptionDialogController { Mode = 0, RegionCn = () => true, Feature = id => id != 0x2e && id != 0x8c };
        off.LoadOptions();
        var sent = new List<Ms2.Net.Packets.PetFlags>(); off.SendPetFlags = sent.Add;
        off.ApplyOptions();
        Assert.That(sent.Single(), Is.EqualTo(new Ms2.Net.Packets.PetFlags(0, 1, 0, 0, 0, 0, 1, 0, 0, 1)));
        var one = new ItemGetOptionDialogController { Mode = 1, Saved = () => new GameOption.AutoLoot() };
        one.SendPetFlags = sent.Add; one.LoadOptions(); one.ApplyOptions();
        Assert.That(sent, Has.Count.EqualTo(1), "mode 1 sends nothing");
    }

    [Test]
    public void PetModeKeepsTheDefaultsWhereTheClientSkipsAFlag()
    {
        // merat not read in the CN region, gemstone without feature 0x2e, pet without 0x8c; no info yet reads the zeroed table
        var on = new Ms2.Formats.World.PetLoot(true, true, true, true, true, true, true, true, 3, false);
        var c = new ItemGetOptionDialogController { Mode = 0, PetFlags = () => on, RegionCn = () => true, Feature = id => id != 0x2e && id != 0x8c };
        c.LoadOptions();
        Assert.That((c.Options.Merat, c.Options.GemStone, c.Options.Pet, c.Options.Meso), Is.EqualTo((false, false, true, true)));
        var none = new ItemGetOptionDialogController { Mode = 0 };
        none.LoadOptions();
        Assert.That((none.Options.Meso, none.Options.Equip, none.Options.Pet, none.Options.EquipGrade), Is.EqualTo((false, false, false, 0)));
    }
}
