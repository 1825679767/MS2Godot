using Ms2.Quest;
using Ms2.Ui.Items;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>
/// The world map laid out for fingers: the map over the whole page, its choices in a row below it, and what a tap or a search found in a
/// panel over the map's right side. What it shows and what a tap does is <see cref="WorldMapState"/>'s, as for the window with a mouse;
/// here a tap on a field only explains it, and what costs something is asked for with a button.
/// </summary>
public sealed class PhoneMapWindow : PhoneWindow
{
    const double DetailWidth = 904, TitleWidth = 520, FootWidth = 2100;
    /// <summary>The width the layout needs at the reference height, between the safe edges.</summary>
    public const int LayoutWidth = (int)FootWidth;
    const uint Soft = 0xccd2da;

    // ---- the client's pictures

    const string Movie = "uiworldmapdialog#", Sign = Movie + "worldmapicon_", RowSign = Movie + "btn_worldmap_infoicon_";
    const string TaxiPicture = Sign + "taxi@enabled:all", AirTaxiPicture = RowSign + WorldMapState.AirTaxiButton + "@up:all", BossPicture = Sign + "dungeon@boss:all",
        PortalPicture = Sign + "potal@79:all";
    static readonly string[] RowButtons = { WorldMapState.AirTaxiButton, "dungeon", "dungeon_raid" };
    static readonly string[] RowPictures = RowButtons.Select(k => RowSign + k + "@up:all").ToArray();
    static readonly (MapMark Mark, string Picture)[] Signs =
    {
        (MapMark.Self, Sign + "mypc:still"), (MapMark.Party, Sign + "party:all"), (MapMark.Buddy, Sign + "buddy:all"), (MapMark.House, Sign + "myhome:all"),
        (MapMark.Quest, Sign + "quest@9:all"), (MapMark.Boss, BossPicture), (MapMark.Taxi, TaxiPicture), (MapMark.Portal, PortalPicture), (MapMark.Gate, Sign + "shadowgate:still"),
        (MapMark.Npc, Sign + "functionNpc@airship_enabled:all"), (MapMark.Stars, null), (MapMark.Ranking, null),
    };
    /// <summary>All pictures the window shows beside the map itself, to be made before it opens.</summary>
    public static readonly string[] Pictures = Signs.Select(s => s.Picture).Where(p => p != null).Concat(RowPictures).Append(PhoneQuestWindow.BoxOff).Append(PhoneQuestWindow.BoxOn).Distinct().ToArray();

    // ---- the window's own words

    const string OwnKey = "$s_ms2godot_map_";
    string Own(string name) => T(OwnKey + name);

    sealed class Atlas(PhoneMapWindow w, WorldMapView view) : WorldMapState(view), IWorldMapWindow
    {
        public override (double Width, double Height) CentredSize => (w.M.Screen.Width, w.M.Screen.Height);
        public override bool CoversStage => true;
        protected override void Mark(WorldMapDirty what) => w?.Changes(what);
        protected override void FieldsChanged() => w.FieldsMoved();
        protected override void RowsChanged() => w.DetailsCame();
        bool IWorldMapWindow.LeaveSearch() => w.StepBack();
        /// <summary>Enter ends the typing; what was found shows where the search began.</summary>
        void IWorldMapWindow.FocusSearch(bool on) { if (on) w.OpenSearch(true); FocusSearch(on); }
    }

    readonly PhoneArea map, foot, details;
    readonly PhoneMapView view;
    public WorldMapState Map { get; }
    /// <summary>The part of the page the map is drawn in.</summary>
    public PhoneRect MapBox { get; }
    public PhoneArea MapArea => map;
    public PhoneArea Details => details;
    public PhoneMapView View => view;

    /// <summary>What a boss's sign says, as for the mouse.</summary>
    public Func<uint, IReadOnlyDictionary<string, object>> BossTip = static _ => null;
    /// <summary>Whether a press on a field's boss shows something.</summary>
    public Func<uint, bool> BossOpens = static _ => false;
    /// <summary>The tooltip of the reward's item, by its slot.</summary>
    public Func<string, IReadOnlyDictionary<string, object>> ItemTooltip = static _ => null;

