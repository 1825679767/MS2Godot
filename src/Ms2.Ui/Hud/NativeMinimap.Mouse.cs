using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

// what the mouse finds and does; a view without a mouse calls Press, PressRight, Ping, TooltipOf and TextOf itself
public sealed partial class NativeMinimap
{
    enum DragOf { None, Window, Grip, MapSlider, BackSlider, Scroll }

    bool mouseInside, hoverStale;
    DragOf drag;
    /// <summary>Where the mouse holds what it drags.</summary>
    double grabX, grabY;
    object pressed;

    /// <summary>What is under the mouse, and what of it is held down; a canvas draws the buttons by it.</summary>
    public object Hovered { get; private set; }
    public object Held => ReferenceEquals(pressed, Hovered) || drag != DragOf.None ? pressed : null;

    void ListenToMouse()
    {
        void On(AsObject to, string type, Action<AsMouseEvent> then) =>
            Host.Invoke(to, "addEventListener", type, new AsPlainFunction(Host.RT, new NativeMethod(type, (_, a) => { then(a.Length > 0 ? a[0] as AsMouseEvent : null); return Rt.Undef; })));
        On(Root, "rollOver", _ => MouseHere());
        On(Root, "mouseMove", _ => MouseHere());
        On(Root, "rollOut", _ => { mouseInside = false; SetHovered(null); });
        On(Root, "mouseDown", e => Down(e?.shiftKey == true));
        On(Root, "mouseWheel", e => { if (e != null && e.delta != 0) Wheel(Math.Sign(e.delta), e.shiftKey); });
        On(Root, "rightClick", _ => { if (Hit() is { } hit) PressRight(hit); });
        var stage = Host.Player.Stage;
        On(stage, "mouseDown", e => { if (!ReferenceEquals(e?.target, Root)) CloseList(); });
        On(stage, "mouseMove", _ => { if (drag != DragOf.None) Drag(); });
        On(stage, "mouseUp", _ => Up());
    }

    (double X, double Y) Mouse() => Root.GlobalToLocal(Host.Player.MouseX, Host.Player.MouseY);

    object Hit()
    {
        var (x, y) = Mouse();
        return At(x, y);
    }

    void MouseHere()
    {
        mouseInside = true;
        Hover();
    }

    void Hover() => SetHovered(Hit());

    void SetHovered(object now)
    {
        if (ReferenceEquals(now, Hovered)) return;
        var was = Hovered;
        Hovered = now;
        if (was is Part || now is Part) Mark(Marks.Buttons | Marks.Sliders);
        if (was is MinimapRow || now is MinimapRow) Mark(Marks.List);
        SetTip(now as MinimapMarker);
    }

    // ---- the places

    /// <summary>The place of a part of the window; empty for one that does not show.</summary>
    static readonly RectD Nowhere = new(0, 0, 0, 0);

    RectD PlaceOf(Part p)
    {
        double top = PanelTop;
        if (p == Map) return MapCut;
        if (p == Panel) return new RectD(0, top, Width, Minimized ? 0 : Height);
        if (!HasTitle) return Nowhere;
        if (p == Title) return new RectD(0, 0, Width, TitleHeight);
        if (p == FieldName) return new RectD(95, 6, Width - 168, 19);
        if (p == Channel) return new RectD(5, 4, 86, 22);
        if (p == Report) return ReportShown ? new RectD(Width - 90, 4, 21, 22) : Nowhere;
        if (p == World) return new RectD(Width - 69, 4, 21, 22);
        if (p == Search) return new RectD(Width - 48, 4, 22, 22);
        if (p == MinMax) return new RectD(Width - 26, 4, 21, 22);
        if (p == MorePlayers) return HasPlayerRow ? new RectD(Width - 36, 34.1, 31, 40) : Nowhere;
        if (p == PlayerRowPart) return HasPlayerRow ? new RectD(0, PanelY, Width, 51) : Nowhere;
        if (Minimized) return Nowhere;
        if (p == Resize) return new RectD(0, PanelBottom - Grip + (HasPlayerRow ? 0 : 1), Grip, Grip);
        if (HasPlayerRow) top += 2;
        if (p == ZoomIn) return new RectD(Width - 30.05, top + 177, 22, 22);
        if (p == ZoomOut) return new RectD(Width - 30.05, top + 199, 22, 21);
        double x = Width - SliderX + (p == BackSlider ? SliderStep : 0) - 3;
        return new RectD(x, top + SliderTop, ThumbSize, SliderWay + ThumbSize);
    }

