using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>A place and a size for the minimap from outside (a screen without a mouse shows a smaller one). <paramref name="Bare"/>:
/// the map alone in its frame, without the title bar and the row of players. Without <paramref name="Names"/> the places have none and
/// the row of players is gone too. <paramref name="Whole"/>: the whole picture, as the held key shows it.</summary>
public sealed record MinimapView(double X, double Y, double Width, double Height, bool Bare = false, bool Names = true, bool Whole = false);

/// <summary>
/// The minimap drawn by the engine in place of its whole movie (ours). <see cref="MinimapController"/> stays the only source of what
/// it shows and of what is sent: it calls the movie's own functions, which this part answers (NativeMinimap.Calls.cs), and gets the
/// movie's callbacks from it. A canvas draws the values here; it is told what changed, so a map that stands still asks for nothing,
/// and a walk moves the picture and the marks without drawing them again. All places, sizes and times are measured on the running
/// movie of both data sets.
/// </summary>
public sealed partial class NativeMinimap : NativeHudPart
{
    // ---- places, in the window's own units

    public const double BaseWidth = 298, BaseHeight = 232, TitleHeight = 33;
    /// <summary>The map's panel starts here without and with the row of players.</summary>
    public const double PanelY = 30, PanelBelowPlayersY = 79;
    /// <summary>The map in its panel: its corner, and what the panel is larger by.</summary>
    public const double MapX = 5, MapY = 4, LessWidth = 10, LessHeight = 11.05;
    /// <summary>The portraits: the first one's place, the way to the next, their size, and what the window is wider than their row.</summary>
    public const double PlayersX = 4, PlayersY = 33, PlayerStep = 43, PlayerRow = 42, PlayerSize = 42, PlayersLess = 41;
    /// <summary>The sliders: where they start under the panel's top, how far their thumb goes and its size.</summary>
    public const double SliderTop = 5, SliderWay = 153, ThumbSize = 12, SliderX = 28.05, SliderStep = 12;
    public const double Grip = 30;
    /// <summary>The highest map takes this share of the stage, less the title and the players.</summary>
    const double StageShare = .8;
    const double Ratio = BaseWidth / (BaseHeight + PanelBelowPlayersY);
    const int WheelSteps = 4;
    const double FrameMs = 1000.0 / 60;
    /// <summary>The panel of the sliders comes and goes in this time.</summary>
    public const double FadeMs = 9 * FrameMs;

    /// <summary>The three zooms of the movie; the first shows the whole picture.</summary>
    public const double WholeZoom = .5, NearZoom = 1.5;

    /// <summary>The marks' layers, from the lowest to the highest.</summary>
    public static readonly string[] Layers =
    {
        "watchtower", "portal", "apartment", "home", "myhome", "enemy", "friendly", "taming_pet", "telescope", "pc", "buddy", "guild", "party",
        "interact", "npc", "shop", "taxi", "triggerobject", "text", "quest_epic", "quest_world", "quest_repeat", "quest_event", "quest_target", MinimapController.PinIcon, "player",
    };
    public static readonly int TextLayer = Array.IndexOf(Layers, "text");

    /// <summary>What has to be drawn again.</summary>
    [Flags]
    public enum Marks
    {
        None = 0,
        /// <summary>The window has another size or form.</summary>
        Window = 1,
        Buttons = 2,
        Sliders = 4,
        /// <summary>The sliders' panel or a list comes or goes: only how strong it shows.</summary>
        Fades = 8,
        Picture = 0x10,
        /// <summary>The picture stands elsewhere or has another size.</summary>
        Field = 0x20,
        /// <summary>Marks came, went or changed their layer.</summary>
        Order = 0x40,
        /// <summary>Single marks changed (<see cref="ChangedMarks"/>).</summary>
        Single = 0x80,
        Tip = 0x100,
        Titles = 0x200,
        Players = 0x400,
        List = 0x800,
        All = 0xfff,
    }

    /// <summary>What the mouse finds beside the marks, the players and the lists' rows.</summary>
    public sealed class Part
    {
        internal Part(string name, string tooltip = null, int align = 0) => (Name, Tooltip, Align) = (name, tooltip, align);
        public string Name { get; }
        internal readonly string Tooltip;
        internal readonly int Align;
        public override string ToString() => Name;
    }

