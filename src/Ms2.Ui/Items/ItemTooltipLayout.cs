using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Ms2.Ui.Items;

/// <summary>What the layout of an item tooltip has to know of the player's own UI files: where a part and its text fields lie
/// and how tall a text is. All in the units of the tooltip (a stage 1080 high).</summary>
public interface ITooltipParts
{
    /// <summary>The box of a text field of a symbol: the named child itself, or the first field in it.</summary>
    TipBox Field(string symbol, string child, int frame = 0);
    /// <summary>Where a named child of a symbol lies.</summary>
    (double X, double Y) Place(string symbol, string child);
    /// <summary>The first frame of a symbol's state, 0 when it has none of that name.</summary>
    int Frame(string symbol, string label);
    bool Has(string symbol);
    /// <summary>The symbol a named child of a symbol is made of.</summary>
    string Class(string symbol, string child);
    /// <summary>The height of the lines of a text in a field's style, wrapped at its width; and how wide its widest line is.
    /// <paramref name="wrap"/>: long lines break, whatever the field says.</summary>
    (double W, double H) Measure(string symbol, string child, string html, double width, bool wrap = false);
    /// <summary>What a field of a symbol says from the start, in the player's language.</summary>
    string Label(string symbol, string child);
}

public readonly record struct TipBox(double X, double Y, double W, double H)
{
    public TipBox At(double x, double y) => new(X + x, Y + y, W, H);
}

public enum TipKind
{
    /// <summary>A symbol, or one child of it, in its own size (times <see cref="TipPiece.ScaleX"/>, <see cref="TipPiece.ScaleY"/>).</summary>
    Part,
    /// <summary>A symbol, or one child of it, stretched to W x H.</summary>
    Box,
    /// <summary>A text in the style of a symbol's field.</summary>
    Text,
    /// <summary>The picture of an item, filling W x H.</summary>
    Image,
    /// <summary>The two colour gauge, <see cref="TipPiece.Value"/> percent full, with its text.</summary>
    Gauge,
    /// <summary>A plain band of <see cref="TipPiece.Color"/>.</summary>
    Band,
    /// <summary>The light that runs over the item's icon.</summary>
    Shine,
    /// <summary>The film of an item, <see cref="TipPiece.Text"/> its path.</summary>
    Movie,
}

/// <summary>One thing the tooltip draws, from its own top left corner.</summary>
public sealed record TipPiece(TipKind Kind, double X, double Y)
{
    public string Symbol { get; init; } = "";
    /// <summary>The child of the symbol; "" is what the symbol draws besides its named children, null all of it.</summary>
    public string Child { get; init; }
    /// <summary>The child of the symbol whose parts <see cref="Child"/> names, in its place there: the symbol's grid stretches them.</summary>
    public string Within { get; init; }
    public int Frame { get; init; }
    public double W { get; init; }
    public double H { get; init; }
    public double ScaleX { get; init; } = 1;
    public double ScaleY { get; init; } = 1;
    public string Text { get; init; }
    public uint? Color { get; init; }
    /// <summary>"center" and "right" over the field's own side.</summary>
    public string Align { get; init; }
    /// <summary>The text is made smaller until it fits the box.</summary>
    public bool Shrink { get; init; }
    /// <summary>Where the lines sit in the box's height: true the middle, false the top, null the field's own way.</summary>
    public bool? Centred { get; init; }
    /// <summary>Long lines break, whatever the field says.</summary>
    public bool Wrap { get; init; }
    /// <summary>A picture that keeps its own size: only a larger one is made smaller, each side by itself, and it stands in the
    /// middle of the box (VideoTooltip.onImageLoadComplete).</summary>
    public bool OwnSize { get; init; }
    public double Value { get; init; }

    /// <summary>Where a picture of this size is drawn.</summary>
    public (double X, double Y, double W, double H) PictureRect(double w, double h)
    {
        if (!OwnSize) return (X, Y, W, H);
        (w, h) = (Math.Min(w, W), Math.Min(h, H));
        return (X + (W - w) / 2, Y + (H - h) / 2, w, h);
    }
}

