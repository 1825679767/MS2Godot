using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Avm2;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The bag cell's red X for the job: GetItemRequirementError's job test (code 3, inventory.cpp:1590) reads ItemLimit::IsJobAllowed
/// (itemdatastruct.cpp:690), which reads jobLimit and disableJobLimit only; GetItemUsableState (uihelpers.cpp:480) turns code 3 into 2
/// and the slot builder's flag 4 (FUN_1409c3860, asitemslot.cpp:1335) into SetDisable. recommendJobs (IsJobRecommended, :716) never
/// reaches the mark: a weapon whose only limit is recommendJobs (the thrown stars, recommendJobs 80) shows no X for a wizard.
/// </summary>
public partial class InventoryTests
{
    [Test]
    [GameData]
    public void TheBagsRedXFollowsJobLimitAndNotRecommendJobs()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var all = allItemsBySet.Value ??= ItemSweep.All(Packs(), model.Tables.Items);
        const int Wizard = 30, Assassin = 80;
        bool Plain(ItemData d) => d.GenderLimit == 2 && !d.PCBang && !d.Vip && !d.Wedding && d.Type != 0x13 && d.LevelLimit <= 99;
        // an armour piece the wizard may not wear but the assassin may, and an assassin's thrown star with recommendJobs only
        var armour = all.FirstOrDefault(d => Plain(d) && d.IsEquip && d.JobLimit.Count > 0 && !d.IsJobAllowed(Wizard) && d.IsJobAllowed(Assassin));
        var star = all.FirstOrDefault(d => Plain(d) && d.Id / 100000 == 134 && d.JobLimit.Count == 0 && d.DisableJobLimit.Count == 0
            && d.RecommendJobs.Contains(Assassin) && !d.IsJobRecommended(Wizard));
        Assert.That(armour, Is.Not.Null, "the data has an armour piece with a jobLimit the wizard misses and the assassin meets");
        Assert.That(star, Is.Not.Null, "the data has a thrown star whose only job field is recommendJobs");
        TestContext.WriteLine($"armour {armour.Id} jobLimit {string.Join(",", armour.JobLimit)}; star {star.Id} recommendJobs {string.Join(",", star.RecommendJobs)}");

        (bool Armour, bool Star) Marks(int job)
        {
            var m = NewModel();
            m.HasLocalPlayer = true;
            m.Player.JobGroup = job; m.Player.Level = 99; m.Player.Gender = 0;
            var use = new ItemUse { Player = m.Player, ServerTime = () => 1000 };
            m.ItemSlotSources = new ItemSlot.Sources { UsableState = use.UsableState };
            var book = new ItemBook { TabOf = i => i / 10000000, BaseSlots = _ => 48 };
            int tabId = armour.Id / 10000000;
            Assert.That(star.Id / 10000000, Is.EqualTo(tabId), "both items share the equipment tab");
            book.Apply(new ItemMessage.LoadTab(tabId, new[] {
                new EquipItem { Id = armour.Id, Uid = 1, InventorySlot = 0, Amount = 1, Rarity = 1 },
                new EquipItem { Id = star.Id, Uid = 2, InventorySlot = 1, Amount = 1, Rarity = 1 } }));
            var (h, c, _) = Load(m, book);
            int tab = c.Tabs.Select((x, i) => (x, i)).First(x => x.x.Tab == tabId).i;
            h.Set(h.Child("m_tab"), "selectedIndex", tab);
            for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
            bool X(int slot) => Rt.ToNumber(h.Get(c.GetBinding(InventoryController.SlotName(slot)), "disable")) == 1;
            return (X(0), X(1));
        }

        Assert.That(Marks(Wizard), Is.EqualTo((true, false)), "wizard: the X on the jobLimit armour, none on the thrown star (recommendJobs only)");
        Assert.That(Marks(Assassin), Is.EqualTo((false, false)), "assassin: no X on either");
    }
}
