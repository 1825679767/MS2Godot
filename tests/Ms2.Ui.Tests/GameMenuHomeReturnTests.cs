using System.Collections.Generic;
using Ms2.Formats.World;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The game menu's home button: UpdateContractAndHomeMenu's SetMenuEnable(0x16) (uigamemenudialog.cpp:1158-1175) from the
/// field's homeReturnable, or enabled in the home of another account (needs MS2_DATA).</summary>
public partial class GameMenuTests
{
    static string HomeTip(GameMenuController c) => (string)c.GetTooltip(new object[] { "home" })["text"];

    [Test]
    [GameData]
    public void TheHomeButtonIsDisabledWhereTheFieldIsNotHomeReturnable()
    {
        var (h, c) = Load(NewModel());
        var def = c.Table.FindByName("home");
        Assert.That(def, Is.Not.Null);
        c.HomeReturnShown = () => true;
        c.MarkDirty(); c.Update();
        string on = HomeTip(c);
        c.HomeReturnShown = () => false;
        c.MarkDirty(); c.Update();
        string off = HomeTip(c);
        Assert.That(off, Is.Not.EqualTo(on), "the disabled button's tooltip is s_returnhome_disable");
    }

    [Test]
    [GameData]
    public void TheHomeButtonFollowsTheNextFieldOnUpdateHomeMenu()
    {
        var (h, c) = Load(NewModel());
        bool shown = true;
        c.HomeReturnShown = () => shown;
        c.MarkDirty(); c.Update();
        string on = HomeTip(c);
        shown = false;                       // a field change: the menu movie is not rebuilt, only UpdateHomeMenu runs
        c.UpdateHomeMenu(); c.Update();
        string off = HomeTip(c);
        shown = true;
        c.UpdateHomeMenu(); c.Update();
        Assert.Multiple(() =>
        {
            Assert.That(off, Is.Not.EqualTo(on), "the entry follows the new field");
            Assert.That(HomeTip(c), Is.EqualTo(on), "and back");
        });
    }

    [TestCase(false, false, 5L, 7L, true, true)]
    [TestCase(false, false, 5L, 7L, false, false)]
    [TestCase(true, false, 5L, 7L, false, true)]    // another account's home: shown whatever the field says
    [TestCase(true, false, 7L, 7L, false, false)]   // the own home: the field's value
    [TestCase(true, true, 5L, 7L, false, false)]    // f330 == 1
    [TestCase(true, true, 5L, 7L, true, true)]
    public void TheHomeButtonStateFollowsTheHomeMapAndTheOwner(bool fieldIsHome, bool f330IsOne, long owner, long own, bool returnable, bool shown)
        => Assert.That(HomeOptionRows.HomeReturnShown(fieldIsHome, f330IsOne, owner, own, returnable), Is.EqualTo(shown));

    /// <summary>The own house: the game menu is up with the cube map's owner 0 (the field reset, before LoadUgcMap), enabling the
    /// home button; once LoadUgcMap names the own account UpdateHomeMenu disables it, in another account's house it stays enabled.</summary>
    [Test]
    [GameData]
    public void TheHomeButtonOfTheOwnHouseIsDisabledOnceTheOwnerIsKnown()
    {
        var (h, c) = Load(NewModel());
        const long own = 7001, other = 7002;
        long owner = 0;
        c.HomeReturnShown = () => HomeOptionRows.HomeReturnShown(true, false, owner, own, false);
        c.UpdateHomeMenu(); c.Update();
        string unknown = HomeTip(c);
        owner = own;
        c.UpdateHomeMenu(); c.Update();
        string mine = HomeTip(c);
        owner = other;
        c.UpdateHomeMenu(); c.Update();
        string visiting = HomeTip(c);
        Assert.Multiple(() =>
        {
            Assert.That(mine, Is.Not.EqualTo(unknown), "the own house disables the button once the owner is known");
            Assert.That(visiting, Is.EqualTo(unknown), "another account's house keeps it enabled");
        });
    }

    /// <summary>Every home map (map type 3) of the data: homeReturnable is false, so the home button is disabled in the own house
    /// and enabled in another account's, whatever the owner was before LoadUgcMap (owner 0 reads as another account).</summary>
    [DataCase("MS2_DATA", "KR")]
    [DataCase("MS2_GMS2_DATA", "NA")]
    [GameData]
    public void EveryHomeMapDisablesTheHomeButtonInTheOwnHouseOnly(string env, string locale)
    {
        var p = Packs();
        var fails = new List<string>();
        int homes = 0;
        foreach (var row in FieldData.Document(p).Root!.Elements("fieldData"))
        {
            if ((int?)row.Attribute("id") is not int id || FieldData.FindById(p, id) is not { } fd) continue;
            if (HomeMenuEntry.EntryMapType(fd.Id, fd.MapType) != HomeMenuEntry.HomeMapType) continue;
            homes++;
            const long own = 7001;
            if (HomeOptionRows.HomeReturnShown(true, false, own, own, fd.HomeReturnable) != fd.HomeReturnable) fails.Add($"{id} own house");
            if (!HomeOptionRows.HomeReturnShown(true, false, 0, own, fd.HomeReturnable)) fails.Add($"{id} owner not yet known");
            if (!HomeOptionRows.HomeReturnShown(true, false, own + 1, own, fd.HomeReturnable)) fails.Add($"{id} visiting");
            if (fd.HomeReturnable) fails.Add($"{id} is a home map that is homeReturnable: the own house would show the button");
        }
        TestContext.Out.WriteLine($"{env}: home maps {homes}");
        Assert.That(homes, Is.GreaterThan(0));
        Assert.That(fails, Is.Empty);
    }
}
