using System.Diagnostics;
using System.Reflection;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// What the natively drawn main bar does while it is played (res://tests/main_bar_cost.tscn), on the offline HUD: a number that
/// changes is the only text drawn again, the light under the mouse goes along with its slot, no picture is made when a slot shows an
/// element for the first time, a cooldown keeps to the clock over a long frame, and the still bar takes no memory. Prints the time and
/// the memory of a frame at rest and with every slot cooling down. Quits with 1 when one of them does not hold.
/// </summary>
public partial class MainBarCostCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new MainBarCostDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class MainBarCostDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly ulong startMs = Time.GetTicksMsec();
    HudScene hud;
    MainPlayerInfoController bar;
    UiModel model;
    MainInfoCanvas info;
    SlotRow row;
    NativeWindowCanvas[] canvases;
    int wait, failures;
    bool started;

    static object Get(object o, string name)
    {
        for (var t = o.GetType(); t != null; t = t.BaseType)
            if (t.GetField(name, Private | BindingFlags.DeclaredOnly) is { } f) return f.GetValue(o);
        return null;
    }

    void Judge(bool holds, string what)
    {
        if (!holds) failures++;
        GD.Print($"main bar cost: {(holds ? "ok" : "FAIL")} {what}");
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 180_000) { Judge(false, "in time"); GetTree().Quit(1); SetProcess(false); return; }
        if (started || GetTree().CurrentScene is not HudScene h || !Field.LoadComplete || ++wait < 30) return;
        hud = h;
        started = true;
        _ = Guarded();
    }

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { Judge(false, e.ToString()); }
        GD.Print($"main bar cost: {(failures == 0 ? "PASS" : "FAIL")} ({failures} failure(s))");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    async Task Run()
    {
        Settings.OriginalInventory = false;
        hud.GetType().GetMethod("ShowNativeParts", Private).Invoke(hud, null);
        bar = (MainPlayerInfoController)Get(hud, "playerInfo");
        model = (UiModel)Get(hud, "hudModel");
        for (int i = 0; i < 600 && bar.Native == null; i++) await Frames(1);
        await ToSignal(GetTree().CreateTimer(1.5), SceneTreeTimer.SignalName.Timeout);
        var view = ((MovieDialog)Get(hud, "playerInfoMovie")).View;
        (info, row) = ((MainInfoCanvas)view.FindChild("MainInfoCanvas", true, false), (SlotRow)view.FindChild("SlotRow", true, false));
        canvases = [info, row, (NativeWindowCanvas)view.FindChild("MainBarButtons", true, false)];

        // the interface sends the bar its own values and slots, so its time stands still while the calls here are counted
        hud.SetProcess(false);
        Texts();
        Light();
        Elements();
        Costs();
        hud.SetProcess(true);
        await Frames(5);
        await LongFrame();
    }

    /// <summary>Frames of the bar alone: its time, and the canvases that have something to do.</summary>
    void Pass(int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            bar.Native.Step(1000 / 60.0);
            foreach (var c in canvases) if (c.IsProcessing()) c._Process(1 / 60.0);
        }
    }

    int Drawn(Action what, int frames)
    {
        Pass(2);
        int before = info.TextsDrawn;
        what();
        Pass(frames);
        return info.TextsDrawn - before;
    }

    void Texts()
    {
        void Hp(int now) { model.Player.HpCur = now; model.Notify(StatusEvent.Hp); }
        (model.Player.HpMax, model.Player.HpCur) = (1000, 900);
        bar.SetInfinity(true, true);
        Hp(900);
        Pass(200);
        int one = Drawn(() => Hp(850), 60), same = Drawn(() => Hp(850), 60), endless = Drawn(() => bar.SetInfinity(false, true), 1), runs = Drawn(() => { }, 240);
        Judge(one == 1, $"another HP draws {one} text");
        Judge(same == 0, $"the same HP draws {same}");
        Judge(endless <= 1, $"endless SP draws {endless}");
        Judge(runs == 0, $"its light draws {runs}");
        bar.SetInfinity(true, true);
        Pass(200);
    }

    void Light()
    {
        var s = bar.Native.Slots.Row.Slots[0];
        s.SetOver(true);
        Pass(60);
        var at = (Vector2)Get(row, "glowAt");
        var (x, y, scale, shown, alpha) = (s.X, s.Y, s.Scale, s.Shown, s.Alpha);
        s.PlaceAt(x + 40, y - 20, scale, shown, alpha);
        Pass(2);
        var moved = (Vector2)Get(row, "glowAt") - at;
        Judge(moved.IsEqualApprox(new Vector2(40, -20)), $"the light went {moved} with its slot, which went (40, -20)");
        s.PlaceAt(x, y, scale, shown, alpha);
        s.SetOver(false);
        Pass(2);
    }

    void Elements()
    {
        var s = bar.Native.Slots.Row.Slots[1];
        string icon = s.Look.Icon;
        int before = row.pics.Flattened;
        long from = Stopwatch.GetTimestamp();
        for (uint e = 0; e < 7; e++) { s.SetElement(e, icon, false); Pass(1); }
        double ms = Stopwatch.GetElapsedTime(from).TotalMilliseconds;
        Judge(row.pics.Flattened == before, $"the seven elements made {row.pics.Flattened - before} pictures while they were shown, {ms:0.0} ms");
        s.ClearElement(icon, false);
        Pass(60);
    }

    void Costs()
    {
        (double Bytes, double Us) Measure(int frames)
        {
            Pass(120);
            long bytes = GC.GetAllocatedBytesForCurrentThread(), from = Stopwatch.GetTimestamp();
            Pass(frames);
            double us = Stopwatch.GetElapsedTime(from).TotalMicroseconds;
            return ((GC.GetAllocatedBytesForCurrentThread() - bytes) / (double)frames, us / frames);
        }
        var rest = Measure(600);
        Judge(rest.Bytes == 0, $"at rest {rest.Bytes:0.0} bytes and {rest.Us:0.0} us a frame");
        int i = 0;
        foreach (var s in bar.Native.Slots.Row.Slots) s.StartCooldown(60 + i++, 90);
        var cooling = Measure(600);
        Judge(cooling.Bytes < 1024, $"{i} slots cooling down {cooling.Bytes:0.0} bytes and {cooling.Us:0.0} us a frame");
        foreach (var s in bar.Native.Slots.Row.Slots) s.StartCooldown(0, 0);
        Pass(120);
    }

    async Task LongFrame()
    {
        var s = bar.Native.Slots.Row.Slots[2];
        s.StartCooldown(60, 60);
        long from = Stopwatch.GetTimestamp();
        await Frames(3);
        OS.DelayMsec(1500);                                                     // as a map's load holds a frame
        await Frames(5);
        double passed = Stopwatch.GetElapsedTime(from).TotalSeconds, counted = 60 - s.Remain;
        Judge(Math.Abs(passed - counted) < 0.1, $"over a long frame {passed:0.00} s went by and the cooldown went on by {counted:0.00} s");
    }
}
