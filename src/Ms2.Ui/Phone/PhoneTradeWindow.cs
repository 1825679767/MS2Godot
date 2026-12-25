using System.Globalization;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;

namespace Ms2.Ui.Phone;

/// <summary>
/// What the phone windows that buy and sell share: the cards of their goods, amounts of money with their coin, the sheet of the chosen
/// thing with what it is compared with, and over the button that costs something the amount, the reason against it and the price.
/// </summary>
public abstract class PhoneTradeWindow : PhoneWindow, IPhoneBagPage
{
    /// <summary>The slot name of the chosen thing's picture, and that of the worn one it is compared with.</summary>
    public const string ChosenKey = "chosen", EquippedKey = "equipped";

    protected PhoneTradeWindow(PhoneKit kit) : base(kit) { }

    public Func<string, string> Translate;

    /// <summary>The area of the chosen thing.</summary>
    protected abstract PhoneArea SheetArea { get; }
    protected abstract UiModel Data { get; }

    protected string T(string key) => string.IsNullOrEmpty(key) ? "" : Translate?.Invoke(key) ?? key;
    /// <summary>One of our own words that the phone bag has too.</summary>
    protected string Bags(string name) => T(InventoryController.OfferKey + name);
    protected string Common(int id) => Data?.Tables.Common(id) ?? "";
    protected string Word(string key, string own) => Data?.Tables.Common(key) is { Length: > 0 } s ? s : own;
    protected string No => Word("s_word_cancel", Common(0x476));
    protected static string Shown(long n) => n.ToString("N0", CultureInfo.InvariantCulture);
    /// <summary>A text of the client on one line, without its markup.</summary>
    protected static string Flat(string html) => string.IsNullOrEmpty(html) ? "" : PhoneMarkup.Text(html).Replace('\n', ' ').Trim();

    // ---- the bag inside the window

    /// <summary>Opens the bag inside the window (<see cref="ShowBag"/>), and closes it. Set by the hud.</summary>
    public Action OpenBag, ShutBag;
    public PhoneShopBag Bag { get; private set; }

    /// <summary>The bag's controller runs: its slots are what is shown while something is to be sold.</summary>
    public void ShowBag(PhoneShopBag bag)
    {
        Bag = bag;
        bag.Changed = () => { if (Bag == bag) BagChanged(); };
        bag.Turned = () => { if (Bag == bag) BagTurned(); };
        bag.SlotChanged = i => { if (Bag == bag) BagSlotChanged(i); };
    }

    /// <summary>The bag was closed by something else.</summary>
    public void BagGone(PhoneShopBag bag)
    {
        if (Bag != bag) return;
        Bag = null;
        BagLost();
    }

    protected void CloseBag()
    {
        ShutBag?.Invoke();
        Bag = null;
    }

    /// <summary>The bag's tabs, the tab or the number of slots changed.</summary>
    protected abstract void BagChanged();
    /// <summary>Other slots than before: their list starts at its top.</summary>
    protected abstract void BagTurned();
    protected abstract void BagSlotChanged(int slot);
    protected abstract void BagLost();

    /// <summary>The bag's categories in a column of their own, with a dot at those that have new things.</summary>
    protected void BagKinds(PhoneArea area, Action<int> pick)
    {
        var cells = new List<PhoneKit.Cell>();
        for (int i = 0; i < Bag.Tabs.Count; i++)
        {
            int n = i;
            string icon = PhoneBagWindow.CategoryPicture(Bag.Tabs[i].Tab);
            cells.Add(new("category " + i, T(Bag.Tabs[i].Label), () => pick(n), Icon: icon != null && Kit.Font.Shape(icon) > 0 ? icon : null));
        }
        Kit.Column(area, "categories", area.Box.Less(M.CellGap), M.S(204), cells, Bag.Tab);
        for (int i = 0; i < area.List.Parts.Count && i < cells.Count; i++)
        {
            area.List.Parts[i].Dot = Bag.IsNew(i);
            if (Bag.IsNew(i) && area.List.Parts[i].Box.Bottom > area.List.View.H && area.Find("categories next") is { } next) next.Dot = true;
        }
    }

    // ---- cards

