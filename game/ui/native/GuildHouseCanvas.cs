using Godot;
using Ms2.Quest;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>The window for the guild's house drawn natively: the picture of <see cref="GuildHouseWindow"/>.</summary>
public sealed partial class GuildHouseCanvas : GuildCanvasBase
{
    public const string Movie = "uiguildhouseupgradedialog";
    const string Dialog = "GuildHouseUpgrade_dialog", Facts = Dialog + "/m_houseInfo", Tab = "export_btn_tab", Exit = "export_btn_exit", Theme = "house_theme_renderer",
        Row = "guild_house_facility_renderer", Buy = "houseUpgradeUpgrade", ThemeTrack = "UIGuildHouseUpgradeDialog_scroll_tab/track";
    static readonly BarSet Bar = new("houseUpgrade_scroll", 22);
    static readonly StringName NodeName = "GuildHouseCanvas";
    /// <summary>The house stands over the row's ground and under its light and its frame.</summary>
    const int PictureDepth = 2;
    static readonly Vector2 FactsAt = At(180, 416), FrameAt = At(GuildHouseWindow.FrameX, GuildHouseWindow.FrameY), ThemePicture = At(18, 2);
    const float ThemePictureSize = 95;

    readonly GuildHouseWindow win;
    /// <summary>What it draws (for the scripted runs).</summary>
    public GuildHouseWindow Window => win;
    DrawLayer back, photo, over, page, rows;
    Part close, buy;
    Part[] bar;
    readonly List<Part> levels = new(), themes = new();
    DrawLayer levelBox, themeBox;

    public GuildHouseCanvas(GuildHouseWindowHost host, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, host, host.Window, assets, art, image, missing)
    {
        win = host.Window;
        Name = NodeName;
    }

    static NativePicture Under(NativePictures p, int frame) => p.Part(Theme, "under", Unnamed_, frame, Transform2D.Identity, to: PictureDepth - 1);
    static NativePicture Over(NativePictures p, int frame) => p.Part(Theme, "over", Unnamed_, frame, Transform2D.Identity, from: PictureDepth + 1);
    static readonly Transform2D TrackPlace = Scaled(.8, 51.5);

    /// <summary>Everything the window can show.</summary>
    public static void Ask(NativePictures p)
    {
        Own(p, Dialog); Own(p, Facts); ViewerFrame(p); ViewerHints(p);
        p.Get(ThemeTrack, 0, TrackPlace);
        Rests(p, Tab, f => Own(p, Tab, f));      // without the marks for something new
        foreach (string s in new[] { Exit, Buy, Bar.Up, Bar.Down, Bar.Thumb }) Rests(p, s);
        p.Get(Bar.Track);
        Rests(p, Theme, f => { Under(p, f); Over(p, f); });
    }

    protected override void Make()
    {
        back = NewLayer();
        photo = NewLayer();
        over = NewLayer();
        page = NewLayer();
        rows = NewLayer();
        levelBox = NewLayer();
        themeBox = NewLayer();
        close = NewPart(Exit, 0, p => DrawPicture(p.Layer, pics.Get(Exit, p.Frame), At(GuildHouseWindow.Close.X, GuildHouseWindow.Close.Y)));
        buy = NewPart(Buy, 0, DrawBuy);
        bar = new[]
        {
            NewPart(Bar.Track, (int)GuildHousePart.ScrollTrack, DrawBar), NewPart(Bar.Up, (int)GuildHousePart.ScrollUp, DrawBar),
            NewPart(Bar.Down, (int)GuildHousePart.ScrollDown, DrawBar), NewPart(Bar.Thumb, (int)GuildHousePart.ScrollThumb, DrawBar),
        };
    }

