using Ms2.Net.Packets;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The home row's coin shop button and gacha season (asitemslot.cpp:2536-2561, :2657-2661).</summary>
public partial class MeratMarketDialogTests
{
    /// <summary>Every item of the data that is a gacha box or an item box: the coin its product's button opens the coin shop for.</summary>
    static (int Box, int Holder, int Coin) CoinShopItems(GameTables t)
    {
        int box = 0, holder = 0, coin = 0;
        foreach (int id in t.Items.Ids())
        {
            if (t.Items.Get(id) is not { } d || (box != 0 || d.OpenGachaBoxParam0 == 0) && (holder != 0 || d.FunctionName != "OpenItemBox")) continue;
            int c = t.GachaBoxes.CoinItemOfItem(id, t.Items, t.IndividualDrops);
            if (c == 0) continue;
            if (d.OpenGachaBoxParam0 != 0) (box, coin) = (id, c); else holder = id;
            if (box != 0 && holder != 0) break;
        }
        return (box, holder, coin);
    }

    [Test, GameData]
    public void AHomeRowOfAGachaBoxHasTheCoinShopButtonAndItsSeason()
    {
        var (t, model) = Tables();
        var env = new MeratRowEnv { Model = model, Now = Now };
        var (box, holder, coin) = CoinShopItems(t);
        TestContext.WriteLine($"gacha box {box} (coin {coin}), an item box with one {holder}");
        Assert.That(box, Is.Not.Zero);
        Assert.That(t.GachaBoxes.IsCoinItem(coin), Is.True);
        var row = MeratMarketRows.Home(Ad(702, m => m.ItemId = box), null, env);
        Assert.That((row["extraButtonText"], row["showExtraButton"]), Is.EqualTo(("$s_itemgacha_dialog_coinshop_open", true)));
        Assert.That(row["itemSeason"], Is.EqualTo(t.GachaBoxes.SeasonByCoinOrBoxItemId(t.Items.Get(box).OpenGachaBoxParam0)));
        if (holder != 0)
        {
            var held = MeratMarketRows.Home(Ad(703, m => m.ItemId = holder), null, env);
            Assert.That(held["showExtraButton"], Is.EqualTo(true), "a box that holds a gacha box");
            Assert.That(held, Does.Not.ContainKey("itemSeason"));
        }
        var plain = MeratMarketRows.Home(Ad(704, m => m.ItemId = OtherItem(t)), null, env);
        Assert.That(plain, Does.Not.ContainKey("showExtraButton").And.Not.ContainKey("itemSeason"));
        var changeable = MeratMarketRows.Home(Ad(705, m => { m.ItemId = box; m.Value158 = 2; }), null, env);
        Assert.That(changeable["extraButtonText"], Is.EqualTo("$s_meratmarket_text_changeable_extra_button_label"));
        var preview = MeratMarketRows.Home(Ad(706, m => { m.ItemId = box; m.StartDate = Now + 100; m.EndDate = Now + 200; m.HasEvent = true; m.EventStart = Now - 10; m.EventEnd = Now + 10; }), null, env);
        Assert.That(preview, Does.Not.ContainKey("showExtraButton"), "no button in the preview");
    }

    /// <summary>OnClickExtraButton (uimeratmarketdialog.cpp:4145): the coin of the product's item goes to the shop; a product with an
    /// extra kind of its own opens no coin shop.</summary>
    [Test, GameData]
    public void TheExtraButtonOpensTheCoinShopOfTheProductsItem()
    {
        var (t, model) = Tables();
        var (box, _, coin) = CoinShopItems(t);
        var opened = new List<int>();
        var c = new MeratMarketDialogController { Send = _ => { }, OpenCoinShop = opened.Add };
        var (_, errs, _) = Load(c, model);
        MeratProduct Premium(int id, Action<MeratPremiumProduct> set) => new() { Kind = 0, Key = new MeratKey(id, 0), Premium = Ad(id, set).Premium };
        c.Held.Apply(new MeretMarketBrowse
        {
            Mode = 0x1b, Page = 1, Count = 3, Total = 3,
            Products = new List<MeratProduct> { Premium(710, m => m.ItemId = box), Premium(711, m => { m.ItemId = box; m.Value158 = 2; }), Premium(712, m => m.ItemId = OtherItem(t)) },
        });
        foreach (string key in new[] { "P_710", "P_711", "P_712", "P_799" }) c.OnCallback("onClickExtraButton", new object[] { key });
        Assert.That(opened, Is.EqualTo(new[] { coin }));
        Assert.That(errs, Is.Empty);
    }
}
