using System.Globalization;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Shop;

// the chosen thing: what it is, what it costs, and the one button that buys, sells or buys back
public sealed partial class PhoneShopWindow
{
    readonly PhoneSheet sheet = new();
    ItemTooltip head;

    void BuildDetails()
    {
        var s = sheet;
        s.Clear();
        whyShown = "";
        if (Selling) SellSheet(); else BuySheet();
        if (!s.Nothing) return;
        // what the shop's npc says stands where nothing is chosen
        string talk = Selling ? "" : PhoneMarkup.Text(Shop.Talk);
        s.Empty = talk.Length > 0 ? talk : Bags("choose");
        BuildSheet(Details, s);
    }

    Item worn;       // what the chosen thing is compared with, while its own tab is shown

    /// <summary>What the slot of the worn thing's picture shows.</summary>
    public bool WornMembers(List<(string, object)> into) => worn != null && controller.Model is { } m && ItemSlot.Build(into, worn, m.HasLocalPlayer, ItemPreviewController.EquipSlotFlags, m);

    void FillSheet(IReadOnlyDictionary<string, object> data, Item item, Func<Item, Item> beside)
    {
        bool compared = false;
        worn = null;
        string how = data != null ? ItemTooltipLayout.Text(data.TryGetValue("tooltip", out object name) ? name : null) : null;
        if (how == "export_common_tooltip_tooltipCompare")
        {
            compared = true;
            data = ItemTooltipLayout.Map(data, sheetTab == 1 ? "lhsTooltip" : "rhsTooltip");
        }
        else if (how == ItemTooltip.CompareSkill) data = ItemTooltipLayout.Map(data, "lhsTooltip");      // a skill book: the sheet is the item's
        head ??= new ItemTooltip(controller.Model, 0x200);
        // of the worn item the head is what its tooltip says
        if (data is { Count: > 0 }) ItemSheet.Fill(sheet, data, compared && sheetTab == 1 ? "" : head.HeadLine(item), Bags("only_equipped"));
        if (sheet.Name.Length == 0) sheet.Name = head.Name(item) ?? "";
        if (!compared) { sheetTab = 0; return; }
        sheet.Tab = sheetTab;
        if (sheetTab == 1 && (worn = beside(item)) != null) sheet.Binding = EquippedKey;
        sheet.Tabs.Add(new("this one", Bags("this_one"), () => ShowTab(0)));
        sheet.Tabs.Add(new("equipped", Word("s_word_equiped", Bags("equipped")), () => ShowTab(1)));
    }

    void ShowTab(int i)
    {
        if (i == sheetTab) return;
        sheetTab = i;
        Details.List.Scroll.Jump(0);
        Mark(Details);
    }

    /// <summary>What is asked for the chosen thing: its amount, the largest one, a reason against it, the money.</summary>
    /// <param name="Allowed">The largest amount that can be asked for.</param>
    /// <param name="Most">The largest amount that goes through.</param>
    readonly record struct Deal(int Allowed, int Most, string Label, string Word, ShopPurse Purse, long Price, bool Lacks, string Why);

    // ---- buying

    /// <summary>What the chosen product was shown with: a button drawn for another price does nothing.</summary>
    string OfferKey(ShopOffer o) => FormattableString.Invariant($"{Group} {kind} {serial} {count} {o.Price} {o.Currency} {o.CurrencyItem} {o.Bundle}");

    void BuySheet()
    {
        int at = ChosenRow;
        if (at < 0 || controller.ListedItem(kind, serial) is not { } item) { sheet.Nothing = true; return; }
        var row = Shop.Rows[at];
        (sheet.Slot, sheet.Binding) = (at, ChosenKey);
        FillSheet(Tip?.Invoke(row), item, controller.WornBeside);
        AddTerms(row);
        AddMore(row, item);
        if (controller.OfferOf(kind, serial, count) is not { } offer) { Lay(null, null); return; }
        if (count > offer.Allowed) { count = offer.Allowed; offer = controller.OfferOf(kind, serial, count); }
        bool back = Group == 1;
        whyShown = offer.Why;
        string why = offer.Open ? null : Reason(row, offer.Why);
        var deal = new Deal(offer.Allowed, offer.Most, back ? T("$s_shop_repurchase") : Common(0x47d), Own(offer.Allowed > 1 ? "total" : "price"), PurseFor(offer), offer.Price * count, offer.Lacks, why);
        string key = OfferKey(offer);
        Lay(deal, () => Pay(key));
    }