    public PhoneMapWindow(PhoneKit kit) : base(kit)
    {
        int g = M.Gap, below = Inside.Bottom - M.Foot, high = below - g - Inside.Y, edge = M.S(3);
        map = AddArea("map", Inside.X, Inside.W);
        map.Box = map.Box with { H = high };
        foot = AddArea("choices", Inside.X, Inside.W);
        (foot.Box, foot.Look) = (new PhoneRect(Inside.X, below, Inside.W, M.Foot), PhoneLook.None);
        int wide = Math.Min(M.S(DetailWidth), Inside.W);
        details = AddArea("details", Inside.Right - wide, wide, true);
        (details.Box, details.Look, details.Hidden) = (details.Box with { H = high }, PhoneLook.None, true);
        MapBox = map.Box.Less(edge);
        CloseEdges = new PhoneRect(Inside.Right - M.Button, 0, M.Button, M.Button);
        int left = Inside.X + M.S(TitleWidth);
        OwnEdges = new PhoneRect(left, 0, CloseEdges.X - g - left, M.Button);
        SearchShuts = true;
        view = new PhoneMapView(MapBox.X, MapBox.Y, MapBox.W, MapBox.H, M.Tap, 2 * g);
        Map = new Atlas(this, view);
    }

    string T(string key) => Map.Translate(key);

    /// <summary>The words that wait for the translator.</summary>
    public void Start() { SetTitle(T("$s_gamemenu_btn_worldmap"), null); SearchHint = T(WorldMapState.SearchHint); MarkAll(); }

    /// <summary>The window is gone from its stage.</summary>
    public void Closed() => Rest();

    // ---- what changed

    /// <summary>What of the map itself is to be drawn again.</summary>
    WorldMapDirty mapDirty = WorldMapDirty.All;
    const WorldMapDirty OfMap = WorldMapDirty.World | WorldMapDirty.Fields | WorldMapDirty.Marks | WorldMapDirty.View | WorldMapDirty.Lit | WorldMapDirty.Flying;
    public WorldMapDirty TakeDirty() { var d = mapDirty; mapDirty = 0; return d; }
    public override void MarkAll() { mapDirty = WorldMapDirty.All; base.MarkAll(); }
    public override bool Dirty => mapDirty != 0 || base.Dirty;

    void MarkMap(WorldMapDirty what)
    {
        what &= OfMap & ~mapDirty;
        if (what == 0) return;
        mapDirty |= what;
        Changed?.Invoke();
    }

    void Changes(WorldMapDirty what)
    {
        MarkMap(what);
        if ((what & WorldMapDirty.World) != 0) Mark(Bar);
        if ((what & (WorldMapDirty.Radio | WorldMapDirty.Missions | WorldMapDirty.Fortress | WorldMapDirty.Frame)) != 0) { Mark(foot); Mark(Bar); }
        if ((what & (WorldMapDirty.Missions | WorldMapDirty.List | WorldMapDirty.Marks | WorldMapDirty.Tickets)) != 0 && !details.Hidden) Mark(details);
        // opened for the exploration's goals: those show in the panel
        if ((what & WorldMapDirty.Missions) != 0 && Map.MissionMode && begun && !quiet) OpenDetails();
        if ((what & WorldMapDirty.Panel) != 0) ShowSettings();
        if ((what & WorldMapDirty.Search) != 0) SearchMoved();
    }

    protected override void BeforeSettle()
    {
        // whatever closed the menu, a tap beside it or another popup, closed the settings
        if (Map.SettingsOpen && PopupName != Settings && !opening) Map.ShowSettings(false);
        if (PopupName == ItemPopup && itemSlot != Map.RewardSlot) ClosePopup();
    }

    protected override void Build(PhoneArea area)
    {
        if (area == foot) BuildFoot();
        else if (area == details && !details.Hidden) BuildDetails();
    }

    public override bool Counting => Map.Moving || base.Counting;

    public override void Advance(double dt)
    {
        base.Advance(dt);
        Map.Advance(dt);
        KeepNear();
    }

    // ---- the map under one finger and under two

    uint chosenId;
    bool chosenFlies;
    /// <summary>The field a tap chose; null when it is not on the shown map.</summary>
    public MapField Chosen
    {
        get
        {
            if (chosenId == 0) return null;
            foreach (var f in chosenFlies ? Map.Flying : Map.Fields) if (f.Field == chosenId) return f;
            return null;
        }
    }

    void Choose(uint id, bool flies)
    {
        if (id == chosenId && flies == chosenFlies) return;
        (chosenId, chosenFlies) = (id, flies);
        MarkMap(WorldMapDirty.Lit);
    }

