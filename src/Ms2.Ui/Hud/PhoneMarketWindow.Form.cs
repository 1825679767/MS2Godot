using System.Globalization;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

// what is searched for, and the mesos to be sold: rows of a name and one or two values that are tapped to change them
public sealed partial class PhoneMarketWindow
{
    /// <summary>A value of a row: one to pick from a list has an arrow, a number is asked for.</summary>
    readonly record struct Value(string Name, string Text, Action Tap, bool Picks = false, string Why = null, double Share = 1, bool Hint = false);

    /// <summary>Rows laid out one under the other, in the area itself or in its list.</summary>
    sealed class Rows
    {
        public List<PhonePart> Into;
        public int X, Y, W;
    }

    /// <summary>One row: what it is at the left, its values over the rest. Two numbers are the ends of a range.</summary>
    void Row(Rows rows, string name, string label, params Value[] values)
    {
        int g = M.Gap, high = M.Button, wide = label == null ? 0 : (int)Math.Round(rows.W * 0.32), size = M.S(42);
        if (label != null)
        {
            var (lines, s) = Kit.Fit(label, M.S(40), wide - 2 * g, high, 2);
            int pitch = PhoneKit.LinePitch(s), middle = rows.Y + high / 2 - (lines.Length - 1) * pitch / 2;
            for (int i = 0; i < lines.Length; i++)
                rows.Into.Add(Kit.Text(name + " label" + (i > 0 ? " " + i : ""), lines[i], s, PhoneKit.OnCell, rows.X + g, middle + i * pitch, width: wide - 2 * g));
        }
        bool range = values.Length == 2 && !values[0].Picks;
        int between = range ? M.S(52) : g, room = rows.W - wide - (values.Length - 1) * between, x = rows.X + wide;
        double all = values.Sum(v => v.Share);
        for (int i = 0; i < values.Length; i++)
        {
            var v = values[i];
            int w = i == values.Length - 1 ? rows.X + rows.W - x : (int)Math.Round(room * v.Share / all);
            var p = new PhonePart
            {
                Name = v.Name, Kind = PhoneKind.Field, Look = v.Why != null ? PhoneLook.Off : v.Picks ? PhoneLook.Cell : PhoneLook.Field, Box = new PhoneRect(x, rows.Y, w, high),
                Tap = v.Tap, Why = v.Why, Row = name, Clicks = true,
            };
            int arrow = v.Picks && v.Why == null ? M.S(36) : 0;
            uint ink = v.Why != null ? PhoneKit.OffInk : v.Hint ? PhoneKit.InField : PhoneKit.White;
            Kit.Face(p, v.Text, size, ink, within: arrow > 0 ? p.Box with { W = w - arrow - g } : null);
            if (arrow > 0)
            {
                int wideArrow = (int)Math.Round(arrow * (Kit.Font.Shape(PhoneKit.Next) is > 0 and var shape ? shape : 1));
                p.Icons.Add(new PhoneIcon(PhoneKit.Next, new PhoneRect(p.Box.Right - g - wideArrow, rows.Y + (high - arrow) / 2, wideArrow, arrow), PhoneKit.InField));
            }
            rows.Into.Add(p);
            x += w;
            if (i == values.Length - 1) break;
            if (range) rows.Into.Add(Kit.Text(name + " to", "~", M.S(44), PhoneKit.InField, x + between / 2, rows.Y + high / 2, PhoneAlign.Middle));
            x += between;
        }
        rows.Y += high + g;
    }

    /// <summary>The value of a list of choices; a tap shows the choices.</summary>
    Value Pick(MarketList list, double share = 1)
    {
        string caption = T(State.Caption(list));      // "<All>" is a word here, no markup
        return new("pick " + list, caption, () => ShowChoices(list), true, State.ListEnabled(list) ? null : caption, share);
    }

    void ShowChoices(MarketList list)
    {
        LeaveSearch();
        if (!State.ListEnabled(list)) return;
        int now = State.PickedIn(list);
        var cells = new List<PhoneKit.Cell>();
        for (int i = 0; i < State.RowsOf(list); i++)
        {
            int row = i;
            string label = T(State.LabelOf(list, i));
            cells.Add(new("choice " + i, label, () => PickChoice(list, row, label), State.RowTakes(list, i) ? null : label, Look: i == now ? PhoneLook.Yellow : PhoneLook.Grey));
        }
        ShowMenu("choices", Details, cells, Details.Box.W - 2 * M.Gap);
        if (now < 0) return;
        Settle();
        if (Popup.Find("choice " + now) is { } picked && Popup.List.Parts.Contains(picked)) Popup.List.Show(picked);
    }

    void PickChoice(MarketList list, int row, string label)
    {
        // the lists can be other ones by now
        if (row >= State.RowsOf(list) || T(State.LabelOf(list, row)) != label) return;
        State.PickList(list);
        State.PickRow(row);
    }

