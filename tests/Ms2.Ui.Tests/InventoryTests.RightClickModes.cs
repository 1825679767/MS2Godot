using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class InventoryTests
{
    const int PlainUseId = 20000680;

    /// <summary>The hints of vfunc_22 for the modes the dialogs at the head of DAT_143af2258 give (invenslot.cpp:1613-1658).</summary>
    [TestCase(0x4e47, 3, 0x753)]
    [TestCase(0x4e8d, 8, 0x75f)]
    [GameData]
    public void TheUseHintOfADialogHeadIsItsCommonString(int head, int mode, int common)
    {
        var (c, model, item, _, _, _) = UseSetup("TitleScroll", PlainUseId);
        Assert.That(c.ShowTab(PlainUseId / 10000000), Is.True);
        c.BreakCanBreak = _ => true;
        c.DialogHead = () => head;
        Assert.That(c.UseMode(item, true), Is.EqualTo(mode));
        Assert.That(c.GetSlotTooltip("InventoryDialog.0")["enablePuton"], Is.EqualTo(model.Tables.Common(common)));
    }

    /// <summary>Mode 18 (the open extraction scroll, :1999) hints with its common key (:1655).</summary>
    [Test]
    [GameData]
    public void TheOpenExtractionScrollHintsItsCommonKey()
    {
        var (c, model, item, _, _, _) = UseSetup("TitleScroll", PlainUseId);
        Assert.That(c.ShowTab(PlainUseId / 10000000), Is.True);
        c.DialogHead = () => ItemExtractionScrollDialogController.UiId;
        Assert.That(c.UseMode(item, true), Is.EqualTo(18));
        Assert.That(c.GetSlotTooltip("InventoryDialog.0")["enablePuton"], Is.EqualTo(model.Tables.Common("s_msg_rclick_item_extraction") ?? ""));
    }

    /// <summary>Mode 4 (the fitting doll at the head): FUN_14140d350 decides the hint (invenslot.cpp:1980-1985): an item the doll
    /// takes shows the 0x75b hint and mode 4; one it refuses has no hint (mode 0) and still goes to the doll on the click.</summary>
    [TestCase(false)]
    [TestCase(true)]
    [GameData]
    public void TheFittingDollHintShowsOnlyForAnItemTheDollTakes(bool takes)
    {
        var (c, model, item, _, _, _) = UseSetup("TitleScroll", PlainUseId);
        Assert.That(c.ShowTab(PlainUseId / 10000000), Is.True);
        c.DialogHead = () => FittingDollDialogController.UiId;
        c.FittingDollCanEquip = _ => takes;
        Assert.That((c.UseMode(item, true), c.UseMode(item, false)), Is.EqualTo((takes ? 4 : 0, 4)));
        Assert.That(c.GetSlotTooltip("InventoryDialog.0")["enablePuton"], Is.EqualTo(takes ? model.Tables.Common(0x75b) : ""));
    }
}
