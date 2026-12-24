using Godot;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The world map drawn natively: the picture of <see cref="WorldMapWindowHost"/>'s window (<see cref="NativeWindowCanvas"/>). The map
/// itself is <see cref="MapPainter"/>'s; here are the frame, the buttons over the map and the list beside it.
/// </summary>
public sealed partial class WorldMapCanvas : NativeWindowCanvas
{
    public const string Movie = "uiworldmapdialog";
    const string Dialog = "WorldMapDialog", Popup = Dialog + "/m_setting", Box = "export_checkbox_white", Ok = "export_btn_type_d_a", Radio = "export_radio_white_2", Pin = "worldmapicon_mypc",
        World = "btn_worldmap_word_select_mapleworld", Tab = "btn_worldmap_sub_select", Count = "AirTaxiTicketCount", Field = "mapSearch_textinput_autocomplete", Magnifier = "export_btn_search",
        Info = "worldmap_search_info", ListThumb = "worldmap_search_thumb", TitleRow = "worldmap_search_map_title", FishingRow = "worldmap_search_fishing_title", Heading = "worldmap_search_category",
        HeadingSign = Heading + "/icon", Row = "worldmap_search_result", RowTaxi = "btn_worldmap_cashTaxi", RowSign = "btn_worldmap_infoicon_", Missions = "worldmap_field_mission",
        Toggle = "export_btn_type_b_125", Prev = "export_btn_page_prev", Next = "export_btn_page_next", Take = "export_btn_type_d_b", TakeLight = "export_effect_particle3",
        Attack = Dialog + "/m_missionAttack", AttackButton = "UIWorldMapDialog_fla.worldmap_mission_27", Fortress = "UIWorldMapDialog_fla.RadarButtonBox_33", FortressButton = "UIWorldmapDialog_SkyFortressButton";
    const int WorldFrames = 120, Radios = WorldMapState.Modes;
    static readonly StringName NodeName = "WorldMapCanvas";
    static readonly string[] RowSigns = { "dungeon", "dungeon_raid", "cashTaxi" };

    readonly WorldMapWindow win;
    readonly WorldMapWindowHost host;
    readonly Part[] tabs = new Part[3], radios = new Part[Radios], rows = new Part[WorldMapWindow.ShownRows], rowButtons = new Part[WorldMapWindow.ShownRows], checks = new Part[WorldMapState.Filters];
    DrawLayer back, view, light, lightSweep, front, world, worldLight, modes, tickets, search, field, listTrack, missions, slot, missionLight, attack, fortress, popup;
    Part settings, locate, close, magnifier, thumb, toggle, prev, next, take, attackSign, fortressButton, ok;
    MapPainter map;

    public WorldMapCanvas(WorldMapWindowHost host, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, host, host.Window, assets, art, image, missing)
    {
        (this.host, win) = (host, host.Window);
        Name = NodeName;
        win.RowTextWidth = text => TextWidth(RowText(false), text);
    }

    /// <summary>The map of the window, for a check.</summary>
    public MapPainter Map => map;

    static Vector2 At(double x, double y) => new((float)x, (float)y);
    static Transform2D Scaled(double x, double y) => new(new Vector2((float)x, 0), new Vector2(0, (float)y), Vector2.Zero);
    static readonly Transform2D RadioPlace = Scaled(1.293, 1), LastRadioPlace = Scaled(1.121, 1), CheckPlace = Scaled(1.917, 1.129), FieldPlace = Scaled(4.233, 1), TakePlace = Scaled(2.571, 1),
        LightPlace = Scaled(1.957, 1.957), PinPlace = Scaled(1.27, 1.27);

    // ---- the pictures

