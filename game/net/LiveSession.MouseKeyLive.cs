using System;
using System.Threading.Tasks;
using Godot;

namespace Ms2Godot.Net;

/// <summary>
/// The live run's mouse button key step (MS2_LIVE_COMBAT_STEP): mousekey:bind opens the options on a key page, starts the edit of the
/// inventory key's primary slot, presses the middle mouse button as the key, saves, and then presses the middle button on the field:
/// the inventory must open from it (the old key no longer does).
/// </summary>
public partial class LiveSession
{
    const long InventoryKeyAction = 400001;
    const int MiddleMouseKeyId = 0xca;

    internal async Task<bool> MouseKeyStep(string step, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        if (step != "mousekey:bind") return false;
        var hud = player?.GetTree().CurrentScene as Ms2Godot.Ui.HudScene;
        if (hud == null) { check($"{step}: the HUD", false); return true; }
        hud.CloseInventoryScripted();
        await frames(30);
        int tab = hud.OpenKeyOptionsScripted();
        check($"{step}: a key page of the options", tab != 0);
        if (tab == 0) return true;
        await until(() => hud.KeyOptionsReadyScripted(), 60 * 10);
        await frames(60);
        GD.Print($"live: mousekey options tab {tab}, inventory key before {hud.KeyOfActionScripted(InventoryKeyAction, 0):x}");
        shot("mousekey_options.png");
        check($"{step}: the key edit started", hud.BeginKeyEditScripted(InventoryKeyAction, 0) && hud.KeyEditingScripted);
        await frames(10);
        hud.MouseButtonScripted(MouseButton.Middle, true);
        await frames(5);
        hud.MouseButtonScripted(MouseButton.Middle, false);
        await frames(60);
        int bound = hud.KeyOfActionScripted(InventoryKeyAction, 0);
        GD.Print($"live: mousekey inventory key after the press {bound:x}");
        check($"{step}: the middle button is the inventory key", bound == MiddleMouseKeyId);
        shot("mousekey_bound.png");
        hud.SaveOptionsScripted();
        await frames(30);
        hud.CloseOptionsScripted();
        await frames(60);
        check($"{step}: the inventory closed before the press", !hud.InventoryOpenScripted);
        hud.MouseButtonScripted(MouseButton.Middle, true);
        await frames(5);
        hud.MouseButtonScripted(MouseButton.Middle, false);
        await until(() => hud.InventoryOpenScripted, 60 * 5);
        await frames(60);
        check($"{step}: the middle button opened the inventory", hud.InventoryOpenScripted);
        shot("mousekey_inventory.png");
        return true;
    }
}
