using Ms2.Avm2;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// riyukuro/MS2Godot#235: every entry of the character group (Character, Inventory, Skills, Traits, Reputation, Pets,
/// Macro, Lapenshards, Prestige Rank) with the client's own mark condition. The up arrow comes from SetMenuNotifyUp
/// (@0x141938350, uigamemenudialog.cpp:1229-1233) for three entries only: 8 characterinfo (vfunc_oa0_29, :1106-1116,
/// stat points left), 10 skillbook (UpdateSkillUpgradeNotify, :1256-1275, a skill can be upgraded) and 0x14
/// characterability (FUN_141938850, :1278-1300, the open quest rewarded, points left, an unlearned ability at the level).
/// The number badge comes from FUN_141938ae0 (:1315-1396): inven 0x4e2d, skillbook 0x4f2d, characterability 0x4f0c and
/// adventure_level 0x4f67 / 0x4f87. fame, pet, compactkey and lapenshard have neither.
/// </summary>
public partial class GameMenuTests
{
    /// <summary>The (entry id, its dialog id for FUN_141938ae0 or 0) of the character group's entries.</summary>
    static readonly (int Id, int CountUiId)[] CharacterGroup =
    {
        (8, 0), (9, 0x4e2d), (10, 0x4f2d), (0x14, 0x4f0c), (44, 0), (39, 0), (27, 0), (55, 0), (51, 0x4f67),
    };

    /// <summary>An entry's up mark and count: its item in its top entry's list (SystemDropdown.setNotifyUp /
    /// setNotifyCount set the item's notifyUp / notifyCount), or the button's own marks when it is a top entry.</summary>
    static (bool Up, int Count)? EntryMarks(UiHost h, GameMenuController c, int id)
    {
        var button = TopButton(h, c, id);
        if (button == null) return null;
        string name = c.Table.Find(id)?.Name;
        if (c.Table.FindTopId(id) == id) return (ButtonNotifyUp(h, button), ButtonNotifyCount(h, button).Count);
        var dp = h.Get(button, "dataProvider");
        if (Rt.IsNullish(dp)) return null;
        int len = (int)Rt.ToNumber(h.Get(dp, "length"));
        for (int i = 0; i < len; i++)
        {
            var item = h.Invoke(dp, "requestItemAt", i);
            if (Rt.ToString(h.Get(item, "name")) != name) continue;
            var count = h.Get(item, "notifyCount");
            return (Rt.ToBoolean(h.Get(item, "notifyUp")), Rt.IsNullish(count) ? 0 : (int)Rt.ToNumber(count));
        }
        return null;
    }

    /// <summary>Every listed character-group entry's marks: only <paramref name="upId"/> has the up arrow and only
    /// <paramref name="countId"/> a count (of <paramref name="count"/>).</summary>
    static void OnlyMarked(UiHost h, GameMenuController c, int upId, int countId, int count, string why)
    {
        foreach (var (id, _) in CharacterGroup)
        {
            if (EntryMarks(h, c, id) is not { } m) continue;   // not listed with this data's features
            string name = c.Table.Find(id).Name;
            Assert.That(m.Up, Is.EqualTo(id == upId), $"{why}: {name} up arrow");
            Assert.That(m.Count, Is.EqualTo(id == countId ? count : 0), $"{why}: {name} count");
        }
    }

