using System.Globalization;
using System.Reflection;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Model;
using Ms2.Formats.Options;
using Ms2.Formats.World;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// The alignment of the native minimap (res://tests/minimap_align.tscn), measured on the drawn pixels: each part is drawn alone and
/// its box taken, at 1280x720, 1920x1080, 2560x1440 and 3120x1440, plain, with the touch controls and with the left-handed ones, and
/// with the interface at 125 and 150 %. The panels share their edges, the two knobs stand side by side and the zoom buttons
/// one under the other, the area's name and the list of channels stay in their place in every language and text size, all lies on
/// the screen, and every part stands where it stands at 1920x1080 (which minimap_look compares with the movie) within a pixel.
/// <c>--sizes WxH,..</c>: those; <c>--safe l,t,r,b</c>: the screen's insets in pixels; <c>--out DIR</c> keeps the pictures.
/// Needs <c>--options-file</c>. Quits with 1 when something is off.
/// </summary>
public partial class MinimapAlignCheck : Node
{
    public override void _Ready()
    {
        if (MinimapAlignDriver.Arg("--options-file") == null)
        {
            GD.Print("minimap align: FAIL no --options-file after \"--\": the check would write the shared user option files");
            GetTree().Quit(2);
            return;
        }
        System.Environment.SetEnvironmentVariable("MS2_TOUCH_SAFE", MinimapAlignDriver.Arg("--safe"));
        System.Environment.SetEnvironmentVariable("MS2_TOUCH_DPI", "400");
        GetTree().Root.Size = new Vector2I(1920, 1080);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new MinimapAlignDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class MinimapAlignDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const int Town = 2000001;
    readonly ulong startMs = Time.GetTicksMsec();
    HudScene hud;
    MinimapController map;
    MinimapInfo view;
    int wait, failures;
    bool started;

    public static string Arg(string name)
    {
        var a = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(a, name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }
    static object Get(object o, string name)
    {
        for (var t = o.GetType(); t != null; t = t.BaseType) if (t.GetField(name, Private) is { } f) return f.GetValue(o);
        return null;
    }
    static string F(double v) => v.ToString("0.0", CultureInfo.InvariantCulture);
    static string F(Rect2 r) => $"{F(r.Position.X)},{F(r.Position.Y)} {F(r.Size.X)}x{F(r.Size.Y)}";

    void Check(bool ok, string what) { if (!ok) { failures++; GD.Print("minimap align: FAIL " + what); } }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Pass(int ms) { for (ulong from = Time.GetTicksMsec(); Time.GetTicksMsec() - from < (ulong)ms;) await Frames(1); }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 2_400_000) { Check(false, "timed out"); GetTree().Quit(1); SetProcess(false); return; }
        if (started || GetTree().CurrentScene is not HudScene h || !Field.LoadComplete || Get(h, "minimap") == null || ++wait < 30) return;
        (hud, started) = (h, true);
        _ = Guarded();
    }

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { Check(false, e.ToString()); }
        GD.Print($"minimap align: {(failures == 0 ? "PASS" : "FAIL")} ({failures} failure(s))");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    MovieDialog Dialog => (MovieDialog)Get(hud, "minimap");
    AsDisplayObject Clip => (AsDisplayObject)map.Host.Entity;
    MinimapCanvas Canvas => (MinimapCanvas)Dialog.View.FindChild("MinimapCanvas", true, false);

    /// <summary>A point of the window on the screen.</summary>
    Vector2 OnScreen(double x, double y)
    {
        var (sx, sy) = Clip.LocalToGlobal(x, y);
        return Dialog.View.GetGlobalTransformWithCanvas() * new Vector2((float)sx, (float)sy);
    }

    // ---- one part alone

    readonly Dictionary<string, DrawLayer> layers = new();

    void FindLayers()
    {
        layers.Clear();
        var canvas = Canvas;
        for (var t = canvas.GetType(); t != typeof(Control) && t != null; t = t.BaseType)
            foreach (var f in t.GetFields(Private | BindingFlags.DeclaredOnly))
                Add(f.Name, f.GetValue(canvas));
    }

    void Add(string name, object o)
    {
        if (o is DrawLayer l) layers.TryAdd(name, l);
        else if (o is Array { Rank: 1 } a && !a.GetType().GetElementType().IsValueType) for (int i = 0; i < a.Length; i++) Add(name + i, a.GetValue(i));
        else if (o?.GetType().Name == "Part") Add(name, o.GetType().GetField("Layer").GetValue(o));
    }

