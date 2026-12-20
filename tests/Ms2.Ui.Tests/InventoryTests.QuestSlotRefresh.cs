using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class InventoryTests
{
    /// <summary>A quest change while the bag is open: InvenSlot's UIQuestEventListener slots 1, 2 and 5 (invenslot.cpp:735-751)
    /// reach FUN_14140c100 (:1785), which refreshes the slot (vfunc_10) since IsItemUsedByQuest never answers 2, so the quest
    /// mark of every shown item is built again.</summary>
    [Test]
    [GameData]
    public void AQuestChangeRebuildsTheOpenBagsQuestMarks()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        int marks = 0, state = 4;
        model.ItemSlotSources = new ItemSlot.Sources { QuestMark = _ => { marks++; return state; } };
        var (h, c, _) = Load(model);
        int material = c.Tabs.Select((t, i) => (t, i)).First(x => x.t.Name == "material").i;
        h.Set(h.Child("m_tab"), "selectedIndex", material);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        Assert.That(h.BindingNames, Does.Contain(InventoryController.SlotName(0)), "the material tab's first cell is bound");
        marks = 0;
        model.Notify(StatusEvent.Hp);
        Assert.That(marks, Is.EqualTo(0), "an hp change leaves the marks alone");
        c.OnQuestChanged();
        int unchanged = marks;
        Assert.That(unchanged, Is.GreaterThan(0), "the quest change looks at the shown items' quest state");
        marks = 0;
        state = 1;
        c.OnQuestChanged();
        Assert.That(marks, Is.GreaterThan(unchanged), "an item whose quest state changed has its slot built again");
        marks = 0;
        c.OnQuestChanged();
        Assert.That(marks, Is.EqualTo(unchanged), "a quest change that leaves the state alone builds nothing");
    }
}
