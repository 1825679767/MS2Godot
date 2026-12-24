using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The own-avatar Customize state (customize.cpp CloneItems / EditItems / Equipment) on a fake worn list.</summary>
[DataFixture]
public class BeautyCustomizeTests
{
    internal sealed class Avatar : IBeautyAvatar
    {
        public readonly List<EquipItem> Items = new();
        public readonly HashSet<long> Real = new();
        public int[] Skin = { 10, 20 };
        public readonly HashSet<EquipSlot> Hidden = new();
        public IReadOnlyList<EquipItem> Worn => Items;
        public EquipItem Clone(EquipItem i) => new EquipItem { Id = i.Id, Uid = i.Uid, Slot = i.Slot, Color = i.Color, Appearance = (float[])i.Appearance.Clone() };
        public void Equip(EquipItem i) { Items.RemoveAll(w => w.Slot == i.Slot || w.Uid == i.Uid); Items.Add(i); }
        public void Unequip(EquipItem i) => Items.RemoveAll(w => w.Uid == i.Uid);
        public bool IsRealItem(EquipItem i) => Real.Contains(i.Uid);
        public int GetSkinColor(int n) => Skin[n];
        public void SetSkinColor(int n, int c) => Skin[n] = c;
        public void SetSlotHidden(EquipSlot s, bool h) { if (h) Hidden.Add(s); else Hidden.Remove(s); }
    }

    static EquipColor Dye(byte r) => new(new Rgba(0, 0, r, 255), default, default, 0, 0);

    static Avatar Worn(params (int id, long uid, EquipSlot slot)[] items)
    {
        var a = new Avatar();
        foreach (var (id, uid, slot) in items) { a.Items.Add(new EquipItem { Id = id, Uid = uid, Slot = slot }); a.Real.Add(uid); }
        return a;
    }

    [Test]
    public void InitCopiesTheWornItemsAndNothingIsChanged()
    {
        var a = Worn((100, 1, EquipSlot.HR), (200, 2, EquipSlot.CL));
        var c = new BeautyCustomize(a);
        Assert.That(c.GetAdded(), Is.Empty);
        Assert.That(c.GetModified(), Is.Empty);
        Assert.That(c.GetRemoved(), Is.Empty);
        Assert.That(c.IsColorChanged(), Is.False);
        Assert.That(c.HasChanges, Is.False);
    }

    [Test]
    public void APreviewItemIsAddedAndAnotherOneInItsSlotIsRemoved()
    {
        var a = Worn((100, 1, EquipSlot.HR));
        var c = new BeautyCustomize(a);
        var preview = new EquipItem { Id = 101, Uid = 50, Slot = EquipSlot.HR };
        a.Equip(preview);
        Assert.That(c.GetAdded().Keys, Is.EquivalentTo(new long[] { 50 }));
        Assert.That(c.GetRemoved().Keys, Is.EquivalentTo(new long[] { 1 }));
        Assert.That(c.IsAddedUid(50), Is.True);
        Assert.That(c.IsRemovedUid(1), Is.True);
        Assert.That(c.IsAddedSlot((int)EquipSlot.HR), Is.True);
        c.SelectUid(50);
        Assert.That(c.EditItemId, Is.EqualTo(101));
        Assert.That(c.IsEditItemAdded, Is.True);
        Assert.That(c.HasChanges, Is.True);
    }

    [Test]
    public void AnAddedStyleEqualToACopyIsNoStyleChange()
    {
        var a = Worn((100, 1, EquipSlot.HR));
        var c = new BeautyCustomize(a);
        a.Equip(new EquipItem { Id = 100, Uid = 50, Slot = EquipSlot.HR });   // a saved style of the same hair, its own uid
        c.SelectUid(50);
        Assert.That(c.IsEditItemAdded, Is.True);
        Assert.That(c.HasChanges, Is.True, "FUN_140cd2a00 counts every added uid");
        Assert.That(c.HasStyleChanges, Is.False, "FUN_140cd2c20: IsSameUid finds the copy of the same id and slot");
        a.Equip(new EquipItem { Id = 101, Uid = 51, Slot = EquipSlot.HR });
        c.SelectUid(51);
        Assert.That(c.HasStyleChanges, Is.True, "another hair is a change");
        Assert.That(new BeautyCustomize(Worn((100, 1, EquipSlot.HR))).HasStyleChanges, Is.False, "nothing changed");
    }