    /// <summary>A number of the search. <paramref name="any"/>: its highest value stands for "any" and is shown as the original does.</summary>
    Value Number(MarketField f, string title, long least, long most, bool any = false)
    {
        string text = State.Text(f);
        bool on = State.Editable(f), none = text.Length == 0;
        long start = none ? any ? most : least : long.Parse(text, NumberStyles.AllowThousands, CultureInfo.InvariantCulture);
        return new("number " + f, none ? T(State.HintOf(f)) : text, () =>
        {
            LeaveSearch();
            AskNumber(new PhoneNumberAsk(title, least, most, start, Ok, No, n => State.Enter(f, any && n == most ? "" : n.ToString(CultureInfo.InvariantCulture))));
        }, Why: on ? null : T("$s_blackmarket_search_default_disable_select"), Hint: none);
    }

    /// <summary>The least value of a picked stat; a percentage goes by tenths.</summary>
    Value Least(int i)
    {
        var f = MarketField.Least0 + i;
        var stat = State.StatOf(i);
        string text = State.Text(f);
        if (stat == null) return new("number " + f, "-", null, Why: T("$s_blackmarket_search_default_do_select"), Share: 0.6);
        int scale = stat.Percent ? 10 : 1;
        double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double now);
        return new("number " + f, text, () =>
        {
            LeaveSearch();
            AskNumber(new PhoneNumberAsk(PhoneMarkup.Text(T(stat.Label)), 0, 9_999_999, (long)Math.Round(now * scale), Ok, No,
                n => State.Enter(f, (n / (double)scale).ToString("0.##", CultureInfo.InvariantCulture))) { Tenths = stat.Percent });
        }, Share: 0.6);
    }

    void BuildDetails()
    {
        sheet.Clear();
        Details.List.Clear();
        Details.List.View = Details.List.Bar = default;
        Details.List.Content = 0;
        if (ChosenRow is >= 0 and var row) { if (State.Mesos) MesoSheet(row); else GoodsSheet(row); }
        else if (Page == 0) SearchForm();
        else if (Page == 1) SaleSheet();
        else if (Page == 3) MesoSaleForm();
        else MesoSearchForm();
        Details.List.Sized();
    }

    void SearchForm()
    {
        var c = ContentOf(Details);
        var list = Details.List;
        var rows = new Rows { Into = list.Parts, W = c.W };
        string level = T("$s_blackmarket_search_level"), enchant = T("$s_blackmarket_search_enchant"), sockets = T("$s_blackmarket_search_open_socket");
        Row(rows, "kind", T("$s_blackmarket_search_category"), Pick(MarketList.Kind));
        if (State.RowsOf(MarketList.LowKind) > 0) Row(rows, "low kind", "", Pick(MarketList.LowKind));
        Row(rows, "job", T("$s_blackmarket_search_job"), Pick(MarketList.Job));
        Row(rows, "quality", T("$s_blackmarket_search_grade"), Pick(MarketList.Rank));
        Row(rows, "level", level, Number(MarketField.MinLevel, level, 1, State.Setup.LevelCap), Number(MarketField.MaxLevel, level, 1, State.Setup.LevelCap, true));
        var more = Kit.Button("further", new PhoneRect(0, rows.Y, c.W, M.Button), T("$s_blackmarket_search_option"), () => { LeaveSearch(); State.PickDetails(); }, State.Details ? PhoneLook.CellOn : PhoneLook.Cell, size: M.S(42), icon: State.Details ? null : PhoneKit.Next, iconHeight: M.S(36));
        rows.Into.Add(more);
        rows.Y += M.Button + M.Gap;
        if (State.Details)
        {
            for (int i = 0; i < BlackMarketWindowState.OptionLists; i++) Row(rows, "stat " + i, null, Pick(MarketList.Option0 + i), Least(i));
            Row(rows, "enchant", enchant, Number(MarketField.EnchantMin, enchant, 0, BlackMarketWindowState.EnchantCap), Number(MarketField.EnchantMax, enchant, 0, BlackMarketWindowState.EnchantCap, true));
            if (State.Setup.Sockets)
                Row(rows, "sockets", sockets, Number(MarketField.SocketMin, sockets, 0, BlackMarketWindowState.SocketCap), Number(MarketField.SocketMax, sockets, 0, BlackMarketWindowState.SocketCap, true));
        }
        list.Row = M.Button + M.Gap;
        list.Content = rows.Y - M.Gap;
        int room = FootTop - M.Gap - c.Y;
        list.View = new PhoneRect(c.X, c.Y, c.W, Math.Max(list.Row - M.Gap, Math.Min(room, (room + M.Gap) / list.Row * list.Row - M.Gap)));
        Barred(Details);
        var foot = new List<PhoneKit.Cell>();
        if (State.Details) foot.Add(new("reset", T("$s_talkpanelsetting_initialize"), State.PickReset));
        foot.Add(new("search", T("$s_blackmarket_btn_search"), Search, State.SearchEnabled ? null : Wait, Look: PhoneLook.Yellow));
        Kit.ButtonRow(Details.Parts, "form foot", FootOf(Details), foot, M.Big);
    }

    // ---- the mesos

    /// <summary>A line of a name and what the client says about it; nothing when it says nothing.</summary>
    void Fact(string label, string html, uint color = PhoneKit.White)
    {
        string text = Flat(html);
        if (text.Length > 0) sheet.Lines.Add(new PhoneLine(PhoneLineKind.Main, label, PhoneKit.OnCell, text, color));
    }

    void Told(MarketText which)
    {
        foreach (var l in PhoneMarkup.Plain(State.Told(which), PhoneKit.OnCell, PhoneLineKind.Main)) sheet.Lines.Add(l);
    }

    void Lines(int from, int to) { if (to > from) SheetLines(Details, sheet, new PhoneRect(ContentOf(Details).X, from, ContentOf(Details).W, to - from)); }

    void MesoSearchForm()
    {
        var c = ContentOf(Details);
        var rows = new Rows { Into = Details.Parts, X = c.X, Y = c.Y, W = c.W };
        string title = T("$s_mesoMarket_search_sale_meso");
        if (!Single)
        {
            Row(rows, "from", title, Pick(MarketList.MesoFrom));
            Row(rows, "to", "~", Pick(MarketList.MesoTo));
        }
        Told(MarketText.MesoExplain);
        Told(MarketText.MesoAverage);
        Lines(rows.Y, FootTop - M.Gap);
        var foot = new List<PhoneKit.Cell>();
        if (State.HelpShown) foot.Add(new("help", T("$s_mesoMarket_btn_detail"), State.PickHelp));
        foot.Add(new("search", T(Single ? "$s_blackmarket_btn_refresh" : "$s_blackmarket_btn_search"), () => { chosen = 0; State.PickMesoSearch(); }, State.Waiting ? Wait : null, Look: PhoneLook.Yellow));
        Kit.ButtonRow(Details.Parts, "form foot", FootOf(Details), foot, M.Big);
    }

    void MesoSaleForm()
    {
        var c = ContentOf(Details);
        var rows = new Rows { Into = Details.Parts, X = c.X, Y = c.Y, W = c.W };
        string amount = T("$s_mesoMarket_list_for_sale_meso"), price = Flat(State.Told(MarketText.MesoPriceTitle));
        if (State.Setup.SaleUnits.Count > 1) Row(rows, "unit", amount, Pick(MarketList.MesoSale));
        long most = Math.Max(1, controller.MesoBook?.Limits.MaxPrice ?? 0), now = State.MesoPrice;
        Row(rows, "meso price", price, new Value("number MesoPrice", Shown(now),
            () => AskNumber(new PhoneNumberAsk(price, 0, most, now, Ok, No, n => State.Enter(MarketField.MesoPrice, n.ToString(CultureInfo.InvariantCulture)))), Hint: now == 0));
        if (State.Setup.SaleUnits.Count == 1) Fact(amount, State.Setup.SaleUnits[0]);
        Fact(T("$s_mesoMarket_current_meso"), State.Told(MarketText.HeldMesos));
        Told(MarketText.MesoRange);
        Told(MarketText.MesoAverage);
        Told(MarketText.MesoFee);
        int bottom = FootTop - M.Gap;
        string icon = IconOf(State.Setup.ProfitIcon), paid = IconOf(State.Setup.PriceIcon);
        bottom = LayPrice(bottom, "profit", T("$s_mesoMarket_after_tax_price"), icon, null, NumberIn(State.Told(MarketText.MesoProfit)), false, PhoneKit.Yellow);
        if (!Single) bottom = LayPrice(bottom, "total", T("$s_mesoMarket_sale_total_price"), paid, null, NumberIn(State.Told(MarketText.MesoTotal)), false);
        Lines(rows.Y, bottom);
        var foot = new List<PhoneKit.Cell>();
        if (State.HelpShown) foot.Add(new("help", T("$s_mesoMarket_btn_detail"), State.PickHelp));
        foot.Add(new("main", T("$s_blackmarket_btn_register"), State.PickRegister, State.Waiting ? Wait : null, Look: PhoneLook.Yellow, Key: FormattableString.Invariant($"mesos {State.MesoUnit} {now}")));
        Kit.ButtonRow(Details.Parts, "form foot", FootOf(Details), foot, M.Big);
    }

    static long NumberIn(string text) => long.TryParse(Flat(text), NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out long n) ? n : 0;
}
