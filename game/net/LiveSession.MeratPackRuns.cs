#if MS2_TESTHOOKS
using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Avm2;
using Ms2.Net.Packets;

namespace Ms2Godot.Net;

/// <summary>
/// The live run's merat pack step (MS2_LIVE_COMBAT_STEP): meratpack:&lt;product&gt;:&lt;choice&gt;[:basket] buys a choice of a premium
/// product (0 the product itself, 1.. its packs) through the market's own buttons: the product is searched by its category, its buy or basket button
/// clicked, the choice picked in the bill's list, and with "basket" the line then bought from the basket. Prints the buy packet and
/// the merats and pieces before and after. Shots: meratpack_&lt;product&gt;_&lt;choice&gt;_bill/basket/after.
/// </summary>
public partial class LiveSession
{
    internal async Task<bool> MeratPackStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        if (!step.StartsWith("meratpack:")) return false;
        var a = step.Split(':');
        int product = int.Parse(a[1]), choice = int.Parse(a[2]);
        bool basket = a.Length > 3 && a[3] == "basket";
        string tag = $"meratpack_{product}_{choice}";
        if (hud.MeratMarketDialog is not { IsClosed: false }) hud.OpenWindowScripted("meratmarket");
        var mm = hud.MeratMarketDialog;
        MeratProduct Find() => MeratHeld.SearchProducts.Concat(MeratHeld.Premium).FirstOrDefault(p => p.Kind == 0 && p.Key.PremiumId == product);
        await until(() => mm.Host != null, 60 * 5);
        await frames(60);
        for (int i = 0; i < 6 && Find() == null; i++)
        {
            mm.SearchByCategory(1, 40300);
            await until(() => Find() != null, 60 * 4);
        }
        if (Find() is not { Premium: { } premium } found) { check($"{tag}: product listed", false); return true; }
        long Pieces() => Items.All.Where(i => i.Id == premium.ItemId).Sum(i => Math.Max(1L, i.Amount));
        long merats = mm.BlueBalance(), pieces = Pieces();
        GD.Print($"live: combat {tag}: packs {string.Join(", ", premium.Subs.Select(s => $"{s.Id}={s.Quantity} for {s.SalePrice}"))}; merats {merats}, item {premium.ItemId} x{pieces}");

        MeretMarketPacket answer = null;
        void Received(MeretMarketPacket p) { if (p.Mode == 0x6a || p.Mode == 0x6c) answer ??= p; }
        var send = mm.Purchases.Send;
        MeretMarketReceived += Received;
        mm.Purchases.Send = b =>
        {
            GD.Print($"live: combat {tag}: buy packet product {b.PremiumId} option {b.Option} price {b.Price} quantity {b.Quantity}");
            return send(b);
        };
        try
        {
            mm.OnCallback(basket ? "OnClickBasket" : "OnClickBuy", new object[] { mm.Host.Obj(("productOID", "P_" + product)) });
            await frames(45);
            if (hud.MarketBillDialog is not { } bill) { check($"{tag}: bill open", false); return true; }
            var list = bill.Host.Get(bill.Host.Child("m_option"), "m_list");
            bill.Host.Set(list, "selectedIndex", choice);
            await frames(20);
            shot(tag + "_bill.png");
            bill.OnCallback("onClickBuy", Array.Empty<object>());
            await frames(45);
            if (basket)
            {
                int line = MeratHeld.Basket.Count - 1;
                GD.Print($"live: combat {tag}: basket line {line} option {MeratHeld.GetBasketLine(line)?.Option}, merats {mm.BlueBalance()}");
                mm.ChangeTab(6);        // the basket's rows take their clicks on its tab
                await frames(45);
                shot(tag + "_basket.png");
                mm.OnCallback("OnClickBuyBasketItem", new object[] { mm.Host.Obj(("index", line)) });
                await frames(45);
                if (hud.MarketBillDialog is not { } second) { check($"{tag}: basket bill open", false); return true; }
                shot(tag + "_basketbill.png");
                second.OnCallback("onClickBuy", Array.Empty<object>());
            }
            await until(() => answer != null, 60 * 8);
            await until(() => mm.BlueBalance() != merats, 60 * 5);
            await frames(60);
        }
        finally { MeretMarketReceived -= Received; mm.Purchases.Send = send; }
        GD.Print($"live: combat {tag}: answer {(answer == null ? "none" : $"0x{answer.Mode:x2}")}; merats {merats} -> {mm.BlueBalance()}, item x{pieces} -> x{Pieces()}; "
                 + $"notice '{hud.SystemNoticesScripted.Last}' box '{hud.ShownBoxScripted()?.Msg}'");
        shot(tag + "_after.png");
        var sub = choice == 0 ? null : premium.Subs.OrderBy(s => s.Quantity).ElementAt(choice - 1);
        check($"{tag}: paid the choice's price", merats - mm.BlueBalance() == (sub?.SalePrice ?? premium.SalePrice));
        check($"{tag}: got the choice's pieces", Pieces() - pieces == (sub?.Quantity ?? premium.Quantity));
        for (int i = 0; i < 4 && hud.ShownBoxScripted() is { } b; i++) { hud.BagBoxAnswerScripted(b, 0, b.Extra ?? ""); await frames(20); }
        return true;
    }
}
#endif