    int shownWorld = -1;
    void FieldsMoved()
    {
        view.Bound(Map.Fields);
        if (shownWorld == Map.World) return;
        // the controller brings the own place into view next, when it is here
        shownWorld = Map.World;
        view.Show(view.MidX, view.MidY);
    }

    /// <summary>The field under a finger, or the nearest one a finger could have meant.</summary>
    public MapField Pick(double x, double y)
    {
        if (Map.FieldAt(x, y, out _) is { } at) return at;
        double least = M.Tap / 2.0;
        MapField near = null;
        foreach (var f in Map.Fields)
        {
            if (f.Scenery) continue;
            var (fx, fy) = view.WindowPoint(f.X, f.Y);
            double dx = Math.Max(0, Math.Max(fx - x, x - fx - f.Width * view.Scale)), dy = Math.Max(0, Math.Max(fy - y, y - fy - f.Height * view.Scale)), far = Math.Sqrt(dx * dx + dy * dy);
            if (far < least) (least, near) = (far, f);
        }
        return near;
    }

    protected override void Tapped(PhoneArea area, double x, double y)
    {
        if (area != map || !MapBox.Has(x, y)) return;
        if (Pick(x, y) is not { } f)
        {
            if (!Map.MissionMode) CloseDetails();
            return;
        }
        Click?.Invoke();
        Choose(f.Field, f.Flies);
        Map.PickField(f, MapMark.None);
        if (!details.Hidden) view.Clear(f);
    }

    protected override bool DragBegun(PhoneArea area, double x, double y)
    {
        if (area != map) return false;
        view.Take(x, y);
        return true;
    }
    protected override void Dragged(double x, double y) => view.Drag(x, y);
    protected override void DragEnded() => view.Release();

    /// <summary>The second finger came down. Whether the two of them take the map: both are on it and nothing lies over it.</summary>
    public bool PinchBegin(double x1, double y1, double x2, double y2)
    {
        if (!OnMap(x1, y1) || !OnMap(x2, y2)) return false;
        Lose();
        view.TakeTwo(x1, y1, x2, y2);
        return true;
    }
    public bool OnMap(double x, double y) => Popup.Hidden && MapBox.Has(x, y) && (details.Hidden || !details.Box.Has(x, y));
    public void Pinch(double x1, double y1, double x2, double y2) => view.DragTwo(x1, y1, x2, y2);
    /// <summary>One of the two is gone, and the other one goes on dragging from where it is; none is left when the place is not given.</summary>
    public void PinchEnd((double X, double Y)? left = null)
    {
        view.LetGo();
        if (left is { } at) Carry(map, at.X, at.Y);
    }

    public override bool Wheel(double x, double y, int notches)
    {
        if (!OnMap(x, y)) return base.Wheel(x, y, notches);
        return view.Zoom(notches, x, y);
    }

    // ---- the row below the map

    void BuildFoot()
    {
        var cells = new List<PhoneKit.Cell>();
        if (Map.MissionMode) cells.Add(new("goals", T("$s_fieldmission_worldmap_mode"), CloseDetails, Look: PhoneLook.Yellow));
        else
        {
            cells.Add(new("mode", ClientFormat.Format(Own("show"), T(WorldMapState.ModeLabel(Map.Mode))), ShowModes));
            cells.Add(new("settings", T("$s_worldmap_setting"), Map.ToggleSettings));
            if (Map.MissionsShown) cells.Add(new("goals", T("$s_fieldmission_title"), Map.ToggleMissions));
        }
        if (Map.FortressShown) cells.Add(new("fortress", T("$s_worldmap_sky_fortress_mode"), Map.ToggleFortress, Look: Map.Following ? PhoneLook.Yellow : PhoneLook.Grey));
        cells.Add(new("locate", Own("locate"), () => Map.LocateAsked?.Invoke(), Icon: Sign + "mypc:still"));
        var box = foot.Box;
        if (Map.Attacks >= 0)
        {
            int wide = (box.W - M.Gap) / (cells.Count + 1);
            var left = new PhonePart { Name = "attacks", Kind = PhoneKind.Field, Look = PhoneLook.Field, Box = box with { W = wide }, Row = "foot" };
            foot.Parts.Add(Kit.Face(left, $"{T("$s_worldmap_take_aircraft")} {Map.Attacks}", M.Big, PhoneKit.White));
            box = new PhoneRect(box.X + wide + M.Gap, box.Y, box.W - wide - M.Gap, box.H);
        }
        Kit.ButtonRow(foot.Parts, "foot", box, cells, M.Big, M.S(64));
    }

