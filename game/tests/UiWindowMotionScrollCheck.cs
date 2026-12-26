using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Ui;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Windowed/headless scene check (res://tests/ui_window_motion_scroll.tscn) covering window drag clamping &amp; edge
/// snapping, window animation speed presets &amp; stopTweens close-tween cancellation, uniform UI scroll speed &amp; faster
/// held scrollbar arrows, the options' Interface and Windows tab controls, and UI open cost timing on the offline HUD.
/// Args after `--`: `--ui-shots DIR` saves PNG screenshots; `--res WxH` sets window size (default 1280x720).
/// </summary>
public partial class UiWindowMotionScrollCheck : Node
{
    public override void _Ready()
    {
        Settings.OriginalInventory = true;   // the steps below read the bag movie's own parts
        int w = 1280, h = 720;
        string shots = null;
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--ui-shots") shots = args[i + 1];
            else if (args[i] == "--res")
            {
                var parts = args[i + 1].Split('x', 'X');
                if (parts.Length == 2 && int.TryParse(parts[0], out int pw) && int.TryParse(parts[1], out int ph))
                {
                    w = pw;
                    h = ph;
                }
            }
        }
        GetTree().Root.Size = new Vector2I(w, h);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new UiWindowMotionScrollDriver(shots, w, h));
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class UiWindowMotionScrollDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly string shotDir;
    readonly int resW, resH;
    readonly List<string> failures = new();
    bool started;

    public UiWindowMotionScrollDriver() { }

    public UiWindowMotionScrollDriver(string shotDir, int resW, int resH)
    {
        this.shotDir = shotDir;
        this.resW = resW;
        this.resH = resH;
    }

    public override void _Process(double delta)
    {
        if (started) return;
        if (GetTree().CurrentScene is not HudScene hud) return;
        started = true;
        _ = Run(hud);
    }

    async Task Frames(int n)
    {
        for (int i = 0; i < n; i++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    async Task Shot(string name)
    {
        if (string.IsNullOrEmpty(shotDir) || DisplayServer.GetName() == "headless") return;
        Directory.CreateDirectory(shotDir);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var img = GetViewport().GetTexture().GetImage();
        var path = Path.Combine(shotDir, name + ".png");
        img.SavePng(path);
        GD.Print($"ui-check: shot {path} ({img.GetWidth()}x{img.GetHeight()})");
    }

    void Fail(string msg)
    {
        failures.Add(msg);
        GD.Print("ui-check: FAIL " + msg);
    }

    static object GetField(object o, string name) => o?.GetType().GetField(name, Private)?.GetValue(o);

    static object Invoke(object o, string name, params object[] args)
    {
        var m = o?.GetType().GetMethod(name, Private | BindingFlags.Public);
        return m?.Invoke(o, args);
    }

    static object Slot(AsObject entity, string local)
    {
        if (entity?.Class?.InstanceTraits == null) return null;
        foreach (var b in entity.Class.InstanceTraits.All)
            if (b.Local == local && b.Kind == BindingKind.Slot)
                return entity.Class.Runtime.GetProperty(entity, new Name(local, new[] { b.Ns }));
        return null;
    }

    static (double X, double Y) Pos(UiHost h) => (Rt.ToNumber(h.Get(h.Entity, "x")), Rt.ToNumber(h.Get(h.Entity, "y")));

    static float PanelWidth(UiHost h) =>
        h.Get(h.Entity, "m_panel") is AsObject p
            ? (float)Math.Ceiling(Rt.ToNumber(h.Get(p, "width")))
            : (float)Math.Ceiling(Rt.ToNumber(h.Get(h.Entity, "width")));

    static void DragBarBy(MovieDialog m, double dx, double dy)
    {
        var bar = m.Host.Child("m_dragBar") as AsDisplayObject;
        if (bar == null) return;
        var b = bar.GetBounds(null);
        double sx = b.X + b.W * 0.5, sy = b.Y + b.H * 0.5;
        m.Player.MouseMove(sx, sy);
        m.Player.MouseButton(true);
        m.Player.MouseMove(sx + dx, sy + dy);
        m.Player.Tick();
        m.Player.MouseButton(false);
    }

    async Task Run(HudScene hud)
    {
        try
        {
            await Frames(15);

            // ---- 1. UI Open Cost (first open in session + 5 repeat opens) ----
            await MeasureOpenCost(hud, "inventory", () => Invoke(hud, "OpenInventory"), () => (MovieDialog)GetField(hud, "inventoryMovie"));
            await MeasureOpenCost(hud, "quest", () => Invoke(hud, "OpenQuestLog", 0), () => (MovieDialog)GetField(hud, "questLog"));

            // ---- 2. P6: Drag clamp & optional edge snapping ----
            Settings.WindowEdgeSnap = false;
            Settings.WindowAnimation = WindowAnimationMode.Instant;
            Invoke(hud, "OpenInventory");
            await Frames(3);
            var inv = (MovieDialog)GetField(hud, "inventoryMovie");
            if (inv == null || !inv.Loaded) { Fail("P6: inventory failed to open"); }
            else
            {
                double sw = inv.Player.StageW;
                double sh = inv.Player.StageH;
                float pw = PanelWidth(inv.Host);

                // Drag past left edge -> clamped at 0
                DragBarBy(inv, -2500, 0);
                await Frames(2);
                var left = Pos(inv.Host);
                if (left.X < -0.5 || left.X > 0.5) Fail($"P6 left drag clamp expected ~0, got {left.X:F1}");
                await Shot("p6_drag_left");

                // Drag past right edge -> right edge & close button stay inside stageW
                DragBarBy(inv, 3500, 0);
                await Frames(2);
                var right = Pos(inv.Host);
                if (right.X + pw > sw + 0.5) Fail($"P6 right drag clamp overflowed: x={right.X:F1} w={pw:F1} stageW={sw:F1}");
                await Shot("p6_drag_right");

                // Drag past bottom edge -> title bar stays inside stageH
                DragBarBy(inv, 0, 3000);
                await Frames(2);
                var bot = Pos(inv.Host);
                if (bot.Y > sh - 35.0) Fail($"P6 bottom drag clamp too low: y={bot.Y:F1} stageH={sh:F1}");

                // Optional edge snap: on -> drags within 8 px of left edge snap to 0
                Settings.WindowEdgeSnap = true;
                var cur = Pos(inv.Host);
                DragBarBy(inv, 8.0 - cur.X, 120.0 - cur.Y);
                await Frames(2);
                var snapped = Pos(inv.Host);
                if (Math.Abs(snapped.X) > 0.5) Fail($"P6 edge snap expected x=0, got {snapped.X:F1}");
                Settings.WindowEdgeSnap = false;
                await Shot("p6_snapped_left");

                inv.Host.Controller.CloseAtOnce();
                await Frames(2);
            }

            // ---- 3. P12: Window animation presets & stopTweens fix ----
            Settings.WindowAnimation = WindowAnimationMode.Classic;
            Invoke(hud, "OpenQuestLog", 0);
            var qClassic = (MovieDialog)GetField(hud, "questLog");
            if (qClassic == null || !qClassic.Loaded) Fail("P12: quest log failed to open (Classic)");
            else
            {
                var t1 = Slot(qClassic.Host.Entity, "m_openTween");
                double d1 = Rt.IsNullish(t1) ? -1 : Rt.ToNumber(qClassic.Host.Get(t1, "duration"));
                if (Math.Abs(d1 - 160.0) > 0.1) Fail($"P12 Classic m_openTween.duration expected 160, got {d1}");
                await Frames(2);
                await Shot("p12_classic_mid");
                await Frames(20);
                qClassic.Host.Controller.Close();
                qClassic.Host.Controller.CloseAtOnce();
                if (!Rt.IsNullish(Slot(qClassic.Host.Entity, "m_closeTween"))) Fail("P12 stopTweens did not clear m_closeTween");
                await Frames(2);
            }

            Settings.WindowAnimation = WindowAnimationMode.Snappy;
            Invoke(hud, "OpenQuestLog", 0);
            var qSnappy = (MovieDialog)GetField(hud, "questLog");
            if (qSnappy == null || !qSnappy.Loaded) Fail("P12: quest log failed to open (Snappy)");
            else
            {
                var t1 = Slot(qSnappy.Host.Entity, "m_openTween");
                double d1 = Rt.IsNullish(t1) ? -1 : Rt.ToNumber(qSnappy.Host.Get(t1, "duration"));
                double offY = Rt.ToNumber(qSnappy.Host.Invoke(qSnappy.Host.Entity, "getStartOffsetY"));
                if (Math.Abs(d1 - 80.0) > 0.1) Fail($"P12 Snappy m_openTween.duration expected 80, got {d1}");
                if (Math.Abs(offY - 12.0) > 0.1) Fail($"P12 Snappy m_startOffsetY expected 12, got {offY}");
                await Frames(2);
                await Shot("p12_snappy_mid");
                await Frames(12);
                qSnappy.Host.Controller.CloseAtOnce();
                await Frames(2);
            }

            Settings.WindowAnimation = WindowAnimationMode.Instant;
            Invoke(hud, "OpenQuestLog", 0);
            var qInstant = (MovieDialog)GetField(hud, "questLog");
            if (qInstant == null || !qInstant.Loaded) Fail("P12: quest log failed to open (Instant)");
            else
            {
                if (!Rt.IsNullish(Slot(qInstant.Host.Entity, "m_openTween"))) Fail("P12 Instant created m_openTween");
                double alpha = Rt.ToNumber(qInstant.Host.Get(qInstant.Host.Entity, "alpha"));
                if (Math.Abs(alpha - 1.0) > 0.01) Fail($"P12 Instant alpha expected 1, got {alpha}");
                await Frames(1);
                await Shot("p12_instant_frame0");
                qInstant.Host.Controller.Close();
                if (!qInstant.Host.Controller.IsClosed) Fail("P12 Instant Close was not synchronous");
                await Frames(2);
            }
            Settings.WindowAnimation = WindowAnimationMode.Classic;

            // ---- 3b. Reduce UI motion: Classic chosen, but windows open and close at their end state ----
            Settings.ReduceUiMotion = true;
            Invoke(hud, "OpenQuestLog", 0);
            var qReduce = (MovieDialog)GetField(hud, "questLog");
            if (qReduce == null || !qReduce.Loaded) Fail("Reduce UI motion: quest log failed to open");
            else
            {
                if (!Rt.IsNullish(Slot(qReduce.Host.Entity, "m_openTween"))) Fail("Reduce UI motion created m_openTween under Classic");
                double alpha = Rt.ToNumber(qReduce.Host.Get(qReduce.Host.Entity, "alpha"));
                if (Math.Abs(alpha - 1.0) > 0.01) Fail($"Reduce UI motion alpha expected 1, got {alpha}");
                await Frames(1);
                await Shot("reduce_motion_frame0");
                qReduce.Host.Controller.Close();
                if (!qReduce.Host.Controller.IsClosed) Fail("Reduce UI motion Close was not synchronous");
                await Frames(2);
            }
            Settings.ReduceUiMotion = false;
            Invoke(hud, "OpenQuestLog", 0);
            var qBack = (MovieDialog)GetField(hud, "questLog");
            if (qBack == null || !qBack.Loaded) Fail("Reduce UI motion off: quest log failed to open");
            else
            {
                var tb = Slot(qBack.Host.Entity, "m_openTween");
                double db = Rt.IsNullish(tb) ? -1 : Rt.ToNumber(qBack.Host.Get(tb, "duration"));
                if (Math.Abs(db - 160.0) > 0.1) Fail($"Reduce UI motion off: Classic m_openTween.duration expected 160, got {db}");
                await Frames(20);
                qBack.Host.Controller.CloseAtOnce();
                await Frames(2);
            }

            // ---- 4. P11: Uniform UI scroll speed & faster held scrollbar arrows ----
            Settings.WindowAnimation = WindowAnimationMode.Instant;
            Invoke(hud, "OpenInventory");
            await Frames(3);
            var invScroll = (MovieDialog)GetField(hud, "inventoryMovie");
            if (invScroll == null || !invScroll.Loaded) Fail("P11: inventory failed to open");
            else
            {
                var scroll = invScroll.Host.Child("m_scroll") as AsDisplayObject;
                if (scroll == null) Fail("P11: m_scroll missing");
                else
                {
                    invScroll.Host.Invoke(scroll, "setScrollProperties", 8.0, 0.0, 25.0);
                    invScroll.Host.Set(scroll, "enabled", true);
                    invScroll.Host.Set(scroll, "position", 0.0);
                    invScroll.Player.Tick();

                    // Convert ScrollBar stage center into viewport coordinates for real As3View._UnhandledInput dispatch.
                    var sb = scroll.GetBounds(null);
                    float scale = UiScale.For(new Vector2(resW, resH));
                    var vpPos = UiScale.MovieOrigin + new Vector2((float)(sb.X + sb.W * 0.5), (float)(sb.Y + sb.H * 0.5)) * scale;

                    Settings.UiScrollSpeed = 1;
                    using (var ev1 = new InputEventMouseButton { ButtonIndex = MouseButton.WheelDown, Pressed = true, Position = vpPos })
                        invScroll.View._UnhandledInput(ev1);
                    double p1 = Rt.ToNumber(invScroll.Host.Get(scroll, "position"));
                    if (Math.Abs(p1 - 1.0) > 0.01) Fail($"P11 step=1 expected pos=1, got {p1}");
                    await Frames(2);
                    await Shot("p11_scroll_step1");

                    Settings.UiScrollSpeed = 5;
                    using (var ev5 = new InputEventMouseButton { ButtonIndex = MouseButton.WheelDown, Pressed = true, Position = vpPos })
                        invScroll.View._UnhandledInput(ev5);
                    double p5 = Rt.ToNumber(invScroll.Host.Get(scroll, "position"));
                    if (Math.Abs(p5 - 6.0) > 0.01) Fail($"P11 step=5 expected pos=6, got {p5}");
                    await Frames(2);
                    await Shot("p11_scroll_step5");

                    // Held downArrow auto-repeat: Classic (1) keeps retail 500/200, faster (> 1) uses 300/60, back to 1 restores 500/200
                    var downArrow = invScroll.Host.Get(scroll, "downArrow") as AsDisplayObject;
                    if (downArrow == null) Fail("P11: downArrow missing");
                    else
                    {
                        var ab = downArrow.GetBounds(null);
                        invScroll.Player.MouseMove(ab.X + ab.W * 0.5, ab.Y + ab.H * 0.5);

                        Settings.UiScrollSpeed = 1;
                        invScroll.Player.MouseButton(true);
                        double cDelay = Rt.ToNumber(invScroll.Host.Get(downArrow, "repeatDelay"));
                        double cInterval = Rt.ToNumber(invScroll.Host.Get(downArrow, "repeatInterval"));
                        if (Math.Abs(cDelay - 500.0) > 0.1 || Math.Abs(cInterval - 200.0) > 0.1)
                            Fail($"P11 Classic arrow repeat expected 500/200, got {cDelay}/{cInterval}");
                        invScroll.Player.MouseButton(false);

                        Settings.UiScrollSpeed = 5;
                        invScroll.Player.MouseButton(true);
                        double delay = Rt.ToNumber(invScroll.Host.Get(downArrow, "repeatDelay"));
                        double interval = Rt.ToNumber(invScroll.Host.Get(downArrow, "repeatInterval"));
                        if (Math.Abs(delay - 300.0) > 0.1 || Math.Abs(interval - 60.0) > 0.1)
                            Fail($"P11 fast arrow repeat expected 300/60, got {delay}/{interval}");
                        for (int i = 0; i < 40; i++) invScroll.Player.Tick();
                        invScroll.Player.MouseButton(false);
                        double pHeld = Rt.ToNumber(invScroll.Host.Get(scroll, "position"));
                        if (pHeld < 12.0) Fail($"P11 held downArrow expected >= 12, got {pHeld}");

                        Settings.UiScrollSpeed = 1;
                        invScroll.Player.MouseButton(true);
                        double rDelay = Rt.ToNumber(invScroll.Host.Get(downArrow, "repeatDelay"));
                        double rInterval = Rt.ToNumber(invScroll.Host.Get(downArrow, "repeatInterval"));
                        if (Math.Abs(rDelay - 500.0) > 0.1 || Math.Abs(rInterval - 200.0) > 0.1)
                            Fail($"P11 Classic restore arrow repeat expected 500/200, got {rDelay}/{rInterval}");
                        invScroll.Player.MouseButton(false);
                    }
                    Settings.UiScrollSpeed = 1;
                }
                invScroll.Host.Controller.CloseAtOnce();
                await Frames(2);
            }

            // ---- 5. Options visual check: Game -> Interface has the banner option, Game -> Windows (our entry) the window ones ----
            Settings.WindowAnimation = WindowAnimationMode.Classic;
            Settings.OriginalInventory = true;      // the steps read the original window's own objects
            Invoke(hud, "OpenGameOption", 0);
            await Frames(16);
            var optDialog = GetField(hud, "optionDialog") as GameOptionDialog;
            var optMovie = (MovieDialog)hud.GetType().GetProperty("optionMovie", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(hud);
            if (optMovie == null || !optMovie.Loaded || optDialog == null) Fail("Options: GameOptionDialog failed to open");
            else
            {
                // Open Game (option 0) -> Interface (category 1).
                optMovie.Host.Set(optMovie.Host.Get(optMovie.Host.Entity, "m_option"), "selectedIndex", 0);
                optMovie.Host.Invoke(optMovie.Host.Entity, "onOption", (object)null);
                var catBar = optMovie.Host.Get(optMovie.Host.Entity, "m_category");
                optMovie.Host.Set(catBar, "selectedIndex", 1);
                optMovie.Host.Invoke(optMovie.Host.Entity, "onCategory", (object)null);
                await Frames(12);
                if (optMovie.Host.Invoke(optMovie.Host.Entity, "getTabChild", "m_classicSystemBanners", -1) == null)
                    Fail("Options: m_classicSystemBanners control missing on Interface tab");

                // Game -> Windows, where the window and scroll options are
                var windowsPage = optDialog.PageOf(OwnOptionTab.Windows);
                int windowsTab = optDialog.MovieIndexOf(windowsPage);
                optMovie.Host.Set(catBar, "selectedIndex", windowsTab - 1);   // Game is the first list: its entries are the tabs from 1
                optMovie.Host.Invoke(optMovie.Host.Entity, "onCategory", (object)null);
                await Frames(12);
                if (windowsTab <= 0 || !ReferenceEquals(optDialog.GetPageByIndex(optDialog.Tab), windowsPage))
                    Fail($"Options: tab {optDialog.Tab} opened, not Windows ({windowsTab})");

                var cSnap = optMovie.Host.Invoke(optMovie.Host.Entity, "getTabChild", "m_windowEdgeSnap", -1) as AsDisplayObject;
                if (cSnap == null)
                    Fail("Options: m_windowEdgeSnap control missing on Windows tab");
                if (optMovie.Host.Invoke(optMovie.Host.Entity, "getTabChild", "m_windowAnimation", -1) == null)
                    Fail("Options: m_windowAnimation control missing on Windows tab");
                if (optMovie.Host.Invoke(optMovie.Host.Entity, "getTabChild", "m_uiScrollSpeed", -1) == null)
                    Fail("Options: m_uiScrollSpeed control missing on Windows tab");

                // Scroll the Windows tab so the controls sit near the top of the visible pane.
                if (cSnap != null && optMovie.Host.Get(optMovie.Host.Entity, "m_scrollBar") is AsDisplayObject optBar)
                {
                    double containerTop = optMovie.Host.Get(optMovie.Host.Entity, "m_container") is AsDisplayObject ctr
                        ? ctr.GetBounds(null).Y
                        : 180.0;
                    double maxPos = Rt.ToNumber(optMovie.Host.Get(optBar, "maxPosition"));
                    optMovie.Host.Set(optBar, "position", 0.0);
                    optMovie.Player.Tick();
                    double y0 = cSnap.GetBounds(null).Y;
                    optMovie.Host.Set(optBar, "position", 1.0);
                    optMovie.Player.Tick();
                    double y1 = cSnap.GetBounds(null).Y;
                    double pxPerUnit = y0 - y1;
                    double targetPos = pxPerUnit > 0.5
                        ? Math.Clamp((y0 - (containerTop + 120.0)) / pxPerUnit, 0.0, maxPos)
                        : Math.Clamp(maxPos * 0.5, 0.0, maxPos);
                    optMovie.Host.Set(optBar, "position", Math.Round(targetPos));
                    optMovie.Player.Tick();
                }
                await Frames(4);
                await Shot("options_windows_tab");

                // Confirm none of the 3 controls appear on the last page list entry.
                int entries = Rt.ToInt32(optMovie.Host.Get(optMovie.Host.Get(optMovie.Host.Get(optMovie.Host.Entity, "m_option"), "dataProvider"), "length"));
                optMovie.Host.Set(optMovie.Host.Get(optMovie.Host.Entity, "m_option"), "selectedIndex", entries - 1);
                optMovie.Host.Invoke(optMovie.Host.Entity, "onOption", (object)null);
                await Frames(12);
                if (optMovie.Host.Invoke(optMovie.Host.Entity, "getTabChild", "m_windowEdgeSnap", -1) != null)
                    Fail("Options: m_windowEdgeSnap unexpectedly appeared on the last page");
                if (optMovie.Host.Invoke(optMovie.Host.Entity, "getTabChild", "m_windowAnimation", -1) != null)
                    Fail("Options: m_windowAnimation unexpectedly appeared on the last page");
                if (optMovie.Host.Invoke(optMovie.Host.Entity, "getTabChild", "m_uiScrollSpeed", -1) != null)
                    Fail("Options: m_uiScrollSpeed unexpectedly appeared on the last page");

                optMovie.Host.Controller.CloseAtOnce();
                await Frames(2);
            }
            Settings.WindowAnimation = WindowAnimationMode.Classic;

            GD.Print($"ui-check: done ({resW}x{resH}) failures={failures.Count}");
            GetTree().Quit(failures.Count == 0 ? 0 : 1);
        }
        catch (Exception ex)
        {
            GD.PrintErr($"ui-check: EXCEPTION {ex}");
            GetTree().Quit(1);
        }
    }

    async Task MeasureOpenCost(HudScene hud, string tag, Action open, Func<MovieDialog> get)
    {
        Settings.WindowAnimation = WindowAnimationMode.Classic;
        var sw = new Stopwatch();
        sw.Start();
        open();
        sw.Stop();
        double firstMs = sw.Elapsed.TotalMilliseconds;
        await Frames(2);
        get()?.Host?.Controller?.CloseAtOnce();
        await Frames(2);

        double sum = 0, max = 0;
        const int reps = 5;
        for (int i = 0; i < reps; i++)
        {
            sw.Restart();
            open();
            sw.Stop();
            double ms = sw.Elapsed.TotalMilliseconds;
            sum += ms;
            if (ms > max) max = ms;
            await Frames(2);
            get()?.Host?.Controller?.CloseAtOnce();
            await Frames(2);
        }
        GD.Print($"open-cost: {tag} first={firstMs:F2}ms repeat_avg={sum / reps:F2}ms repeat_max={max:F2}ms");
    }
}
