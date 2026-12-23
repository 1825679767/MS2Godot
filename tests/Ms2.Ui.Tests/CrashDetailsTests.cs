using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// What the next start adds to a crashed run's kept log (<see cref="CrashDetails"/>): the kind of end from the runtime's last
/// words and the system's records, and nothing private of what those sources hold too (command line, user, computer, other
/// programs). The texts have the form the tools write; the names in them are made up.
/// </summary>
public class CrashDetailsTests
{
    static readonly DateTime Start = new(2026, 12, 22, 18, 0, 0, DateTimeKind.Utc);
    const string Secret = "hunter2", User = "somebody", Computer = "their-pc";

    static CrashDetails.Input Run(string stderr = null, string log = "", bool windows = false, Func<string, string[], string> tool = null) => new()
    {
        Pid = 4242, Started = Start, Now = Start.AddHours(1), Booted = Start.AddDays(-2), Program = windows ? "MS2Godot.exe" : "MS2Godot.x86_64",
        Log = log, Stderr = stderr, Windows = windows, Build = new[] { "This start: build abc" }, Tool = tool ?? ((_, _) => null),
    };

    static string End(string text) => text.Split('\n').Single(l => l.StartsWith("End: ", StringComparison.Ordinal))[5..];

    static void NothingPrivate(string text)
    {
        foreach (var s in new[] { Secret, User, Computer, "/opt/", @"C:\Users", "--id" })
            Assert.That(text, Does.Not.Contain(s));
    }

    [TestCase("Unhandled exception. System.InvalidOperationException: no", "an unhandled C# exception")]
    [TestCase("Stack overflow.\nRepeated 9000 times:", "a stack overflow in C#")]
    [TestCase("Fatal error. System.AccessViolationException: Attempted to read", "a fatal error of the .NET runtime")]
    [TestCase("Process terminated. gone", "the C# code or the .NET runtime ended the process")]
    [TestCase("double free or corruption (!prev)", "the C or C++ library ended the process (heap corruption or an uncaught error)")]
    [TestCase("", "not known; no record of a crash, so it may have been ended from outside")]
    public void TheRuntimesLastWordsNameTheEnd(string stderr, string end) => Assert.That(End(CrashDetails.Build(Run(stderr))), Is.EqualTo(end));

    [Test]
    public void TheStackIsKeptWithoutPathsAndTheOutputBeforeItIsNot()
    {
        string text = CrashDetails.Build(Run("some engine line\npassword " + Secret + "\nUnhandled exception. System.IO.IOException: gone\n" +
            "   at Game.Field.Load(CancellationToken token) in /opt/" + User + "/src/Field.cs:line 12\nticket=" + Secret + "\n"));
        Assert.That(text, Does.Contain("Unhandled exception. System.IO.IOException: gone"));
        Assert.That(text, Does.Contain("Game.Field.Load(CancellationToken token)").And.Contain("Field.cs"), "a frame's names are no secret");
        Assert.That(text, Does.Not.Contain("some engine line"));
        NothingPrivate(text);
    }

    const string Record = "           PID: 4242 (MS2Godot.x86_64)\n           UID: 1000 (somebody)\n        Signal: 11 (SEGV)\n" +
        "     Timestamp: Tue 2026-12-22 12:51:03 CST (8min ago)\n  Command Line: /opt/somebody/MS2Godot.x86_64 --id somebody --password hunter2\n" +
        "    Executable: /opt/somebody/MS2Godot.x86_64\n      Hostname: their-pc\n       Message: Process 4242 (MS2Godot.x86_64) of user 1000 dumped core.\n\n" +
        "                Stack trace of thread 4250:\n                #0  0x00005603b2f95f85 n/a (/opt/somebody/MS2Godot.x86_64 + 0x3395f85)\n" +
        "                #1  0x00007f1f2a08b2c5 start_thread (libc.so.6 + 0x8b2c5)\n\n                Stack trace of thread 4242:\n" +
        "                #0  0x00007f1f2a100000 poll (libc.so.6 + 0x100000)\n";

