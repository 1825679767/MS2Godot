using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.WorldMap;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/world_map_window.tscn; args after `--`: --size WxH, --shot-dir DIR, --only TEXT for the steps whose name
/// has it, --part drag,align,texts,life,search,names,cost for one or more of the checks of the native window alone): the world map of a HudScene without a
/// session, opened natively and as the original's movie one after the other with the same character, and taken through the same steps
/// with real mouse events. After each step both windows are compared pixel by pixel; the parts that differ are listed with their
/// places, and more than <see cref="Allowed"/> of a window's pixels fail the step (<see cref="Meant"/>: more). Quits with 0 when every
/// step holds.
/// </summary>
public partial class WorldMapWindowCheck : Node
{
    public override void _Ready()
    {
        var size = new Vector2I(1920, 1080);
        foreach (var a in OS.GetCmdlineUserArgs().SkipWhile(a => a != "--size").Skip(1).Take(1))
            if (a.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new WorldMapWindowDriver { Name = "WorldMapWindowDriver" });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class WorldMapWindowDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    /// <summary>A pixel differs when a channel does by more than this; the share of a window's pixels that may. The window writes whole
    /// what the movie cuts: the names of fields, the long lines of the list, the button for the goals. The movie's search field keeps
    /// a glow, and an event's tag, the clouds and the HUD behind move.</summary>
    const int Level = 24;
    const double Allowed = 0.018;
    /// <summary>Blocks in one solid place (<see cref="Solid"/>) a step may have: the tag of an event, which moves over the map, makes up to
    /// 21, a field with another field's picture 43 and more at the size the map opens with.</summary>
    const int SolidAllowed = 24;
    /// <summary>The modes with arrows (quests, hunting, fishing): their rings grow and fade, each picture at another moment, and those of
    /// neighbours touch, so a solid place says nothing there. The same fields are looked at in the modes without.</summary>
    static readonly HashSet<string> WithRings = new() { "mode2", "mode3", "mode4" };
    /// <summary>The steps where the window is meant to differ from the movie's by more, and how much of it may.</summary>
    static readonly Dictionary<string, double> Meant = new()
    {
        // arrows and rings, each in another moment of its loop
        ["mode1"] = 0.022, ["mode2"] = 0.08, ["mode3"] = 0.03, ["mode4"] = 0.031,
        // the words of the popup stand in the middle of their boxes
        ["settings"] = 0.022, ["over-filter"] = 0.024, ["filter-off"] = 0.022,
        // the clouds over this island, each at another height of their float (up to ten units apart)
        ["island2"] = 0.025,
    };

    /// <summary>One step: what is done to the open window.</summary>
    sealed record Step(string Name, Func<Task> Do);

    readonly List<string> fails = new();
    readonly Dictionary<string, Image> native = new();
    readonly Dictionary<string, Vector2> points = new();        // of the native run, for the movie
    string shotDir, only, part;
    HudScene hud;
    QuestTable quests;
    Vector2 mouse;

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("world map window FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    object Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private | BindingFlags.Public)!.Invoke(hud, args);
    MovieDialog Movie => Field<MovieDialog>("worldMap");
    WorldMapController Map => Field<WorldMapController>("worldMapSide");
    WorldMapWindow Win => Movie == null ? null : Map?.Native as WorldMapWindow;

    /// <summary>A point of the window (its own coordinates) on the screen.</summary>
    Vector2 At(double x, double y)
    {
        var e = (AsDisplayObject)Movie.Host.Entity;
        return Movie.View.GetGlobalTransformWithCanvas() * new Vector2((float)(e.x + x * e.scaleX), (float)(e.y + y * e.scaleY));
    }

    /// <summary>A place the native window gives, kept for the movie's run.</summary>
    Vector2 Place(string name, Func<WorldMapWindow, (double X, double Y)> of)
    {
        if (of != null && Win is { } w) { var (x, y) = of(w); points[name] = new Vector2((float)x, (float)y); }
        var p = points[name];
        return At(p.X, p.Y);
    }

    static (double, double) Middle((double X, double Y, double W, double H) b) => (b.X + b.W / 2, b.Y + b.H / 2);
    Vector2 On(WorldMapSpot spot, int index = 0) => Place($"{spot} {index}", w => Middle(w.Box(new(spot, index))));

    /// <summary>The middle of the first field that shows a mark, after the map was moved to have it in the open.</summary>
    Vector2 Mark(MapMark mark) => Place("mark " + mark, w =>
    {
        foreach (var f in w.Fields)
        {
            if (!f.Has(mark)) continue;
            var (p, a) = (WorldMapMarks.Place(f, mark), WorldMapMarks.Area(f, mark));
            var at = w.View.WindowPoint(f.X + p.X + a.X + a.Width / 2, f.Y + p.Y + a.Y + a.Height / 2);
            if (w.HitTest(at.X, at.Y) is { Part: WorldMapSpot.Map } h && h.Mark == mark) return at;
        }
        Check(false, $"no {mark} on the shown map");
        return (600, 600);
    });

    void Send(InputEvent e) => Input.ParseInputEvent(e);
    MouseButtonMask held;
    async Task Move(Vector2 p)
    {
        // twice: the movie's parts that were just made take the mouse with its second move over them
        for (int i = 1; i >= 0; i--)
        {
            var to = p + new Vector2(i, 0);
            GetViewport().WarpMouse(to);
            Send(new InputEventMouseMotion { Position = to, GlobalPosition = to, Relative = to - mouse, ButtonMask = held });
            mouse = to;
            await Frames(2);
        }
    }
    void Button(MouseButton b, bool down)
    {
        if (b == MouseButton.Left) held = down ? MouseButtonMask.Left : 0;
        Send(new InputEventMouseButton { Position = mouse, GlobalPosition = mouse, ButtonIndex = b, Pressed = down, ButtonMask = held });
    }
    async Task Click(Vector2 p)
    {
        await Move(p);
        Button(MouseButton.Left, true); await Frames(2);
        Button(MouseButton.Left, false); await Frames(2);
    }
    async Task Wheel(int notches)
    {
        for (int i = 0; i < Math.Abs(notches); i++)
        {
            var b = notches > 0 ? MouseButton.WheelDown : MouseButton.WheelUp;
            Button(b, true); Button(b, false);
            await Frames(1);
        }
    }
    async Task Drag(Vector2 from, Vector2 by)
    {
        await Move(from);
        Button(MouseButton.Left, true); await Frames(2);
        for (int i = 1; i <= 8; i++) await Move(from + by * i / 8);
        Button(MouseButton.Left, false); await Frames(2);
    }
    Task Away() => Move(new Vector2(3, 3));
    float Unit => At(1, 0).X - At(0, 0).X;

    List<Step> Steps()
    {
        var list = new List<Step>();
        void Add(string name, Func<Task> what) => list.Add(new(name, what));
        Add("open", Away);
        foreach (var spot in new[] { WorldMapSpot.Close, WorldMapSpot.World, WorldMapSpot.Settings, WorldMapSpot.Search, WorldMapSpot.SearchButton, WorldMapSpot.Fortress, WorldMapSpot.MissionToggle })
            Add("over-" + spot, () => Move(On(spot)));
        Add("over-tab", () => Move(On(WorldMapSpot.Island, 1)));
        Add("down-tab", async () => { Button(MouseButton.Left, true); await Frames(2); });
        Add("up-away", async () => { await Away(); Button(MouseButton.Left, false); await Frames(2); });
        Add("over-mode", () => Move(On(WorldMapSpot.Mode, 2)));
        Add("over-field", () => Move(Place("field", w =>
        {
            foreach (var f in w.Fields)
            {
                if (f.Sealed) continue;
                var at = w.View.WindowPoint(f.X + f.Width / 2, f.Y + f.Height / 2);
                if (at.X is > 400 and < 1100 && at.Y is > 350 and < 850 && w.HitTest(at.X, at.Y) is { Part: WorldMapSpot.Map, Mark: MapMark.None, Index: >= 0 }) return at;
            }
            return (700, 600);
        })));
        Add("field-picked", async () => { await Click(Place("field", null)); await Away(); });
        Add("over-row", () => Move(Place("row", w => (WorldMapWindow.ListX + 150, WorldMapWindow.ListY + 2.5 * WorldMapWindow.RowHeight))));
        Add("list-end", async () => { await Wheel(40); await Away(); });
        for (int i = 1; i < WorldMapState.Modes; i++) { int mode = i; Add("mode" + i, async () => { await Click(On(WorldMapSpot.Mode, mode)); if (mode == 1) Map.OnWorldmap(new Worldmap(1, null, null, MapTraveller.Ranks(Map.Table))); await Away(); }); }
        Add("mode0", async () => { await Click(On(WorldMapSpot.Mode, 0)); Map.OnWorldmap(MapTraveller.Signs(Map)); await Away(); await Drawn(); });
        Add("settings", async () => { await Click(On(WorldMapSpot.Settings)); await Away(); });
        Add("over-filter", () => Move(On(WorldMapSpot.Filter, 1)));
        Add("filter-off", async () => { await Click(On(WorldMapSpot.Filter, 1)); await Away(); });
        Add("settings-ok", async () => { await Click(On(WorldMapSpot.Filter, 1)); await Click(On(WorldMapSpot.FilterOk)); await Away(); await Drawn(); });
        Add("goals", async () => { await Click(On(WorldMapSpot.MissionToggle)); await Away(); });
        Add("details", async () => { await Click(On(WorldMapSpot.MissionToggle)); await Away(); });
        Add("dragged", async () => { await Drag(At(700, 800), new Vector2(-160, -120) * Unit); await Away(); });
        Add("zoom-out", async () => { await Move(At(700, 600)); await Wheel(3); await Seconds(1); await Away(); });
        Add("zoom-least", async () => { await Move(At(700, 600)); await Wheel(12); await Seconds(1.2); await Away(); });
        Add("zoom-back", async () => { await Move(At(700, 600)); await Wheel(-20); await Seconds(1.2); await Away(); });
        Add("locate", async () => { await Click(On(WorldMapSpot.Locate)); await Away(); });
        Add("search", async () => { Map.SetPendingSearch("he"); await Seconds(0.3); });
        Add("found", async () => { await Click(Place("found", w => (WorldMapWindow.ListX + 150, WorldMapWindow.ListY + 1.5 * WorldMapWindow.RowHeight))); await Away(); });
        for (int i = 1; i < 3; i++) { int tab = i; Add("island" + i, async () => { await Click(On(WorldMapSpot.Island, tab)); await Away(); await Drawn(); }); }
        Add("sky", async () => { Map.OnCallback("onChangeWorld", new object[] { 104 }); await Drawn(); });
        Add("back", async () => { await Click(On(WorldMapSpot.Island, 0)); await Away(); await Drawn(); });
        return only == null ? list : list.Where(s => s.Name.Contains(only)).ToList();
    }

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--shot-dir") shotDir = args[i + 1];
            if (args[i] == "--only") only = args[i + 1];
            if (args[i] == "--part") part = args[i + 1];
        }
        if (shotDir != null) DirAccess.MakeDirRecursiveAbsolute(shotDir);
        _ = Guarded();
    }

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { Check(false, e.ToString()); }
        GD.Print("world map window: " + (fails.Count == 0 ? "OK" : $"FAIL {fails.Count}"));
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async Task Run()
    {
        await Frames(3);
        for (int i = 0; i < 1200 && (hud = GetTree().CurrentScene as HudScene) == null; i++) await Frames(1);
        for (int i = 0; i < 1200 && Field<Ms2.Ui.UiModel>("hudModel")?.ItemSlotSources == null; i++) await Frames(1);
        await Seconds(1.5);
        quests = (QuestTable)Call("SessionQuestTable");
        for (int i = 0; i < 1200 && !Ms2Godot.Field.LoadComplete; i++) await Frames(1);
        await Frames(5);
        // the field moves behind the frame's edges, which are half transparent
        GetViewport().Disable3D = true;
        // so do the balloons of who talks in it
        if (Ms2Godot.World.NpcEmoticons.Live is { } talk) talk.Visible = false;
        bool was = Settings.OriginalInventory;
        int text = Settings.TextSize;
        try
        {
            if (part != null) Settings.OriginalInventory = false;
            foreach (string p in part?.Split(',') ?? Array.Empty<string>())
            {
                ulong from = Time.GetTicksMsec();
                switch (p)
                {
                    case "drag": await CheckDrag(); break;
                    case "align": await CheckAlign(); break;
                    case "texts": await CheckTexts(); break;
                    case "life": await CheckLife(); break;
                    case "search": await CheckSearch(); break;
                    case "names": await CheckNames(); break;
                    case "cost": await CheckCost(); break;
                    default: Check(false, "no part " + p); break;
                }
                GD.Print($"world map window: part {p} took {(Time.GetTicksMsec() - from) / 1000.0:F0} s");
            }
            if (part != null) return;
            foreach (bool original in new[] { false, true })
            {
                Settings.OriginalInventory = original;
                await Walk(original);
            }
        }
        finally { (Settings.OriginalInventory, Settings.TextSize) = (was, text); }
    }

