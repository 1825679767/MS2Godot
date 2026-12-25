using System.Globalization;
using Ms2.Ui.Items;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

// the chosen listing, or the item laid out to be sold: what it is, what it costs, and the one button that acts on it
public sealed partial class PhoneMarketWindow
{
    /// <summary>What the button of a chosen row does, once: only for the listing and the price it was drawn with.</summary>
    void Act(long id, string key)
    {
        if (ChosenRow is not (>= 0 and var row) || State.IdAt(row) != id || KeyOf(row) != key) { Mark(Details); return; }
        State.PickButton(row);
    }

    string KeyOf(int row) => State.GoodsAt(row) is { } g ? FormattableString.Invariant($"{g.Id} {g.State} {g.Each} {g.Count}") : State.MesosAt(row) is { } m ? FormattableString.Invariant($"{m.Id} {m.Mesos} {m.Price}") : "";

    /// <summary>Back to the filters, further things, and the yellow button.</summary>
    void Foot(string label, Action act, string why, string key, List<PhoneKit.Cell> more = null)
    {
        var box = FootOf(Details);
        int g = M.Gap, small = Math.Max(M.Button, (box.W - 3 * g) / 5), x = box.X;
        void Small(string name, string text, string icon, Action tap)
        {
            Details.Parts.Add(Kit.Button(name, new PhoneRect(x, box.Y, small, box.H), text, tap, size: M.S(40), icon: icon, iconHeight: M.S(56), row: "sheet foot"));
            x += small + g;
        }
        if (chosen != 0) Small("to form", null, "back", () => Choose(0));
        if (more is { Count: > 0 }) Small("more", Bags("more"), null, () => ShowMenu("more", Details, more));
        var main = Kit.Button("main", new PhoneRect(x, box.Y, box.Right - x, box.H), label, act, PhoneLook.Yellow, why, M.Big, row: "sheet foot");
        main.Key = key;
        Details.Parts.Add(main);
    }

    void GoodsSheet(int row)
    {
        var goods = State.GoodsAt(row);
        long id = goods.Id;
        (sheet.Slot, sheet.Binding) = (row, ChosenKey);
        FillSheet(Tip?.Invoke(id, false), controller.ItemOf(id, false), controller.WornBeside);
        int top = LayHead(), bottom = FootTop - M.Gap;
        bool more = goods.Count > 1;
        bottom = LayPrice(bottom, "price", T(more ? "$s_blackmarket_sell_totalprice" : "$s_blackmarket_list_column_price"), PhoneBagWindow.MesoPicture, null, goods.Each * Math.Max(1, goods.Count), !goods.Own && goods.Each > controller.Book.Mesos());
        if (more) bottom = LayPrice(bottom, "price each", T("$s_blackmarket_sell_price") + "  \u00d7 " + Shown(goods.Count), PhoneBagWindow.MesoPicture, null, goods.Each, false);
        var (note, color) = Coloured(T(State.NoteOf(row)), PhoneKit.OnCell);
        bottom = LayText(bottom, "note", note, color);
        Lines(top, bottom);
        string key = KeyOf(row);
        var cells = new List<PhoneKit.Cell>();
        if (Preview != null) cells.Add(new("preview", Bags("preview"), () => Preview(id)));
        if (Link != null) cells.Add(new("link", Bags("link"), () => Link(id)));
        string label = goods.State == 4 ? T("$s_shop_soldout") : T(State.ButtonOf(row));
        Foot(label, () => Act(id, key), State.RowEnabled(row) && goods.State != 4 ? null : State.Waiting || State.Loading ? Wait : label, key, cells);
    }

    void MesoSheet(int row)
    {
        var m = State.MesosAt(row);
        long id = m.Id;
        var c = ContentOf(Details);
        var (name, size) = Kit.Fit(m.Mesos, M.S(60), c.W - M.Foot, M.Foot, 1);
        double shape = Pictured(PhoneBagWindow.MesoPicture);
        int high = M.S(64), wide = shape > 0 ? (int)Math.Round(high * shape) : 0;
        var head = Kit.Text("details head 0", name[0], size, PhoneKit.White, c.X + M.TextMargin + wide + M.Gap, c.Y + M.Foot / 2);
        if (wide > 0) head.Icons.Add(new PhoneIcon(PhoneBagWindow.MesoPicture, new PhoneRect(c.X + M.TextMargin, c.Y + (M.Foot - high) / 2, wide, high)));
        Details.Parts.Add(head);
        foreach (string s in new[] { m.Words, m.PerUnit, m.Note })
            foreach (var l in PhoneMarkup.Plain(T(s ?? ""), PhoneKit.OnCell, PhoneLineKind.Main)) sheet.Lines.Add(l);
        int bottom = LayPrice(FootTop - M.Gap, "price", T("$s_mesoMarket_list_column_price"), IconOf(m.Price), null, Flat(m.Price), false);
        Lines(c.Y + M.Foot + M.Gap, bottom);
        string key = KeyOf(row);
        Foot(T(State.ButtonOf(row)), () => Act(id, key), State.RowEnabled(row) ? null : Wait, key);
    }

