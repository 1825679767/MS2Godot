using System.Reflection;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// The minimap drawn natively beside the movie's (res://tests/minimap_look.tscn): the offline HUD gets the same map, marks and
/// players in both modes, in each form (town, field, dungeon, survival, a field without a picture, minimized, the whole map, the
/// large map of the held key), walking in every direction and at the picture's edges, with the lists, the sliders and the marks'
/// tooltips open, with long and foreign names, and at several window, interface and text sizes. <c>-- --out DIR</c> gets a picture
/// per case (the movie's, ours, the difference); <c>--icons a,b,c</c> names more marks for the sheets of marks. Quits with 1 when
/// more than <c>--allow N</c> pixels (60) of a case differ clearly (<c>--only a,b</c>: those cases), when a switch loses the map's
/// size, zoom, marks or its place among the display's parts, or when a map that stands still draws.
/// </summary>
public partial class MinimapLookCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1920, 1080);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new MinimapLookDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class MinimapLookDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const int Town = 2000001, Open = 2000023, Indoor = 2000033, Dungeon = 2020301, Survival = 61000008;
    readonly ulong startMs = Time.GetTicksMsec();
    HudScene hud;
    MinimapController map;
    MinimapInfo view;
    Vec3 at;
    int wait, failures;
    bool started, dead;

    static object Get(object o, string name) => o.GetType().GetField(name, Private)?.GetValue(o);
    static void Set(object o, string name, object value) => o.GetType().GetField(name, Private).SetValue(o, value);
    static string Arg(string name)
    {
        var a = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(a, name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }
    static bool Asked(string name) => Arg("--only") is not { } only || only.Split(',').Any(o => name == o || o.EndsWith('*') && name.StartsWith(o[..^1]));

    void Fail(string what) { failures++; GD.Print("minimap look: FAIL " + what); }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Pass(int ms) { for (ulong from = Time.GetTicksMsec(); Time.GetTicksMsec() - from < (ulong)ms;) await Frames(1); }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 1_100_000) { Fail("timed out"); GetTree().Quit(1); SetProcess(false); return; }
        if (started || GetTree().CurrentScene is not HudScene h || !Field.LoadComplete || Get(h, "minimap") == null || ++wait < 30) return;
        hud = h;
        started = true;
        _ = Guarded();
    }

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { Fail(e.ToString()); }
        GD.Print($"minimap look: {(failures == 0 ? "PASS" : "FAIL")} ({failures} failure(s))");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    MovieDialog Dialog => (MovieDialog)Get(hud, "minimap");
    AsDisplayObject Clip => (AsDisplayObject)map.Host.Entity;

    void Mode(bool classic)
    {
        Settings.OriginalInventory = classic;
        hud.GetType().GetMethod("ShowNativeParts", Private).Invoke(hud, null);
        if ((map.Native == null) != classic) throw new InvalidOperationException($"the mode did not change (original {classic})");
    }

    /// <summary>The map of the mode as a new field has it: its first size, nothing kept from the form before.</summary>
    async Task Fresh(bool classic)
    {
        map.Host.Player.MouseMove(-9999, 9999);
        map.FullMap = map.Minimize = false;
        Mode(!classic);
        typeof(MinimapController).GetMethod("LetGo", Private).Invoke(map, null);
        Set(map, "everLoaded", false);
        foreach (var (name, first) in new (string, object)[] { ("SavedWidth", 0), ("SavedHeight", 0), ("SavedScale", 1f), ("SavedBgAlpha", 30), ("SavedMapAlpha", 100) })
            typeof(MinimapController).GetProperty(name).SetValue(map, first);
        Mode(classic);
        for (int i = 0; i < 300 && !string.IsNullOrEmpty(map.ImageName) && !(bool)Get(map, "fieldLoaded"); i++) await Frames(1);
        if (!string.IsNullOrEmpty(map.ImageName) && !(bool)Get(map, "fieldLoaded")) Fail("the field's picture never came");
        await Pass(300);
        // the movie's window stands a twentieth of a unit beside the whole one (its frame is that much narrower), and its arrows
        // are laid out before the picture is there and stay so until the first step
        GD.Print($"minimap look: window at {Clip.x:0.###},{Clip.y:0.###}, unit {Unit}, view {Dialog.View.GetGlobalTransformWithCanvas().Origin}");
        if (classic) Clip.x = Math.Floor(Clip.x);
        if (Arg("--no-step") == null) { var here = at; at = new Vec3(at.X + 60, at.Y, at.Z); await Pass(100); at = here; }
        await Pass(300);
    }

    float Unit => Dialog.View.GetGlobalTransformWithCanvas().Scale.X;

    /// <summary>The stage's upper right corner, that many units wide and high.</summary>
    Rect2I Part(Vector2 size)
    {
        var window = GetWindow().Size;
        var part = (Vector2I)(size * Unit);
        return new Rect2I(new Vector2I(window.X - part.X, 0), part).Intersection(new Rect2I(Vector2I.Zero, window));
    }

    /// <summary>The rest of the interface blinks and changes by itself.</summary>
    void Alone()
    {
        Node own = Dialog.View;
        while (own.GetParent() is { } above && own != hud)
        {
            foreach (var n in above.GetChildren())
                if (n != own && n is CanvasItem item && item.Modulate.A > 0) item.Modulate = Colors.Transparent;
                else if (n != own && n is CanvasLayer layer) layer.Visible = false;
            own = above;
        }
    }

    async Task<Image> Drawn(Vector2 size)
    {
        Alone();
        await Frames(2);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var all = GetViewport().GetTexture().GetImage();
        var part = all.GetRegion(Part(size));
        part.Convert(Image.Format.Rgb8);
        return part;
    }

    /// <summary>The darkest and lightest each colour of a picture gets while its lit marks go round: they run at their own time.</summary>
    async Task<(byte[] Least, byte[] Most)> Span(Image first, Vector2 size)
    {
        byte[] least = first.GetData(), most = first.GetData();
        for (int turn = 0; turn < 14; turn++)
        {
            await Pass(97);
            using var next = await Drawn(size);
            byte[] d = next.GetData();
            for (int i = 0; i < d.Length && i < least.Length; i++)
                if (d[i] < least[i]) least[i] = d[i];
                else if (d[i] > most[i]) most[i] = d[i];
        }
        return (least, most);
    }

    /// <summary>A pixel differs when what it goes through in one mode never comes near what it goes through in the other; the
    /// picture kept shows one moment of each.</summary>
    void Judge(string name, Image a, Image b, (byte[] Least, byte[] Most) x, (byte[] Least, byte[] Most) y, int more)
    {
        int allow = (int.TryParse(Arg("--allow"), out int n) ? n : 60) + more, apart = int.MaxValue, lines = 0;
        var picture = a;
        if (a.GetSize() == b.GetSize())
        {
            var size = a.GetSize();
            byte[] p = a.GetData(), q = (byte[])p.Clone();
            for (int i = 0; i < p.Length; i++)
                if (x.Most[i] < y.Least[i]) (p[i], q[i]) = (x.Most[i], y.Least[i]);
                else if (y.Most[i] < x.Least[i]) (p[i], q[i]) = (x.Least[i], y.Most[i]);
            using Image near = Image.CreateFromData(size.X, size.Y, false, Image.Format.Rgb8, p), far = Image.CreateFromData(size.X, size.Y, false, Image.Format.Rgb8, q);
            Image differs;
            (apart, lines, differs) = TargetBarLookDriver.Compare(near, far);
            // the third part: what differs at every moment
            var third = new Rect2I(0, size.Y * 2 + 8, size);
            (_, _, picture) = TargetBarLookDriver.Compare(a, b);
            picture.BlitRect(differs, third, third.Position);
            differs.Dispose();
        }
        GD.Print($"minimap look: {name}: {apart} pixels differ clearly, {lines} in lines one pixel wide");
        if (apart > allow) Fail($"{name}: {apart} pixels differ");
        if (Arg("--out") is { } dir) picture.SavePng($"{dir}/{name}.png");
        picture.Dispose();
    }

    // ---- what the map shows

    /// <summary>The ground point that stands at a part of the field's picture (0 to 1 from its upper left corner).</summary>
    Vec3 Ground(double u, double v)
    {
        var (u0, v0) = view.ToImage(default);
        var (ux, vx) = view.ToImage(new Vec3(1000, 0, 0));
        var (uy, vy) = view.ToImage(new Vec3(0, 1000, 0));
        (double a, double b, double c, double d) = (ux - u0, uy - u0, vx - v0, vy - v0);
        double det = a * d - b * c;
        return new Vec3((float)(1000 * ((u - u0) * d - (v - v0) * b) / det), (float)(1000 * ((v - v0) * a - (u - u0) * c) / det), 0);
    }

    void Mark(string icon, string frame, string layer, string label, double u, double v, bool guide = false, bool faded = false, string tip = null, string words = null)
    {
        var p = Ground(u, v);
        map.Marks.Add(new MinimapController.Mark
        {
            Entity = new MinimapIcons.Entity(icon, frame, layer, label, true, faded) { Guide = words }, Position = () => p, ShowGuide = guide, GroupType = tip == null ? 1 : 4, TooltipText = tip,
        });
    }

    void Pc(int id, double u, double v, bool dead = false)
    {
        var p = Ground(u, v);
        map.AddOtherPlayer(new MinimapController.OtherPlayer
        {
            ObjectId = id, CharacterId = id, Name = "Somebody " + id, Image = Net.ProfileImageService.Images.Path(id, "", true), Position = () => p, Dead = () => dead,
        });
    }

    /// <summary>Another field: its picture and camera, the own player in the middle of it, no marks. Data without it have the first
    /// field with a picture after <paramref name="from"/> instead.</summary>
    void Place(int field, string name, bool picture = true, int from = 0)
    {
        var packs = ((UiAssets)Get(hud, "assets")).Packs;
        if (from > 0 && string.IsNullOrEmpty(FieldData.XBlockOf(packs, field)))
        {
            field = Enumerable.Range(from, 9999).FirstOrDefault(f => FieldData.XBlockOf(packs, f) is { Length: > 0 } x
                && !string.IsNullOrEmpty(MinimapInfo.Parse(MapXBlock.Load(packs, x))?.ImageEntry), field);
            GD.Print($"minimap look: {name}: field {field}");
        }
        view = picture ? MinimapInfo.Parse(MapXBlock.Load(packs, FieldData.XBlockOf(packs, field))) : null;
        (map.ImageName, map.Viewport, map.Model.Field.Name, map.Model.Field.MapLevel) = (view?.ImageEntry, view, name, 10);
        if (picture && string.IsNullOrEmpty(map.ImageName)) Fail($"{field} has no picture");
        map.Model.Field.Channel = 2;
        map.Model.Field.Channels = new[] { 1, 2, 3 };
        map.Marks.Clear();
        foreach (var o in map.Others.ToArray()) map.RemoveOtherPlayer(o.ObjectId);
        foreach (var n in map.Npcs.ToArray()) map.RemoveNpc(n.ObjectId);
        foreach (var s in map.StormMarkerNames.ToArray()) map.RemoveStormMarker(s);
        map.InteractObjects = static () => Array.Empty<MinimapController.InteractObject>();
        at = picture ? Ground(.5, .5) : default;
    }

    /// <summary>A bit of everything around the middle.</summary>
    void Busy()
    {
        Mark("portal", "", "portal", "To the Next Field", .56, .46);
        Mark("taxi", "", "taxi", null, .45, .47);
        Mark("telescope", "", "telescope", null, .44, .56);
        Mark("quest", "quest_epic", "quest_epic", null, .53, .57, guide: true);
        Mark("emoticon_movie_npc_shop", "", "shop", null, .48, .43);
        Mark("emoticon_movie_npc_beauty_a", "", "shop", "Beauty", .58, .56, faded: true);
        Mark("portal", "", "portal", "Far East", .95, .4, guide: true);
        Mark("portal", "", "portal", "Far South and with a Long Name", .4, .97, guide: true);
        for (int i = 0; i < 6; i++) Pc(900 + i, .47 + .02 * i, .52, i == 5);
    }

    // ---- the cases

    /// <summary>What a quest mark's words at the map's edge can be, and the line of its tooltip (NpcQuestMarks.GuideKeys).</summary>
    static readonly (string State, string Format)[] QuestStates =
        new[] { "ablenow", "completable" }.SelectMany(s => new[] { "epic", "world", "repeat", "event" }.Select(k => (s + "_" + k, s)))
            .Append(("progress", "progress")).Append(("ableupper", "ableupper")).ToArray();

    /// <summary>The one difference on purpose: the movie cuts a field name too long for the title, ours is drawn smaller so that all of
    /// it shows (the native windows' DrawText), and is cut only when it would be too small to read.</summary>
    const int LongName = 1200;

    /// <summary><paramref name="More"/>: so many pixels more may differ, where edges or letters stand between two pixels.</summary>
    sealed record Case(string Name, Action Field, Func<Task> Then = null, Vector2? Size = null, int More = 0);

    async Task Both(Case c)
    {
        if (!Asked(c.Name)) return;
        var seen = new List<Image>();
        var spans = new List<(byte[], byte[])>();
        var size = c.Size ?? new Vector2(320, 330);
        foreach (bool classic in new[] { true, false })
        {
            c.Field();
            await Fresh(classic);
            if (c.Then != null) await c.Then();
            seen.Add(await Drawn(size));
            spans.Add(await Span(seen[^1], size));
            if (classic && Arg("--fields") is { } part) Fields(Clip, "", part);
            if (!classic && Arg("--fields") != null) GD.Print($"minimap look: ours: map at {map.Native.FieldX:0.###},{map.Native.PanelTop + map.Native.FieldY:0.###}, scale {map.Native.Scale:0.#####}, {map.Native.Width}x{map.Native.Height}");
            if (!classic && c.Then == null) await Still(c.Name);
        }
        Judge(c.Name, seen[0], seen[1], spans[0], spans[1], c.More);
        foreach (var p in seen) p.Dispose();
    }

    /// <summary>The player's own pins, which only our map has: a pin's body stands above its place, as wide to the left as to the right.</summary>
    async Task Pins()
    {
        if (!Asked("pins")) return;
        Place(Town, "Tria");
        Busy();
        MapPin[] pins = { new("Chest", Ground(.47, .57)), new("The way to the boss", Ground(.56, .45)) };
        map.Pins = () => pins;
        await Fresh(false);
        var marks = map.Native.LayerMarks.SelectMany(l => l).Where(m => m.Icon == MinimapController.PinIcon).ToArray();
        if (marks.Length != pins.Length) Fail($"pins: {marks.Length} on the map");
        Vector2 Spot(MinimapMarker m) => new((float)(map.Native.FieldX + m.X * map.Native.Scale), (float)(map.Native.PanelTop + map.Native.FieldY + m.Y * map.Native.Scale));
        var size = new Vector2(320, 330);
        using (var seen = await Drawn(size))
            foreach (var m in marks)
            {
                var spot = Spot(m);
                var p = Dialog.View.GetGlobalTransformWithCanvas() * (new Vector2((float)Clip.x, (float)Clip.y) + spot) - Part(size).Position;
                int left = int.MaxValue, right = -1, top = int.MaxValue, bottom = -1;
                for (int y = (int)(p.Y - 26 * Unit); y < p.Y + 4 * Unit; y++)
                    for (int x = (int)(p.X - 12 * Unit); x < p.X + 12 * Unit; x++)
                        if (seen.GetPixel(x, y) is { R: > .9f, G: < .45f, B: > .5f and < .75f })
                            (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x + 1), Math.Min(top, y), Math.Max(bottom, y + 1));
                string where = $"pins: body {left}-{right}, {top}-{bottom} for the place {p.X:0.#},{p.Y:0.#}";
                GD.Print("minimap look: " + where);
                if (right < 0 || Math.Abs((left + right) / 2f - p.X) > 1 || Math.Abs(top - (p.Y - 22 * Unit)) > 1.5f || bottom > p.Y || bottom < p.Y - 6 * Unit) Fail(where);
            }
        await Mouse(Spot(marks[1]).X, Spot(marks[1]).Y - 14);
        using (var seen = await Drawn(size)) if (Arg("--out") is { } dir) seen.SavePng(dir + "/pins.png");
        map.Pins = null;
        await Away();
    }

    /// <summary>The movie's shown texts whose path has a part of a name: where each is and how big its words are.</summary>
    void Fields(AsDisplayObject d, string path, string part)
    {
        if (!d.visible) return;
        if (d is AsTextField t && part.Split('+').Any(path.Contains))
        {
            var b = t.GetBounds(Clip);
            GD.Print($"minimap look: field {path} at {b.X:0.###},{b.Y:0.###} {b.W:0.###}x{b.H:0.###}, scale {t.scaleX:0.###},{t.scaleY:0.###}, words {map.Host.Get(t, "textWidth")}x{map.Host.Get(t, "textHeight")}, '{t.Text}'");
        }
        if (d is AsContainer c) foreach (var o in c.Children) Fields(o, path + "/" + (string.IsNullOrEmpty(o.name) ? o.Class?.LocalName : o.name), part);
        else if (part.Split('+').Any(path.Contains) && d is not AsTextField) { var b = d.GetBounds(Clip); GD.Print($"minimap look: {path} at {b.X:0.###},{b.Y:0.###} {b.W:0.###}x{b.H:0.###}, itself at {d.x:0.###},{d.y:0.###}, scale {d.scaleX:0.#####}"); }
    }

    /// <summary>Nothing changes: nothing is marked and no frame is drawn again.</summary>
    async Task Still(string name)
    {
        var canvas = Dialog.View.FindChild("MinimapCanvas", true, false);
        if (canvas == null) { Fail(name + ": no canvas"); return; }
        for (int i = 0; i < 20; i++)
        {
            await Frames(1);
            if (map.Native.Dirty) { Fail(name + ": the still map wants to be drawn"); return; }
        }
    }

    // places in the window, from its left edge (or, below 0, from its right one)
    async Task Mouse(double x, double y, int ms = 700)
    {
        double wide = map.Native?.Width ?? ((AsDisplayObject)map.Host.Get(Clip, "m_minpanel")).GetBounds(Clip).W;
        map.Host.Player.MouseMove(Clip.x + (x < 0 ? wide + x : x), Clip.y + y);
        await Pass(ms);
    }

    async Task Click(double x, double y, int ms = 700)
    {
        await Mouse(x, y, 100);
        map.Host.Player.MouseButton(true);
        await Frames(2);
        map.Host.Player.MouseButton(false);
        await Pass(ms);
    }

    async Task Wheel(int notches)
    {
        await Mouse(100, 200, 100);
        for (int i = 0; i < Math.Abs(notches); i++) { map.Host.Player.Wheel(Math.Sign(notches) * 3); await Frames(2); }
        await Away();
    }

    async Task Away(int ms = 700)
    {
        map.Host.Player.MouseMove(-9999, 9999);
        await Pass(ms);
    }

    async Task To(double u, double v)
    {
        at = Ground(u, v);
        await Pass(300);
    }

    /// <summary>The switch while the map is open: size, zoom, strengths, marks and the slot among the display's parts stay.</summary>
    async Task Switch()
    {
        if (!Asked("switch")) return;
        Place(Town, "Tria");
        Busy();
        await Fresh(true);
        await Wheel(2);
        await Click(-20, 268);
        await Away();
        int slot = Dialog.GetIndex();
        var parent = Dialog.GetParent();
        string State()
        {
            var save = (Ms2.Avm2.AsObject)map.Host.Invoke("getSaveData");
            string all = string.Join(" ", new[] { "width", "height", "scale", "bgAlpha", "mapAlpha", "fullmap", "minimize" }.Select(k => map.Host.Get(save, k)));
            return $"{all}, right {Clip.x + (map.Native?.Width ?? ((AsDisplayObject)map.Host.Get(Clip, "m_minpanel")).GetBounds(Clip).W):0}, marks {map.Marks.Count(m => m.Clip != null)}, pcs {map.Others.Count(o => o.Clip != null)}";
        }
        string first = State();
        for (int turn = 0; turn < 4; turn++)
        {
            Mode(turn % 2 != 0);
            for (int i = 0; i < 300 && !(bool)Get(map, "fieldLoaded"); i++) await Frames(1);
            await Pass(300);
            GD.Print($"minimap look: switch {turn}: {State()}");
            if (State() != first) Fail($"switch {turn}: {State()}, was {first}");
            if (Dialog.GetParent() != parent || Dialog.GetIndex() != slot) Fail($"switch {turn}: the map stands at {Dialog.GetIndex()}, not {slot}");
        }
    }

    static readonly string[] Kinds =
    {
        "portal:", "boss_portal:up", "boss_portal_special:up", "dungeon:up", "dungeon_special:up", "dungeonportal:up", "boss:alive", "boss:die", "boss_w:", "elite_boss:alive", "elite_boss:die",
        "defence_gate_open:", "dock:", "bigtree:", "apartment:", "apartment_merat:", "taxi:", "telescope:", "home:", "myhome:", "friend_home:", "ping:red_flag", "ping:blue_flag",
        "other:normal", "other:party", "other:guild", "other:buddy", "other:die", "quest:quest_epic", "quest:quest_world", "quest:quest_repeat", "quest:quest_event", "quest:quest_target",
    };

    /// <summary>One mark of each kind on the large map.</summary>
    void Sheet(IEnumerable<string> kinds)
    {
        Place(Town, "Marks");
        at = Ground(.98, .98);
        int i = 0;
        foreach (string k in kinds)
        {
            var p = k.Split(':');
            Mark(p[0], p.Length > 1 ? p[1] : "", "interact", null, .04 + i % 16 * .06, .07 + i / 16 * .1);
            i++;
        }
    }

    async Task Large() { map.OnTabKeyDown(); await Pass(700); }

    async Task Run()
    {
        map = (MinimapController)Get(hud, "minimapSide");
        map.LocalPlayer = () => (at, 90, dead);
        map.PingAllowed = true;
        map.CharacterId = 5;
        var tiers = Enum.GetValues<MinimapController.PlayerRelation>();
        map.Relation = (id, _) => tiers[(int)(id - 900) % tiers.Length];
        map.OtherPlayerVisibility = null;
        AddChild(new CanvasLayer { Layer = 9 });
        GetChild<CanvasLayer>(0).AddChild(new ColorRect { Color = new Color(0.45f, 0.55f, 0.4f), Size = new Vector2(4000, 3000), MouseFilter = Control.MouseFilterEnum.Ignore });
        bool original = Settings.OriginalInventory, font = Settings.ReadableFont;
        (int text, int scale) = (Settings.TextSize, Settings.UiScale);
        void Scale(int percent) { Settings.UiScale = percent; UiScale.SetExtraScale(percent); }
        void Tria() { Place(Town, "Tria"); Busy(); }
        Vector2 large = new(860, 890);

        await Switch();
        await Pins();
        await Both(new("town", Tria));
        await Both(new("field", () => { Place(Open, "A Field"); Busy(); }));
        await Both(new("indoor", () => { Place(Indoor, "A House"); Busy(); }));
        await Both(new("dungeon", () => { Place(Dungeon, "A Dungeon", from: 2020000); Busy(); }));
        await Both(new("survival", () => { Place(Survival, "Survival", from: 61000000); Busy(); }, async () => { map.AddStormMarker("storm", 9000, at); map.AddStormMarker("storm_preview", 5000, at); await Pass(300); }));
        await Both(new("nopicture", () => Place(Town, "A Field without a Map", picture: false), More: LongName));
        foreach (var (name, u, v) in new[] { ("north", .5, .2), ("east", .8, .5), ("south", .5, .8), ("west", .2, .5), ("corner", .01, .01), ("corner2", .99, .99) })
            await Both(new("walk-" + name, Tria, () => To(u, v)));
        await Both(new("dead", () => { Tria(); dead = true; }));
        dead = false;
        await Both(new("steps", Tria, async () => { for (int i = 0; i < 15; i++) { at = Ground(.5 + i * .003, .5 - i * .002); await Pass(40); } await Pass(300); }));
        await Both(new("minimized", Tria, async () => { await Click(-15, 15); await Away(); }));
        await Both(new("whole", Tria, async () => { await Mouse(100, 200); await Click(-20, 290); await Away(); }));
        await Both(new("near", Tria, async () => { await Mouse(100, 200); await Click(-20, 268); await Away(); }));
        await Both(new("bigger", Tria, () => Wheel(2), new Vector2(600, 620)));
        await Both(new("biggest", Tria, () => Wheel(6), large, 300));
        await Both(new("large", Tria, Large, large, 200));
        await Both(new("sliders", Tria, () => Mouse(100, 200)));
        await Both(new("slider-map", Tria, async () => { await Mouse(100, 200); await Mouse(-25, 92); }));
        await Both(new("slider-back", Tria, async () => { await Mouse(100, 200); await Click(-13, 150); }));
        await Both(new("over-in", Tria, async () => { await Mouse(100, 200); await Mouse(-20, 268); }));
        await Both(new("over-channel", Tria, () => Mouse(40, 15)));
        await Both(new("over-search", Tria, () => Mouse(-38, 15)));
        foreach (var (what, x, y) in new[] { ("world", -58, 15), ("fold", -15, 15), ("more", -21, 54), ("grip", 8, 300) }) await Both(new("over-" + what, Tria, () => Mouse(x, y)));
        await Both(new("over-out", Tria, async () => { await Mouse(100, 200); await Mouse(-20, 290); }));
        // on a mount that hides the player's info: no row of players
        var me = map.Host.Model.Player;
        void Alone() { Tria(); (me.Riding, me.Ridee) = (true, new RideeRow(1, 1, false, false, false, false, false)); map.OnStatus(StatusEvent.Riding); }
        await Both(new("no-players", Alone));
        await Both(new("no-players-grip", Alone, () => Mouse(8, 250)));
        await Both(new("no-players-fold", Alone, async () => { await Click(-15, 15); await Click(-15, 15); await Away(); }));
        (me.Riding, me.Ridee) = (false, null);
        map.OnStatus(StatusEvent.Riding);
        await Both(new("channels", Tria, async () => { await Click(40, 15); await Mouse(60, 73); }));
        await Both(new("channels-many", () => { Tria(); map.Model.Field.Channels = Enumerable.Range(1, 25).ToArray(); }, async () => { await Click(40, 15); await Mouse(60, 73); }, new Vector2(330, 340), 700));   // the words up to a quarter pixel aside
        await Both(new("icons", Tria, async () => { await Click(-38, 15); await Mouse(-150, 70); }));
        int page;
        const string Tip = "The house of somebody";
        void Tips(string words, double u, double v) { Tria(); Mark("friend_home", "", "home", null, u, v, tip: words); }
        async Task OverMark()
        {
            var m = map.Marks[^1];
            var (x, y) = m.Clip is MinimapMarker n ? (map.Native.FieldX + n.X * map.Native.Scale, map.Native.PanelTop + map.Native.FieldY + n.Y * map.Native.Scale) : Local((AsDisplayObject)m.Clip);
            await Mouse(x, y - 3);
        }
        (double, double) Local(AsDisplayObject clip) { var b = clip.GetBounds(Clip); return (b.X + b.W / 2, b.Y + b.H / 2 + 3); }
        await Both(new("tip", () => Tips(Tip, .5, .56), OverMark));
        await Both(new("tip-short", () => Tips("A", .53, .58), OverMark));
        await Both(new("tip-edge", () => Tips(Tip + " with a long name", .62, .45), OverMark));
        await Both(new("tip-lines", () => Tips(Tip + "\nand another line\nand a third", .48, .58), OverMark, More: 650));   // the same
        // a quest's state at the map's edge and in the tooltip is a picture that the texts name
        string Common(string key) => map.Model.Tables.Common(key) is { Length: > 0 } s ? s : throw new InvalidOperationException("no text " + key);
        (double U, double V)[] beside = { (.95, .4), (.4, .97), (.05, .45), (.55, .03) };
        page = 0;
        foreach (var some in QuestStates.Chunk(beside.Length))
            await Both(new($"quest-guides-{++page}", () =>
            {
                Tria();
                map.Marks.RemoveAll(m => m.ShowGuide);
                foreach (var ((state, _), (u, v)) in some.Zip(beside)) Mark("quest", "quest_epic", "quest_epic", null, u, v, guide: true, words: Common("s_minimap_icon_quest_" + state));
            }, More: 280));     // the movie leaves these icons between two pixels, ours stand on whole ones, up to one beside
        page = 0;
        foreach (var some in QuestStates.Chunk(5))
            await Both(new($"quest-tip-{++page}", () => Tips(string.Join("\n", some.Select(q => Ms2.Quest.ClientFormat.Format(Common("s_minimap_tooltip_quest_" + q.Format), Common("s_minimap_icon_quest_" + q.State), 10, "A Quest"))), .48, .58), OverMark, More: 950));      // five lines of soft letters
        const string Long = "The Very Long Name Of A Field That Does Not Fit Its Place In The Title Anywhere";
        void Named(string name) { Tria(); map.Model.Field.Name = name; }
        await Both(new("name-long", () => Named(Long), More: LongName));
        await Both(new("name-korean", () => { Named("\uD2B8\uB9AC\uC544 \uB9C8\uC744 \uAD11\uC7A5"); Mark("portal", "", "portal", "\uB2E4\uC74C \uD544\uB4DC", .5, .44); }));
        await Both(new("name-japanese", () => { Named("\u30C8\u30EA\u30A2\u306E\u5E83\u5834"); Mark("portal", "", "portal", "\u6B21\u306E\u30D5\u30A3\u30FC\u30EB\u30C9", .5, .44); }));
        await Both(new("name-russian", () => { Named("\u041F\u043B\u043E\u0449\u0430\u0434\u044C \u0422\u0440\u0438\u0430"); Mark("portal", "", "portal", "\u0421\u043B\u0435\u0434\u0443\u044E\u0449\u0435\u0435", .5, .44); }));
        await Both(new("name-german", () => { Named("Gro\u00DFer Marktplatz"); Mark("portal", "", "portal", "N\u00E4chstes Gebiet", .5, .44); }));
        await Both(new("kinds", () => Sheet(Kinds), Large, large, 3000));     // the lit ones run at their own time
        page = 0;
        foreach (var some in (Arg("--icons") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Chunk(128))
            await Both(new($"kinds-{++page}", () => Sheet(some), Large, large, 1500));
        async Task All(string how, int more = 0)
        {
            await Both(new("town-" + how, Tria, More: more));
            await Both(new("open-" + how, Tria, async () => { await Click(40, 15); await Mouse(60, 73); }, More: more));
            await Both(new("tip-" + how, () => Tips(Tip, .5, .56), OverMark, More: more));
        }
        Settings.TextSize = 150;
        await All("text150");
        Settings.TextSize = text;
        Settings.ReadableFont = !font;
        await All("font");
        Settings.ReadableFont = font;
        foreach (int percent in new[] { 125, 150 })
        {
            Scale(percent);
            await Frames(10);
            await All("scale" + percent, 400);   // edges that stand at half a pixel
        }
        Scale(scale);
        GetWindow().Size = new Vector2I(1280, 720);
        await Frames(10);
        await All("window720");
        Mode(original);
    }
}
