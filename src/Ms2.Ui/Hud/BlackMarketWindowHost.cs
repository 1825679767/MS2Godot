using System.Globalization;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>
/// The black market drawn by the engine, on the stage of the dialogs (<see cref="NativeWindowHost"/>). What the player does in the
/// window reaches <see cref="BlackMarketDialogController"/> through <see cref="IBlackMarketActions"/>.
/// </summary>
public sealed partial class BlackMarketWindowHost : NativeWindowHost
{
    public readonly BlackMarketWindow Window;
    public readonly MarketFields Fields;
    readonly BlackMarketDialogController controller;

    public BlackMarketWindowHost(BlackMarketDialogController controller) : this(controller, new BlackMarketWindow()) { }

    BlackMarketWindowHost(BlackMarketDialogController controller, BlackMarketWindow window) : base(controller.Movie, window, 1600, 1200)
    {
        this.controller = controller;
        Window = window;
        Fields = new MarketFields(window);
        Window.Actions = controller;
        Window.Opening = Build;
        Window.Hovered = OnHover;
        Window.Translate = Localize;
        Window.ScrollSpeed = () => Host?.Model.EffectiveUiScrollSpeed ?? UiScrollOptions.DefaultStep;
        Window.RoomBelow = () => Entity == null ? double.PositiveInfinity : Player.StageH - Entity.y;
        Window.WindowDrag = StartWindowDrag;
        Window.WindowDrop = StopWindowDrag;
        Window.CloseAsked = () => Send("onCloseDialog");
        Window.FieldPressed = (f, x) => Fields.Press(f, x, Player.ShiftKeyDown);
        Window.FieldDragged = Fields.Drag;
        Window.FieldLetGo = Fields.LetGo;
        Window.Linked = row => Tell("OnSlotShiftClick", row);
        Window.Previewed = row => { if (controller.PreviewHudOn()) Tell("OnRightClick", row); };
        controller.Native = Window;
    }

    /// <summary>Without the window the controller is as after its movie's unload: what it still sends the released host does nothing.</summary>
    public override void Release()
    {
        if (controller.Native == Window) controller.Native = null;
    }

    protected override void Built(AsMovieClip entity)
    {
        Fields.Make(Player, entity);
        for (var f = MarketField.Name; f < MarketField.None; f++)
        {
            var (x, y, _) = BlackMarketWindow.BoxOf(f);
            Fields[f].Place(x + BlackMarketWindow.FieldX, y + BlackMarketWindow.FieldY, BlackMarketWindow.FieldWidth(f), 22);
        }
    }

    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes =>
        (BlackMarketWindow.Width, BlackMarketWindow.Height, BlackMarketWindow.Width, BlackMarketWindow.BarHeight);

    protected override bool BarAt(double x, double y) => Window.HitTest(x, y).Part == MarketSpot.DragBar;

    /// <summary>What costs something is pressed only when it is hit itself.</summary>
    protected override WindowLook? Finds(double x, double y)
    {
        var h = Window.HitTest(x, y);
        double row = Window.WheelRow(x, y);
        switch (h.Part)
        {
            case MarketSpot.None or MarketSpot.Body or MarketSpot.DragBar or MarketSpot.Panel:
                return new(FingerHit.None, FingerSpot.Plain, row);
            case >= MarketSpot.ListUp and <= MarketSpot.ListTrack:
                return new(Window.Enabled(h) ? FingerHit.Target : FingerHit.None, FingerSpot.Handle);
            case MarketSpot.Slot or MarketSpot.SaleSlot:
                return new(Window.HasItem(h) ? FingerHit.Target : FingerHit.None, FingerSpot.Slot, row, Right: h.Part == MarketSpot.SaleSlot);
            case MarketSpot.Row:
                return new(FingerHit.None, FingerSpot.Plain, row);
            case MarketSpot.Button or MarketSpot.Register:
                return new(FingerHit.Risky, FingerSpot.Plain);
            default:
                return new(FingerHit.Target, FingerSpot.Plain, row);
        }
    }

    // ---- an item of the bag on the counter

    protected override bool TakesDrops => true;
    protected override void Dropped(string binding) { if (Window.Page == 1) ((IBlackMarketActions)controller).LayOut(binding); }

    // ---- links, previews and tooltips

    string IdOf(int row) => ((ulong)(row < 0 ? Window.Sale?.Uid ?? 0 : Window.IdAt(row))).ToString(CultureInfo.InvariantCulture);
    void Tell(string what, int row) => controller.GetUserData(what, new object[] { row < 0 ? "ItemGUID" : "MarketSN", IdOf(row) });

    /// <summary>What a part explains itself with, shown or not: a slot's item tooltip as the controller fills it, another part's
    /// text, null for nothing to say.</summary>
    public object TooltipOf(MarketHit hit)
    {
        if (Window.HasItem(hit))
        {
            bool sale = hit.Part == MarketSpot.SaleSlot;
            return controller.GetUserData(sale ? "getRegisterItemTooltip" : "getEquipmentItemTooltip", new object[] { IdOf(sale ? -1 : hit.Index) }) is { Count: > 0 } tip ? tip : null;
        }
        return Window.TooltipText(hit) is { Length: > 0 } text ? text : null;
    }

    void OnHover(MarketHit from, MarketHit to)
    {
        if (!NextTooltip(from == to, 0)) return;
        switch (TooltipOf(to))
        {
            case string text:
                var at = Window.TooltipPlace(to);
                TextTooltip(text, at.X, at.Y, at.Width, at.Height, at.Align);
                break;
            case IDictionary<string, object> tip:
                var (x, y) = BlackMarketWindow.SlotPlace(to);
                Tooltip(Host.ToAs(tip), x, y, BlackMarketWindow.SlotSize, BlackMarketWindow.SlotSize);
                break;
        }
    }
}
