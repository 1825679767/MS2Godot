using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Shop;

public sealed partial class PhoneShopWindow
{
    static PhonePart Card(string name, PhoneRect box, Action tap, PhoneLook look) => new() { Name = name, Kind = PhoneKind.Field, Look = look, Box = box, Tap = tap, Clicks = true };

    /// <summary>Writes a text into a part: smaller when it is too long, and cut when that is not enough. Returns its width.</summary>
    double Put(PhonePart p, string s, int size, uint color, int x, int middle, double room, PhoneAlign align = PhoneAlign.Left)
    {
        if (string.IsNullOrEmpty(s) || room <= 0) return 0;
        int least = Math.Min(size, M.Least);
        while (size > least && Kit.Width(s, size) > room) size = Math.Max(least, size - Math.Max(1, size / 16));
        if (Kit.Width(s, size) > room) s = Kit.Cut(s, size, room);
        p.Texts.Add(new PhoneText(s, size, color, x, middle, align));
        return Kit.Width(s, size);
    }

    // ---- the categories

    void BuildKinds()
    {
        var cells = new List<PhoneKit.Cell>();
        var view = Kinds.Box.Less(M.CellGap);
        if (Selling)
        {
            if (Bag == null) return;
            for (int i = 0; i < Bag.Tabs.Count; i++)
            {
                int n = i;
                string icon = PhoneBagWindow.CategoryPicture(Bag.Tabs[i].Tab);
                cells.Add(new("category " + i, T(Bag.Tabs[i].Label), () => PickBagTab(n), Icon: icon != null && Kit.Font.Shape(icon) > 0 ? icon : null));
            }
            Kit.Column(Kinds, "categories", view, M.S(204), cells, Bag.Tab);
            for (int i = 0; i < Kinds.List.Parts.Count && i < cells.Count; i++)
            {
                Kinds.List.Parts[i].Dot = Bag.IsNew(i);
                if (Bag.IsNew(i) && Kinds.List.Parts[i].Box.Bottom > Kinds.List.View.H && Kinds.Find("categories next") is { } next) next.Dot = true;
            }
            return;
        }
        var lines = Shop.Lines;
        for (int i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            string name = PhoneMarkup.Text(T(l.Name));
            cells.Add(new("category " + i, name, () => PickLine(l.Row)));
        }
        Kit.Column(Kinds, "categories", view, Math.Max(M.S(150), M.Button) + M.RowGap, cells, Shop.SelectedLine);
    }

    void PickBagTab(int i)
    {
        if (Bag == null || i == Bag.Tab) return;
        ChooseItem(0);
        Bag.Pick(i);
    }

    void PickLine(int row)
    {
        if (!Shop.Enabled) { Say(Wait); return; }
        LeaveSearch();
        Shop.PickCategory(row);
    }

    // ---- the tabs over the lists

    /// <summary>Lays the tabs out and gives the room below them.</summary>
    PhoneRect Tabs()
    {
        var c = ContentOf(Goods);
        var cells = new List<PhoneKit.Cell>();
        int active = 0;
        for (int i = 0; i < Shop.Tabs.Count; i++)
        {
            int n = i;
            if (!Selling && i == Shop.SelectedTab) active = cells.Count;
            cells.Add(new("tab " + Shop.Tabs[i].Group, T(Shop.Tabs[i].Label), () => Open(n)));
            if (i != 0 || !Buys) continue;
            if (Selling) active = cells.Count;
            cells.Add(new("tab sell", Common(0x47e), Sell));
        }
        if (cells.Count < 2) return new PhoneRect(c.X, c.Y, c.W, FootTop + M.Foot - c.Y);
        int from = Goods.Parts.Count;
        Kit.TabRow(Goods.Parts, "tabs", new PhoneRect(c.X, c.Y, c.W, M.Button), cells, active, M.Big);
        for (int i = 0, k = from; i < Shop.Tabs.Count && k < Goods.Parts.Count; i++, k++)
        {
            Goods.Parts[k].Dot = Shop.IsNew(i);
            if (i == 0 && Buys) k++;
        }
        int y = c.Y + M.Button + M.Gap;
        return new PhoneRect(c.X, y, c.W, FootTop + M.Foot - y);
    }