    protected static PhonePart Card(string name, PhoneRect box, Action tap, PhoneLook look) => new() { Name = name, Kind = PhoneKind.Field, Look = look, Box = box, Tap = tap, Clicks = true };

    /// <summary>Writes a text into a part: smaller when it is too long, and cut when that is not enough. Returns its width.</summary>
    protected double Put(PhonePart p, string s, int size, uint color, int x, int middle, double room, PhoneAlign align = PhoneAlign.Left)
    {
        if (string.IsNullOrEmpty(s) || room <= 0) return 0;
        int least = Math.Min(size, M.Least);
        while (size > least && Kit.Width(s, size) > room) size = Math.Max(least, size - Math.Max(1, size / 16));
        if (Kit.Width(s, size) > room) s = Kit.Cut(s, size, room);
        p.Texts.Add(new PhoneText(s, size, color, x, middle, align));
        return Kit.Width(s, size);
    }

    /// <summary>A picture's width as a part of its height; an item's picture file is square.</summary>
    protected double Pictured(string icon) => string.IsNullOrEmpty(icon) ? 0 : icon.IndexOf('#') < 0 && icon.AsSpan().IndexOfAny('/', '\\') >= 0 ? 1 : Kit.Font.Shape(icon);

    /// <summary>An amount with its currency's picture left of it, ending at <paramref name="right"/>; returns where it begins.</summary>
    protected int PutMoney(PhonePart p, string icon, string currency, long amount, int size, uint color, int right, int middle, double room, bool struck = false) =>
        PutAmount(p, icon, currency, Shown(amount), size, color, right, middle, room, struck);
    /// <summary>The same for an amount that the client worded itself.</summary>
    protected int PutAmount(PhonePart p, string icon, string currency, string s, int size, uint color, int right, int middle, double room, bool struck = false)
    {
        int high = (int)Math.Round(size * 1.15);
        double shape = Pictured(icon);
        int wide = shape > 0 ? (int)Math.Round(high * shape) : 0, gap = size / 5;
        // a currency without a picture is written out
        string name = shape > 0 ? "" : currency ?? "";
        while (size > M.Least && Kit.Width(s, size) + (wide > 0 ? wide + gap : 0) > room) size--;
        double text = Kit.Width(s, size);
        p.Texts.Add(new PhoneText(s, size, color, right, middle, PhoneAlign.Right));
        int left = right - (int)Math.Ceiling(text);
        if (struck) p.Icons.Add(new PhoneIcon(PhoneIcon.Fill, new PhoneRect(left, middle - M.S(3) / 2, right - left, Math.Max(2, M.S(3))), color));
        if (wide > 0)
        {
            left -= gap + wide;
            p.Icons.Add(new PhoneIcon(icon, new PhoneRect(left, middle - high / 2, wide, high)));
        }
        else if (name.Length > 0 && !struck)
        {
            double free = room - text - 2 * gap;
            if (free > 2 * size)
            {
                name = Kit.Cut(name, size, free);
                p.Texts.Add(new PhoneText(name, size, color, left - 2 * gap, middle, PhoneAlign.Right));
                left -= 2 * gap + (int)Math.Ceiling(Kit.Width(name, size));
            }
        }
        return left;
    }

    /// <summary>Lays a list of cards out over a room and gives the size of one: two side by side where they are wide enough, whole ones
    /// only.</summary>
    protected (int Columns, int Width, int High, int Pitch) CardsIn(PhoneArea area, PhoneRect room, int count)
    {
        int g = M.Gap, columns = room.W >= 2 * M.S(700) + g ? 2 : 1, width = (room.W + g) / columns - g;
        int least = Math.Max(M.S(176), M.Tap), whole = Math.Max(1, (room.H + g) / (least + g)), pitch = (room.H + g) / whole;
        var list = area.List;
        list.View = new PhoneRect(room.X, room.Y, room.W, whole * pitch - g);
        list.Row = pitch;
        list.Rim = M.Rim;
        list.Content = (count + columns - 1) / columns * pitch - g;
        list.Sized();
        Barred(area);
        return (columns, width, pitch - g, pitch);
    }

