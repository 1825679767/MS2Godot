using Godot;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/native_res_ui.tscn, needs a display; args after `--`: --size WxH,
/// 1280x720 by default, --shots DIR for a screen shot of each step, --start-off to begin with the option off): a full
/// window of w x h on a larger screen (on Linux a window covering the screen whose content is w x h,
/// <see cref="ScreenMode.Emulated"/>). With [render] ui_native_res on, the 2D is drawn at the screen's pixels: the root
/// stretches canvas items, its render target is the screen's size, its 3D scale carries the content ratio (the chosen scale
/// stays), the layout stays w x h, and a click at a screen pixel lands at the same layout point as with the option off. The
/// option is then switched off and on again live (<see cref="ScreenMode.ApplyUiNativeRes"/>), each step checked the same way.
/// A screen no larger than the content (<see cref="UiRaster.DrawsNative"/>) keeps the stretched image with the option on.
/// A display that has no full screen (<see cref="FullScreenProbe"/>) cannot show any of it: the check says so and ends with 0.
/// A loading screen (text, panels, masks) stays open for the shots. Quits with 0 when every step holds, else 1.
/// </summary>
public partial class NativeResUiCheck : Node
{
    readonly FullScreenProbe display = new();
    int frames, failures, step;
    LoadingMovie movie;
    System.Action endPixels;
    Vector2I size = new(1280, 720), screen;
    string shots;
    bool startOff;
    float chosen3D = -1f;
    int fontRevision;
    Control probe;
    Vector2? probeHit;

    static readonly Rect2 ProbeRect = new(600, 340, 80, 40);

