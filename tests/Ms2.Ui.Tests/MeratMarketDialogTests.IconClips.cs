using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The clips of the preview's equip icons (UIEquipIconContainer, AddPreviewSlot @0x1412efee0).</summary>
public partial class MeratMarketDialogTests
{
    static MeratMarketDialogController.PreviewIcon OnlyIcon(ModelHouseRun r) => r.C.PreviewEquip.Values.Single();

    static int NumChildren(ModelHouseRun r, object clip) => (int)Ms2.Avm2.Rt.ToNumber(r.Host.Get(clip, "numChildren"));

    static object Container(ModelHouseRun r, int kind) => r.Host.Invoke(r.Host.Child("m_charView"), "getContainer", kind);

    [Test, GameData]
    public void ATriedOnEquipGetsItsIconAndLosesItWhenTakenOff()
    {
        var r = LoadAvatars();
        int id = Equip(r.Model.Tables, 0);
        int before = NumChildren(r, Container(r, 0));
        r.C.PreviewProduct(PremiumProduct(id));
        var icon = OnlyIcon(r);
        Assert.That(icon.Clip, Is.Not.Null, "equipItem gave a clip");
        var slot = r.Host.Get(icon.Clip.Clip, "m_slot");
        Assert.That(Ms2.Avm2.Rt.IsNullish(slot), Is.False);
        Assert.That(icon.Clip.OpensProduct, Is.False, "clothes: no click on the slot (FUN_141b48710)");
        r.C.OnCallback("OnUnEquip", new object[] { r.C.PreviewEquip.Keys.Single() });
        Assert.That((icon.Clip, r.C.PreviewEquip.Count, NumChildren(r, Container(r, 0))), Is.EqualTo(((object)null, 0, before)));
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void AnotherItemInTheSameSlotKeepsTheClip()
    {
        var r = LoadAvatars();
        var t = r.Model.Tables;
        int a = Equip(t, 0);
        int SlotOf(int id) => t.ItemModels.Get(t.Items.Get(id).ItemPreset)?.FirstSlotType ?? 0;
        int b = FirstItem(r, d => d.Id != a && d.IsEquipItem && d.GenderLimit == t.Items.Get(a).GenderLimit && d.DoNotPreview == 0 && SlotOf(d.Id) == SlotOf(a) && SlotOf(a) != 0, "a second equip of the slot");
        r.C.PreviewProduct(PremiumProduct(a));
        var clip = OnlyIcon(r).Clip;
        r.C.PreviewProduct(PremiumProduct(b));
        Assert.That(OnlyIcon(r).Clip, Is.SameAs(clip), "changeEquipItem");
        Assert.That(clip.Icon.Product.Premium.ItemId, Is.EqualTo(b), "its tooltip is the new product's");
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void ARideIconsClickOpensItsProductAgain()
    {
        var r = LoadAvatars();
        int id = FirstItem(r, d => d.IsRideItem && d.DoNotPreview == 0, "a previewable ride item");
        var p = PremiumProduct(id);
        r.C.PreviewProduct(p);
        var clip = OnlyIcon(r).Clip;
        Assert.That(clip.OpensProduct, Is.True);
        var linked = new List<MeratProduct>();
        (r.C.LinkKeyHeld, r.C.LinkProduct) = (() => true, linked.Add);   // PreviewProduct tells which product it was given
        var slot = r.Host.Get(clip.Clip, "m_slot");
        r.Host.Invoke(slot, "dispatchEvent", r.Host.RT.Construct(r.Host.RT.GetClass("flash.events.MouseEvent"), new object[] { "click" }));
        Assert.That(linked, Is.EqualTo(new[] { p }), "OnClickPreviewSlot, once");
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }
}