    /// <summary>The slots of a bag over a room; what is left over of the width is shared by both sides.</summary>
    protected void SlotsIn(PhoneArea area, PhoneRect room, int count, int chosen, Action<int> tap)
    {
        int g = M.Gap, least = Math.Max(M.S(168), M.Tap), columns = Math.Max(1, (room.W + g) / (least + g)), cell = (room.W + g) / columns - g;
        room = room with { X = room.X + (room.W - columns * (cell + g) + g) / 2, W = columns * (cell + g) - g };
        Kit.Slots(area.List, room, columns, cell, count, static i => "slot " + i, tap);
        Barred(area);
        foreach (var p in area.List.Parts) p.Chosen = p.Slot == chosen;
    }

    protected void Barred(PhoneArea area) =>
        area.List.Bar = area.List.Content > area.List.View.H ? new PhoneRect(area.Box.Right - M.S(11), area.List.View.Y, M.S(6), area.List.View.H) : default;

    /// <summary>A list without rows, and what is said in its place.</summary>
    protected void Nothing(PhoneArea area, PhoneRect room, string say)
    {
        area.List.View = default;
        area.List.Content = 0;
        area.List.Sized();
        if (string.IsNullOrEmpty(say)) return;
        int size = M.S(44), pitch = PhoneKit.LinePitch(size);
        var lines = new List<string>();
        foreach (var given in say.Split('\n'))
            foreach (var l in Kit.Wrap(new[] { new PhoneRun(given, PhoneKit.Quiet) }, size, room.W - 4 * M.Gap)) lines.Add(l[0].Text);
        int first = room.Y + room.H / 2 - (lines.Count - 1) * pitch / 2;
        for (int i = 0; i < lines.Count; i++)
            area.Parts.Add(Kit.Text(i == 0 ? "empty" : "empty " + i, lines[i], size, PhoneKit.Quiet, room.X + room.W / 2, first + i * pitch, PhoneAlign.Middle, room.W - 4 * M.Gap));
    }

    // ---- the sheet of the chosen thing

    protected readonly PhoneSheet sheet = new();
    protected int sheetTab;
    ItemTooltip head;
    Item worn;       // what the chosen thing is compared with, while its own tab is shown

    /// <summary>What the slot of the worn thing's picture shows.</summary>
    public bool WornMembers(List<(string, object)> into) => worn != null && Data is { } m && ItemSlot.Build(into, worn, m.HasLocalPlayer, ItemPreviewController.EquipSlotFlags, m);

    /// <summary>An item's name with an amount of more than one.</summary>
    protected string Named(Item item, long n)
    {
        head ??= new ItemTooltip(Data, 0x200);
        string name = item == null ? "" : PhoneMarkup.Text(head.Name(item) ?? "");
        return n > 1 ? name + " \u00d7 " + Shown(n) : name;
    }

