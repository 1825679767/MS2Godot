using Ms2.Avm2.Flash;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>The small friend window drawn by the engine (<see cref="NativeWindowHost"/>), over <see cref="CommunityQueryController"/>.</summary>
public sealed class CommunityQueryWindowHost : NativeWindowHost
{
    public readonly CommunityQueryWindow Window;

    readonly CommunityQueryController controller;

    public CommunityQueryWindowHost(CommunityQueryController controller, bool homeBlocks) : this(controller, new CommunityQueryWindow(homeBlocks)) { }

    CommunityQueryWindowHost(CommunityQueryController controller, CommunityQueryWindow window)
        : base(controller.Movie, window, ChatWindowHost.StageWidth, ChatWindowHost.StageHeight)
    {
        this.controller = controller;
        Window = window;
        window.Model.Report = (name, args) => Send(name, args);
        window.Model.Opening = Build;
        window.WindowDrag = StartWindowDrag;
        window.WindowDrop = StopWindowDrag;
        window.Shift = () => Player.ShiftKeyDown;
        controller.Native = window.Model;
    }

    public override void Release()
    {
        if (controller.Native == Window.Model) controller.Native = null;
    }

    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes =>
        (CommunityQueryWindow.Panel.W, CommunityQueryWindow.Panel.H, CommunityQueryWindow.Bar.W, CommunityQueryWindow.Bar.H);

    protected override (double X, double Y, double BarX, double BarY) Places =>
        (CommunityQueryWindow.Panel.X, CommunityQueryWindow.Panel.Y, CommunityQueryWindow.Bar.X, CommunityQueryWindow.Bar.Y);

    protected override void Built(AsMovieClip entity)
    {
        NativeTextField Line(string name, ChatRect box)
        {
            var field = new NativeTextField(Player, entity, name, 0);
            var r = CommunityQueryWindow.LineOf(box);
            field.Place(r.X, r.Y, r.W, r.H);
            return field;
        }
        Window.Model.TakeFields(Line("m_inputID", CommunityQueryWindow.NameBox), Line("m_inputMemo", CommunityQueryWindow.MemoBox));
    }

    protected override bool BarAt(double x, double y) => Window.HitTest(x, y) == CommunityQueryPart.Bar;

    protected override WindowLook? Finds(double x, double y) => Window.HitTest(x, y) switch
    {
        CommunityQueryPart.None or CommunityQueryPart.Panel or CommunityQueryPart.Bar => new(FingerHit.None, FingerSpot.Plain, 0),
        _ => new(FingerHit.Target, FingerSpot.Plain, 0),
    };

    protected override uint CursorAt(double x, double y) => Window.HitTest(x, y) switch
    {
        CommunityQueryPart.Bar => CursorDelegate.Move,
        CommunityQueryPart.Memo => CursorDelegate.Text,
        CommunityQueryPart.Name when Window.Model.NameTyped => CursorDelegate.Text,
        _ => CursorDelegate.Hand,
    };
}