    /// <summary>Waits until the map's pictures stand.</summary>
    async Task Drawn()
    {
        await Frames(4);
        for (int i = 0; i < 1200; i++)
        {
            var canvas = Canvases(Movie).OfType<WorldMapCanvas>().SingleOrDefault();
            if (canvas != null ? canvas.Map.Complete : Map.QueuedTiles == 0) break;
            await Frames(1);
            if (i == 1199) Check(false, "the map's pictures came");
        }
        await Seconds(0.4);
    }

    static IEnumerable<NativeWindowCanvas> Canvases(Node n) =>
        n.GetChildren().SelectMany(Canvases).Concat(n is NativeWindowCanvas c ? new[] { c } : Array.Empty<NativeWindowCanvas>());

    async Task OpenFresh(bool original)
    {
        if (Movie != null) await CloseWindow();
        ulong t = Time.GetTicksUsec();
        Call("ToggleWorldMap");
        GD.Print($"world map window: {(original ? "original" : "native")} open call {(Time.GetTicksUsec() - t) / 1000.0:F2} ms");
        MapTraveller.Dress(Map, quests);
        await Drawn();
        await Seconds(0.6);
    }

    async Task CloseWindow() { Map.Close(); for (int i = 0; i < 200 && Movie != null; i++) await Frames(1); }

