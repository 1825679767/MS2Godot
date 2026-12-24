using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The own player as the beauty shop's avatar: the preview changes the live worn lists and tells the views.</summary>
public class BeautyOwnAvatarTests
{
    static int? Layer(int id) => 0;

    static MyCharacter Me(params (int id, long uid, EquipSlot slot)[] worn)
    {
        var me = new MyCharacter { User = new UserBlock { Skin = new SkinColor(new Rgba(1, 2, 3, 4), new Rgba(5, 6, 7, 8)) } };
        me.Equips = worn.Select(w => new EquipItem { Id = w.id, Uid = w.uid, Slot = w.slot }).ToList();
        me.Outfit2 = new List<EquipItem>();
        return me;
    }

    [Test]
    public void EquipReplacesTheSlotAndRedrawsTheViews()
    {
        var me = Me((100, 1, EquipSlot.HR), (200, 2, EquipSlot.CL));
        int changed = 0; me.Changed += () => changed++;
        var a = new BeautyOwnAvatar(me, Layer);
        a.Equip(new EquipItem { Id = 101, Uid = 9, Slot = EquipSlot.HR });
        Assert.That(me.Equips.Select(e => e.Uid), Is.EquivalentTo(new long[] { 2, 9 }));
        Assert.That(changed, Is.EqualTo(1));
        a.Unequip(me.Equips.First(e => e.Uid == 9));
        Assert.That(me.Equips.Select(e => e.Uid), Is.EqualTo(new long[] { 2 }));
        Assert.That(changed, Is.EqualTo(2));
    }

    [Test]
    public void AnItemWithoutAModelPresetIsNotWornAndRaisesNothing()
    {
        var me = Me((100, 1, EquipSlot.HR));
        int changed = 0; me.Changed += () => changed++;
        new BeautyOwnAvatar(me, _ => null).Equip(new EquipItem { Id = 101, Uid = 9, Slot = EquipSlot.HR });
        Assert.That(me.Equips.Select(e => e.Uid), Is.EqualTo(new long[] { 1 }));
        Assert.That(changed, Is.EqualTo(0));
    }

    [Test]
    public void AnItemIsRealByItsKindNotByItsUid()
    {
        var me = Me((100, 1, EquipSlot.HR));
        var a = new BeautyOwnAvatar(me, Layer, id => id == 101);
        a.Equip(new EquipItem { Id = 101, Uid = 9, Slot = EquipSlot.HR });
        Assert.That(a.IsRealItem(new EquipItem { Id = 101, Uid = 9 }), Is.True);    // a previewed kind item
        Assert.That(a.IsRealItem(new EquipItem { Id = 100, Uid = 1 }), Is.False);   // worn at the start, not of the kind
        Assert.That(new BeautyOwnAvatar(me, Layer).IsRealItem(new EquipItem { Id = 101 }), Is.False);
    }

    /// <summary>MyPC::vfunc_128 (mypc.cpp:4895-4905): an item with a model preset taken off is excluded from the auto-equip,
    /// whether or not the take-off found it worn; one without a model preset is not.</summary>
    [Test]
    public void ATakeOffOfAnItemWithAModelPresetExcludesItFromTheAutoEquip()
    {
        var me = Me((100, 1, EquipSlot.HR), (200, 2, EquipSlot.CL));
        var excluded = new List<long>();
        var a = new BeautyOwnAvatar(me, id => id == 300 ? null : 0) { TakenOff = excluded.Add };
        a.Unequip(new EquipItem { Id = 100, Uid = 1, Slot = EquipSlot.HR });
        a.Unequip(new EquipItem { Id = 150, Uid = 5, Slot = EquipSlot.HR });    // not worn, a model preset
        a.Unequip(new EquipItem { Id = 300, Uid = 3, Slot = EquipSlot.CL });    // no model preset
        Assert.That(excluded, Is.EqualTo(new long[] { 1, 5 }));
        Assert.That(me.Equips.Select(e => e.Uid), Is.EqualTo(new long[] { 2 }));
    }

    [Test]
    public void SkinColoursComeFromTheUserBlockAndNotifyOnChange()
    {
        var a = new BeautyOwnAvatar(Me((100, 1, EquipSlot.HR)), Layer);
        var seen = new List<(int, int)>();
        a.SkinChanged = (c0, c1) => seen.Add((c0, c1));
        Assert.That(a.GetSkinColor(0), Is.Not.EqualTo(a.GetSkinColor(1)));
        Assert.That(UserSkinColor.UnpackRgb(a.GetSkinColor(0)), Is.EqualTo(new Rgba(1, 2, 3, 4)));
        Assert.That(UserSkinColor.UnpackRgb(a.GetSkinColor(1)), Is.EqualTo(new Rgba(5, 6, 7, 8)));
        a.SetSkinColor(1, 0x112233);
        Assert.That(a.GetSkinColor(1), Is.EqualTo(0x112233));
        Assert.That(seen, Is.EqualTo(new[] { (a.GetSkinColor(0), 0x112233) }));
    }

    [Test]
    public void ACustomizeOverTheOwnPlayerPreviewsAndRestores()
    {
        var me = Me((100, 1, EquipSlot.HR), (200, 2, EquipSlot.CL));
        var avatar = new BeautyOwnAvatar(me, Layer);
        var c = new BeautyCustomize(avatar);
        avatar.Equip(new EquipItem { Id = 101, Uid = 9, Slot = EquipSlot.HR });
        Assert.That(c.GetAdded().ContainsKey(9), Is.True);
        Assert.That(c.GetRemoved().ContainsKey(1), Is.True);
        c.RestoreAll();
        Assert.That(me.Equips.Select(e => e.Uid), Is.EquivalentTo(new long[] { 1, 2 }));
    }