    /// <summary>A slider's thumb.</summary>
    public RectD ThumbOf(Part slider)
    {
        var r = PlaceOf(slider);
        double value = slider == MapSlider ? MapAlpha : BackAlpha;
        return new RectD(r.X, r.Y + SliderWay * (1 - value / 100), ThumbSize, ThumbSize);
    }

    public override RectD PlaceOf(object hit) => hit switch
    {
        Part p => PlaceOf(p),
        MinimapMarker m => MarkBox(m),
        MinimapPlayer p => PlaceOf(p),
        MinimapRow r => PlaceOf(r),
        _ => Nowhere,
    };

    /// <summary>A mark's picture in the window.</summary>
    RectD MarkBox(MinimapMarker m)
    {
        var box = owner.NativeMarkBox(m.Icon, m.Frame);
        var (x, y) = PlaceIn(m);
        double kx = m.Size > 0 && box.W > 0 ? m.Size / box.W : 1, ky = m.Size > 0 && box.H > 0 ? m.Size / box.H : 1;
        return new RectD(x + box.X * kx, PanelTop + y + box.Y * ky, box.W * kx, box.H * ky);
    }

    /// <summary>The movie's tooltips stand at a clip's own point, which for these is not its corner.</summary>
    protected override RectD TooltipPlaceOf(object hit)
    {
        var r = PlaceOf(hit);
        if (hit == (object)Resize) return new RectD(r.X + 4, r.Y + 12, r.W, r.H);
        return hit == (object)MapSlider || hit == (object)BackSlider ? new RectD(r.X + 3, r.Y + SliderWay + ThumbSize, 63, r.H) : r;
    }

    static bool In(RectD r, double x, double y) => r.W > 0 && x >= r.X && x < r.X + r.W && y >= r.Y && y < r.Y + r.H;

    public override object At(double x, double y)
    {
        if (Open != null && ListAt(x, y) is { } row) return row;
        foreach (var b in Buttons)
            if (b != ZoomIn && b != ZoomOut && !(b == MinMax && Forced) && In(PlaceOf(b), x, y)) return b;
        if (HasTitle && In(PlaceOf(Title), x, y)) return FieldName;     // the bar is taken anywhere, and its tooltip is the field's
        if (Minimized) return null;
        if (!Large && View == null && In(PlaceOf(Resize), x, y)) return Resize;
        if (SlidersShown > 0 || mouseInside)
        {
            if (In(PlaceOf(ZoomIn), x, y)) return ZoomIn;
            if (In(PlaceOf(ZoomOut), x, y)) return ZoomOut;
            if (In(PlaceOf(MapSlider), x, y)) return MapSlider;
            if (In(PlaceOf(BackSlider), x, y)) return BackSlider;
        }
        if (In(PlaceOf(PlayerRowPart), x, y)) return (object)PlayerAt(x, y) ?? PlayerRowPart;
        if (In(MapCut, x, y)) return (object)MarkAt(x, y) ?? Map;
        return In(PlaceOf(Panel), x, y) ? Panel : null;
    }