    /// <summary>Fills the sheet from the desktop's tooltip of an item.</summary>
    /// <param name="beside">The worn item it is compared with.</param>
    protected void FillSheet(IReadOnlyDictionary<string, object> data, Item item, Func<Item, Item> beside)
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
        head ??= new ItemTooltip(Data, 0x200);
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
        SheetArea.List.Scroll.Jump(0);
        Mark(SheetArea);
    }

    /// <summary>The sheet's picture, name and tabs at the top of its area; returns where its lines may begin.</summary>
    protected int LayHead()
    {
        var a = SheetArea;
        var c = ContentOf(a);
        a.List.Clear();
        a.List.Bar = default;
        SheetHead(a, sheet, new PhoneRect(c.X, c.Y, c.W, M.Foot));
        int y = c.Y + M.Foot + M.Gap;
        if (sheet.Tabs.Count == 0) return y;
        Kit.TabRow(a.Parts, "sheet tabs", new PhoneRect(c.X, y, c.W, M.Button), sheet.Tabs, sheet.Tab, M.Big);
        return y + M.Button + M.Gap;
    }

    // ---- from below: the money, the reason against it, the amount. Each takes the bottom it may reach and gives the next one's.

    /// <summary>What is paid or earned, on a ground of its own.</summary>
    /// <param name="tap">What a tap on it asks for: then it is as high as a button.</param>
    protected int LayPrice(int bottom, string name, string word, string icon, string currency, long amount, bool lacks, uint color = PhoneKit.White, Action tap = null) =>
        LayPrice(bottom, name, word, icon, currency, Shown(amount), lacks, color, tap);
    protected int LayPrice(int bottom, string name, string word, string icon, string currency, string amount, bool lacks, uint color = PhoneKit.White, Action tap = null)
    {
        var c = ContentOf(SheetArea);
        int high = tap != null ? M.Button : M.S(84), g = M.Gap;
        bottom -= high;
        var ground = new PhonePart { Name = name, Kind = PhoneKind.Field, Look = tap != null ? PhoneLook.Cell : PhoneLook.Field, Box = new PhoneRect(c.X, bottom, c.W, high), Tap = tap, Clicks = tap != null };
        int middle = bottom + high / 2, from = PutAmount(ground, icon, currency, amount, M.S(50), lacks ? PhoneKit.Bad : color, c.Right - M.TextMargin, middle, c.W * 0.68);
        Put(ground, word, M.S(40), PhoneKit.InField, c.X + M.TextMargin, middle, from - g - c.X - M.TextMargin);
        SheetArea.Parts.Add(ground);
        return bottom - g;
    }

    /// <summary>A text whole, over as many lines as it needs: a card can cut it, here it is read.</summary>
    protected int LayText(int bottom, string name, string text, uint color)
    {
        if (string.IsNullOrEmpty(text)) return bottom;
        var c = ContentOf(SheetArea);
        int fitted = M.S(38);
        List<string> Lines() => Kit.Wrap(new[] { new PhoneRun(text, color) }, fitted, c.W - 2 * M.TextMargin).ConvertAll(l => string.Concat(l.Select(r => r.Text)));
        var lines = Lines();
        if (lines.Count > 2 && M.Least < fitted) { fitted = M.Least; lines = Lines(); }
        int pitch = PhoneKit.LinePitch(fitted);
        bottom -= lines.Count * pitch;
        for (int i = 0; i < lines.Count; i++) SheetArea.Parts.Add(Kit.Text(name + " " + i, lines[i], fitted, color, c.X + M.TextMargin, bottom + i * pitch + pitch / 2));
        return bottom - M.Gap;
    }

    /// <summary>Fewer, the amount (a tap asks for the number), more, and the most that goes through.</summary>
    /// <param name="allowed">The largest amount that can be asked for.</param>
    /// <param name="most">The largest amount that goes through.</param>
    protected int LayAmount(int bottom, int count, int allowed, int most, string title, string yes, Action<int> set)
    {
        var c = ContentOf(SheetArea);
        int g = M.Gap, step = M.Button, wide = Math.Max(M.S(190), M.Button);
        const string row = "amount";
        bottom -= M.Button;
        var box = new PhoneRect(c.X, bottom, c.W, M.Button);
        void To(int n)
        {
            n = Math.Clamp(n, 1, allowed);
            if (n != count) set(n);
        }
        PhonePart Step(string name, string label, int x, int by)
        {
            var p = Kit.Button(name, new PhoneRect(x, box.Y, step, box.H), label, () => To(count + by), size: M.Big, row: row);
            p.Again = true;
            return p;
        }
        SheetArea.Parts.Add(Step("fewer", "\u2212", box.X, -1));
        var value = new PhonePart
        {
            Name = "amount", Kind = PhoneKind.Field, Look = PhoneLook.Field, Box = new PhoneRect(box.X + step + g, box.Y, box.W - 2 * step - wide - 3 * g, box.H), Row = row,
            Tap = () => AskNumber(new PhoneNumberAsk(title, 1, allowed, count, yes, No, n => To((int)n))),
        };
        SheetArea.Parts.Add(Kit.Face(value, Shown(count), M.Big, PhoneKit.White));
        SheetArea.Parts.Add(Step("one more", "+", value.Box.Right + g, 1));
        SheetArea.Parts.Add(Kit.Button("most", new PhoneRect(box.Right - wide, box.Y, wide, box.H), MostLabel, () => To(most), size: M.Big, row: row));
        return bottom - g;
    }
}