    async Task Walk(bool original)
    {
        string kind = original ? "original" : "native";
        await OpenFresh(original);
        Check(Movie != null && Map is { IsClosed: false }, kind + " opens");
        Check(Win == null == original, "the window is the " + kind + " one");
        foreach (var step in Steps())
        {
            await step.Do();
            await Seconds(0.45);
            await Take(step.Name, original);
        }
        await Click(At(WorldMapWindow.CloseX + 13, WorldMapWindow.CloseY + 13));
        await Seconds(0.8);
        Check(Movie == null, "the close button closes the " + kind + " one");
    }

    async Task<Image> Shot()
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var all = GetViewport().GetTexture().GetImage();
        Vector2 from = At(-8, -14), to = At(WorldMapWindow.Width + 8, WorldMapWindow.Height + 8);
        var image = all.GetRegion(new Rect2I((Vector2I)from.Round(), (Vector2I)(to - from).Round()).Intersection(new Rect2I(Vector2I.Zero, all.GetSize())));
        image.Convert(Image.Format.Rgb8);
        return image;
    }

    async Task Take(string name, bool original)
    {
        var image = await Shot();
        if (shotDir != null) image.SavePng(Path.Combine(shotDir, $"{name}-{(original ? "original" : "native")}.png"));
        if (!original) { native[name] = image; return; }
        if (!native.TryGetValue(name, out var own)) return;
        Compare(name, own, image, Unit);
        image.Dispose();
    }

    /// <summary>Counts the pixels that differ, and lists where: blocks of 16 units that touch are one place.</summary>
    void Compare(string name, Image a, Image b, double scale)
    {
        if (a.GetSize() != b.GetSize()) { Check(false, $"{name}: sizes {a.GetSize()} {b.GetSize()}"); return; }
        byte[] x = a.GetData(), y = b.GetData();
        int w = a.GetWidth(), h = a.GetHeight(), n = 0, cell = Math.Max(4, (int)(16 * scale)), cw = w / cell + 1, ch = h / cell + 1;
        var cells = new int[cw * ch];
        using var diff = Image.CreateEmpty(w, h, false, Image.Format.Rgb8);
        for (int i = 0, p = 0; i < w * h; i++, p += 3)
        {
            int d = Math.Max(Math.Abs(x[p] - y[p]), Math.Max(Math.Abs(x[p + 1] - y[p + 1]), Math.Abs(x[p + 2] - y[p + 2])));
            if (shotDir != null && d > 4) diff.SetPixel(i % w, i / w, new Color(d / 255f * 2, d > Level ? 1 : 0.2f, 0));
            // the lights that run along the title bar and the world's button are at another place each time
            if (d <= Level || i / w < 74 * scale || i / w < 132 * scale && i % w < 312 * scale) continue;
            n++;
            cells[i / w / cell * cw + i % w / cell]++;
        }
        var (solid, solidAt) = Solid(cells, cw, cell, (int)Math.Ceiling(136 * scale / cell));
        var places = new List<(int Count, string Text)>();
        for (int c = 0; c < cells.Length; c++)
        {
            if (cells[c] == 0) continue;
            int left = c % cw, right = left, top = c / cw, bottom = top, count = 0;
            var open = new Stack<int>();
            open.Push(c);
            while (open.TryPop(out int k))
            {
                if (cells[k] == 0) continue;
                count += cells[k];
                cells[k] = 0;
                int cx = k % cw, cy = k / cw;
                (left, right, top, bottom) = (Math.Min(left, cx), Math.Max(right, cx), Math.Min(top, cy), Math.Max(bottom, cy));
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                        if (cx + dx >= 0 && cx + dx < cw && cy + dy >= 0 && cy + dy < ch) open.Push((cy + dy) * cw + cx + dx);
            }
            string At(int cx, int cy) => $"{Math.Round(cx * cell / scale - 8)},{Math.Round(cy * cell / scale - 14)}";
            places.Add((count, $"{At(left, top)}..{At(right + 1, bottom + 1)}:{count}"));
        }
        if (n > 0 && shotDir != null) diff.SavePng(Path.Combine(shotDir, name + "-diff.png"));
        GD.Print($"world map window {name}: {n} pixels differ, solid {solid} at {solidAt} {string.Join(" ", places.OrderByDescending(p => p.Count).Take(10).Select(p => p.Text))}");
        Check(n <= Meant.GetValueOrDefault(name, Allowed) * w * h, $"{name}: {n} of {w * h} pixels differ");
        Check(WithRings.Contains(name) || solid <= SolidAllowed, $"{name}: a solid place of {solid} blocks differs at {solidAt}");
    }

    /// <summary>The largest place of blocks that touch by a side and differ in more than half their pixels, and where it starts. A wrong
    /// picture is such a place even when it is a small part of the window; a picture a pixel off or a cloud's edge is not. Rows above
    /// <paramref name="first"/> do not count: the bars there let through what the game shows behind the window.</summary>
    static (int Blocks, string At) Solid(int[] cells, int cw, int cell, int first)
    {
        int most = 0, at = 0;
        var seen = new bool[cells.Length];
        var open = new Stack<int>();
        for (int c = first * cw; c < cells.Length; c++)
        {
            int count = 0;
            open.Push(c);
            while (open.TryPop(out int k))
            {
                if (seen[k] || cells[k] * 2 <= cell * cell) continue;
                seen[k] = true;
                count++;
                if (k % cw > 0) open.Push(k - 1);
                if (k % cw < cw - 1) open.Push(k + 1);
                if (k >= (first + 1) * cw) open.Push(k - cw);
                if (k + cw < cells.Length) open.Push(k + cw);
            }
            if (count > most) (most, at) = (count, c);
        }
        return (most, $"{at % cw * cell},{at / cw * cell}");
    }

    // ---- the drag

    /// <summary>--part drag: a drag of the map that leaves the window's frame and comes back goes on without a jump and with the cursor of
    /// a drag, stops at the map's edges, and ends where the button is let go.</summary>
    async Task CheckDrag()
    {
        await OpenFresh(false);
        var v = Win.View;
        var from = At(900, 560);
        await Move(from);
        Button(MouseButton.Left, true); await Frames(2);
        (double X, double Y) at = (v.X, v.Y);
        Vector2 was = mouse;
        double jump = 0;
        // down and out under the frame, along it, and back in at another place
        foreach (var to in new[] { At(900, 700), At(900, 1010), At(500, 1015), At(-60, 900), At(-60, 500), At(300, 500), At(600, 560) })
        {
            var start = mouse;
            for (int i = 1; i <= 10; i++)
            {
                await Move(start + (to - start) * i / 10);
                var by = (mouse - was) / Unit;
                (double X, double Y) next = (v.X, v.Y);
                // each step is the mouse's own, or less at an edge of the map
                jump = Math.Max(jump, Math.Max(Math.Abs(next.X - at.X) - Math.Abs(by.X), Math.Abs(next.Y - at.Y) - Math.Abs(by.Y)));
                (at, was) = (next, mouse);
                Check(v.Dragging, $"the drag goes on at {mouse}");
                Check(MouseCursorLayer.Cursor.GetCursorType() == (int)CursorDelegate.Move, $"the move cursor stays during the drag at {mouse}");
            }
        }
        Check(jump < 1.5, $"the map jumps by {jump:F1} units during the drag");
        await Take("drag", false);
        Button(MouseButton.Left, false); await Frames(2);
        Check(!v.Dragging, "the drag ends with the button");
        Check(MouseCursorLayer.Cursor.GetCursorType() != (int)CursorDelegate.Move, "so does its cursor");
        var still = (v.X, v.Y);
        await Move(At(400, 400));
        Check(still == (v.X, v.Y), "the map stays when the button is up");

        // the controller's cursor drags with its button held, its right stick zooms
        void Pad(string name, params object[] args) => typeof(HudScene).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, args);
        at = (v.X, v.Y);
        await Move(At(700, 600));
        Pad("SendPadClick", MouseButton.Left, true, mouse); held = MouseButtonMask.Left; await Frames(2);
        for (int i = 1; i <= 5; i++) await Move(At(700 + 12 * i, 600));
        Pad("SendPadClick", MouseButton.Left, false, mouse); held = 0; await Frames(2);
        Check(Math.Abs(v.X - at.X) > 20 && !v.Dragging, $"the controller's cursor drags the map ({at.X:F0} to {v.X:F0})");
        double scale = v.Scale;
        Pad("SendPadWheel", -2, mouse); await Seconds(1);
        Check(v.Scale < scale, $"the controller's right stick zooms out ({scale:F2} to {v.Scale:F2})");
        scale = v.Scale;
        Pad("SendPadWheel", 2, mouse); await Seconds(1);
        Check(v.Scale > scale, $"and back in ({scale:F2} to {v.Scale:F2})");
        await CloseWindow();
    }
}