    /// <summary>The highest mark at a place that has something to say.</summary>
    MinimapMarker MarkAt(double x, double y)
    {
        for (int l = Layers.Length - 1; l >= 0; l--)
        {
            if (!layerShown[l]) continue;
            var marks = LayerMarks[l];
            for (int i = marks.Count - 1; i >= 0; i--)
                if (marks[i] is { Visible: true, UserFunction: not null } m && In(MarkBox(m), x, y)) return m;
        }
        return null;
    }

    protected override void AddHits(AsGraphics g)
    {
        void Add(RectD r) { if (r.W > 0 && r.H > 0) g.drawRect(r.X, r.Y, r.W, r.H); }
        if (HasTitle) Add(new RectD(0, 0, Width, Minimized ? TitleHeight : PanelTop));
        if (!Minimized) Add(PlaceOf(Panel));
        if (Open == null) return;
        // only what of the list lies beside the window: two rectangles over each other take no mouse where they meet
        var list = ListPlace;
        double bottom = Minimized ? TitleHeight : PanelBottom, left = Math.Max(0, list.X);
        Add(new RectD(list.X, list.Y, left - list.X, list.H));
        Add(new RectD(left, Math.Max(bottom, list.Y), list.X + list.W - left, list.Y + list.H - Math.Max(bottom, list.Y)));
    }

    // ---- presses

    /// <summary>The last press was for the player's pins, so its click is no ping: on a pin, or with shift held on the map.</summary>
    internal bool PinPress { get; private set; }
    /// <summary>Where on the picture the click under way sets a pin.</summary>
    (double X, double Y)? pinAt;

    void Down(bool shift)
    {
        Send("OnTopMostLayer");
        var (x, y) = Mouse();
        object hit = pressed = At(x, y);
        bool onPin = hit is MinimapMarker { Icon: MinimapController.PinIcon }, sets = shift && !onPin && (hit == (object)Map || hit is MinimapMarker) && owner.TakesPins;
        PinPress = onPin || sets;
        pinAt = sets ? ((x - FieldX) / Scale, (y - PanelTop - FieldY) / Scale) : null;
        UiSound.Play(SoundOf(hit));
        if (Open is { } open && hit is not MinimapRow && !ReferenceEquals(hit, open)) CloseList();
        if (hit is Part p)
        {
            Mark(Marks.Buttons | Marks.Sliders);
            if (p == FieldName && View == null) { (drag, grabX, grabY) = (DragOf.Window, x, y); Send("OnStartDrag"); }
            else if (p == Resize) (drag, grabY) = (DragOf.Grip, y - PanelBottom);
            else if (p == MapSlider || p == BackSlider)
            {
                var thumb = ThumbOf(p);
                (drag, grabY) = (p == MapSlider ? DragOf.MapSlider : DragOf.BackSlider, In(thumb, x, y) ? y - thumb.Y : ThumbSize / 2);
                Drag();
            }
        }
        else if (hit is MinimapRow { Scroll: not ScrollPart.None } bar) { drag = DragOf.Scroll; Channels.Press(bar.Scroll, y); }
        if (drag != DragOf.None && !IsSlider(hit)) QuietTip(hit);
    }

    /// <summary>The sound a press on it asks for as the mouse goes down, null for none: the movie's buttons, list rows, arrows,
    /// player icons, sliders and its grip click by themselves (NotifySwfEntity::playSound, notifyswfentity.cpp:60). A view without a mouse asks here too.</summary>
    public static string SoundOf(object hit) => hit switch
    {
        MinimapRow or MinimapPlayer => ClickSound,
        Part p when p == Resize || IsSlider(p) || Array.IndexOf(Buttons, p) >= 0 => ClickSound,
        _ => null,
    };

    const string ClickSound = "button_click";

    /// <summary>A slider keeps its tooltip while it is moved.</summary>
    static bool IsSlider(object hit) => hit == (object)MapSlider || hit == (object)BackSlider;