    protected override void Fill()
    {
        var d = win.TakeDirty();
        if (!Filled)
        {
            d = GuildHouseDirty.All;
            Ground(back, Dialog, Vector2.Zero);
            DrawPicture(back, pics.Get(ThemeTrack, 0, TrackPlace), At(152, 84));
            Ground(back, Facts, FactsAt);
            DrawPicture(back, ViewerFrame(pics), FrameAt);
            DrawPicture(over, ViewerHints(pics), FrameAt);
        }
        bool pageToo = (d & GuildHouseDirty.Page) != 0;
        if (pageToo) DrawPage();
        if ((d & (GuildHouseDirty.Page | GuildHouseDirty.Picture)) != 0) { photo.Clear(); DrawView(photo, win.Picture, win.Model.House?.Image); }
        if ((d & (GuildHouseDirty.Page | GuildHouseDirty.Rows)) != 0) DrawRows();
        ShowParts(levels, win.Model.Levels, GuildHousePart.Level, pageToo);
        ShowParts(themes, win.Model.Themes.Count, GuildHousePart.Theme, pageToo);
        Show(close, win.StateOf(new(GuildHousePart.Close)));
        if (win.Model.House?.Offer == null) Hide(buy); else ShowAgain(buy, win.StateOf(new(GuildHousePart.Buy)), pageToo);
        foreach (var p in bar)
            if (p.Index == (int)GuildHousePart.ScrollThumb && win.Scroll.Last == 0) Hide(p);
            else ShowAgain(p, win.StateOf(new((GuildHousePart)p.Index)), (d & (GuildHouseDirty.Page | GuildHouseDirty.Rows)) != 0);
    }

    void ShowAgain(Part p, string state, bool again)
    {
        if (again || p.State != state) Show(p, state);
    }

    void ShowParts(List<Part> parts, int count, GuildHousePart kind, bool again)
    {
        while (parts.Count < count)
            parts.Add(kind == GuildHousePart.Level ? NewPart(Tab, parts.Count, DrawLevel, NewLayer(levelBox)) : NewPart(Theme, parts.Count, DrawTheme, NewLayer(themeBox)));
        for (int i = 0; i < parts.Count; i++)
            if (i < count) ShowAgain(parts[i], win.StateOf(new(kind, i)), again);
            else if (parts[i].State != null) Hide(parts[i]);
    }

    void DrawPage()
    {
        page.Clear();
        if (win.Model.House is not { } house) return;
        One(page, Dialog, "m_themeTitle", house.Name, Vector2.Zero);
        One(page, Facts, "m_areaText", house.Area, FactsAt);
    }

    void DrawRows()
    {
        rows.Clear();
        if (win.Model.House is not { } house) return;
        for (int i = 0; i < GuildHouseWindow.ShownRows && win.Scroll.First + i < house.Facilities.Count; i++)
            Facilities(rows, Row, house.Facilities[win.Scroll.First + i], At(GuildHouseWindow.RowBox(i).X, GuildHouseWindow.RowBox(i).Y));
    }

    void DrawLevel(Part p)
    {
        var (box, picture) = (GuildHouseWindow.LevelBox(p.Index), Own(pics, Tab, p.Frame));
        DrawPicture(p.Layer, picture, At(box.X, box.Y));
        One(p.Layer, Named(picture, TextField), ClientFormat.Format(assets.Str("$s_common_step"), p.Index + 1), At(box.X, box.Y));
    }

    void DrawTheme(Part p)
    {
        var box = GuildHouseWindow.ThemeBox(p.Index);
        var at = At(box.X, box.Y);
        DrawPicture(p.Layer, Under(pics, p.Frame), at);
        DrawImage(p.Layer, win.Model.Themes[p.Index].Image, at + ThemePicture, ThemePictureSize, ThemePictureSize);
        DrawPicture(p.Layer, Over(pics, p.Frame), at);
    }

    void DrawBuy(Part p)
    {
        var (at, picture) = (At(GuildHouseWindow.Buy.X, GuildHouseWindow.Buy.Y), pics.Get(Buy, p.Frame));
        DrawPicture(p.Layer, picture, at);
        Lines(p.Layer, Named(picture, TextField), win.Model.House?.Offer ?? "", at, middle: true);
    }

    void DrawBar(Part p)
    {
        var s = win.Scroll;
        double y = (GuildHousePart)p.Index switch
        {
            GuildHousePart.ScrollUp => s.Y, GuildHousePart.ScrollDown => s.Y + s.Arrow + s.Track, GuildHousePart.ScrollThumb => s.ThumbY, _ => s.Y + s.Arrow,
        };
        double tall = (GuildHousePart)p.Index switch { GuildHousePart.ScrollThumb => s.ThumbHeight, GuildHousePart.ScrollTrack => s.Track, _ => s.Arrow };
        DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame, Scaled(1, tall / s.Arrow)), At(s.X, y));
    }
}