/// <summary>
/// The layout of the item tooltips drawn by the client's own canvas: from the members <see cref="ItemTooltip"/> fills to a list
/// of pieces, their size and the second column. The parts and the text styles are the player's own files'; the spacing and the
/// order were measured on the running original. No drawing and no engine in here.
/// </summary>
public sealed class ItemTooltipLayout
{
    public const string KindsItem = "export_common_tooltip_kindsItem", KindsPackage = "export_common_tooltip_kindsItemPackage",
        Compare = "export_common_tooltip_tooltipCompare", Package = "export_common_tooltip_item_package",
        NamedPackage = "export_common_tooltip_item_package_and_name";
    public const string Comment = "export_common_tooltip_makecomment", Hint = "export_tooltip_enablePuton", SwapHint = "export_tooltip_enableCompareSwap",
        Gauge = "gaugeBarWithTwoColor", SplitLine = "export_common_tooltip_splitLine", Change = "export_common_tooltip_tooltipItemStat",
        ChangeRow = "export_common_tooltip_textFieldStat", SuperChat = "export_common_tooltip_preview_superworldchat",
        Film = "export_common_tooltip_video", PackageRow = "export_renderer_itempackage", MergeBand = "export_tooltip_mergeoption_bg",
        Swatch = "common_tooltip_color_desc", PackageList = "export_scrollinglist_b", Market = "export_common_tooltip_market";

    /// <summary>The width of one column, and of the two sides of the compare tooltip.</summary>
    public const double Column = 402, CompareWidth = 799;
    /// <summary>A box lies this far over the end of the one above it.</summary>
    const double Overlap = 6;
    /// <summary>Text height to field height.</summary>
    const double Gutter = 4;
    const double SecondTop = 15;

    /// <summary>The tooltips this layout draws; every other class stays with the movie.</summary>
    public static bool Draws(string cls) => cls is KindsItem or KindsPackage or Compare or Package or NamedPackage;

    public List<TipPiece> Pieces { get; } = new();
    /// <summary>The width and height the placement goes by. The height is the original's own number: the plain sum of the boxes of
    /// the taller column, without the overlap.</summary>
    public double Width { get; private set; }
    public double Height { get; private set; }
    /// <summary>What is really covered.</summary>
    public double DrawnHeight { get; private set; }
    /// <summary>The class hangs at its owner's own height, not 24 above it.</summary>
    public bool Flush { get; private set; }
    public bool IsCompare { get; private set; }

    readonly ITooltipParts parts;
    readonly double stageH;

    ItemTooltipLayout(ITooltipParts parts, double stageH) { this.parts = parts; this.stageH = stageH; }

    public static ItemTooltipLayout Make(IReadOnlyDictionary<string, object> data, ITooltipParts parts, double stageH)
    {
        var made = new ItemTooltipLayout(parts, stageH);
        string cls = Str(data, "tooltip");
        if (cls == Compare)
        {
            made.IsCompare = true;
            double height = 0;
            if (Map(data, "rhsTooltip") is { } right) { made.Side(right, 0, -Column); height = made.Height; }
            // a second column on the left moves the whole tooltip: the leftmost column always starts at its place
            double at = made.seconds * Column;
            if (at > 0) for (int i = 0; i < made.Pieces.Count; i++) made.Pieces[i] = made.Pieces[i] with { X = made.Pieces[i].X + at };
            if (Map(data, "lhsTooltip") is { } left) { made.Side(left, at + Column, Column); height = Math.Max(height, made.Height); }
            made.Height = height;
            made.Width = CompareWidth + made.seconds * Column;
        }
        else if (cls == Package)
        {
            made.Flush = true;
            made.PackageBox(List(data, "itemPackageList") ?? List(data, "itemBreakIngredientList"));
            made.Stack(0, Column);
        }
        else if (cls == NamedPackage) made.Named(data);
        else made.Side(data, 0, Column);
        return made;
    }

    // ---- the columns ----

    /// <summary>A box under the panel: how tall it is, when it gets its place (<see cref="Keeps"/> the first) and what draws it at a height.</summary>
    sealed record Section(double H, int Turn, Action<double> Draw);
    readonly List<Section> sections = new();
    double left;
    /// <summary>How many of the tooltip's sides have a second column.</summary>
    int seconds;

    /// <summary>The boxes that never leave the panel's own column.</summary>
    const int Keeps = 0;

    /// <summary>Puts the boxes under each other, <paramref name="second"/> away from the first column once they are taller than the
    /// screen. They stand in the order they were added in, and get their place by their turn: the first one without room and all with a
    /// later turn go to the second column.</summary>
    void Stack(double x, double second)
    {
        double sum = 0, rest = 0;
        foreach (var s in sections) if (s.Turn == Keeps) sum += s.H;
        var moved = new bool[sections.Count];
        bool full = false;
        foreach (int i in Enumerable.Range(0, sections.Count).Where(i => sections[i].Turn != Keeps).OrderBy(i => sections[i].Turn))
        {
            if (full |= sum + sections[i].H > stageH) { moved[i] = true; rest += sections[i].H; }
            else sum += sections[i].H;
        }
        Run(x, 0, false);
        if (full) Run(x + second, SecondTop, true);
        Height = Math.Max(sum, rest);
        Width = full ? 2 * Column : Column;
        if (full) seconds++;
        sections.Clear();

        void Run(double at, double y, bool of)
        {
            left = at;
            for (int i = 0; i < moved.Length; i++)
            {
                if (moved[i] != of) continue;
                sections[i].Draw(y);
                DrawnHeight = Math.Max(DrawnHeight, y + sections[i].H);
                y += sections[i].H - Overlap;
            }
        }
    }