    void ShowModes()
    {
        var cells = new List<PhoneKit.Cell>();
        for (int i = 0; i < WorldMapState.Modes; i++)
        {
            int mode = i;
            cells.Add(new("mode " + i, T(WorldMapState.ModeLabel(i)), () => Map.PickMode(mode), Look: i == Map.Mode ? PhoneLook.Yellow : PhoneLook.Grey));
        }
        MenuOver("mode", "modes", cells);
    }

    const string Settings = "settings";
    /// <summary>The two filters as boxes in a menu that stays open until they are saved; a tap beside it leaves them as they were.</summary>
    void ShowSettings()
    {
        if (!Map.SettingsOpen) { if (PopupName == Settings) ClosePopup(); return; }
        MenuOver("settings", Settings, new PhoneKit.Cell[]
        {
            new("filter 0", T("$s_worldmap_setting_check3"), () => Map.PickFilter(0), Icon: Box(Map.Filter(0)), Lined: true),
            new("filter 1", T("$s_worldmap_setting_check4"), () => Map.PickFilter(1), Icon: Box(Map.Filter(1)), Lined: true),
            new("save settings", T(OkLabel), Map.SaveSettings, Look: PhoneLook.Yellow),
        });
    }
    static string Box(bool on) => on ? PhoneQuestWindow.BoxOn : PhoneQuestWindow.BoxOff;
    const string OkLabel = "$s_worldmap_setting_ok";

    /// <summary>A menu is about to open: the settings are not left, though theirs is not there yet.</summary>
    bool opening;

    /// <summary>A menu that ends over its button, both with the same middle where the page has the room.</summary>
    void MenuOver(string button, string name, IReadOnlyList<PhoneKit.Cell> cells)
    {
        opening = true;
        Settle();
        opening = false;
        int wide = M.S(860);
        var over = foot.Find(button)?.Box ?? foot.Box;
        int right = Math.Clamp(over.X + (over.W + wide) / 2, Inside.X + wide, Inside.Right);
        ShowMenu(name, map, cells, wide, right);
    }

    // ---- the title bar: the islands, and the search in their place

    protected override void BuildOwn(PhoneRect box)
    {
        if (SearchOpen) return;
        if (!Map.MissionMode)
        {
            Bar.Parts.Add(Kit.Button("open search", new PhoneRect(box.Right - M.Button, box.Y, M.Button, box.H), null, SearchTapped, icon: "search", iconHeight: M.S(56), row: "title bar"));
            box = box with { W = box.W - M.Button - M.Gap };
        }
        var cells = new PhoneKit.Cell[Map.Islands];
        for (int i = 0; i < cells.Length; i++)
        {
            int tab = i;
            cells[i] = new("island " + i, T(Map.IslandLabel(i)), () => Map.PickIsland(tab));
        }
        Kit.TabRow(Bar.Parts, "title bar", box, cells, Map.ShownIsland, M.Big);
    }

    /// <summary>The size of the typed text.</summary>
    public int SearchTextSize => M.S(42);
    public bool SearchOpen => !SearchEdges.Empty;

    /// <summary>It is open while somebody types or a text stands in it; a tapped field empties it, as in the other window.</summary>
    public void OpenSearch(bool on)
    {
        if (on == SearchOpen) return;
        SearchEdges = on ? OwnEdges : default;
        Mark(Bar);
    }

    /// <summary>The search as it stands, for the same page laid out again.</summary>
    public (string Text, bool Open, bool Typing) Search
    {
        get => (Map.SearchText, SearchOpen, Map.SearchFocused);
        set
        {
            OpenSearch(value.Open);
            if (value.Text.Length > 0) Map.SearchText = value.Text;
            if (value.Typing) Map.FocusSearch(true);
        }
    }

    void SearchMoved()
    {
        if (Map.MissionMode) OpenSearch(false);
        else OpenSearch(Map.SearchText.Length > 0 || Map.SearchFocused);
        ShowSearch(Map.SearchText, Map.SearchFocused);
    }

    protected override void SearchTapped()
    {
        OpenSearch(true);
        Map.FocusSearch(true);
    }

    protected override void SearchCleared()
    {
        Map.SearchText = "";
        if (Map.SearchFocused) Map.FocusSearch(false);
        OpenSearch(false);
    }