    public static readonly Part Map = new("map"), Title = new("title"), FieldName = new("field name"), Panel = new("panel"),
        Channel = new("channel", "$s_tooltip_minimap_channel", 3), Report = new("report"), World = new("world map", "$s_tooltip_minimap_worldmap", 8),
        Search = new("icon list", "$s_tooltip_minimap_setting", 8), MinMax = new("minimize", "$s_tooltip_minimap_minimize", 8),
        MorePlayers = new("more players", "$s_tooltip_minimap_playerlist", 5), PlayerRowPart = new("players"),
        ZoomIn = new("zoom in", "$s_tooltip_minimap_zoomin", 5), ZoomOut = new("zoom out", "$s_tooltip_minimap_zoomout", 5),
        Resize = new("resize", "$s_tooltip_minimap_resize", 3),
        MapSlider = new("map strength", "$s_tooltip_minimap_mapalpha", 6), BackSlider = new("background strength", "$s_tooltip_minimap_bgalpha", 6);

    /// <summary>The buttons, for a canvas and a check to go through.</summary>
    public static readonly Part[] Buttons = { Channel, Report, World, Search, MinMax, MorePlayers, ZoomIn, ZoomOut };

    readonly MinimapController owner;

    /// <summary>The tooltips of the target bar and the buffs take the numbers above.</summary>
    protected override int TooltipId => -5;

    internal NativeMinimap(UiHost host, MinimapController owner) : base(host, host.Entity)
    {
        this.owner = owner;
        for (int i = 0; i < LayerMarks.Length; i++) { LayerMarks[i] = new(); layerShown[i] = Layers[i] != "friendly"; }
        AddCalls();
        ListenToMouse();
        Channels.ScrollSpeed = () => Host.Model.EffectiveUiScrollSpeed;
        Channels.Moved = () => Mark(Marks.List);
        host.Cursor?.Watch(() => Hovered == FieldName ? CursorDelegate.Move : CursorDelegate.Hand, () => false);
    }

    // ---- state

    public double Width { get; private set; } = BaseWidth;
    /// <summary>The map panel's height, without the title and the players.</summary>
    public double Height { get; private set; } = BaseHeight;
    /// <summary>The movie's zoom: 1 is the picture at the window's own size, <see cref="WholeZoom"/> stands for the whole picture.</summary>
    public double Zoom { get; private set; } = 1;
    public bool WholeMap { get; private set; }
    public bool Minimized { get; private set; }
    /// <summary>A field without a minimap: only the title shows, and it cannot be opened.</summary>
    public bool Forced { get; private set; }
    /// <summary>The large map is shown for the held key.</summary>
    public bool Large { get; private set; }
    public bool PlayersShown { get; private set; } = true;
    public bool ReportShown { get; private set; }
    /// <summary>How strong the background and the picture show, 0 to 100.</summary>
    public double BackAlpha { get; private set; } = 30;
    public double MapAlpha { get; private set; } = 100;
    public string MapName { get; private set; } = "";
    public string ChannelText { get; private set; } = "";
    public MinimapView View { get; private set; }

    public Marks Marked { get; private set; } = Marks.All;

    bool HasPlayerRow => PlayersShown && !Minimized && View is not ({ Bare: true } or { Names: false });
    public bool HasTitle => View is not { Bare: true };
    public bool RowShown => HasPlayerRow;
    public double PanelTop => View is { Bare: true } ? 0 : HasPlayerRow ? PanelBelowPlayersY : PanelY;
    public double PanelBottom => PanelTop + Height;
    /// <summary>The cut the map is drawn in, in the window.</summary>
    public RectD MapCut => new(MapX, PanelTop + MapY, Width - LessWidth, Height - LessHeight);

    double MaxHeight => Math.Max(BaseHeight, StageShare * Host.Player.StageH - PanelBelowPlayersY);
    /// <summary>The width that belongs to a height.</summary>
    static double WidthOf(double height) => Ratio * (height + PanelBelowPlayersY);

    void Mark(Marks what)
    {
        Marked |= what;
        Mark();
    }

