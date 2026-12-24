using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The extra button of the home rows (OnClickExtraButton @0x1413025a0).</summary>
public partial class MeratMarketDialogTests
{
    [Test, GameData]
    public void TheHomeButtonOpensTheCoinShopThePaybackOrTheAddress()
    {
        var r = LoadModelHouse();
        var t = r.Model.Tables;
        var asked = new List<string>();
        (r.C.OpenCoinShop, r.C.TogglePayback, r.C.OpenWebPage) = (c => asked.Add("coin " + c), () => asked.Add("payback"), a => asked.Add(a));
        int box = FirstItem(r, d => d.OpenGachaBoxParam0 != 0 && t.GachaBoxes.Coin(d.OpenGachaBoxParam0) is { ItemId: > 0 }, "a gacha box with a coin");
        int coin = t.GachaBoxes.Coin(t.Items.Get(box).OpenGachaBoxParam0).Value.ItemId;
        MeratProduct Button(int id, byte kind, string address = "") => Ad(id, m => { m.Type = 7; m.ItemId = box; m.Value158 = kind; m.Text160 = address; });
        var products = new[] { Button(61, 0), Button(62, 1), Button(63, 2, "https://example.invalid/"), Button(64, 2) };
        r.C.Held.Apply(Answer(0x67, products));
        foreach (var p in products) r.C.OnCallback("OnClickExtraButton", new object[] { MeratMarketRows.Key(p.Key) });
        Assert.That(asked, Is.EqualTo(new[] { "coin " + coin, "payback", "https://example.invalid/" }));

        var env = new MeratRowEnv { Model = r.Model, Now = Now };
        Assert.That(MeratMarketRows.Home(products[0], null, env)["extraButtonText"], Is.EqualTo("$s_itemgacha_dialog_coinshop_open"));
        Assert.That(MeratMarketRows.Home(products[0], null, env)["itemSeason"], Is.EqualTo(t.GachaBoxes.SeasonOf(t.Items.Get(box).OpenGachaBoxParam0)));
        Assert.That(MeratMarketRows.Home(products[1], null, env)["showExtraButton"], Is.False, "no payback now");
        env.PaybackButton = () => "back";
        Assert.That((MeratMarketRows.Home(products[1], null, env)["showExtraButton"], MeratMarketRows.Home(products[1], null, env)["extraButtonText"]), Is.EqualTo(((object)true, (object)"back")));
        const string address = "$s_meratmarket_text_changeable_extra_button_label";
        (object, string) Address() => MeratMarketRows.Home(products[2], null, env) is var row ? (row["showExtraButton"], $"{row["extraButtonText"]}") : default;
        Assert.That(t.Common("s_word_homepage"), Is.Not.Empty);
        env.Translate = k => k;
        Assert.That(Address(), Is.EqualTo(((object)true, t.Common("s_word_homepage"))), "data without the label");
        env.Translate = _ => "Go";
        Assert.That(Address(), Is.EqualTo(((object)true, address)));
        Assert.That(MeratMarketRows.Home(products[3], null, env)["showExtraButton"], Is.False, "no address");
        env.CanOpenPage = _ => false;
        Assert.That(Address().Item1, Is.False, "an address that opens nothing");
        Assert.That(MeratMarketRows.Home(Ad(65, m => m.ItemId = OtherItem(t)), null, env).ContainsKey("showExtraButton"), Is.False, "an item without a coin");
    }

    /// <summary>A server that does not open the coin's shop does not leave the button without an answer.</summary>
    [Test, GameData]
    public void ACoinShopThatDoesNotOpenIsTold()
    {
        var r = LoadModelHouse();
        var t = r.Model.Tables;
        int box = FirstItem(r, d => d.OpenGachaBoxParam0 != 0 && t.GachaBoxes.Coin(d.OpenGachaBoxParam0) is { ItemId: > 0 }, "a gacha box with a coin");
        int coin = t.GachaBoxes.Coin(t.Items.Get(box).OpenGachaBoxParam0).Value.ItemId;
        var p = Ad(61, m => { m.Type = 7; m.ItemId = box; m.Value158 = 0; });
        r.C.Held.Apply(Answer(0x67, p));
        int now = int.MaxValue - 5, held = 0;      // the tick count wraps
        bool open = false;
        (r.C.Clock, r.C.HeldCount, r.C.ShopOpened) = (() => now, id => id == coin ? held : -1, () => open);
        List<string> After(int ms)
        {
            r.Notices.Clear();
            r.C.OnCallback("OnClickExtraButton", new object[] { MeratMarketRows.Key(p.Key) });
            now = unchecked(now + ms);
            r.C.Tick();
            return r.Notices;
        }
        Assert.That(After(MeratMarketDialogController.CoinShopWaitMs - 1), Is.Empty, "still waiting");
        Assert.That(After(MeratMarketDialogController.CoinShopWaitMs), Is.EqualTo(new[] { Common(t, "s_itemgacha_dialog_not_enough_capsulemachine", t.ItemName(coin)) }));
        r.C.Tick();
        Assert.That(r.Notices, Has.Count.EqualTo(1), "told once");
        held = 2;
        Assert.That(After(MeratMarketDialogController.CoinShopWaitMs), Is.EqualTo(new[] { t.Common("s_itemgacha_dialog_err_unknown") }));
        Assert.That(r.Notices[0], Is.Not.Empty);
        open = true;
        Assert.That(After(MeratMarketDialogController.CoinShopWaitMs), Is.Empty, "the shop is open");
    }

    /// <summary>The global client's home row and its button know the payback alone (@0x140a2e190).</summary>
    [Test, GameData]
    public void TheGlobalHomeButtonIsThePaybacksOnly()
    {
        var r = LoadModelHouse();
        r.C.Gms2 = true;
        var asked = new List<string>();
        (r.C.OpenCoinShop, r.C.TogglePayback, r.C.OpenWebPage) = (c => asked.Add("coin " + c), () => asked.Add("payback"), a => asked.Add(a));
        int box = FirstItem(r, d => d.OpenGachaBoxParam0 != 0 && r.Model.Tables.GachaBoxes.Coin(d.OpenGachaBoxParam0) is { ItemId: > 0 }, "a gacha box with a coin");
        var products = new byte[] { 0, 1, 2 }.Select(kind => Ad(61 + kind, m => { m.ItemId = box; m.Value158 = kind; m.Text160 = "https://example.invalid/"; })).ToArray();
        r.C.Held.Apply(Answer(0x67, products));
        foreach (var p in products) r.C.OnCallback("OnClickExtraButton", new object[] { MeratMarketRows.Key(p.Key) });
        Assert.That(asked, Is.EqualTo(new[] { "payback" }));

        var env = new MeratRowEnv { Model = r.Model, Now = Now, Gms2 = true, PaybackButton = () => "back" };
        Assert.That(MeratMarketRows.Home(products[0], null, env).ContainsKey("showExtraButton"), Is.False);
        Assert.That(products.Skip(1).Select(p => MeratMarketRows.Home(p, null, env)["showExtraButton"]), Is.EqualTo(new object[] { true, false }));
    }
}