    /// <summary>The way back: the search, then the panel over the map.</summary>
    protected override bool LeaveSearch()
    {
        if (SearchOpen) { SearchCleared(); return true; }
        if (details.Hidden) return false;
        CloseDetails();
        return true;
    }

    // ---- the panel over the map

    bool begun, quiet;

    /// <summary>The controller gave details. The ones of the own field, which it gives when the map opens, do not open the panel.</summary>
    void DetailsCame()
    {
        bool first = !begun;
        begun = true;
        if (Map.DetailField != 0 && Map.DetailField != chosenId && !first) Choose(Map.DetailField, false);
        else if (Map.DetailField == 0) Choose(0, false);
        if (quiet || first && !Map.MissionMode) return;
        details.List.Scroll.Jump(0);
        OpenDetails();
    }

    void OpenDetails()
    {
        if (!details.Hidden) return;
        details.Hidden = false;
        view.Covered = Inside.Right - details.Box.X;
        details.Stale = false;
        Mark(details);
    }

    /// <summary>Shuts the panel; with it the view of the goals ends, which only shows there.</summary>
    public void CloseDetails()
    {
        if (Map.MissionMode)
        {
            quiet = true;
            Map.ToggleMissions();
            quiet = false;
        }
        Choose(0, false);
        if (details.Hidden) return;
        details.Hidden = true;
        view.Covered = 0;
        details.Stale = false;
        Mark(details);
    }

    /// <summary>What the page shows, for the same page laid out again: the field its panel tells of, and where the map stands. The field's
    /// details are the controller's to give again (<see cref="WorldMapController.ChooseAgain"/>).</summary>
    public (uint Field, bool Flies, bool Open, double MapX, double MapY, double Share) Shown
    {
        get
        {
            var (x, y) = view.MapPoint(view.Left + view.Free / 2, view.Top + view.Height / 2);
            return (chosenId, chosenFlies, !details.Hidden, x, y, view.Share);
        }
        set
        {
            if (value.Open && !Map.MissionMode && value.Field != 0)
            {
                Choose(value.Field, value.Flies);
                OpenDetails();
            }
            view.Share = value.Share;
            view.Show(value.MapX, value.MapY);
        }
    }

    readonly List<int> tops = new();        // of the rows, in the list
    readonly List<string> texts = new();
    int firstRow, lastRow;
    const int NearRows = 40;

    void BuildDetails()
    {
        var l = details.List;
        l.Clear();
        l.Bar = default;
        l.Row = 0;
        int g = M.Gap;
        var box = details.Box;
        details.Parts.Add(new PhonePart { Name = "panel", Kind = PhoneKind.Panel, Look = PhoneLook.Panel, Box = box });
        var content = new PhoneRect(box.X + g, box.Y + g, box.W - 2 * g, box.H - 2 * g);
        int top = content.Y;
        BuildHead(new PhoneRect(content.X, top, content.W, M.Foot));
        top += M.Foot + g;
        if (Map.MissionMode) top = BuildGoals(content, top);
        details.Parts.Add(Kit.Divider(content.X, top, content.W));
        top += M.S(3) + g;
        int bottom = content.Bottom;
        var actions = Actions();
        if (actions.Count > 0)
        {
            bottom -= M.Foot;
            Kit.ButtonRow(details.Parts, "actions", new PhoneRect(content.X, bottom, content.W, M.Foot), actions, M.Big, M.S(72));
            bottom -= g;
        }
        l.View = new PhoneRect(content.X, top, content.W, bottom - top);
        BuildRows(l);
        // a finger held on one of them means the field it was put on
        string of = Map.DetailField.ToString(System.Globalization.CultureInfo.InvariantCulture);
        foreach (var p in details.Parts) p.Key = of;
        foreach (var p in l.Parts) p.Key = of;
        if (l.Content > l.View.H) l.Bar = new PhoneRect(box.Right - M.S(13), l.View.Y, M.S(6), l.View.H);
    }

    string RowText(int row) => PhoneMarkup.Text(Map.Rows[row].Text);

    void BuildHead(PhoneRect box)
    {
        var close = new PhoneRect(box.Right - M.Button, box.Y, M.Button, box.H);
        details.Parts.Add(Kit.Button("close details", close, null, CloseDetails, icon: "close", iconHeight: M.S(48)));
        string title = Map.MissionMode ? T("$s_fieldmission_title") : Map.DetailField == 0 ? Own("finds") : TitleRow is >= 0 and var row ? RowText(row) : "";
        double width = close.X - 2 * M.Gap - box.X - M.Gap;
        var (lines, size) = Kit.Fit(title, M.Big, width, box.H);
        for (int i = 0; i < lines.Length; i++)
            details.Parts.Add(Kit.Text("title " + i, lines[i], size, PhoneKit.White, box.X + M.Gap, box.Y + box.H / 2 + (int)Math.Round((i - (lines.Length - 1) / 2.0) * PhoneKit.LinePitch(size))));
    }

