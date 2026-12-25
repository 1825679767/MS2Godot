using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>What stands on a field of the map, from the back to the front.</summary>
public enum MapMark
{
    None, Party, Buddy, Dungeon, Quest, Taxi, Self, Gate, House, Boss, Portal, Npc, Stars, Ranking, Found,
    // drawn, but neither explained nor pressed
    AirTaxi, Progress, Event,
}

/// <summary>A field of the shown world with all that stands on it, as the controller gives it (<see cref="WorldMapController.TileObject"/>,
/// <see cref="WorldMapController.AdditionalObject"/>).</summary>
public sealed class MapField
{
    public int Index, World, Type, Size;
    /// <summary>The place in the list the fields came in: which of two with one index lies on top.</summary>
    public int Order;
    public uint Field;
    public bool Town, Sealed, Shadow, Pvp, ShowName, Tracing;
    /// <summary>Only a picture: it has no name and no signs, and the mouse goes through it.</summary>
    public bool Scenery;
    /// <summary>An event's field: its tile has the light on, also where it has no tag.</summary>
    public bool EventLit;
    /// <summary>The corner of its picture on the map, and the size of the ground it stands on.</summary>
    public double X, Y, Width, Height;
    public string Name = "", Tooltip = "", Tag = "";
    public int TagAlign, TagX, TagY;
    public string Gate = "", Self = "", House = "", Boss, Npc, NpcTip = "", Dungeon;
    public string[] Portals = None, PortalTimes = None, Quests = None, QuestLevels = None, Party = None, PartyChannels = None, Buddies = None, BuddyChannels = None;
    public int[] QuestKinds = Array.Empty<int>();
    /// <summary>The taxi station's state: enabled, disabled, default (here) or active; empty for none.</summary>
    public string Taxi = "", TaxiCost = "", TaxiText = "", TaxiTitle = "";
    public bool GoodTaxi;
    public int Stars, StarsDone;
    public string StarsTip = "";
    /// <summary>The map shows the fields' goals: this one's signs give way to its stars.</summary>
    public bool StarsShown { get; private set; }
    bool allStars;
    string normal = "", grey = "";
    /// <summary>It came while the goals were on show already: without goals of its own it keeps its colours then.</summary>
    bool cameWithStars;
    /// <summary>The view of the goals was switched on or off.</summary>
    public void SwitchStars(bool on) => (StarsShown, cameWithStars) = (on, false);
    /// <summary>Its picture: the grey one for a field the character has not seen, and among the goals for one with goals left or none, seen or not.</summary>
    public string Image => (StarsShown ? !Cloud && !allStars && !(cameWithStars && Stars == 0) : Sealed && !Scenery) ? grey : normal;
    public string Event, EventText = "";
    public double EventX, EventY, EventScale = 1;
    // the radio button's part
    public bool Progress, Marked;
    public string Ranking, RankingChannel = "";

    static readonly string[] None = Array.Empty<string>();

    /// <summary>The row of the size's table (<see cref="WorldMapMarks"/>).</summary>
    public int Look => Size switch { 1 => 0, 2 => 1, 3 => Town ? 3 : 2, _ => 4 };
    public bool Flies => Type is 1 or 2;
    /// <summary>A cloud over the map: it lies above all fields and their signs, and floats.</summary>
    public bool Cloud => Type == 3;

    static object Of(IReadOnlyDictionary<string, object> o, string key) => o.TryGetValue(key, out var v) ? v : null;
    static string Text(IReadOnlyDictionary<string, object> o, string key) => Of(o, key) as string ?? "";
    static int Number(IReadOnlyDictionary<string, object> o, string key) => Of(o, key) is { } v ? Rt.ToInt32(v) : 0;
    static bool Yes(IReadOnlyDictionary<string, object> o, string key) => Of(o, key) is { } v && Rt.ToBoolean(v);
    static string[] Texts(IReadOnlyDictionary<string, object> o, string key)
    {
        if (Of(o, key) is not object[] { Length: > 0 } a) return None;
        var s = new string[a.Length];
        for (int i = 0; i < s.Length; i++) s[i] = a[i] as string ?? "";
        return s;
    }

