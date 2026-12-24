using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Display measurement (res://tests/window_compare.tscn) of one window of the offline HUD in one or more modes side by side in
/// one session. Args after <c>--</c>:
/// <list type="bullet">
/// <item><c>--window inventory</c>: a name <see cref="HudScene"/>.PerfToggle opens (inventory, myinfo, skill, quest, worldmap, shop,
/// options, meratmarket, ...);</item>
/// <item><c>--setting NAME --modes A=value,B=value</c>: a static property of <see cref="Settings"/> the window reads at each open, and
/// the values that make its modes, each with a name for the table (<c>--setting OriginalInventory --modes native=false,classic=true</c>);
/// the first mode makes the session's first open. Without them the window is measured as it is, as the one mode "default";</item>
/// <item><c>--rounds 10</c> (0: only the first opens), <c>--heavy 3</c> (the rounds with the steps 2 to 5), <c>--size 1280x720</c>,
/// <c>--wheel 0.6,0.5</c> (where the wheel turns, in parts of the window), <c>--out FILE.json</c>;</item>
/// <item><c>--profile SECONDS</c>: no measurement; the first mode's window stays open and its list is scrolled for that long, for a
/// profiler that is attached from outside.</item>
/// </list>
/// Each round goes over the modes, the other way round every second time. After a change of the mode one open is not timed: what a
/// mode keeps between its opens is there again for the timed one, as for a player who stays in a mode. Timed are:
/// <list type="number">
/// <item>the open: from its key or call to the end of the frame's drawing on the render thread, for the first frame that shows all of
/// the settled window's pixels (found once per mode without timing, from screenshots with the window motion off; a window with an
/// opening motion of its own, as the world map, is timed to the first frame that shows it, with a note); the main thread's CPU time
/// of those frames and what is above as many idle frames; the CPU time of the pool's threads; the CPU time of all threads over the
/// open and the close;</item>
/// <item>the list scrolled by the wheel, one notch a frame, down and back;</item>
/// <item>the mouse over the window in 48 steps, one a frame (its tooltips and highlights);</item>
/// <item>the managed heap, the engine's memory and the nodes, open and closed;</item>
/// <item>the idle frames, open and closed: the main thread's CPU time and allocated bytes.</item>
/// </list>
/// The inventory gets its own content, 200 items in one tab of 240 cells, and three more steps: the scroll with no tooltip under the
/// mouse, an item dragged to another cell with the server's answer, and 20 items that arrive in one frame.
/// Writes every sample to the file, and a picture of each mode's window beside it (tools/windowcompare makes the table). Quits with 1
/// when a step did not happen.
/// </summary>
public partial class WindowCompareCheck : Node
{
    public override void _Ready()
    {
        var size = new Vector2I(1280, 720);
        if (WindowCompareDriver.Arg("--size")?.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new WindowCompareDriver { Name = "WindowCompareDriver" });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class WindowCompareDriver : Node
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    const int Cells = 240, Filled = 200, FirstFilled = 20, Arriving = 20, SettleFrames = 16, SettleMs = 600, Pictures = 14;

    // items of one tab, each with a picture of its own, in the KMS and the GMS2 data
    static readonly int[] Ids =
    {
        20000476, 20000679, 20000910, 20000998, 20001102, 20001290, 20001310, 20300002, 20300010, 20300017, 20300027, 20300034,
        20300041, 20300054, 20300061, 20300074, 20300083, 20300089, 20300095, 20300106, 20300127, 20300135, 20300142, 20300150,
        20300156, 20300162, 20300183, 20300189, 20300195, 20300202, 20300208, 20300214, 20300227, 20300245, 20300255, 20300262,
        20300274, 20300299, 20300308, 20300314, 20300327, 20300418, 20300464, 20300483, 20300519, 20300532, 20300557, 20300601,
        20300612, 20300638, 20300649, 20300677, 20300696, 20300726, 20300813, 20300819, 20300825, 20300842, 20300852, 20300889,
        20300932, 20300938, 20300990, 20301004, 20301019, 20301054, 20301079, 20301114, 20301156, 20301175, 20301209, 20301221,
        20301303, 20301364, 20301387, 20301411, 20301452, 20301526, 20301656, 20301792, 20301857, 20301874, 20302004, 20302059,
        20302112, 20302194, 20302200, 20302314, 20302387, 20302435, 20302445, 20302551, 20302694, 20302814, 20302936, 20303093,
        20303167, 20400004, 20400011, 20600003, 20600009, 20800003, 20800009, 20800015, 20800022, 20800028, 20800034, 21100000,
        21100006, 22101001, 30000005, 30000013, 30000037, 30000052, 30000066, 30000090, 30000115, 30000140, 30000156, 30000188,
        30000222, 30000228, 30000234, 30000241, 30000254, 30000275, 30000322, 30000337, 30000398, 30000405, 30000420, 30000489,
        30000522, 30000543, 30000549, 30000588, 30000860, 30000899, 30000914, 30000934, 30001044, 30001067, 30001278, 30001293,
        31000005, 31000161, 31000194, 31000214, 31000414, 31000890, 31001152, 33000047, 33000053, 33000059, 33000095, 35200000,
        39000050, 59000001, 59100013, 59200004, 59200010, 59200017, 59200023, 59200030, 59200037, 59200043, 59200050, 59200058,
        59200064, 59200070, 59200077, 59200083, 59200089, 59200096, 59200102, 59200108, 59200115, 59200121, 59200127, 59200133,
        59200140, 59200146, 59200152, 59200159, 59200167, 59200173, 59200181, 59200188, 59200198, 59200205, 59200211, 59200217,
        59200224, 59200231, 59200239, 59200248, 59200254, 59200260, 59200274, 59200290, 59200306, 59200314, 59200321, 59200329,
        59200336, 59200345, 59200354, 59200364, 59300005, 59400005, 59400020, 59400044, 59400050, 59400056, 59400066, 59400072,
        59500003, 64000002, 64000008, 90000013
    };

    internal static string Arg(string name) => OS.GetCmdlineUserArgs().SkipWhile(a => a != name).Skip(1).FirstOrDefault();
    static int Int(string name, int or) => Arg(name) is { } v ? int.Parse(v, CultureInfo.InvariantCulture) : or;

    HudScene hud;
    ItemBook book;
    int tab, failures;
    string moveAsked;
    string window;
    bool bag;                       // the inventory: its own content and steps
    PropertyInfo setting;           // what the modes set; null: the window as it is
    object settingWas;
    readonly Dictionary<string, object> values = new();     // by mode
    readonly Dictionary<string, object> result = new();
    readonly List<Dictionary<string, object>> opens = new(), heavy = new();

    void Fail(string what) { failures++; GD.Print("window compare: FAIL " + what); }

    // ---- the clocks ----------------------------------------------------------------------------------------------

    [DllImport("libc")] static extern int clock_gettime(int id, [Out] long[] t);
    static readonly long[] ts = new long[2];
    /// <summary>The calling thread's CPU time in ms (CLOCK_THREAD_CPUTIME_ID).</summary>
    static double Cpu() => Clock(3);
    static double Clock(int id) { clock_gettime(id, ts); return ts[0] * 1e3 + ts[1] / 1e6; }
    static double Ms(long from, long to) => (to - from) * 1000.0 / Stopwatch.Frequency;

    /// <summary>The name and CPU time in ms of each of the process's other threads.</summary>
    static Dictionary<string, (string Name, double Ms)> Threads()
    {
        var all = new Dictionary<string, (string, double)>();
        string main = System.Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
        foreach (var d in Directory.GetDirectories("/proc/self/task"))
        {
            if (Path.GetFileName(d) == main) continue;
            try
            {
                all[Path.GetFileName(d)] = (File.ReadAllText(d + "/comm").Trim(),
                    long.Parse(File.ReadAllText(d + "/schedstat").Split(' ')[0], CultureInfo.InvariantCulture) / 1e6);
            }
            catch (IOException) { }     // the thread ended meanwhile
        }
        return all;
    }

    /// <summary>What the threads whose names begin with <paramref name="kind"/> worked between two looks, thread by thread: the past of one that
    /// ended in between (a pool worker does after a while without work) is not taken off the sum.</summary>
    static double Worked(Dictionary<string, (string Name, double Ms)> from, Dictionary<string, (string Name, double Ms)> to, string kind)
    {
        double sum = 0;
        foreach (var (id, t) in to)
            if (t.Name.StartsWith(kind, StringComparison.Ordinal)) sum += Math.Max(0, t.Ms - (from.TryGetValue(id, out var was) ? was.Ms : 0));
        return sum;
    }

    static double Load() => double.Parse(File.ReadAllText("/proc/loadavg").Split(' ')[0], CultureInfo.InvariantCulture);

    // one entry per frame, at its start on the main thread; drawn: the render thread's time once that frame's drawing is over
    // (the call is queued behind the frame's draw)
    const int MaxFrames = 1 << 18;
    readonly long[] wall = new long[MaxFrames], drawn = new long[MaxFrames], bytes = new long[MaxFrames];
    readonly double[] cpu = new double[MaxFrames];
    int frame = -1;
    int drawnFrames;
    Callable onDrawn;

    void FrameStart()
    {
        if (frame + 1 >= MaxFrames) return;
        if (frame >= 0) RenderingServer.CallOnRenderThread(onDrawn);
        frame++;
        wall[frame] = Stopwatch.GetTimestamp();
        cpu[frame] = Cpu();
        bytes[frame] = GC.GetAllocatedBytesForCurrentThread();
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    /// <summary>Until the window's motion and what follows an open or a close is over: a time, and some frames on a slow display.</summary>
    async Task Settle()
    {
        long from = Stopwatch.GetTimestamp();
        for (int i = 0; i < SettleFrames || Ms(from, Stopwatch.GetTimestamp()) < SettleMs; i++) await Frames(1);
    }

    static double Median(IEnumerable<double> v) { var s = v.OrderBy(x => x).ToArray(); return s.Length == 0 ? 0 : s[s.Length / 2]; }

    /// <summary>The frames from <paramref name="from"/> to <paramref name="to"/> (exclusive): the worst and the median.</summary>
    Dictionary<string, object> Span(int from, int to)
    {
        var w = new List<double>(); var c = new List<double>(); var b = new List<double>();
        for (int i = from; i < to; i++) { w.Add(Ms(wall[i], wall[i + 1])); c.Add(cpu[i + 1] - cpu[i]); b.Add(bytes[i + 1] - bytes[i]); }
        return new() { ["frames"] = to - from, ["wall_worst"] = w.Max(), ["wall_median"] = Median(w), ["cpu_worst"] = c.Max(), ["cpu_median"] = Median(c),
            ["cpu_sum"] = c.Sum(), ["bytes_median"] = Median(b), ["load"] = Load() };
    }

    // ---- the HUD -------------------------------------------------------------------------------------------------

    object Get(string name) => typeof(HudScene).GetField(name, Any)?.GetValue(hud);
    readonly List<UiController> shown = new();     // the dialogs the open made

    /// <summary>The movie node of the window: the first dialog the open made that has a size.</summary>
    MovieDialog Dialog()
    {
        static MovieDialog Find(Node n, UiController c)
        {
            if (n is MovieDialog m) return m.Host?.Controller == c ? m : null;
            foreach (var x in n.GetChildren()) if (Find(x, c) is { } f) return f;
            return null;
        }
        var main = shown.FirstOrDefault(c => Area(c).Size.X > 0);
        return main == null ? null : Find(GetTree().Root, main);
    }

    static Rect2 Area(UiController c)
    {
        var r = c.DialogBounds();
        return new Rect2((float)r.X, (float)r.Y, (float)r.Width, (float)r.Height);
    }

    /// <summary>The window in the viewport's pixels.</summary>
    Rect2 WindowRect()
    {
        if (Dialog() is not { } d) return default;
        return d.View.GetGlobalTransformWithCanvas() * Area(d.Host.Controller);
    }

    Vector2 At(double x, double y) { var r = WindowRect(); return r.Position + r.Size * new Vector2((float)x, (float)y); }

    void SetMode(string mode) => setting?.SetValue(null, values[mode]);

    /// <summary>The modes' names of <c>--setting</c> and <c>--modes</c>, their values into <see cref="values"/>.</summary>
    string[] Modes()
    {
        if (Arg("--setting") is not { } name)
            return Arg("--modes") == null ? new[] { "default" } : throw new ArgumentException("--modes needs --setting NAME, a static property of Settings");
        setting = typeof(Settings).GetProperty(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        if (setting?.CanWrite != true) throw new ArgumentException($"--setting {name}: Settings has no such property that can be set");
        settingWas = setting.GetValue(null);
        foreach (var m in (Arg("--modes") ?? throw new ArgumentException("--setting needs --modes A=value,B=value")).Split(','))
        {
            if (m.Split('=') is not [var mode, var value]) throw new ArgumentException($"--modes {m}: NAME=value");
            values.Add(mode, setting.PropertyType.IsEnum ? Enum.Parse(setting.PropertyType, value, true)
                : Convert.ChangeType(value, setting.PropertyType, CultureInfo.InvariantCulture));
        }
        return values.Keys.ToArray();
    }

    static void KeyEvent(Key k, bool down) => Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = down });

    Vector2 mouse;
    void Mouse(Vector2 at, MouseButtonMask held = 0)
    {
        Input.WarpMouse(at);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at, Relative = at - mouse, ButtonMask = held });
        mouse = at;
    }
    void Button(MouseButton b, bool down) =>
        Input.ParseInputEvent(new InputEventMouseButton { Position = mouse, GlobalPosition = mouse, ButtonIndex = b, Pressed = down,
            ButtonMask = down && b == MouseButton.Left ? MouseButtonMask.Left : 0 });

    /// <summary>Opens or closes the window in this frame's start, by its key (the inventory) or the call its button makes, and gives
    /// the call's CPU time; an open's dialogs are there when it returns.</summary>
    double Toggle(bool open)
    {
        var before = open ? MovieDialog.Live.ToArray() : null;
        double c = Cpu();
        if (bag) { KeyEvent(Godot.Key.I, true); Input.FlushBufferedEvents(); }
        else typeof(HudScene).GetMethod("PerfToggle", Any)!.Invoke(hud, new object[] { window, open });
        c = Cpu() - c;
        if (bag) KeyEvent(Godot.Key.I, false);
        if (open) { shown.Clear(); shown.AddRange(MovieDialog.Live.Where(x => !before.Contains(x) && !x.AlwaysOn)); }
        return c;
    }

    async Task Close()
    {
        if (shown.Any(c => !c.IsClosed)) Toggle(false);
        for (int i = 0; i < 1200; i++)
        {
            await Frames(1);
            if (!shown.Any(MovieDialog.Live.Contains) && SpreadFree.Pending == 0) { shown.Clear(); await Settle(); return; }
        }
        Fail("the window was not closed and freed in 1200 frames");
    }

    /// <summary>A bag cell's middle in the viewport's pixels: the cells are 60 units wide and 63 apart, six in a row, from
    /// 161, 100 of the dialog.</summary>
    Vector2 Cell(int shown)
    {
        var d = Dialog();
        var m = ((AsDisplayObject)d.Host.Entity).Matrix;
        double x = 161 + 30 + 63 * (shown % 6), y = 100 + 30 + 63 * (shown / 6);
        return d.View.GetGlobalTransformWithCanvas() * new Vector2((float)(m.Tx + m.A * x), (float)(m.Ty + m.D * y));
    }

    // ---- the window's pixels --------------------------------------------------------------------------------------

    async Task<byte[]> Shot()
    {
        await ToSignal(RenderingServer.Singleton, RenderingServerInstance.SignalName.FramePostDraw);
        using var img = GetViewport().GetTexture().GetImage();
        img.Convert(Image.Format.Rgb8);
        return img.GetData();
    }

    static bool Near(byte[] a, byte[] b, int p, int d) =>
        Math.Abs(a[p] - b[p]) <= d && Math.Abs(a[p + 1] - b[p + 1]) <= d && Math.Abs(a[p + 2] - b[p + 2]) <= d;

    /// <summary>The first frame after the key whose picture has the settled window's pixels (0: the frame of the open's
    /// call), with the window motion off. Not timed.</summary>
    async Task<int> ReadyFrame(string mode)
    {
        var motion = typeof(Settings).GetField("windowAnimation", BindingFlags.Static | BindingFlags.NonPublic)!;
        object was = Settings.WindowAnimation;
        motion.SetValue(null, WindowAnimationMode.Instant);
        try
        {
            await Frames(1);
            var closed = await Shot();
            await Frames(1);
            Toggle(true);
            var shots = new List<byte[]>();
            for (int i = 0; i < Pictures; i++) shots.Add(await Shot());
            await Settle();
            var a = await Shot();
            await Frames(20);
            var b = await Shot();
            await Frames(20);
            var c = await Shot();
            if (Arg("--out") is { } path)
            {
                using var img = GetViewport().GetTexture().GetImage();
                img.SavePng(path.Replace(".json", "") + "-" + mode + ".png");
            }
            var (from, to) = (WindowRect().Position, WindowRect().End);
            int width = (int)GetViewport().GetVisibleRect().Size.X, height = a.Length / 3 / width;
            var mask = new List<int>();
            for (int y = Math.Max(0, (int)from.Y); y < Math.Min(height, to.Y); y++)
                for (int x = Math.Max(0, (int)from.X); x < Math.Min(width, to.X); x++)
                {
                    int p = (y * width + x) * 3;
                    if (Near(a, b, p, 4) && Near(a, c, p, 4) && !Near(a, closed, p, 40)) mask.Add(p);
                }
            if (mask.Count < 5000) { Fail($"{mode}: the open changed only {mask.Count} still pixels in the window's area"); return 0; }
            var same = shots.Select(s => mask.Count(p => Near(s, a, p, 12)) / (double)mask.Count).ToArray();
            int ready = Array.FindIndex(same, s => s >= 0.995);
            GD.Print($"window compare: {mode}: the settled window ({mask.Count} pixels) by picture: {string.Join(" ", same.Take(Math.Max(ready, 0) + 3).Select(s => s.ToString("0.000", CultureInfo.InvariantCulture)))}");
            // the first picture can be the frame before the open's: the closed screen
            int first = Math.Max(0, Array.FindIndex(shots.ToArray(), s => mask.Count(p => Near(s, closed, p, 12)) < mask.Count / 2));
            if (ready < 0)
            {
                GD.Print($"window compare: {mode}: NOTE: the window has an opening motion of its own; its opens are timed to the first frame that shows it");
                return 0;
            }
            return ready - first;
        }
        finally { motion.SetValue(null, was); }
    }

    // ---- the steps ------------------------------------------------------------------------------------------------

    readonly Dictionary<string, int> readyFrames = new();
    readonly List<Action> untold = new();

    async Task<Dictionary<string, object>> TimedOpen(string mode, string kind)
    {
        await Frames(20);
        var idle0 = Threads(); int i0 = frame; double all0 = Clock(2);
        await Frames(30);
        var idle1 = Threads(); int i1 = frame; all0 = Clock(2) - all0;
        double idleWall = Ms(wall[i0], wall[i1]), idleMain = Median(Enumerable.Range(i0, i1 - i0).Select(i => cpu[i + 1] - cpu[i]));
        int decodes = Decodes;
        await Frames(1);
        int n = frame;
        double load = Load();
        var t0 = Threads(); double c0 = Cpu(), p0 = Clock(2); long b0 = GC.GetAllocatedBytesForCurrentThread(); long key = Stopwatch.GetTimestamp();
        double call = Toggle(true);
        if (shown.Count == 0) { Fail($"{mode}: no window opened"); return null; }
        await Settle();
        if (bag && ((InventoryController)Get("inventory")).View.Tab != tab) Fail($"{mode}: the bag shows another tab");
        int late = Decodes;
        await Frames(5);
        var t1 = Threads(); double span = Ms(key, Stopwatch.GetTimestamp());
        double Above(string kind) => Math.Max(0, Worked(t0, t1, kind) - Worked(idle0, idle1, kind) * span / idleWall);
        var o = new Dictionary<string, object>
        {
            ["mode"] = mode, ["kind"] = kind, ["load"] = load, ["open_call_cpu_ms"] = call,
            ["main_cpu_5_frames_above_idle_ms"] = cpu[n + 5] - c0 - idleMain * 5,
            ["pool_cpu_ms"] = Above(".NET TP"), ["jit_cpu_ms"] = Above(".NET Tiered"),
            ["idle_frame_ms"] = idleWall / (i1 - i0), ["idle_frame_cpu_ms"] = idleMain,
            ["images_decoded"] = late - decodes,
        };
        // the first opens are timed before their mode's ready frame is known
        void Shown()
        {
            int ready = readyFrames[mode];
            double main = cpu[n + ready + 1] - c0;
            o["ready_frame"] = ready;
            o["open_to_drawn_ms"] = Ms(key, drawn[n + ready]);
            o["main_cpu_ms"] = main;
            o["main_cpu_above_idle_ms"] = main - idleMain * (ready + 1);
            o["alloc_mb"] = (bytes[n + ready + 1] - b0) / 1e6;
        }
        if (readyFrames.ContainsKey(mode)) Shown(); else untold.Add(Shown);

        // the open and the close together, all threads (the drawing too): work that a mode only moves off the main thread or
        // to a later frame is in these
        await Close();
        o["cycle_all_cpu_above_idle_ms"] = Clock(2) - p0 - all0 / (i1 - i0) * (frame - n);
        o["cycle_main_cpu_above_idle_ms"] = cpu[frame] - c0 - idleMain * (frame - n);
        o["cycle_alloc_mb"] = (GC.GetAllocatedBytesForCurrentThread() - b0) / 1e6;
        o["cycle_worst_frame_cpu_ms"] = Enumerable.Range(n, frame - n).Max(i => cpu[i + 1] - cpu[i]);
        return o;
    }

    int Decodes => (int)typeof(UiAssets).GetField("ImageDecodes", Any)!.GetValue(Get("assets"))!;

    async Task Heavy(string mode)
    {
        var r = new Dictionary<string, object> { ["mode"] = mode };
        heavy.Add(r);
        await Frames(1);
        r["memory_closed"] = await Memory();
        r["idle_closed"] = await Idle();
        await Frames(1);
        Toggle(true);
        if (shown.Count == 0) { Fail($"{mode}: no window opened"); return; }
        await Settle();
        r["memory_open"] = await Memory();
        r["idle_open"] = await Idle();

        if (bag)
        {
            // the mouse on the items, whose tooltip follows the item under it, then between two columns, where none opens
            await Scroll(r, mode, "scroll", Cell(20));
            await Scroll(r, mode, "scroll_no_tooltip", (Cell(20) + Cell(21)) / 2);
        }
        else await Scroll(r, mode, "scroll", WheelAt());

        // the mouse over the window, eight steps in each of six rows
        int h0 = frame;
        for (int i = 0; i < 48; i++) { Mouse(At((i % 8 + 0.5) / 8, (i / 8 + 0.5) / 6)); await Frames(1); }
        r["hover"] = Span(h0, frame);
        Mouse(new Vector2(3, 3));
        await Frames(10);
        if (bag) await BagSteps(r, mode);
        await Close();
    }

    Vector2 WheelAt() => Arg("--wheel")?.Split(',') is [var x, var y]
        ? At(double.Parse(x, CultureInfo.InvariantCulture), double.Parse(y, CultureInfo.InvariantCulture)) : At(0.6, 0.5);

    async Task Wheel(MouseButton b)
    {
        for (int i = 0; i < 36; i++) { Button(b, true); Button(b, false); await Frames(1); }
    }

    /// <summary>The wheel's 36 notches down and back up at <paramref name="at"/>. A window whose picture stays the same has no list
    /// there: its rows are left out (the inventory's must scroll).</summary>
    async Task Scroll(Dictionary<string, object> r, string mode, string name, Vector2 at)
    {
        Mouse(new Vector2(3, 3));
        await Frames(10);
        var (top, area) = (await Shot(), WindowRect());
        Mouse(at);
        await Frames(10);
        int from = frame;
        await Wheel(MouseButton.WheelDown);
        var down = Span(from, frame);
        await Frames(10);
        var end = await Shot();
        int differ = 0, inside = 0, width = (int)GetViewport().GetVisibleRect().Size.X;
        for (int p = 0; p < top.Length; p += 3)
        {
            if (!area.HasPoint(new Vector2(p / 3 % width, p / 3 / width))) continue;
            inside++;
            if (!Near(top, end, p, 24)) differ++;
        }
        await Frames(10);
        from = frame;
        await Wheel(MouseButton.WheelUp);
        var up = Span(from, frame);
        await Frames(10);
        if (differ < inside / 25)
        {
            if (bag) Fail($"{mode}: the wheel did not scroll the list ({name}, {differ} of {inside} pixels)");
            else GD.Print($"window compare: {mode}: nothing scrolls under the wheel ({differ} of {inside} pixels), no scroll rows (--wheel X,Y)");
            return;
        }
        r[name + "_down"] = down;
        r[name + "_up"] = up;
    }

    /// <summary>The inventory's own steps.</summary>
    async Task BagSteps(Dictionary<string, object> r, string mode)
    {
        // the first item dragged to the first cell, and the server's answer
        var item = book.All.First(i => i.InventorySlot == FirstFilled);
        moveAsked = null;
        Mouse(Cell(FirstFilled));
        await Frames(5);
        int m0 = frame;
        Button(MouseButton.Left, true);
        await Frames(1);
        for (int i = 1; i <= 10; i++) { Mouse(Cell(FirstFilled).Lerp(Cell(0), i / 10f), MouseButtonMask.Left); await Frames(1); }
        Button(MouseButton.Left, false);
        await Frames(2);
        book.Apply(new ItemMessage.Move(item.Uid, 0, 0, FirstFilled));
        await Frames(4);
        r["move"] = Span(m0, frame);
        if (moveAsked != $"{item.Uid} 0") Fail($"{mode}: the drag asked for \"{moveAsked}\", not for {item.Uid} to cell 0");
        Mouse(new Vector2(3, 3));
        await Frames(20);
        book.Apply(new ItemMessage.Move(item.Uid, FirstFilled, 0, 0));
        await Frames(20);

        // items that arrive in one frame, in cells that show
        await Frames(1);
        int a0 = frame;
        for (int i = 0; i < Arriving; i++) book.Apply(new ItemMessage.Add(Item(Filled + i, i)));
        await Frames(6);
        r["receive_20"] = Span(a0, frame);
        await Frames(20);
        for (int i = 0; i < Arriving; i++) book.Apply(new ItemMessage.Remove(Item(Filled + i, i).Uid));
        await Frames(5);
    }

    async Task<Dictionary<string, object>> Idle()
    {
        await Frames(5);
        int i0 = frame;
        await Frames(60);
        return Span(i0, frame);
    }

    async Task<Dictionary<string, object>> Memory()
    {
        for (int i = 0; i < 2; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); await Frames(3); }
        static double M(Performance.Monitor m) => Performance.GetMonitor(m);
        return new()
        {
            ["heap_mb"] = GC.GetTotalMemory(true) / 1e6, ["engine_mb"] = M(Performance.Monitor.MemoryStatic) / 1e6,
            ["video_mb"] = M(Performance.Monitor.RenderVideoMemUsed) / 1e6, ["nodes"] = M(Performance.Monitor.ObjectNodeCount),
            ["orphans"] = M(Performance.Monitor.ObjectOrphanNodeCount), ["objects"] = M(Performance.Monitor.ObjectCount),
        };
    }

    static EquipItem Item(int index, int cell) => new()
    {
        Id = Ids[index], Uid = 900001 + index, InventorySlot = (short)cell, Amount = 1 + index * 7 % 90, Rarity = 1 + index % 6,
    };

    async Task Run()
    {
        for (int i = 0; i < 900 && (hud = GetTree().CurrentScene as HudScene) == null; i++) await Frames(1);
        if (hud == null) { Fail("no HUD"); return; }
        onDrawn = Callable.From(() => drawn[drawnFrames++] = Stopwatch.GetTimestamp());
        GetTree().ProcessFrame += FrameStart;
        await Frames(240);
        window = Arg("--window") ?? "inventory";
        bag = window == "inventory";
        var modes = Modes();
        int rounds = Int("--rounds", 10), heavies = Int("--heavy", 3);
        if (bag) FillBag();
        Mouse(new Vector2(3, 3));

        if (Int("--profile", 0) is > 0 and var seconds)
        {
            SetMode(modes[0]);
            Toggle(true);
            await Settle();
            Mouse(bag ? Cell(20) : WheelAt());
            await Frames(10);
            GD.Print("window compare: profile starts");
            for (long from = Stopwatch.GetTimestamp(); Ms(from, Stopwatch.GetTimestamp()) < seconds * 1000.0;)
            {
                await Wheel(MouseButton.WheelDown);
                await Wheel(MouseButton.WheelUp);
            }
            GD.Print("window compare: profile ends");
            await Close();
            return;
        }

        for (int m = 0; m < modes.Length; m++)
        {
            SetMode(modes[m]);
            opens.Add(await TimedOpen(modes[m], m == 0 ? "first" : "first of mode"));
        }
        foreach (var mode in modes)
        {
            SetMode(mode);
            Toggle(true); await Settle(); nodes[mode] = Tree(); await Close();
            readyFrames[mode] = await ReadyFrame(mode);
            await Close();
        }
        // two modes with one node tree are most likely one mode: a setting that nothing reads
        if (modes.Length > 1 && nodes.Values.Distinct().Count() == 1)
            GD.Print($"window compare: NOTE: every mode opened the same nodes; does the window read {setting.Name}?");
        foreach (var a in untold) a();
        for (int r = 0; r < rounds; r++)
            foreach (var mode in r % 2 == 0 ? modes : modes.Reverse())
            {
                SetMode(mode);
                Toggle(true); await Settle(); nodes[mode] = Tree(); await Close();
                opens.Add(await TimedOpen(mode, "repeat"));
                if (r < heavies) await Heavy(mode);
            }
        GetTree().ProcessFrame -= FrameStart;
        result["first_mode"] = modes[0];
        result["size"] = GetWindow().Size.ToString();
        result["window"] = window;
        if (bag) result["items"] = Filled;
        result["ready_frames"] = readyFrames;
        result["opens"] = opens;
        result["heavy"] = heavy;
    }

    readonly Dictionary<string, string> nodes = new();

    /// <summary>The window's nodes: how many of each type.</summary>
    string Tree()
    {
        var n = new SortedDictionary<string, int>(StringComparer.Ordinal);
        void Walk(Node x) { n[x.GetType().Name] = n.GetValueOrDefault(x.GetType().Name) + 1; foreach (var c in x.GetChildren()) Walk(c); }
        if (Dialog() is { } d) Walk(d);
        return string.Join(" ", n.Select(x => x.Key + ":" + x.Value));
    }

    /// <summary>The inventory's content: one tab, all its cells there, the first ones free.</summary>
    void FillBag()
    {
        typeof(HudScene).GetMethod("OfflineInventory", Any)!.Invoke(hud, null);
        book = (ItemBook)Get("offlineBook");
        var view = (InventoryView)Get("offlineInventory");
        view.RequestMove = (uid, slot) => moveAsked = $"{uid} {slot}";
        tab = book.TabOf(Ids[0]);
        if (Ids.Any(i => book.TabOf(i) != tab)) Fail("the items are not of one tab");
        for (int t = 0; t < ItemBook.Tabs; t++) book.Apply(new ItemMessage.Reset(t));
        book.Apply(new ItemMessage.ExpandCount(tab, Cells - book.BaseSlots(tab)));
        book.Apply(new ItemMessage.LoadTab(tab, Enumerable.Range(0, Filled).Select(i => Item(i, FirstFilled + i)).ToArray()));
        if (book.All.Count != Filled) Fail($"the bag holds {book.All.Count} items");
        view.SelectTab(tab);
    }

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception e) { Fail(e.ToString()); }
        setting?.SetValue(null, settingWas);
        result["failures"] = failures;
        if (Arg("--out") is { } file) File.WriteAllText(file, JsonSerializer.Serialize(result));
        GD.Print(failures == 0 ? "window compare: OK" : $"window compare: {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }
}
