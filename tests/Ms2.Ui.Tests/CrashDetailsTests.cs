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
        Filter = new CrashLogText(User, Computer, "/opt/" + User), Log = log, Stderr = stderr, Windows = windows, Build = new[] { "This start: build abc" }, Tool = tool ?? ((_, _) => null),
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

    [Test]
    public void OnlyTheRuntimesOwnLinesAreKept()
    {
        string text = CrashDetails.Build(Run("Unhandled exception. System.AggregateException: gone\nchat from Aria\n" +
            " ---> System.FormatException: the password " + Secret + " is wrong\n   at Game.A.B()\n   --- End of inner exception stack trace ---\n" +
            "browser: opened https://example.test/" + User + "\n   at Game.C.D()\n"));
        Assert.That(text, Does.Contain(" ---> System.FormatException (message left out)").And.Contain("Game.A.B()").And.Contain("Game.C.D()").And.Contain("End of inner"));
        Assert.That(text, Does.Not.Contain("Aria").And.Not.Contain("browser"), "a message's second line, another program's output");
        NothingPrivate(text);
        text = CrashDetails.Build(Run("Process terminated.\nthe save file is broken\n   at System.Environment.FailFast(System.String)\nmore\n"));
        Assert.That(text, Does.Contain("the save file is broken").And.Not.Contain("more\n"), "FailFast puts its message on the next line");
        text = CrashDetails.Build(Run("Unhandled exception. System.FormatException: bad token abcdef0123456789\n"));
        Assert.That(End(text), Is.EqualTo("an unhandled C# exception"), "the kind of end stays when the message goes");
        Assert.That(text, Does.Not.Contain("abcdef0123456789"));
    }

    [Test]
    public void ARecordOfAnotherProgramWithTheSameIdIsNotThisRuns()
    {
        string Text(string record) => CrashDetails.Build(Run(tool: (name, _) => name == "coredumpctl" ? record : null));
        string other = Text(Record.Replace("(MS2Godot.x86_64)", "(browser)").Replace("Executable: /opt/somebody/MS2Godot.x86_64", "Executable: /opt/somebody/browser"));
        Assert.That(End(other), Does.StartWith("not known"));
        Assert.That(other, Does.Not.Contain("SEGV"));
        Assert.That(Text(Record.Replace("Executable: /opt/somebody/MS2Godot.x86_64", "Executable: /opt/somebody/MS2Godot.x86_64 (deleted)")), Does.Contain("SEGV"), "updated since");
    }

    [Test]
    public void ARecordThatIsStillBeingWrittenIsAskedForAgain()
    {
        int asked = 0;
        var run = Run(tool: (name, _) => name == "coredumpctl" && ++asked == 2 ? Record : null);
        run.RecordWait = TimeSpan.FromMilliseconds(1);
        Assert.That(CrashDetails.Build(run), Does.Contain("Signal: 11 (SEGV)"));
        asked = 0;
        Assert.That(CrashDetails.Build(Run(tool: (name, _) => name == "coredumpctl" && ++asked == 2 ? Record : null)), Does.Contain("none of this run"), "no wait where systemd keeps none");
        Assert.That(asked, Is.EqualTo(1));
    }

    [TestCase("NVRM: Xid (PCI:0000:01:00): 31, pid=77, name=browser, Ch 0000001e")]
    [TestCase("i915 0000:00:02.0: [drm] GPU HANG: ecode 12:1:85dffffb, in browser [77]")]
    public void AGraphicsErrorOfAnotherProgramIsNotThisRuns(string line)
    {
        string text = CrashDetails.Build(Run(tool: (name, _) => name == "journalctl" ? Kernel(line) : null));
        Assert.That(End(text), Does.StartWith("not known; no record of a crash"));
        Assert.That(text, Does.Contain("an error in another program").And.Not.Contain("browser"));
        Assert.That(End(CrashDetails.Build(Run(tool: (name, _) => name == "journalctl" ? Kernel(line.Replace("77", "4242")) : null))), Does.Contain("the graphics driver reported an error"));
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
        Assert.That(End(c), Does.StartWith("probably an unhandled C# exception"));
        foreach (var (id, end) in new[] { (1023, "probably a fatal error of the .NET runtime"), (1025, "probably the C# code ended the process"), (1027, "probably a stack overflow in C#") })
            Assert.That(End(Text(Event(id, ".NET Runtime", ("", "Application: MS2Godot.exe\nDescription: gone\nMessage: gone")))), Does.StartWith(end), "event " + id);
        string other = Text(Event(1026, ".NET Runtime", ("", "Application: Other.exe\nException Info: System.Exception: MS2Godot.exe")) + Event(1026, "Other", ("", "Application: MS2Godot.exe\nx"))
            + Event(1000, "Other", Old("1092", "c0000374")));
        Assert.That(End(other), Does.StartWith("not known"), "another program's, another source's");
        Assert.That(End(Text(Event(1000, "Application Error", Old("1092", "80131623")))), Is.EqualTo("the C# code ended the process (80131623)"));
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
            string kept = Path.Combine(dir, CrashMarker.LastCrashLogName), log = Path.Combine(dir, "godot1.log"), words = RuntimeStderr.PathOf(dir, 4242), running = RuntimeStderr.PathOf(dir, 5), old = RuntimeStderr.PathOf(dir, 6);
            string note = Path.Combine(dir, "runtime-notes.log");
            File.WriteAllText(log, "live: 1 character(s): Aria\npassword " + Secret + "\nopened /opt/" + User + "/x.m2d for Aria\nthe log");
            foreach (var f in new[] { running, old, note }) File.WriteAllText(f, "x");
            File.WriteAllText(words, "Stack overflow.\n   at Game.Loop()\n");
            RuntimeStderr.RemoveOthers(dir, pid => pid is 4242 or 5);
            Assert.That((File.Exists(words), File.Exists(running), File.Exists(old), File.Exists(note)), Is.EqualTo((true, true, false, true)));
            string first = null;
            int asked = 0;
            var run = Run(tool: (name, _) => { asked++; return name == "coredumpctl" ? Record : null; });
            run.Source = log;
            CrashDetails.AddTo(kept, run, () => first ??= $"{asked} {File.Exists(words)}\n" + File.ReadAllText(kept));
            Assert.That(first, Does.StartWith("0 False\n"), "whole, and the runtime's file gone, before a system tool runs: a quit may come then");
            Assert.That(first, Does.Contain("the log\n====").And.Contain("a stack overflow in C#").And.Contain("Game.Loop()").And.Contain("still being read"));
            string text = File.ReadAllText(kept);
            Assert.That(text, Does.Contain("the log\n====").And.Contain("Signal: 11 (SEGV)").And.Contain("a stack overflow in C#").And.Not.Contain("still being read"));
            foreach (var t in new[] { first, text }) { NothingPrivate(t); Assert.That(t, Does.Not.Contain("Aria")); }
            Assert.That(File.ReadAllText(log), Does.Contain(Secret), "the run's own log stays as the engine wrote it");
            Assert.That(Directory.GetFiles(dir, "*.tmp"), Is.Empty);
        }
        finally { Directory.Delete(dir, true); }
    }
}
