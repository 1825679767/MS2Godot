using System;
using Ms2.Avm2.Flash;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>
/// A group chat window drawn by the engine, on the stage of the dialogs (<see cref="NativeWindowHost"/>). What it reports reaches its
/// <see cref="GroupMessengerController"/> under the names of the movie's callbacks.
/// </summary>
public sealed class GroupChatWindowHost : NativeWindowHost
{
    public readonly GroupChatWindow Window;

    readonly GroupMessengerController controller;

    public GroupChatWindowHost(GroupMessengerController controller) : this(controller, new GroupChatWindow()) { }

    GroupChatWindowHost(GroupMessengerController controller, GroupChatWindow window)
        : base(controller.Movie, window, ChatWindowHost.StageWidth, ChatWindowHost.StageHeight)
    {
        this.controller = controller;
        Window = window;
        Window.Opening = Build;
        Window.Report = (name, args) => Send(name, args);
        Window.Hovered = OnHover;
        Window.WindowDrag = StartWindowDrag;
        Window.WindowDrop = StopWindowDrag;
        Window.Resized = Sized;
        Window.Translate = Localize;
        Window.Front = () => Send("OnTopMostLayer");
        Window.Shift = () => Player.ShiftKeyDown;
        Window.ToStage = (x, y) => Entity.LocalToGlobal(x, y);
        Window.LinkPressed = Follow;
        Window.LinkShown = link => ChatLinks.Show(controller, link);
        controller.Native = Window;
    }

    /// <summary>Without the window the controller is as after its movie's unload: what it still sends the released host does nothing.</summary>
    public override void Release()
    {
        if (controller.Native == Window) controller.Native = null;
    }

    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes =>
        (Window.Width, Window.Height, Window.BarRect.W, Window.BarRect.H);

    protected override (double X, double Y, double BarX, double BarY) Places => (0, 0, 0, 0);

    protected override void Built(AsMovieClip entity)
    {
        Window.EmoticonOffered = ChatWindowHost.OffersEmoticons(Host);
        Window.TakeField(new NativeTextField(Player, entity, "m_textInput", 0));
        Sized();
    }

    /// <summary>A minimized window stays loaded and out of sight, as the movie's does.</summary>
    void Sized()
    {
        Resize();
        if (Entity != null) Entity.visible = Window.Shown;
    }

    protected override bool BarAt(double x, double y) => Window.HitTest(x, y).Part == GroupPart.Bar;

    protected override WindowLook? Finds(double x, double y)
    {
        var part = Window.HitTest(x, y).Part;
        double row = part switch
        {
            GroupPart.Log when Window.Log.Scroll.Last > 0 => Window.LogRect.H / Window.Log.Scroll.ShownRows,
            GroupPart.Member when Window.MemberScroll.Last > 0 => GroupChatWindow.RowStep,
            _ => 0,
        };
        return part switch
        {
            GroupPart.None or GroupPart.Panel or GroupPart.Bar or GroupPart.Preview => new(FingerHit.None, FingerSpot.Plain),
            GroupPart.Log => new(Window.LinkAt(x, y) != null ? FingerHit.Target : FingerHit.None, FingerSpot.Plain, row),
            GroupPart.ScrollThumb or GroupPart.ScrollTrack or GroupPart.MemberThumb or GroupPart.MemberTrack or GroupPart.Resize => new(FingerHit.Target, FingerSpot.Handle),
            _ => new(FingerHit.Target, FingerSpot.Plain, row, Right: part == GroupPart.Member),
        };
    }

    protected override uint CursorAt(double x, double y) => Window.HitTest(x, y).Part switch
    {
        GroupPart.Bar => CursorDelegate.Move,
        GroupPart.Input => CursorDelegate.Text,
        GroupPart.Resize => ChatWindowHost.ResizeCursor,
        GroupPart.Log when Window.LinkAt(x, y) != null => CursorDelegate.Interact,
        _ => CursorDelegate.Hand,
    };

    void Follow(string link)
    {
        var (x, y) = (Player.MouseX, Player.MouseY);
        if (ChatLinks.Follow(controller, link, x, y) is { } tip) PinTooltip(Host.ToAs(tip), x, y);
    }

    /// <summary>What the tooltip over a part says, null for a part without one.</summary>
    public string TooltipOf(GroupPart part) => part switch
    {
        GroupPart.Close => Localize("$s_groupmessenger_exit"),
        GroupPart.List => Localize("$s_groupmessenger_show_userlist"),
        GroupPart.Minimize => Localize("$s_groupmessenger_minimize"),
        GroupPart.Config => Localize("$s_groupmessenger_config"),
        _ => null,
    };

    void OnHover(GroupHit from, GroupHit to)
    {
        if (!NextTooltip(from == to, 0) || TooltipOf(to.Part) is not { Length: > 0 } text) return;
        var r = to.Part switch
        {
            GroupPart.Close => Window.CloseRect,
            GroupPart.List => Window.ListButtonRect,
            GroupPart.Minimize => Window.MinimizeRect,
            _ => Window.ConfigRect,
        };
        TextTooltip(text, r.X, r.Y, r.W, r.H, 1);
    }
}
