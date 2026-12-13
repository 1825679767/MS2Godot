#if MS2_TESTHOOKS
using System;
using System.Threading.Tasks;
using Godot;

namespace Ms2Godot.Net;

/// <summary>
/// Live harness for the build mode's Esc (<see cref="Ms2.Ui.Hud.UgcCubePaletteDialogController.EscapeKey"/>):
/// cubeesc:item  the build mode with the item; one Esc through the input chain leaves it (the palette closes with it);
///            again with the inventory opened over the palette (I): the first Esc closes the inventory and the build mode
///            stays, the second leaves it.
/// </summary>
public partial class LiveSession
{
    async Task CubeEscStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        int itemId = int.Parse(step["cubeesc:".Length..]);
        async Task PressKey(Key key)
        {
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
            await frames(3);
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
            await frames(10);
        }
        async Task<bool> Enter()
        {
            for (int i = 0; i < 4 && hud.ShownBoxScripted() is { } box; i++) { hud.BagBoxAnswerScripted(box, 0, box.Extra ?? ""); await frames(15); }
            hud.CloseAllDialogsScripted(); await frames(20);
            if (!await EnterBuildModeWithItem(step, itemId, hud, frames, until, check)) return false;
            await until(() => hud.CubePaletteReadyScripted, 60 * 10);
            await until(() => CubeCraft.Guide is { RiseSpeed: 0f }, 60 * 5);
            await frames(30);
            return CubeCraft.InCubeMode && hud.CubePaletteReadyScripted;
        }
        void Log(string phase) => GD.Print($"live: cubeesc {step}: {phase}: cube mode {CubeCraft.CubeMode}, palette {hud.CubePaletteReadyScripted}, inventory {hud.InventoryOpen}");

        // 1. one Esc leaves the build mode
        bool entered = await Enter();
        check($"{step}: the build mode with the palette", entered);
        if (!entered) return;
        shot("cubeesc_0_in.png");
        await PressKey(Key.Escape);
        await until(() => !CubeCraft.InCubeMode, 60 * 3);
        await frames(30);
        Log("after one Esc");
        shot("cubeesc_1_esc.png");
        check($"{step}: one Esc leaves the build mode", !CubeCraft.InCubeMode);
        check($"{step}: the palette went with it", !hud.CubePaletteReadyScripted);
        if (CubeCraft.InCubeMode) { SendCraftModeOff(); await until(() => !CubeCraft.InCubeMode, 60 * 5); await frames(30); }

        // 2. a window over the palette closes first
        entered = await Enter();
        check($"{step}: the build mode again", entered);
        if (!entered) return;
        await PressKey(Key.I);
        await until(() => hud.InventoryOpen, 60 * 5);
        await frames(30);
        Log("inventory opened");
        shot("cubeesc_2_inventory.png");
        check($"{step}: I opens the inventory over the palette", hud.InventoryOpen);
        await PressKey(Key.Escape);
        await frames(40);
        Log("first Esc");
        shot("cubeesc_3_esc1.png");
        check($"{step}: the first Esc closes the inventory", !hud.InventoryOpen);
        check($"{step}: the first Esc keeps the build mode", CubeCraft.InCubeMode);
        await PressKey(Key.Escape);
        await until(() => !CubeCraft.InCubeMode, 60 * 3);
        await frames(30);
        Log("second Esc");
        shot("cubeesc_4_esc2.png");
        check($"{step}: the second Esc leaves the build mode", !CubeCraft.InCubeMode);
        if (CubeCraft.InCubeMode) { SendCraftModeOff(); await until(() => !CubeCraft.InCubeMode, 60 * 5); await frames(30); }
    }
}
#endif