    [Test]
    public void ADyedWornItemIsModifiedAndItsFlagIsTheColourBit()
    {
        var a = Worn((100, 1, EquipSlot.HR));
        var c = new BeautyCustomize(a);
        a.Items[0].Color = Dye(9);
        Assert.That(c.GetModified().Keys, Is.EquivalentTo(new long[] { 1 }));
        Assert.That(c.GetChangeFlags(1), Is.EqualTo(1));
        c.SelectUid(1);
        Assert.That(c.IsEditItemColorChanged, Is.True);
        Assert.That(c.IsEditItemAppearanceChanged, Is.False);
        Assert.That(c.IsSameUid(1, out int flags), Is.False);
        Assert.That(flags, Is.EqualTo(1));
    }

    [Test]
    public void AnAppearanceChangeIsFlagTwo()
    {
        var a = Worn((100, 1, EquipSlot.HR));
        a.Items[0].Appearance = new[] { 1f, 2f };
        var c = new BeautyCustomize(a);
        a.Items[0].Appearance = new[] { 1f, 3f };
        Assert.That(c.GetChangeFlags(1), Is.EqualTo(2));
        Assert.That(c.IsModifiedSlot((int)EquipSlot.HR), Is.True);
    }

    [TestCase(0.009f, false)]
    [TestCase(-0.009f, false)]
    [TestCase(0.011f, true)]
    [TestCase(-0.011f, true)]
    public void AnAppearanceFloatHasTheClientsTolerance(float by, bool changed)
    {
        var a = Worn((100, 1, EquipSlot.CP));
        a.Items[0].Appearance = new float[13];
        var c = new BeautyCustomize(a);
        a.Items[0].Appearance = Enumerable.Range(0, 13).Select(i => i == 11 ? by : 0f).ToArray();
        Assert.That(c.GetChangeFlags(1), Is.EqualTo(changed ? 2 : 0));
        Assert.That(c.GetModified(), Has.Count.EqualTo(changed ? 1 : 0));
        Assert.That(c.IsSameUid(1, out _), Is.EqualTo(!changed));
        a.Items[0].Appearance = new float[14];
        Assert.That(c.GetChangeFlags(1), Is.EqualTo(2), "another count of floats is another shape");
    }

    [Test]
    public void TheSkinColourChangeIsKeptAndSlotZeroRestoresIt()
    {
        var a = Worn((100, 1, EquipSlot.HR));
        var c = new BeautyCustomize(a);
        a.Skin[1] = 77;
        Assert.That(c.IsColorChanged(), Is.True);
        Assert.That(c.HasChanges, Is.True);
        ((IBeautyCustomize)c).RestoreSlot(0);
        Assert.That(a.Skin, Is.EqualTo(new[] { 10, 20 }));
        Assert.That(c.IsColorChanged(), Is.False);
    }

    [Test]
    public void RestoreSlotPutsTheCopyBackOrTakesThePreviewOff()
    {
        var a = Worn((100, 1, EquipSlot.HR));
        var c = new BeautyCustomize(a);
        a.Equip(new EquipItem { Id = 101, Uid = 50, Slot = EquipSlot.HR });
        a.Equip(new EquipItem { Id = 300, Uid = 60, Slot = EquipSlot.SH });
        c.RestoreSlot((int)EquipSlot.HR);
        Assert.That(a.Items.Single(i => i.Slot == EquipSlot.HR).Uid, Is.EqualTo(1));
        c.RestoreSlot((int)EquipSlot.SH);
        Assert.That(a.Items.Any(i => i.Slot == EquipSlot.SH), Is.False);
    }