    void Barred(PhoneList list) =>
        list.Bar = list.Content > list.View.H ? new PhoneRect(Goods.Box.Right - M.S(11), list.View.Y, M.S(6), list.View.H) : default;

    void Nothing(PhoneRect room, string say)
    {
        Goods.List.View = default;
        Goods.List.Content = 0;
        Goods.List.Sized();
        if (say == null) return;     // the goods are still coming
        Goods.Parts.Add(Kit.Text("empty", say, M.S(44), PhoneKit.Quiet, room.X + room.W / 2, room.Y + room.H / 2, PhoneAlign.Middle, room.W - 4 * M.Gap));
    }

    // ---- the bag's slots

    void BuildBag()
    {
        Goods.List.Clear();
        Goods.List.Bar = default;
        var room = Tabs();
        if (Bag == null) return;
        int g = M.Gap, least = Math.Max(M.S(168), M.Tap), columns = Math.Max(1, (room.W + g) / (least + g)), cell = (room.W + g) / columns - g;
        // what is left over of the width is shared by both sides
        room = room with { X = room.X + (room.W - columns * (cell + g) + g) / 2, W = columns * (cell + g) - g };
        Kit.Slots(Goods.List, room, columns, cell, Bag.Slots, static i => "slot " + i, i =>
        {
            long at = Bag?.Controller.ShownUidAt(i) ?? 0;
            if (at != 0) ChooseItem(at);
        });
        Barred(Goods.List);
        int chosen = ChosenSlot;
        foreach (var p in Goods.List.Parts) p.Chosen = p.Slot == chosen;
    }

    // ---- the goods

    static readonly string[] SaleTags = { null, "new", "hot", "event", "sale" };

    void BuildGoods()
    {
        var list = Goods.List;
        list.Clear();
        list.Bar = default;
        var room = Tabs();
        if (BuildFoot()) room = room with { H = FootTop - M.Gap - room.Y };
        var rows = Shop.Rows;
        if (rows.Count == 0) { Nothing(room, Group == 0 && controller.GoodsOnTheWay ? null : Own(Shop.SearchText.Length > 0 ? "none_found" : "empty")); return; }
        int g = M.Gap, columns = room.W >= 2 * M.S(700) + g ? 2 : 1, width = (room.W + g) / columns - g;
        int least = Math.Max(M.S(176), M.Tap), whole = Math.Max(1, (room.H + g) / (least + g)), pitch = (room.H + g) / whole, high = pitch - g;
        list.View = new PhoneRect(room.X, room.Y, room.W, whole * pitch - g);
        list.Row = pitch;
        list.Rim = M.Rim;
        for (int i = 0; i < rows.Count; i++) AddCard(i, rows[i], new PhoneRect(i % columns * (room.W - width), i / columns * pitch, width, high));
        list.Content = (rows.Count + columns - 1) / columns * pitch - g;
        list.Sized();
        Barred(list);
    }

