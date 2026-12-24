using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Unk_Inventory::CanEquipItem @0x140a63950 (inventory.cpp:1418-1555) on the hands, with weapons of the data set: a skin weapon
/// must fit the game weapon PC::vfunc_132 (pc.cpp:1688) names (box 0xd2), a game weapon must fit the worn skins (box 0xd4),
/// a one-handed game weapon over a two-hander with the other hand's skin worn is box 0xd6, and a two-hander that would swap
/// out two different hand items into a full weapon tab is system notice 0x43.
/// </summary>
[DataFixture]
public class InventoryEquipPairTests
{
    sealed class Rig
    {
        public GameTables T;
        public UiModel Model;
        public ItemData TwoHander, OneHander, LeftHander, SkinSame, SkinOther, SkinLeft;
    }

    static readonly PerDataSet<Rig> rigs = new();

    const int Gender = 0;

    static Rig Load() => rigs.Value ??= Build();

    static Rig Build()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var t = GameTables.Shared(packs, "en");
        var r = new Rig { T = t, Model = new UiModel(t) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = true } };
        var m = t.ItemModels;
        var weapons = EmotionCastTests.ItemIds(packs).Distinct().OrderBy(i => i).Select(t.Items.Get)
            .Where(d => d is { Type: 1 } && WornEquipment.IsWeapon(d, m) && WornEquipment.Fits(d, Gender, d.EquipSubtype, m)).ToList();
        bool Rh(ItemData d) => m.Get(d.ItemPreset) is { } x && x.HasSlotType(5) && !x.HasSlotType(4);
        bool Lh(ItemData d) => m.Get(d.ItemPreset) is { } x && x.HasSlotType(4) && !x.HasSlotType(5);
        r.TwoHander = weapons.First(d => !d.HasSkinType && WornEquipment.IsTwoHanded(d, m) && weapons.Any(s => s.HasSkinType && s.EquipSubtype == d.EquipSubtype));
        int kind = r.TwoHander.EquipSubtype;
        r.OneHander = weapons.First(d => !d.HasSkinType && WornEquipment.IsOneSlotWeapon(d, m) && !WornEquipment.IsDualWieldWeapon(d) && Rh(d));
        r.LeftHander = weapons.First(d => !d.HasSkinType && WornEquipment.IsOneSlotWeapon(d, m) && Lh(d));
        r.SkinSame = weapons.First(s => s.HasSkinType && s.EquipSubtype == kind && WornEquipment.IsTwoHanded(s, m));
        r.SkinOther = weapons.First(s => s.HasSkinType && s.EquipSubtype != kind && WornEquipment.IsOneSlotWeapon(s, m) && !WornEquipment.IsDualWieldWeapon(s) && Rh(s));
        r.SkinLeft = weapons.First(s => s.HasSkinType && WornEquipment.IsOneSlotWeapon(s, m) && Lh(s));
        TestContext.WriteLine($"{DataSets.Name}: two-hander {r.TwoHander.Id} ({kind:x}), one-hander {r.OneHander.Id}, left {r.LeftHander.Id}, " +
            $"skins {r.SkinSame.Id} / {r.SkinOther.Id} ({r.SkinOther.EquipSubtype:x}) / {r.SkinLeft.Id}");
        return r;
    }

    sealed class Wearer
    {
        public readonly Rig R;
        readonly List<EquipItem> worn = new();
        public readonly PcInfo Record;
        public readonly List<MessageBoxData> Boxes = new();
        public readonly List<int> Notices = new();
        public readonly List<string> Sounds = new();
        public readonly InventoryEquip Equip;
        public readonly ItemBook Book = new() { TabOf = _ => 1, BaseSlots = _ => 2 };
        long uid = 100;

        public Wearer(Rig r)
        {
            R = r;
            Record = new PcInfo { Gender = Gender, Level = 99, Equips = worn };
            var view = new InventoryView(Book) { ServerTime = () => 1000 };
            Book.Apply(new ItemMessage.LoadTab(1, new[] { new EquipItem { Id = r.OneHander.Id, Uid = 1, InventorySlot = 0, Amount = 1, Rarity = 1 } }));
            Equip = new InventoryEquip { Model = () => r.Model, View = () => view, Wearer = () => Record, ShowBox = Boxes.Add, SystemNoticeId = Notices.Add, WarningSound = Sounds.Add };
        }

        public void Wear(ItemData d, int slot) => worn.Add(new EquipItem { Id = d.Id, Uid = ++uid, Slot = (EquipSlot)slot, Amount = 1, Rarity = 1 });

        public Item Bag(ItemData d)
        {
            var it = InventoryController.ToItem(new EquipItem { Id = d.Id, Uid = ++uid, Amount = 1, Rarity = 1 }, R.T.Items);
            return it;
        }

        public string LastBox => Boxes.Count > 0 ? Boxes[^1].Msg : null;
    }

    [Test]
    [GameData]
    public void ASkinWeaponMustFitTheGameWeaponInTheHand()
    {
        var r = Load();
        var w = new Wearer(r);
        w.Wear(r.TwoHander, 5);
        Assert.That(w.Equip.CanEquipItem(w.Bag(r.SkinSame), 5, 1), Is.True, "a skin of the two-hander's kind fits");
        Assert.That(w.Boxes, Is.Empty);
        Assert.That(w.Equip.CanEquipItem(w.Bag(r.SkinOther), 5, 1), Is.False, "a skin of another kind over the two-hander");
        Assert.That(w.LastBox, Is.EqualTo(r.T.Common(InventoryEquip.SkinMismatchBoxId)), "box 0xd2");
        var bare = new Wearer(r);
        Assert.That(bare.Equip.CanEquipItem(bare.Bag(r.SkinOther), 5, 1), Is.True, "no game weapon in the hand: any kind (category 0)");
    }

    [Test]
    [GameData]
    public void AClosedSurvivalTabRefusesTheEquipRequest()
    {
        var r = Load();
        var w = new Wearer(r);
        w.Record.JobGroup = Enumerable.Range(2, 98).First(j => r.OneHander.IsJobAllowed(j));
        int sent = 0;
        w.Equip.View().RequestEquip = (_, _, _) => sent++;
        w.Equip.SurvivalRefused = id => id == r.OneHander.Id;
        Assert.That((w.Equip.RequestEquipItem(w.Bag(r.OneHander), 0, 0, true), sent), Is.EqualTo((0, 0)));
        w.Equip.SurvivalRefused = _ => false;
        Assert.That((w.Equip.RequestEquipItem(w.Bag(r.OneHander), 0, 0, true), sent), Is.EqualTo((1, 1)), "another field");
    }

    [Test]
    [GameData]
    public void AGameWeaponMustFitTheWornSkins()
    {
        var r = Load();
        var w = new Wearer(r);
        w.Wear(r.SkinOther, 5);
        Assert.That(w.Equip.CanEquipItem(w.Bag(r.TwoHander), 5, 0), Is.False, "a two-hander under a skin of another kind");
        Assert.That(w.LastBox, Is.EqualTo(r.T.Common(InventoryEquip.SkinBlocksBoxId)), "box 0xd4");
        var same = new Wearer(r);
        same.Wear(r.SkinSame, 5);
        Assert.That(same.Equip.CanEquipItem(same.Bag(r.TwoHander), 5, 0), Is.True, "the skin of its kind fits");
        Assert.That(same.Equip.CanEquipItem(same.Bag(r.OneHander), 5, 0), Is.False, "a one-hander under a two-handed skin");
        Assert.That(same.LastBox, Is.EqualTo(r.T.Common(InventoryEquip.SkinBlocksBoxId)), "box 0xd4");
    }

    [Test]
    [GameData]
    public void AOneHanderOverATwoHanderNeedsTheOtherHandsSkinOff()
    {
        var r = Load();
        var w = new Wearer(r);
        w.Wear(r.TwoHander, 5);
        Assert.That(w.Equip.CanEquipItem(w.Bag(r.OneHander), 5, 0), Is.True, "nothing in the other hand's skin");
        w.Wear(r.SkinLeft, 4);
        Assert.That(w.Equip.CanEquipItem(w.Bag(r.OneHander), 5, 0), Is.False, "the left hand's skin under the two-hander");
        Assert.That(w.LastBox, Is.EqualTo(r.T.Common(InventoryEquip.PairSkinBoxId)), "box 0xd6");
    }

    [Test]
    [GameData]
    public void ATwoHanderSwappingTwoHandItemsNeedsABagCell()
    {
        var r = Load();
        var w = new Wearer(r);
        w.Wear(r.OneHander, 5);
        w.Wear(r.LeftHander, 4);
        Assert.That(w.Equip.CanEquipItem(w.Bag(r.TwoHander), 5, 0), Is.True, "a free cell in the weapon tab");
        w.Book.Apply(new ItemMessage.LoadTab(1, new[]
        {
            new EquipItem { Id = r.OneHander.Id, Uid = 1, InventorySlot = 0, Amount = 1, Rarity = 1 },
            new EquipItem { Id = r.OneHander.Id, Uid = 2, InventorySlot = 1, Amount = 1, Rarity = 1 },
        }));
        Assert.That(w.Equip.CanEquipItem(w.Bag(r.TwoHander), 5, 0), Is.False, "the tab full: two hand items cannot both come off");
        Assert.That((w.Notices.Single(), w.Boxes.Count), Is.EqualTo((InventoryEquip.BagFullNoticeId, 0)), "notice 0x43, no box");
        Assert.That(w.Sounds, Is.EqualTo(new[] { InventoryController.BagWarningSound }), "PlaySystemSound(DAT_143ab78e8) after the notice (inventory.cpp:1540)");
        var one = new Wearer(r);
        one.Book.Apply(new ItemMessage.LoadTab(1, new[]
        {
            new EquipItem { Id = r.OneHander.Id, Uid = 1, InventorySlot = 0, Amount = 1, Rarity = 1 },
            new EquipItem { Id = r.OneHander.Id, Uid = 2, InventorySlot = 1, Amount = 1, Rarity = 1 },
        }));
        one.Wear(r.OneHander, 5);
        Assert.That(one.Equip.CanEquipItem(one.Bag(r.TwoHander), 5, 0), Is.True, "one hand item swaps into the cell the two-hander leaves");
    }
}
