using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>What of the world map changed and has to be drawn again.</summary>
[Flags]
public enum WorldMapDirty
{
    None = 0, Frame = 1, World = 2, Fields = 4, Marks = 8, View = 16, Lit = 32, Flying = 64, Buttons = 128, Radio = 256, Panel = 512,
    Search = 1024, List = 2048, ListBar = 4096, Missions = 8192, Tickets = 16384, Fortress = 32768,
    All = 65535,
}

/// <summary>What a line of the list beside the map is.</summary>
public enum MapLine { Title, Fishing, Heading, Row }

/// <summary>A line of the list: its text, the frame label of a heading's sign, a row's field, and its button (its kind and what it is for).</summary>
public sealed record MapRow(MapLine Line, string Text, string Sign = null, uint Field = 0, string Button = null, uint ButtonId = 0);

/// <summary>
/// The world map without its movie: what it shows, and what the player's choices ask of the controller. The window for the mouse
/// (<see cref="WorldMapWindow"/>) and the page for fingers share it; neither the places of its parts nor the drawing are here.
/// </summary>
public class WorldMapState : IWorldMapWindow
{
    public const int Victoria = 102, Karkar = 103, Timaion = 105;
    /// <summary>The islands of the tabs, from the left; the fourth world has none.</summary>
    static readonly int[] AllIslands = { Victoria, Karkar, Timaion };
    static readonly string[] IslandLabels = { "$s_worldmap_island_victoria", "$s_worldmap_island_karkar", "$s_worldmap_island_timaion" };
    public const int Modes = 5;
    static readonly string[] ModeLabels = { "$s_worldmap_radio_default", "$s_worldmap_radio_hotplace", "$s_worldmap_radio_quest_progress", "$s_worldmap_radio_recommend_map", "$s_worldmap_radio_recommend_fish" };
    public const int Filters = 2;

    public readonly WorldMapView View;

    public WorldMapState(WorldMapView view = null)
    {
        View = view ?? new WorldMapView();
        View.Moved = () => { Mark(WorldMapDirty.View); ViewMoved(); };
    }

    // ---- what the host gives

    /// <summary>Makes the window's clip.</summary>
    public Func<UiHost, AsObject> Opening;
    public Action<string, object[]> Report;
    public Action<string> SearchTextSet;
    public Action<bool> SearchFocus;
    public Func<string, string> Translate;
    public Action CloseAsked;
    /// <summary>The button that brings the own place into view.</summary>
    public Action LocateAsked;
    protected void Tell(string name, params object[] args) => Report?.Invoke(name, args);

    protected virtual void Mark(WorldMapDirty what) { }
    protected virtual void ViewMoved() { }
    /// <summary>The fields, the rows or the shown parts are others: what is under the mouse may be too.</summary>
    protected virtual void PartsChanged() { }

    public AsObject Open(UiHost host) => Opening?.Invoke(host);
    public virtual (double Width, double Height) CentredSize => default;
    public virtual bool CoversStage => false;
    public virtual double Fit => 1;
    public virtual void FitTo(double stageW, double stageH) { }
    public virtual (double X, double Y) Inside(double x, double y, double stageW, double stageH) => (x, y);

    // ---- the worlds

    public int World { get; private set; }
    public int Islands { get; private set; } = 1;
    /// <summary>The tab of the last island that showed.</summary>
    public int Island { get; private set; }
    bool second;

    /// <summary>The world of a tab, and its caption.</summary>
    public int IslandWorld(int tab) => AllIslands[!second && tab > 0 ? tab + 1 : tab];
    public string IslandLabel(int tab) => IslandLabels[!second && tab > 0 ? tab + 1 : tab];
    /// <summary>The tab of the shown world, -1 for one without.</summary>
    public int ShownIsland { get { for (int i = 0; i < Islands; i++) if (IslandWorld(i) == World) return i; return -1; } }

    public void SetIslands(bool second, int island)
    {
        this.second = second;
        Islands = second ? AllIslands.Length : AllIslands.Length - 1;
        Island = Math.Clamp(island, 0, Islands - 1);
        Mark(WorldMapDirty.World);
    }