    public static MapField Read(IReadOnlyDictionary<string, object> o)
    {
        var f = new MapField
        {
            Index = Number(o, "index"), World = Number(o, "continent"), Type = Number(o, "tileType"), Size = Math.Max(1, Number(o, "size")),
            Field = Of(o, "fieldSN") is { } sn ? Rt.ToUint32(sn) : 0,
            Town = Yes(o, "town"), Sealed = Yes(o, "sealed"), Shadow = Yes(o, "usingShadow"), Pvp = Yes(o, "pvpField"), ShowName = Yes(o, "showFieldName"), Tracing = Yes(o, "tracing"),
            Name = Text(o, "fieldName"), Tooltip = Text(o, "fieldTooltip"), Tag = Text(o, "nameMovie"),
            TagAlign = Number(o, "nameAlign"), TagX = Number(o, "nameAlignOffsetX"), TagY = Number(o, "nameAlignOffsetY"),
            Gate = Text(o, "shadowgate"), Self = Text(o, "mypc"), House = Text(o, "myhouse"),
            Boss = Yes(o, "bossIcon") ? Text(o, "bossFrameName") : null,
            Npc = Of(o, "specialFunctionNpc") as string, NpcTip = Text(o, "specialFunctionNpcTooltip"),
            Dungeon = Of(o, "dungeonType") as string,
            Portals = Texts(o, "portal"), PortalTimes = Texts(o, "portaltimes"),
            Party = Texts(o, "party"), PartyChannels = Texts(o, "partyChannel"), Buddies = Texts(o, "buddy"), BuddyChannels = Texts(o, "buddyChannel"),
            Quests = Texts(o, "quest"), QuestLevels = Texts(o, "questLevel"),
            TaxiCost = Text(o, "taxicost"), TaxiText = Text(o, "taxidesc"), TaxiTitle = Text(o, "taxiTitle"),
        };
        f.StarsShown = f.cameWithStars = Yes(o, "missionMode");
        f.Scenery = !f.Flies && !Yes(o, "publicField");
        f.ShowName &= !f.Scenery;
        (f.normal, f.grey) = (Text(o, "normalImage"), Text(o, "sealedImage"));
        if (f.Quests.Length > 0 && Of(o, "questType") is object[] kinds) f.QuestKinds = Array.ConvertAll(kinds, Rt.ToInt32);
        f.GoodTaxi = Text(o, "goodtaxi").Length > 0;
        f.Taxi = Text(o, f.GoodTaxi ? "goodtaxi" : "taxi");
        if (Of(o, "fieldMission") is IReadOnlyDictionary<string, object> stars)
        {
            int all = Number(stars, "total"), done = Number(stars, "clear");
            (f.Stars, f.StarsDone, f.StarsTip, f.allStars) = (Math.Min(WorldMapMarks.MostStars, all), done, Text(stars, "tooltip"), all > 0 && done >= all);
        }
        // an event without words lights its field and has no tag
        if ((f.EventLit = Yes(o, "eventField")) && Text(o, "eventIcon") is { Length: > 0 } icon && Text(o, "eventStr") is { Length: > 0 } words && WorldMapMarks.EventLooks.ContainsKey(icon))
        {
            (f.Event, f.EventText) = (icon, words);
            (f.EventX, f.EventY) = (Number(o, "eventTagOffsetX"), Number(o, "eventTagOffsetY"));
            f.EventScale = Of(o, "eventTagScale") is { } scale ? Rt.ToNumber(scale) : 1;
        }
        (f.X, f.Y) = WorldMapMarks.Canvas(Number(o, "gridX"), Number(o, "gridY"), Number(o, "gridZ"), f.Size);
        (f.Width, f.Height) = WorldMapMarks.Ground[f.Look];
        return f;
    }

    /// <summary>The radio button's part of the field anew.</summary>
    public void Add(IReadOnlyDictionary<string, object> o)
    {
        Progress = Number(o, "recommendMap") == 1 || Of(o, "quest") is object[] { Length: > 0 };
        Marked = Of(o, "fieldSearchID") is { } id && Rt.ToUint32(id) == Field;
        (Ranking, RankingChannel) = (Of(o, "ranking") as string, Text(o, "rankingChannel"));
        if (Ranking is "" or "0") Ranking = null;
    }

    /// <summary>The kind of the quests whose sign shows: the lowest of them.</summary>
    public int QuestKind
    {
        get
        {
            int least = int.MaxValue;
            foreach (int k in QuestKinds) least = Math.Min(least, k);
            return least;
        }
    }