    public Marks TakeMarks()
    {
        var m = Marked;
        Marked = Marks.None;
        return m;
    }

    public override void MarkAll() => Mark(Marks.All);

    // ---- the picture and the marks on it

    /// <summary>The field's picture, null for a field without one.</summary>
    public MinimapPicture Picture { get; private set; }
    /// <summary>The picture's corner in the panel, and how large it is drawn.</summary>
    public double FieldX { get; private set; }
    public double FieldY { get; private set; }
    public double Scale { get; private set; } = 1;

    /// <summary>The marks by layer, each from the lowest to the highest.</summary>
    public List<MinimapMarker>[] LayerMarks { get; } = new List<MinimapMarker>[Layers.Length];
    readonly bool[] layerShown = new bool[Layers.Length];
    /// <summary>Whether the icon list has the layer shown.</summary>
    public bool LayerShown(int layer) => layerShown[layer];
    /// <summary>The marks of a layer the map does not know: only their labels show.</summary>
    public List<MinimapMarker> LooseMarks { get; } = new();
    /// <summary>The marks with a label, and those with a guide arrow, the newest last.</summary>
    public List<MinimapMarker> Labels { get; } = new();
    public List<MinimapMarker> Guides { get; } = new();
    /// <summary>The single marks that changed; the canvas empties it.</summary>
    public List<MinimapMarker> ChangedMarks { get; } = new(64);

    internal void Tell(MinimapMarker m, MinimapMarker.Changes what)
    {
        if (!m.Listed) { m.Listed = true; ChangedMarks.Add(m); }
        hoverStale = true;
        Mark(Marks.Single);
    }

    /// <summary>The canvas has taken the changed marks.</summary>
    public void ChangesTaken()
    {
        foreach (var m in ChangedMarks) m.Listed = false;
        ChangedMarks.Clear();
    }

    internal void PlaceField(double x, double y)
    {
        if (x == FieldX && y == FieldY) return;
        (FieldX, FieldY) = (x, y);
        hoverStale = true;
        Mark(Marks.Field);
    }

    /// <summary>A mark's place in the panel.</summary>
    public (double X, double Y) PlaceIn(MinimapMarker m) => (FieldX + m.X * Scale, FieldY + m.Y * Scale);

    /// <summary>Whether a mark's own picture shows.</summary>
    public bool Shows(MinimapMarker m) => m.Visible && m.Layer >= 0 && layerShown[m.Layer];

    /// <summary>The window's size, the zoom or the mode changed: the picture's size goes by all three, and the controller hears where
    /// the map's middle is (OnUpdateCenter).</summary>
    void Refit()
    {
        double w = Width - LessWidth, h = Height - LessHeight, fit = w / (BaseWidth - LessWidth);
        double scale = WholeMap && Picture is { Width: > 0, Height: > 0 } p ? Math.Min(w / p.Width, h / p.Height) : fit * Zoom;
        if (scale != Scale) { Scale = scale; hoverStale = true; Mark(Marks.Field); }
        if (WholeMap && Picture is { } whole)
        {
            double wide = whole.Width * Scale, high = whole.Height * Scale;
            PlaceField(MapX + (w - Up(wide)) / 2, MapY + (h > high + 1e-6 ? (h - Up(high)) / 2 : 0));
        }
        Send("OnUpdateCenter", MapX + w / 2, MapY + h / 2, fit * Zoom);
        owner.Recentre();
    }

    /// <summary>The whole map is centred by its size in full units.</summary>
    static double Up(double size) => Math.Ceiling(size - 1e-6);

    void SetSize(double height, double width)
    {
        if (height == Height && width == Width) return;
        double right = Entity.x + Width;
        (Height, Width) = (height, width);
        if (View == null) Entity.x = right - Width;
        WindowChanged();
    }

    /// <summary>The window has another form: everything takes its place anew.</summary>
    void WindowChanged()
    {
        // a place from outside keeps its height when the row of players comes or goes in it
        double height = View is { Bare: false } v && !Minimized ? v.Height - PanelTop : Height;
        bool fits = height == Height;
        Height = height;
        ScrollPlayers(0);
        Mark(Marks.Window | Marks.Buttons | Marks.Sliders | Marks.Field | Marks.Titles | Marks.Players | Marks.List | Marks.Tip);
        hoverStale = true;
        HitsChanged();
        if (!fits) Refit();
    }

