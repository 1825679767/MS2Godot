using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Ui.Hud;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Shop;

/// <summary>
/// Puts <see cref="ShopWindow"/> on a dialog's stage in place of the shop's movie: the boxes the mouse meets, the search field, the
/// tooltips and the calls of <see cref="ShopController"/>.
/// </summary>
public sealed partial class ShopWindowHost : NativeWindowHost
{
    internal const double StageWidth = 1680, StageHeight = 1050;
    const double TextX = 7, TextY = 6;

    readonly ShopController controller;
    AsSprite npc;

    public ShopWindow Window { get; }
    /// <summary>The search field's text, which the player's text layer draws.</summary>
    public AsTextField Search { get; private set; }

    public ShopWindowHost(ShopController controller) : this(controller, new ShopWindow()) { }

    ShopWindowHost(ShopController controller, ShopWindow window) : base(controller.Movie, window, StageWidth, StageHeight)
    {
        this.controller = controller;
        Window = window;
        Window.Opening = (host, form) =>
        {
            var e = Build(host);
            Fit();
            return e;
        };
        Window.Resized = Resize;
        Window.Report = (name, args) => Send(name, Array.ConvertAll(args, Shape));
        Window.Hovered = OnHover;
        Window.ScrollSpeed = () => Host?.Model.EffectiveUiScrollSpeed ?? UiScrollOptions.DefaultStep;
        Window.WindowDrag = StartWindowDrag;
        Window.WindowDrop = StopWindowDrag;
        Window.CloseAsked = () => Send("onCloseDialog");
        Window.GuideAsked = controller.OpenGuide;
        Window.SearchFocus = on => Player.SetFocus(on ? Search : null, null);
        Window.SearchTextSet = text => { if (Search != null && Search.text != text) Search.text = text; };
        controller.Native = Window;
    }

    // the controller asks a product or a worn item by name, as it asks the movie's rows
    object Shape(object arg) => arg switch
    {
        ShopRow row => RowObject(row),
        ShopWorn item => Host.Obj(item.Members.ToArray()),
        _ => arg,
    };
    AsObject RowObject(ShopRow row) => Host.Obj(("serialID", row.Serial), ("itemID", row.ItemId), ("productType", row.Kind));

    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes =>
        (Window.Layout.Panel.Width, Window.PanelHeight, Window.Layout.Bar.Width, Window.Layout.Bar.Height);
    protected override (double X, double Y, double BarX, double BarY) Places =>
        (Window.Layout.Panel.X, Window.Layout.Panel.Y, Window.Layout.Bar.X, Window.Layout.Bar.Y);

    protected override (double Width, double Height)? OuterSize => (Window.Layout.Centred.Width, Window.Layout.OuterHeight ?? Window.PanelHeight);

    protected override bool BarAt(double x, double y) => Window.HitTest(x, y).Part == ShopPart.DragBar;

    protected override WindowLook? Finds(double x, double y)
    {
        var h = Window.HitTest(x, y);
        var l = Window.Layout;
        double row = Window.Enabled && Window.Scroll.Last > 0 && l.List.Has(x, y) ? l.RowStep : 0;
        // the right button buys, or in the capsule shop tries on, anywhere on a product
        bool right = Window.RowAt(h) is { } product && !ShopWindow.ShowsOnly(product);
        switch (h.Part)
        {
            case ShopPart.Cell or ShopPart.Preview:
                return new(FingerHit.Target, FingerSpot.Plain, row, Right: right);
            case ShopPart.Buy:
                return new(FingerHit.Risky, FingerSpot.Plain, row, Right: right);
            case ShopPart.Reset:   // new products cost something
                return new(FingerHit.Risky, FingerSpot.Plain);
            case ShopPart.Close or ShopPart.Guide or ShopPart.Tab or ShopPart.Category or ShopPart.Usable or ShopPart.Search or ShopPart.SearchGo
                or ShopPart.Pose or ShopPart.UnequipAll or ShopPart.MyEquip or ShopPart.MainItems or ShopPart.WornDelete:
                return new(FingerHit.Target, FingerSpot.Plain);
            case ShopPart.ScrollUp or ShopPart.ScrollDown or ShopPart.Thumb or ShopPart.Track:
                return new(Window.Answers(h) ? FingerHit.Target : FingerHit.None, FingerSpot.Handle, Off: !Window.Answers(h));
            case ShopPart.Figure:
                return new(FingerHit.None, FingerSpot.Turn);
            default:
                return new(FingerHit.None, FingerSpot.Plain, row);
        }
    }

    /// <summary>An item let go anywhere on the shop is sold.</summary>
    protected override bool TakesDrops => true;
    protected override void Dropped(string binding) => Window.Sell(binding);