    [Test]
    public void AnOutfitItemTakenOffAndRestoredGoesBackIntoTheOutfitListAndNotOverTheGear()
    {
        var me = Me((100, 1, EquipSlot.CL));
        me.Outfit2 = new List<EquipItem> { new EquipItem { Id = 300, Uid = 5, Slot = EquipSlot.CL } };
        var a = new BeautyOwnAvatar(me, Layer);   // the data layer is 0: only the outfit list says it is a variant-2 item
        var outfit = me.Outfit2[0];
        a.Unequip(outfit);
        Assert.That(me.Outfit2, Is.Empty);
        a.Equip(outfit.Clone());
        Assert.That(me.Equips.Select(e => e.Uid), Is.EqualTo(new long[] { 1 }), "the real gear stays");
        Assert.That(me.Outfit2.Select(e => e.Uid), Is.EqualTo(new long[] { 5 }), "once, in the outfit list");
    }

    [Test]
    public void ARestoreOfSeveralItemsRedrawsOnce()
    {
        var me = Me((100, 1, EquipSlot.HR), (200, 2, EquipSlot.CL), (210, 3, EquipSlot.SH));
        var avatar = new BeautyOwnAvatar(me, Layer);
        var c = new BeautyCustomize(avatar);
        avatar.Equip(new EquipItem { Id = 101, Uid = 9, Slot = EquipSlot.HR });
        avatar.Equip(new EquipItem { Id = 201, Uid = 10, Slot = EquipSlot.CL });
        avatar.Equip(new EquipItem { Id = 211, Uid = 11, Slot = EquipSlot.SH });
        int changed = 0; me.Changed += () => changed++;
        c.RestoreAll();
        Assert.That(me.Equips.Select(e => e.Uid), Is.EquivalentTo(new long[] { 1, 2, 3 }));
        Assert.That(changed, Is.EqualTo(1));
    }

    [Test]
    public void SetSlotHiddenUpdatesMyCharacterLookAndNotifiesOncePerChange()
    {
        var me = Me((100, 1, EquipSlot.HR), (11300000, 2, EquipSlot.CP));
        me.Outfit2 = new List<EquipItem> { new() { Id = 11300001, Uid = 3, Slot = EquipSlot.CP } };
        int hiddenEvents = 0; me.HiddenSlotsChanged += () => hiddenEvents++;
        var avatar = new BeautyOwnAvatar(me, Layer);

        avatar.SetSlotHidden(EquipSlot.CP, true);
        avatar.SetSlotHidden(EquipSlot.CP, true);   // idempotent: no duplicate redraw
        Assert.That(hiddenEvents, Is.EqualTo(1));
        Assert.That(WornEquips.Look(me.Equips, me.Outfit2, true, me.HiddenSlots).Select(e => e.Slot),
            Is.EqualTo(new[] { EquipSlot.HR }), "both gear and outfit caps omitted when CP is hidden");
        Assert.That(me.Equips.Count, Is.EqualTo(2), "cap remains worn");

        avatar.SetSlotHidden(EquipSlot.CP, false);
        Assert.That(hiddenEvents, Is.EqualTo(2));
        Assert.That(WornEquips.Look(me.Equips, me.Outfit2, true, me.HiddenSlots).Count(e => e.Slot == EquipSlot.CP),
            Is.EqualTo(2), "cap returns to look when shown");
    }

    /// <summary>A drag writes the worn item's extra data and model (itemcustomizecontroller_1.cpp, _2.cpp) and tells no item
    /// listener: the body is drawn again, no quest, set item, window or portrait hears of it.</summary>
    [Test]
    public void ANewShapeOfAWornItemIsNoPutOn()
    {
        var me = Me((100, 1, EquipSlot.HR), (200, 2, EquipSlot.CP));
        me.Equips[1].Appearance = new float[13];
        int told = 0, redrawn = 0;
        me.EquipChanged += () => told++; me.Changed += () => told++; me.PreviewWornReplaced += () => told++;
        me.WornReshaped += () => redrawn++;
        var a = new BeautyOwnAvatar(me, Layer);
        var c = new BeautyCustomize(a);
        c.SelectUid(2);
        for (int i = 1; i <= 3; i++) Assert.That(c.ReshapeEditItem(f => { f[11] = i; return true; }), Is.True);
        Assert.That((told, redrawn), Is.EqualTo((0, 3)));
        Assert.That(me.Equips.Single(e => e.Uid == 2).Appearance[11], Is.EqualTo(3f));
        Assert.That(c.GetModified().Keys, Is.EqualTo(new long[] { 2 }));

        c.RestoreAll();
        Assert.That(told, Is.EqualTo(3), "the restore puts the item on again and tells every view");
        Assert.That(me.Equips.Single(e => e.Uid == 2).Appearance[11], Is.EqualTo(0f));
    }

    /// <summary>An item that is not worn is put on, and a change inside a bracket goes out at its end as before.</summary>
    [Test]
    public void AShapeForAnItemNotWornOrInsideABracketIsAPutOn()
    {
        var me = Me((100, 1, EquipSlot.HR));
        int told = 0, redrawn = 0;
        me.PreviewWornReplaced += () => told++; me.WornReshaped += () => redrawn++;
        var a = new BeautyOwnAvatar(me, Layer);
        a.Reshape(new EquipItem { Id = 101, Uid = 9, Slot = EquipSlot.HR });
        Assert.That((told, redrawn), Is.EqualTo((1, 0)));
        a.BeginChange();
        a.Reshape(new EquipItem { Id = 101, Uid = 9, Slot = EquipSlot.HR, Appearance = new float[14] });
        Assert.That((told, redrawn), Is.EqualTo((1, 0)));
        a.EndChange();
        Assert.That((told, redrawn), Is.EqualTo((2, 0)));
    }
}