    // ---- the item laid out to be sold

    // the server takes it out of the bag before it says that the item is on sale: until then the sheet is what it was
    Item saleItem;
    IReadOnlyDictionary<string, object> saleTip;

    void SaleSheet()
    {
        if (State.Sale is not { } sale || !Selling)
        {
            sheet.Nothing = true;
            // beside an empty list, which says so itself, nothing
            sheet.Empty = PhoneMarkup.Text(Selling ? T("$s_blackmarket_notice_registeritem") : State.Notice == MarketNotice.Own ? "" : T(InventoryController.OfferKey + "choose"));
            BuildSheet(Details, sheet);
            (saleItem, saleTip) = (null, null);
            return;
        }
        (sheet.Slot, sheet.Binding) = (0, SaleKey);
        if (controller.ItemOf(sale.Uid, true) is { } now) (saleItem, saleTip) = (now, Tip?.Invoke(sale.Uid, true));
        if (saleItem?.Uid == sale.Uid) FillSheet(saleTip, saleItem, controller.WornBeside);
        else sheet.Name = PhoneMarkup.Text(sale.Name);
        int at = 0;
        void First(string label, string value)
        {
            string text = Flat(T(value));
            if (text.Length > 0) sheet.Lines.Insert(at++, new PhoneLine(PhoneLineKind.Main, label, PhoneKit.OnCell, text));
        }
        First(Flat(T("$s_blackmarket_price_in_shop")).Trim('(', ')'), State.ReferencePrice);
        First(Flat(T("$s_blackmarket_max_sell_price")).Trim('(', ')'), sale.MaxPrice);
        foreach (var l in PhoneMarkup.Plain(State.Told(MarketText.Fee), PhoneKit.OnCell, PhoneLineKind.Main)) sheet.Lines.Insert(at++, l);
        int top = LayHead(), bottom = FootTop - M.Gap;
        bottom = LayPrice(bottom, "total", T("$s_blackmarket_sell_totalprice"), PhoneBagWindow.MesoPicture, null, State.Total, false, PhoneKit.Yellow);
        if (State.Setup.PriceWords)
        {
            var (words, color) = Coloured(State.Told(MarketText.PriceWords), PhoneKit.OnCell);
            bottom = LayText(bottom, "words", words, color);
        }
        string each = T("$s_blackmarket_sell_price");
        long price = State.PriceEach;
        int pieces = State.Pieces;
        bottom = LayPrice(bottom, "price each", each, PhoneBagWindow.MesoPicture, null, price, false, price == 0 ? PhoneKit.InField : PhoneKit.White,
            () => AskNumber(new PhoneNumberAsk(each, 1, Math.Max(1, State.MostEach), price, Ok, No, n => { if (State.Sale?.Uid == sale.Uid) State.Enter(MarketField.Price, n.ToString(CultureInfo.InvariantCulture)); })));
        if (sale.Count > 1)
            bottom = LayAmount(bottom, pieces, sale.Count, sale.Count, PhoneMarkup.Text(sheet.Name), Ok, n => { if (State.Sale?.Uid == sale.Uid) State.Enter(MarketField.Amount, n.ToString(CultureInfo.InvariantCulture)); });
        Lines(top, bottom);
        string key = FormattableString.Invariant($"sell {sale.Uid} {price} {pieces}");
        var box = FootOf(Details);
        int small = Math.Max(M.Button, (box.W - 3 * M.Gap) / 5);
        Details.Parts.Add(Kit.Button("clear", new PhoneRect(box.X, box.Y, small, box.H), null, State.PickClearSale, why: State.Waiting ? Wait : null, icon: "back", iconHeight: M.S(56), row: "sheet foot"));
        var main = Kit.Button("main", new PhoneRect(box.X + small + M.Gap, box.Y, box.W - small - M.Gap, box.H), T("$s_blackmarket_btn_register"), () =>
        {
            if (State.Sale?.Uid == sale.Uid && State.PriceEach == price && State.Pieces == pieces) State.PickRegister();
        }, PhoneLook.Yellow, State.RegisterEnabled ? null : Wait, M.Big, row: "sheet foot");
        main.Key = key;
        Details.Parts.Add(main);
    }
}
