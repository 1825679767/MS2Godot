using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Options;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/phone_map.tscn; args after `--`: --size WxH, --text PERCENT, --shot-dir DIR; the density and the safe edges come
/// from MS2_TOUCH_DPI and MS2_TOUCH_SAFE): the world map of a HudScene without a session in its layout for a phone, taken through its
/// states with real presses and with two fingers. Each picture is measured (<see cref="PhoneMeasure"/>): what is not in the middle, not
/// in line, cut, too near or too small fails the check by its name. Quits with 0 when every state holds.
/// </summary>
public partial class PhoneMapCheck : Node
{
    public override void _Ready()
    {
        var size = new Vector2I(3120, 1440);
        foreach (var a in OS.GetCmdlineUserArgs().SkipWhile(a => a != "--size").Skip(1).Take(1))
            if (a.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        Settings.TextSize = int.Parse(OS.GetCmdlineUserArgs().SkipWhile(a => a != "--text").Skip(1).FirstOrDefault() ?? "100");
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new PhoneMapDriver { Name = "PhoneMapDriver", Wanted = size });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class PhoneMapDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    public Vector2I Wanted;
    readonly List<string> fails = new();
    string shotDir;
    int shot;
    HudScene hud;
    QuestTable table;

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("phone map FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    object Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private | BindingFlags.Public)!.Invoke(hud, args);
    MovieDialog Movie => Field<MovieDialog>("worldMap");
    WorldMapController Control => Field<WorldMapController>("worldMapSide");
    PhoneMapCanvas Canvas => Movie?.View?.Native as PhoneMapCanvas;
    PhoneMapWindow Win => Canvas?.Window;
    PhoneMapView View => Win.View;
    PhoneArea Foot => Win.Areas.First(a => a.Name == "choices");

    /// <summary>A pixel of the screen in the coordinates of events.</summary>
    Vector2 Event(double x, double y) => GetWindow().GetFinalTransform().AffineInverse() * new Vector2((float)x, (float)y);

    void Button(Vector2 at, bool down) => Input.ParseInputEvent(new InputEventMouseButton
    {
        Position = at, GlobalPosition = at, ButtonIndex = MouseButton.Left, Pressed = down, ButtonMask = down ? MouseButtonMask.Left : 0,
    });
    async Task Move(Vector2 at, bool held = false)
    {
        if (!held) GetViewport().WarpMouse(at);     // the system's own move says that no button is down
        Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at, Relative = Vector2.One, ButtonMask = held ? MouseButtonMask.Left : 0 });
        await Frames(2);
    }
    async Task Tap(double x, double y)
    {
        var at = Event(x, y);
        await Move(at);
        Button(at, true); await Frames(2);
        Button(at, false); await Frames(2);
        await Seconds(0.35);     // a second tap sooner would belong to this one
    }

    /// <summary>Presses a part of the window where it stands on the screen.</summary>
    async Task Tap(PhoneArea area, string name)
    {
        Win.Settle();
        if (area.Find(name) is not { } p) { Check(false, name + " is not there"); return; }
        var b = area.Parts.Contains(p) ? p.Box : p.Box.Moved(area.List.View.X, area.List.View.Y - area.List.Scroll.Offset);
        await Tap(b.X + b.W / 2.0, b.Y + b.H / 2.0);
    }

    void Finger(int index, double x, double y, bool down) => Input.ParseInputEvent(new InputEventScreenTouch { Index = index, Position = Event(x, y), Pressed = down });
    void Slide(int index, double x, double y) => Input.ParseInputEvent(new InputEventScreenDrag { Index = index, Position = Event(x, y), Relative = Vector2.One });

    async Task Drawn()
    {
        await Frames(4);
        for (int i = 0; i < 1200 && !(Canvas?.Map is { Complete: true }); i++) { await Frames(1); if (i == 1199) Check(false, "the map's pictures came"); }
        await Seconds(0.3);
    }