    [Test]
    public void SystemdsRecordGivesTheSignalTheTimeAndTheCrashedThread()
    {
        string[] asked = null;
        string text = CrashDetails.Build(Run(tool: (name, args) => { if (name != "coredumpctl") return null; asked = args; return Record; }));
        Assert.That(asked, Does.Contain("4242").And.Contain("@" + new DateTimeOffset(Start.AddSeconds(-2)).ToUnixTimeSeconds()), "only this run's record: the id can be an older process's too");
        Assert.That(End(text), Is.EqualTo("a crash in native code (engine, driver or system library)"));
        Assert.That(text, Does.Contain("Signal: 11 (SEGV)").And.Contain("Time: 2026-12-22 12:51:03"));
        Assert.That(text, Does.Contain("MS2Godot.x86_64 + 0x3395f85").And.Contain("start_thread (libc.so.6 + 0x8b2c5)"));
        Assert.That(text, Does.Not.Contain("poll ("), "another thread");
        NothingPrivate(text);
    }

    static string Kernel(params string[] lines) => string.Concat(lines.Select((l, i) => $"{1782151200 + i}.123456 {Computer} kernel: {l}\n"));

    [Test]
    public void TheKernelLogGivesItsKillsFaultsAndGpuErrorsOfThisRunOnly()
    {
        string Text(string kernel) => CrashDetails.Build(Run(tool: (name, _) => name == "journalctl" ? kernel : null));
        string oom = Text(Kernel("Out of memory: Killed process 4242 (MS2Godot.x86_64) total-vm:1kB"));
        Assert.That(End(oom), Is.EqualTo("out of memory (the system ended the game)"));
        string other = Text(Kernel("Out of memory: Killed process 77 (browser) total-vm:1kB", "browser[77]: segfault at 0 ip 1 sp 2 error 4 in browser[1000+1]", "usb 1-1: new device " + Secret));
        Assert.That(End(other), Does.StartWith("not known; no record of a crash"));
        Assert.That(other, Does.Not.Contain("browser"));
        string gpu = Text(Kernel("NVRM: Xid (PCI:0000:01:00): 109, pid=4242, name=MS2Godot"));
        Assert.That(End(gpu), Does.Contain("the graphics driver reported an error"));
        string fault = Text(Kernel("MS2Godot.x86_64[4250]: segfault at 8 ip 000055 sp 00007f error 4 in MS2Godot.x86_64[3395f85,5600+1]"));
        Assert.That(End(fault), Does.StartWith("probably a crash in native code"), "thread 4250 can be another copy's");
        Assert.That(End(Text(Kernel("MS2Godot.x86_64[4242]: segfault at 8 ip 000055 sp 00007f error 4 in libc.so.6[1,2+1]"))), Does.StartWith("a crash in native code"), "the run's main thread");
        foreach (var t in new[] { oom, other, gpu, fault }) NothingPrivate(t);
    }

    [Test]
    public void ALostGraphicsDeviceAndARestartAreNamed()
    {
        Assert.That(End(CrashDetails.Build(Run(log: "ERROR: Vulkan device was lost."))), Is.EqualTo("the graphics device was lost"));
        var run = Run();
        run.Booted = Start.AddMinutes(30);
        Assert.That(End(CrashDetails.Build(run)), Does.StartWith("not known; the computer was started again after the run"));
    }

    // as engine patch 0051 writes it, with lines it never writes in between
    const string EngineRecord = "Crash record 1\nEngine: Godot Engine v4.8.stable.mono.custom_build 0123abcd\nTime: 2026-12-22 18:51:03 UTC\nProcess: 4242, thread 4250 \"RenderThread\"\n" +
        "Signal: 11 (SEGV), code 1\nFault address: 0x0000000000000010 (not mapped)\nRegisters:\n   rip 0x00005650e3da9527 MS2Godot.x86_64 + 0x3395f85\n   r8  0x0000000000000004\n   rax (left out: may be text)\n" +
        "   home /opt/somebody/x\npassword hunter2\nStack trace of the thread:\n   #0  0x00005650e3da9527 n/a (MS2Godot.x86_64 + 0x3395f85)\n   #1  0x00007f4126ffe600 n/a (C# or other generated code)\n" +
        "   #2  0x00007f4126ffe700 n/a (/opt/somebody/lib.so + 0x1)\n   (not complete)\nPossible return addresses above it (stack offset, address):\n   +0x00c8 0x00007f7a8c94fb31 n/a (libc.so.6 + 0x14fb31)\n" +
        "Modules named above (first address, build id):\n   MS2Godot.x86_64 0x00005650e3da7000 04fd75b59d5d1dbf630f4c36263bd8f837a25503\nOther libraries: libm.so.6 [vdso]\nEnd of the record\n";

