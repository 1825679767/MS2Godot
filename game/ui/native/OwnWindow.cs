using Godot;
using Ms2.Ui;
using Ms2.Ui.Phone;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// Shows a small window of ours (<see cref="SmallWindow"/>) over everything: draws its parts in the screen's own pixels and brings it
/// the mouse, the finger, the keys and the pad. The game behind it gets none of them while it is open.
/// </summary>
public sealed partial class OwnWindow : CanvasLayer
{
    /// <summary>The parts' size in the window of the client's own size, and the smallest one.</summary>
    const double DesktopScale = 0.25, SmallestScale = 0.22;
    const float OpenTime = 0.16f, CloseTime = 0.1f, OpenFrom = 0.95f;

    // the pictures of the last size stay: the next window of that size opens at once
    static UiAssets artSource;
    static double artScale;
    static Task<PhoneArt> artStarted;

    readonly SmallWindow view;
    readonly List<DrawLayer> layers = new();
    Control stage, panel, art;
    LineEdit field;
    DrawLayer parts, list, moving, track, thumb, ring, light;
    PhonePainter painter;
    PhoneInk ink;
    PhoneMetrics metrics;
    PhoneArt pictures;
    StyleBoxFlat chosen, held;
    float oversampling = 1;
    bool resized = true, leaving, shown;
    PhonePart pressed, over, lighted;
    float lightAlpha;
    double pressY;
    bool swiping, pressOnList;
    int covered;

    /// <summary>What the window shows, for the checks.</summary>
    internal SmallWindow View => view;
    internal PhoneInk Ink => ink;
    internal PhoneArt Pictures => pictures;
    internal Rect2 PanelBox => new(panel.Position, panel.Size);
    internal LineEdit Field => this.field;
    internal bool Shown => shown;
    internal bool IsOpen => !leaving;

    OwnWindow(string name, SmallWindow view)
    {
        (this.view, Name) = (view, name);
        ProcessMode = ProcessModeEnum.Always;
        GiveWay();
    }

    /// <summary>A message box is shown (the note about a crash and the news can open together): it takes the clicks and the keys, so
    /// it is drawn over this window, which waits behind it.</summary>
    static bool Behind => !Ms2.Ui.Hud.MessageBoxQueue.IsIdle;

    void GiveWay()
    {
        int layer = Behind ? UiCanvasOrder.MessageBox - 1 : 30;
        if (Layer != layer) Layer = layer;
    }

    /// <summary>Opens a window; one of the same name that is open goes.</summary>
    public static OwnWindow Open(string name, SmallWindow view)
    {
        if (Engine.GetMainLoop() is not SceneTree tree || tree.Root == null || !NativeUi.Init()) return null;
        if (tree.Root.GetNodeOrNull<OwnWindow>(name) is { } open) open.Leave(false);
        var w = new OwnWindow(name, view);
        tree.Root.AddChild(w);
        return w;
    }

    public override void _Ready()
    {
        stage = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        stage.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(stage);
        var back = new ColorRect { Color = new Color(0, 0, 0, 0.55f), MouseFilter = Control.MouseFilterEnum.Stop };
        back.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        stage.AddChild(back);
        panel = new Control { MouseFilter = Control.MouseFilterEnum.Stop, Visible = false };
        panel.GuiInput += PanelInput;
        panel.MouseExited += Left;
        stage.AddChild(panel);
        art = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        art.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        panel.AddChild(art);
        var root = art.GetCanvasItem();
        parts = NewLayer(root, 0);
        list = NewLayer(root, 1);
        moving = NewLayer(list.Id, 0);
        track = NewLayer(root, 2);
        thumb = NewLayer(track.Id, 0);
        light = NewLayer(root, 3);
        ring = NewLayer(root, 4);
        if (view.FieldLength > 0) MakeField();
        view.Closed = () => Leave(true);
        view.WantsField = () => { if (field is { Visible: true }) { field.GrabFocus(); field.SelectAll(); FrontEndPadLayer.AskKeyboard(); } };
        GetViewport().SizeChanged += Resized;
        UiScale.Changed += Resized;
        // nothing behind the window keeps the keys
        GetViewport().GuiReleaseFocus();
        stage.Modulate = Settings.ReduceUiMotion ? Colors.White : new Color(1, 1, 1, 0);
    }

    DrawLayer NewLayer(Rid parent, int index)
    {
        var l = new DrawLayer(parent, index);
        layers.Add(l);
        return l;
    }