    void Add(TipPiece p) => Pieces.Add(p with { X = p.X + left });

    int turn;      // of the boxes being added

    void Side(IReadOnlyDictionary<string, object> d, double x, double second)
    {
        turn = Keeps;
        Panel(d);
        turn = 6; Merge(d);
        turn = 7; TextBox(d, "itemDamage");
        turn = 8; SetBoxes(d);
        turn = Keeps; TextBox(d, "itemLockInfo");
        Evolution(d);
        turn = 9; Changes(d);
        turn = Keeps; TextBox(d, "ugcItemLimitRegister");
        turn = 3; HintBox(d, "enablePuton", Hint, "rightMouseIcon");
        turn = 4; HintBox(d, "enablePreview", Hint, "rightMouseIcon");
        turn = 5; HintBox(d, "enableUseDbClick", Hint, "leftMouseIcon");
        turn = 5; HintBox(d, "enableCompareSwap", SwapHint, null);
        turn = 2; Colours(d);
        turn = 1; MarketBox(d);
        turn = Keeps; TextBox(d, "extraComment", Str(d, "extraCommentAlign"));
        TextBox(d, "itemQuestInfo");
        TextBoxes(d);
        turn = 10; FilmBox(d);
        turn = 11; SuperChatBox(d);
        turn = 12; PackageBox(List(d, "itemPackageList"));
        PackageBox(List(d, "itemBreakIngredientList"));
        Stack(x, second);
    }

    // ---- the main panel ----

    void Panel(IReadOnlyDictionary<string, object> d)
    {
        double x = left;
        left = 0;
        var before = Pieces.Count;
        double h = PanelPieces(d);
        var pieces = Pieces.GetRange(before, Pieces.Count - before);
        Pieces.RemoveRange(before, pieces.Count);
        left = x;
        sections.Add(new Section(h, Keeps, _ => { foreach (var p in pieces) Add(p); }));
    }

    double PanelPieces(IReadOnlyDictionary<string, object> d)
    {
        int first = Pieces.Count;
        const string K = KindsItem;
        Head(d);

        // the texts between the two lines
        var extra = parts.Field(K, "m_extraDescription");
        string rows = Rows(List(d, "extraDescription"));
        double h = rows.Length == 0 ? 20 : Tall(K, "m_extraDescription", rows, extra.W);
        if (rows.Length != 0) Text(K, "m_extraDescription", rows, extra.X, extra.Y, extra.W, h);
        double line1 = extra.Y + h + 9, cur = line1 + 2;
        cur = Status(d, cur);
        cur = Block(d, "itemSocket", "m_itemSocket", cur, 9, wrap: true);
        cur = Block(d, "itemDescription", "m_itemDescription", cur, 9);
        cur = Block(d, "itemGuideDescription", "m_itemGuideDescription", cur, 3);
        cur = Block(d, "itemCreateTime", "m_itemCreateTime", cur, 9, 20);
        cur = Block(d, "designOrgItemName", "m_designOrgItemName", cur, 0, 20);
        cur = Block(d, "itemUsePeriod", "m_itemUsePeriod", cur, 9);
        cur = Block(d, "itemManufacture", "m_itemManufacture", cur, 9, wrap: true);

        // the foot: what cannot be done with the item, and its price
        string no = Str(d, "notExchange"), sell = Str(d, "itemSellPrice");
        bool foot = no.Length + sell.Length > 0;
        double line2 = cur + (foot ? 13.1 : 33.1), bottom = line2 + 25;
        if (no.Length > 0)
        {
            var f = parts.Field(K, "m_notExchange");
            double th = parts.Measure(K, "m_notExchange", no, f.W).H, at = line2 + 8.1;
            bool single = th < 2 * parts.Measure(K, "m_notExchange", "0", f.W).H;
            if (sell.Length == 0 && !single) at++;
            double fh = single && sell.Length == 0 ? Math.Max(20, th + Gutter) : th + 5;
            // a price without a coin is a lower line: the text over it stands that much lower, the panel stays as it is
            double under = sell.Length == 0 ? 0 : Math.Max(0, CoinLine - parts.Measure(K, "m_sell", sell, parts.Field(K, "m_sell").W).H);
            Text(K, "m_notExchange", no, f.X, at + under, f.W, fh);
            bottom = at + fh;
            if (sell.Length == 0) bottom += 16.9;
        }
        if (sell.Length > 0)
        {
            var f = parts.Field(K, "m_sell");
            double at = no.Length > 0 ? bottom : line2 + 7.1, fh = 24;
            Text(K, "m_sell", sell, f.X, at, f.W, fh);
            bottom = at + fh + 13.9;
        }
        // behind the texts
        Pieces.Insert(first, new TipPiece(TipKind.Box, 0, 0) { Symbol = K, Child = "m_background", W = Column, H = bottom });
        Pieces.Insert(first + 1, new TipPiece(TipKind.Box, 4, line1) { Symbol = K, Child = "m_splitLine1", W = 394, H = 2 });
        Pieces.Insert(first + 2, new TipPiece(TipKind.Box, 4, line2) { Symbol = K, Child = "m_splitLine2", W = 394, H = 2 });
        return bottom;
    }