    /// <summary>What shows of the field: in the view of the exploration's goals only its stars.</summary>
    public bool Has(MapMark mark) => !Scenery && (!StarsShown || mark is MapMark.Stars or MapMark.AirTaxi or MapMark.Event) && mark switch
    {
        MapMark.Party => Party.Length > 0,
        MapMark.Buddy => Buddies.Length > 0,
        MapMark.Dungeon => Dungeon != null,
        MapMark.Quest => Quests.Length > 0,
        // a field not found yet keeps its station, its npc and its boss to itself
        MapMark.Taxi => Taxi.Length > 0 && !Sealed,
        MapMark.Self => Self.Length > 0,
        MapMark.Gate => Gate.Length > 0,
        MapMark.House => House.Length > 0,
        MapMark.Boss => Boss != null && !Sealed,
        MapMark.Portal => Portals.Length > 0,
        MapMark.Npc => Npc != null && !Sealed,
        MapMark.Stars => StarsShown && Stars > 0,
        MapMark.Ranking => Ranking != null,
        MapMark.Found => Marked,
        MapMark.Progress => Progress,
        MapMark.Event => Event != null && !Cloud,
        MapMark.AirTaxi => !Flies,
        _ => false,
    };
}

/// <summary>Where the fields lie on the map and the marks on a field: the places the original window shows them at, measured on the
/// running one for every size of field.</summary>
public static class WorldMapMarks
{
    /// <summary>A field's stars at most, and from one to the next.</summary>
    public const int MostStars = 5;
    public const double StarStep = 31;
    /// <summary>The pictures of fields are as wide as their grounds: a square's half width and half height on the map.</summary>
    public const double HalfWidth = 50, HalfHeight = 26, Floor = 16;
    const double CanvasX = 615, CanvasY = 568;

    /// <summary>The corner of a field's picture on the map.</summary>
    public static (double X, double Y) Canvas(int gridX, int gridY, int gridZ, int size) =>
        (CanvasX + HalfWidth * (gridX - gridY) - HalfWidth * (size - 1), CanvasY - HalfHeight * (gridX + gridY) - Floor * gridZ - 2 * HalfHeight * (size - 1));

    /// <summary>The clouds sink this far, and how many of the movie's frames that and the way back up take.</summary>
    public const double CloudSinks = 10;
    public const int CloudDown = 120, CloudUp = 80;

    /// <summary>How far down the clouds are <paramref name="frames"/> frames after they began.</summary>
    public static double CloudY(double frames)
    {
        frames %= CloudDown + CloudUp;
        return CloudSinks * (frames < CloudDown ? frames / CloudDown : (CloudDown + CloudUp - frames) / CloudUp);
    }

    /// <summary>How far the map reaches, from the bounds of its fields on the grid.</summary>
    public static (double Width, double Height) Extent(int minX, int maxX, int minY) =>
        (CanvasX + HalfWidth * (maxX - minY), CanvasY - HalfHeight * (minX + minY));

    /// <summary>The ground of a field of each look, from corner to corner: it takes the mouse.</summary>
    public static readonly (double Width, double Height)[] Ground = { (100, 50), (200, 100), (300, 155), (300, 155), (400, 200) };
    /// <summary>The field its name stands in.</summary>
    public static readonly (double X, double Y, double Width)[] Name = { (-20, 40, 140), (30, 80, 140), (73, 120, 150), (73, 120, 150), (140, 160, 124) };
    /// <summary>How high the sign of a field for fights stands; it is left of the name.</summary>
    public static readonly double[] PvpY = { 38, 38, 78, 78, 118 };
    public const double PvpGap = 23;

    static readonly (double X, double Y)[]
        AirTaxi = { (74.5, 31.35), (142, 68), (247, 77), (245, 85), (314, 123) },
        Party = { (30.5, 18.5), (76, 46), (124, 76), (125, 117), (176, 137) },
        Buddy = { (49.5, 18.5), (105, 46), (156, 76), (152, 117), (210, 137) },
        Dungeon = { (69, 18.75), (129, 28), (198, 58), (198, 60), (301, 93) },
        Quest = { (39.5, -3.5), (90, 25), (140, 56), (139, 96), (193, 122) },
        Taxi = { (4, 10), (24, 39), (68, 68), (84, 94), (73, 91) },
        GoodTaxi = { (5, 17), (24, 47), (68, 76), (84, 104), (73.85, 104) },
        Self = { (39.5, 20.5), (90, 51), (139, 83), (138, 120), (192, 147) },
        Gate = { (87.3, 21.85), (149.1, 42.2), (222.85, 71.2), (226.85, 60.35), (274.8, 59.35) },
        House = { (61.75, 11.5), (157.5, 40.75), (199.5, 87.5), (184.5, 97.5), (260.5, 108) },
        Boss = { (32.5, 13.75), (68, 21), (112, 35), (50, 75), (133, 118) },
        Portal = { (39.25, -18.5), (97, -13.25), (167, 14), (168, 14), (306, 60) },
        Npc = { (-17, 6), (-6, 35), (0, 64), (0, 64), (0, 90) },
        Ranking = { (22, 22), (72, 50), (123, 67), (120, 47), (174, 87) },
        Found = { (41, 0), (93, 48), (141, 74), (141, 89), (192, 145) },
        Progress = { (20, -43), (70, -14), (121, 3), (118, -4), (172, 24) },
        Event = { (70, 10.5), (100, 29.5), (150, 57), (150, 57), (200, 79.5) };

