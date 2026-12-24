using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>
/// The friends window drawn by the engine, on the stage of the dialogs (<see cref="NativeWindowHost"/>). What it reports reaches its
/// <see cref="CommunityController"/> under the names of the movie's callbacks.
/// </summary>
public sealed class CommunityWindowHost : NativeWindowHost
{
    public readonly CommunityWindow Window;

    readonly CommunityController controller;

    /// <param name="homeTab">The client's data have the tab of the players blocked from the house.</param>
    public CommunityWindowHost(CommunityController controller, bool homeTab) : this(controller, new CommunityWindow(homeTab)) { }

    CommunityWindowHost(CommunityController controller, CommunityWindow window)
        : base(controller.Movie, window, ChatWindowHost.StageWidth, ChatWindowHost.StageHeight)
    {
        this.controller = controller;
        Window = window;
        Connect(window.Model, controller, (name, args) => Send(name, args));
        window.Model.Opening = Build;
        window.WindowDrag = StartWindowDrag;
        window.WindowDrop = StopWindowDrag;
        window.CloseAsked = () => Send("onCloseDialog");
        window.Shift = () => Player.ShiftKeyDown;
        window.ScrollSpeed = () => Host?.Model.EffectiveUiScrollSpeed ?? UiScrollOptions.DefaultStep;
        window.Hovered = OnHover;
        window.ToStage = (x, y) => Entity.LocalToGlobal(x, y);
        controller.Native = window.Model;
    }

    /// <summary>What a drawn friends window of either kind asks of the controller.</summary>
    public static void Connect(CommunityModel model, CommunityController controller, Action<string, object[]> send)
    {
        model.Report = send;
        model.TrophiesOf = id => controller.GetUserData("getTrophyTooltip", [id]) is { } t
            ? (Rt.ToInt32(t["combat"]), Rt.ToInt32(t["adventure"]), Rt.ToInt32(t["life"]))
            : null;
    }

    /// <summary>Without the window the controller is as after its movie's unload: what it still sends the released host does nothing.</summary>
    public override void Release()
    {
        if (controller.Native == Window.Model) controller.Native = null;
    }

    void OnHover(CommunityHit from, CommunityHit to)
    {
        if (!NextTooltip(from == to, 0)) return;
        if (Window.TooltipOf(to) is var (key, at, align)) TextTooltip(Localize(key), at.X, at.Y, at.W, at.H, align);
    }

    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes =>
        (Window.Width, CommunityWindow.Height, Window.Bar.W, Window.Bar.H);

    /// <summary>What the original's window counts as its size: with the shade of its frame.</summary>
    protected override (double Width, double Height)? OuterSize => Window.Outer;

    protected override (double X, double Y, double BarX, double BarY) Places => (0, 0, 0, 0);

    protected override void Built(AsMovieClip entity) => Window.TakeField(new NativeTextField(Player, entity, "m_inputMemo", 0));

    protected override bool BarAt(double x, double y) => Window.HitTest(x, y).Part == CommunityPart.Bar;

    protected override WindowLook? Finds(double x, double y)
    {
        var part = Window.HitTest(x, y).Part;
        double row = Window.List.Has(x, y) && Window.Scroll.Last > 0 ? CommunityWindow.RowStep : 0;
        return part switch
        {
            CommunityPart.None or CommunityPart.Panel or CommunityPart.Bar => new(FingerHit.None, FingerSpot.Plain, row),
            CommunityPart.ScrollThumb or CommunityPart.ScrollTrack => new(FingerHit.Target, FingerSpot.Handle),
            _ => new(FingerHit.Target, FingerSpot.Plain, row, Right: part is CommunityPart.Row or CommunityPart.Party or CommunityPart.Friend),
        };
    }

    protected override uint CursorAt(double x, double y) => Window.HitTest(x, y).Part switch
    {
        CommunityPart.Bar => CursorDelegate.Move,
        CommunityPart.Input or CommunityPart.Memo => CursorDelegate.Text,
        _ => CursorDelegate.Hand,
    };
}