    void Drag()
    {
        var (x, y) = Mouse();
        switch (drag)
        {
            case DragOf.Window:
                Entity.x = Math.Clamp(Entity.x + x - grabX, 0, Math.Max(0, Host.Player.StageW - Width));
                Entity.y = Math.Clamp(Entity.y + y - grabY, 0, Math.Max(0, Host.Player.StageH - (Minimized ? TitleHeight : PanelBottom) - BelowWindow));
                break;
            case DragOf.Grip:
                double height = Math.Clamp(y - grabY - PanelTop, BaseHeight, MaxHeight);
                if (height == Height) break;
                SetSize(height, WidthOf(height));
                Refit();
                break;
            case DragOf.MapSlider: SetMapAlpha(ValueAt(MapSlider, y)); break;
            case DragOf.BackSlider: SetBackAlpha(ValueAt(BackSlider, y)); break;
            case DragOf.Scroll: Channels.Drag(y); break;
        }
    }

    /// <summary>The window keeps this much free under it when it is dragged.</summary>
    const double BelowWindow = 18;

    double ValueAt(Part slider, double y) => 100 * (1 - Math.Clamp((y - grabY - PlaceOf(slider).Y) / SliderWay, 0, 1));

    void Up()
    {
        EndDrag();
        clickOn = pressed;
        if (pressed == null) return;
        pressed = null;
        Mark(Marks.Buttons | Marks.Sliders);
    }

    void EndDrag()
    {
        var was = drag;
        drag = DragOf.None;
        if (was == DragOf.Window) Send("OnStopDrag");
        else if (was == DragOf.Scroll) Channels.Release();
    }

    /// <summary>A click belongs to what the press began on.</summary>
    protected override void Clicked(object hit)
    {
        if (!ReferenceEquals(hit, clickOn)) return;
        if (pinAt is { } at) owner.AskPin(at.X, at.Y); else Press(hit);
    }

    object clickOn;

    /// <summary>What a click on it does; the picture itself does nothing here (<see cref="Ping"/>).</summary>
    public override void Press(object hit)
    {
        switch (hit)
        {
            case MinimapMarker m: Call(m, "click"); return;
            case MinimapRow r: Pick(r); return;
            case not Part: return;
        }
        if (!IsSlider(hit)) QuietTip(hit);
        if (hit == Channel) Toggle(Channel);
        else if (hit == Search) Toggle(Search);
        else if (hit == Report) Send("OnReport");
        else if (hit == World) Send("OnWorldMap");
        else if (hit == MinMax) { if (View != null) closeAsked = true; else if (!Large) SetMinimized(!Minimized); }
        else if (hit == MorePlayers) Send("OnMorePlayers");
        else if (hit == ZoomIn) StepZoom(1);
        else if (hit == ZoomOut) StepZoom(-1);
    }

    /// <summary>What a right click on it does: a player's menu. The controller itself hears one on the map, for a ping.</summary>
    public void PressRight(object hit)
    {
        if (hit is not MinimapPlayer p) return;
        var r = PlaceOf(p);
        var (x, y) = Root.LocalToGlobal(r.X + r.W / 2, r.Y + r.H / 2);
        Send("OnPopupMenu", x, y, p.CharacterId);
    }

    (double X, double Y)? touched;

    /// <summary>A ping at a place of the window, for a view without a mouse.</summary>
    public void Ping(double x, double y, bool blue)
    {
        touched = (x, y);
        try { if (blue) owner.BluePing(); else owner.RedPing(); }
        finally { touched = null; }
    }

    /// <summary>One notch of the wheel: over the players it moves their row, over the open list the list, over the map the window
    /// takes another size (or the map another zoom, by the option).</summary>
    void Wheel(int notch, bool shift)
    {
        var hit = Hit();
        if (Open != null) { if (hit is MinimapRow && Open == Channel) Channels.Wheel(notch); return; }
        if (hit is MinimapPlayer || hit == (object)PlayerRowPart || hit == (object)MorePlayers) { ScrollPlayers(-notch); return; }
        if (hit is not MinimapMarker && hit != (object)Map || Large) return;
        if (owner.WheelZoom && !shift) owner.StepZoomBy(notch); else StepSize(notch);
    }