    void MakeField()
    {
        field = new LineEdit { Flat = true, CaretBlink = true, ContextMenuEnabled = false, MaxLength = view.FieldLength, Visible = false };
        using var none = new StyleBoxEmpty();
        foreach (var s in new[] { "normal", "focus", "read_only" }) field.AddThemeStyleboxOverride(s, none);
        field.AddThemeColorOverride("font_color", Colors.White);
        field.AddThemeColorOverride("caret_color", Colors.White);
        field.AddThemeConstantOverride("minimum_character_width", 0);
        field.TextChanged += text => { view.FieldText = text; PlaceField(); };
        panel.AddChild(field);
    }

    void Resized() => resized = true;

    public override void _ExitTree()
    {
        GetViewport().SizeChanged -= Resized;
        UiScale.Changed -= Resized;
        if (!leaving) { leaving = true; view.Leaving(); }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest && !leaving) view.Leaving();
        if (what != NotificationPredelete || layers == null) return;
        foreach (var l in layers) l.Free();
        layers.Clear();
        painter?.Dispose();
        chosen?.Dispose();
        held?.Dispose();
    }

    internal void Close() => Leave(true);

    /// <summary>The phone's back key is the front window's while one is open, as Escape is: true when it took it. With the screen's keyboard
    /// up it only takes the keyboard.</summary>
    public static bool GoBack(Node root)
    {
        if (Behind) return false;
        for (int i = root.GetChildCount() - 1; i >= 0; i--)
        {
            if (root.GetChild(i) is not OwnWindow { leaving: false } w) continue;
            if (w.field is { } f && f.HasFocus() && TouchDisplay.Keyboard(w.GetViewport()) > 0f) f.ReleaseFocus();
            else w.view.Back();
            return true;
        }
        return false;
    }

    /// <summary>The window goes. It takes no input from now on, and another of its name can open.</summary>
    void Leave(bool moves)
    {
        if (leaving) return;
        leaving = true;
        view.Leaving();
        Name += "Old";
        if (!moves || Settings.ReduceUiMotion || !shown) { QueueFree(); return; }
        stage.MouseBehaviorRecursive = Control.MouseBehaviorRecursiveEnum.Disabled;
        var t = NativeUi.EaseOut(this);
        t.TweenProperty(stage, "modulate:a", 0f, CloseTime);
        t.TweenCallback(Callable.From(QueueFree));
    }

    // ---- sizes and pictures

    PhoneMetrics MetricsNow()
    {
        var w = GetWindow();
        if (PhoneUi.Chosen(w)) return PhoneUi.MetricsFor(w, view.ReferenceWidth);
        Vector2 size = ScreenMode.PixelSize(w);
        double k = Math.Max(SmallestScale, DesktopScale * UiScale.For(size));
        k = Math.Min(k, Math.Min((double)size.Y / PhoneMetrics.ReferenceHeight, size.X / (view.ReferenceWidth + 2.0 * PhoneMetrics.ReferenceEdge)));
        // a desktop's window has room beside it: the height alone gives the size
        return new PhoneMetrics(new PhoneScreen(1 << 20, (int)Math.Round(PhoneMetrics.ReferenceHeight * k), 96), view.ReferenceWidth, Settings.TextSize / 100.0);
    }

    static Task<PhoneArt> ArtFor(PhoneMetrics m)
    {
        if (artStarted == null || artSource != NativeUi.Assets || artScale != m.K)
            (artSource, artScale, artStarted) = (NativeUi.Assets, m.K, PhoneArt.Start(NativeUi.Assets, m, Array.Empty<string>(), slots: false));
        return artStarted;
    }

    Task<PhoneArt> waiting;
    PhoneMetrics next;

    /// <summary>Takes the sizes of the screen as it is now, when the pictures in that size are there.</summary>
    void Follow()
    {
        if (resized)
        {
            resized = false;
            next = MetricsNow();
            waiting = ArtFor(next);
        }
        if (waiting is not { IsCompleted: true }) return;
        PhoneArt made = null;
        try { made = PhoneArt.Finish(waiting); }
        catch (Exception e) { GD.PushWarning($"window: drawn without the client's pictures ({e.Message})"); }
        waiting = null;
        (pictures, metrics) = (made, next);
        painter?.Dispose();
        painter = new PhonePainter(made, metrics);
        ink = new PhoneInk(NativeUi.Assets, Shape);
        chosen?.Dispose();
        chosen = PhonePainter.Box(default, metrics.S(14), metrics.Rim, PhoneArt.Rgb(0xffd21f));
        held?.Dispose();
        held = PhonePainter.Box(Colors.White, metrics.S(10));
        float o = GetViewport().GetOversampling();
        oversampling = o > 0 ? o : 1;
        if (field != null)
        {
            int size = metrics.Text(SmallWindow.LabelSize);
            field.AddThemeFontOverride("font", NativeUi.Assets.FontFor("$Font_SD_Neo_1", false, 0, UiAssets.HalfSubpixel(size)));
            field.AddThemeFontSizeOverride("font_size", size);
        }
        view.Mark();
    }

    static bool IsTick(string icon) => icon is SmallWindow.TickOn or SmallWindow.TickOff;

    double Shape(string icon) => IsTick(icon) ? 1 : pictures?.Shape(icon) is { } s && s > 0 ? s : icon == "close" ? 1 : 0;

    public override void _Process(double delta)
    {
        if (leaving) return;
        GiveWay();
        Follow();
        if (metrics == null) return;
        if (view.Ticks) view.Tick(delta);
        if (leaving) return;
        if (view.Stale) Draw();
        else if (view.List is { } l && l.Scroll.Advance(delta)) Moved();
        Cover();
        if (!shown) Appear();
    }

    void Appear()
    {
        shown = true;
        panel.Visible = true;
        if (Settings.ReduceUiMotion) return;
        panel.Scale = new Vector2(OpenFrom, OpenFrom);
        var t = NativeUi.EaseOut(this).SetParallel();
        t.TweenProperty(stage, "modulate:a", 1f, OpenTime);
        t.TweenProperty(panel, "scale", Vector2.One, OpenTime);
    }

    // ---- drawing

    void Draw()
    {
        view.Lay(new PhoneKit(metrics, ink));
        (pressed, over) = (null, null);
        Place();
        parts.Clear();
        foreach (var p in view.Parts) DrawPart(parts, p);
        list.Clear();
        moving.Clear();
        track.Clear();
        thumb.Clear();
        if (view.List is { } l)
        {
            // a cleared item loses its cut
            RenderingServer.CanvasItemSetCustomRect(list.Id, true, PhonePainter.R(l.View));
            RenderingServer.CanvasItemSetClip(list.Id, true);
            foreach (var p in l.Parts) DrawPart(moving, p);
            if (l.Bar.W > 0 && l.Scroll.Max > 0)
            {
                RenderingServer.CanvasItemAddRect(track.Id, PhonePainter.R(l.Bar), new Color(1, 1, 1, 0.13f), false);
                painter.Thumb(thumb, new Rect2(l.Bar.X, l.Bar.Y, l.Bar.W, l.Scroll.Thumb(l.Bar.H, metrics.S(80)).Length));
            }
            Moved();
        }
        PlaceField();
        DrawFocus();
        lighted = null;
        light.Clear();
    }

    void Place()
    {
        Vector2 size = ScreenMode.PixelSize(GetWindow());
        panel.Size = new Vector2(view.Box.W, view.Box.H);
        panel.PivotOffset = panel.Size / 2;
        panel.Position = new Vector2(MathF.Round((size.X - view.Box.W) / 2), MathF.Round((size.Y - view.Box.H) / 2) - covered);
    }

    void DrawPart(DrawLayer l, PhonePart p)
    {
        if (!painter.Look(l, p.Look, p.Box)) RenderingServer.CanvasItemAddRect(l.Id, PhonePainter.R(p.Box), Plain(p.Look), false);
        foreach (var i in p.Icons)
        {
            if (IsTick(i.Name)) DrawTick(l, i);
            else if (pictures != null && pictures.Shape(i.Name) > 0) PhonePainter.Icon(l, pictures.Icon(i.Name, i.Box.W, i.Box.H), i.Box, i.Color, Vector2.Zero);
            else if (i.Name == "close") DrawCross(l, i);
        }
        foreach (var t in p.Texts) ink.Draw(l.Id, t, Vector2.Zero, oversampling);
    }

    /// <summary>The colour of a part whose picture the player's UI packs lack.</summary>
    static Color Plain(PhoneLook look) => look switch
    {
        PhoneLook.Grey => PhoneArt.Rgb(0xc4cad1), PhoneLook.Yellow or PhoneLook.CellOn => PhoneArt.Rgb(0xffd200), PhoneLook.Off => PhoneArt.Rgb(0x4a4f57),
        PhoneLook.Cell => PhoneArt.Rgb(0x2c2f34), PhoneLook.Field => PhoneArt.Rgb(0x14181e), PhoneLook.Panel => PhoneArt.Rgb(0x1d232c), _ => new Color(0, 0, 0, 0),
    };

    void DrawTick(DrawLayer l, in PhoneIcon i)
    {
        painter.Look(l, PhoneLook.Field, i.Box);
        if (i.Name != SmallWindow.TickOn) return;
        var at = new Vector2(i.Box.X, i.Box.Y);
        float s = i.Box.W;
        var line = new[] { at + new Vector2(0.24f, 0.52f) * s, at + new Vector2(0.43f, 0.70f) * s, at + new Vector2(0.76f, 0.31f) * s };
        RenderingServer.CanvasItemAddPolyline(l.Id, line, new[] { PhoneArt.Rgb(PhoneKit.Yellow) }, Math.Max(2, s * 0.12f), true);
    }

    static void DrawCross(DrawLayer l, in PhoneIcon i)
    {
        var r = PhonePainter.R(i.Box);
        float w = Math.Max(2, r.Size.X * 0.16f);
        RenderingServer.CanvasItemAddLine(l.Id, r.Position, r.End, PhoneArt.Rgb(i.Color), w, true);
        RenderingServer.CanvasItemAddLine(l.Id, new Vector2(r.End.X, r.Position.Y), new Vector2(r.Position.X, r.End.Y), PhoneArt.Rgb(i.Color), w, true);
    }

    void Moved()
    {
        var l = view.List;
        RenderingServer.CanvasItemSetTransform(moving.Id, new Transform2D(0, new Vector2(l.View.X, l.View.Y - l.Scroll.Offset)));
        if (l.Bar.W > 0 && l.Scroll.Max > 0)
            RenderingServer.CanvasItemSetTransform(thumb.Id, new Transform2D(0, new Vector2(0, l.Scroll.Thumb(l.Bar.H, metrics.S(80)).At)));
    }

    /// <summary>The text field in its frame, its capitals in the middle as the labels beside it have theirs.</summary>
    void PlaceField()
    {
        if (field == null) return;
        var f = view.Field;
        if (field.HasFocus() && f.Empty) field.ReleaseFocus();
        field.Visible = !f.Empty;
        if (f.Empty) return;
        if (field.Text != view.FieldText)
        {
            field.Text = view.FieldText;
            field.CaretColumn = field.Text.Length;
            FrontEndPadLayer.ControlTextChanged();
        }
        int size = metrics.Text(SmallWindow.LabelSize), side = 2 * metrics.TextMargin;
        // the field stands its line in its middle, as high as the fonts of the letters in it make it, cut to a whole pixel
        using var line = new TextLine();
        line.AddString(field.Text.Length > 0 ? field.Text : "H", field.GetThemeFont("font"), size);
        float up = line.GetLineAscent(), down = line.GetLineDescent();
        float middle = (int)((f.H - up - down) / 2) + up + (float)(ink.Drop(size) - ink.Cap(size) / 2);
        field.Size = new Vector2(f.W - 2 * side, f.H);
        field.Position = new Vector2(f.X + side, f.Y + MathF.Round(f.H / 2f - middle));
    }

    void DrawFocus()
    {
        ring.Clear();
        if (view.Focus is { } p) chosen.Draw(ring.Id, PhonePainter.R(p.Box).Grow(metrics.Rim));
    }

    /// <summary>The part under the finger or the pointer is lighter.</summary>
    void Light()
    {
        var p = pressed ?? over;
        float a = pressed != null ? 0.22f : 0.1f;
        if (p is { Off: true } || p?.Kind == PhoneKind.Field) p = null;
        if (p == lighted && a == lightAlpha) return;
        (lighted, lightAlpha) = (p, a);
        light.Clear();
        if (p == null) return;
        RenderingServer.CanvasItemSetSelfModulate(light.Id, new Color(1, 1, 1, a));
        held.Draw(light.Id, PhonePainter.R(p.Box));
    }

    /// <summary>The window goes up by what the screen's keyboard would cover of it.</summary>
    void Cover()
    {
        int by = 0;
        if (field != null && field.HasFocus())
        {
            var w = GetWindow();
            float keys = TouchDisplay.Keyboard(w);
            if (keys > 0)
            {
                // clear by what the whole picture's lift would ask for, or that would add its rest
                float high = ScreenMode.PixelSize(w).Y, low = MathF.Round((high - view.Box.H) / 2)
                    + Math.Max(view.Field.Bottom + metrics.Gap, field.Position.Y + field.Size.Y + (float)KeyboardLift.Margin);
                by = (int)MathF.Ceiling(Math.Max(0, low - (high - keys)));
            }
        }
        if (by == covered) return;
        covered = by;
        Place();
    }

    // ---- input

    static double Now => Time.GetTicksUsec() / 1e6;

    void Do(PhonePart p)
    {
        if (p == null) return;
        Ms2.Ui.UiSound.Play(Ms2.Ui.UiSound.ButtonClick);
        view.Press(p);
    }

    void Left() { over = null; Light(); }

    void PanelInput(InputEvent e)
    {
        if (leaving || metrics == null) return;
        switch (e)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } b:
                if (b.Pressed) Down(b.Position); else Up(b.Position);
                break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } b:
                Scroll(b.ButtonIndex == MouseButton.WheelUp ? -1 : 1);
                break;
            case InputEventMouseMotion m:
                Move(m.Position);
                break;
        }
    }

    void Down(Vector2 at)
    {
        if (field != null && field.HasFocus()) field.ReleaseFocus();
        if (view.Focus != null) { view.Unfocus(); DrawFocus(); }
        (pressed, swiping, pressY) = (view.At(at.X, at.Y), false, at.Y);
        pressOnList = view.List is { } l && l.View.Has(at.X, at.Y);
        if (pressOnList) view.List.Scroll.Press(at.Y, Now);
        Light();
    }

    void Move(Vector2 at)
    {
        if (pressOnList)
        {
            if (!swiping && Math.Abs(at.Y - pressY) > metrics.Swipe) { swiping = true; pressed = null; view.List.Scroll.Take(at.Y, Now); }
            if (swiping && view.List.Scroll.Drag(at.Y, Now)) Moved();
        }
        else over = view.At(at.X, at.Y);
        Light();
    }

    void Up(Vector2 at)
    {
        if (pressOnList) view.List.Scroll.Release(Now);
        pressOnList = false;
        var p = pressed;
        pressed = null;
        Light();
        if (p != null && !swiping && view.At(at.X, at.Y) == p) Do(p);
    }

    void Scroll(int lines)
    {
        if (view.List is not { } l || l.Scroll.Max <= 0) return;
        l.Scroll.MoveTo(l.Scroll.Offset + lines * (l.Row > 0 ? 3 * l.Row : l.View.H / 4));
    }

    void Step(int dx, int dy)
    {
        if (field != null && field.HasFocus()) field.ReleaseFocus();
        if (dy != 0 && view.List is { Scroll.Max: > 0 }) { Scroll(dy); return; }
        view.MoveFocus(dx, dy);
        DrawFocus();
    }

    int stickX, stickY;

    static int Side(float v, int was) => Math.Abs(v) > 0.6f ? Math.Sign(v) : Math.Abs(v) < 0.4f ? 0 : was;

    /// <summary>Keys and pad presses are the window's; a release goes on, or something behind would stay held.</summary>
    public override void _Input(InputEvent e)
    {
        if (leaving || Behind) return;
        bool typing = field != null && field.HasFocus();
        switch (e)
        {
            case InputEventKey { Pressed: true } k:
                switch (k.Keycode)
                {
                    case Key.Escape: if (!k.Echo) view.Back(); break;
                    case Key.Enter or Key.KpEnter:
                        if (k.Echo) break;
                        if (typing) { field.ReleaseFocus(); view.FieldEntered(); } else Do(view.Focus ?? view.Default);
                        break;
                    case Key.Up: Step(0, -1); break;
                    case Key.Down: Step(0, 1); break;
                    case Key.Left when !typing: Step(-1, 0); break;
                    case Key.Right when !typing: Step(1, 0); break;
                    default: if (typing) return; break;
                }
                break;
            case InputEventJoypadButton { Pressed: true } b:
                switch (b.ButtonIndex)
                {
                    case JoyButton.A: Do(view.Focus ?? view.Default); break;
                    case JoyButton.B: view.Back(); break;
                    case JoyButton.DpadUp: Step(0, -1); break;
                    case JoyButton.DpadDown: Step(0, 1); break;
                    case JoyButton.DpadLeft: Step(-1, 0); break;
                    case JoyButton.DpadRight: Step(1, 0); break;
                }
                break;
            case InputEventJoypadMotion { Axis: JoyAxis.LeftX } m:
            {
                int now = Side(m.AxisValue, stickX);
                if (now != stickX && now != 0) Step(now, 0);
                stickX = now;
                break;
            }
            case InputEventJoypadMotion { Axis: JoyAxis.LeftY } m:
            {
                int now = Side(m.AxisValue, stickY);
                if (now != stickY && now != 0) Step(0, now);
                stickY = now;
                break;
            }
            default: return;
        }
        if (IsInsideTree()) GetViewport().SetInputAsHandled();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!leaving && e is InputEventMouse or InputEventScreenTouch { Pressed: true } or InputEventScreenDrag) GetViewport().SetInputAsHandled();
    }
}