    /// <summary>The conditions, and what comes with the product, as the desktop's cell says them.</summary>
    void AddTerms(ShopRow row)
    {
        int at = 0;
        foreach (string member in Conditions)
            if (Flat(row[member] as string) is { Length: > 0 } s) sheet.Lines.Insert(at++, new PhoneLine(PhoneLineKind.Main, s, PhoneKit.Bad));
        foreach (string member in new[] { "remain", "givePointText", "starPoint" })
            foreach (var l in PhoneMarkup.Plain(row[member] as string ?? "", PhoneKit.Yellow, PhoneLineKind.Main)) sheet.Lines.Insert(at++, l);
    }

    void AddMore(ShopRow row, Item item)
    {
        var cells = new List<PhoneKit.Cell>();
        // the list can have changed while the menu was open
        void Add(string name, string label, Action<int> act) => cells.Add(new(name, label, () => { if (ChosenRow is >= 0 and var i && Shop.Rows[i] is var r && (r.Kind, r.Serial) == (row.Kind, row.Serial)) act(i); }));
        bool shown = ShopWindow.ShowsOnly(row);
        if (!shown && controller.CanPreviewItem(item)) Add("try on", Own("try_on"), Shop.Use);
        if (Shop.HasPreview(row)) Add("preview", Bags("preview"), Shop.Preview);
        if (row["showRecipe"] is true) Add("recipe", Own("recipe"), i => Shop.Report?.Invoke("onClickRecipe", new object[] { Shop.Rows[i], (double)Details.Box.X, (double)Details.Box.Y }));
        if (!shown) Add("link", Bags("link"), Shop.Link);
        More(cells);
    }

    void More(List<PhoneKit.Cell> cells)
    {
        if (cells.Count == 1) sheet.Small.Add(cells[0] with { Key = "of " + kind + " " + serial });
        else if (cells.Count > 1) sheet.Small.Add(new("more", Bags("more"), () => ShowMenu("more", Details, cells), Key: "of " + kind + " " + serial));
    }

    /// <summary>The yellow button of a product. Whatever changed since it was drawn, it asks for nothing but what it showed.</summary>
    void Pay(string key)
    {
        if (!Shop.Enabled || ChosenRow is not (>= 0 and var at) || controller.OfferOf(kind, serial, count) is not { } offer) return;
        if (OfferKey(offer) != key || !offer.Open)
        {
            Mark(Details);
            Say(offer.Open ? Own("price_changed") : Flat(offer.Why));
            return;
        }
        if (kind == 1) { controller.BuyMeratItem(serial); return; }      // it has a bill of its own
        if (Group == 1 || !controller.AsksBeforeBuying(serial, count)) { controller.BuyCount(serial, count, at); return; }
        string thing = Named(controller.ListedItem(kind, serial), (long)count * offer.Bundle);
        AskQuestion(new PhoneQuestion(Common(0x45f), Common(0x28d) + "\n" + thing + "\n" + Amount("price", offer.Price * count, PurseFor(offer)), Common(0x47d), No, () =>
        {
            if (!Shop.Enabled) { Say(Wait); return; }
            if (ChosenRow is not (>= 0 and var now) || controller.OfferOf(kind, serial, count) is not { } again) { Say(Own("not_now")); return; }
            if (!again.Open) { Mark(Details); Say(Flat(again.Why)); return; }
            if (OfferKey(again) != key) { Mark(Details); Say(Own("price_changed")); return; }
            controller.BuyCount(serial, count, now);
        }));
    }

    string Named(Item item, long n)
    {
        head ??= new ItemTooltip(controller.Model, 0x200);
        string name = item == null ? "" : PhoneMarkup.Text(head.Name(item) ?? "");
        return n > 1 ? name + " \u00d7 " + Shown(n) : name;
    }

    // ---- selling