    [Test]
    public void TheEnginesOwnRecordNamesTheCrashAndOnlyItsKnownLinesGetIn()
    {
        var run = Run();
        run.Record = EngineRecord;
        string text = CrashDetails.Build(run);
        Assert.That(End(text), Is.EqualTo("a crash in native code (engine, driver or system library)"));
        Assert.That(text, Does.Contain("Signal: 11 (SEGV)\nTime: 2026-12-22 18:51:03 UTC"));
        foreach (var line in new[] { "thread 4250 \"RenderThread\"", "Fault address: 0x0000000000000010 (not mapped)", "r8  0x0000000000000004", "rax (left out: may be text)", "#0  0x00005650e3da9527 n/a (MS2Godot.x86_64 + 0x3395f85)",
            "n/a (C# or other generated code)", "(not complete)", "+0x00c8 0x00007f7a8c94fb31", "04fd75b59d5d1dbf630f4c36263bd8f837a25503", "Other libraries: libm.so.6 [vdso]", "End of the record" })
            Assert.That(text, Does.Contain(line));
        Assert.That(text, Does.Not.Contain("home").And.Not.Contain("lib.so +"));
        NothingPrivate(text);
        run.Record = "some other file\npassword " + Secret;
        NothingPrivate(CrashDetails.Build(run));
    }

    [TestCase("c0000005 (access violation)", "an access violation in native code (c0000005)")]
    [TestCase("c00000fd (stack overflow)", "a stack overflow (c00000fd)")]
    [TestCase("abort() (the program ended itself)", "the C or C++ library ended the process (abort)")]
    public void AnEngineRecordOfWindowsNamesTheEnd(string exception, string end)
    {
        var run = Run(windows: true);
        run.Record = "Crash record 1\nException: " + exception + "\nStack trace of the thread:\n   #0  0x00007ff678621337 n/a (MS2Godot.exe + 0x1337)\nModules named above (first address, build id):\n" +
            "   MS2Godot.exe 0x00007ff678620000 c0d49611f0a01f314c4c44205044422e 6b2b5486-a2000\n";
        string text = CrashDetails.Build(run);
        Assert.That(End(text), Is.EqualTo(end));
        Assert.That(text, Does.Contain(exception).And.Contain("6b2b5486-a2000"));
    }

    // a fault in native code below C#: the runtime ends the process for it, unless a library in between takes it
    [TestCase("Fatal error.\n0xC0000005\n   at Godot.Node.AddChild(Godot.Node)\n", "an access violation in native code (c0000005)")]
    [TestCase("Fatal error.\nSystem.AccessViolationException: Attempted to read\n", "a fatal error of the .NET runtime")]
    [TestCase("Unhandled exception. System.Exception: x\n", "an unhandled C# exception")]
    [TestCase("", "probably an access violation in native code (c0000005)")]
    public void AnEngineRecordFromBeforeTheHandlersIsNotTakenForTheEndByItself(string words, string end)
    {
        const string written = "Written: before any handler ran, as C# code is below. If the program went on after this time, this was not its end.";
        var run = Run(windows: true);
        run.Stderr = words;
        run.Record = "Crash record 1\nTime: 2026-12-22 18:51:03 UTC\nException: c0000005 (access violation)\n" + written + "\nStack trace of the thread:\n   #0  0x00007ff678621337 n/a (MS2Godot.exe + 0x1337)\n";
        string text = CrashDetails.Build(run);
        Assert.That(End(text), Is.EqualTo(end));
        Assert.That(text, Does.Contain(written));
    }

