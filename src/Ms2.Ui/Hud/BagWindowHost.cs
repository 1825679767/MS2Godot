using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>
/// The bag window drawn by the engine, on the stage of the dialogs (<see cref="NativeWindowHost"/>). Beside the window's clip its
/// player holds the search text field, which keeps the runtime's editing, clipboard and input method. What the window reports
/// reaches <see cref="InventoryController"/> as the movie's callbacks do, so the bag's rules and its packets are the same ones.
/// </summary>
public sealed partial class BagWindowHost : NativeWindowHost
{
    public const double StageWidth = 1680, StageHeight = 768;
    const uint TextColor = 0xffffff;

    public readonly BagWindow Window;
    public AsTextField Search { get; private set; }
    /// <summary>The slot whose item is dragged, -1 for none.</summary>
    public int DragSlot => DragBinding == null ? -1 : SlotOf(DragBinding);

    readonly InventoryController controller;

    public BagWindowHost(InventoryController controller) : this(controller, new BagWindow()) { }

    BagWindowHost(InventoryController controller, BagWindow window) : base(controller.Movie, window, StageWidth, StageHeight)
    {
        this.controller = controller;
        Window = window;
        Window.Opening = Build;
        Window.Report = (name, args) => Send(name, args);
        Window.TabSelected = controller.SelectTabButton;
        Window.SlotMembers = (slot, list) => controller.BuildSlotMembers(slot, true, list);
        Window.ItemAt = controller.ShownUidAt;
        Window.Hovered = OnHover;
        Window.Filled = CheckDragged;
        Window.Translate = Localize;
        Window.SlotDrag = slot => StartSlotDrag(InventoryController.SlotName(slot));
        Window.ScrollSpeed = () => Host?.Model.EffectiveUiScrollSpeed ?? UiScrollOptions.DefaultStep;
        Window.WindowDrag = StartWindowDrag;
        Window.WindowDrop = StopWindowDrag;
        Window.CloseAsked = () => Send("onCloseDialog");
        Window.SearchFocus = on => Player.SetFocus(on ? Search : null, null);
        Window.WindowFocus = on => Player.SetFocus(on ? Entity : null, null);
        Window.SearchTextSet = text => { if (Search.text != text) Search.text = text; };
        controller.Native = Window;
    }

    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes =>
        (BagWindow.Width, BagWindow.Height, BagWindow.BarWidth, BagWindow.BarHeight);

    protected override void Built(AsMovieClip e)
    {
        var f = Search = Make<AsTextField>("flash.text.TextField");
        f.name = "m_inputSearch";
        f.type = "input";
        f.maxChars = BagWindow.SearchMaxChars;
        var format = Make<AsTextFormat>("flash.text.TextFormat");
        format.font = "$Font_SD_Neo_1"; format.size = 15; format.color = TextColor; format.align = "left";
        f.defaultTextFormat = format;
        e.addChild(f);
        const double Margin = 2;   // of a text field around its text
        f.x = BagWindow.SearchX + BagWindow.SearchTextX - Margin; f.y = BagWindow.SearchY + BagWindow.SearchTextY - Margin;
        f.width = BagWindow.SearchWidth - 2 * BagWindow.SearchTextX; f.height = BagWindow.SearchHeight - BagWindow.SearchTextY;
        Listen(f, "change", _ => { Window.SearchChanged(f.text); controller.OnSearchTextChanged(); });
        Listen(f, "focusIn", _ => Window.SearchFocusChanged(true));
        Listen(f, "focusOut", _ => Window.SearchFocusChanged(false));
    }

    protected override bool BarAt(double x, double y) => Window.HitTest(x, y).Part == BagPart.DragBar;

    protected override string SlotAt(double x, double y) =>
        Window.HitTest(x, y) is { Part: BagPart.Slot } h ? InventoryController.SlotName(h.Index) : null;

    /// <summary>The wheel moves the bag by a row of slots.</summary>
    protected override WindowLook? Finds(double x, double y)
    {
        var h = Window.HitTest(x, y);
        double row = Window.LastRow > 0 && y >= Window.SlotTop && y < Window.SlotTop + BagWindow.ShownRows * BagWindow.SlotStep ? BagWindow.SlotStep : 0;
        switch (h.Part)
        {
            case BagPart.Slot:
                bool item = Window.ItemAt(h.Index) != 0;
                return new(FingerHit.Target, FingerSpot.Slot, row, item, item);
            case BagPart.Button:
                var b = Window.Buttons[h.Index];
                return new(!b.Enabled ? FingerHit.None : WindowTargets.IsRiskyName(b.Name) ? FingerHit.Risky : FingerHit.Target, FingerSpot.Plain, Off: !b.Enabled);
            case BagPart.Close or BagPart.Tab or BagPart.Search or BagPart.SearchGo or BagPart.Count:
                return new(FingerHit.Target, FingerSpot.Plain);
            case BagPart.Candidate:
                return new(FingerHit.Target, FingerSpot.Plain, BagWindow.CandidateHeight);
            case BagPart.ScrollUp or BagPart.ScrollDown or BagPart.Thumb or BagPart.Track or BagPart.CandidateUp or BagPart.CandidateDown or BagPart.CandidateThumb or BagPart.CandidateTrack:
                return new(FingerHit.Target, FingerSpot.Handle);
            default:
                return new(FingerHit.None, FingerSpot.Plain, row);
        }
    }

    protected override long ItemIn(string binding) => controller.FindSlotItem(binding)?.Uid ?? 0;

    /// <summary>The slot an item is dragged to is lit, as in the movie.</summary>
    protected override bool HoversInDrag => true;
    protected override void Dragged(string binding) => Window.SetDragged(binding == null ? -1 : SlotOf(binding));
    static int SlotOf(string binding) => int.Parse(binding.AsSpan(InventoryController.BagName.Length + 1));

    void OnHover(BagHit from, BagHit to)
    {
        long uid = to.Part == BagPart.Slot ? ItemIn(InventoryController.SlotName(to.Index)) : 0;
        if (!NextTooltip(from == to, uid)) return;
        if (to.Part == BagPart.Slot)
        {
            if (Window.LookOf(to.Index) is not { Empty: false } || controller.GetSlotTooltip(InventoryController.SlotName(to.Index)) is not { } tip) return;
            var (x, y) = Window.SlotPlace(to.Index - Window.FirstRow * BagWindow.Columns);
            Tooltip(Host.ToAs(tip), x, y, BagWindow.SlotSize, BagWindow.SlotSize);
        }
        else if (Window.TextTooltip(to) is var (text, x, y, width, height, align))
            TextTooltip(text, x, y, width, height, align);
    }

    /// <summary>The closed bag's controller is kept (it answers its last tab), and held this window, its player and its view with
    /// it. Without the window it is as after its movie's unload: what it still sends the released host does nothing.</summary>
    public override void Release()
    {
        if (controller.Native == Window) controller.Native = null;
    }
}