    [Test]
    [GameData]
    public void EachCharacterGroupEntryRaisesOnlyItsOwnClientMark()
    {
        var model = LevelSixty();
        var (h, c) = Load(model);
        int quest = (int)model.Tables.CharacterAbilityOpenQuestID;
        int statLeft = 0, countUiId = 0;
        bool skillUp = false, rewarded = false;
        var abilities = new CharacterAbilityData();
        c.StatPointsLeft = () => statLeft;
        c.CanUpgradeAnySkill = () => skillUp;
        c.NotifyCount = ui => ui == countUiId ? 2 : 0;
        c.AbilityTable = OneAbility();
        c.Abilities = abilities;
        c.IsQuestRewarded = q => rewarded && q == quest;

        foreach (var (id, ui) in CharacterGroup)
            if (ui != 0) Assert.That(c.Table.FindIdByUiId(ui), Is.EqualTo(id), $"dialog 0x{ui:x} is entry {id}");
        Assert.That(EntryMarks(h, c, 0x14) != null, Is.EqualTo(HasAbilityEntry(c)), "characterability listed where the menu has it");

        c.RefreshMenu();
        OnlyMarked(h, c, 0, 0, 0, "nothing to spend");

        statLeft = 3;
        c.RefreshMenu();
        OnlyMarked(h, c, 8, 0, 0, "stat points left");
        statLeft = 0;

        skillUp = true;
        c.RefreshMenu();
        OnlyMarked(h, c, 10, 0, 0, "an upgradable skill");
        skillUp = false;

        rewarded = true;
        c.RefreshMenu();
        OnlyMarked(h, c, HasAbilityEntry(c) ? 0x14 : 0, 0, 0, "trait points left, an unlearned trait, the open quest rewarded");
        abilities.Ids.Add(10);
        c.RefreshMenu();
        OnlyMarked(h, c, 0, 0, 0, "every trait at the level learned");
        abilities.Ids.Clear();
        rewarded = false;
        c.RefreshMenu();
        OnlyMarked(h, c, 0, 0, 0, "the open quest not rewarded");

        foreach (var (id, ui) in CharacterGroup)
        {
            if (ui == 0) continue;
            countUiId = ui;
            if (ui == GameMenuController.CharacterAbilityUiId) c.UpdateNotifyCount(ui, 2);   // its count is the value given
            else c.UpdateNotifyCount(ui);
            OnlyMarked(h, c, 0, id, 2, $"dialog 0x{ui:x}'s count");
            if (ui == GameMenuController.CharacterAbilityUiId) c.UpdateNotifyCount(ui, 0);
            countUiId = 0;
            c.UpdateNotifyCount(ui);
        }
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>The 0x14 mark's level rule (FUN_141938850, uigamemenudialog.cpp:1278-1300: an ability counts only when its
    /// requireLevel is at most the player's level): the open quest rewarded and points left, the only unlearned ability
    /// above the level raises no mark; at its level it does.</summary>
    [Test]
    [GameData]
    public void AnUnlearnedTraitAboveTheLevelRaisesNoMark()
    {
        var model = LevelSixty();
        var (h, c) = Load(model);
        int quest = (int)model.Tables.CharacterAbilityOpenQuestID;
        c.StatPointsLeft = () => 0;
        c.CanUpgradeAnySkill = () => false;
        c.NotifyCount = _ => 0;
        c.AbilityTable = CharacterAbilityTable.Load(
            System.Xml.Linq.XDocument.Parse("<ms2><category id='1' name='a' tooltip='b'/></ms2>"),
            System.Xml.Linq.XDocument.Parse("<ms2><ability id='10' categoryID='1' requireLevel='61'/></ms2>"), _ => true, k => k);
        c.Abilities = new CharacterAbilityData();
        c.IsQuestRewarded = q => q == quest;
        Assume.That(c.Abilities.Remain(60, model.Tables.CharacterAbilityDefaultPoint), Is.GreaterThan(0), "points left at level 60");

        c.RefreshMenu();
        OnlyMarked(h, c, 0, 0, 0, "the only unlearned trait needs level 61, the player is 60");
        model.Player.Level = 61;
        c.RefreshMenu();
        OnlyMarked(h, c, HasAbilityEntry(c) ? 0x14 : 0, 0, 0, "the player reached the trait's level 61");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    // the entries are named in English or Korean
    [Test]
    [GameData("kms", "gms2")]
    public void TheCharacterGroupLabelsAreTheIssuesEntries()
    {
        var (h, c) = Load();
        foreach (var (id, _) in CharacterGroup)
        {
            if (c.Table.Find(id) is not { } def || c.Table.FindTopId(id) == 0) continue;
            TestContext.WriteLine($"{id} {def.Name} {h.Player.Translate(def.Label)}");
        }
        Assert.That(h.Player.Translate(c.Table.Find(27).Label), Does.StartWith("Macro"), "compactkey is the menu's Macro (Settings)");
        Assert.That(h.Player.Translate(c.Table.Find(0x14).Label), Is.EqualTo("Traits"));
    }
}