    void AddCard(int i, ShopRow row, PhoneRect box)
    {
        int g = M.Gap, slot = box.H - 2 * g, x = box.X + g + slot + g, right = box.Right - M.TextMargin, room = right - x;
        void Tap() => Choose(row.Kind, row.Serial);
        var card = Card($"goods {row.Kind} {row.Serial}", box, Tap, row.Kind == kind && row.Serial == serial ? PhoneLook.CardOn : PhoneLook.Card);
        card.Chosen = card.Look == PhoneLook.CardOn;
        var offer = controller.OfferOf(row.Kind, row.Serial, 1);
        bool sold = Shop.IsSoldOut(row);
        // the last line: why it cannot be had, else how many are left and how it is offered
        var (note, noteColor) = sold ? (T("$s_shop_soldout"), PhoneKit.Bad)
            : offer is { Open: false, OnlyMoney: false } ? (Reason(row, offer.Why), PhoneKit.Bad)
            : (Flat(row["remain"] as string), PhoneKit.Quiet);
        string tag = row["bgSaleText"] as string is { Length: > 0 } percent ? "-" + percent
            : row["saleTag"] is { } t && Convert.ToInt32(t) is var n && n > (ShopWindow.ShowsOnly(row) ? 1 : 0) && n < SaleTags.Length ? T("$s_saletag_" + SaleTags[n]) : "";      // the new things say it already
        int lines = note.Length > 0 || tag.Length > 0 ? 3 : 2;
        int Middle(int k) => box.Y + g + (int)Math.Round((k + 0.5) * slot / lines);
        var name = PhoneMarkup.Plain(row["label"] as string ?? "", PhoneKit.White);
        string label = name.Count > 0 ? string.Concat(name[0].Runs.Select(r => r.Text)) : "";
        Put(card, label, M.S(40), sold ? PhoneKit.OffInk : name.Count > 0 && name[0].Runs.Count > 0 ? name[0].Runs[0].Color : PhoneKit.White, x, Middle(0), room);
        if (offer != null)
        {
            var purse = PurseFor(offer);
            int left = PutMoney(card, purse, offer.Price, M.S(42), sold ? PhoneKit.OffInk : offer.Lacks ? PhoneKit.Bad : PhoneKit.White, right, Middle(1), room);
            if (controller.FullPrice(row.Kind, row.Serial) is > 0 and var full && left - 2 * g - x is var free && free > Kit.Width(Shown(full), M.Small))
                PutMoney(card, default, full, M.Small, PhoneKit.Quiet, left - 2 * g, Middle(1), free, struck: true);
        }
        else if (ShopWindow.ShowsOnly(row)) Put(card, T("$s_shop_label_new"), M.Small, PhoneKit.Yellow, right, Middle(1), room, PhoneAlign.Right);
        if (lines == 3)
        {
            double used = Put(card, tag, M.Small, PhoneKit.Yellow, right, Middle(2), room * 0.4, PhoneAlign.Right);
            Put(card, note, M.Small, noteColor, x, Middle(2), room - (used > 0 ? used + g : 0));
        }
        Goods.List.Parts.Add(card);
        var picture = Kit.SlotAt("goods slot " + i, i, new PhoneRect(box.X + g, box.Y + g, slot, slot), null);
        Goods.List.Parts.Add(picture);
    }

    static readonly string[] Conditions = { "requireAchieve", "requireFame", "requireGuildTrophy", "m_requireGuildNpc", "requireChampionShipInfo" };

    /// <summary>Why a product cannot be had, on one line: where the client refuses without a word, the condition that its cell shows.</summary>
    string Reason(ShopRow row, string why)
    {
        if (why == Own("not_now")) foreach (string member in Conditions) if (Flat(row[member] as string) is { Length: > 0 } s) return s;
        return Flat(why);
    }

    /// <summary>A text of the client on one line, without its markup.</summary>
    static string Flat(string html) => string.IsNullOrEmpty(html) ? "" : PhoneMarkup.Text(html).Replace('\n', ' ').Trim();

    ShopPurse PurseFor(ShopOffer o)
    {
        foreach (var p in purses) if (p.Currency == o.Currency && (p.Currency != 2 || p.ItemId == o.CurrencyItem)) return p;
        return controller.PurseOf(o.Currency, o.CurrencyItem);
    }

    // ---- the row below the goods