    [Test]
    public void RestoreAllTakesThePreviewsOffAndReclones()
    {
        var a = Worn((100, 1, EquipSlot.HR));
        var c = new BeautyCustomize(a);
        a.Equip(new EquipItem { Id = 101, Uid = 50, Slot = EquipSlot.HR });
        a.Skin[0] = 5;
        c.RestoreAll();
        Assert.That(a.Items.Select(i => i.Uid), Is.EquivalentTo(new long[] { 1 }));
        Assert.That(a.Skin, Is.EqualTo(new[] { 10, 20 }));
        Assert.That(c.GetAdded(), Is.Empty);
    }

    [Test]
    public void CommitSlotSendsTheColoursThenTheAddedAndTheModifiedOfThatSlotOnly()
    {
        var a = Worn((100, 1, EquipSlot.HR), (200, 2, EquipSlot.CL));
        var c = new BeautyCustomize(a);
        var log = new List<string>();
        c.SendColors = (x, y) => log.Add($"colors {x} {y}");
        c.SendAdded = i => log.Add($"added {i.Uid}");
        c.SendModified = i => log.Add($"modified {i.Uid}");
        a.Skin[0] = 11;
        a.Equip(new EquipItem { Id = 101, Uid = 50, Slot = EquipSlot.HR });
        a.Items.Single(i => i.Slot == EquipSlot.CL).Color = Dye(4);
        c.CommitSlot((int)EquipSlot.HR);
        Assert.That(log, Is.EqualTo(new[] { "colors 11 20", "added 50" }));
        Assert.That(c.EditItemUid, Is.EqualTo(50), "the slot is selected again");
    }

    [Test]
    public void CommitAllSendsEveryChange()
    {
        var a = Worn((100, 1, EquipSlot.HR), (200, 2, EquipSlot.CL));
        var c = new BeautyCustomize(a);
        var log = new List<string>();
        c.SendAdded = i => log.Add($"added {i.Uid}");
        c.SendModified = i => log.Add($"modified {i.Uid}");
        a.Equip(new EquipItem { Id = 101, Uid = 50, Slot = EquipSlot.HR });
        a.Items.Single(i => i.Slot == EquipSlot.CL).Color = Dye(4);
        c.CommitAll();
        Assert.That(log, Is.EquivalentTo(new[] { "added 50", "modified 2" }));
    }

    [Test]
    public void ATwoSlotItemOnNinePutsItsPairBackOn()
    {
        var a = Worn((900, 1, EquipSlot.CL));       // a suit on slot 8
        var c = new BeautyCustomize(a) { IsTopBottom = i => i.Id == 900 };
        a.Items.Clear();                              // the preview put something on 9 and took the suit off
        a.Equip(new EquipItem { Id = 901, Uid = 50, Slot = EquipSlot.PA });
        c.Apply(new EquipItem { Id = 901, Uid = 50, Slot = EquipSlot.PA }, (int)EquipSlot.PA);
        Assert.That(a.Items.Any(i => i.Uid == 1), Is.True, "the pair's copy is equipped again");
    }

    [Test]
    public void CreateItemCopiesTheSavedItemOrAsksTheHost()
    {
        var a = Worn((100, 1, EquipSlot.HR));
        var c = new BeautyCustomize(a) { NewItem = id => new EquipItem { Id = id, Slot = EquipSlot.CL }, NextUid = () => 77, HasItemData = id => id != 100 && id != 4040 };
        Assert.That(c.CreateItem(4040), Is.Null);
        c = new BeautyCustomize(a) { NewItem = c.NewItem, NextUid = () => 77, HasItemData = _ => true };
        Assert.That(c.CreateItem(100).Uid, Is.EqualTo(1));
        Assert.That(new BeautyCustomize(a) { HasItemData = id => id != 100 }.CreateItem(100), Is.Null, "no item data: not even the saved copy");
        var n = c.CreateItem(555);
        Assert.That((n.Id, n.Uid), Is.EqualTo((555, 77L)));
        Assert.That(new BeautyCustomize(a).CreateItem(555), Is.Null);
    }