    static string Event(int id, string provider, params (string Name, string Value)[] data) =>
        $"<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System><Provider Name='{provider}'/><EventID>{id}</EventID><TimeCreated SystemTime='2026-12-22T18:51:03.1234567Z'/><Computer>{Computer}</Computer></System><EventData>"
        + string.Concat(data.Select(d => d.Name == "" ? $"<Data>{d.Value}</Data>" : $"<Data Name='{d.Name}'>{d.Value}</Data>")) + "</EventData></Event>";

    [Test]
    public void TheWindowsEventLogNamesTheFaultOfThisProcess()
    {
        string path = @"C:\Users\somebody\MS2Godot.exe";
        (string, string)[] Old(string pid, string code) => new[] { "MS2Godot.exe", "1.0", "0", "MS2Godot.exe", "1.0", "0", code, "0000000003395f85", pid, "01d", path, path }.Select(v => ("", v)).ToArray();
        var named = new[] { ("AppName", "MS2Godot.exe"), ("ModuleName", "nvoglv64.dll"), ("ExceptionCode", "c0000005"), ("FaultingOffset", "1a2b"), ("ProcessId", "0x1092"), ("AppPath", path) };
        string Text(string application, string system = null) =>
            CrashDetails.Build(Run(windows: true, tool: (name, args) => name != "wevtutil" ? null : args[1] == "Application" ? application : system));
        string a = Text(Event(1000, "Application Error", Old("1092", "c0000374")) + Event(1000, "Application Error", Old("77", "c0000005")));
        Assert.That(End(a), Is.EqualTo("heap corruption (c0000374)"), "4242 is 0x1092; the other process is left out");
        string b = Text(Event(1000, "Application Error", named));
        Assert.That(End(b), Does.StartWith("an access violation in native code"));
        Assert.That(b, Does.Contain("nvoglv64.dll + 0x1a2b"));
        string c = Text(Event(1026, ".NET Runtime", ("", "Application: MS2Godot.exe\nDescription: gone\nException Info: System.Exception: x\n   at Game.Run() in C:\\Users\\somebody\\Game.cs:line 3")));
        Assert.That(c, Does.Contain("Game.Run()"));
        string d = Text("not xml <", Event(4101, "Display", ("", "nvlddmkm")));
        Assert.That(End(d), Does.Contain("the graphics driver reported an error"));
        foreach (var t in new[] { a, b, c, d }) NothingPrivate(t);
    }

    [Test]
    public void TheSectionIsAddedToTheKeptLogOnceAndTheRunsFileGoes()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ms2-crash-details-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string kept = Path.Combine(dir, CrashMarker.LastCrashLogName), words = RuntimeStderr.PathOf(dir, 4242), running = RuntimeStderr.PathOf(dir, 5), old = RuntimeStderr.PathOf(dir, 6);
            string record = CrashDetails.EngineRecordPath(dir, 4242), oldRecord = CrashDetails.EngineRecordPath(dir, 6);
            string note = Path.Combine(dir, "runtime-notes.log");
            File.WriteAllText(kept, "the log");
            foreach (var f in new[] { running, old, note, oldRecord }) File.WriteAllText(f, "x");
            File.WriteAllText(words, "Stack overflow.\n   at Game.Loop()\n");
            File.WriteAllText(record, EngineRecord);
            CrashDetails.RemoveOthers(dir, pid => pid is 4242 or 5);
            Assert.That((File.Exists(words), File.Exists(running), File.Exists(old), File.Exists(note)), Is.EqualTo((true, true, false, true)));
            Assert.That((File.Exists(record), File.Exists(oldRecord)), Is.EqualTo((true, false)));
            CrashDetails.AddTo(kept, Run());
            string text = File.ReadAllText(kept);
            Assert.That(text, Does.StartWith("the log\n====").And.Contain("a stack overflow in C#").And.Contain("Game.Loop()").And.Contain("End of the record"));
            Assert.That((File.Exists(words), File.Exists(record)), Is.EqualTo((false, false)));
        }
        finally { Directory.Delete(dir, true); }
    }
}