    void Head(IReadOnlyDictionary<string, object> d)
    {
        const string K = KindsItem;
        if (Num(d, "itemKinds") is var kind && kind > 0 && parts.Has("tooltip_item_type_" + Text(kind)))
        {
            var (kx, ky) = parts.Place(K, "m_itemKinds");
            Add(new TipPiece(TipKind.Part, kx, ky) { Symbol = "tooltip_item_type_" + Text(kind) });
        }
        var name = parts.Place(K, "m_nameAndRank");
        Name(d, name.X, name.Y);
        Add(new TipPiece(TipKind.Part, 0, 0) { Symbol = K, Child = "" });                     // the plate behind the icon
        var icon = parts.Place(K, "m_rankIcon");
        Icon(d, icon.X, icon.Y, 1, 1, false);
        if (Str(d, "itemEquip") is { Length: > 0 } worn)
        {
            var f = parts.Field(K, "m_equipAlert");
            Text(K, "m_equipAlert", worn, f.X, f.Y, f.W, f.H);
        }
        Stat(Map(d, "statDescription"), (int)Num(d, "itemGrade"));
        var shine = parts.Place(K, "m_eff");
        Add(new TipPiece(TipKind.Shine, shine.X, shine.Y) { Symbol = K, Child = "m_eff" });
    }

    void Name(IReadOnlyDictionary<string, object> d, double x, double y)
    {
        const string N = KindsItem + "/m_nameAndRank";
        int frame = parts.Frame(N, "_" + Text(Num(d, "itemGrade")));
        Add(new TipPiece(TipKind.Part, x, y) { Symbol = N, Child = "", Frame = frame });
        var f = parts.Field(N, "textField", frame);
        Add(new TipPiece(TipKind.Text, x + f.X, y + f.Y) { Symbol = N, Child = "textField", Frame = frame, Text = Str(d, "itemName"), W = f.W, H = f.H, Shrink = true });
    }

    /// <summary>The names of the marks on the icon and the members that show them.</summary>
    static readonly (string Child, string Member)[] Marks =
    {
        ("m_cash", "itemCash"), ("m_skin", "itemSkin"), ("export_icon_pcbang", "itemPcBang"), ("m_vip", "itemVIP"), ("m_wedding", "itemWedding"),
        ("m_piece", "itemPiece"), ("m_pet", "itemPet"), ("m_questBeginAble", "questBeginAble"), ("m_questProgress", "questProgress"),
        ("m_itemIconLock", "itemIconLock"), ("m_itemIconUnLock", "itemIconUnLock"),
    };

    void Icon(IReadOnlyDictionary<string, object> d, double x, double y, double sx, double sy, bool row)
    {
        const string I = KindsItem + "/m_rankIcon";
        // a row of a list is a stretched grid, which the icon's frame and marks go through
        var part = row ? new TipPiece(TipKind.Part, x, y) { Symbol = PackageRow, Within = "m_rankIcon", ScaleX = RowPlaceX, ScaleY = RowPlaceY }
            : new TipPiece(TipKind.Part, x, y) { Symbol = I, ScaleX = sx, ScaleY = sy };
        int frame = parts.Frame(I, Yes(d, "unlimited") ? "unlimited" : "_" + Text(Num(d, "itemGrade")));
        Add(part with { Child = "", Frame = frame });
        bool pet = Yes(d, "itemPetSkin"), small = pet || Yes(d, "ugctag");
        if (Str(d, "iconPath") is { Length: > 0 } path)
        {
            double at = small ? 11 : 0, size = small ? 38 : 60;
            Add(new TipPiece(TipKind.Image, x + at * sx, y + at * sy) { Text = path, W = size * sx, H = size * sy });
        }
        if (pet) Add(part with { Child = "m_petSkin" });
        foreach (var (child, member) in Marks)
            if (Yes(d, member)) Add(part with { Child = child });
        Mark("m_itemSeason", Str(d, "itemSeason"));
        Mark("m_gemstoneLevel", Num(d, "gemstoneLevel") is var level && level > 0 ? "+" + Text(level) : "");
        if (row && Num(d, "itemCount") is var count && count > 0) Label("m_count", Text(count));

        void Mark(string child, string text)
        {
            if (text.Length == 0 || text == "0") return;
            Add(part with { Child = child });
            Label(child, text);
        }

        void Label(string child, string text)
        {
            var f = parts.Field(I, child);
            Add(new TipPiece(TipKind.Text, x + f.X * sx, y + f.Y * sy)
                { Symbol = I, Child = child, Text = text, W = f.W * sx, H = f.H * sy, ScaleX = sx, ScaleY = sy });
        }
    }