    static readonly Func<string, string, bool> Unnamed = static (n, c) => n is null && c != Efc, All = static (_, _) => true, NoText = static (n, _) => n is null;
    static NativePicture BackOf(NativePictures p) => p.Part(Dialog, "back", Unnamed, 0, Transform2D.Identity, null, int.MinValue, 2);
    internal static NativePicture MapGround(NativePictures p) => p.Part(Dialog, "ground", All, 0, Transform2D.Identity, "m_bg");
    static NativePicture FrontOf(NativePictures p) => p.Part(Dialog, "front", Unnamed, 0, Transform2D.Identity, null, 10, 10);
    static NativePicture ModesBack(NativePictures p) => p.Part(Dialog, "modes", static (n, _) => n == "m_bgRadio", 0, Transform2D.Identity);
    static NativePicture SettingsBack(NativePictures p) => p.Part(Dialog, "settings", static (n, _) => n == "m_settingBg", 0, Transform2D.Identity);
    static NativePicture ListBack(NativePictures p) => p.Part(Dialog, "list", Unnamed, 0, Transform2D.Identity, null, 50, 50);
    static NativePicture PopupBack(NativePictures p) => p.Part(Popup, "back", static (n, _) => n is null or "bg", 0, Transform2D.Identity);
    static NativePicture MissionsBack(NativePictures p) => p.Part(Missions, "back", static (n, _) => n is null or "m_bgRadio", 0, Transform2D.Identity);
    static NativePicture AttackBack(NativePictures p) => p.Part(Attack, "back", static (n, c) => n is null && c != AttackButton, 0, Transform2D.Identity);
    static NativePicture FortressBack(NativePictures p) => p.Part(Fortress, "back", static (n, _) => n == "m_bgRadio", 0, Transform2D.Identity);
    /// <summary>A tab without its sign for something new, which the map never shows.</summary>
    static NativePicture TabOf(NativePictures p, int frame) => p.Part(Tab, "tab", static (n, _) => n != "m_new", frame, Transform2D.Identity);
    static NativePicture TrackOf(NativePictures p) => p.Part(Info, "track", static (n, _) => n is null, 0, Transform2D.Identity);

    public static void Ask(NativePictures p)
    {
        AskTitleLight(p);
        BackOf(p); MapGround(p); FrontOf(p); ModesBack(p); SettingsBack(p); ListBack(p); PopupBack(p); MissionsBack(p); AttackBack(p); FortressBack(p); TrackOf(p);
        for (int f = 0; f < WorldFrames; f++) p.Get(World, p.State(World, "selected_up").End, Transform2D.Identity, f);
        foreach (string s in new[] { "export_btn_exit", Ok, Magnifier, "worldmap_setting", ListThumb, Row, RowTaxi, Toggle, Prev, Next, AttackButton, FortressButton }) Rests(p, s);
        foreach (string s in RowSigns) Rests(p, RowSign + s);
        Rests(p, Tab, f => TabOf(p, f));
        Rests(p, Radio, f => { p.Get(Radio, f); p.Get(Radio, f, RadioPlace); p.Get(Radio, f, LastRadioPlace); });
        Rests(p, Box, f => { p.Get(Box, f); p.Get(Box, f, CheckPlace); });
        Rests(p, Take, f => { p.Get(Take, f); p.Get(Take, f, TakePlace); });
        Rests(p, Field, f => p.Get(Field, f, FieldPlace));
        foreach (string sign in p.Timeline(HeadingSign).Labels.Keys) p.Get(HeadingSign, p.State(HeadingSign, sign).End);
        for (int f = 0; f < p.Timeline(TakeLight).Frames; f++) p.Get(TakeLight, f, LightPlace);
        foreach (string s in new[] { "export_label_title", TitleRow, FishingRow, Heading, Count, Pin, Field, Missions, Attack, Fortress }) p.Get(s);
        p.Get(Pin, 0, PinPlace);
        Only(p, "export_slot", "m_defaultSlotBg");
        Only(p, Dialog, "m_settingTxt");
        foreach (string s in Ms2.Ui.Hud.BagSlotLook.Symbols) p.Get(s);
        MapPainter.Ask(p);
    }