    /// <summary>What the shop itself offers: only usable things, the restock with its price and time, the guide. False = nothing.</summary>
    bool BuildFoot()
    {
        if (Group != 0) return false;
        var cells = new List<PhoneKit.Cell>
        {
            new("usable", T("$s_shop_check_enable_item"), Shop.ToggleUsable, Shop.Enabled ? null : Wait, Look: Shop.UsableOnly ? PhoneLook.CellOn : PhoneLook.Grey),
        };
        if (Shop.GaugeShown)
        {
            cells.Add(new("time", TimeLeft(), SayTime));
            long price = controller.RestockPrice;
            if (Shop.ResetLine.Button && Shop.Layout.Reset.Width > 0)
                cells.Add(new("restock", price > 0 ? Shown(price) + " \u00b7 " + T("$s_shop_reset") : T("$s_shop_reset"), AskRestock, !Shop.Enabled ? Wait : controller.WhyNotRestock() is { Length: > 0 } why ? Flat(why) : null,
                    Icon: price > 0 && Kit.Font.Shape(controller.RestockPurse.Icon) > 0 ? controller.RestockPurse.Icon : null, Key: "restock " + price));
        }
        else if (Shop.Notice.Length > 0)
        {
            string notice = PhoneMarkup.Lines(T(Shop.Notice));
            cells.Add(new("notice", Flat(T(Shop.Notice)), () => Say(notice)));
        }
        if (Shop.GuideShown) cells.Add(new("guide", Bags("guide"), () => Shop.GuideAsked?.Invoke()));
        Kit.ButtonRow(Goods.Parts, "goods foot", FootOf(Goods), cells, M.S(40), M.S(48));
        if (Goods.Find("restock") is { } again)
            for (int i = 0; i < again.Icons.Count; i++) again.Icons[i] = again.Icons[i] with { Color = PhoneKit.White };   // the coin in its own colours
        return true;
    }

    /// <summary>The time to the next restock, to the minute, so that it is written anew only once in a minute.</summary>
    string TimeLeft()
    {
        if (Shop.TimerOver || Shop.SecondsLeft <= 0) return Own("restocks");
        int all = (int)Math.Ceiling(Shop.SecondsLeft / 60), days = all / 1440, hours = all / 60 % 24, minutes = all % 60;
        return days > 0 ? With("time_days", days, hours) : hours > 0 ? With("time_hours", hours, minutes) : With("time_minutes", minutes);
    }

    void SayTime()
    {
        string s = PhoneMarkup.Lines(controller.RestockTimeText() ?? "");
        Say(s.Length > 0 ? s : PhoneMarkup.Lines(T(Shop.ResetLine?.Notice ?? "")) is { Length: > 0 } note ? note : TimeLeft());
    }

    /// <summary>A restock replaces the goods and can cost something: it is asked for with its price, and the price is looked at again.</summary>
    void AskRestock()
    {
        long price = controller.RestockPrice;
        var purse = controller.RestockPurse;
        string title = T("$s_shop_reset"), text = controller.GetTooltip(new object[] { "m_resetListButton" }) is { } tip && tip.TryGetValue("text", out object said) ? PhoneMarkup.Lines(said as string) : "";
        // the tip has a heading of its own, which is the question's title already
        if (text.StartsWith(title + "\n", StringComparison.Ordinal)) text = text[(title.Length + 1)..];
        if (price > 0) text += (text.Length > 0 ? "\n" : "") + Amount("price", price, purse);
        AskQuestion(new PhoneQuestion(title, text, title, No, () =>
        {
            if (!Shop.Enabled) { Say(Wait); return; }
            var now = controller.RestockPurse;
            if (controller.RestockPrice != price || (now.Currency, now.ItemId) != (purse.Currency, purse.ItemId)) { Mark(Goods); Say(Own("price_changed")); return; }
            if (controller.WhyNotRestock() is { Length: > 0 } why) { Say(Flat(why)); return; }
            Shop.Restock();
        }));
    }

    string No => Word("s_word_cancel", Common(0x476));
    string Common(int id) => controller.Model?.Tables.Common(id) ?? "";
}