    /// <summary>An event's tag: where its words begin, how much lower than the first kind it stands, how wide its picture over the words is
    /// and how high its band.</summary>
    public readonly record struct EventLook(double TextX, double Lower, double Icon, double High);
    public static readonly IReadOnlyDictionary<string, EventLook> EventLooks = new Dictionary<string, EventLook>
    {
        ["event"] = new(26, 0, 0, 41), ["bonnygirl"] = new(16, 9, 116, 23), ["mushroom"] = new(16, 9, 116, 23), ["mushking"] = new(28.25, 4, 0, 33),
    };
    /// <summary>How much wider than its words their field is.</summary>
    public const double EventField = 5;

    /// <summary>The place of an event's tag from its field's corner and the width of its band, by the width of its words: the wider of
    /// band and picture has its middle over the field.</summary>
    public static (double X, double Y, double Band) EventPlace(MapField f, double words)
    {
        var look = EventLooks[f.Event];
        double band = words + EventField + 2 * look.TextX;
        return (Event[f.Look].X - Math.Max(band, look.Icon) / 2 + f.EventX, Event[f.Look].Y + look.Lower + f.EventY, band);
    }
    static readonly double[] StarsMiddle = { 50, 100, 150, 150, 200 }, StarsY = { 11, 39, 67, 88, 33.5 };
    /// <summary>The place of the quest sign on what flies.</summary>
    static readonly (double X, double Y) FlyingQuest = (11, -15);

    /// <summary>A mark's place from its field's corner.</summary>
    public static (double X, double Y) Place(MapField f, MapMark mark)
    {
        if (f.Flies) return mark == MapMark.Quest ? FlyingQuest : default;
        int i = f.Look;
        return mark switch
        {
            MapMark.AirTaxi => AirTaxi[i],
            MapMark.Party => Party[i],
            MapMark.Buddy => Buddy[i],
            MapMark.Dungeon => Dungeon[i],
            MapMark.Quest => Quest[i],
            MapMark.Taxi => f.GoodTaxi ? GoodTaxi[i] : Taxi[i],
            MapMark.Self => Self[i],
            MapMark.Gate => Gate[i],
            MapMark.House => House[i],
            MapMark.Boss => Boss[i],
            MapMark.Portal => Portal[i],
            MapMark.Npc => Npc[i],
            MapMark.Ranking => Ranking[i],
            MapMark.Found => Found[i],
            MapMark.Progress => Progress[i],
            MapMark.Stars => (StarsMiddle[i] - 14 * f.Stars, StarsY[i]),
            _ => default,
        };
    }

    /// <summary>What of a mark takes the mouse, from its place.</summary>
    public static (double X, double Y, double Width, double Height) Area(MapField f, MapMark mark) => mark switch
    {
        MapMark.Party or MapMark.Buddy => (0, 0, 19, 23),
        MapMark.Dungeon => (-13.5, -14.5, 27, 29),
        // the signs of the epic's quests are larger
        MapMark.Quest => f.QuestKind switch { 1 => (-9, -9, 36, 42), 6 => (-6, -9, 30, 42), _ => (0, 0, 18, 24) },
        MapMark.Taxi => f.GoodTaxi ? (0, 0, 48, 36) : (0, 0, 25, 20),
        MapMark.Self => (0, 0, 20, 26.3),
        MapMark.Gate => (0, 0, 26.15, 32.55),
        MapMark.House => (0, 0, 23, 20),
        MapMark.Boss => f.Boss switch { "elite" => (-11, -8, 22, 17), "event" => (-12.5, -12, 27, 23), _ => f.Look == 3 && !f.Flies ? (-20.4, -15.6, 40.8, 30) : (-17, -13, 34, 25) },
        MapMark.Portal => (0, 0, 54, 97),
        MapMark.Npc => (0, 0, 30, 32),
        MapMark.Stars => (0, 0, (f.Stars - 1) * StarStep + 33, 31),
        MapMark.Ranking => (0, 0, 55, 34),
        MapMark.AirTaxi => (-10, -10, 25, 22),
        _ => default,
    };