    // ---- what the controller hears (the movie's callbacks)

    AsMovieClip Entity => (AsMovieClip)Host.Entity;

    void Send(string name, params object[] args)
    {
        var all = new object[args.Length + 1];
        all[0] = name;
        for (int i = 0; i < args.Length; i++) all[i + 1] = Host.ToAs(args[i]);
        Host.Player.External?.Invoke(Host.Player.HostId, all);
    }

    // ---- modes

    void SetZoom(double zoom, bool whole, bool tell = false)
    {
        (Zoom, WholeMap) = (whole ? WholeZoom : zoom, whole);
        Mark(Marks.Buttons | Marks.Field);
        if (tell) Send("OnChangeMode", WholeMap);     // before the middle: the controller centres the picture by the mode it knows
        Refit();
    }

    /// <summary>One of the movie's three zooms, by the nearest.</summary>
    void SetMovieZoom(double zoom, bool whole)
    {
        bool all = whole || zoom < (WholeZoom + 1) / 2;
        SetZoom(zoom >= (1 + NearZoom) / 2 ? NearZoom : 1, all, tell: true);
    }

    /// <summary>The next zoom in (1) or out (-1), as the two buttons do.</summary>
    public void StepZoom(int way)
    {
        if (!CanZoom(way)) return;
        if (owner.WheelZoom && !Large) { owner.StepZoomBy(way); return; }
        double next = way > 0 ? (WholeMap ? 1 : NearZoom) : Zoom > 1 ? 1 : WholeZoom;
        SetMovieZoom(next, next == WholeZoom);
    }

    public bool CanZoom(int way) => way < 0 ? !WholeMap : WholeMap || Zoom < (owner.WheelZoom ? MinimapController.MaxZoom : NearZoom);

    /// <summary>The option for the wheel changed: the movie's three zooms count again without it.</summary>
    internal void WheelZoomChanged()
    {
        Mark(Marks.Buttons);
        if (!owner.WheelZoom && !Large) SetMovieZoom(Math.Min(Zoom, NearZoom), WholeMap);
    }

    /// <summary>The window one step larger (1) or smaller (-1), as the wheel does.</summary>
    public void StepSize(int way)
    {
        if (Large || Minimized || View != null) return;
        double max = MaxHeight, next = Math.Clamp(Math.Round(Height + way * (max - BaseHeight) / WheelSteps), BaseHeight, max), height = Math.Round(next);
        if (height == Height) return;
        SetSize(height, Math.Round(WidthOf(next)));
        Refit();
        Send("OnWheelStepChange");
    }

    public void SetMinimized(bool minimized)
    {
        if (Forced || minimized == Minimized) return;
        Minimized = minimized;
        CloseList();
        WindowChanged();
        Send("OnToggleMode", minimized);
    }

    // what the held key's large map goes back to
    double keptHeight, keptWidth, keptZoom;
    bool keptWhole, keptMinimized;

    void ShowLarge()
    {
        if (Large || Forced) return;
        (keptHeight, keptWidth, keptZoom, keptWhole, keptMinimized) = (Height, Width, Zoom, WholeMap, Minimized);
        EndDrag();
        Large = true;
        if (Minimized) { Minimized = false; Send("OnToggleMode", false); }
        double max = MaxHeight;
        if (View == null) SetSize(max, WidthOf(max));
        WindowChanged();
        SetZoom(WholeZoom, true, tell: true);
    }

    void EndLarge()
    {
        if (!Large) return;
        Large = false;
        if (View == null) SetSize(keptHeight, keptWidth);
        if (keptMinimized) { Minimized = true; Send("OnToggleMode", true); }
        WindowChanged();
        SetZoom(keptZoom, keptWhole, tell: true);
    }

