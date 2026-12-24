using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

// The functions UIMinimapDialog calls on its movie (uiminimapentity.cpp), under their names on the clip that stands in for it, so
// the controller makes the same calls to either form.
public sealed partial class NativeMinimap
{
    void AddCalls()
    {
        var e = Host.Entity;
        void On(AsObject to, string name, Func<object[], object> f) =>
            to.SetDynamic(name, new AsPlainFunction(Host.RT, new NativeMethod(name, (_, a) => f(a))));
        void Do(string name, Action<object[]> f) => On(e, name, a => { f(a); return Rt.Undef; });

        Do("initData", a => InitData((AsObject)a[0]));
        Do("removeField", _ => SetPicture(null));
        On(e, "createFieldEntity", a => CreateField(Text(a, 1)));
        On(e, "createEntity", a => Create((AsObject)a[0]));
        On(e, "changeEntityData", a => At(a, 0) is MinimapMarker m ? Change(m, (AsObject)a[1]) : null);
        Do("changeEntityFrame", a => { if (At(a, 0) is MinimapMarker m) m.Frame = Text(a, 1); });
        Do("removeEntity", a => { if (At(a, 0) is MinimapMarker m) Remove(m); RemovePlayer(Text(a, 1)); });
        Do("createPlayer", a => AddPlayer((AsObject)a[0]));
        Do("buildPlayers", _ => PlayersChanged());
        Do("changePlayer", a => ChangePlayer(Text(a, 0), Text(a, 1)));
        Do("visiblePlayers", a => ShowPlayers(Rt.ToBoolean(At(a, 0))));
        Do("buildChannelList", a => SetChannels(At(a, 0) as AsArray, Rt.ToInt32(At(a, 1)), Text(a, 3)));
        Do("setSelectedChannel", a => { int id = Rt.ToInt32(At(a, 0)); if (ChannelRows.FindIndex(r => r.Id == id) is var i and >= 0) Select(i); });
        Do("onTabKeyDown", _ => ShowLarge());
        Do("onTabKeyUp", _ => EndLarge());
        On(e, "isUsingTab", _ => Rt.Box(Large));
        Do("changeStageSize", _ => StageChanged());
        Do("setScale", a => SetMovieZoom(Rt.ToNumber(At(a, 0)), Rt.ToBoolean(At(a, 1))));
        On(e, "mouseContains", _ => Rt.Box(Pointed() is { } at && At(at.X, at.Y) != null));    // the title and the players too
        On(e, "getLocal", _ => Pointed() is { } at && Scale > 0
            ? Host.Obj(("x", (at.X - FieldX) / Scale), ("y", (at.Y - PanelTop - FieldY) / Scale)) : null);
        On(e, "getGlobalX", a => Rt.Num(At(a, 0) is MinimapMarker m ? Global(m).X : 0));     // 0: not on the shown map
        On(e, "getGlobalY", a => Rt.Num(At(a, 0) is MinimapMarker m ? Global(m).Y : 0));
        On(e, "getSaveData", _ => Save());

        var panel = new AsObject(Host.RT.ObjectClass);
        On(panel, "getZoom", _ => Rt.Num(Zoom));
        On(panel, "changeFieldScale", a => { SetZoom(Rt.ToNumber(At(a, 0)), Rt.ToBoolean(At(a, 1))); return Rt.Undef; });
        On(panel, "checkIcons", a =>
        {
            if (At(a, 0) is AsArray checks)
                foreach (var c in checks.Items) if (c is AsObject o) ShowLayer(Rt.ToString(o.GetDynamic("layer")), Rt.ToBoolean(o.GetDynamic("check")));
            return Rt.Undef;
        });
        e.SetDynamic("m_maxpanel", panel);
    }

    static object At(object[] a, int i) => i < a.Length ? a[i] : null;
    static string Text(object[] a, int i) => At(a, i) is { } v && !Rt.IsNullish(v) ? Rt.ToString(v) : "";
    static string Text(AsObject o, string key) => o.GetDynamic(key) is { } v && !Rt.IsNullish(v) ? Rt.ToString(v) : "";
    static bool Flag(AsObject o, string key) => Rt.ToBoolean(o.GetDynamic(key));
    static double Number(AsObject o, string key) => Rt.ToNumber(o.GetDynamic(key));

