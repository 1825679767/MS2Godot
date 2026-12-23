using System;
using System.Collections.Generic;
using Godot;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui.Shop;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// The merat bill with packs (res://tests/merat_bill_look.tscn): a product with packs of 10 and 50 pieces is bought in the market
/// window of the real HUD; the bill must list three choices and its total must follow the picked one. Then two basket lines, one a
/// pack, are bought together. With MS2_BILL_SHOTS=&lt;dir&gt; the three bills are saved as pictures. Quits 0 on pass, 1 on fail.
/// </summary>
public partial class MeratBillLookCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new MeratBillLookDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class MeratBillLookDriver : Node
{
    const int Product = 143060;
    LiveSession session;
    HudScene hud;
    MeratMarketDialogController market;
    int stage, wait, failures;
    readonly ulong startMs = Time.GetTicksMsec();

    void Check(string what, bool ok) { if (!ok) failures++; GD.Print($"merat bill: {(ok ? "PASS" : "FAIL")} {what}"); }

    void Shot(string name)
    {
        string dir = System.Environment.GetEnvironmentVariable("MS2_BILL_SHOTS");
        if (!string.IsNullOrEmpty(dir)) GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(dir, name + ".png"));
    }

    void Finish()
    {
        typeof(LiveSession).GetProperty("Instance")!.SetValue(null, null);
        session?.QueueFree();
        GD.Print($"merat bill: {(failures == 0 ? "OK" : "FAIL")} (failures={failures})");
        GetTree().Quit(failures == 0 ? 0 : 1);
        SetProcess(false);
    }

    static MeratPremiumProduct New(int id, int type, int count, long list, long sale, int bonus = 0) => new()
    {
        Id = id, Type = type, ItemId = 20000004, Grade = 1, Quantity = count, BonusQuantity = bonus, Price = list, SalePrice = sale, Currency = 1,
        JobFlags = 0xfff, Giftable = 1, Name = "",
    };

    /// <summary>The drop down of the bill's second line.</summary>
    static object Menu(MarketBillDialogController bill) =>
        bill.Host.Get(bill.Host.Invoke(bill.Host.Child("m_itemList"), "getRendererAt", 1), "m_dropdownOption");

    void Click(string callback, object arg) => market.OnCallback(callback, new[] { arg });
    object Oid => market.Host.Obj(("productOID", "P_" + Product));

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 120_000) { Check("in time", false); Finish(); return; }
        if (wait > 0) { wait--; return; }
        var bill = hud?.MarketBillDialog;
        switch (stage)
        {
            case 0:
                if (GetTree().CurrentScene is not HudScene h) return;
                hud = h;
                session = new LiveSession { Name = "LiveSession" };
                typeof(LiveSession).GetProperty("Instance")!.SetValue(null, session);
                market = hud.OpenMeratMarket();
                if (market == null) { Check("market open", false); Finish(); return; }
                market.BlueBalance = () => 10_000;
                market.Feature = _ => true;
                market.Buyer = new MeratBuyer { HasPlayer = () => true, JobGroup = () => 10, Level = () => 30, LevelCap = () => 99, ServerTime = () => 1500 };
                next(60);
                break;
            case 1:
                var m = New(Product, 1, 1, 7, 7);
                m.Subs.Add(New(Product + 1, 2, 10, 70, 65));
                m.Subs.Add(New(Product + 2, 2, 50, 350, 300, bonus: 5));
                market.Held.Apply(new MeretMarketBrowse
                {
                    Mode = 0x1b, Page = 1, Count = 1, Total = 1,
                    Products = new List<MeratProduct> { new() { Kind = 0, Key = new MeratKey(Product, 0), Premium = m } },
                });
                Click("OnClickBuy", Oid);
                next(60);
                break;
            case 2:
                if (bill == null) { Check("bill open", false); Finish(); return; }
                var list = bill.Host.Get(bill.Host.Child("m_option"), "m_list");
                Check("three choices", (int)Rt.ToNumber(bill.Host.Get(bill.Host.Get(list, "dataProvider"), "length")) == 3);
                Shot("bill_single");
                bill.Host.Set(list, "selectedIndex", 1);
                next(30);
                break;
            case 3:
                Shot("bill_pack");
                Check("the pack's price in the row", bill.Param.Rows[0].Price == 65);
                bill.Cancel();
                next(40);
                break;
            case 4:
                Click("OnClickBasket", Oid);
                next(60);
                break;
            case 5:
                if (bill == null) { Check("basket bill open", false); Finish(); return; }
                bill.Host.Set(bill.Host.Get(bill.Host.Child("m_option"), "m_list"), "selectedIndex", 1);
                next(20);
                break;
            case 6:
                bill.OnCallback("onClickBuy", Array.Empty<object>());
                next(40);
                break;
            case 7:
                Check("a basket line with the pack", market.Held.Basket.Count == 1 && market.Held.GetBasketLine(0).Option == Product + 1);
                market.ChangeTab(6);
                next(60);
                break;
            case 8:
                Shot("basket");
                market.Held.AddBasketLine(new MeratBasketEntry { Product = market.Held.GetBasketLine(0).Product });
                var rows = market.Host.RT.Construct(market.Host.RT.GetClass("Array"), Array.Empty<object>());
                market.Host.Invoke(rows, "push", market.Host.Obj(("index", 0)));
                market.Host.Invoke(rows, "push", market.Host.Obj(("index", 1)));
                Click("OnClickBuyBasketItemAll", rows);
                next(60);
                break;
            case 9:
                Check("two lines, 72 merats", bill?.Param.Rows.Count == 2 && bill.Param.Rows[0].Price + bill.Param.Rows[1].Price == 72);
                Shot("bill_two");
                bill.Host.Invoke(Menu(bill), "open");
                next(30);
                break;
            case 10:
                Shot("bill_two_open");
                bill.Host.Set(Menu(bill), "selectedIndex", 2);
                bill.Host.Invoke(Menu(bill), "close");
                next(30);
                break;
            case 11:
                Check("365 merats with the 50 pack in the second line", bill.Total == 365);
                Shot("bill_two_picked");
                Finish();
                break;
        }
        void next(int frames) { stage++; wait = frames; }
    }
}
