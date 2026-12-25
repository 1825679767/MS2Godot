using Ms2.Avm2.Flash;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>
/// The world map drawn by the engine, on the stage of the dialogs (<see cref="NativeWindowHost"/>). What the window reports reaches
/// <see cref="WorldMapController"/> as the movie's callbacks do. Beside the window's clip its player holds the search's text field,
/// which keeps the runtime's editing, clipboard and input method.
/// </summary>
public sealed partial class WorldMapWindowHost : NativeWindowHost
{
    public const double StageWidth = 1920, StageHeight = 1080;

    public readonly WorldMapWindow Window;
    /// <summary>The search field.</summary>
    public AsTextField Search { get; private set; }
    readonly WorldMapController controller;

    public WorldMapWindowHost(WorldMapController controller) : this(controller, new WorldMapWindow()) { }

    WorldMapWindowHost(WorldMapController controller, WorldMapWindow window) : base(controller.Movie, window, StageWidth, StageHeight)
    {
        this.controller = controller;
        Window = window;
        Window.Opening = Build;
        Window.Report = (name, args) => Send(name, args);
        Window.Translate = Localize;
        Window.Hovered = OnHover;
        Window.WindowDrag = StartWindowDrag;
        Window.WindowDrop = StopWindowDrag;
        Window.CloseAsked = () => Send("onClose");
        Window.LocateAsked = () => controller.LocateMe();
        Window.SearchTextSet = text => { if (Search != null && Search.text != text) { Search.text = text; Search.setSelection(text.Length, text.Length); } };
        Window.SearchFocus = on => { if (on != Window.SearchFocused) Player.SetFocus(on ? Search : null, null); };
        Window.View.DragChanged = on => Host?.Cursor?.TakePart(on);
        Window.Fitted = TakeFit;
        controller.Native = Window;
    }

    /// <summary>The colour of a search that nobody types in.</summary>
    const uint SearchRest = 0xaaaaaa;

    const double SearchLetters = 15;
    double searchGrown = 1;

    void TakeFit()
    {
        if (Entity != null) Entity.scaleX = Entity.scaleY = Window.Fit;
    }

    // what the window is dragged and kept on the stage by
    protected override (double Width, double Height)? OuterSize => (WorldMapWindow.Width * Window.Fit, WorldMapWindow.Height * Window.Fit);

    protected override double PartScale => Window.Fit;

    /// <summary>The letters typed into the search are as much larger as the canvas makes the others.</summary>
    public void GrowSearch(double by)
    {
        if (Search == null || by == searchGrown || Search.defaultTextFormat is not AsTextFormat f) return;
        searchGrown = by;
        f.size = SearchLetters * by;
        Search.defaultTextFormat = f;
        Search.setTextFormat(f);
    }

    protected override void Built(AsMovieClip e)
    {
        TakeFit();
        const double Margin = 2;   // of a text field around its text
        var f = Search = TextInput(e, "m_inputSearch", SearchLetters, WorldMapState.SearchMaxChars);
        (f.x, f.y) = (WorldMapWindow.SearchTextX + 3 - Margin, WorldMapWindow.SearchTextY + 2 - Margin);
        (f.width, f.height) = (WorldMapWindow.SearchTextWidth - 3 + 2 * Margin, WorldMapWindow.SearchHeight - 7);
        f.textColor = SearchRest;
        UiScrollPolicy.ZoomsWhere(e, () => { var (x, y) = At(); return Window.View.Holds(x, y) && Window.HitTest(x, y).Part == WorldMapSpot.Map; });
        Listen(f, "change", _ => Window.SearchChanged(f.text));
        Listen(f, "focusIn", _ => { f.textColor = 0xffffffu; Window.SearchFocusChanged(true); });
        Listen(f, "focusOut", _ => { f.textColor = SearchRest; Window.SearchFocusChanged(false); });
    }