    public void PickIsland(int tab)
    {
        if ((uint)tab >= (uint)Islands || IslandWorld(tab) == World) return;
        Island = tab;
        Tell("onChangeWorld", IslandWorld(tab));
    }

    /// <summary>The button of the world the islands lie in goes to the island that showed last, which fills the map anew when it shows.</summary>
    public void PickWorld() => Tell("onChangeWorld", IslandWorld(Island));

    // ---- the fields

    readonly List<MapField> fields = new();
    /// <summary>The fields of the shown world, from the back to the front.</summary>
    public IReadOnlyList<MapField> Fields => fields;
    readonly List<MapField> flying = new();
    public IReadOnlyList<MapField> Flying => flying;
    bool filling;

    public string Place { get; private set; } = "";
    public void SetPlace(string name) => Place = name ?? "";

    public void Begin(int world, int mode, int tickets, int advancedTickets, int minX, int maxX, int minY)
    {
        if (world != World) flight.Forget();
        World = world;
        if (ShownIsland is >= 0 and var tab) Island = tab;
        Mode = mode;
        (Tickets, AdvancedTickets) = (tickets, advancedTickets);
        filling = true;
        fields.Clear();
        flying.Clear();
        var (width, height) = WorldMapMarks.Extent(minX, maxX, minY);
        View.SetMap(width, height);
        Mark(WorldMapDirty.World | WorldMapDirty.Fields | WorldMapDirty.Marks | WorldMapDirty.Lit | WorldMapDirty.Flying | WorldMapDirty.Radio | WorldMapDirty.Tickets | WorldMapDirty.Fortress);
    }

    public void AddField(IReadOnlyDictionary<string, object> o)
    {
        var f = MapField.Read(o);
        f.Order = fields.Count + flying.Count;
        (f.Flies ? flying : fields).Add(f);
        if (!filling) Complete();
    }

    MapField Find(int index, uint field)
    {
        foreach (var f in fields) if (f.Index == index && f.Field == field) return f;
        foreach (var f in flying) if (f.Index == index && f.Field == field) return f;
        return null;
    }

    public void UpdateField(IReadOnlyDictionary<string, object> o)
    {
        // a field of another world, or one that does not show
        if (Find(Rt.ToInt32(o["index"]), Rt.ToUint32(o["fieldSN"])) is not { } f) return;
        f.Add(o);
        Mark(f.Flies ? WorldMapDirty.Flying : WorldMapDirty.Marks);
        if (!filling) PartsChanged();
    }

    static readonly Comparison<MapField> ByIndex = static (a, b) => a.Index != b.Index ? a.Index.CompareTo(b.Index) : a.Order.CompareTo(b.Order);

    public void Complete()
    {
        filling = false;
        fields.Sort(ByIndex);
        flying.Sort(ByIndex);
        flight.Start(flying, World, View.MapWidth, View.MapHeight);
        if (Following) Follow();
        Mark(WorldMapDirty.Fields | WorldMapDirty.Marks | WorldMapDirty.Flying | WorldMapDirty.Fortress);
        FieldsChanged();
        PartsChanged();
    }

    /// <summary>All fields are there.</summary>
    protected virtual void FieldsChanged() { }

    public void Focus(int gridX, int gridY, int gridZ, int size)
    {
        var (x, y) = WorldMapMarks.Canvas(gridX, gridY, gridZ, size);
        var (x0, y0) = WorldMapMarks.Canvas(0, 0, 0, size);
        View.Focus((int)(x - x0), (int)(y - y0), x0 + WorldMapMarks.HalfWidth * size, y0 + WorldMapMarks.HalfHeight * size);
        Mark(WorldMapDirty.Lit);
    }

    /// <summary>The field under a point of the view and the mark of it there, from the front to the back.</summary>
    public MapField FieldAt(double x, double y, out MapMark mark)
    {
        var (mx, my) = View.MapPoint(x, y);
        for (int i = flying.Count - 1; i >= 0; i--) if (WorldMapMarks.Hit(flying[i], mx, my, out mark)) return flying[i];
        for (int i = fields.Count - 1; i >= 0; i--) if (WorldMapMarks.Hit(fields[i], mx, my, out mark)) return fields[i];
        mark = MapMark.None;
        return null;
    }