    PictureText Named(NativePicture p, string name)
    {
        foreach (var t in p.Texts) if (t.Name == name) return t;
        pics.Fail("no text field " + name);
        return new PictureText(name, new Rect2(0, 0, 1, 1), default, Vector2.One, new PaintStyle(null, null), "");
    }

    static PictureText Within(PictureText t, double x, double y, double width) => t with { Rect = new Rect2(At(x, y), new Vector2((float)width, t.Rect.Size.Y)) };
    /// <summary>A one-line text at its own place, or smaller and in the middle of its field's height when it is wider than its room.</summary>
    void DrawFitted(DrawLayer l, PictureText t, string s, Vector2 at, float? room = null, Color? color = null)
    {
        float has = room ?? t.Rect.Size.X - 4;
        bool small = TextWidth(t, s) > has;
        // the smaller line stands halfway down the line it takes the place of
        if (small) t = t with { Rect = t.Rect with { Size = new Vector2(t.Rect.Size.X, (float)Math.Min(t.Rect.Size.Y, TextMeasure.LineHeight(t.Style.FontClass, t.Style.Size, 0) * t.Scale.Y + 4)) } };
        DrawTextWithin(l, t, s, at, has, color, small);
    }

    /// <summary>A text on as many lines as its field has room for, made smaller only when that is not enough, halfway down the field.</summary>
    void DrawLines(DrawLayer l, PictureText t, string s, Vector2 at) => DrawRich(l, t with { Style = t.Style.Wrapped() }, s, at, null, true, true, true);

    // ---- layers, from the back to the front

    protected override void Make()
    {
        back = NewLayer();
        view = NewLayer();
        RenderingServer.CanvasItemSetCustomRect(view.Id, true, new Rect2(At(win.View.Left, win.View.Top), At(win.View.Width, win.View.Height)));
        RenderingServer.CanvasItemSetClip(view.Id, true);
        map = new MapPainter(this, pics, text, assets, win, view);
        light = NewLayer();
        lightSweep = NewLayer(true);
        front = NewLayer();
        close = Button("export_btn_exit", WorldMapSpot.Close);
        world = NewLayer();
        worldLight = NewLayer(true);
        for (int i = 0; i < tabs.Length; i++) tabs[i] = NewPart(Tab, i, DrawTab);
        modes = NewLayer();
        settings = Button("worldmap_setting", WorldMapSpot.Settings);
        for (int i = 0; i < radios.Length; i++) radios[i] = NewPart(Radio, i, DrawRadio);
        locate = NewPart(Pin, 0, p => DrawPicture(p.Layer, pics.Get(Pin, 0, PinPlace), At(WorldMapWindow.LocateX, WorldMapWindow.LocateY)));
        tickets = NewLayer();
        search = NewLayer();
        listTrack = NewLayer();
        for (int i = 0; i < rows.Length; i++) rows[i] = NewPart(Row, i, DrawRow);
        for (int i = 0; i < rows.Length; i++) rowButtons[i] = NewPart(RowTaxi, i, DrawRowButton);
        thumb = NewPart(ListThumb, 0, p => DrawPicture(p.Layer, pics.Get(ListThumb, p.Frame), At(WorldMapWindow.ListX + 384.7, win.List.ThumbY)));
        field = NewLayer();
        magnifier = Button(Magnifier, WorldMapSpot.SearchButton);
        missions = NewLayer();
        toggle = NewPart(Toggle, 0, DrawToggle);
        slot = NewLayer();
        MakeGlow();
        next = Button(Next, WorldMapSpot.RewardNext);
        prev = Button(Prev, WorldMapSpot.RewardPrev);
        take = NewPart(Take, 0, DrawTake);
        missionLight = NewLayer();
        attack = NewLayer();
        attackSign = NewPart(AttackButton, 0, DrawAttack);
        fortress = NewLayer();
        fortressButton = NewPart(FortressButton, 0, p => DrawPicture(p.Layer, pics.Get(FortressButton, p.Frame), At(27 + 29, 847 + 42)));
        popup = NewLayer();
        for (int i = 0; i < checks.Length; i++) checks[i] = NewPart(Box, i, DrawCheck);
        ok = NewPart(Ok, 0, DrawOk);
    }