    /// <summary>The row with the field's name; none among a search's finds.</summary>
    int TitleRow => Map.DetailField != 0 && Map.Rows.Count > 0 && Map.Rows[0].Line == MapLine.Title ? 0 : -1;

    /// <summary>The exploration's progress and its reward, over the field's goals.</summary>
    int BuildGoals(PhoneRect box, int y)
    {
        int g = M.Gap, size = M.Text(40), line = M.Text(58), n = 0;
        string progress = PhoneMarkup.Text(Map.MissionRate), count = PhoneMarkup.Text(Map.MissionCount);
        details.Parts.Add(Kit.Text("rate", progress, M.S(46), PhoneKit.Gold, box.X + g, y + line / 2, width: box.W / 2 - g));
        details.Parts.Add(Kit.Text("count", count, M.S(42), PhoneKit.White, box.Right - g, y + line / 2, PhoneAlign.Right, box.W / 2 - g));
        y += line;
        foreach (var part in PhoneMarkup.Plain(Map.MissionText, Soft))
            foreach (var runs in Kit.Wrap(part.Runs, size, box.W - 2 * g))
            {
                details.Parts.Add(Kit.Line("text " + n++, runs, size, box.X + g, y, line));
                y += line;
            }
        y += g;
        int x = box.X;
        details.Parts.Add(Step("previous", -1, new PhoneRect(x, y, M.Button, M.Foot), Map.HasPrev));
        x += M.Button + g;
        var slot = Kit.SlotAt("reward", 0, new PhoneRect(x, y, M.Foot, M.Foot), ShowItem);
        slot.Binding = Map.RewardSlot;
        details.Parts.Add(slot);
        x += M.Foot + g;
        details.Parts.Add(Step("next", 1, new PhoneRect(x, y, M.Button, M.Foot), Map.HasNext));
        x += M.Button + g;
        string take = Map.RewardText.Length > 0 ? PhoneMarkup.Text(Map.RewardText) : T("$s_fieldmission_reward");
        details.Parts.Add(Kit.Button("take", new PhoneRect(x, y, box.Right - x, M.Foot), take, Map.TakeReward, PhoneLook.Yellow, Map.RewardReady ? null : PhoneMarkup.Text(Map.MissionText), M.Big));
        return y + M.Foot + g;
    }

    PhonePart Step(string name, int way, PhoneRect box, bool can)
    {
        var p = Kit.Button(name, box, null, () => Map.StepReward(way), why: can ? null : " ", icon: way < 0 ? "back" : "arrow", iconHeight: M.S(56));
        p.Again = true;
        return p;
    }

    /// <summary>What can be asked for with the shown field. Each asks once more itself before something is paid.</summary>
    List<PhoneKit.Cell> Actions()
    {
        var cells = new List<PhoneKit.Cell>();
        if (Map.MissionMode || Map.DetailField == 0) return cells;
        var f = Chosen;
        if (f != null && f.Has(MapMark.Taxi) && WorldMapState.TakesTaxi(f))
            cells.Add(new("taxi", Own("taxi") + (PhoneMarkup.Text(f.TaxiCost) is { Length: > 0 } cost ? "\n" + cost : ""), () => Map.AskTaxi(f), Icon: TaxiPicture, Look: PhoneLook.Yellow));
        if (TitleRow is >= 0 and var row && Map.Rows[row].Button != null)
            cells.Add(new("air taxi", ClientFormat.Format(Own("air_taxi"), Map.Tickets + Map.AdvancedTickets), () => Map.PickRowButton(row), Icon: AirTaxiPicture));
        if (f != null && f.Has(MapMark.Boss) && BossOpens(f.Field)) cells.Add(new("boss", Own("boss"), () => Map.AskBoss(f), Icon: BossPicture));
        if (f != null && f.Has(MapMark.Portal)) cells.Add(new("portal", Own("portal"), () => Map.AskPortal(f), Icon: PortalPicture));
        return cells;
    }

    // ---- the panel's list