    void SellSheet()
    {
        var bag = Bag?.Controller;
        int at = ChosenSlot;
        if (at < 0 || bag.FindItem(uid) is not { } item) { sheet.Nothing = true; return; }
        (sheet.Slot, sheet.Binding) = (at, ChosenKey);
        FillSheet(bag.GetSlotTooltip(InventoryController.SlotName(at)) as IReadOnlyDictionary<string, object>, item, bag.WornCompare);
        bag.SetCursor?.Invoke(InventoryController.HandCursor);       // the bag's tooltip gives the mouse the shop's hand
        int have = (int)Math.Max(1, item.Count);
        count = Math.Clamp(count, 1, have);
        whyShown = controller.WhyNotSell(item);
        waits = Sold(item);
        string why = whyShown.Length > 0 ? Flat(whyShown) : waits ? Wait : null;
        long id = uid, one = bag.SellPrice(item);
        var deal = new Deal(have, have, Common(0x47e), Own("you_get"), controller.PurseOf(1, 0), one * count, false, why);
        int n = count;
        Lay(deal, () => SellChosen(id, n));
    }

    /// <summary>A sale of this item is on its way: the bag has not counted it yet. Without an answer it is over after a while.</summary>
    bool Sold(Item item) => item != null && sales.TryGetValue(item.Uid, out var s) && s.Count == item.Count && Clock() <= s.Until;

    /// <summary>The shop refused something: whatever was sent can be tried again.</summary>
    void Refused()
    {
        sales.Clear();
        Mark(Details);
    }

    void SellChosen(long id, int n)
    {
        if (!Shop.Enabled || uid != id || count != n || Bag?.Controller is not { } bag || bag.FindItem(id) is not { } item || Sold(item)) return;
        long one = bag.SellPrice(item);
        if (controller.WhyNotSell(item) is { Length: > 0 } why) { Mark(Details); Say(Flat(why)); return; }
        void Send()
        {
            Mark(Details);
            if (!Shop.Enabled) { Say(Wait); return; }
            if (Bag?.Controller is not { } now || now.FindItem(id) is not { } still || Sold(still)) { Say(Own("not_now")); return; }
            if (controller.WhyNotSell(still) is { Length: > 0 } no) { Say(Flat(no)); return; }
            if (now.SellPrice(still) != one) { Say(Own("price_changed")); return; }
            // the bag answers with another count or without the item; until then the button waits
            long have = still.Count;
            if (now.SellNow(id, n)) sales[id] = (have, Clock() + SaleSeconds);
        }
        if (bag.SellQuestion(item, n) is not { } ask) { Send(); return; }
        string text = PhoneMarkup.Text(ask) + "\n" + Named(item, n) + "\n" + Amount("you_get", one * n, controller.PurseOf(1, 0));
        AskQuestion(new PhoneQuestion(Common(0x460), text, Common(0x47e), No, Send, Danger: true));
    }

    // ---- the sheet with its price

    void SetCount(int n, int allowed)
    {
        n = Math.Clamp(n, 1, allowed);
        if (n == count) return;
        count = n;
        Mark(Details);
    }