    void Fail(string what) { failures++; GD.Print("native res ui: FAIL " + what); }

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--start-off") startOff = true;
            if (i + 1 >= args.Length) continue;
            if (args[i] == "--shots") shots = args[i + 1];
            if (args[i] == "--size" && args[i + 1].Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        }
        screen = DisplayServer.ScreenGetSize(DisplayServer.GetPrimaryScreen());
        if (DisplayServer.GetName() == "headless") { GD.Print("native res ui: FAIL needs a display"); GetTree().Quit(1); return; }
        if (shots != null) DirAccess.MakeDirRecursiveAbsolute(shots);
    }

    void Begin()
    {
        Settings.UiNativeRes = !startOff;
        ScreenMode.ApplyRequest(new WindowRequest(false, true, size.X, size.Y));
        endPixels = ScreenMode.UseWindowPixels(GetWindow());
    }

    public override void _Process(double delta)
    {
        if (!display.Done)
        {
            display.Step();
            if (!display.Done) return;
            if (!display.Works)
            {
                if (display.Missing) Fail("the display has a window manager and gives no full screen");
                else GD.Print("native res ui: " + FullScreenProbe.SkipText);
                SetProcess(false);
                GetTree().Quit(failures == 0 ? 0 : 1);
                return;
            }
            Begin();
            return;
        }
        var root = GetTree().Root;
        frames++;
        if (frames == 3)
        {
            var layer = new CanvasLayer { Layer = 100, Name = "Loading" };
            root.AddChild(layer);
            movie = new LoadingMovie(new UiAssets(PackSet.Shared(Settings.DataDir)), (Vector2I)root.GetVisibleRect().Size);
            layer.AddChild(movie);
            movie.Start(null, null, "", true, true);   // with the guide (the keyboard controls panel)
            var top = new CanvasLayer { Layer = 101, Name = "Probe" };
            root.AddChild(top);
            probe = new Control { Position = ProbeRect.Position, Size = ProbeRect.Size, MouseFilter = Control.MouseFilterEnum.Stop };
            probe.GuiInput += e => { if (e is InputEventMouseButton { Pressed: true } b) probeHit = b.Position; };
            top.AddChild(probe);
            return;
        }
        if (frames < 60 + step * 40) return;
        bool on = Settings.UiNativeRes;
        bool native = on && UiRaster.DrawsNative(screen.X, screen.Y, size.X, size.Y);
        Check(root, native, $"step {step} ({(on ? "on" : "off")}, {(native ? "native" : "stretched")})");
        if (shots != null)
            DisplayServer.ScreenGetImage(DisplayServer.GetPrimaryScreen()).SavePng($"{shots}/{step}-{(on ? "native" : "stretched")}.png");
        if (step == 2)
        {
            endPixels?.Invoke();
            SetProcess(false);
            GD.Print($"native res ui: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
            GetTree().Quit(failures == 0 ? 0 : 1);
            return;
        }
        step++;
        fontRevision = Settings.UiFontRevision;
        Settings.UiNativeRes = !on;
        ScreenMode.ApplyUiNativeRes();
        // the raster (and so the fonts) changes only where the option draws natively
        int wantRevision = fontRevision + (UiRaster.DrawsNative(screen.X, screen.Y, size.X, size.Y) ? 1 : 0);
        if (Settings.UiFontRevision != wantRevision) Fail($"switching to {(!on ? "on" : "off")} moved the UI font revision by {Settings.UiFontRevision - fontRevision}, not {wantRevision - fontRevision}");
    }

    void Check(Window root, bool native, string where)
    {
        var drawn = root.GetVisibleRect().Size;
        var target = ScreenMode.PictureSize(root);   // the texture reports the stretch twice on a canvas items root
        float k = Mathf.Min(screen.X / (float)size.X, screen.Y / (float)size.Y);
        float wantRatio = native ? 1f / k : 1f;
        GD.Print($"native res ui: {where}: window {root.Size}, mode {root.ContentScaleMode}, drawn {drawn}, target {target}, ratio {ScreenMode.ContentRatio:0.####}, 3D scale {root.Scaling3DScale:0.####}, stretched target {ScreenMode.StretchedTarget}");
        if (drawn != (Vector2)size) Fail($"{where}: the layout is {drawn}, not {size}");
        var wantMode = native ? Window.ContentScaleModeEnum.CanvasItems : Window.ContentScaleModeEnum.Viewport;
        if (root.ContentScaleMode != wantMode) Fail($"{where}: content scale mode {root.ContentScaleMode}, not {wantMode}");
        var wantTarget = native ? new Vector2I(Mathf.RoundToInt(size.X * k), Mathf.RoundToInt(size.Y * k)) : size;
        if (target != wantTarget) Fail($"{where}: render target {target}, not {wantTarget}");
        if (Mathf.Abs(ScreenMode.ContentRatio - wantRatio) > 1e-4f) Fail($"{where}: content ratio {ScreenMode.ContentRatio}, not {wantRatio}");
        if (ScreenMode.StretchedTarget != (native ? target : Vector2I.Zero)) Fail($"{where}: stretched target {ScreenMode.StretchedTarget}");
        float chosen = UiRaster.ChosenScale(root.Scaling3DScale, ScreenMode.ContentRatio);
        if (chosen3D < 0f) chosen3D = chosen;
        else if (Mathf.Abs(chosen - chosen3D) > 1e-4f) Fail($"{where}: the chosen 3D scale is {chosen}, was {chosen3D}");
        // the 3D world keeps w x h pixels (or the chosen scale of them)
        float px3D = target.X * root.Scaling3DScale;
        if (Mathf.Abs(px3D - size.X * chosen3D) > 1.5f) Fail($"{where}: the 3D is {px3D} pixels wide, not {size.X * chosen3D}");
        var stage = new Vector2((float)movie.Dialog.Player.StageW, (float)movie.Dialog.Player.StageH);
        if (stage != UiScale.MovieStage(size)) Fail($"{where}: the loading screen's stage is {stage}, not {UiScale.MovieStage(size)}");
        // a click at the screen pixel over the probe's centre (the content scaled by k, centred) lands at the probe's centre
        var offset = new Vector2((screen.X - size.X * k) / 2f, (screen.Y - size.Y * k) / 2f);
        var at = offset + ProbeRect.GetCenter() * k;
        probeHit = null;
        root.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = at, GlobalPosition = at });
        root.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = at, GlobalPosition = at });
        if (probeHit is not { } hit) Fail($"{where}: a click at screen {at} missed the probe at {ProbeRect}");
        else if (hit.DistanceTo(ProbeRect.Size / 2f) > 1f) Fail($"{where}: a click at screen {at} landed at {hit} in the probe, not {ProbeRect.Size / 2f}");
        else GD.Print($"native res ui: {where}: click at screen {at} -> probe {hit}");
    }
}