    [Test]
    public void SelectIdTakesTheSlotOfTheIdAndAnAvatarColourItemHasNoItem()
    {
        var a = Worn((100, 1, EquipSlot.HR));
        var c = new BeautyCustomize(a) { SlotOfId = id => EquipSlot.HR, IsAvatarColorId = id => id == 9 };
        c.SelectId(123);
        Assert.That(c.EditItemUid, Is.EqualTo(1));
        c.SelectId(9);
        Assert.That(c.EditItemUid, Is.EqualTo(0));
        Assert.That(c.EditItemId, Is.EqualTo(9));
    }

    [Test]
    public void HiddenSlotsComeBackAfterACommit()
    {
        var a = Worn((100, 1, EquipSlot.HR));
        var c = new BeautyCustomize(a);
        c.HideSlot(EquipSlot.CP);
        a.Hidden.Clear();
        c.CommitSlot((int)EquipSlot.HR);
        Assert.That(a.Hidden, Is.EquivalentTo(new[] { EquipSlot.CP }));
        c.ShowSlot(EquipSlot.CP);
        Assert.That(a.Hidden, Is.Empty);
    }

    static Avatar HairAndCap(int capId)
    {
        var a = Worn((100, 1, EquipSlot.HR), (capId, 2, EquipSlot.CP));
        a.Items[1].Appearance = Enumerable.Range(1, 13).Select(i => (float)i).ToArray();
        return a;
    }

    static (BeautyCustomize c, List<string> log) Commit(Avatar a, Func<int, bool> hair, Func<int, bool> capAttach, bool send = true)
    {
        var log = new List<string>();
        var c = new BeautyCustomize(a) { IsHairId = hair, IsCapAttachId = capAttach };
        if (send)
        {
            c.SendAdded = i => log.Add($"added {i.Uid}");
            c.SendModified = i => log.Add($"modified {i.Uid}");
        }
        return (c, log);
    }

    [Test]
    public void ABoughtHairPutsACapAttachCapBackOnItsDefaultPoints()
    {
        // Equipment::SendAdded -> ResetCapPosition (@0x140cd12c0): the cap's m_aPt2 / m_aPt3 (appearance floats 6..11) go to zero, mode 5
        var a = HairAndCap(300);
        var (c, log) = Commit(a, id => id == 101, id => id == 300);
        a.Equip(new EquipItem { Id = 101, Uid = 50, Slot = EquipSlot.HR });
        c.CommitSlot((int)EquipSlot.HR);
        Assert.That(log, Is.EqualTo(new[] { "added 50", "modified 2" }));
        var cap = a.Items.Single(i => i.Slot == EquipSlot.CP).Appearance;
        Assert.That(cap, Is.EqualTo(new float[] { 1, 2, 3, 4, 5, 6, 0, 0, 0, 0, 0, 0, 13 }), "the scale and the first two points stay");

        a = HairAndCap(300);
        (c, log) = Commit(a, id => id == 101, id => id == 300);
        a.Equip(new EquipItem { Id = 101, Uid = 50, Slot = EquipSlot.HR });
        c.CommitAll();
        Assert.That(log, Is.EqualTo(new[] { "added 50", "modified 2" }), "CommitAll's SendAddedMap goes through SendAdded too");
    }

    [Test]
    public void TheCapStaysWhenItIsNoCapAttachOrTheAddedItemIsNoHairOrNothingIsSent()
    {
        foreach (var (hair, attach, send, why) in new (bool, bool, bool, string)[]
                 { (true, false, true, "a cap without capAttach"), (false, true, true, "an added item that is no hair"), (true, true, false, "IsSendEnabled off: SendAdded returns first") })
        {
            var a = HairAndCap(300);
            var (c, log) = Commit(a, _ => hair, _ => attach, send);
            a.Equip(new EquipItem { Id = 101, Uid = 50, Slot = EquipSlot.HR });
            c.CommitSlot((int)EquipSlot.HR);
            Assert.That(log.Where(l => l.StartsWith("modified")), Is.Empty, why);
            Assert.That(a.Items.Single(i => i.Slot == EquipSlot.CP).Appearance[6], Is.EqualTo(7f), why);
        }
    }