    Part Button(string symbol, WorldMapSpot spot)
    {
        var (x, y, _, _) = win.Box(new(spot));
        return NewPart(symbol, (int)spot, p => DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame), At(x, y)));
    }

    // a fifteen unit letter, the smallest but a few, stays about thirteen pixels high
    internal const float LeastLetters = .85f;
    protected override float LeastUnit => LeastLetters;
    protected override void LettersGrown(float by) => host.GrowSearch(by);

    protected override void Fill()
    {
        var d = win.TakeDirty();
        uint changed = win.TakeRows();
        if (!Filled) DrawTitleLight(light, lightSweep);
        if ((d & WorldMapDirty.Frame) != 0) { DrawFrame(); DrawAttacks(); }
        if ((d & WorldMapDirty.View) != 0 || !Filled) map.Place();
        if ((d & WorldMapDirty.Fields) != 0) map.Fields();
        else if ((d & WorldMapDirty.Marks) != 0) map.Marks();
        if ((d & WorldMapDirty.Flying) != 0) map.Flying();
        else if ((d & WorldMapDirty.View) != 0) map.PlaceFlying();
        if ((d & (WorldMapDirty.Fields | WorldMapDirty.Lit)) != 0) map.Lit(win.FieldOf(win.Hover), win.Hover.Mark, win.Pressed == win.Hover, true);
        if ((d & WorldMapDirty.World) != 0) DrawWorlds();
        if ((d & WorldMapDirty.Radio) != 0) DrawModes();
        if ((d & (WorldMapDirty.Buttons | WorldMapDirty.Radio)) != 0) DrawButtons();
        if ((d & WorldMapDirty.Tickets) != 0) DrawTickets();
        if ((d & WorldMapDirty.Search) != 0) DrawSearch();
        if (changed != 0) DrawRows(changed);
        if ((d & WorldMapDirty.ListBar) != 0) if (win.List.Last == 0) Hide(thumb); else Show(thumb, StateOf(new(WorldMapSpot.ListThumb)));
        if ((d & WorldMapDirty.Missions) != 0) DrawMissions();
        if ((d & WorldMapDirty.Fortress) != 0) DrawFortress();
        if ((d & WorldMapDirty.Panel) != 0) DrawPopup();
    }

    protected override bool Moves => map != null && map.Moves;
    protected override void Move(double delta) => map.Move(delta);

    public override void _ExitTree() => map?.Release();

    string StateOf(WorldMapHit h, bool enabled = true) => !enabled ? "disabled" : win.Hover != h ? win.Pressed == h && h.Part == WorldMapSpot.ListThumb ? "down" : "up" : win.Pressed == h ? "down" : "over";
    string StateOf(WorldMapHit h, bool selected, bool enabled) => (selected ? "selected_" : "") + StateOf(h, enabled);

    // ---- the frame

    void DrawFrame()
    {
        back.Clear(); front.Clear(); listTrack.Clear();
        DrawPicture(back, BackOf(pics), Vector2.Zero);
        DrawPicture(back, MapGround(pics), Vector2.Zero);
        DrawPicture(front, FrontOf(pics), Vector2.Zero);
        var title = Named(pics.Get("export_label_title"), "textField");
        DrawText(front, Within(title, title.Rect.Position.X, title.Rect.Position.Y, title.Rect.Size.X * 2.333), assets.Str("$s_gamemenu_btn_worldmap"), pics.PlaceOf(Dialog, "m_title") ?? At(78, 19));
        DrawPicture(listTrack, ListBack(pics), Vector2.Zero);
        DrawPicture(listTrack, TrackOf(pics), At(WorldMapWindow.ListX, WorldMapWindow.ListY));
    }

    /// <summary>The button of the world the islands are in: it stays lit, and a light runs along it by itself.</summary>
    void DrawWorlds()
    {
        world.Clear(); worldLight.Clear();
        var at = At(WorldMapWindow.WorldX, WorldMapWindow.WorldY);
        int rest = pics.State(World, "selected_up").End;
        var still = pics.Get(World, rest, Transform2D.Identity, 0);
        for (int f = 0; f < WorldFrames; f++)
        {
            var pic = pics.Get(World, rest, Transform2D.Identity, f);
            RenderingServer.CanvasItemAddAnimationSlice(world.Id, WorldFrames / Fps, f / Fps, (f + 1) / Fps);
            DrawPicture(world, pic, at);
            if (!pic.HasAdd) continue;
            RenderingServer.CanvasItemAddAnimationSlice(worldLight.Id, WorldFrames / Fps, f / Fps, (f + 1) / Fps);
            DrawPicture(worldLight, pic, at, true);
        }
        RenderingServer.CanvasItemAddAnimationSlice(world.Id, 1, 0, 1);
        DrawFitted(world, Named(still, "textField"), assets.Str("$s_worldmap_btn_normalworld"), at);
        for (int i = 0; i < tabs.Length; i++)
            if (i >= win.Islands) Hide(tabs[i]); else Show(tabs[i], StateOf(new(WorldMapSpot.Island, i), i == win.ShownIsland, true));
    }

    void DrawTab(Part p)
    {
        var at = At(WorldMapWindow.TabX + p.Index * WorldMapWindow.TabStep, WorldMapWindow.TabY);
        var pic = TabOf(pics, p.Frame);
        DrawPicture(p.Layer, pic, at);
        DrawFitted(p.Layer, Named(pic, "textField"), assets.Str(win.IslandLabel(p.Index)), at);
    }

    void DrawButtons()
    {
        Show(close, StateOf(new(WorldMapSpot.Close)));
        Show(settings, StateOf(new(WorldMapSpot.Settings)));
        Show(locate, "");
    }

    // ---- the choice of what the map shows

    void DrawModes()
    {
        modes.Clear();
        DrawPicture(modes, SettingsBack(pics), Vector2.Zero);
        DrawLines(modes, Named(Only(pics, Dialog, "m_settingTxt"), "m_settingTxt"), assets.Str("$s_worldmap_setting"), Vector2.Zero);
        if (win.ModesShown) DrawPicture(modes, ModesBack(pics), Vector2.Zero);
        for (int i = 0; i < radios.Length; i++)
            if (!win.ModesShown) Hide(radios[i]); else Show(radios[i], StateOf(new(WorldMapSpot.Mode, i), i == win.Mode, true));
    }

    void DrawRadio(Part p)
    {
        var (x, y, _, _) = win.Box(new(WorldMapSpot.Mode, p.Index));
        DrawPicture(p.Layer, pics.Get(Radio, p.Frame, p.Index == Radios - 1 ? LastRadioPlace : RadioPlace), At(x, y));
        // two lines at most, in the middle of the ring's height
        DrawRich(p.Layer, RadioText(p.Frame), assets.Str(WorldMapState.ModeLabel(p.Index)), At(x, y), null, true, true);
    }

    PictureText RadioText(int frame)
    {
        var t = Named(pics.Get(Radio, frame), "textField");
        return t with { Rect = new Rect2(25, 1, 125, 46), Style = t.Style.Wrapped() };
    }

    // ---- the tickets

    void DrawTickets()
    {
        tickets.Clear();
        var at = At(WorldMapWindow.TicketX, WorldMapWindow.TicketY);
        var pic = pics.Get(Count);
        DrawPicture(tickets, pic, at);
        DrawFitted(tickets, Named(pic, "textField"), assets.Str("$s_worldmap_airtaxi_ticket"), at);
        DrawText(tickets, Named(pic, "m_advanceCount"), "X " + win.AdvancedTickets, at);
        DrawText(tickets, Named(pic, "m_normalCount"), "X " + win.Tickets, at);
    }

    // ---- the search

    static readonly Color HintColor = Color.Color8(0xaa, 0xaa, 0xaa);

    void DrawSearch()
    {
        field.Clear();
        if (!win.SearchShown) { Hide(magnifier); return; }
        var at = At(WorldMapWindow.SearchX, WorldMapWindow.SearchY);
        DrawPicture(field, pics.Get(Field, pics.State(Field, win.SearchFocused ? "focused" : win.Hover.Part == WorldMapSpot.Search ? "over" : "default").End, FieldPlace), at);
        if (win.SearchText.Length == 0 && !win.SearchFocused)
        {
            var t = Named(pics.Get(Field), "textField");
            DrawTextWithin(field, Within(t, WorldMapWindow.SearchTextX - WorldMapWindow.SearchX, t.Rect.Position.Y, WorldMapWindow.SearchTextWidth), assets.Str(WorldMapState.SearchHint), at,
                (float)WorldMapWindow.SearchTextWidth - 4, HintColor);
        }
        Show(magnifier, StateOf(new(WorldMapSpot.SearchButton)));
    }

    // ---- the list

    PictureText RowText(bool chosen) => Named(pics.Get(Row, pics.State(Row, chosen ? "selected_up" : "up").End), "textField");

    void DrawRows(uint which)
    {
        for (int i = 0; i < rows.Length; i++)
        {
            if ((which & 1u << i) == 0) continue;
            int n = win.List.First + i;
            var row = n < win.Rows.Count ? win.Rows[n] : null;
            if (row == null) { Hide(rows[i]); Hide(rowButtons[i]); continue; }
            // another row or another kind of line shows its state at once
            string symbol = row.Line switch { MapLine.Title => TitleRow, MapLine.Fishing => FishingRow, MapLine.Heading => Heading, _ => Row };
            if (rows[i].Symbol != symbol) (rows[i].Symbol, rows[i].State) = (symbol, null);
            Show(rows[i], symbol != Row ? "" : StateOf(new(WorldMapSpot.Row, n), n == win.ChosenRow, true));
            if (row.Button == null) { Hide(rowButtons[i]); continue; }
            string button = row.Line == MapLine.Title ? RowTaxi : RowSign + row.Button;
            if (rowButtons[i].Symbol != button) (rowButtons[i].Symbol, rowButtons[i].State) = (button, null);
            Show(rowButtons[i], StateOf(new(WorldMapSpot.RowButton, n)));
        }
    }

    static Vector2 RowAt(int i) => At(WorldMapWindow.ListX, WorldMapWindow.ListY + i * WorldMapWindow.RowHeight);

    void DrawRow(Part p)
    {
        int n = win.List.First + p.Index;
        if (n >= win.Rows.Count) return;
        var row = win.Rows[n];
        var at = RowAt(p.Index);
        var pic = pics.Get(p.Symbol, p.Frame);
        DrawPicture(p.Layer, pic, at);
        if (pic.Texts.Count == 0) { pics.Fail("no text in " + p.Symbol); return; }
        var t = pic.Texts[0];
        switch (row.Line)
        {
            case MapLine.Fishing: DrawRich(p.Layer, t, row.Text, at, shrinks: true); return;
            case MapLine.Heading:
                if (row.Sign != null) DrawPicture(p.Layer, pics.Get(HeadingSign, pics.State(HeadingSign, row.Sign).End), at + (pics.PlaceOf(Heading, "icon") ?? At(4, 5)));
                DrawFitted(p.Layer, t, assets.Str(row.Text), at);
                return;
        }
        // the names of what is left of a row's button end there; one that has no room explains itself in a tooltip
        float room = t.Rect.Size.X - 4;
        if (row.Button != null) room = Math.Min(room, (float)WorldMapWindow.RowButtonX - 2 - t.Rect.Position.X);
        DrawFitted(p.Layer, t with { Rect = new Rect2(t.Rect.Position, new Vector2(room + 4, t.Rect.Size.Y)) }, assets.Str(row.Text), row.Line == MapLine.Title ? at + Vector2.Down : at);
    }

    void DrawRowButton(Part p)
    {
        bool title = p.Symbol == RowTaxi;
        DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame), RowAt(p.Index) + At(title ? 362 : WorldMapWindow.RowButtonX, title ? 14 : 0));
    }

    // ---- the exploration panel

    static readonly Vector2 MissionsAt = At(WorldMapWindow.MissionX, WorldMapWindow.MissionY);

    void DrawMissions()
    {
        missions.Clear(); slot.Clear(); missionLight.Clear();
        if (!win.MissionsShown)
        {
            foreach (var p in new[] { toggle, prev, next, take }) Hide(p);
            GlowOn(-1, default);
            return;
        }
        DrawPicture(missions, MissionsBack(pics), MissionsAt);
        var own = pics.Get(Missions);
        DrawFitted(missions, Named(own, "textField"), assets.Str("$s_fieldmission_title"), MissionsAt);
        DrawFitted(missions, Named(own, "m_rate"), win.MissionRate, MissionsAt);
        DrawFitted(missions, Named(own, "m_count"), win.MissionCount, MissionsAt);
        DrawRich(missions, Named(own, "m_desc"), win.MissionText, MissionsAt, null, false, true);
        Show(toggle, StateOf(new(WorldMapSpot.MissionToggle)));
        Show(prev, StateOf(new(WorldMapSpot.RewardPrev), win.HasPrev));
        Show(next, StateOf(new(WorldMapSpot.RewardNext), win.HasNext));
        bool reward = win.RewardSlot.Length > 0;
        if (reward)
        {
            DrawPicture(missions, Only(pics, "export_slot", "m_defaultSlotBg"), At(WorldMapWindow.SlotX, WorldMapWindow.SlotY));
            RenderingServer.CanvasItemSetTransform(slot.Id, new Transform2D(0, At(WorldMapWindow.SlotX, WorldMapWindow.SlotY)));
            if (host.SlotLook() is { } look) DrawSlotLook(slot, 0, look, false);
            Show(take, StateOf(new(WorldMapSpot.RewardTake), win.RewardReady));
        }
        else Hide(take);
        GlowOn(reward && win.Hover.Part == WorldMapSpot.RewardSlot ? 0 : -1, At(WorldMapWindow.SlotX, WorldMapWindow.SlotY));
        if (!reward || !win.RewardReady) return;
        int frames = pics.Timeline(TakeLight).Frames;
        for (int f = 0; f < frames; f++)
        {
            RenderingServer.CanvasItemAddAnimationSlice(missionLight.Id, frames / Fps, f / Fps, (f + 1) / Fps);
            DrawPicture(missionLight, pics.Get(TakeLight, f, LightPlace), MissionsAt + At(73, 259));
        }
    }

    protected override BagSlotLook ShownLook(int shown) => win.RewardSlot.Length > 0 ? host.SlotLook() : null;
    protected override void DrawSlot(int shown) { if (host.SlotLook() is { } look) DrawSlotLook(slot, 0, look, false); }

    void DrawToggle(Part p)
    {
        var at = At(WorldMapWindow.ToggleX, WorldMapWindow.ToggleY);
        var pic = pics.Get(Toggle, p.Frame);
        DrawPicture(p.Layer, pic, at);
        DrawLines(p.Layer, Named(pic, "textField") with { Rect = new Rect2(4, 0, (float)WorldMapWindow.ToggleWidth - 8, (float)WorldMapWindow.ToggleHeight) }, assets.Str(win.MissionMode ? "$s_fieldmission_worldmap_mode" : "$s_fieldmission_mission_mode").Replace('\n', ' '), at);
    }

    void DrawTake(Part p)
    {
        var at = At(WorldMapWindow.TakeX, WorldMapWindow.TakeY);
        DrawPicture(p.Layer, pics.Get(Take, p.Frame, TakePlace), at);
        var t = Named(pics.Get(Take, p.Frame), "textField");
        DrawFitted(p.Layer, Within(t, 1, t.Rect.Position.Y, WorldMapWindow.TakeWidth - 2), assets.Str(win.RewardText), at);
    }

    // ---- the attack on the sky fortress, and the button that follows it

    void DrawAttacks()
    {
        attack.Clear();
        if (win.Attacks < 0) { Hide(attackSign); return; }
        var at = At(WorldMapWindow.AttackX, WorldMapWindow.AttackY);
        DrawPicture(attack, AttackBack(pics), at);
        DrawFitted(attack, Named(Only(pics, Attack, "textField"), "textField"), assets.Str("$s_worldmap_mission_area"), at);
        Show(attackSign, "up");
    }

    void DrawAttack(Part p)
    {
        var at = At(WorldMapWindow.AttackX + 41, WorldMapWindow.AttackY + 32);
        var pic = pics.Get(AttackButton, p.Frame);
        DrawPicture(p.Layer, pic, at);
        foreach (var t in pic.Texts) DrawFitted(p.Layer, t, t.Name == "textField" ? "X " + win.Attacks : assets.Str("$s_worldmap_take_aircraft"), at);
    }

    void DrawFortress()
    {
        fortress.Clear();
        if (!win.FortressShown) { Hide(fortressButton); return; }
        var at = At(27, 847);
        DrawPicture(fortress, FortressBack(pics), at);
        DrawFitted(fortress, Named(pics.Get(Fortress), "textField"), assets.Str("$s_worldmap_sky_fortress_mode"), at);
        Show(fortressButton, StateOf(new(WorldMapSpot.Fortress), win.Following, true));
    }

    // ---- the settings

    static readonly string[] CheckLabels = { "$s_worldmap_setting_check3", "$s_worldmap_setting_check4" };

    void DrawPopup()
    {
        popup.Clear();
        if (!win.SettingsOpen)
        {
            foreach (var c in checks) Hide(c);
            Hide(ok);
            return;
        }
        DrawPicture(popup, PopupBack(pics), At(WorldMapWindow.PanelX, WorldMapWindow.PanelY));
        for (int i = 0; i < checks.Length; i++) Show(checks[i], StateOf(new(WorldMapSpot.Filter, i), win.Filter(i), true));
        Show(ok, StateOf(new(WorldMapSpot.FilterOk)));
    }

    void DrawCheck(Part p)
    {
        var at = At(WorldMapWindow.PanelX + 10, WorldMapWindow.FilterY + p.Index * WorldMapWindow.FilterStep);
        DrawPicture(p.Layer, pics.Get(Box, p.Frame, CheckPlace), at);
        // as far from the panel's right edge as the box is from its left one, and both lines as large as the longer one can be
        var t = Named(pics.Get(Box, p.Frame), "textField");
        float room = (float)WorldMapWindow.PanelWidth - 24 - t.Rect.Position.X, widest = room;
        t = t with { Rect = new Rect2(t.Rect.Position.X, 0, room + 4, 28) };
        foreach (string label in CheckLabels) widest = Math.Max(widest, TextWidth(t, assets.Str(label)));
        string s = assets.Str(CheckLabels[p.Index]);
        DrawTextWithin(p.Layer, t, s, at, widest > room ? room * TextWidth(t, s) / widest : room, null, true);
    }

    void DrawOk(Part p)
    {
        var at = At(WorldMapWindow.OkX, WorldMapWindow.OkY);
        var pic = pics.Get(Ok, p.Frame);
        DrawPicture(p.Layer, pic, at);
        DrawFitted(p.Layer, Named(pic, "textField"), assets.Str("$s_worldmap_setting_ok"), at);
    }
}
