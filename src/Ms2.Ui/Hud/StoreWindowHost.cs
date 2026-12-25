using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>
/// The storage window drawn by the engine, on the stage of the dialogs (<see cref="NativeWindowHost"/>): the bank's and the storage
/// cube's. Beside the window's clip its player holds the bank's search text field, which keeps the runtime's editing, clipboard and
/// input method. What the window reports reaches <see cref="StoreDialogController"/> as the movie's callbacks do, so the store's
/// rules and its packets are the same ones.
/// </summary>
public sealed partial class StoreWindowHost : NativeWindowHost
{
    public const double StageWidth = 1680, StageHeight = 1050;
    const uint TextColor = 0xffffff;

    public readonly StoreWindow Window;
    /// <summary>The bank's search field; the cube's window has none.</summary>
    public AsTextField Search { get; private set; }
    /// <summary>The slot whose item is dragged, -1 for none.</summary>
    public int DragSlot => DragBinding == null ? -1 : int.Parse(DragBinding.AsSpan(DragBinding.LastIndexOf('.') + 1));

    readonly StoreDialogController controller;

    public StoreWindowHost(StoreDialogController controller) : this(controller, new StoreWindow()) { }

    StoreWindowHost(StoreDialogController controller, StoreWindow window) : base(controller.Movie, window, StageWidth, StageHeight)
    {
        this.controller = controller;
        Window = window;
        // the window's height is its form's, which it knows when it opens
        Window.Opening = host => { var e = Build(host); Resize(); return e; };
        Window.Report = (name, args) => Send(name, args);
        Window.SlotName = controller.SlotOf;
        Window.SlotMembers = controller.BuildSlotMembers;
        Window.ItemAt = slot => ItemIn(controller.SlotOf(slot));
        Window.Hovered = OnHover;
        Window.Filled = CheckDragged;
        Window.SlotDrag = slot => StartSlotDrag(controller.SlotOf(slot));
        Window.Scroll.ScrollSpeed = Window.List.ScrollSpeed = () => Host?.Model.EffectiveUiScrollSpeed ?? UiScrollOptions.DefaultStep;
        Window.WindowDrag = StartWindowDrag;
        Window.WindowDrop = StopWindowDrag;
        Window.CloseAsked = () => Send("onCloseDialog");
        Window.SearchTextSet = text => { if (Search != null && Search.text != text) Search.text = text; };
        Window.SearchFocus = on => Player.SetFocus(on ? Search : null, null);
        Window.WindowFocus = on => Player.SetFocus(on ? Entity : null, null);
        controller.Native = Window;
    }

    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes =>
        (StoreWindow.Width, Window.Height, StoreWindow.Width, StoreWindow.BarHeight);

    protected override void Built(AsMovieClip e)
    {
        if (!Window.Bank) return;
        var f = Search = Make<AsTextField>("flash.text.TextField");
        f.name = "m_inputSearch";
        f.type = "input";
        f.maxChars = StoreWindow.SearchMaxChars;
        var format = Make<AsTextFormat>("flash.text.TextFormat");
        format.font = "$Font_SD_Neo_1"; format.size = 15; format.color = TextColor; format.align = "left";
        f.defaultTextFormat = format;
        e.addChild(f);
        const double Margin = 2;   // of a text field around its text
        f.x = StoreWindow.SearchX + StoreWindow.SearchTextX - Margin; f.y = StoreWindow.SearchY + StoreWindow.SearchTextY - Margin;
        f.width = StoreWindow.GoX - StoreWindow.SearchX - StoreWindow.SearchTextX; f.height = StoreWindow.SearchHeight - StoreWindow.SearchTextY;
        Listen(f, "change", _ => { Window.SearchChanged(f.text); controller.OnSearchTextChanged(); });
        Listen(f, "focusIn", _ => Window.SearchFocusChanged(true));
        Listen(f, "focusOut", _ => Window.SearchFocusChanged(false));
    }

    protected override bool BarAt(double x, double y) => Window.HitTest(x, y).Part == StorePart.DragBar;

    protected override string SlotAt(double x, double y) =>
        Window.HitTest(x, y) is { Part: StorePart.Slot } h ? controller.SlotOf(h.Index) : null;

    protected override WindowLook? Finds(double x, double y)
    {
        var h = Window.HitTest(x, y);
        double row = Window.Scroll.Last > 0 && y >= Window.SlotY && y < Window.SlotY + Window.SlotsHeight ? StoreWindow.SlotStep : 0;
        switch (h.Part)
        {
            case StorePart.Slot:
                // the right button takes the item out; a double click does nothing here
                return new(FingerHit.Target, FingerSpot.Slot, row, Right: Window.ItemAt(h.Index) != 0);
            case StorePart.Button:
                return new(WindowTargets.IsRiskyName(Window.Buttons[h.Index].Name) ? FingerHit.Risky : FingerHit.Target, FingerSpot.Plain);
            case StorePart.Close or StorePart.Search or StorePart.SearchGo:
                return new(FingerHit.Target, FingerSpot.Plain);
            case StorePart.Candidate:
                return new(FingerHit.Target, FingerSpot.Plain, Window.List.Last > 0 ? StoreWindow.CandidateHeight : 0);
            case StorePart.ScrollUp or StorePart.ScrollDown or StorePart.Thumb or StorePart.Track
                or StorePart.CandidateUp or StorePart.CandidateDown or StorePart.CandidateThumb or StorePart.CandidateTrack or StorePart.Grip:
                // a track with nothing to scroll does nothing, but is no disabled button: what lies beside it still gets the finger, as in the original
                bool on = Window.Enabled(h) && (h.Part != StorePart.Track || Window.Scroll.Last > 0);
                return new(on ? FingerHit.Target : FingerHit.None, FingerSpot.Handle, Off: !Window.Enabled(h));
            default:   // the count of slots too: it only has a tooltip
                return new(FingerHit.None, FingerSpot.Plain, row);
        }
    }

    protected override long ItemIn(string binding) => controller.StoreSlotItem(binding)?.Uid ?? 0;

    /// <summary>The slot an item is dragged to is lit, as in the movie.</summary>
    protected override bool HoversInDrag => true;
    protected override void Dragged(string binding) => Window.SetDragged(binding == null ? -1 : DragSlot);

    void OnHover(StoreHit from, StoreHit to)
    {
        string name = to.Part == StorePart.Slot ? controller.SlotOf(to.Index) : null;
        if (!NextTooltip(from == to, name != null ? ItemIn(name) : 0)) return;
        if (name != null)
        {
            if (Window.LookOf(to.Index) is not { Empty: false } || controller.GetSlotTooltip(name) is not { } tip) return;
            var (x, y) = Window.SlotPlace(Window.ShownOf(to.Index));
            Tooltip(Host.ToAs(tip), x, y, StoreWindow.SlotSize, StoreWindow.SlotSize);
        }
        else if (Window.TextTooltip(to) is var (text, tx, ty, width, height, align))
            TextTooltip(text, tx, ty, width, height, align);
    }

    /// <summary>The closed window's controller may be kept: without the window it holds neither its player nor its view.</summary>
    public override void Release()
    {
        if (controller.Native == Window) controller.Native = null;
    }
}
