using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>A product's link in the chat (uimeratmarketdialog.cpp:1752).</summary>
public partial class MeratMarketDialogTests
{
    [Test, GameData]
    public void WithShiftAProductIsLinkedNotShown()
    {
        var r = LoadAvatars();
        var linked = new List<MeratProduct>();
        r.C.LinkProduct = linked.Add;
        r.C.LinkKeyHeld = () => true;
        var p = PremiumProduct(Equip(r.Model.Tables, 0));
        r.C.PreviewProduct(p);
        Assert.That((linked.Single(), r.C.PreviewEquip.Count, r.C.SelectedProduct), Is.EqualTo((p, 0, (MeratProduct)null)));

        var chat = new MessengerBrowser { Model = r.Model };
        p.Premium.Name = "a hat";
        Assert.That(chat.MeratProductLink(p), Is.Empty, "no category");
        p.Premium.CategoryId = 12;
        string link = chat.MeratProductLink(p);
        Assert.That(link, Does.Contain($"event:searchFromMeratmarket,{p.Premium.Id},7,{p.Premium.Id},0,,12,{p.Premium.ItemId}").And.Contain("a hat"));
        var design = Listing(7, p.Premium.ItemId);
        design.Ugc.CategoryId = 13;
        Assert.That(chat.MeratProductLink(design), Does.Contain($"event:searchFromMeratmarket,7,7,7,1,,13,{p.Premium.ItemId}"));
    }
}