    /// <summary>Without the window the controller is as after its movie's unload: what it still sends the released host does nothing.</summary>
    public override void Release()
    {
        if (controller.Native == Window) controller.Native = null;
    }

    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes =>
        (WorldMapWindow.Width, WorldMapWindow.Height, WorldMapWindow.CloseX, WorldMapWindow.BarHeight);

    protected override bool BarAt(double x, double y) => Window.HitTest(x, y).Part == WorldMapSpot.DragBar;

    /// <summary>A drag on the map is the mouse's, which moves it; the list goes by its rows.</summary>
    protected override WindowLook? Finds(double x, double y)
    {
        var h = Window.HitTest(x, y);
        switch (h.Part)
        {
            case WorldMapSpot.None or WorldMapSpot.Panel or WorldMapSpot.MissionPanel or WorldMapSpot.DragBar or WorldMapSpot.Body:
                return new(FingerHit.None, FingerSpot.Plain);
            case WorldMapSpot.Map:
                return new(h.Index >= 0 ? FingerHit.Target : FingerHit.None, FingerSpot.Plain);
            case WorldMapSpot.ListThumb or WorldMapSpot.ListTrack:
                return new(FingerHit.Target, FingerSpot.Handle);
            case WorldMapSpot.Row or WorldMapSpot.RowButton:
                return new(FingerHit.Target, FingerSpot.Plain, WorldMapWindow.RowHeight);
            case WorldMapSpot.RewardSlot:
                return new(FingerHit.Target, FingerSpot.Slot);
            default:
                return new(Window.Enabled(h) ? FingerHit.Target : FingerHit.None, FingerSpot.Plain);
        }
    }

    readonly BagSlotLook slot = new();
    readonly List<(string, object)> members = new();

    /// <summary>What the slot of the exploration's reward shows, null without one.</summary>
    public BagSlotLook SlotLook()
    {
        if (Window.RewardSlot.Length == 0) return null;
        slot.Read(controller.SlotMembers(Window.RewardSlot, members) && BagSlotLook.Text(members, "iconPath") is { Length: > 0 } ? members : null);
        return slot;
    }

    void OnHover(WorldMapHit from, WorldMapHit to)
    {
        if (!NextTooltip(from == to, 0)) return;
        if (Window.FieldOf(to) is { } f) { FieldTooltip(f, to.Mark); return; }
        var (x, y, width, height) = Window.Box(to);
        if (to.Part == WorldMapSpot.RewardSlot)
        {
            if (controller.GetSlotTooltip(Window.RewardSlot) is { Count: > 0 } tip) Tooltip(Host.ToAs(tip), x, y, width, height);
            return;
        }
        if (Window.TooltipText(to) is not { Length: > 0 } text) return;
        // the original's tooltips stand at what these parts show, which is a little smaller or larger than what takes the mouse
        if (to.Part == WorldMapSpot.Locate) (width, height) = (20, 26);
        else if (to.Part == WorldMapSpot.Tickets) (width, height) = (402, 49);
        var (align, stay) = Window.TooltipSide(to);
        TextTooltip(text, x, y, width, height, align, stay);
    }

    void FieldTooltip(MapField f, MapMark mark)
    {
        IDictionary<string, object> tip = mark == MapMark.Boss ? controller.BossIconTooltip(f.Field) : WorldMapTips.Of(f, mark, Localize);
        if (tip == null) return;
        var at = WorldMapMarks.Place(f, mark);
        var area = mark != MapMark.None ? WorldMapMarks.TipArea(f, mark) : f.Flies ? WorldMapMarks.FlyingArea(f.Type) : (X: 0, Y: 0, f.Width, f.Height);
        double scale = Window.View.Scale;
        var (x, y) = Window.View.WindowPoint(f.X + at.X + area.X, f.Y + at.Y + area.Y);
        Tooltip(Host.ToAs(tip), x, y, area.Width * scale, area.Height * scale);
    }
}