    void Alone()
    {
        // the game's cursor comes and goes by itself (its idle hide): it would count as a part of what is measured
        if (MouseCursorLayer.Instance is { } cursor) cursor.Visible = false;
        Node own = Dialog.View;
        while (own.GetParent() is { } above && own != hud)
        {
            foreach (var n in above.GetChildren())
                if (n != own && n is CanvasItem item && item.Modulate.A > 0) item.Modulate = Colors.Transparent;
                else if (n != own && n is CanvasLayer layer && layer != GetChildOrNull<CanvasLayer>(0)) layer.Visible = false;
            own = above;
        }
    }

    /// <summary>The marks move and glow by themselves: out of sight while a part is measured.</summary>
    void SeeMarks(bool on)
    {
        foreach (string name in new[] { "group", "guides" }) RenderingServer.CanvasItemSetVisible(layers[name].Id, on);
    }

    /// <summary>A layer's own commands and what it cut at a field, not the layers under it.</summary>
    static void See(DrawLayer l, bool on)
    {
        var colour = on ? Colors.White : Colors.Transparent;
        RenderingServer.CanvasItemSetSelfModulate(l.Id, colour);
        foreach (var cut in (List<Rid>)typeof(DrawLayer).GetField("cuts", Private).GetValue(l)) RenderingServer.CanvasItemSetSelfModulate(cut, colour);
    }

    async Task<Image> Shot()
    {
        Alone();
        await Frames(1);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var img = GetViewport().GetTexture().GetImage();
        img.Convert(Image.Format.Rgb8);
        return img;
    }

