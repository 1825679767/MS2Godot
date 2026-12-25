using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>
/// The quest journal drawn by the engine, on the stage of the dialogs (<see cref="NativeWindowHost"/>). What the window reports
/// reaches <see cref="QuestDialogController"/> as the movie's callbacks do. Beside the window's clip its player holds the search's text
/// field, which keeps the runtime's editing, clipboard and input method.
/// </summary>
public sealed partial class QuestWindowHost : NativeWindowHost
{
    public const double StageWidth = 1600, StageHeight = 1200;
    const string LinkScheme = "event:";

    public readonly QuestWindow Window;
    /// <summary>The search field.</summary>
    public AsTextField Search { get; private set; }
    readonly QuestDialogController controller;

    public QuestWindowHost(QuestDialogController controller) : this(controller, new QuestWindow()) { }

    QuestWindowHost(QuestDialogController controller, QuestWindow window) : base(controller.Movie, window, StageWidth, StageHeight)
    {
        this.controller = controller;
        Window = window;
        Window.Opening = host => { Window.Factions = host.Model.IsFeatureEnabled(Feature.FameContents); return Build(host); };
        Window.Report = (name, args) => Send(name, args);
        // a callback nothing answers (the tracker is not there) is a no, as for the movie
        Window.CanTrack = () => Send("CanAdd") is { } can && Ms2.Avm2.Rt.ToBoolean(can);
        Window.LinkAsked = address => Follow(controller, address);
        Window.SlotMembers = controller.SlotMembers;
        Window.Hovered = OnHover;
        Window.Translate = Localize;
        Window.ScrollSpeed = () => Host?.Model.EffectiveUiScrollSpeed ?? UiScrollOptions.DefaultStep;
        Window.WindowDrag = StartWindowDrag;
        Window.WindowDrop = StopWindowDrag;
        Window.CloseAsked = () => Send("onCloseDialog");
        Window.GuideAsked = controller.OpenGuide;
        Window.SearchTextSet = text => { if (Search != null && Search.text != text) { Search.text = text; Search.setSelection(text.Length, text.Length); } };
        Window.SearchFocus = on => Player.SetFocus(on ? Search : null, null);
        Window.PlainName = controller.QuestName;
        controller.Native = Window;
    }

    protected override void Built(AsMovieClip e)
    {
        const double Margin = 2;   // of a text field around its text
        var f = Search = TextInput(e, "m_inputSearch", 15, QuestWindowState.SearchMaxChars);
        (f.x, f.y) = (QuestWindow.SearchX + QuestWindow.SearchTextX - Margin, QuestWindow.SearchY + QuestWindow.SearchTextY - Margin);
        (f.width, f.height) = (QuestWindow.SearchButtonX - f.x, QuestWindow.SearchHeight - QuestWindow.SearchTextY);
        Listen(f, "change", _ => Window.SearchChanged(f.text));
        Listen(f, "focusIn", _ => Window.SearchFocusChanged(true));
        Listen(f, "focusOut", _ => Window.SearchFocusChanged(false));
    }

    /// <summary>Without the window the controller is as after its movie's unload: what it still sends the released host does nothing.</summary>
    public override void Release()
    {
        if (controller.Native == Window) controller.Native = null;
    }

    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes =>
        (QuestWindow.Width, QuestWindow.Height, QuestWindow.Width, QuestWindow.BarHeight);

    // the indicator options open over the window's right side; they do not reach past it
    protected override bool BarAt(double x, double y) => Window.HitTest(x, y).Part == QuestSpot.DragBar;
    protected override bool LinkAt(double x, double y) => Window.HitTest(x, y).Part == QuestSpot.Link;

    /// <summary>The list goes by its rows, the detail pane by the step of a notch. Giving a quest up is pressed only when it is hit itself.</summary>
    protected override WindowLook? Finds(double x, double y)
    {
        var h = Window.HitTest(x, y);
        double row = Window.WheelRow(x, y);
        switch (h.Part)
        {
            case QuestSpot.None or QuestSpot.Panel or QuestSpot.Body or QuestSpot.DragBar or QuestSpot.Detail:
                return new(FingerHit.None, FingerSpot.Plain, row);
            case >= QuestSpot.ListUp and <= QuestSpot.ListTrack or >= QuestSpot.DetailUp and <= QuestSpot.DetailTrack:
                return new(Window.Enabled(h) ? FingerHit.Target : FingerHit.None, FingerSpot.Handle, Off: !Window.Enabled(h));
            case QuestSpot.Goal or QuestSpot.Reward:
                return new(FingerHit.Target, FingerSpot.Slot, row);
            case QuestSpot.Action when WindowTargets.IsRiskyName(Window.Actions[h.Index].Name):
                return new(FingerHit.Risky, FingerSpot.Plain);
            default:
                return new(FingerHit.Target, FingerSpot.Plain, row);
        }
    }

    /// <summary>A link's address is "event:" and the client's link method with its arguments, split by commas.</summary>
    internal static void Follow(QuestDialogController controller, string address)
    {
        if (!address.StartsWith(LinkScheme, StringComparison.OrdinalIgnoreCase)) return;
        string[] parts = address[LinkScheme.Length..].Split(',');
        controller.GetUserData(parts[0], parts[1..]);
    }

    /// <summary>What a part explains itself with, shown or not: a slot's item tooltip as the controller fills it, another part's
    /// text, null for nothing to say.</summary>
    public object TooltipOf(QuestHit hit)
    {
        if (Window.Binding(hit) is { Length: > 0 } slot) return controller.GetSlotTooltip(slot) is { Count: > 0 } tip ? tip : null;
        return Window.TooltipText(hit) is { Length: > 0 } text ? text : null;
    }

    static bool OnRow(QuestHit h) => h.Part is QuestSpot.Row or QuestSpot.Check;

    void OnHover(QuestHit from, QuestHit to)
    {
        // a row's tooltip stands over all of the row
        if (from != to && OnRow(from) && OnRow(to) && from.Index == to.Index) return;
        if (!NextTooltip(from == to, 0)) return;
        switch (TooltipOf(to))
        {
            case string text:
                var at = Window.TooltipPlace(to);
                TextTooltip(text, at.X, at.Y, at.Width, at.Height, at.Align, at.StayMs);
                break;
            case IDictionary<string, object> tip:
                var (x, y) = Window.SlotPlace(to);
                Tooltip(Host.ToAs(tip), x, y, QuestWindow.SlotSize, QuestWindow.SlotSize);
                break;
        }
    }
}