    void Stat(IReadOnlyDictionary<string, object> s, int itemGrade)
    {
        if (s == null) return;
        const string M = KindsItem + "/m_stat";
        var (x, y) = parts.Place(KindsItem, "m_stat");
        if (Num(s, "type") != 2)
        {
            var f = parts.Field(M, "m_textField0");
            Add(new TipPiece(TipKind.Text, x + f.X, y + f.Y) { Symbol = M, Child = "m_textField0", Text = Str(s, "text"), W = f.W, H = f.H, Shrink = true, Centred = false });
            return;
        }
        int frame = parts.Frame(M, "_2");
        string title = Str(s, "title"), G = parts.Class(M, "m_textGrade");
        var t = parts.Field(M, "m_textField0", frame);
        Add(new TipPiece(TipKind.Text, x + t.X, y + t.Y) { Symbol = M, Child = "m_textField0", Frame = frame, Text = title, W = t.W, H = t.H, Shrink = true, Centred = false });
        // the numbers: two fields of the grade's glow over each other
        int grade = parts.Frame(G, "_" + Text(Math.Max(1, itemGrade)));
        string min = Str(s, "min"), max = Str(s, "max"), value = min == max ? min : min + "~" + max;
        foreach (string child in new[] { "textField0", "textField1" })
        {
            var f = parts.Field(G, child, grade);
            Add(new TipPiece(TipKind.Text, x + f.X, y + 21 + f.Y) { Symbol = G, Child = child, Frame = grade, Text = value, W = f.W, H = f.H, Shrink = true, Centred = false });
        }
    }

    double Block(IReadOnlyDictionary<string, object> d, string member, string child, double cur, double gap, double fixedH = 0, bool wrap = false)
    {
        string text = Str(d, member);
        if (text.Length == 0) return cur;
        var f = parts.Field(KindsItem, child);
        double h = Math.Max(fixedH, Tall(KindsItem, child, text, f.W, wrap));
        Text(KindsItem, child, text, f.X, cur + gap, f.W, h, wrap: wrap);
        return cur + gap + h;
    }

    /// <summary>The text that stands where a gauge goes: the row's name, this, and an empty row for the gauge to lie over.</summary>
    const string GaugeMark = "gauge:";

    double Status(IReadOnlyDictionary<string, object> d, double cur)
    {
        string text = Str(d, "itemStatus");
        if (text.Length == 0) return cur;
        const string C = "m_itemStatus";
        var f = parts.Field(KindsItem, C);
        double at = cur + 9;
        var (shown, label, above) = CutGauge(text);
        double h = Tall(KindsItem, C, shown, f.W, true);
        Text(KindsItem, C, shown, f.X, at, f.W, h, wrap: true);
        if (label != null)
        {
            var row = parts.Measure(KindsItem, C, label, f.W, true);
            string line = Shows(label) ? label : label + "0";   // a row without a name, or with tags only, is as tall as one with
            double top = above.Length == 0 ? 0 : parts.Measure(KindsItem, C, above + "\n" + line, f.W, true).H - parts.Measure(KindsItem, C, line, f.W, true).H;
            Add(new TipPiece(TipKind.Gauge, f.X + 4 + row.W, at + 2 + top)
                { Symbol = Gauge, Text = Str(d, "itemEnchantExpString"), Value = Num(d, "itemEnchantExpPercent") });
        }
        return at + h;
    }

    /// <summary>Whether anything of a text is left without its tags.</summary>
    static bool Shows(string html)
    {
        bool tag = false;
        foreach (char c in html)
            if (c == '<') tag = true;
            else if (c == '>') tag = false;
            else if (!tag) return true;
        return false;
    }

    /// <summary>Splits a text at its gauge: the text without the mark, the name in the gauge's row and what stands above it.</summary>
    internal static (string Shown, string Label, string Above) CutGauge(string text)
    {
        int i = text.IndexOf(GaugeMark, StringComparison.Ordinal);
        if (i < 0) return (text, null, "");
        string before = text[..i];
        int row = Math.Max(before.LastIndexOf('\n'), before.LastIndexOf('\r')) + 1;
        return (before + text[(i + GaugeMark.Length)..], before[row..], before[..row].TrimEnd('\n', '\r'));
    }