    [Test]
    [GameData]
    public void EveryHairResetsEveryCapAttachCapAndNoOtherCap()
    {
        // the whole list: the hook the shop wires (HudScene.Beauty: the item's model, first group HR / capAttach) over every item of the data set
        var packs = TestData.Packs(DataSets.Dir());
        var tables = new GameTables(packs, "en");
        bool Hair(int id) => tables.ItemModels.ForItem(tables.Items.Get(id))?.FirstSlotType == (int)EquipSlot.HR;
        bool Attach(int id) => tables.ItemModels.ForItem(tables.Items.Get(id))?.CapAttach == true;
        var ids = ItemFunctionSweepTests.ItemIds(packs);
        var hairs = ids.Where(Hair).ToList();
        var caps = ids.Where(id => tables.ItemModels.ForItem(tables.Items.Get(id))?.FirstSlotType == (int)EquipSlot.CP).ToList();
        var attach = caps.Where(Attach).ToList();
        TestContext.Out.WriteLine($"{DataSets.Name}: {ids.Count} items, {hairs.Count} hairs, {caps.Count} caps, {attach.Count} capAttach caps");
        Assert.That(hairs, Is.Not.Empty);
        Assert.That(attach, Is.Not.Empty);

        bool Resets(int hair, int cap)
        {
            var a = HairAndCap(cap);
            var (c, log) = Commit(a, Hair, Attach);
            a.Equip(new EquipItem { Id = hair, Uid = 50, Slot = EquipSlot.HR });
            c.CommitSlot((int)EquipSlot.HR);
            return log.Contains("modified 2") && a.Items.Single(i => i.Slot == EquipSlot.CP).Appearance[6..12].All(f => f == 0f);
        }
        var missed = hairs.Where(h => !Resets(h, attach[0])).ToList();
        Assert.That(missed, Is.Empty, "every hair puts a capAttach cap back");
        var capsWrong = caps.Where(cap => Resets(hairs[0], cap) != attach.Contains(cap)).ToList();
        Assert.That(capsWrong, Is.Empty, "exactly the capAttach caps are put back");
    }

    [Test]
    [GameData]
    public void EveryCapAttachFormOfTheDataSetIsRead()
    {
        // ItemModelHead::IsCapAttach: KMS itemmodel rows carry customize@capAttach, the GMS2 presets customize/CP@attach
        // (no row of either set uses the other form); HeadOf reads both, and nothing else turns it on
        var packs = TestData.Packs(DataSets.Dir());
        int attr = 0, cp = 0, on = 0, wrong = 0;
        foreach (var name in packs.List("Xml").Where(n => n.StartsWith("itemmodel/") || n.StartsWith("itempreset/")))
        {
            System.Xml.Linq.XDocument d;
            try { d = Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", name)); } catch (System.Xml.XmlException) { continue; }
            foreach (var c in d.Descendants("customize"))
            {
                bool a = (string)c.Attribute("capAttach") == "1", b = c.Elements("CP").Any(e => (string)e.Attribute("attach") == "1");
                if (a) attr++;
                if (b) cp++;
                bool got = ItemModelTable.HeadOf(c, System.Array.Empty<int>()).CapAttach;
                if (got) on++;
                if (got != (a || b)) wrong++;
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: customize@capAttach {attr}, CP@attach {cp}, read as capAttach {on}");
        Assert.That(wrong, Is.Zero, "every customize reads capAttach exactly when one form says 1");
        Assert.That(attr + cp, Is.Positive);
        if (DataSets.Name == "gms2") Assert.That(cp, Is.Positive, "the GMS2 presets use the CP child form");
    }
}
