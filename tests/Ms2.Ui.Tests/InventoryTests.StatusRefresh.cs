using Ms2.Ui.Items;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class InventoryTests
{
    /// <summary>A level-up or job change while the bag is open: UIInventoryDialog::vfunc_oa0_9 (Level, @0x141997800,
    /// uiinventorydialog.cpp:626) and vfunc_oa0_7 (Job, @0x141997880, :636) re-push every slot (DragSlotBag::FUN_1422cca90,
    /// dragslotbag.cpp:51), so GetItemUsableState runs again and the lock / disable marks follow the new level or job.</summary>
    [Test]
    [GameData]
    public void ALevelOrJobChangeReEvaluatesTheOpenBagsMarks()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        int calls = 0;
        model.ItemSlotSources = new ItemSlot.Sources { UsableState = _ => { calls++; return model.Player.Level < 50 ? 1 : 0; } };
        var (h, c, _) = Load(model);
        int material = c.Tabs.Select((t, i) => (t, i)).First(x => x.t.Name == "material").i;
        h.Set(h.Child("m_tab"), "selectedIndex", material);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        Assert.That(h.BindingNames, Does.Contain(InventoryController.SlotName(0)), "the material tab's first cell is bound");
        calls = 0;
        model.Notify(StatusEvent.Hp);
        Assert.That(calls, Is.EqualTo(0), "an hp change leaves the marks alone");
        model.Player.Level = 60;
        model.Notify(StatusEvent.Level);
        Assert.That(calls, Is.GreaterThan(0), "the level change re-runs GetItemUsableState for the open bag");
        calls = 0;
        model.Player.JobGroup = 30;
        model.Notify(StatusEvent.Job);
        Assert.That(calls, Is.GreaterThan(0), "the job change re-runs it as well");
    }
}
