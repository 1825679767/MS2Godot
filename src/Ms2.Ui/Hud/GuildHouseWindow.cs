namespace Ms2.Ui.Hud;

public enum GuildHousePart { None, Panel, Bar, Close, Level, Theme, Picture, Buy, ScrollUp, ScrollDown, ScrollThumb, ScrollTrack }

/// <summary>A part of the window for the guild's house, and which one of its kind.</summary>
public readonly record struct GuildHouseHit(GuildHousePart Part, int Index = 0)
{
    // the generated comparison goes through a comparer per type, which a release build compiles at the first open
    public bool Equals(GuildHouseHit o) => Part == o.Part && Index == o.Index;
    public override int GetHashCode() => (int)Part << 8 ^ Index;
}

[Flags]
public enum GuildHouseDirty { None, Page = 1, Picture = 2, Rows = 4, Look = 8, All = 15 }

/// <summary>
/// The window where a guild's house is chosen, drawn without its movie in the original's layout (symbol GuildHouseUpgrade_dialog): what
/// stands where and what the mouse does. <see cref="GuildHouseModel"/> holds what it shows. It has no engine reference.
/// </summary>
public sealed partial class GuildHouseWindow : IDrawnWindow
{
    public const double Width = 764, Height = 610, BarHeight = 44;
    public const double LevelWidth = 72, ThemeStep = 100, RowStep = 25;
    public const int ShownRows = 5;
    /// <summary>The first level, the first house, and the first row of facilities.</summary>
    public static readonly ChatRect FirstLevel = new(10, 50, LevelWidth, 34), FirstTheme = new(16.5, 85, 130, 99), FirstRow = new(300, 460, 409, 24);
    public static readonly ChatRect Close = new(731, 11, 26, 27), Buy = new(367, 297, 189, 60);
    /// <summary>The frame of the large picture.</summary>
    public const double FrameX = 180, FrameY = 96;

    public GuildHouseModel Model { get; }
    public readonly PictureView Picture = new(FrameX + 11, FrameY + 2, 538, 269);
    public readonly ListScroll Scroll = new();

    public Action Changed { get; set; }
    public Action CloseAsked, WindowDrag, WindowDrop;
    public GuildHouseHit Hover { get; private set; }
    public GuildHouseHit Pressed { get; private set; }

    public GuildHouseWindow()
    {
        Scroll.Place(713, 456, 22, 22, 79);
        Model = new GuildHouseModel
        {
            Size = static () => (Width + 6, Height + 4),        // the movie counts its shadow when it is put into the middle
            Changed = other =>
            {
                if (other) Picture.Reset();
                Scroll.SetRows(Model.House?.Facilities.Count ?? 0, ShownRows);
                if (other) Scroll.MoveTo(0);
                Mark(GuildHouseDirty.All);
            },
        };
        Picture.Moved = () => Mark(GuildHouseDirty.Picture);
        Scroll.Moved = () => Mark(GuildHouseDirty.Rows);
    }

    // ---- what needs drawing

    GuildHouseDirty dirty = GuildHouseDirty.All;
    void Mark(GuildHouseDirty what) { dirty |= what; Changed?.Invoke(); }
    public bool Dirty => dirty != GuildHouseDirty.None;
    public void MarkAll() => Mark(GuildHouseDirty.All);
    public GuildHouseDirty TakeDirty() { var was = dirty; dirty = GuildHouseDirty.None; return was; }
    public void Wake() => MarkAll();

    // ---- what stands where

    static ChatRect Next(in ChatRect first, double x, double y, int i) => first with { X = first.X + x * i, Y = first.Y + y * i };
    public static ChatRect LevelBox(int i) => Next(FirstLevel, LevelWidth, 0, i);
    public static ChatRect ThemeBox(int i) => Next(FirstTheme, 0, ThemeStep, i);
    /// <summary>The place of a shown row, counted from the first one in view.</summary>
    public static ChatRect RowBox(int i) => Next(FirstRow, 0, RowStep, i);
    static readonly ChatRect Panel = new(0, 0, Width, Height), Facts = new(180, 416, 563, 170);

    public GuildHouseHit HitTest(double x, double y)
    {
        if (!Panel.Has(x, y)) return default;
        if (Close.Has(x, y)) return new(GuildHousePart.Close);
        if (y < BarHeight) return new(GuildHousePart.Bar);
        if (Model.House?.Offer != null && Buy.Has(x, y)) return new(GuildHousePart.Buy);
        if (Picture.Has(x, y)) return new(GuildHousePart.Picture);
        for (int i = 0; i < Model.Levels; i++) if (LevelBox(i).Has(x, y)) return new(GuildHousePart.Level, i);
        for (int i = 0; i < Model.Themes.Count; i++) if (ThemeBox(i).Has(x, y)) return new(GuildHousePart.Theme, i);
        return Scroll.PartAt(x, y) switch
        {
            ScrollPart.Up => new(GuildHousePart.ScrollUp), ScrollPart.Down => new(GuildHousePart.ScrollDown),
            ScrollPart.Thumb => new(GuildHousePart.ScrollThumb), ScrollPart.Track => new(GuildHousePart.ScrollTrack), _ => new(GuildHousePart.Panel),
        };
    }