    // ---- the boxes under it ----

    /// <summary>The height of a price's line with a coin in it.</summary>
    const double CoinLine = 21;

    /// <summary>The height of a box around a text: 13 above and 14 below its lines, 42 at least.</summary>
    static double BoxOf(double textHeight) => Math.Max(42, textHeight + 27);

    void Box(string symbol, double h, Action<double> inside) => sections.Add(new Section(h, turn, at =>
    {
        Add(new TipPiece(TipKind.Box, 0, at) { Symbol = symbol, Child = symbol == Change ? "m_panel" : "m_background", W = Column, H = h });
        inside(at);
    }));

    void TextBox(IReadOnlyDictionary<string, object> d, string member, string align = null) => TextBox(Str(d, member), align);

    /// <param name="over">Draws between the box and its text, at the box's top with its height.</param>
    void TextBox(string text, string align = null, Action<double, double> over = null)
    {
        if (text.Length == 0) return;
        var f = parts.Field(Comment, "m_textField");
        double th = parts.Measure(Comment, "m_textField", text, f.W).H;
        double h = BoxOf(th);
        Box(Comment, h, at =>
        {
            over?.Invoke(at, h);
            Text(Comment, "m_textField", text, f.X, at + f.Y, f.W, th + Gutter, align);
        });
    }

    /// <summary>The extra texts, each in a box of its own. They are one part of the stack: they stay together, and their height is
    /// what they cover.</summary>
    void TextBoxes(IReadOnlyDictionary<string, object> d)
    {
        if (List(d, "textBgArr") is not { } texts) return;
        int first = sections.Count;
        foreach (object t in texts) TextBox(Text(t));
        if (sections.Count - first < 2) return;
        var own = sections.GetRange(first, sections.Count - first);
        sections.RemoveRange(first, own.Count);
        sections.Add(new Section(own.Sum(s => s.H - Overlap) + Overlap, turn, at =>
        {
            foreach (var s in own) { s.Draw(at); at += s.H - Overlap; }
        }));
    }

    void Evolution(IReadOnlyDictionary<string, object> d)
    {
        string text = Str(d, "petEvolution");
        if (text.Length == 0) return;
        var (shown, label, _) = CutGauge(text);
        var f = parts.Field(Comment, "m_textField");
        TextBox(shown, null, label == null ? null : (at, _) =>
            Add(new TipPiece(TipKind.Gauge, f.X + 4 + parts.Measure(Comment, "m_textField", label, f.W).W, at + f.Y + 2)
                { Symbol = Gauge, Child = "m_effect", Text = Str(d, "petEvolutionGauge"), Value = Num(d, "petEvolutionPercent") }));
    }

    void HintBox(IReadOnlyDictionary<string, object> d, string member, string symbol, string icon)
    {
        string text = Str(d, member);
        if (text.Length == 0) return;
        var f = parts.Field(symbol, "m_textField");
        double th = parts.Measure(symbol, "m_textField", text, f.W).H;
        Box(symbol, BoxOf(th), at =>
        {
            Add(new TipPiece(TipKind.Part, 0, at) { Symbol = symbol, Child = icon ?? "" });
            Text(symbol, "m_textField", text, f.X, at + f.Y, f.W, th + Gutter);
        });
    }

    void Colours(IReadOnlyDictionary<string, object> d)
    {
        var data = Map(d, "customizeColorData");
        string text = Str(d, "customizeColor");
        if (data == null) { TextBox(text); return; }
        var f = parts.Field(Comment, "m_textField");
        double th = text.Length == 0 ? 0 : parts.Measure(Comment, "m_textField", text, f.W).H;
        Box(Comment, Math.Floor(38.2 + (text.Length == 0 ? 9 : th + 14)), at =>
        {
            if (text.Length != 0) Text(Comment, "m_textField", text, f.X, at + 38.2, f.W, th + Gutter);
            const double X = 19, Y = 11;
            var swatch = new TipPiece(TipKind.Part, X, at + Y) { Symbol = Swatch };
            if (Map(data, "color") is { } colour)
            {
                uint one = (uint)Num(colour, "visibleColor"), two = colour.ContainsKey("visibleColor2") ? (uint)Num(colour, "visibleColor2") : one;
                Add(swatch with { Child = "color", Color = one, Value = two });
            }
            Add(swatch with { Child = "" });
            var t = parts.Field(Swatch, "desc");
            Text(Swatch, "desc", Str(data, "desc"), X + t.X, at + Y + t.Y, t.W, t.H);
        });
    }

    void Merge(IReadOnlyDictionary<string, object> d) => TextBox(Str(d, "itemMerge"), null,
        (at, h) => Add(new TipPiece(TipKind.Box, 3.5, at + 3) { Symbol = MergeBand, W = 394, H = h - 6 }));

