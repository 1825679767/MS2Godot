using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/interact_log.tscn, run with MS2_LIVE_CHECK_LOG=1 and --log-file) that
/// LiveSession.OnInteractObject logs modes 4, 5, 8, 9, 10 and 13 when LiveCheck is enabled (no dangling else-if
/// bound to if (LiveCheck)). Quits with 0 when all 6 lines appear, else 1.
/// </summary>
public partial class InteractLogCheck : Node
{
    readonly List<string> fails = new();
    string logPath;
    int frames;

    public override void _Ready()
    {
        try
        {
            var uargs = OS.GetCmdlineUserArgs();
            for (int i = 0; i < uargs.Length - 1; i++)
                if (uargs[i] == "--log") logPath = uargs[i + 1];
            if (string.IsNullOrEmpty(logPath) && uargs.Length > 0 && !uargs[0].StartsWith('-'))
                logPath = uargs[0];

            if (!LiveSession.LiveCheck)
            {
                fails.Add("LiveCheck must be enabled (set MS2_LIVE_CHECK_LOG=1)");
                Finish();
                return;
            }
            if (string.IsNullOrEmpty(logPath))
            {
                fails.Add("missing --log <path> user argument");
                Finish();
                return;
            }

            var ls = new LiveSession();
            var hostType = typeof(LiveSession).GetNestedType("InteractHost", BindingFlags.NonPublic)!;
            var host = (IInteractHost)Activator.CreateInstance(hostType, ls, 0)!;
            var prop = typeof(LiveSession).GetProperty(nameof(LiveSession.InteractObjects),
                BindingFlags.Public | BindingFlags.Instance)!;
            prop.SetValue(ls, new LiveInteractObjects(host, null));

            var onInteract = typeof(LiveSession).GetMethod("OnInteractObject",
                BindingFlags.NonPublic | BindingFlags.Instance)!;

            var packets = new[]
            {
                new InteractObjectMessage { Mode = InteractObjectMessage.ModeStates, Entries = new List<InteractObjectMessage.StateEntry>() },
                new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = "obj_state", Kind = 1, State = 2 },
                new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "obj_msg", Kind = 6, State = 1 },
                new InteractObjectMessage { Mode = InteractObjectMessage.ModeAdd, Name = "obj_add", Kind = 1, State = 0 },
                new InteractObjectMessage { Mode = InteractObjectMessage.ModeRemove, Name = "obj_rem", Kind = 1, State = 0 },
                new InteractObjectMessage { Mode = InteractObjectMessage.ModeResult, Name = "obj_res", Kind = 1, State = 0, Result = 3 },
            };
            foreach (var m in packets) onInteract.Invoke(ls, new object[] { m });
            ls.Free();
        }
        catch (Exception e)
        {
            fails.Add(e.ToString());
            Finish();
        }
    }

    public override void _Process(double delta)
    {
        if (++frames < 2) return;
        try
        {
            string text = File.Exists(logPath) ? File.ReadAllText(logPath) : "";
            var expected = new[]
            {
                "live: InteractObject mode 8 (0 states)",
                "live: InteractObject mode 4 name 'obj_state' kind 1 state 2 result 0",
                "live: InteractObject mode 5 name 'obj_msg' kind 6 state 1 result 0",
                "live: InteractObject mode 9 name 'obj_add' kind 1 state 0 result 0",
                "live: InteractObject mode 10 name 'obj_rem' kind 1 state 0 result 0",
                "live: InteractObject mode 13 name 'obj_res' kind 1 state 0 result 3",
            };
            foreach (var want in expected)
                if (!text.Contains(want, StringComparison.Ordinal))
                    fails.Add("missing log line: " + want);
        }
        catch (Exception e)
        {
            fails.Add(e.ToString());
        }
        Finish();
    }

    void Finish()
    {
        foreach (var f in fails) GD.PrintErr("interact log: FAIL " + f);
        GD.Print(fails.Count == 0 ? "interact log: ok" : "interact log: FAILED");
        SetProcess(false);
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