    /// <summary>A press on the part does something now.</summary>
    public bool Takes(GuildHousePart p) => p switch
    {
        GuildHousePart.Buy => Model.CanBuy,
        GuildHousePart.ScrollUp => Scroll.First > 0,
        GuildHousePart.ScrollDown => Scroll.First < Scroll.Last,
        GuildHousePart.ScrollTrack or GuildHousePart.ScrollThumb => Scroll.Last > 0,
        _ => p != GuildHousePart.None,
    };

    /// <summary>The state of a part's picture.</summary>
    public string StateOf(GuildHouseHit h)
    {
        if (!Takes(h.Part)) return "disabled";
        bool over = Hover == h, down = Pressed == h && (over || h.Part == GuildHousePart.ScrollThumb);
        bool on = h.Part == GuildHousePart.Level && h.Index == Model.Level || h.Part == GuildHousePart.Theme && h.Index == Model.Theme;
        return on ? down ? "selected_down" : over ? "selected_over" : "selected_up" : down ? "down" : over ? "over" : "up";
    }

    // ---- the mouse

    bool barTaken;
    string pressedFor;
    public bool Pressing => Pressed.Part != GuildHousePart.None;
    public bool Counting => Scroll.Repeating;
    public void Advance(double dt) => Scroll.Advance(dt, Hover == Pressed);

    void Look(GuildHouseHit hover, GuildHouseHit pressed)
    {
        if (hover == Hover && pressed == Pressed) return;
        (Hover, Pressed) = (hover, pressed);
        Mark(GuildHouseDirty.Look);
    }

    public void MouseMove(double x, double y)
    {
        if (Scroll.Dragging) { Scroll.Drag(y); return; }
        if (Pressed.Part == GuildHousePart.Picture) { Picture.Drag(x, y); return; }
        Look(HitTest(x, y), Pressed);
    }

    public void MouseGone() { LetGo(); Look(default, default); }
    public void PressedOutside() => LetGo();

    void LetGo()
    {
        Scroll.Release();
        Picture.Release();
        if (barTaken) { barTaken = false; WindowDrop?.Invoke(); }
        Look(Hover, default);
    }

    static readonly PressSounds PartSounds = PressSounds.Of(
        (GuildHousePart.None, "no part"), (GuildHousePart.Panel, "the window's picture"), (GuildHousePart.Bar, "the title bar"),
        (GuildHousePart.Picture, "a picture that is dragged"), (GuildHousePart.ScrollTrack, "a scroll bar's track"));
    public PressSounds Sounds => PartSounds;
    public string PressSound(double x, double y) => HitTest(x, y).Part is var p && Takes(p) ? PartSounds[(int)p] : null;

    /// <summary>What a press on the button is for: the house and its price.</summary>
    string For(GuildHousePart p) => p == GuildHousePart.Buy ? Model.House?.Image + Model.House?.Offer : null;

    public void MouseDown(double x, double y)
    {
        MouseMove(x, y);
        if (!Takes(Hover.Part)) return;
        Look(Hover, Hover);
        pressedFor = For(Hover.Part);
        switch (Hover.Part)
        {
            case GuildHousePart.Bar: barTaken = true; WindowDrag?.Invoke(); break;
            case GuildHousePart.Picture: Picture.Take(x, y); break;
            case GuildHousePart.ScrollUp: Scroll.Press(ScrollPart.Up, y); break;
            case GuildHousePart.ScrollDown: Scroll.Press(ScrollPart.Down, y); break;
            case GuildHousePart.ScrollThumb: Scroll.Press(ScrollPart.Thumb, y); break;
            case GuildHousePart.ScrollTrack: Scroll.Press(ScrollPart.Track, y); break;
        }
    }

    public void MouseUp(double x, double y, bool shift = false)
    {
        var from = Pressed;
        LetGo();
        MouseMove(x, y);
        // a press is for the house it began on
        if (from.Part == GuildHousePart.None || Hover != from || For(from.Part) != pressedFor) return;
        Click(from);
    }

    void Click(GuildHouseHit from)
    {
        switch (from.Part)
        {
            case GuildHousePart.Close: CloseAsked?.Invoke(); break;
            case GuildHousePart.Level: Model.PickLevel(from.Index); break;
            case GuildHousePart.Theme: Model.PickTheme(from.Index); break;
            case GuildHousePart.Buy: Model.PickBuy(); break;
        }
    }

    public void RightDown(double x, double y) { }
    public void RightUp(double x, double y) { }

    bool OnRows(double x, double y) => Facts.Has(x, y) && x >= FirstRow.X && y >= FirstRow.Y;

    public bool Wheel(double x, double y, int steps)
    {
        if (HitTest(x, y).Part is GuildHousePart.Picture or GuildHousePart.Buy) { Picture.Zoom(steps); return true; }
        if (!OnRows(x, y)) return false;
        Scroll.Wheel(steps);
        MouseMove(x, y);
        return true;
    }

    /// <summary>How far one step of the wheel moves what lies at a place, 0 where nothing is to scroll.</summary>
    public double WheelRow(double x, double y) => OnRows(x, y) && Scroll.Last > 0 ? RowStep : 0;
}
