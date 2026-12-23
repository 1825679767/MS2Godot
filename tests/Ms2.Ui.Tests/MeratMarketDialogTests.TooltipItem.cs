using Ms2.Net.Packets;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The product tooltip's item: the slot it is compared in, the side of its lines, a player's texts and a score's plays.</summary>
public partial class MeratMarketDialogTests
{
    [Test, GameData]
    public void ThePurchaseLimitIsALineOfTheProductNotOfTheWornItem()
    {
        var (t, model) = Tables();
        int equip = Equip(t, 2);
        Wear(model, equip);
        var tip = MeratProductTooltip.Of(model, PremiumOf(equip, m => (m.BuyLimit, m.BuyLimitMax) = (1, 2)), null);
        Assert.That((Product(tip).ContainsKey("textBgArr"), ((IDictionary<string, object>)tip["lhsTooltip"]).ContainsKey("textBgArr"), tip.ContainsKey("textBgArr")),
            Is.EqualTo((true, false, false)));
    }

    /// <summary>FUN_141349210 reads one slot: a two-handed weapon does not fall back to the left hand as the bag's compare does.</summary>
    [Test, GameData]
    public void AProductIsComparedInItsOwnSlotOnly()
    {
        var (t, model) = Tables();
        var staff = t.Items.Ids().Select(t.Items.Get).First(d => d is { EquipSubtype: not (0x1f or 0x22) } && !d.HasSkinType && WornEquipment.IsTwoHanded(d, t.ItemModels));
        var shield = t.Items.Ids().Select(t.Items.Get).First(d => d is { HasSkinType: false, IsEquipItem: true } && t.ItemModels.Get(d.ItemPreset)?.FirstSlotType == 4);
        var record = new PcInfo { Equips = new List<EquipItem> { new() { Id = shield.Id, Uid = 999, Rarity = 1, Slot = (EquipSlot)4 } } };
        var worn = WornEquipment.Of(record, t.Items, t.ItemModels);
        var item = Item.Create(staff, 1);
        Assert.That(worn.ForCompare(item, t.ItemModels, false)?.ItemId, Is.EqualTo(shield.Id), "the bag's compare");
        model.LocalPlayer = () => record;
        Assert.That(MeratProductTooltip.Of(model, PremiumOf(staff.Id), null)["tooltip"], Is.Not.EqualTo(CompareForm));
    }

    [Test, GameData]
    public void APlayersTagsAreNotReadAsMarkup()
    {
        var (t, model) = Tables();
        var p = Listing(7, OtherItem(t));
        (p.Ugc.SellerName, p.Ugc.Title) = ("a<b>", "<b>one,two");
        var lines = (IDictionary<string, object>)Product(MeratProductTooltip.Of(model, p, null))["marketDesc"];
        Assert.That(lines["tag"], Is.EqualTo(PlayerText.Escape(MeratMarketRegisterDialogController.TagsHead("<b>one,two"))).And.Not.Contain("<b>"));
        Assert.That(lines["seller"], Does.Not.Contain("<b>"));
    }

    [Test, GameData]
    public void AMusicProductsTooltipIsTheScoresWithAllItsPlays()
    {
        var (t, model) = Tables();
        Assume.That(t.Items.Get(model.MusicScoreItemId), Is.Not.Null, "the score item in this data");
        var p = Listing(7, 0);
        p.Ugc.CategoryId = 401;
        p.Ugc.Music = new MeratMusicNote(5, 61000, 3, "writer", "my title", "", 0, 77, 0, "");
        var item = MeratProductTooltip.CreateItem(model, p);
        Assert.That((item.Record.MusicOwnerId, item.Record.RemainUses), Is.EqualTo((77L, t.Items.Get(model.MusicScoreItemId).MusicPlayCount)));
        var tip = MeratProductTooltip.Of(model, p, null);
        Assert.That(string.Join("\n", tip.Values.OfType<string>()), Does.Contain("my title").And.Contain("writer"));
        Assert.That(tip.ContainsKey("marketDesc"), Is.True);
    }
}