    /// <summary>A press on a field: what its mark is for, then the field itself.</summary>
    public void PickField(MapField f, MapMark mark)
    {
        if (f == null) return;
        if (mark == MapMark.AirTaxi) AskAirTaxi(f);
        else if (mark == MapMark.Boss) AskBoss(f);
        else if (mark == MapMark.Portal) AskPortal(f);
        else if (mark == MapMark.Taxi) AskTaxi(f);
        Mark(WorldMapDirty.Lit);
        SearchText = "";
        Tell("OnMouseClickTile", f.Field, MissionMode);
    }

    /// <summary>The station takes a passenger now: the map was opened at one, or the player rides from here.</summary>
    public static bool TakesTaxi(MapField f) => f.Taxi is "active" or "default";

    /// <summary>A press on the mark asks the player something, so a second one of the same moment is no answer and no other question.</summary>
    public static bool Asks(MapField f, MapMark mark) => mark is MapMark.AirTaxi or MapMark.Portal or MapMark.Boss || mark == MapMark.Taxi && TakesTaxi(f);

    /// <summary>The air taxi to a field: a press on its sign, or a second one on the field.</summary>
    public void AskAirTaxi(MapField f) { if (f != null) Tell("OnCashTaxi", f.Field); }

    /// <summary>The ride to a field's station, which takes who came to a station; another station only says what it costs.</summary>
    public void AskTaxi(MapField f) { if (f != null && TakesTaxi(f)) Tell("OnTaxi", f.Name, f.Field); }
    /// <summary>What a field's boss leaves.</summary>
    public void AskBoss(MapField f) { if (f != null) Tell("OnBoss", f.Field); }
    /// <summary>The way through a field's portal.</summary>
    public void AskPortal(MapField f) { if (f != null) Tell("OnPortal", f.Field); }

    // ---- the sky fortress and its hunter

    readonly SkyFlight flight = new();
    /// <summary>The picture of what flies, for the way it goes.</summary>
    public int FlightFrame => flight.Frame;
    /// <summary>The button that follows it shows while it is there.</summary>
    public bool FortressShown { get { foreach (var f in flying) if (f.Type == 1) return true; return false; } }
    public bool Following { get; private set; }

    public void SetSkyFortress(bool followed)
    {
        if (followed == Following) return;
        Following = followed;
        if (followed) Follow();
        Mark(WorldMapDirty.Fortress);
    }

    public void ToggleFortress()
    {
        SetSkyFortress(!Following);
        Tell("onClickSkyFortressMode", Following);
    }

    void Follow()
    {
        if (View.Dragging || View.Gliding) return;
        foreach (var f in flying) if (f.Type == 1) { View.Follow(f.X, f.Y); return; }
    }

    /// <summary>Something moves by itself.</summary>
    public bool Moving => View.Gliding || flying.Count > 0;

    public virtual void Advance(double dt)
    {
        View.Advance(dt);
        if (flying.Count == 0) return;
        int frame = flight.Frame;
        flight.Advance(flying, dt);
        if (Following) Follow();
        Mark(flight.Frame != frame ? WorldMapDirty.Flying : WorldMapDirty.View);
    }

    // ---- the radio buttons, the settings, the tickets

    public int Mode { get; private set; }
    public static string ModeLabel(int mode) => ModeLabels[mode];

    public void PickMode(int mode)
    {
        if (mode == Mode) return;
        Mode = mode;
        Mark(WorldMapDirty.Radio);
        Tell("onRadioBtn", mode);
    }

    public int Tickets { get; private set; }
    public int AdvancedTickets { get; private set; }