    void BuildRows(PhoneList l)
    {
        int g = M.Gap, y = 0;
        l.Rim = M.Rim;
        tops.Clear();
        texts.Clear();
        if (Map.MissionMode && TitleRow is >= 0 and var title) y = Heading(l, "field", RowText(title), y, null);
        else if (Chosen is { } f) y = BuildSigns(l, f, y);
        for (int i = 0; i < Map.Rows.Count; i++)
        {
            tops.Add(y);
            var row = Map.Rows[i];
            if (i != TitleRow) y += HeightOf(row, l.View.W, i);
        }
        tops.Add(y);
        l.Content = Math.Max(0, y);
        l.Sized();
        (firstRow, lastRow) = Near();
        for (int i = firstRow; i <= lastRow; i++) if (i != TitleRow) BuildRow(l, i);
    }

    static bool Takes(MapRow r) => r.Line == MapLine.Row && (r.Field != 0 || r.Button != null);

    readonly Dictionary<int, List<PhoneRun[]>> wrapped = new();
    int HeightOf(MapRow r, int width, int row)
    {
        if (row == 0 || row == TitleRow + 1) wrapped.Clear();
        if (r.Line == MapLine.Heading) return M.S(84);
        if (Takes(r)) return M.Button + M.Gap;
        var lines = new List<PhoneRun[]>();
        foreach (var part in PhoneMarkup.Plain(r.Text, PhoneKit.White)) lines.AddRange(Kit.Wrap(part.Runs, M.Text(40), width - 3 * M.Gap));
        wrapped[row] = lines;
        return Math.Max(1, lines.Count) * M.Text(58);
    }

    int Heading(PhoneList l, string name, string text, int y, string picture)
    {
        int high = M.S(84);
        l.Parts.Add(Kit.Text(name, text, M.S(42), PhoneKit.Gold, M.Gap, y + high / 2, width: l.View.W - 2 * M.Gap));
        return y + high;
    }

    void BuildRow(PhoneList l, int i)
    {
        var r = Map.Rows[i];
        int y = tops[i], g = M.Gap;
        if (r.Line == MapLine.Heading) { Heading(l, "heading " + i, T(r.Text), y, r.Sign); return; }
        if (!Takes(r))
        {
            if (!wrapped.TryGetValue(i, out var lines)) return;
            for (int k = 0; k < lines.Count; k++) l.Parts.Add(Kit.Line($"row {i} {k}", lines[k], M.Text(40), 2 * g, y + k * M.Text(58), M.Text(58)));
            return;
        }
        string picture = r.Button != null && Array.IndexOf(RowButtons, r.Button) is >= 0 and var kind ? RowPictures[kind] : null;
        int width = l.View.W - (picture != null ? M.Button + g : 0);
        bool on = i == Map.ChosenRow;
        var p = new PhonePart { Name = "row " + i, Kind = PhoneKind.Field, Look = on ? PhoneLook.CardOn : PhoneLook.Card, Box = new PhoneRect(0, y, width, M.Button), Clicks = true, Chosen = on };
        if (r.Field != 0) p.Tap = () => Map.PickRow(i);
        var (label, size) = Kit.Fit(RowText(i), M.S(42), width - 4 * g, M.Button - 2 * M.TextMargin);
        p.Label = string.Join('\n', label);
        p.LabelSize = size;
        for (int k = 0; k < label.Length; k++) p.Texts.Add(new PhoneText(label[k], size, PhoneKit.White, 2 * g, y + M.Button / 2 + (int)Math.Round((k - (label.Length - 1) / 2.0) * PhoneKit.LinePitch(size))));
        l.Parts.Add(p);
        if (picture != null) l.Parts.Add(Kit.Button("row button " + i, new PhoneRect(width + g, y, M.Button, M.Button), null, () => Map.PickRowButton(i), icon: picture, iconHeight: M.S(76)));
    }

    /// <summary>Only the rows in the view, and as many above and below it, have parts: a search finds hundreds.</summary>
    (int First, int Last) Near()
    {
        int n = Map.Rows.Count;
        if (n <= NearRows) return (0, n - 1);
        int at = details.List.Scroll.Offset, high = details.List.View.H, first = 0, last = n - 1;
        while (first < last && tops[first + 1] < at - high) first++;
        while (last > first && tops[last] > at + 2 * high) last--;
        return (first, last);
    }

