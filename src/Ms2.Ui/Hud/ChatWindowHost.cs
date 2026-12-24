using System;
using Ms2.Avm2.Flash;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>
/// A chat window drawn by the engine, on the stage of the dialogs (<see cref="NativeWindowHost"/>). What it reports reaches its
/// <see cref="MessengerController"/> under the names of the movie's callbacks, so tabs, targets, links and packets keep their rules.
/// </summary>
public sealed class ChatWindowHost : NativeWindowHost
{
    public const double StageWidth = 1920, StageHeight = 1200;
    /// <summary>The cursor of a window's resize handle (DelegateMouseCursor's type of a ResizeButton).</summary>
    public const uint ResizeCursor = 6;

    public readonly ChatWindow Window;

    readonly MessengerController controller;
    AsSprite popup;

    public ChatWindowHost(MessengerController controller) : this(controller, new ChatWindow()) { }

    ChatWindowHost(MessengerController controller, ChatWindow window) : base(controller.Movie, window, StageWidth, StageHeight)
    {
        this.controller = controller;
        Window = window;
        Window.Opening = Build;
        Window.Report = (name, args) => Send(name, args);
        Window.Hovered = OnHover;
        Window.WindowDrag = StartWindowDrag;
        Window.WindowDrop = StopWindowDrag;
        Window.Resized = Sized;
        Window.Raised = by => Entity.y -= by * Entity.scaleY;
        Window.Front = () => Send("OnTopMostLayer");
        Window.MouseActive = on => { if (Entity != null) Entity.mouseEnabled = Entity.mouseChildren = on; };
        Window.Shift = () => Player.ShiftKeyDown;
        Window.FromStage = (x, y) => Entity.GlobalToLocal(x, y);
        Window.ToStage = (x, y) => Entity.LocalToGlobal(x, y);
        Window.TabDropped = Attach;
        Window.LinkPressed = Follow;
        Window.LinkShown = link => ChatLinks.Show(controller, link);
        Window.Translate = Localize;
        controller.Native = Window;
    }

    /// <summary>Without the window the controller is as after its movie's unload: what it still sends the released host does nothing.</summary>
    public override void Release()
    {
        if (controller.Native == Window) controller.Native = null;
    }

    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes =>
        (Window.Width, Window.Height, Window.BarRect.W, Window.BarRect.H);

    /// <summary>The movie's window starts this far inside its own corner; nothing of ours may stand outside it, or the window's
    /// measured size and with it its saved place would move.</summary>
    const double Corner = 1;

    protected override (double X, double Y, double BarX, double BarY) Places => (Corner, Corner, Window.BarRect.X, Window.BarRect.Y);

    /// <summary>The emoticon button follows the data's feature list; the movies keep it hidden without a list as well.</summary>
    internal static bool OffersEmoticons(UiHost host) => host.Model.FeatureEnabledByName?.Invoke("ChatEmoticon") ?? false;

    protected override void Built(AsMovieClip entity)
    {
        Window.EmoticonOffered = OffersEmoticons(Host);
        Window.TakeField(new NativeTextField(Player, entity, "m_textInput", 0));
        popup = Box(entity, "m_popup", 1, 1);
        Sized();
    }

    /// <summary>The window's own box, and the box of the list or menu that is open over it. A closed one has no size
    /// and stands at the window's corner: the window's place in its file is measured with everything in it.</summary>
    void Sized()
    {
        Resize();
        if (popup == null) return;
        var p = Window.Popup;
        var open = p.W > 0;
        (popup.x, popup.y, popup.scaleX, popup.scaleY) = open ? (p.X, p.Y, p.W, p.H) : (Corner, Corner, 0, 0);
        popup.visible = open;
    }

    protected override bool BarAt(double x, double y) => Window.HitTest(x, y).Part == ChatPart.Bar;

    protected override WindowLook? Finds(double x, double y)
    {
        var part = Window.HitTest(x, y).Part;
        double row = part is ChatPart.Log or ChatPart.Panel && Window.Log.Scroll.Last > 0 ? Window.LogRect.H / Window.Log.Scroll.ShownRows : 0;
        return part switch
        {
            ChatPart.None or ChatPart.Panel or ChatPart.Bar or ChatPart.Preview => new(FingerHit.None, FingerSpot.Plain, row),
            ChatPart.Log => new(Window.LinkAt(x, y) != null ? FingerHit.Target : FingerHit.None, FingerSpot.Plain, row, Right: true),
            ChatPart.ScrollUp or ChatPart.ScrollDown or ChatPart.ScrollThumb or ChatPart.ScrollTrack or ChatPart.Resize => new(FingerHit.Target, FingerSpot.Handle),
            _ => new(FingerHit.Target, FingerSpot.Plain, Right: part == ChatPart.Tab),
        };
    }

    protected override uint CursorAt(double x, double y) => Window.HitTest(x, y).Part switch
    {
        ChatPart.Bar => CursorDelegate.Move,
        ChatPart.Input => CursorDelegate.Text,
        ChatPart.Resize => ResizeCursor,
        ChatPart.Log when Window.LinkAt(x, y) != null => CursorDelegate.Interact,
        _ => CursorDelegate.Hand,
    };

    protected override void LetGoBeside(double x, double y) => Window.LetGoBeside(x, y);

    /// <summary>A tab let go over the tab bar of another chat window goes there.</summary>
    bool Attach(string tab, double x, double y)
    {
        var (sx, sy) = Entity.LocalToGlobal(x, y);
        foreach (var other in controller.Browser.Windows)
        {
            if (other == controller || other?.Native is not ChatWindow w) continue;
            var (wx, wy) = w.FromStage(sx, sy);
            if (!w.BarRect.Has(wx, wy)) continue;
            Send("eventAttachTab", tab, other.Name);
            return true;
        }
        return false;
    }

    void Follow(string link, bool shift)
    {
        var (x, y) = (Player.MouseX, Player.MouseY);
        if (ChatLinks.Follow(controller, link, x, y) is { } tip) PinTooltip(Host.ToAs(tip), x, y);
    }

    /// <summary>What the tooltip over a part says, null for a part without one.</summary>
    public string TooltipOf(ChatPart part) => part switch
    {
        ChatPart.Subject => Window.TargetsOpen ? null : Window.TargetTooltip,
        ChatPart.Additive => Localize("$s_tooltip_messenger_add_tab"),
        ChatPart.Emotion => Localize("$s_dynamic_open_dialog"),
        ChatPart.Resize => Localize("$s_tooltip_messenger_resize"),
        _ => null,
    };

    void OnHover(ChatHit from, ChatHit to)
    {
        if (!NextTooltip(from == to, 0) || TooltipOf(to.Part) is not { Length: > 0 } text) return;
        var r = to.Part switch
        {
            ChatPart.Additive => Window.AdditiveRect,
            ChatPart.Emotion => Window.EmotionRect,
            ChatPart.Resize => Window.ResizeRect,
            _ => Window.SubjectRect,
        };
        TextTooltip(text, r.X, r.Y, r.W, r.H, 5);
    }
}