    public bool SettingsOpen { get; private set; }
    readonly bool[] saved = new bool[Filters], chosen = new bool[Filters];
    public bool Filter(int i) => chosen[i];
    public void SetFilters(bool properQuests, bool properDungeons)
    {
        (saved[0], saved[1]) = (properQuests, properDungeons);
        saved.CopyTo(chosen, 0);
        Mark(WorldMapDirty.Panel);
    }

    public void ToggleSettings() => ShowSettings(!SettingsOpen);
    public void ShowSettings(bool open)
    {
        if (open == SettingsOpen) return;
        SettingsOpen = open;
        saved.CopyTo(chosen, 0);
        Mark(WorldMapDirty.Panel);
        PartsChanged();
    }

    public void PickFilter(int i) { chosen[i] ^= true; Mark(WorldMapDirty.Panel); }

    public void SaveSettings()
    {
        chosen.CopyTo(saved, 0);
        Tell("onSetting", saved[0], saved[1]);
        ShowSettings(false);
    }

    public bool ZoomGlide { get => View.Glide; set => View.Glide = value; }
    public void SettleZoom() => View.Settle();

    // ---- the search

    public const int SearchMaxChars = 40;
    public const string SearchHint = "$s_worldmap_search_field";
    string searchText = "";
    public bool SearchFocused { get; private set; }
    public string SearchText
    {
        get => searchText;
        set
        {
            value ??= "";
            if (value == searchText) return;
            searchText = value;
            SearchTextSet?.Invoke(value);
            Mark(WorldMapDirty.Search);
        }
    }
    /// <summary>The player typed.</summary>
    public void SearchChanged(string text) { searchText = text ?? ""; Mark(WorldMapDirty.Search); }
    public void SearchFocusChanged(bool on) { SearchFocused = on; Mark(WorldMapDirty.Search); }
    public void FocusSearch(bool on) => SearchFocus?.Invoke(on);

    /// <summary>The magnifier: what Enter in the field does.</summary>
    public void Search() { if (searchText.Length > 0) Tell("onSelected", searchText); }

    // ---- the list

    readonly List<MapRow> rows = new();
    public IReadOnlyList<MapRow> Rows => rows;
    /// <summary>The field the list is about, 0 for a search's finds.</summary>
    public uint DetailField { get; private set; }
    /// <summary>The row that was pressed last, -1 for none.</summary>
    public int ChosenRow { get; private set; } = -1;

    static readonly (string Key, string Sign)[] Groups =
    {
        ("mission", "map"), ("map", "map"), ("dungeon", "dungeon"), ("bossMonster", "monster"), ("eliteMonster", "monster"), ("monster", "monster"),
        ("shadowgate", "shadowgate"), ("indoor", "indoor"), ("npc", "npc"),
    };
    static string GroupLabel(string key) => key switch
    {
        "bossMonster" => "$s_worldmap_search_boss_monster", "eliteMonster" => "$s_worldmap_search_elite_monster", _ => "$s_worldmap_search_" + key,
    };
    public const string AirTaxiButton = "cashTaxi";

    public void SetDetails(IReadOnlyDictionary<string, object> o)
    {
        rows.Clear();
        ChosenRow = -1;
        DetailField = o.TryGetValue("fieldSN", out var id) ? Rt.ToUint32(id) : 0;
        if (o.TryGetValue("title", out var title) && title is string { Length: > 0 } t)
            rows.Add(new(MapLine.Title, t, null, DetailField, o.TryGetValue("cashtaxi", out var taxi) && Rt.ToBoolean(taxi) ? AirTaxiButton : null, DetailField));
        if (o.TryGetValue("fishingSpot", out var fishing) && fishing is string { Length: > 0 } f) rows.Add(new(MapLine.Fishing, f));
        foreach (var (key, sign) in Groups)
        {
            if (!o.TryGetValue(key, out var v) || v is not System.Collections.IEnumerable all) continue;
            bool first = true;
            foreach (var item in all)
            {
                if (item is not IReadOnlyDictionary<string, object> row) continue;
                if (first) rows.Add(new(MapLine.Heading, GroupLabel(key), sign));
                first = false;
                rows.Add(new(MapLine.Row, row.TryGetValue("text", out var text) ? text as string ?? "" : "", null,
                    row.TryGetValue("id", out var field) ? Rt.ToUint32(field) : 0,
                    row.TryGetValue("icon", out var icon) ? icon as string : null, row.TryGetValue("iconData", out var data) ? Rt.ToUint32(data) : 0));
            }
        }
        RowsChanged();
        Mark(WorldMapDirty.List | WorldMapDirty.ListBar);
        PartsChanged();
    }

