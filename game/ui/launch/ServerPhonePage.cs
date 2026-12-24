using Godot;
using Ms2.Ui.Launch;
using Ms2.Ui.Phone;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Ui.Launch;

/// <summary>The server list as a page over the whole screen of a phone (<see cref="ServerPhoneWindow"/>).</summary>
sealed partial class ServerPhonePage : ServerPage
{
    /// <summary>The window has no movie and no stage of the client under it: the page brings it the finger.</summary>
    sealed class Host(ServerPhoneWindow window) : PhoneWindowHost(ServerCanvas.Movie, window, 1, 1)
    {
        public override void Release() { }
    }

    sealed partial class Drawing(Host host, UiAssets assets, PhoneSet set, Action<string> missing) : PhoneCanvas(ServerCanvas.Movie, host, assets, set.Art, set.Ink, _ => null, missing);

    readonly UiAssets assets;
    readonly PhoneSet set;
    internal ServerPhoneWindow Window { get; }
    internal PhoneSet Look => set;
    internal ServerFields Fields { get; }
    readonly Drawing canvas;

    public ServerPhonePage(ServerBrowser servers, UiAssets assets, PhoneSet set, Action<string> missing) : base(servers)
    {
        (this.assets, this.set) = (assets, set);
        Name = "ServerPhonePage";
        MouseFilter = MouseFilterEnum.Stop;
        Window = new ServerPhoneWindow(servers, set.Kit());
        canvas = new Drawing(new Host(Window), assets, set, missing) { Name = "ServerPhoneCanvas" };
        Fields = new ServerFields(this, servers, assets, Colors.White, PhoneArt.Rgb(PhoneKit.InField), _ => Window.Unfocus());
    }

    public override void _Ready()
    {
        AddChild(canvas);
        MoveChild(canvas, 0);
        Window.FieldsChanged = FollowFields;
        Window.FieldWanted = n => { Fields.Focus(n); FrontEndPadLayer.AskKeyboard(); };     // the frame of a field is wider than its line
        FollowFields();
    }

    // a drawn dialog tells its fields' places, while it is laid out
    void FollowFields()
    {
        if (Servers.HasFields && Window.NameField.Empty) return;     // told again when it is laid out
        bool open = Servers.HasFields && !Fields.Edits[0].Visible;
        Fields.Follow();
        if (!Servers.HasFields) return;
        int size = set.Metrics.Text(48);
        var font = assets.FontFor("$Font_SD_Neo_1", false, 0, UiAssets.HalfSubpixel(size));
        Fields.Place(0, PhonePainter.R(Window.NameField), font, size, 2 * set.Metrics.TextMargin);
        Fields.Place(1, PhonePainter.R(Window.AddressField), font, size, 2 * set.Metrics.TextMargin);
        if (open && !Servers.AtFiles) Fields.Focus(0);
    }

    internal override void StreamingChanged() => FollowFields();

    public override void _GuiInput(InputEvent e)
    {
        if (e is not InputEventMouse mouse) return;
        var at = mouse.Position;
        switch (e)
        {
            case InputEventMouseMotion: Window.MouseMove(at.X, at.Y); break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } b:
                if (b.Pressed) { Fields.Release(); Window.Unfocus(); Window.MouseDown(at.X, at.Y); } else Window.MouseUp(at.X, at.Y, false);
                break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } b:
                Window.Wheel(at.X, at.Y, b.ButtonIndex == MouseButton.WheelUp ? 1 : -1);
                break;
            default: return;
        }
        if (Window.Counting) Window.Wake();
        if (IsInsideTree()) AcceptEvent();
    }

    internal override string FocusName => Window.Focus;

    internal override bool Pressed(InputEventKey k)
    {
        bool typing = Fields.Typing;
        switch (k.Keycode)
        {
            case Key.Tab or Key.Down when typing:
                if (Fields.Edits[0].HasFocus()) Fields.Focus(1); else { Fields.Release(); Window.Arrow(0, 1); }
                return true;
            case Key.Up when typing: Fields.Focus(0); return true;
            case Key.Enter or Key.KpEnter when typing:
                if (k.Echo) return true;
                if (Fields.Edits[0].HasFocus()) Fields.Focus(1); else Servers.Yes();      // with an error the keys stay in the field
                return true;
            case Key.Tab: Window.Arrow(1, 0); return true;
            case Key.Up: Window.Arrow(0, -1); return true;
            case Key.Down: Window.Arrow(0, 1); return true;
            case Key.Left when !typing: Window.Arrow(-1, 0); return true;
            case Key.Right when !typing: Window.Arrow(1, 0); return true;
            case Key.Enter or Key.KpEnter: if (!k.Echo) Window.Enter(); return true;
            case Key.Escape: if (!k.Echo) Servers.Back(); return true;
            default: return false;
        }
    }
}