    // ---- tooltips

    /// <summary>The mark whose tooltip stands over the map, and its words.</summary>
    public MinimapMarker Tip { get; private set; }
    public string TipText { get; private set; }

    MinimapMarker askedOf;
    AsObject answer;

    /// <summary>What a mark has to say (BuildTooltip's object), asked for once while the mouse is on it.</summary>
    AsObject Ask(MinimapMarker m)
    {
        if (ReferenceEquals(m, askedOf)) return answer;
        (askedOf, answer) = (m, null);
        return answer = Call(m, "tooltip") as AsObject;
    }

    object Call(MinimapMarker m, string what)
    {
        if (m.UserFunction is not { } f) return null;
        object result = null;
        Host.RT.Guard("minimap mark " + what, () => result = f.Call(null, new object[] { what }));
        return result;
    }

    static string TextIn(AsObject o) => o == null ? null : Rt.IsNullish(o.GetDynamic("text")) ? null : Rt.ToString(o.GetDynamic("text"));
    static bool IsBoss(AsObject o) => o != null && o.HasDynamic("npcID");

    /// <summary>The words of a mark's tooltip, null for none.</summary>
    public string TextOf(MinimapMarker m) => TextIn(Call(m, "tooltip") as AsObject);

    void SetTip(MinimapMarker m)
    {
        if (m == null) askedOf = null;
        var a = m == null ? null : Ask(m);
        string words = IsBoss(a) ? null : TextIn(a);
        if (string.IsNullOrEmpty(words)) { m = null; words = null; }
        if (ReferenceEquals(m, Tip) && words == TipText) return;
        (Tip, TipText, TipFrame, tipMs) = (m, words, 0, 0);
        Mark(Marks.Tip);
    }

    /// <summary>The tooltip of the shared tooltip window. A mark's words stand in the map instead (<see cref="Tip"/>); only a boss,
    /// whose tooltip shows its rewards, has the world map's here.</summary>
    public override AsTooltip TooltipOf(object hit)
    {
        switch (hit)
        {
            case MinimapMarker m:
                if (Ask(m) is not { } a || !IsBoss(a)) return null;
                var boss = new AsTooltip();
                foreach (var (k, v) in (Dictionary<string, object>)UiHost.FromAs(a)) boss[k] = v;
                (boss["tooltip"], boss["onDelay"], boss["offDelay"]) = ("WorldMapTooltip_Boss", 0, 60000);
                boss.SetTooltipAlign(8);
                return boss;
            case MinimapPlayer p: return p.Tooltip;
            case Part part when part == FieldName: return owner.GetTooltip(new object[] { "m_fieldname" }) as AsTooltip;
            case Part { Tooltip: { } key } part:
                var tip = AsTooltip.Text(Host.Player.Translate?.Invoke(key) ?? key);
                if (tip == null) return null;
                tip.SetTooltipAlign(part.Align);
                (tip["offsetX"], tip["offsetY"]) = part == BackSlider ? (-78, 60) : part == MapSlider ? (-65, 60) : (0, 0);
                return tip;
            default: return null;
        }
    }

    /// <summary>Where the box of a mark's tooltip stands in the window: over the mark, inside the stage at both sides and under the
    /// panel's top.</summary>
    public (double X, double Y) TipPlace(double boxWidth, double boxHeight)
    {
        if (Tip == null) return default;
        var (x, y) = PlaceIn(Tip);
        double left = -Root.LocalToGlobal(0, 0).X, right = left + Host.Player.StageW;
        return (Math.Max(left, Math.Min(x - boxWidth / 2, right - boxWidth)), PanelTop + Math.Max(0, y - TipGap - boxHeight));
    }

    const double TipGap = 6;
}