    /// <summary>The mouse in the window, or the finger that asked.</summary>
    (double X, double Y)? Pointed() => touched ?? Mouse();

    (double X, double Y) Global(MinimapMarker m)
    {
        var (x, y) = PlaceIn(m);
        return !Minimized && In(MapCut, x, PanelTop + y) ? Root.LocalToGlobal(x, PanelTop + y) : default;
    }

    /// <summary>BuildUIData's data.</summary>
    void InitData(AsObject d)
    {
        CloseList();
        MapName = Text(d, "fieldname");
        Forced = Flag(d, "forceMinimize");
        forcedFrom = Flag(d, "minimize");
        Minimized = Forced || View == null && forcedFrom;
        if (View != null) ownMinimized = forcedFrom;
        ReportShown = Flag(d, "reportVisible");
        (BackAlpha, MapAlpha) = (Percent(Number(d, "bgAlpha")), Percent(Number(d, "mapAlpha")));
        if (View == null)
        {
            double height = Math.Clamp(Number(d, "height") - PanelBelowPlayersY, BaseHeight, MaxHeight);
            SetSize(height, Number(d, "width") is > 0 and var wide ? Math.Clamp(wide, BaseWidth, WidthOf(MaxHeight)) : WidthOf(height));
        }
        IconRows.Clear();
        if (d.GetDynamic("showentity") is AsArray icons)
            foreach (var o in icons.Items.OfType<AsObject>().OrderBy(o => Number(o, "displayOrder")))
            {
                string layer = Text(o, "layer"), key = Text(o, "textKey");
                bool on = Flag(o, "state");
                IconRows.Add(new MinimapRow { Id = Array.IndexOf(Layers, layer), Index = IconRows.Count, Layer = layer, Icon = Text(o, "iconSuffix"), On = on,
                    Text = Host.Player.Translate?.Invoke(key) ?? key });
                ShowLayer(layer, on);
            }
        SetChannels(d.GetDynamic("channel") as AsArray, Rt.ToInt32(d.GetDynamic("selectedchannel")), Text(d, "channelgroup"));
        (MapAlphaWord, BackAlphaWord) = (Text(d, "mapAlphaPrefix"), Text(d, "bgAlphaPrefix"));
        WindowChanged();
        if (Forced && !forcedFrom) Send("OnToggleMode", true);
        SetMovieZoom(Number(d, "scale"), Flag(d, "fullmap"));
    }

    static double Percent(double v) => double.IsNaN(v) ? 100 : Math.Clamp(v, 0, 100);

    /// <summary>The percent of a slider as it is written and saved.</summary>
    public static double Whole(double percent) => Math.Floor(percent + 1e-6);

    /// <summary>The words before the percent at a slider's thumb.</summary>
    public string MapAlphaWord { get; private set; } = "";
    public string BackAlphaWord { get; private set; } = "";

    public void SetMapAlpha(double percent)
    {
        if (percent == MapAlpha) return;
        MapAlpha = percent;
        Mark(Marks.Sliders);
    }

    public void SetBackAlpha(double percent)
    {
        if (percent == BackAlpha) return;
        BackAlpha = percent;
        Mark(Marks.Sliders);
    }

    /// <summary>Whether the player has the window minimized, behind a field that forces it.</summary>
    bool forcedFrom;

    /// <summary>getSaveData: a large map for the held key is saved as what it goes back to, a view from outside as the own size behind it.</summary>
    AsObject Save()
    {
        var (height, width) = View != null ? (ownHeight, ownWidth) : Large ? (keptHeight, keptWidth) : (Height, Width);
        return Host.Obj(("width", Math.Ceiling(width)), ("height", Math.Ceiling(height + PanelBelowPlayersY)), ("scale", Large ? keptZoom : Zoom), ("bgAlpha", Whole(BackAlpha)), ("mapAlpha", Whole(MapAlpha)),
            ("fullmap", Large ? keptWhole : WholeMap), ("minimize", Forced ? forcedFrom : View != null ? ownMinimized : Large ? keptMinimized : Minimized));
    }

