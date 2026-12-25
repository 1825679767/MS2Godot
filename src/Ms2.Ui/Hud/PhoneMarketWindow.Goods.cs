using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

// the lists: what was found, the bag, the own listings, the mesos
public sealed partial class PhoneMarketWindow
{
    void BuildKinds()
    {
        if (Bag == null || !Selling) { Kinds.List.Clear(); Kinds.List.View = Kinds.List.Bar = default; Kinds.List.Content = 0; Kinds.List.Sized(); return; }
        BagKinds(Kinds, i => { if (Bag != null && i != Bag.Tab) Bag.Pick(i); });
    }

    void BuildGoods()
    {
        var list = Goods.List;
        list.Clear();
        list.Bar = default;
        var room = ContentOf(Goods);
        room = room with { H = FootTop + M.Foot - room.Y };
        if (Page == 1)
        {
            string count = Flat(State.Told(MarketText.OwnCount));
            Kit.TabRow(Goods.Parts, "tabs", new PhoneRect(room.X, room.Y, room.W, M.Button), new PhoneKit.Cell[]
            {
                new("tab bag", T("$s_inventory_title"), () => ShowOwn(false)), new("tab own", count.Length > 0 ? Own("own") + "  " + count : Own("own"), () => ShowOwn(true)),
            }, fromBag ? 0 : 1, M.Big);
            room = new PhoneRect(room.X, room.Y + M.Button + M.Gap, room.W, room.H - M.Button - M.Gap);
        }
        if (Selling)
        {
            if (Bag == null) { Nothing(Goods, room, null); return; }
            SlotsIn(Goods, room, Bag.Slots, ChosenSlot, i => { if (Bag?.Controller.ShownUidAt(i) is > 0 and var uid) LayOut(uid); });
            return;
        }
        BuildFoot();
        room = room with { H = FootTop - M.Gap - room.Y };
        int count2 = State.RowCount;
        if (count2 == 0 || State.Loading && Page == 0) { Nothing(Goods, room, NoticeText()); return; }
        var (columns, width, high, pitch) = CardsIn(Goods, room, count2);
        for (int i = 0; i < count2; i++)
        {
            var box = new PhoneRect(i % columns * (room.W - width), i / columns * pitch, width, high);
            if (State.MesosAt(i) is { } m) MesoCard(i, m, box); else if (State.GoodsAt(i) is { } goods) GoodsCard(i, goods, box);
        }
    }

    string NoticeText() => PhoneMarkup.Lines(T(State.Notice switch
    {
        MarketNotice.Loading => "$s_blackmarket_notice_search_loading",
        MarketNotice.Empty => "$s_blackmarket_notice_empty",
        MarketNotice.Own => Page == 1 ? "$s_blackmarket_notice_regist" : "",
        MarketNotice.Start => Page == 0 ? "$s_blackmarket_notice_search" : "$s_blackmarket_notice_empty",
        _ => "",
    }));

    /// <summary>The first run of a text: its words and their colour.</summary>
    static (string Text, uint Color) Coloured(string html, uint color)
    {
        string text = Flat(html);
        foreach (var l in PhoneMarkup.Plain(html ?? "", color)) foreach (var r in l.Runs) if (r.Text.Trim().Length > 0) return (text, r.Color);
        return (text, color);
    }

    PhonePart CardOf(int i, PhoneRect box)
    {
        long id = State.IdAt(i);
        var card = Card("listing " + id.ToString(System.Globalization.CultureInfo.InvariantCulture), box, () => Choose(id), id == chosen ? PhoneLook.CardOn : PhoneLook.Card);
        card.Chosen = id == chosen;
        Goods.List.Parts.Add(card);
        return card;
    }

