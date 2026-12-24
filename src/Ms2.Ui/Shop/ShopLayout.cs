namespace Ms2.Ui.Shop;

/// <summary>A place of the shop window, from the window's origin.</summary>
public readonly record struct ShopBox(double X, double Y, double Width, double Height)
{
    public bool Has(double x, double y) => x >= X && y >= Y && x < X + Width && y < Y + Height;
    public double Right => X + Width;
    public double Bottom => Y + Height;
}

/// <summary>
/// Where the parts of one of the shop's five looks take the mouse and hang their tooltips. What a look does not have is an empty box.
/// The pictures themselves are placed by the player's own files (the window's canvas).
/// </summary>
public sealed class ShopLayout
{
    public const int Columns = 4, ShownRows = 3, Cells = Columns * ShownRows;
    public const double CellWidth = 150, CellHeight = 189, CellStep = 153;

    /// <summary>The wooden looks have their own tabs, rows and scroll bar.</summary>
    public bool Wood { get; private init; }
    /// <summary>The size the window is centred on the stage by.</summary>
    public (double Width, double Height) Centred { get; private init; }
    public ShopBox Panel { get; private init; }
    /// <summary>The panel without the restock line under it.</summary>
    public double ShortHeight { get; private init; }
    /// <summary>The height the window gives to others when it is more than the panel's.</summary>
    public double? OuterHeight { get; private init; }
    public ShopBox Bar { get; private init; }
    public ShopBox Close { get; private init; }
    public ShopBox Guide { get; private init; }
    /// <summary>The first tab; the next ones stand <see cref="TabStep"/> apart.</summary>
    public ShopBox Tab { get; private init; }
    public double TabStep { get; private init; }
    /// <summary>The first line of the category column.</summary>
    public ShopBox Category { get; private init; }
    public double CategoryStep { get; private init; }
    /// <summary>The right edge of the check box, whose width is its text's.</summary>
    public (double Right, double Y) Usable { get; private init; }
    /// <summary>Whether the check box stands in front of the tabs, which a long text brings it to, or behind them.</summary>
    public bool UsableInFront { get; private init; }
    /// <summary>The movie gives its tooltips the place of the tab's and the check box's symbol, which lies lower than what the symbol draws.</summary>
    public double TabTipDrop => Wood ? 6 : 9;
    public const double UsableTipDrop = 4, CoinsTipHeight = 46;
    public ShopBox Search { get; private init; }
    public ShopBox SearchGo { get; private init; }
    /// <summary>The first cell of the list.</summary>
    public (double X, double Y) Cell { get; private init; }
    public double RowStep { get; private init; }
    /// <summary>The scroll bar: its place, width, the arrows' height and the track's.</summary>
    public (double X, double Y, double Width, double Arrow, double Track) Scroll { get; private init; }
    public double MaxThumb { get; private init; } = double.PositiveInfinity;
    /// <summary>The restock bar and button.</summary>
    public ShopBox Gauge { get; private init; }
    public ShopBox Reset { get; private init; }
    /// <summary>The npc beside the panel.</summary>
    public ShopBox Npc { get; private init; }
    // a capsule shop's figure and what stands around it
    public ShopBox Coins { get; private init; }
    public ShopBox Figure { get; private init; }
    /// <summary>The two pictures on the figure that show how to turn it and to bring it nearer; the movie has buttons there, which do nothing but click.</summary>
    public static readonly ShopBox TurnHint = new(278, 321, 58, 63), WheelHint = new(278, 392, 58, 52);
    public ShopBox UnequipAll { get; private init; }
    public ShopBox MyEquip { get; private init; }
    public ShopBox MainItems { get; private init; }

    /// <summary>In a cell: the buy button, whose height is one pixel less at a wooden cell, and the preview button. (The movie has a recipe button there too, which it never shows.)</summary>
    public ShopBox Buy { get; private init; }
    public ShopBox CellButton(bool isNew) => new(120, Wood || isNew ? 23 : 25, 24, 24);

    public const int PoseCount = 3;
    public static ShopBox Pose(int i) => new(421 + 42 * i, 821, 40, 44);
    public const double WornSize = 60, WornStep = 65;
    public static ShopBox Worn(int i) => new(637, 307.5 + WornStep * i, WornSize, WornSize);
    public static ShopBox WornDelete(int i) => new(675, 307.5 + WornStep * i, 22, 23);

    public ShopBox TabAt(int i) => Tab with { X = Tab.X + TabStep * i };
    public ShopBox CellAt(int shown) =>
        new(Cell.X + CellStep * (shown % Columns), Cell.Y + RowStep * (shown / Columns), CellWidth, CellHeight);
    /// <summary>Where a tab takes the mouse: as far down as its picture begins.</summary>
    public ShopBox TabMouse(int i)
    {
        var t = TabAt(i);
        return t with { Y = t.Y + TabTipDrop, Height = t.Height - TabTipDrop };
    }
    /// <summary>Where a cell takes the mouse: a wooden one's frame stands out by four pixels, over the cell before it.</summary>
    public ShopBox CellMouse(int shown)
    {
        var c = CellAt(shown);
        return Wood ? new(c.X - 4, c.Y - 4, c.Width + 8, c.Height + 8) : c;
    }
    public ShopBox CategoryAt(int line) => Category with { Y = Category.Y + CategoryStep * line };