    void SetChannels(AsArray rows, int selected, string group)
    {
        // a channel keeps its row: the mouse may be on it, or have gone down on it
        var before = ChannelRows.ToList();
        ChannelRows.Clear();
        if (rows != null)
            foreach (var o in rows.Items.OfType<AsObject>())
            {
                int id = Rt.ToInt32(o.GetDynamic("id"));
                var row = before.Find(r => r.Id == id) ?? new MinimapRow { Id = id };
                before.Remove(row);
                (row.Index, row.Text, row.Chosen) = (ChannelRows.Count, group + " " + Text(o, "labelDropdown"), Text(o, "label"));
                ChannelRows.Add(row);
            }
        ChannelGroup = group;
        SelectedRow = selected;
        ChannelText = selected >= 0 && selected < ChannelRows.Count ? ChannelRows[selected].Chosen : "";
        if (Open == Channel) { PlaceScroll(); HitsChanged(); hoverStale = true; }
        Mark(Marks.Titles | Marks.List);
    }

    /// <summary>The name of the field's group of channels, before each row's number.</summary>
    public string ChannelGroup { get; private set; } = "";

    void ShowPlayers(bool shown)
    {
        if (shown == PlayersShown) return;
        PlayersShown = shown;
        WindowChanged();
    }

    // ---- the picture

    void SetPicture(MinimapPicture p)
    {
        if (Picture == null && p == null) return;
        Picture = p;
        Mark(Marks.Picture | Marks.Field);
    }

    MinimapPicture CreateField(string file)
    {
        if (string.IsNullOrEmpty(file) || Host.Player.ImageSize?.Invoke(file) is not { } size) return null;
        SetPicture(new MinimapPicture(this, Host.RT.ObjectClass, file, size.W, size.H));
        Refit();
        return Picture;
    }

    /// <summary>The movie tells of its loaded picture a while after the call; here it is there at once, and told of when the controller
    /// has it.</summary>
    internal void FieldLoaded()
    {
        if (Picture != null) Send("onFieldLoadComplete", Picture);
    }

    // ---- marks

    MinimapMarker Create(AsObject d)
    {
        string icon = Text(d, "mcname");
        if (!owner.NativeHasMark(icon)) return null;
        var m = new MinimapMarker(this, Host.RT.ObjectClass, icon)
        {
            Text = Text(d, "name"), HasLabel = Flag(d, "showtext"), GuideName = Text(d, "guideName"), ShowsGuide = Flag(d, "showguide"),
            Faded = Flag(d, "inFieldNpc"), UserFunction = d.GetDynamic("userFunction") as AsFunction,
        };
        m.Frame = Text(d, "frame");
        (m.X, m.Y, m.Visible) = (Number(d, "x"), Number(d, "y"), Flag(d, "visible"));
        Join(m, Text(d, "layer"));
        return m;
    }