    void GoodsCard(int i, MarketGoods goods, PhoneRect box)
    {
        int g = M.Gap, slot = box.H - 2 * g, x = box.X + g + slot + g, right = box.Right - M.TextMargin, room = right - x;
        var card = CardOf(i, box);
        int Middle(int k) => box.Y + g + (int)Math.Round((k + 0.5) * slot / 3);
        bool gone = goods.State == 4 || !goods.Own && goods.State != 2;
        var (name, color) = Coloured(goods.Name, PhoneKit.White);
        Put(card, name, M.S(40), gone ? PhoneKit.OffInk : color, x, Middle(0), room);
        int left = PutMoney(card, PhoneBagWindow.MesoPicture, null, goods.Each * Math.Max(1, goods.Count), M.S(42), gone ? PhoneKit.OffInk : PhoneKit.White, right, Middle(1), room);
        Put(card, T("$s_blackmarket_search_level") + " " + Shown(goods.Level), M.Small, PhoneKit.Quiet, x, Middle(1), left - g - x);
        var (note, noteColor) = goods.State == 4 ? (T("$s_shop_soldout"), PhoneKit.Bad) : Coloured(T(State.NoteOf(i)), PhoneKit.Quiet);
        if (note.Length == 0 && goods.State == 3) (note, noteColor) = (T(State.ButtonOf(i)), PhoneKit.Bad);
        // where both do not fit, the end of an own sale stays whole: the picture has the count, the details the price of a piece
        string each = Flat(goods.UnitPrice), pieces = "\u00d7 " + Shown(goods.Count) + "  " + each;
        bool Cuts(string beside) => note.Length > 0 && Kit.Width(beside, M.Small) + g + Kit.Width(note, M.Small) > room;
        if (Cuts(pieces)) pieces = goods.Own && Cuts(each) ? "" : each;
        double used = goods.Count > 1 ? Put(card, pieces, M.Small, PhoneKit.Quiet, right, Middle(2), room * 0.6, PhoneAlign.Right) : 0;
        Put(card, note, M.Small, noteColor, x, Middle(2), room - (used > 0 ? used + g : 0));
        Goods.List.Parts.Add(Kit.SlotAt("goods slot " + i, i, new PhoneRect(box.X + g, box.Y + g, slot, slot), null));
    }

    void MesoCard(int i, MarketMesos m, PhoneRect box)
    {
        int g = M.Gap, slot = box.H - 2 * g, x = box.X + g + slot + g, right = box.Right - M.TextMargin, room = right - x;
        var card = CardOf(i, box);
        int Middle(int k) => box.Y + g + (int)Math.Round((k + 0.5) * slot / 3);
        double shape = Pictured(PhoneBagWindow.MesoPicture);
        int coin = slot * 3 / 4, wide = (int)Math.Round(coin * (shape > 0 ? shape : 1));
        if (shape > 0) card.Icons.Add(new PhoneIcon(PhoneBagWindow.MesoPicture, new PhoneRect(box.X + g + (slot - wide) / 2, box.Y + g + (slot - coin) / 2, wide, coin)));
        Put(card, m.Mesos, M.S(42), PhoneKit.White, x, Middle(0), room);
        int left = PutAmount(card, IconOf(m.Price), null, Flat(m.Price), M.S(42), PhoneKit.White, right, Middle(1), room);
        Put(card, Flat(m.Words), M.Small, PhoneKit.Quiet, x, Middle(1), left - g - x);
        double used = Put(card, Flat(m.PerUnit), M.Small, PhoneKit.Quiet, right, Middle(2), room * 0.6, PhoneAlign.Right);
        var (note, color) = Coloured(T(m.Note), PhoneKit.Quiet);
        Put(card, note, M.Small, color, x, Middle(2), room - (used > 0 ? used + g : 0));
    }

    /// <summary>Below the list: how it is sorted, and its pages.</summary>
    void BuildFoot()
    {
        var box = FootOf(Goods);
        var pages = new PhoneKit.Cell[]
        {
            new("page back", "<", () => State.PickPage(false), State.CanGoBack ? null : ""), new("page", Shown(State.PageNumber), null, Look: PhoneLook.Cell), new("page on", ">", () => State.PickPage(true), State.CanGoOn ? null : ""),
        };
        int half = (box.W - M.Gap) / 2;
        Kit.ButtonRow(Goods.Parts, "pages foot", new PhoneRect(box.X + half + M.Gap, box.Y, box.W - half - M.Gap, box.H), pages, M.Big);
        var left = box with { W = half };
        if (Page == 0)
        {
            PhoneKit.Cell Sort(string column) => new("sort " + column, T("$s_blackmarket_list_column_" + column) + (State.SortColumn != column ? "" : State.SortUp ? " \u25b2" : " \u25bc"), () => State.PickSort(column),
                State.SearchEnabled ? null : Wait, Look: State.SortColumn == column ? PhoneLook.CellOn : PhoneLook.Cell);
            Kit.ButtonRow(Goods.Parts, "sort foot", left, new[] { Sort("level"), Sort("price") }, M.S(42));
            return;
        }
        var said = new List<string>();
        void Say(MarketText which) { if (Flat(State.Told(which)) is { Length: > 0 } s) said.Add(s); }
        if (Page == 3) { Say(MarketText.MesoListCount); Say(MarketText.MesoListedToday); }
        else if (Page is 2 or 4) Say(MarketText.MesoBought);
        int size = M.S(36), pitch = PhoneKit.LinePitch(size), middle = left.Y + left.H / 2 - (said.Count - 1) * pitch / 2;
        for (int i = 0; i < said.Count; i++) Goods.Parts.Add(Kit.Text("count " + i, said[i], size, PhoneKit.OnCell, left.X + M.TextMargin, middle + i * pitch, width: left.W - M.TextMargin));
    }
}