    /// <summary>The restock truck, which rides on the edge of the gauge's open part.</summary>
    public ShopBox TruckAt(double at) => Wood ? new(Gauge.X + at - 34, Gauge.Y - 10.5, 88, 48) : new(Gauge.X + at - 32.4, Gauge.Y - 9.7, 71, 48);
    /// <summary>The whole product list with its scroll bar.</summary>
    public ShopBox List => new(Cell.X, Cell.Y, Scroll.X + Scroll.Width - Cell.X, RowStep * ShownRows);

    static readonly ShopBox plainTab = new(12, 54.5, 97, 41), woodTab = new(34, 50.6, 141, 55);
    const double PlainMaxThumb = 300;

    static readonly ShopLayout plain = new()
    {
        Centred = (807, 691), Panel = new(0, 0, 807, 743.9), ShortHeight = 691, Bar = new(0, 0, 807, 55),
        Close = new(767, 16, 26, 27),
        Tab = plainTab, TabStep = 98,
        Category = new(14, 100, 137, 31), CategoryStep = 31,
        Usable = (579, 59), Search = new(591, 60, 204, 30), SearchGo = new(768, 63, 24, 25),
        Cell = (154, 99), RowStep = 192, Buy = new(3, 151, 144, 38),
        Scroll = (768, 98, 24, 25, 524), MaxThumb = PlainMaxThumb,
        Gauge = new(19.2, 699, 210, 18), Reset = new(668, 688, 123, 42),
    };

    static readonly ShopLayout wander = new()
    {
        Wood = true, Centred = (1223, 910), Panel = new(0, -116, 1122, 910), ShortHeight = 910, Bar = new(0, -80, 1122, 110),
        Close = new(1057, 14, 40, 40),
        Tab = woodTab, TabStep = 140,
        Category = new(46, 122, 154, 32), CategoryStep = 32,
        Usable = (636, 56), UsableInFront = true, Search = new(660, 56, 204, 30), SearchGo = new(837, 59, 24, 25),
        Cell = (230, 117), RowStep = 193, Buy = new(3, 149, 144, 38),
        Scroll = (848, 112, 22, 22, 542),
        Gauge = new(44, 748, 210, 18), Reset = new(757, 737, 123, 42), Npc = new(879.5, 69, 434, 748),
    };

    static readonly ShopLayout star = new()
    {
        Centred = (836, 772), Panel = new(0, 0, 836, 772), ShortHeight = 772, Bar = new(0, 2, 836, 55),
        Close = new(784, 15, 26, 27),
        Tab = plainTab with { X = 27, Y = 62 }, TabStep = 98,
        Category = new(29, 104, 137, 31), CategoryStep = 31,
        Usable = (586, 60), UsableInFront = true, Search = new(606, 61, 204, 30), SearchGo = new(783, 64, 24, 25),
        Cell = (169, 104), RowStep = 192, Buy = new(3, 151, 144, 38),
        Scroll = (783, 108, 24, 25, 524), MaxThumb = PlainMaxThumb,
        Gauge = new(19.2, 732, 210, 18),
    };

    static readonly ShopLayout pssb = new()
    {
        Wood = true, Centred = (916, 939), Panel = new(0, -144, 916, 939), ShortHeight = 939, Bar = new(0, -80, 915, 110),
        Close = new(847, 12, 40, 40), Guide = new(808, 13, 38, 38),
        Tab = woodTab, TabStep = 140,
        Category = new(46, 122, 154, 32), CategoryStep = 32,
        Usable = (636, 54.2), UsableInFront = true, Search = new(660, 54.2, 204, 30), SearchGo = new(837, 57.2, 24, 25),
        Cell = (230, 117), RowStep = 193, Buy = new(3, 149, 144, 38),
        Scroll = (848, 116, 22, 22, 534),
        Gauge = new(44, 750.9, 210, 18), Reset = new(757, 739.9, 123, 42),
    };

    static readonly ShopLayout gacha = new()
    {
        Wood = true, Centred = (1420, 1164), Panel = new(0, 0, 1420, 988), ShortHeight = 988, OuterHeight = 1150.9, Bar = new(0, 69.6, 1420, 162),
        Close = new(1332, 190, 40, 40),
        Tab = woodTab with { X = 47, Y = 231 }, TabStep = 140,
        Category = new(62, 298, 180, 32), CategoryStep = 32,
        Usable = (1101.8, 296.6), Search = new(1157, 297, 204, 30), SearchGo = new(1334, 300, 24, 25),
        Cell = (720, 342), RowStep = 193, Buy = new(3, 149, 144, 38),
        Scroll = (1338, 337, 22, 22, 542),
        Coins = new(713, 297, 120, 30), Figure = new(265, 305.5, 434, 575.6),
        UnequipAll = new(261, 877, 106, 42), MyEquip = new(367, 877, 106, 42), MainItems = new(547, 877, 156, 42),
    };

    public static ShopLayout Of(ShopForm form) => form switch
    {
        ShopForm.Wander => wander, ShopForm.Star => star, ShopForm.Pssb => pssb, ShopForm.Gacha => gacha, _ => plain,
    };
}