    async Task Look(string name)
    {
        await Drawn();
        await Move(new Vector2(2, 2));       // the pointer is not in the picture
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        if (shotDir != null) image.SavePng(Path.Combine(shotDir, $"{++shot:00}-{name}.png"));
        var set = Canvas.Set;
        // a unit of the window is a pixel of the screen, and both begin at the same corner
        if (Canvas.GetGlobalTransformWithCanvas() is var t && (t.Origin.Length() > 0.05f || Math.Abs(t.X.X - 1) > 0.0001f || Math.Abs(t.Y.Y - 1) > 0.0001f))
            Check(false, $"{name}: the window's corner lies at {t.Origin} of the screen, a unit is {t.X.X} by {t.Y.Y} pixels");
        var c = PhoneMeasure.Of(Win, set.Ink, set.Art, image);
        GD.Print($"phone map {name}: {c.Buttons} buttons, {c.Texts} texts, {c.Pictures} pictures, {c.Rows} rows, {c.Faults.Count} faults");
        foreach (var f in c.Faults) Check(false, $"{name}: {f}");
    }

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--shot-dir") shotDir = args[i + 1];
        if (shotDir != null) DirAccess.MakeDirRecursiveAbsolute(shotDir);
        _ = Guarded();
    }

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { Check(false, e.ToString()); }
        GD.Print("phone map: " + (fails.Count == 0 ? "OK" : $"FAIL {fails.Count}"));
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async Task Run()
    {
        await Frames(3);
        for (int i = 0; i < 1200 && (hud = GetTree().CurrentScene as HudScene) == null; i++) await Frames(1);
        for (int i = 0; i < 1200 && Field<UiModel>("hudModel")?.ItemSlotSources == null; i++) await Frames(1);
        await Seconds(1.5);
        var have = ScreenMode.PixelSize(GetWindow());
        Check((int)have.X == Wanted.X && (int)have.Y == Wanted.Y, $"the window is {have}, not {Wanted}");
        // a screen of so many pixels without a phone's density is as large as a table: the whole map fits on it, and nothing scales or drags
        float dpi = TouchDisplay.Read(GetViewport()).Dpi;
        if (dpi < 200) { Check(false, $"the density is {dpi:F0}, not a phone's: start the scene with MS2_TOUCH_DPI=512"); return; }
        table = (QuestTable)Call("SessionQuestTable");
        for (int i = 0; i < 1200 && !Ms2Godot.Field.LoadComplete; i++) await Frames(1);
        GetViewport().Disable3D = true;
        bool original = Settings.OriginalInventory;
        var touch = Settings.TouchWindows;
        try
        {
            (Settings.OriginalInventory, Settings.TouchWindows) = (false, TouchOptions.Mode.On);
            await Walk();
        }
        finally { (Settings.OriginalInventory, Settings.TouchWindows) = (original, touch); }
    }

    async Task Open()
    {
        ulong t = Time.GetTicksUsec();
        Call("ToggleWorldMap");
        GD.Print($"phone map: open call {(Time.GetTicksUsec() - t) / 1000.0:F2} ms");
        await Seconds(1);
        Check(Movie != null && Control is { IsClosed: false } && Win != null, "the phone's page opens");
        MapTraveller.Dress(Control, table);
        await Drawn();
    }

    MapField Free(Func<MapField, bool> which, string what)
    {
        foreach (var f in Win.Map.Fields)
        {
            if (f.Scenery || !which(f)) continue;
            View.Show(f.X + f.Width / 2, f.Y + f.Height * 0.4);
            var (x, y) = View.WindowPoint(f.X + f.Width / 2, f.Y + f.Height * 0.4);
            if (Win.OnMap(x, y) && Win.Pick(x, y) == f) return f;
        }
        Check(false, "no field with " + what);
        return null;
    }

    async Task Pick(string name, Func<MapField, bool> which)
    {
        if (!Win.Details.Hidden) await Tap(Win.Details, "close details");
        if (Free(which, name) is not { } f) return;
        await Frames(2);
        var (x, y) = View.WindowPoint(f.X + f.Width / 2, f.Y + f.Height * 0.4);
        await Tap(x, y);
        Check(!Win.Details.Hidden && Win.Map.DetailField == f.Field, $"a tap on the field with {name} shows it");
        await Look(name);
        var scroll = Win.Details.List.Scroll;
        if (scroll.Max > 0) { scroll.Jump(scroll.Max); Win.Mark(Win.Details); await Look(name + "-end"); }
    }

    async Task Walk()
    {
        await Open();
        foreach (var name in Canvas.Set.Art.Missing) Check(false, "no picture for " + name);
        Check(Win.Details.Hidden, "the map opens without the panel over it");
        await Look("open");
        await Pick("quests", f => f.Quests.Length > 1);
        await Pick("a boss", f => f.Has(MapMark.Boss));
        await Pick("a taxi", f => f.Has(MapMark.Taxi) && !f.Has(MapMark.Self));
        await Pick("friends", f => f.Has(MapMark.Party) && !f.Has(MapMark.Self));
        static bool Way(MapField f) => f.Has(MapMark.Portal) || f.Has(MapMark.Gate) || f.Has(MapMark.Npc);
        if (Win.Map.Fields.Any(Way)) await Pick("a portal", Way);
        var longest = Win.Map.Fields.Where(f => !f.Scenery).MaxBy(f => f.Name.Length);
        await Pick("a long name", f => f == longest);
        Win.Back(); await Frames(2);
        Check(Win.Details.Hidden && Movie != null, "the way back shuts the panel first");
        foreach (string menu in new[] { "mode", "settings" })
        {
            await Tap(Foot, menu);
            await Look(menu);
            Win.Back(); await Frames(2);
        }
        for (int mode = 1; mode < WorldMapState.Modes; mode++)
        {
            await Tap(Foot, "mode");
            await Tap(Win.Popup, "mode " + mode);
            if (mode == 1) Control.OnWorldmap(new Ms2.Net.Packets.Worldmap(1, null, null, MapTraveller.Ranks(Control.Table)));
            Check(Win.Map.Mode == mode, $"mode {mode} is chosen");
            await Look("mode" + mode);
        }
        await Tap(Foot, "mode"); await Tap(Win.Popup, "mode 0");
        Control.OnWorldmap(MapTraveller.Signs(Control));
        await Tap(Foot, "goals");
        await Look("goals");
        if (Win.Map.RewardSlot.Length > 0) { await Tap(Win.Details, "reward"); Check(Win.PopupName == "item", "a tap on the reward shows it"); await Look("reward"); Win.Back(); }
        await Tap(Win.Details, "next");
        await Look("goals-next");
        Win.Back(); await Frames(2);
        await Drag();
        await Pinch();
        var touch = Settings.TouchMode;
        Settings.TouchMode = touch == TouchOptions.Mode.On ? TouchOptions.Mode.Off : TouchOptions.Mode.On;
        await Frames(5);
        await Pinch();              // with the touch controls the other way
        Settings.TouchMode = touch;
        await Frames(5);
        await Search();
        for (int i = 1; i < Win.Map.Islands; i++) { await Tap(Win.Bar, "island " + i); await Look("island" + i); }
        await Tap(Win.Bar, "island 0");
        await Tap(Foot, "locate");
        await Look("locate");
        await Rests();
        await Edges();
        await Switch();
        await Tap(Win.Bar, "close");
        await Seconds(0.8);
        Check(Movie == null, "the close button closes it");
    }

    async Task Drag()
    {
        Free(f => f.Has(MapMark.Self), "the own place");
        double x = Win.MapBox.X + Win.MapBox.W / 2.0, y = Win.MapBox.Y + Win.MapBox.H / 2.0;
        await Move(Event(x, y));
        Button(Event(x, y), true); await Frames(2);
        await Move(Event(x - 80, y), true);
        double at = View.X;
        await Move(Event(x - 280, y), true);
        Check(Math.Abs(View.X - at + 200) < 1.5, $"the map goes with the finger: {View.X - at:F1} of -200");
        double least = double.MaxValue;
        for (int i = 0; i < 6; i++) { await Move(Event(x - 300 - i * 400, y), true); Check(View.X <= least + 0.01, "the map does not jump at its edge"); least = View.X; }
        Button(Event(x - 2300, y), false); await Frames(2);
        Check(Win.Details.Hidden && !View.Dragging, "a drag is no tap");
        await Look("dragged");
    }

    async Task Pinch()
    {
        Free(f => f.Has(MapMark.Self), "the own place");
        double x = Win.MapBox.X + Win.MapBox.W / 2.0, y = Win.MapBox.Y + Win.MapBox.H / 2.0;
        Finger(0, x - 300, y, true); await Frames(2);
        Finger(1, x + 300, y, true); await Frames(2);
        var under = View.MapPoint(x, y);
        double scale = View.Scale;
        for (int i = 1; i <= 10; i++) { Slide(0, x - 300 + 12 * i, y); Slide(1, x + 300 - 12 * i, y); await Frames(1); }
        await Frames(2);
        var now = View.WindowPoint(under.X, under.Y);
        Check(Math.Abs(View.Scale / scale - 0.6) < 0.01, $"two fingers scale the map as far as they go: {View.Scale / scale:F3} of 0.6");
        Check(Math.Abs(now.X - x) < 2 && Math.Abs(now.Y - y) < 2, $"around what is between them: {now} is not {x},{y}");
        var (stoodX, stoodY) = (View.X, View.Y);
        Finger(1, x + 180, y, false); await Frames(2);
        Check(Math.Abs(View.X - stoodX) < 0.01 && Math.Abs(View.Y - stoodY) < 0.01, "a lifted finger moves nothing");
        Slide(0, x - 230, y); await Frames(2);
        Check(Math.Abs(View.X - stoodX + 50) < 1.5, $"the other one drags on: {View.X - stoodX:F1} of -50");
        Finger(0, x - 230, y, false); await Frames(3);
        Check(Win.Details.Hidden && !View.Dragging && !Win.Pressing, "and is no tap when it leaves");
        await Look("scaled");
    }

    void Type(string text)
    {
        foreach (char c in text)
            foreach (bool down in new[] { true, false })
                Input.ParseInputEvent(new InputEventKey { Keycode = (Key)char.ToUpperInvariant(c), PhysicalKeycode = (Key)char.ToUpperInvariant(c), Unicode = down ? c : 0, Pressed = down });
    }

    async Task Search()
    {
        await Tap(Win.Bar, "open search");
        Check(Win.SearchOpen && Win.Map.SearchFocused, "a tap on the magnifier opens the field and gives it the keys");
        await Look("search-open");
        Type("a"); await Frames(3);
        Check(Win.Map.SearchText == "a", $"'a' typed is '{Win.Map.SearchText}'");
        await Look("search-typed");
        foreach (bool down in new[] { true, false }) Input.ParseInputEvent(new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = down });
        await Frames(4);
        Check(!Win.Details.Hidden && Win.Map.DetailField == 0 && Win.Map.Rows.Count > 1, "Enter shows what was found");
        await Look("search-found");
        int row = Enumerable.Range(0, Win.Map.Rows.Count).FirstOrDefault(i => Win.Map.Rows[i].Line == MapLine.Row && Win.Map.Rows[i].Field != 0, -1);
        if (row < 0) { Check(false, "a find leads to a field"); return; }
        await Tap(Win.Details, "row " + row);
        await Look("found");
        Win.Back(); await Frames(2); Win.Back(); await Frames(2);
        Check(Win.Details.Hidden && !Win.SearchOpen && Movie != null, "the way back leaves the search and the panel");
    }

    /// <summary>An open page that nobody touches marks nothing to be drawn, but for what flies over the first island.</summary>
    async Task Rests()
    {
        await Tap(Win.Bar, "island 1");
        await Drawn();
        int marked = 0;
        for (int i = 0; i < 60; i++) { await Frames(1); if (Win.Dirty || Win.Counting) marked++; }
        Check(marked == 0, $"{marked} of 60 frames draw though nothing changes");
        await Tap(Win.Bar, "island 0");
    }

    /// <summary>A screen that gets other safe edges with the same size: the open page is laid out for them with the map where it was.</summary>
    async Task Edges()
    {
        await Pick("the edges", f => f.Quests.Length > 0);
        var (open, edges, was) = (Win, TouchDisplay.TestSafe, Win.Shown);
        TouchDisplay.TestSafe = edges + new Vector4(edges.X > 0 ? 12 : 48, 0, 0, 0);
        await Seconds(1.2);
        Check(Win != null && Win != open && Win.M.SafeLeft > open.M.SafeLeft, "other safe edges lay the open page out again");
        var now = Win.Shown;
        Check((now.Field, now.Open) == (was.Field, was.Open) && Math.Abs(now.MapX - was.MapX) < 30 && Math.Abs(now.MapY - was.MapY) < 30 && Math.Abs(now.Share - was.Share) < 0.01, $"it keeps its field and its place: {was} before, {now} after");
        TouchDisplay.TestSafe = edges;
        await Seconds(1.2);
        await Tap(Win.Details, "close details");
    }

    /// <summary>The option for the original windows changes the open page at once, and back.</summary>
    async Task Switch()
    {
        Settings.OriginalInventory = true;
        Call("ShowWorldMap"); await Seconds(1);
        Check(Movie != null && Control is { IsClosed: false, Native: null }, "the original window takes the page's place");
        Settings.OriginalInventory = false;
        Call("ShowWorldMap"); await Seconds(1);
        Check(Win != null, "and the page the original's");
    }
}