    /// <summary>changeEntityData: only what is given changes. Another picture is another mark at the end of its layer, as the movie
    /// makes a new clip, and so is a mark whose layer is given; else it stays between the marks it lay between. A picture the files
    /// lack ends the mark.</summary>
    MinimapMarker Change(MinimapMarker m, AsObject d)
    {
        bool has(string key) => d.HasDynamic(key);
        string layer = has("layer") ? Text(d, "layer") : LayerNameOf(m);
        if (has("name")) m.Text = Text(d, "name");
        if (has("showtext")) m.HasLabel = Flag(d, "showtext");
        if (has("guideName")) m.GuideName = Text(d, "guideName");
        if (has("showguide")) m.ShowsGuide = Flag(d, "showguide");
        if (has("inFieldNpc")) m.Faded = Flag(d, "inFieldNpc");
        if (has("userFunction")) m.UserFunction = d.GetDynamic("userFunction") as AsFunction;
        if (has("x")) m.X = Number(d, "x");
        if (has("y")) m.Y = Number(d, "y");
        int place = has("layer") ? -1 : MarksOf(m).IndexOf(m);
        Leave(m);
        if (has("mcname") && Text(d, "mcname") is var icon && icon != m.Icon)
        {
            if (!owner.NativeHasMark(icon)) { Ended(m); return null; }
            var next = new MinimapMarker(this, Host.RT.ObjectClass, icon)
            {
                Text = m.Text, HasLabel = m.HasLabel, GuideName = m.GuideName, ShowsGuide = m.ShowsGuide, Faded = m.Faded, UserFunction = m.UserFunction,
            };
            (next.Frame, next.X, next.Y, next.Visible, next.Size) = (m.Frame, m.X, m.Y, m.Visible, m.Size);
            Ended(m);
            (m, place) = (next, -1);
        }
        if (has("frame")) m.Frame = Text(d, "frame");
        if (has("visible")) m.Visible = Flag(d, "visible");
        m.Rank = null;
        Join(m, layer, place);
        m.Tell(MinimapMarker.Changes.Text | MinimapMarker.Changes.Place);
        return m;
    }

    string LayerNameOf(MinimapMarker m) => m.Layer >= 0 ? Layers[m.Layer] : "";

    List<MinimapMarker> MarksOf(MinimapMarker m) => m.Layer >= 0 ? LayerMarks[m.Layer] : LooseMarks;

    /// <summary>Puts a mark into its layer: on top of the others, or at <paramref name="place"/> among them.</summary>
    void Join(MinimapMarker m, string layer, int place = -1)
    {
        m.Layer = Array.IndexOf(Layers, layer);
        var marks = MarksOf(m);
        marks.Insert(place < 0 ? marks.Count : place, m);
        m.Guide = !m.ShowsGuide ? MinimapGuide.None : layer switch
        {
            "portal" => MinimapGuide.Portal,
            "party" => MinimapGuide.Party,
            "quest_epic" or "quest_world" or "quest_repeat" or "quest_event" => MinimapGuide.Quest,
            "player" => MinimapGuide.Player,
            _ => MinimapGuide.None,
        };
        if (m.HasLabel) Labels.Add(m);
        if (m.Guide != MinimapGuide.None) Guides.Add(m);
        hoverStale = true;
        Mark(Marks.Order);
    }

    void Leave(MinimapMarker m)
    {
        MarksOf(m).Remove(m);
        Labels.Remove(m);
        Guides.Remove(m);
        hoverStale = true;
        Mark(Marks.Order);
    }

    void Remove(MinimapMarker m)
    {
        Leave(m);
        Ended(m);
    }

    /// <summary>The mark is gone, and with it what the mouse has of it.</summary>
    void Ended(MinimapMarker m)
    {
        if (ReferenceEquals(Hovered, m)) SetHovered(null);
        HideTip(m);
    }

    // ---- players

    void AddPlayer(AsObject d)
    {
        string id = Text(d, "charid"), image = Text(d, "imgpath");
        AsTooltip tip = null;
        if (d.GetDynamic("tooltipData") is AsObject t && AsTooltip.Text(Text(t, "id")) is { } words)
        {
            tip = words;
            tip.SetTooltipAlign(7);
        }
        if (Players.Find(o => o.CharacterId == id) is { } known)
        {
            known.Tooltip = tip;
            ChangePlayer(id, image);
            return;
        }
        Players.Add(new MinimapPlayer { CharacterId = id, Image = image, Tooltip = tip });
        PlayersChanged();
    }

    void ChangePlayer(string id, string image)
    {
        if (Players.Find(o => o.CharacterId == id) is not { } p || p.Image == image) return;
        p.Image = image;
        Mark(Marks.Players);
    }

    void RemovePlayer(string id)
    {
        if (id.Length == 0 || Players.FindIndex(o => o.CharacterId == id) is var i && i < 0) return;
        if (ReferenceEquals(Hovered, Players[i])) SetHovered(null);
        HideTip(Players[i]);
        Players.RemoveAt(i);
        PlayersChanged();
    }
}