    /// <summary>The head, the lines, then from below: the buttons, the money, the reason against it, the amount. The money never leaves
    /// the place over the button.</summary>
    void Lay(Deal? given, Action act)
    {
        var a = Details;
        int g = M.Gap;
        var c = ContentOf(a);
        a.List.Clear();
        a.List.Bar = default;
        SheetHead(a, sheet, new PhoneRect(c.X, c.Y, c.W, M.Foot));
        int y = c.Y + M.Foot + g, bottom = FootTop - g;
        if (sheet.Tabs.Count > 0)
        {
            Kit.TabRow(a.Parts, "sheet tabs", new PhoneRect(c.X, y, c.W, M.Button), sheet.Tabs, sheet.Tab, M.Big);
            y += M.Button + g;
        }
        string wait = Shop.Enabled ? null : Wait;
        int small = sheet.Small.Count > 0 ? (c.W - g) * 3 / 10 : 0;
        if (given is { } d)
        {
            string why = wait ?? d.Why;
            var main = Kit.Button("main", new PhoneRect(c.X, FootTop, c.W - (small > 0 ? small + g : 0), M.Foot), d.Label, act, PhoneLook.Yellow, why, M.Big, row: "sheet foot");
            main.Key = FormattableString.Invariant($"{Selling} {Group} {kind} {serial} {uid} {count} {d.Price}");
            a.Parts.Add(main);
            // the money, on a ground of its own
            int high = M.S(84);
            bottom -= high;
            var ground = new PhonePart { Name = "price", Kind = PhoneKind.Field, Look = PhoneLook.Field, Box = new PhoneRect(c.X, bottom, c.W, high) };
            int middle = bottom + high / 2, from = PutMoney(ground, d.Purse, d.Price, M.S(50), d.Lacks ? PhoneKit.Bad : PhoneKit.White, c.Right - M.TextMargin, middle, c.W * 0.68);
            Put(ground, d.Word, M.S(40), PhoneKit.InField, c.X + M.TextMargin, middle, from - g - c.X - M.TextMargin);
            a.Parts.Add(ground);
            bottom -= g;
            if (d.Why is { } reason && wait == null)
            {
                // the whole reason: this is the place where it is read, a card can cut it
                int fitted = M.S(38);
                List<string> Lines() => Kit.Wrap(new[] { new PhoneRun(reason, PhoneKit.Bad) }, fitted, c.W - 2 * M.TextMargin).ConvertAll(l => string.Concat(l.Select(r => r.Text)));
                var lines = Lines();
                if (lines.Count > 2 && M.Least < fitted) { fitted = M.Least; lines = Lines(); }
                int pitch = PhoneKit.LinePitch(fitted);
                bottom -= lines.Count * pitch;
                for (int i = 0; i < lines.Count; i++) a.Parts.Add(Kit.Text("reason " + i, lines[i], fitted, PhoneKit.Bad, c.X + M.TextMargin, bottom + i * pitch + pitch / 2));
                bottom -= g;
            }
            if (d.Allowed > 1) { bottom -= M.Button; LayCount(new PhoneRect(c.X, bottom, c.W, M.Button), d); bottom -= g; }
        }
        if (small > 0)
        {
            var cell = sheet.Small[0];
            var p = Kit.Button(cell.Name, new PhoneRect(given != null ? c.Right - small : c.X, FootTop, given != null ? small : c.W, M.Foot), cell.Label, cell.Tap, PhoneLook.Grey, null, M.S(40), row: "sheet foot");
            p.Key = cell.Key;
            a.Parts.Add(p);
        }
        SheetLines(a, sheet, new PhoneRect(c.X, y, c.W, bottom - y));
    }

    /// <summary>Fewer, the amount (a tap asks for the number), more, and the most that goes through.</summary>
    void LayCount(PhoneRect box, Deal d)
    {
        int g = M.Gap, step = M.Button, most = Math.Max(M.S(190), M.Button), allowed = d.Allowed, all = d.Most;
        string row = "amount";
        PhonePart Step(string name, string label, int x, int to)
        {
            var p = Kit.Button(name, new PhoneRect(x, box.Y, step, box.H), label, () => SetCount(to, allowed), size: M.Big, row: row);
            p.Again = true;
            return p;
        }
        Details.Parts.Add(Step("fewer", "\u2212", box.X, count - 1));
        var value = new PhonePart
        {
            Name = "amount", Kind = PhoneKind.Field, Look = PhoneLook.Field, Box = new PhoneRect(box.X + step + g, box.Y, box.W - 2 * step - most - 3 * g, box.H), Row = row,
            Tap = () => AskNumber(new PhoneNumberAsk(PhoneMarkup.Text(sheet.Name), 1, allowed, count, Word("s_word_ok", Own("take")), No, n => SetCount((int)n, allowed))),
        };
        Details.Parts.Add(Kit.Face(value, Shown(count), M.Big, PhoneKit.White));
        Details.Parts.Add(Step("one more", "+", value.Box.Right + g, count + 1));
        Details.Parts.Add(Kit.Button("most", new PhoneRect(box.Right - most, box.Y, most, box.H), MostLabel, () => SetCount(all, allowed), size: M.Big, row: row));
    }
}
