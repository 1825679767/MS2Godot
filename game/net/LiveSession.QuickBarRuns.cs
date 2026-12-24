#if MS2_TESTHOOKS
using System;
using Godot;

namespace Ms2Godot.Net;

/// <summary>
/// The live harness's quick slot steps (HarnessStep):
/// quickbar: one log line with the page, the lock, the skill set and the shown slots; quickbar:bind:&lt;key id&gt;:&lt;action&gt; binds a key to
/// a key option's action (type 2) in the key table, with no save.
/// </summary>
public partial class LiveSession
{
    internal static bool QuickBarStep(string step, Ui.HudScene hud, Action<string, bool> check)
    {
        var a = step.Split(':');
        if (a.Length == 4 && a[1] == "bind")
            check($"{step}: the key took the action", hud.KeyBindScripted(int.Parse(a[2]), 2, long.Parse(a[3]), 0, 0));
        GD.Print($"live: quickbar: {hud.QuickBarLine()}");
        return true;
    }
}
#endif