    /// <summary>Other rows: the list is at its top.</summary>
    protected virtual void RowsChanged() { }

    public void PickRow(int row)
    {
        if ((uint)row >= (uint)rows.Count || rows[row].Line != MapLine.Row) return;
        ChosenRow = row;
        Mark(WorldMapDirty.List);
        if (rows[row].Field != 0) Tell("onClickSearchInfo", rows[row].Field);
    }

    public void PickRowButton(int row)
    {
        if ((uint)row < (uint)rows.Count && rows[row].Button is { } kind) Tell("onClickSearchInfoIcon", kind, rows[row].ButtonId);
    }

    // ---- the exploration panel

    public bool MissionMode { get; private set; }
    public bool MissionsShown { get; private set; }
    public int MissionRound { get; private set; }
    public string MissionRate { get; private set; } = "";
    public string MissionCount { get; private set; } = "";
    public string MissionText { get; private set; } = "";
    public bool HasPrev { get; private set; }
    public bool HasNext { get; private set; }
    public bool RewardReady { get; private set; }
    /// <summary>The reward's slot binding, "" for a round without one, and the caption of its button.</summary>
    public string RewardSlot { get; private set; } = "";
    public string RewardText { get; private set; } = "";

    public void SetMissions(IReadOnlyDictionary<string, object> o)
    {
        MissionsShown = true;
        string Text(string key, string was) => o.TryGetValue(key, out var v) ? v is string s ? s : v == null ? "" : Rt.ToString(v) : was;
        bool Yes(string key) => o.TryGetValue(key, out var v) && Rt.ToBoolean(v);
        MissionRound = o.TryGetValue("rewardCount", out var round) ? Rt.ToInt32(round) : MissionRound;
        (MissionRate, MissionCount, MissionText) = (Text("rate", MissionRate), Text("count", MissionCount), Text("desc", MissionText));
        (HasPrev, HasNext, RewardReady) = (Yes("prev"), Yes("next"), Yes("enable"));
        ReadReward(o);
        Mark(WorldMapDirty.Missions);
        PartsChanged();
    }

    void ReadReward(IReadOnlyDictionary<string, object> o)
    {
        RewardSlot = o.TryGetValue("binding", out var slot) ? slot as string ?? "" : "";
        RewardText = o.TryGetValue("reward", out var text) ? text as string ?? "" : "";
    }

    public void SetMissionMode(bool on)
    {
        if (on == MissionMode) return;
        MissionMode = on;
        SetStars();
        if (on) { SearchFocus?.Invoke(false); ShowSettings(false); }
        Mark(WorldMapDirty.Missions | WorldMapDirty.Search | WorldMapDirty.Radio | WorldMapDirty.Marks);
        PartsChanged();
    }

    void SetStars() { foreach (var f in fields) f.SwitchStars(MissionMode); foreach (var f in flying) f.SwitchStars(MissionMode); }

    /// <summary>The panel's button: the map shows the fields' goals, or goes back.</summary>
    public void ToggleMissions()
    {
        SetMissionMode(!MissionMode);
        Tell("onCllckFieldMission", DetailField, MissionMode);
    }

    public void StepReward(int way) => Tell(way < 0 ? "onClickMissionRewardPrev" : "onClickMissionRewardNext", MissionRound);
    public void TakeReward() { if (RewardReady) Tell("onClickMissionReward"); }

    /// <summary>How often the sky fortress can still attack, -1 when the map is not open for that.</summary>
    public int Attacks { get; private set; } = -1;
    public void SetMissionAttack(int remaining) { Attacks = remaining; Mark(WorldMapDirty.Frame); }
}