    void KeepNear()
    {
        if (details.Hidden || details.Stale || tops.Count != Map.Rows.Count + 1 || Map.Rows.Count <= NearRows) return;
        int at = details.List.Scroll.Offset, half = details.List.View.H / 2;
        if (firstRow > 0 && at - half < tops[firstRow] || lastRow < Map.Rows.Count - 1 && at + details.List.View.H + half > tops[lastRow + 1]) Mark(details);
    }

    /// <summary>What the field's signs say when a mouse rests on them, each with its sign.</summary>
    int BuildSigns(PhoneList l, MapField f, int y)
    {
        int from = y, g = M.Gap, column = M.S(76), size = M.Text(40), line = M.Text(58), n = 0;
        if (f.Sealed) Say(null, T("$s_worldmap_unknown_area"));
        foreach (var (mark, picture) in Signs)
        {
            if (!f.Has(mark)) continue;
            switch (mark)
            {
                case MapMark.Self: Say(picture, f.Self); break;
                case MapMark.House: Say(picture, f.House); break;
                case MapMark.Gate: Say(picture, f.Gate); break;
                case MapMark.Npc: Say(picture, f.NpcTip); break;
                case MapMark.Stars: Say(picture, f.StarsTip); break;
                case MapMark.Ranking: Say(picture, f.RankingChannel); break;
                case MapMark.Party: Pairs(picture, f.Party, f.PartyChannels); break;
                case MapMark.Buddy: Pairs(picture, f.Buddies, f.BuddyChannels); break;
                case MapMark.Quest: Pairs(picture, f.Quests, f.QuestLevels); break;
                case MapMark.Portal: Pairs(picture, f.Portals, f.PortalTimes); break;
                case MapMark.Taxi when !WorldMapState.TakesTaxi(f): Pairs(picture, new[] { f.TaxiTitle, f.TaxiText }, new[] { f.TaxiCost }); break;
                case MapMark.Boss when BossTip(f.Field) is { } tip:
                    Say(picture, tip.TryGetValue("text", out var text) ? text as string : null);
                    if (tip.TryGetValue("channels", out var c) && c is string[] channels) foreach (string at in channels) Say(null, at);
                    if (tip.TryGetValue("extra", out var extra)) Say(null, extra as string);
                    break;
            }
        }
        return y > from ? y + g : y;

        void Pairs(string picture, string[] of, string[] with)
        {
            for (int i = 0; i < of.Length; i++) { Say(i == 0 ? picture : null, i < with.Length && with[i].Length > 0 ? of[i] + " \u00b7 " + with[i] : of[i]); }
        }
        void Say(string picture, string html)
        {
            if (string.IsNullOrEmpty(html)) return;
            bool first = true;
            foreach (var part in PhoneMarkup.Plain(html, Soft))
                foreach (var runs in Kit.Wrap(part.Runs, size, l.View.W - column - 3 * g))
                {
                    if (first && picture != null && Kit.Font.Shape(picture) is > 0 and var shape)
                    {
                        int high = Math.Min(M.S(56), line - M.S(8)), wide = (int)Math.Round(high * shape);
                        if (wide > column) (high, wide) = ((int)Math.Round(column / shape), column);
                        var p = new PhonePart { Name = "sign " + n, Kind = PhoneKind.Picture, Box = new PhoneRect(g + (column - wide) / 2, y + (line - high) / 2, wide, high) };
                        p.Icons.Add(new PhoneIcon(picture, p.Box));
                        l.Parts.Add(p);
                    }
                    first = false;
                    l.Parts.Add(Kit.Line("says " + n++, runs, size, 2 * g + column, y, line));
                    y += line;
                }
        }
    }

    // ---- the reward's item

    readonly PhoneSheet item = new();
    string itemSlot;
    const string ItemPopup = "item";

    void ShowItem()
    {
        itemSlot = Map.RewardSlot;
        if (itemSlot.Length == 0 || ItemTooltip(itemSlot) is not { Count: > 0 } tip) return;
        item.Clear();
        ItemSheet.Fill(item, tip, "", "");
        (item.Slot, item.Binding) = (0, itemSlot);
        item.Main = new PhoneKit.Cell("item ok", T(OkLabel), ClosePopup, Look: PhoneLook.Yellow);
        int wide = Math.Min(M.S(DetailWidth), details.Box.X - M.Gap - Inside.X);
        OpenPopup(ItemPopup, map.Box, () => { PopupPanel(details.Box.X - M.Gap - wide, Inside.Y, wide, Inside.H); BuildSheet(Popup, item); });
    }
}
