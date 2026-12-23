using System.IO;
using System.Threading.Tasks;
using Godot;
using Ms2.Ui;
using Ms2Godot.Flow;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Scene check (res://tests/crash_report.tscn): the crash report on the next launch (<see cref="CrashReport"/>). A test scene
/// marks no run by itself (<see cref="CrashReport.Begin()"/> skips check runs), so the check marks it with the same call the
/// game's start makes. Without <c>--step</c>, in a <c>user://crash-check</c> folder: a run left behind by a process that is gone
/// is reported once, its log (the rotated godot log that holds its run token, not a newer one of another copy) is kept as last-crash.log, and the front end
/// (<see cref="GameFlow"/>) shows the box with Log Folder and Dismiss; the kept log gets the kind of end (<see cref="CrashDetails"/>); Enter does nothing, Log Folder opens the log
/// folder and closes the box, Escape dismisses a second box without opening anything, the app's pause takes the mark away and its
/// resume puts it back, and after the clean quit the next start
/// reports nothing. With <c>--step</c> the check is one start of a round trip over real starts on the real <c>user://</c> paths:
/// <list type="bullet">
/// <item><c>kill --token T</c>: marks the run, logs T and kills its own process (no clean quit);</item>
/// <item><c>term</c>: marks the run and asks its own process to end (SIGTERM, the end of a session): no crash; with <c>--hang 1</c> after
/// its main loop stood still, which is one;</item>
/// <item><c>after --want crash --token T</c>: the box shows, and last-crash.log holds T; then quits cleanly;</item>
/// <item><c>after --want clean</c>: no box (the previous start quit cleanly); then quits cleanly.</item>
/// </list>
/// <c>--shot DIR</c> saves the box, <c>--size WxH</c> sizes the window (1280x720 by default). Quits with 0 when all hold, else 1.
/// </summary>
public partial class CrashReportCheck : Node
{
    public override void _Ready()
    {
        var d = new CrashReportDriver();
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            switch (args[i])
            {
                case "--step": d.Step = args[i + 1]; break;
                case "--want": d.Want = args[i + 1]; break;
                case "--token": d.Token = args[i + 1]; break;
                case "--hang": d.Hang = args[i + 1] == "1"; break;
                case "--shot": d.ShotDir = args[i + 1]; break;
                case "--size":
                    var p = args[i + 1].Split('x');
                    if (p.Length == 2 && int.TryParse(p[0], out int w) && int.TryParse(p[1], out int h)) d.Size = new Vector2I(w, h);
                    break;
            }
        }
        GetTree().Root.Size = d.Size;
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, d);
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene change to the front end.</summary>
public partial class CrashReportDriver : Node
{
    public bool Hang;
    public string Step = "", Want = "", Token = "", ShotDir;
    public Vector2I Size = new(1280, 720);
    int failures;
    readonly System.Collections.Generic.List<string> opened = new();

    void Check(bool ok, string what)
    {
        if (!ok) failures++;
        GD.Print("crash report: " + (ok ? "OK " : "FAIL ") + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task<bool> Until(System.Func<bool> cond, int maxFrames)
    {
        for (int i = 0; i < maxFrames; i++) { if (cond()) return true; await Frames(1); }
        return cond();
    }

    void Shot(string name)
    {
        if (ShotDir == null) return;
        Directory.CreateDirectory(ShotDir);
        GetViewport().GetTexture().GetImage().SavePng(Path.Combine(ShotDir, name));
    }

    static MessageBoxLayer Layer => MessageBoxLayer.Instance;
    static bool BoxShown => Layer is { Shown: true } l && l.Controller.CurrentBox?.Extra == CrashReport.BoxTag;

    string ButtonLabel(int n)
    {
        var m = MessageBoxLayer.LayerMovie;
        var box = Layer?.BoxClip;
        if (m?.Host == null || box == null) return null;
        return Ms2.Avm2.Rt.ToString(m.Host.Get(m.Host.Child("m_button" + n, box), "label"));
    }

    public override async void _Ready()
    {
        CrashReport.OpenFolder = path => opened.Add(path);
        try
        {
            switch (Step)
            {
                case "": await InProcess(); break;
                case "kill": Kill(); return;
                case "term": await Term(); return;
                case "after": await After(); break;
                default: Check(false, "unknown --step " + Step); break;
            }
        }
        catch (System.Exception e) { Check(false, "exception: " + e); }
        // the round trip's starts quit as the game does: QuitFinalizers' exit removes the mark (the clean quit)
        GD.Print(failures == 0 ? "crash report: PASS" : $"crash report: FAIL ({failures})");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    /// <summary>The box the front end shows, its labels and keys, a click on Log Folder.</summary>
    async Task CheckBox(string shot)
    {
        GameFlow.Start(GetTree());
        Check(await Until(() => BoxShown && Layer.BoxClip != null, 600), "the front end shows the box");
        if (!BoxShown) return;
        await Frames(30);   // the open tween
        var box = Layer.Controller.CurrentBox;
        Check(box.Msg == CrashReport.Text, $"the text '{box.Msg}'");
        Check(ButtonLabel(0) == CrashReport.OpenLabel, $"button 0 '{ButtonLabel(0)}'");
        Check(ButtonLabel(1) == CrashReport.DismissLabel, $"button 1 '{ButtonLabel(1)}'");
        Check(box.EnterButton == -1 && box.EscapeButton == 1, $"Enter {box.EnterButton}, Escape {box.EscapeButton}");
        Shot(shot);
        Layer.Controller.ProcessKey("enter");
        await Frames(4);
        Check(BoxShown && opened.Count == 0, "Enter neither opens the folder nor closes the box");
        Layer.Click(0);
        Check(await Until(() => !BoxShown, 120), "Log Folder closes the box");
        Check(opened.Count == 1 && opened[0] == CrashReport.LogFolder, $"Log Folder opens the log folder ({string.Join(", ", opened)})");
    }

    async Task InProcess()
    {
        string dir = ProjectSettings.GlobalizePath("user://crash-check");
        string logs = Path.Combine(dir, "logs");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(logs);
        string log = Path.Combine(logs, "godot.log");
        File.WriteAllText(log, "this run");
        File.WriteAllText(Path.Combine(logs, "godot2026-12-20T10.00.00.log"), "an older run");
        const int gone = 4194301;   // above Linux's pid limit and no Windows id: no such process
        File.WriteAllText(Path.Combine(logs, "godot2026-12-20T11.00.00.log"), CrashMarker.RunToken(gone, 638000000000000000)
            + "\nlive: 1 character(s): Aria\npassword hunter2\nAria enters\nthe crashed run");
        // a copy of the game that ran beside the crashed one: its log is newer and is never taken
        File.WriteAllText(Path.Combine(logs, "godot2026-12-20T12.00.00.log"), CrashMarker.RunToken(gone - 1, 638000000000000001) + "\nthe other copy");
        File.WriteAllText(CrashMarker.MarkerPath(dir, gone), "638000000000000000");

        string words = RuntimeStderr.PathOf(logs, gone);
        File.WriteAllText(words, "Stack overflow.\n   at Game.Loop()\n");

        Check(CrashReport.Begin(dir, log), "a run left behind by a process that is gone is a crash");
        Check(!File.Exists(CrashMarker.MarkerPath(dir, gone)), "its mark is removed");
        Check(File.Exists(CrashMarker.MarkerPath(dir, OS.GetProcessId())), "this run is marked");
        await CrashReport.Details;
        string kept = CrashReport.KeptLog != null && File.Exists(CrashReport.KeptLog) ? File.ReadAllText(CrashReport.KeptLog) : "";
        Check(kept.Contains("End: a stack overflow in C#", System.StringComparison.Ordinal) && kept.Contains("at Game.Loop()", System.StringComparison.Ordinal)
              && kept.Contains("This start: build ", System.StringComparison.Ordinal) && kept.Contains(", GPU ", System.StringComparison.Ordinal), "the kept log tells how the run ended, the build and the GPU");
        Check(kept.Contains("\n<character> enters\n", System.StringComparison.Ordinal) && !kept.Contains("Aria", System.StringComparison.Ordinal)
              && !kept.Contains("hunter2", System.StringComparison.Ordinal), "without the character's name and the password");
        Check(!File.Exists(words), "the runtime's own file of the run is removed");
        Check(CrashReport.KeptLog == Path.Combine(logs, CrashMarker.LastCrashLogName)
              && kept.Contains("\nthe crashed run\n====", System.StringComparison.Ordinal), $"the crashed run's own log is kept, not the newer one of the other copy ({CrashReport.KeptLog})");

        await CheckBox("crash_box.png");
        Check(CrashReport.ShowIfCrashed() == null, "the box shows once");

        CrashReport.Show();
        Check(await Until(() => BoxShown, 60), "a second box shows");
        await Frames(30);
        Layer.Controller.ProcessKey("escape");
        Check(await Until(() => !BoxShown, 120), "Escape dismisses it");
        Check(opened.Count == 1, "Dismiss opens nothing");

        string own = CrashMarker.MarkerPath(dir, OS.GetProcessId());
        CrashReport.Pause();
        Check(!File.Exists(own), "the app's pause removes the mark (the system may end a paused app without a quit)");
        CrashReport.Resume();
        Check(File.Exists(own) && File.ReadAllText(own) == CrashMarker.OwnStartTicks().ToString(System.Globalization.CultureInfo.InvariantCulture),
              "its resume marks the run again");
        CrashReport.CleanExit();
        Check(!File.Exists(own), "the clean quit removes the mark");
        Check(!CrashReport.Begin(dir, log), "after a clean quit the next start reports nothing");
        Check(CrashReport.KeptLog == null, "and keeps no log");
        CrashReport.CleanExit();
        await NoLogBox(dir, Path.Combine(dir, "none", "godot.log"), gone);
        CrashReport.CleanExit();
        Directory.Delete(dir, true);
    }

    /// <summary>A crashed run that left no log file (Android: the engine writes none): the box names none and has Dismiss alone.</summary>
    async Task NoLogBox(string dir, string log, int gone)
    {
        File.WriteAllText(CrashMarker.MarkerPath(dir, gone), "638000000000000000");
        Check(CrashReport.Begin(dir, log) && CrashReport.KeptLog == null, "a crashed run without a log file is reported, no log kept");
        var box = CrashReport.ShowIfCrashed();
        Check(await Until(() => BoxShown, 60), "its box shows");
        await Frames(30);
        Check(box.Msg == CrashReport.NoLogText && !box.Msg.Contains(CrashMarker.LastCrashLogName), $"its text '{box.Msg}'");
        Check(ButtonLabel(0) == CrashReport.DismissLabel && box.Btn1 == "" && box.EscapeButton == 0, $"its one button '{ButtonLabel(0)}'");
        Shot("crash_box_no_log.png");
        Layer.Click(0);
        Check(await Until(() => !BoxShown, 120) && opened.Count == 1, "Dismiss closes it and opens nothing");
    }

    void Kill()
    {
        CrashReport.Begin(ProjectSettings.GlobalizePath("user://"), CrashReport.LogPath);
        GD.Print("crash report: mark " + Token);
        GD.Print("crash report: killing the run, no clean quit");
        OS.Kill(OS.GetProcessId());
    }

    [System.Runtime.InteropServices.DllImport("libc")] static extern int kill(int pid, int signal);

    async Task Term()
    {
        CrashReport.Begin(ProjectSettings.GlobalizePath("user://"), CrashReport.LogPath);
        GD.Print("crash report: mark " + Token);
        await Frames(10);
        if (Hang) System.Threading.Thread.Sleep(6000);
        kill(OS.GetProcessId(), 15);
        System.Threading.Thread.Sleep(5000);
        Check(false, "SIGTERM ends the process as it did without the crash report");
        GetTree().Quit(1);
    }

    async Task After()
    {
        bool crashed = CrashReport.Begin(ProjectSettings.GlobalizePath("user://"), CrashReport.LogPath);
        if (Want == "crash")
        {
            Check(crashed, "the killed run is reported");
            await CrashReport.Details;
            string kept = CrashReport.KeptLog;
            Check(kept != null && File.Exists(kept) && (Token == "" || File.ReadAllText(kept).Contains("crash report: mark " + Token)),
                  $"last-crash.log holds the killed run's log ({kept})");
            Check(CrashReport.LogPath != kept && Path.GetDirectoryName(kept) == CrashReport.LogFolder, "beside the normal log");
            await CheckBox($"crash_box_{Size.X}x{Size.Y}.png");
        }
        else
        {
            Check(!crashed, "a clean quit is not reported");
            GameFlow.Start(GetTree());
            await Frames(240);
            Check(!BoxShown, "the front end shows no box");
            Shot($"no_box_{Size.X}x{Size.Y}.png");
        }
    }
}