    /// <summary>The part of a mark its tooltip stands beside, from its place: as large as the mark, but from the place on also where the
    /// mark reaches to both sides of it.</summary>
    public static (double X, double Y, double Width, double Height) TipArea(MapField f, MapMark mark)
    {
        var a = Area(f, mark);
        return mark switch { MapMark.Quest => (0, 0, 18, 24), MapMark.Boss => (0, 0, 22, 17), _ => (0, 0, a.Width, a.Height) };
    }

    /// <summary>What flies over the map takes the mouse here, from its place.</summary>
    public static (double X, double Y, double Width, double Height) FlyingArea(int type) => type == 1 ? (-123.95, -57, 253, 166) : (-120, -73, 240, 160);

    /// <summary>The mark of a field under a point of the map, the ground's when no mark is there; false beside both.</summary>
    public static bool Hit(MapField f, double x, double y, out MapMark mark)
    {
        mark = MapMark.None;
        if (f.Scenery) return false;
        (x, y) = (x - f.X, y - f.Y);
        for (mark = MapMark.Ranking; mark > MapMark.None; mark--)
        {
            if (!f.Has(mark)) continue;
            var (px, py) = Place(f, mark);
            var a = Area(f, mark);
            if (x >= px + a.X && y >= py + a.Y && x < px + a.X + a.Width && y < py + a.Y + a.Height) return true;
        }
        if (f.Flies)
        {
            var a = FlyingArea(f.Type);
            return x >= a.X && y >= a.Y && x < a.X + a.Width && y < a.Y + a.Height;
        }
        // the ground is a square seen from a corner
        return Math.Abs(x / f.Width - .5) + Math.Abs(y / f.Height - .5) <= .5;
    }

    /// <summary>The air taxi's sign, which only the field under the mouse shows, is under a point of the map.</summary>
    public static bool OnAirTaxi(MapField f, (double X, double Y) at)
    {
        if (!f.Has(MapMark.AirTaxi)) return false;
        var (px, py) = Place(f, MapMark.AirTaxi);
        var a = Area(f, MapMark.AirTaxi);
        double x = at.X - f.X - px - a.X, y = at.Y - f.Y - py - a.Y;
        return x >= 0 && y >= 0 && x < a.Width && y < a.Height;
    }

    // ---- the ribbons with a town's name

    /// <summary>Where a ribbon's text begins, how much wider the ribbon is than the text, how high it is, and what of it hangs under
    /// the corner it is put at.</summary>
    public readonly record struct TagLook(double TextX, double TextY, double Frame, double Height, double Under);
    public const double LeastTag = 112;

    public static TagLook LookOf(string tag) => tag switch
    {
        "collection" => new(28, 14, 38, 38, 26),
        "diamond_blue" => new(30, 6, 37, 30, 18),
        "gear_brown" => new(17, 6, 24, 34, 18),
        "prison_black" => new(27, 7, 34, 34, 19),
        "ribbon_red" => new(23, 20, 29, 49, 32),
        "shield_blue" => new(24, 7, 31, 32, 19),
        "square_brown" => new(24, 8, 31, 32, 20),
        _ => new(11, 4, 26.4, 34, 16),      // ribbonband_yellow
    };

    /// <summary>A ribbon's width and its corner from the field's, for a text that wide.</summary>
    public static (double X, double Y, double Width) TagPlace(MapField f, double textWidth)
    {
        var look = LookOf(f.Tag);
        double width = Math.Max(LeastTag, Math.Floor(textWidth + look.Frame)), all = 2 * HalfWidth * f.Size, x, y;
        x = f.TagAlign switch { 3 or 5 or 7 or 9 => 0, 4 or 6 or 8 => all - width, _ => (all - width) / 2 };
        y = f.TagAlign switch
        {
            9 => 0,
            1 or 5 or 6 => 18 - look.Under,
            2 or 7 or 8 => 2 * HalfHeight * f.Size - look.Under,
            _ => HalfHeight * f.Size - look.Under - 30 + look.Height / 2,
        };
        return (x + f.TagX, y + f.TagY, width);
    }
}