    void SetBoxes(IReadOnlyDictionary<string, object> d)
    {
        if (List(d, "itemStatusSet") is { } sets) foreach (object s in sets) TextBox(Text(s));
        else TextBox(Str(d, "itemStatusSet"));
    }

    void Changes(IReadOnlyDictionary<string, object> d)
    {
        if (List(d, "itemCompare") is not { Count: > 0 } rows) return;
        const double Step = 32;
        var name = parts.Field(ChangeRow, "m_name");
        var value = parts.Field(ChangeRow, "m_value");
        Box(Change, Step * rows.Count + 10, at =>
        {
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i] is not IReadOnlyDictionary<string, object> row) continue;
                double top = at + 11 + Step * i;
                Text(ChangeRow, "m_name", Str(row, "statName"), 18 + name.X, top + name.Y, name.W, name.H);
                string number = Str(row, "statValue") is { Length: > 0 } v ? v : Str(row, "statRate");
                Text(ChangeRow, "m_value", Arrow(Yes(row, "up"), number), 18 + value.X, top + value.Y, value.W, value.H);
                if (i > 0) Add(new TipPiece(TipKind.Box, 4, at + 35 + Step * (i - 1)) { Symbol = SplitLine, W = 394, H = 2 });
            }
        });
    }

    /// <summary>A stat's change behind its arrow.</summary>
    static string Arrow(bool up, string number) => up
        ? "<Img Src='export_common_icon_numUp' vspace='-1'><FONT color='#0bb411'> " + number + "</Font></Img>"
        : "<Img Src='export_common_icon_numDn' vspace='-3'><FONT color='#ff2d04'> " + number + "</Font></Img>";

    /// <summary>The seller's lines of a player's product, each under its label. A line without a text leaves no gap, but the
    /// description always starts at its own height.</summary>
    void MarketBox(IReadOnlyDictionary<string, object> d)
    {
        if (Map(d, "marketDesc") is not { } market) return;
        var lines = new List<(string Child, string Html, TipBox Field, TipBox Title, double Y, double H)>();
        double y = Line("seller", null, 0);
        y = Line("desc", null, 5);
        y = Line("tag", y, 25);
        y = Line("sellcount", y, 0);
        y = Line("selldate", y, 5);
        y = Line("sellprice", y, 0);
        Box(Market, y + 20, at =>
        {
            foreach (var (child, html, field, title, top, h) in lines)
            {
                string label = "title_" + child;
                Text(Market, label, parts.Label(Market, label), title.X, at + top, title.W, title.H);
                Text(Market, child, html, field.X, at + top, field.W, h);
            }
        });

        double Line(string child, double? top, double gap)
        {
            var field = parts.Field(Market, child);
            double from = top ?? field.Y;
            string html = Str(market, child);
            if (html.Length == 0) return from;
            // the only one the movie sets as plain text
            if (child == "desc") html = html.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
            double h = parts.Measure(Market, child, html, field.W).H + 5;
            lines.Add((child, html, field, parts.Field(Market, "title_" + child), from, h));
            return from + h + gap;
        }
    }

    void SuperChatBox(IReadOnlyDictionary<string, object> d)
    {
        if (Map(d, "previewSuperWorldChat") is not { } chat) return;
        string text = Str(chat, "text");
        var f = parts.Field(SuperChat, "m_textField");
        double grow = Math.Max(0, parts.Measure(SuperChat, "m_textField", text, f.W).H - 36);
        Box(SuperChat, 84 + grow, at =>
        {
            Add(new TipPiece(TipKind.Band, 19, at + 20) { W = 364, H = 40 + grow, Value = Num(chat, "colorIdx") });
            Text(SuperChat, "m_textField", text, 19, at + 26, 364, 40 + grow, "center");
        });
    }

    void FilmBox(IReadOnlyDictionary<string, object> d)
    {
        string film = Str(d, "itemMovie");
        if (film.Length == 0) return;
        sections.Add(new Section(259.98, turn, at =>
        {
            Add(new TipPiece(TipKind.Part, 0, at) { Symbol = Film });
            // a blueprint, a badge and a box name a picture instead of a film
            bool picture = !film.EndsWith(".usm", StringComparison.OrdinalIgnoreCase);
            Add(new TipPiece(picture ? TipKind.Image : TipKind.Movie, 9, at + 9.98) { Text = film, W = 384, H = 240, OwnSize = picture });
        }));
    }

    void PackageBox(IReadOnlyList<object> rows)
    {
        if (rows is not { Count: > 0 }) return;
        double h = RowHeight * rows.Count + 32;
        sections.Add(new Section(h, turn, at =>
        {
            Add(new TipPiece(TipKind.Box, 0, at) { Symbol = PackageList, Child = "", W = Column, H = h });
            PackageRows(rows, at + 15.96);
        }));
    }

    /// <summary>The height of a list's row, and the size of the icon in it.</summary>
    const double RowHeight = 50, RowIcon = 0.8, RowScaleX = 0.7365, RowScaleY = 0.798;
    /// <summary>How much a list row's icon frame is stretched inside the row's own symbol, the same for every row.</summary>
    public const double RowPlaceX = RowScaleX / RowIcon, RowPlaceY = RowScaleY / RowIcon;

    void PackageRows(IReadOnlyList<object> rows, double top)
    {
        var name = parts.Field(PackageRow, "m_itemName");
        for (int i = 0; i < rows.Count; i++, top += RowHeight)
        {
            if (rows[i] is not IReadOnlyDictionary<string, object> row) continue;
            Icon(row, 16, top, RowScaleX, RowScaleY, true);
            Add(new TipPiece(TipKind.Text, 63.86, top + 2)
            {
                Symbol = PackageRow, Child = "m_itemName", Text = Str(row, "itemName"), W = 322, H = name.H, Shrink = true, Centred = true,
                Color = RowColor((int)Num(row, "itemGrade")),
            });
        }
    }

    /// <summary>The colour of an item's name in a list of items, null for the field's own.</summary>
    internal static uint? RowColor(int grade) => grade switch
    {
        0 or 1 => 0xffffff, 2 => 0xb0f350, 3 => 0x45d1ff, 4 => 0xc888ff, 5 => 0xffd533, 6 => 0xff8c37, _ => null,
    };

    void Named(IReadOnlyDictionary<string, object> d)
    {
        Flush = true;
        var rows = List(d, "itemPackageList") ?? Array.Empty<object>();
        double h = 96 + RowHeight * rows.Count;
        (Width, Height, DrawnHeight) = (Column, h, h);
        Add(new TipPiece(TipKind.Box, 0, 0) { Symbol = NamedPackage, Child = "m_bg", W = Column, H = h });
        var name = parts.Place(NamedPackage, "m_nameAndRank");
        Name(d, name.X, name.Y);
        var list = parts.Place(NamedPackage, "m_packageItemList");
        PackageRows(rows, list.Y + 15.96);
    }

    // ---- the members ----

    double Tall(string symbol, string child, string html, double width, bool wrap = false) => parts.Measure(symbol, child, html, width, wrap).H + Gutter;

    void Text(string symbol, string child, string html, double x, double top, double w, double h, string align = null, bool wrap = false)
        => Add(new TipPiece(TipKind.Text, x, top) { Symbol = symbol, Child = child, Text = html, W = w, H = h, Align = align, Wrap = wrap });

    static string Rows(IReadOnlyList<object> rows)
    {
        if (rows == null) return "";
        var text = new StringBuilder();
        foreach (object o in rows)
        {
            if (o is not IReadOnlyDictionary<string, object> row) continue;
            if (text.Length > 0) text.Append('\n');
            string colour = Str(row, "color");
            if (colour.Length == 0) text.Append(Str(row, "text"));
            else text.Append("<font color='").Append(colour[0] == '#' ? "" : "#").Append(colour).Append("'>").Append(Str(row, "text")).Append("</font>");
        }
        return text.ToString();
    }

    internal static string Text(object o) => o switch
    {
        null => "",
        string s => s,
        bool b => b ? "1" : "0",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => o.ToString(),
    };

    internal static string Str(IReadOnlyDictionary<string, object> d, string key) => d.TryGetValue(key, out object o) ? Text(o) : "";

    internal static double Num(IReadOnlyDictionary<string, object> d, string key) => !d.TryGetValue(key, out object o) ? 0 : o switch
    {
        null => 0,
        bool b => b ? 1 : 0,
        string s => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0,
        IConvertible c => c.ToDouble(CultureInfo.InvariantCulture),
        _ => 0,
    };

    internal static bool Yes(IReadOnlyDictionary<string, object> d, string key) => d.TryGetValue(key, out object o) && o switch
    {
        null => false,
        bool b => b,
        string s => s.Length > 0 && s != "0",
        IConvertible c => c.ToDouble(CultureInfo.InvariantCulture) != 0,
        _ => true,
    };

    internal static IReadOnlyDictionary<string, object> Map(IReadOnlyDictionary<string, object> d, string key)
        => d.TryGetValue(key, out object o) ? o as IReadOnlyDictionary<string, object> : null;

    internal static IReadOnlyList<object> List(IReadOnlyDictionary<string, object> d, string key)
        => d.TryGetValue(key, out object o) ? o as IReadOnlyList<object> : null;
}
