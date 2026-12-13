#if MS2_TESTHOOKS
using System;
using System.Threading.Tasks;
using Godot;
using Ms2.Ui;

namespace Ms2Godot.Net;

/// <summary>
/// Live harness for the build mode's wheel (<see cref="UgcKeyController.WheelHeld"/>):
/// cubewheel:item  the build mode with the item; with the mouse on the field, the wheel through the input chain in key mode 1
///              lifts the craft a step up, then back down, while the camera's distance stays; F1 (the plain mode) gives the
///              wheel back to the camera: a turn up zooms in and the craft stays; F2 holds it again; the build mode off.
/// </summary>
public partial class LiveSession
{
    async Task CubeWheelStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        int itemId = int.Parse(step["cubewheel:".Length..]);
        for (int i = 0; i < 4 && hud.ShownBoxScripted() is { } box; i++) { hud.BagBoxAnswerScripted(box, 0, box.Extra ?? ""); await frames(15); }
        hud.CloseAllDialogsScripted(); await frames(20);
        if (!await EnterBuildModeWithItem(step, itemId, hud, frames, until, check)) return;
        await until(() => CubeCraft.Guide is { RiseSpeed: 0f }, 60 * 5);
        await frames(30);
        if (triggerField is not { } f || !IsInstanceValid(f) || CubeCraft.Current == null) { check($"{step}: field and craft", false); return; }
        int n = 0;
        float Lift() => CubeCraft.Current?.Lift ?? 0;
        void Log(string phase) => GD.Print($"live: cubewheel {step}: {phase}: mode {CubeKeys.Mode}, wheel held {CubeKeys.WheelHeld}, lift {Lift()}, camera distance {f.CameraDistance:0.0}");

        // a field point clear of the dialogs (the views sample the mouse every 50 ms)
        var vp = GetViewport();
        var size = vp.GetVisibleRect().Size;
        Vector2 at = default; bool ui = true;
        foreach (var p in WheelPoints)
        {
            at = size * p;
            vp.WarpMouse(at);
            await frames(10);
            if (!(ui = Ui.As3View.AnyMouseOverUi(vp))) break;
        }
        if (ui) { check($"{step}: a field point clear of the dialogs", false); await Off(); return; }

        // the camera eases toward its distance: read it once it stops moving
        async Task<float> Settled()
        {
            for (int i = 0; i < 40; i++)
            {
                float d = f.CameraDistance;
                await frames(6);
                if (MathF.Abs(f.CameraDistance - d) < 0.1f) break;
            }
            return f.CameraDistance;
        }
        async Task Turn(bool up)
        {
            var b = up ? MouseButton.WheelUp : MouseButton.WheelDown;
            Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = b, Pressed = true, Position = at, GlobalPosition = at });
            await frames(2);
            Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = b, Pressed = false, Position = at, GlobalPosition = at });
            await frames(2);
            await until(() => CubeCraft.Guide is not { } g || g.RiseSpeed == 0f, 60 * 5);
            await frames(20);
        }
        async Task PressKey(Key key)
        {
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
            await frames(3);
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
            await frames(10);
        }
        async Task Off()
        {
            SendCraftModeOff();
            await until(() => !CubeCraft.InCubeMode, 60 * 5); await frames(30);
            shot($"cubewheel_{n++}_off.png");
        }

        // 1. mode 1: the wheel moves the craft only
        check($"{step}: the palette opens in mode 1", CubeKeys.Mode == UgcKeyMode.Pick);
        check($"{step}: mode 1 holds the wheel from the game", CubeKeys.WheelHeld);
        float d0 = await Settled(), l0 = Lift();
        Log("mode 1 start");
        shot($"cubewheel_{n++}_mode1_start.png");
        await Turn(true);
        float d1 = await Settled(), l1 = Lift();
        Log("mode 1 wheel up");
        shot($"cubewheel_{n++}_mode1_up.png");
        check($"{step}: mode 1: the wheel up lifts the craft ({l0} -> {l1})", l1 > l0);
        check($"{step}: mode 1: the wheel up leaves the camera ({d0:0.0} -> {d1:0.0})", MathF.Abs(d1 - d0) < 1f);
        await Turn(false);
        float d2 = await Settled(), l2 = Lift();
        Log("mode 1 wheel down");
        shot($"cubewheel_{n++}_mode1_down.png");
        check($"{step}: mode 1: the wheel down lowers the craft back ({l1} -> {l2})", l2 < l1);
        check($"{step}: mode 1: the wheel down leaves the camera ({d1:0.0} -> {d2:0.0})", MathF.Abs(d2 - d1) < 1f);

        // 2. F1: the wheel is the camera's again
        await PressKey(Key.F1);
        check($"{step}: F1 is the plain mode", CubeKeys.Mode == UgcKeyMode.Plain);
        await frames(5);
        check($"{step}: the plain mode lets the wheel go", !CubeKeys.WheelHeld);
        float d3 = await Settled(), l3 = Lift();
        Log("F1 start");
        await Turn(true);
        float d4 = await Settled(), l4 = Lift();
        Log("F1 wheel up");
        shot($"cubewheel_{n++}_f1_up.png");
        check($"{step}: F1: the wheel up zooms the camera in ({d3:0.0} -> {d4:0.0})", d4 < d3 - 1f);
        check($"{step}: F1: the wheel leaves the craft ({l3} -> {l4})", l4 == l3);
        await Turn(false);
        await Settled();

        // 3. F2: held again
        await PressKey(Key.F2);
        await frames(5);
        Log("F2");
        check($"{step}: F2 holds the wheel again", CubeKeys.Mode == UgcKeyMode.Pick && CubeKeys.WheelHeld);
        await Off();
        Log("off");
        check($"{step}: the palette's close lets the wheel go", !CubeKeys.WheelHeld);
    }
}
#endif