    /// <summary>Gives the minimap a place and a size of its own, or (null) back to the corner of the stage and the size it had.</summary>
    public void Show(MinimapView view)
    {
        if (view == View) return;
        EndLarge();
        EndDrag();
        if (View == null) (ownHeight, ownWidth, ownMinimized) = (Height, Width, Forced ? forcedFrom : Minimized);
        View = view;
        Minimized = Forced || view == null && ownMinimized;     // not told: the controller keeps the player's own choice
        closeAsked = false;
        (Height, Width) = view == null ? (ownHeight, ownWidth) : (view.Bare ? view.Height : view.Height - PanelTop, view.Width);
        Align(Host.Player.StageW);
        CloseList();
        WindowChanged();
        Refit();
        if (view is { Whole: true }) ShowLarge();
    }

    double ownHeight, ownWidth;
    bool ownMinimized, closeAsked;

    /// <summary>The minimize button of a view from outside asks who gave the view to take it away; true once for each press.</summary>
    public bool TakeClose()
    {
        bool asked = closeAsked;
        closeAsked = false;
        return asked;
    }

    /// <summary>In the stage's upper right corner, or where it was told to be.</summary>
    internal void Align(double stageWidth)
    {
        Entity.x = View?.X ?? stageWidth - Width;
        Entity.y = View?.Y ?? 0;
    }

    /// <summary>The stage has another size: the largest map goes by its height.</summary>
    void StageChanged()
    {
        EndLarge();
        double max = MaxHeight;
        if (View != null)
        {
            if (ownHeight > max) (ownHeight, ownWidth) = (max, WidthOf(max));
            return;
        }
        if (Height <= max) return;
        SetSize(max, WidthOf(max));
        Refit();
    }

    // ---- time

    /// <summary>How far the sliders' panel is there, 0 to 1.</summary>
    public double SlidersShown { get; private set; }
    bool slidersGo;
    /// <summary>How strong the sliders' panel shows: it comes evenly and goes slowly first.</summary>
    public double SlidersAlpha => slidersGo ? 1 - (1 - SlidersShown) * (1 - SlidersShown) : SlidersShown;
    /// <summary>The time the open list and the mark's tooltip have been there, in the movie's frames; a list that goes runs on from
    /// <see cref="ListFrames"/> to <see cref="ListGone"/>.</summary>
    public int ListFrame { get; private set; }
    public int TipFrame { get; private set; }
    public const int ListFrames = 20, ListGone = 27;
    const int TipFrames = 11;
    double listMs, tipMs;
    ulong last;

    bool SlidersWanted => mouseInside && !Minimized && HasTitle || drag is DragOf.MapSlider or DragOf.BackSlider;

    /// <summary>Lets time pass; nothing to do unless something comes or goes, or the marks moved under a mouse that stands still.</summary>
    internal void Advance(ulong nowMs)
    {
        double ms = last == 0 || nowMs < last ? 0 : Math.Min(nowMs - last, 100);
        last = nowMs;
        double want = SlidersWanted ? 1 : 0;
        if (Minimized && SlidersShown != 0) { SlidersShown = 0; Mark(Marks.Fades); HitsChanged(); }
        else if (SlidersShown != want)
        {
            bool was = SlidersShown > 0;
            slidersGo = want < SlidersShown;
            SlidersShown = want > SlidersShown ? Math.Min(1, SlidersShown + ms / FadeMs) : Math.Max(0, SlidersShown - ms / FadeMs);
            Mark(Marks.Fades);
            if (was != SlidersShown > 0) hoverStale = true;
        }
        if (listGoes || Open != null && ListFrame < ListFrames)
        {
            listMs += ms;
            int f = Math.Min(listGoes ? ListGone : ListFrames, (int)(listMs / FrameMs));
            if (f != ListFrame) { ListFrame = f; Mark(Marks.Fades); }
            if (listGoes && f == ListGone) { listGoes = false; Mark(Marks.List); }
        }
        if (Tip != null && TipFrame < TipFrames) { tipMs += ms; int f = Math.Min(TipFrames, (int)(tipMs / FrameMs)); if (f != TipFrame) { TipFrame = f; Mark(Marks.Fades); } }
        if (Channels.Repeating) Channels.Advance(ms / 1000, ScrollPartUnderMouse() is ScrollPart.Up or ScrollPart.Down);
        if (hoverStale) { hoverStale = false; if (mouseInside) { Hover(); TipFollows(); } }
    }
}
