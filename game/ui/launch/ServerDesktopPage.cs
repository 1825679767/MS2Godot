using Godot;
using Ms2.Ui.Launch;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Ui.Launch;

/// <summary>The server list as a window of the client's art in the middle of the screen, for a mouse, the keys and a pad.</summary>
sealed partial class ServerDesktopPage : ServerPage
{
    /// <summary>The heights between which the window keeps its size in pixels; on lower and higher screens it goes with them.</summary>
    const float SmallHeight = 860, LargeHeight = 1080;
    /// <summary>What the window needs beside and over it, in its own units: a corner button at its left, and an edge.</summary>
    const float Beside = (float)(ServerWindow.CornerWidth + 2 * ServerWindow.CornerSide), Edge = 8;

    internal ServerWindow Window { get; }
    internal ServerCanvas Canvas { get; }
    internal ServerFields Fields { get; }
    readonly UiAssets assets;
    /// <summary>Pixels of a unit, and the window's corner.</summary>
    internal float Unit { get; private set; } = 1;
    internal Vector2 Corner { get; private set; }

    public ServerDesktopPage(ServerBrowser servers, UiAssets assets, NativeWindowArt art, NativeWindowArt boxes, Action<string> missing) : base(servers)
    {
        this.assets = assets;
        Name = "ServerDesktopPage";
        MouseFilter = MouseFilterEnum.Stop;
        Window = new ServerWindow(servers);
        Canvas = new ServerCanvas(Window, assets, art, boxes, missing);
        Fields = new ServerFields(this, servers, assets, Colors.White, new Color(1, 1, 1, 0.45f), field => Window.Took(ServerSpot.Name + field));
    }

    public override void _Ready()
    {
        SetProcess(false);
        MouseExited += Window.MouseGone;
        Window.FieldsChanged = FollowFields;
        Relayout();
        AddChild(Canvas);
        MoveChild(Canvas, 0);
        FollowFields();
    }

    /// <summary>The size the window has on a screen: that of the client's windows, larger on a high screen, and never larger than fits.</summary>
    internal static float UnitFor(Vector2 screen, int percent)
    {
        float k = screen.Y < SmallHeight ? screen.Y / SmallHeight : screen.Y > LargeHeight ? screen.Y / LargeHeight : 1;
        k *= percent / 100f;
        return Math.Min(k, Math.Min(screen.X / ((float)ServerWindow.Width + 2 * Beside), screen.Y / ((float)ServerWindow.Height + 2 * Edge)));
    }

    /// <summary>The logo's own size, and its room over the window.</summary>
    internal static readonly Vector2 LogoSize = new(360, 236);
    const float LogoGap = 6, SmallestLogo = 0.45f;
    Rect2 logo;
    internal override Rect2 LogoRoom => logo;

    internal override void Relayout()
    {
        Vector2 screen = ScreenMode.PixelSize(GetWindow());
        Unit = UnitFor(screen, UiScale.ExtraScalePercent);
        float w = (float)ServerWindow.Width * Unit, h = (float)ServerWindow.Height * Unit, gap = LogoGap * Unit;
        // the logo and the window are one group in the middle of the screen; the logo has what is left, or it does not show
        float high = Math.Min(LogoSize.Y * Unit, screen.Y - h - 2 * Edge * Unit - gap);
        if (high < SmallestLogo * LogoSize.Y * Unit) high = 0;
        float all = high > 0 ? high + gap + h : h, top = MathF.Round((screen.Y - all) / 2);
        Corner = new Vector2(MathF.Round((screen.X - w) / 2), high > 0 ? MathF.Round(top + high + gap) : top);
        logo = high > 0 ? new Rect2((screen.X - LogoSize.X / LogoSize.Y * high) / 2, top, LogoSize.X / LogoSize.Y * high, high) : default;
        (Canvas.Position, Canvas.Scale) = (Corner, new Vector2(Unit, Unit));
        Window.SizeTexts(Math.Clamp(Settings.TextSize / 100.0, 1, 1.5));
        var from = -Corner / Unit;
        Window.Place(new ServerBox(from.X, from.Y, screen.X / Unit, screen.Y / Unit));
        if (!Canvas.IsInsideTree()) return;
        Canvas.TextChanged();
        PlaceFields();
    }

    internal override void StreamingChanged() => FollowFields();

    // ---- the text fields

    void FollowFields()
    {
        Fields.Follow();
        if (!Servers.HasFields) return;
        PlaceFields();
        if (Window.Focus is ServerSpot.Name or ServerSpot.Address) Fields.Focus(Window.Focus - ServerSpot.Name); else Fields.Release();
    }

    void PlaceFields()
    {
        if (!Servers.HasFields) return;
        var (name, units) = Canvas.FieldText;
        int size = Math.Max(1, (int)MathF.Round(units * Unit));
        var font = assets.FontFor(name, false, 0, UiAssets.HalfSubpixel(size));
        for (int i = 0; i < 2; i++)
        {
            var b = Window.BoxOf(ServerSpot.Name + i);
            Fields.Place(i, new Rect2(Corner + new Vector2((float)b.X, (float)b.Y) * Unit, new Vector2((float)b.W, (float)b.H) * Unit), font, size, 10 * Unit);
        }
    }

    // ---- input

    public override void _GuiInput(InputEvent e)
    {
        if (e is not InputEventMouse mouse) return;
        var at = (mouse.Position - Corner) / Unit;
        switch (e)
        {
            case InputEventMouseMotion: Window.MouseMove(at.X, at.Y); break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } b:
                if (b.Pressed) { Fields.Release(); Window.MouseDown(at.X, at.Y); } else Window.MouseUp(at.X, at.Y);
                break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } b:
                Window.Wheel(at.X, at.Y, b.ButtonIndex == MouseButton.WheelUp ? 1 : -1);
                break;
            default: return;
        }
        if (IsInsideTree()) AcceptEvent();
        if (Window.Counting) SetProcess(true);
    }

    public override void _Process(double delta)
    {
        if (Window.Counting) Window.Advance(delta); else SetProcess(false);
    }

    internal override string FocusName => Window.Focus == ServerSpot.Row ? "Row " + Servers.Chosen : Window.Focus.ToString();

    internal override bool Pressed(InputEventKey k)
    {
        bool typing = Fields.Typing;
        switch (k.Keycode)
        {
            case Key.Tab: Window.Tab(k.ShiftPressed ? -1 : 1); return true;
            case Key.Up: Window.Arrow(0, -1); return true;
            case Key.Down: Window.Arrow(0, 1); return true;
            case Key.Left when !typing: Window.Arrow(-1, 0); return true;
            case Key.Right when !typing: Window.Arrow(1, 0); return true;
            case Key.Enter or Key.KpEnter: if (!k.Echo) Window.Enter(); return true;
            case Key.Escape: if (!k.Echo) Window.Escape(); return true;
            default: return false;
        }
    }
}
