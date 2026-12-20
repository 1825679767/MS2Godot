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

public class QuestSlotListenerTests
{
    /// <summary>The slots' listener slots run for start and complete of every quest type but 3/4/5/7/10, and for the removal of
    /// every type; progress and tracking never reach them.</summary>
    [Test]
    public void StartAndCompleteSkipTheListedTypesButRemovalDoesNot()
    {
        var types = new Dictionary<int, int> { [1] = 1, [2] = 4, [3] = 3 };
        var book = new Ms2.Net.Packets.QuestBook();
        int refreshes = 0;
        QuestSlotListener.Attach(book, id => types.GetValueOrDefault(id, -1), () => refreshes++);
        int Count(Action a) { int before = refreshes; a(); return refreshes - before; }
        var none = new List<long>();
        Assert.That(Count(() => book.Apply(new Ms2.Net.Packets.QuestMessage.Start(1, 0, false, none))), Is.EqualTo(1), "a type 1 start");
        Assert.That(Count(() => book.Apply(new Ms2.Net.Packets.QuestMessage.Update(1, none))), Is.EqualTo(0), "progress");
        Assert.That(Count(() => book.Apply(new Ms2.Net.Packets.QuestMessage.Tracking(1, true))), Is.EqualTo(0), "tracking");
        Assert.That(Count(() => book.Apply(new Ms2.Net.Packets.QuestMessage.Complete(1, 1, 0))), Is.EqualTo(1), "a type 1 complete");
        Assert.That(Count(() => book.Apply(new Ms2.Net.Packets.QuestMessage.Start(2, 0, false, none))), Is.EqualTo(0), "a type 4 start is skipped");
        Assert.That(Count(() => book.Apply(new Ms2.Net.Packets.QuestMessage.Complete(2, 1, 0))), Is.EqualTo(0), "a type 4 complete is skipped");
        book.Apply(new Ms2.Net.Packets.QuestMessage.Start(3, 0, false, none));
        Assert.That(Count(() => book.Apply(new Ms2.Net.Packets.QuestMessage.Abandon(3))), Is.EqualTo(1), "a type 3 abandon still refreshes the slots");
        book.Apply(new Ms2.Net.Packets.QuestMessage.Start(2, 0, false, none));
        Assert.That(Count(() => book.Apply(new Ms2.Net.Packets.QuestMessage.Expired(new[] { 2 }))), Is.EqualTo(1), "a type 4 expiry refreshes the slots");
    }
}