    /// <summary>The box of what a layer draws, in pixels of the screen; with <paramref name="within"/> only of what it draws there.</summary>
    async Task<Rect2> Box(string name, Rect2? within = null, int clear = Clear)
    {
        bool alone = none == null;
        if (alone) await Dark();
        See(layers[name], true);
        using var with = await Shot();
        See(layers[name], false);
        byte[] a = none.GetData(), b = with.GetData();
        int w = none.GetWidth(), h = none.GetHeight(), x0 = w, y0 = h, x1 = -1, y1 = -1;
        var part = within is { } r ? new Rect2I((int)r.Position.X, (int)r.Position.Y, (int)r.Size.X, (int)r.Size.Y).Intersection(new Rect2I(0, 0, w, h)) : new Rect2I(0, 0, w, h);
        for (int y = part.Position.Y; y < part.End.Y; y++)
            for (int x = part.Position.X; x < part.End.X; x++)
            {
                int i = (y * w + x) * 3;
                if (Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]) < clear) continue;
                (x0, y0, x1, y1) = (Math.Min(x0, x), Math.Min(y0, y), Math.Max(x1, x), Math.Max(y1, y));
            }
        if (alone) Light();
        return x1 < 0 ? default : new Rect2(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
    }

    /// <summary>The screen with no part of the window, which the parts are measured against until <see cref="Light"/>.</summary>
    Image none;

    async Task Dark()
    {
        SeeMarks(false);
        foreach (var l in layers.Values) See(l, false);
        none = await Shot();
    }

    void Light()
    {
        foreach (var l in layers.Values) See(l, true);
        SeeMarks(true);
        none.Dispose();
        none = null;
    }

    /// <summary>A pixel counts when its colours change by this much together: half an edge pixel does.</summary>
    const int Clear = 60;
    /// <summary>The same for the grip, whose dots are only a little lighter than the panel.</summary>
    const int Faint = 12;

    // ---- the map

    void Place(string name, int channels = 3)
    {
        var packs = ((UiAssets)Get(hud, "assets")).Packs;
        view = MinimapInfo.Parse(MapXBlock.Load(packs, FieldData.XBlockOf(packs, Town)));
        (map.ImageName, map.Viewport, map.Model.Field.Name, map.Model.Field.MapLevel) = (view?.ImageEntry, view, name, 10);
        map.Model.Field.Channel = 2;
        map.Model.Field.Channels = Enumerable.Range(1, channels).ToArray();
        map.Marks.Clear();
        foreach (var o in map.Others.ToArray()) map.RemoveOtherPlayer(o.ObjectId);
        map.InteractObjects = static () => Array.Empty<MinimapController.InteractObject>();
        for (int i = 0; i < 9; i++)
        {
            int id = 900 + i;
            map.AddOtherPlayer(new MinimapController.OtherPlayer { ObjectId = id, CharacterId = id, Name = "Somebody " + id, Position = static () => default, Dead = static () => false });
        }
    }

    void Mode(bool classic)
    {
        Settings.OriginalInventory = classic;
        hud.GetType().GetMethod("ShowNativeParts", Private).Invoke(hud, null);
    }

    /// <summary>The window made anew: it takes the field's name and channels when it is made.</summary>
    async Task Fresh()
    {
        As3View.FingerMouse = new(-9999, 9999);
        map.Host.Player.MouseMove(-9999, 9999);
        map.FullMap = map.Minimize = false;
        Mode(true);
        Mode(false);
        typeof(MinimapController).GetMethod("LetGo", Private).Invoke(map, null);
        for (int i = 0; i < 300 && !(bool)Get(map, "fieldLoaded"); i++) await Frames(1);
        await Pass(400);
        FindLayers();
    }

    /// <summary>The mouse on a point of the window. The view asks for the pointer again when the window is drawn anew, and the
    /// screen's own pointer stands elsewhere: the point is told to the view too, or the parts under the mouse go away.</summary>
    async Task Mouse(double x, double y, int ms = 600)
    {
        As3View.FingerMouse = OnScreen(x, y);
        var (sx, sy) = Clip.LocalToGlobal(x, y);
        map.Host.Player.MouseMove(sx, sy);
        await Pass(ms);
    }

    async Task Press(object part)
    {
        var r = map.Native.PlaceOf(part);
        await Mouse(r.X + r.W / 2, r.Y + r.H / 2, 100);
        map.Host.Player.MouseButton(true);
        await Frames(2);
        map.Host.Player.MouseButton(false);
        await Pass(600);
    }

    static readonly (string Name, string Words)[] Names =
    {
        ("english", "Tria"), ("english-long", "The Very Long Name Of A Field That Does Not Fit Its Place"), ("german", "Gro\u00DFer Marktplatz von Tria"),
        ("portuguese", "Regi\u00E3o das Col\u00F4nias de Ver\u00E3o"), ("korean", "\uD2B8\uB9AC\uC544 \uB9C8\uC744 \uAD11\uC7A5"),
    };

    /// <summary>Where every part stands at 1920x1080, from the window's corner in its own units.</summary>
    readonly Dictionary<string, Rect2> home = new();
    float worst;

    async Task Parts(string at)
    {
        await Fresh();
        await Mouse(100, 200);
        var screen = new Rect2(Vector2.Zero, GetWindow().Size);
        Vector2 corner = OnScreen(0, 0), unit = OnScreen(1, 1) - corner;
        var boxes = new Dictionary<string, Rect2>();
        await Dark();
        foreach (string name in layers.Keys.ToArray())
            if (!name.StartsWith("rowParts") && !name.StartsWith("checks") && name is not ("tip" or "bubble" or "cut" or "group" or "guides" or "field" or "titles") && !name.StartsWith("rows"))
                if (await Box(name) is { Size.X: > 0 } b) boxes[name] = b;
        var n = map.Native;
        Rect2 Of(object part) { var r = n.PlaceOf(part); var p = OnScreen(r.X, r.Y); return new Rect2(p, OnScreen(r.X + r.W, r.Y + r.H) - p); }
        Rect2 nameRoom = Of(NativeMinimap.FieldName), channelRoom = Of(NativeMinimap.Channel);
        boxes["name"] = await Box("titles", nameRoom);
        boxes["channel"] = await Box("titles", channelRoom);
        Light();
        await Mouse(8, map.Native.PanelBottom - 8);        // the grip shows under the mouse only
        boxes["resize"] = await Box("resize", null, Faint);
        await Mouse(100, 200);
        if (Arg("--out") is { } dir) { using var all = await Shot(); all.SavePng($"{dir}/{at.Replace(' ', '-').Replace("%", "")}.png"); }

        if (at.EndsWith("lean"))
        {
            Lean(at, boxes, screen);
            return;
        }
        foreach (string must in new[] { "title", "players", "back", "frame", "portraits", "sliderBars", "mapThumb", "backThumb", "zoomIn", "zoomOut", "resize", "buttons0", "buttons3", "buttons4", "name", "channel" })
            Check(boxes.TryGetValue(must, out var b) && b.Size.X > 0, $"{at}: no {must}");
        if (boxes.Count < 14) return;
        foreach (var (name, b) in boxes) Check(screen.Encloses(b), $"{at}: {name} {F(b)} leaves the screen");

        // the panels' edges
        foreach (string p in new[] { "players", "frame" })
            Check(Math.Abs(boxes[p].Position.X - boxes["title"].Position.X) <= 1 && Math.Abs(boxes[p].End.X - boxes["title"].End.X) <= 1, $"{at}: {p} {F(boxes[p])} and the title {F(boxes["title"])} have other edges");
        Mean($"{at}: the map's ground in the middle of its frame", boxes["back"].GetCenter().X - boxes["frame"].GetCenter().X);
        // the knobs side by side on their tracks, and the zoom buttons
        Mean($"{at}: the second knob twelve units beside the first", boxes["backThumb"].GetCenter().X - boxes["mapThumb"].GetCenter().X - 12 * unit.X);
        Mean($"{at}: the zoom buttons one under the other", boxes["zoomIn"].GetCenter().X - boxes["zoomOut"].GetCenter().X);
        // every part where it stands at 1920x1080
        foreach (var (name, b) in boxes)
        {
            var rel = new Rect2((b.Position - corner) / unit, b.Size / unit);
            if (home.TryAdd(name, rel)) { GD.Print($"minimap align: {at}: {name} at {F(rel)}"); continue; }
            var was = new Rect2(home[name].Position * unit + corner, home[name].Size * unit);
            float off = Math.Max(Math.Max(Math.Abs(b.Position.X - was.Position.X), Math.Abs(b.End.X - was.End.X)), Math.Max(Math.Abs(b.Position.Y - was.Position.Y), Math.Abs(b.End.Y - was.End.Y)));
            // the size of letters goes by whole pixels: a word is compared by its middle
            if (name is "name" or "channel") off = Math.Max(Math.Abs(b.GetCenter().X - was.GetCenter().X), Math.Abs(b.GetCenter().Y - was.GetCenter().Y));
            worst = Math.Max(worst, off);
            Check(off <= 1 + Math.Max(0, unit.X - 1), $"{at}: {name} is {F(off)} px beside its place, {F(b)} for {F(was)}");
        }
        GD.Print($"minimap align: {at}: {boxes.Count} parts, corner {F(corner.X)},{F(corner.Y)}, unit {unit.X:0.###}, worst {F(worst)} px");
        worst = 0;

        void Mean(string what, float off) { worst = Math.Max(worst, Math.Abs(off)); Check(Math.Abs(off) <= 1, $"{what}: off by {F(off)}"); }
    }

    /// <summary>The lean controls' small map: a frame and the map inside it, no title, buttons or list; in the screen's top right
    /// corner, inside the screen's insets.</summary>
    void Lean(string at, Dictionary<string, Rect2> boxes, Rect2 screen)
    {
        foreach (string must in new[] { "frame", "back" })
            Check(boxes.TryGetValue(must, out var b) && b.Size.X > 0, $"{at}: no {must}");
        foreach (string gone in new[] { "title", "players", "buttons0", "zoomIn", "mapThumb", "resize" })
            Check(!boxes.TryGetValue(gone, out var b) || b.Size.X <= 0, $"{at}: {gone} {(boxes.TryGetValue(gone, out var g) ? F(g) : "")} is drawn on the lean map");
        if (!boxes.TryGetValue("frame", out var frame) || !boxes.TryGetValue("back", out var back) || frame.Size.X <= 0 || back.Size.X <= 0) return;
        Check(screen.Encloses(frame), $"{at}: the frame {F(frame)} leaves the screen");
        Check(frame.Grow(1).Encloses(back), $"{at}: the map {F(back)} leaves its frame {F(frame)}");
        var safe = (MinimapAlignDriver.Arg("--safe") ?? "0,0,0,0").Split(',').Select(float.Parse).ToArray();
        Check(Math.Abs(frame.End.X - (screen.End.X - safe[2])) <= 1.5f && Math.Abs(frame.Position.Y - safe[1]) <= 1.5f,
            $"{at}: the frame {F(frame)} is not in the screen's top right corner {F(screen)} (insets {string.Join(",", safe)})");
        Check(frame.Size.X < screen.Size.X * 0.4f && frame.Size.Y < screen.Size.Y * 0.4f, $"{at}: the small map {F(frame)} is not small on {F(screen)}");
        GD.Print($"minimap align: {at}: lean map frame {F(frame)}, map {F(back)}");
    }

    /// <summary>The words of every language in the title, in the list and beside a mark: inside their place, none cut off.</summary>
    async Task Words(string at)
    {
        foreach (var (language, words) in Names)
        {
            Place(words, 25);
            await Fresh();
            string where = $"{at} {language}";
            var n = map.Native;
            Rect2 Of(object part) { var r = n.PlaceOf(part); var p = OnScreen(r.X, r.Y); return new Rect2(p, OnScreen(r.X + r.W, r.Y + r.H) - p); }
            var title = await Box("title");
            var name = await Box("titles", Of(NativeMinimap.FieldName).Grow(6));
            var search = Of(NativeMinimap.Search);
            Check(name.Size.X > 0 && name.Position.X >= title.Position.X && name.End.X <= search.Position.X && name.Position.Y >= title.Position.Y && name.End.Y <= title.End.Y,
                $"{where}: the name {F(name)} leaves its place in the title {F(title)}, the next button from {F(search.Position.X)}");
            await Press(NativeMinimap.Channel);
            Check(n.Shown == NativeMinimap.Channel, $"{where}: no list of channels");
            await Dark();
            var list = await Box("listRows");
            Rect2 first = default;
            for (int i = 0; i < NativeMinimap.MostChannels; i++)
            {
                var row = await Box("rowParts" + i);
                if (i == 0) first = row;
                float pitch = (float)NativeMinimap.RowHeight * (OnScreen(0, 1) - OnScreen(0, 0)).Y;
                Check(row.Size.X > 0 && list.Grow(1).Encloses(row) && Math.Abs(row.GetCenter().X - first.GetCenter().X) <= 1 && Math.Abs(row.Position.Y - first.Position.Y - pitch * i) <= 1.5f,
                    $"{where}: row {i} {F(row)} of the list {F(list)}, the first {F(first)}");
            }
            Light();
            Check(new Rect2(Vector2.Zero, GetWindow().Size).Encloses(list), $"{where}: the list {F(list)} leaves the screen");
            if (language is "german" or "english-long" && Arg("--out") is { } dir) { using var all = await Shot(); all.SavePng($"{dir}/words-{where.Replace(' ', '-').Replace("%", "")}.png"); }
            await Press(NativeMinimap.Channel);
            GD.Print($"minimap align: {where}: name {F(name)} in {F(title)}, list {F(list)}");
        }
    }

    async Task Run()
    {
        map = (MinimapController)Get(hud, "minimapSide");
        map.LocalPlayer = static () => (default, 90, false);
        map.OtherPlayerVisibility = null;
        map.Relation = static (_, _) => default;
        AddChild(new CanvasLayer { Layer = 9 });
        GetChild<CanvasLayer>(0).AddChild(new ColorRect { Color = new Color(0.55f, 0.1f, 0.45f), Size = new Vector2(4000, 3000), MouseFilter = Control.MouseFilterEnum.Ignore });
        Mode(false);
        if (Canvas == null) { Check(false, "no native minimap"); return; }
        void Scale(int percent) { Settings.UiScale = percent; UiScale.SetExtraScale(percent); }
        var sizes = (Arg("--sizes") ?? "1920x1080,1280x720,2560x1440,3120x1440").Split(',').Select(s => s.Split('x')).Select(p => new Vector2I(int.Parse(p[0]), int.Parse(p[1])));
        Place("Tria");
        await Parts("1920x1080");       // the measure of all others
        foreach (var size in sizes)
        {
            GetWindow().Size = size;
            await Pass(500);
            Check(GetWindow().Size == size, $"the window is {GetWindow().Size}, not {size}");
            foreach (int percent in new[] { 100, 125, 150 })
            {
                Scale(percent);
                await Pass(300);
                // the touch rows measure the whole window: a phone's lean controls draw a small map without a title, buttons or
                // list instead (the "lean" row), which has parts of its own
                foreach (var (how, on, left, lean) in new[] { ("", false, false, false), (" touch", true, false, false), (" touch left-handed", true, true, false), (" lean", true, false, true) })
                {
                    Settings.TouchLeftHanded = left;
                    Settings.TouchMode = on ? TouchOptions.Mode.On : TouchOptions.Mode.Off;
                    Settings.TouchCompactControls = lean ? TouchOptions.Mode.On : TouchOptions.Mode.Off;
                    await Pass(1900);       // the places follow every 1.5 s
                    Place("Tria");
                    await Parts($"{size.X}x{size.Y} {percent}%{how}");
                }
                Settings.TouchMode = TouchOptions.Mode.Off;
                Settings.TouchCompactControls = TouchOptions.Mode.Auto;
                await Pass(400);
                if (percent == 125) continue;
                foreach (int text in new[] { 100, 150 })
                {
                    Settings.TextSize = text;
                    await Words($"{size.X}x{size.Y} {percent}% text {text}%");
                }
                Settings.TextSize = 100;
            }
            Scale(100);
        }
    }
}