    protected override void Built(AsMovieClip e)
    {
        npc = Box(e, "m_npc", 1, 1);
        var f = Search = Make<AsTextField>("flash.text.TextField");
        f.name = "m_inputSearch";
        f.type = "input";
        f.maxChars = ShopWindow.SearchMaxChars;
        var format = Make<AsTextFormat>("flash.text.TextFormat");
        format.font = "$Font_SD_Neo_1";
        format.size = 15;
        format.color = 0xffffff;
        format.align = "left";
        f.defaultTextFormat = format;
        e.addChild(f);
        Listen(f, "change", _ => Window.SearchChanged(f.text));
        Listen(f, "focusIn", _ => Window.SearchFocusChanged(true));
        Listen(f, "focusOut", _ => Window.SearchFocusChanged(false));
    }

    // the boxes and the field stand where the opened form has them
    void Fit()
    {
        Resize();
        var l = Window.Layout;
        npc.visible = l.Npc.Width > 0;
        (npc.x, npc.y, npc.width, npc.height) = (l.Npc.X, l.Npc.Y, Math.Max(1, l.Npc.Width), Math.Max(1, l.Npc.Height));
        (Search.x, Search.y) = (l.Search.X + TextX - 2, l.Search.Y + TextY - 2);
        (Search.width, Search.height) = (l.SearchGo.X - l.Search.X - TextX, l.Search.Height - TextY);
    }

    // ---- the tooltips

    static bool Same(ShopHit a, ShopHit b) => a == b || a.Part is ShopPart.Cell or ShopPart.Buy && b.Part is ShopPart.Cell or ShopPart.Buy && a.Index == b.Index;

    void OnHover(ShopHit from, ShopHit to)
    {
        if (from != to && Same(from, to)) return;   // a product and its price button show one tooltip
        if (from.Part is ShopPart.Worn or ShopPart.WornDelete && from != to && from.Index == to.Index && to.Part is ShopPart.Worn or ShopPart.WornDelete) return;
        long uid = to.OnProduct ? (long)Window.Rows[to.Index].Kind << 32 | (uint)Window.Rows[to.Index].Serial : 0;
        if (!NextTooltip(from == to, uid)) return;
        var tip = TooltipOf(to);
        if (tip == null) return;
        var at = PlaceOf(to);
        if (tip is string text) TextTooltip(text, at.X, at.Y, at.Width, at.Height, to.Part == ShopPart.Search ? 4 : 5);
        else Tooltip(Host.ToAs(tip), at.X, at.Y, at.Width, at.Height);
    }

    /// <summary>What a part's tooltip tells: a plain text, the controller's tooltip data (an item's), or null for none.</summary>
    public object TooltipOf(ShopHit part) => part.Part switch
    {
        ShopPart.Cell or ShopPart.Buy => Window.RowAt(part) is { } row && !ShopWindow.ShowsOnly(row) ? Ask("", RowObject(row)) : null,
        ShopPart.Preview => Text("$s_meratmarket_tooltip_btn_preview"),
        ShopPart.Tab => part.Index < Window.Tabs.Count ? Text(Window.Tabs[part.Index].Tooltip) : null,
        ShopPart.Usable => Text("$s_tooltip_shop_showenable"),
        ShopPart.Search => Text("$s_tooltip_shop_input_search"),
        ShopPart.UnequipAll => Text("$s_meratmarket_tooltip_btn_unequip_all"),
        ShopPart.MyEquip => Text("$s_meratmarket_tooltip_btn_show_myequip"),
        ShopPart.Reset => Ask("m_resetListButton"),
        ShopPart.Truck => Ask("m_resetAni"),
        ShopPart.Coins => Ask("m_coinInfo"),
        ShopPart.Worn or ShopPart.WornDelete => part.Index < Window.Worn.Count ? Window.Worn[part.Index].Tooltip?.Invoke() : null,
        _ => null,
    };

    // where the part's tooltip stands
    ShopBox PlaceOf(ShopHit part)
    {
        var l = Window.Layout;
        switch (part.Part)
        {
            case ShopPart.Cell or ShopPart.Buy: return l.CellAt(part.Index - Window.FirstCell);
            case ShopPart.Preview:
                var cell = l.CellAt(part.Index - Window.FirstCell);
                var button = l.CellButton(Window.RowAt(part) is { } row && ShopWindow.ShowsOnly(row));
                return button with { X = cell.X + button.X, Y = cell.Y + button.Y };
            case ShopPart.Tab: return l.TabAt(part.Index) with { Y = l.Tab.Y + l.TabTipDrop };
            case ShopPart.Usable: return Window.UsableBox with { Y = Window.UsableBox.Y + ShopLayout.UsableTipDrop };
            case ShopPart.Search: return l.Search;
            case ShopPart.UnequipAll: return l.UnequipAll;
            case ShopPart.MyEquip: return l.MyEquip;
            case ShopPart.Reset: return l.Reset;
            case ShopPart.Truck: return l.TruckAt(Window.GaugeAt);
            case ShopPart.Coins: return l.Coins with { Height = ShopLayout.CoinsTipHeight };
            default: return ShopLayout.Worn(part.Index);
        }
    }

    string Text(string key) => string.IsNullOrEmpty(key) ? null : Localize(key);
    object Ask(string name, AsObject row = null) => controller.GetTooltip(new object[] { name, row });

    public override void Release()
    {
        if (controller.Native == Window) controller.Native = null;
    }
}
