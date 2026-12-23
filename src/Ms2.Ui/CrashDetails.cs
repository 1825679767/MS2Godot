using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Ms2.Ui.DebugInfo;

namespace Ms2.Ui;

/// <summary>
/// Port extension, for the crash report: the next start writes a crashed run's kept log (<see cref="CrashMarker.LastCrashLogName"/>),
/// without what is private in it (<see cref="CrashLogText"/>), and adds what the system knows about how the run ended. A run that dies has no time to write it itself: most ends
/// leave nothing in the engine's log. Read are the runtime's last words (<see cref="RuntimeStderr"/>), the record a release
/// engine writes of a crash in native code (engine patch 0051), on Linux systemd's
/// crash record and the kernel's log, on Windows the event log.
/// <para>It stays on the machine. Those sources also hold the command line, the user, the computer's name and other programs, so
/// nothing is copied whole: a line gets in only when it has a known form, and through the same filter.</para>
/// </summary>
public static class CrashDetails
{
    /// <summary>The run that ended, and what this start knows.</summary>
    public sealed class Input
    {
        public int Pid;
        /// <summary>When the run started (UTC); the minimum value when its marker could not be read.</summary>
        public DateTime Started = DateTime.MinValue;
        /// <summary>When this start reads (UTC).</summary>
        public DateTime Now = DateTime.UtcNow;
        /// <summary>When the computer was started (UTC), or null.</summary>
        public DateTime? Booted;
        /// <summary>The game's program file, without its folder.</summary>
        public string Program = "";
        /// <summary>The run's own log file, for <see cref="AddTo"/>.</summary>
        public string Source;
        /// <summary>The run's log, and the text of its standard error (null: it went elsewhere).</summary>
        public string Log = "", Stderr;
        /// <summary>Takes out what is private; it knows the log's names.</summary>
        public CrashLogText Filter = new();
        /// <summary>How long to wait for systemd's crash record when it is not there yet: it is written after the core dump,
        /// some seconds after the end, and a player may start the game again before that.</summary>
        public TimeSpan RecordWait;
        /// <summary>The engine's own record of the crash (<see cref="EngineRecordPath"/>), or null: another kind of end, or an engine without patch 0051.</summary>
        public string Record;
        /// <summary>When the run last wrote to its log (UTC), or null.</summary>
        public DateTime? LastWrite;
        /// <summary>This start's lines on the build, the engine and the GPU.</summary>
        public IReadOnlyList<string> Build = Array.Empty<string>();
        public bool Windows;
        /// <summary>Runs a system tool and returns its output, or null when it is missing, fails or takes too long.</summary>
        public Func<string, string[], string> Tool = RunTool;
    }

    const int MaxFrames = 40, MaxRuntimeLines = 200, MaxSystemLines = 20, MaxRecordLines = 400;

    const string RecordPrefix = "crash-", RecordExtension = ".txt";

    /// <summary>The file the engine writes from inside a crash: in the log folder (patch 0051, <c>CrashRecord::set_folder</c>).</summary>
    public static string EngineRecordPath(string logFolder, int pid) =>
        Path.Combine(logFolder, RecordPrefix + pid.ToString(CultureInfo.InvariantCulture) + RecordExtension);

    /// <summary>Removes the files of runs that are over, the engine's records and the runs' standard error: every one but those
    /// <paramref name="keep"/> is true for. A record by this process's number is an older run's too: it goes unless that run is
    /// the crashed one.</summary>
    public static void RemoveOthers(string logFolder, int own, int? crashed, Func<int, bool> keep)
    {
        RuntimeStderr.RemoveOthers(logFolder, pid => pid == crashed || keep(pid));
        RuntimeStderr.RemoveOthers(logFolder, RecordPrefix, RecordExtension, pid => pid == crashed || (pid != own && keep(pid)));
    }

    /// <summary>The clean quit: a record of a fault that the run survived goes with it.</summary>
    public static void RemoveOwn(string logFolder, int pid)
    {
        RuntimeStderr.RemoveOwn(logFolder, pid);
        RuntimeStderr.TryDelete(EngineRecordPath(logFolder, pid));
    }

    /// <summary>Writes the kept log: the run's log without what is private, and the section, with the run's standard error
    /// and the engine's record read from their files beside the log; removes those files. The log is written twice, first without
    /// the system's records: they can take seconds, and a quit in that time leaves a whole file. <paramref name="written"/> runs
    /// after the first. No engine call: it runs on a worker thread.</summary>
    public static void AddTo(string keptLog, Input run, Action written = null)
    {
        try
        {
            string folder = Path.GetDirectoryName(keptLog), words = RuntimeStderr.PathOf(folder, run.Pid), record = EngineRecordPath(folder, run.Pid);
            run.Log = CrashLogText.Read(run.Source);
            run.LastWrite = File.GetLastWriteTimeUtc(run.Source);
            run.Stderr = File.Exists(words) ? ReadEnd(words) : null;
            run.Record = File.Exists(record) ? ReadEnd(record) : null;
            run.Booted ??= BootTime();
            string log = run.Filter.Log(run.Log);
            var tool = run.Tool;
            run.Tool = (_, _) => null;
            Replace(keptLog, log + Build(run) + "(The system's records were still being read when this was written.)\n");
            File.Delete(words);
            File.Delete(record);
            written?.Invoke();
            run.Tool = tool;
            Replace(keptLog, log + Build(run));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // what is written stays
        finally { written?.Invoke(); }
    }

    /// <summary>The file appears whole: a reader or a quit never meets half of it.</summary>
    static void Replace(string path, string text)
    {
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, text);
        File.Move(tmp, path, overwrite: true);
    }

    const int EndBytes = 1024 * 1024;

    /// <summary>The file's last megabyte: a stack overflow's stack or a flood of errors does not fill the memory.</summary>
    static string ReadEnd(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (fs.Length > EndBytes) fs.Seek(-EndBytes, SeekOrigin.End);
        using var reader = new StreamReader(fs, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    /// <summary>The section for the kept log.</summary>
    public static string Build(Input run)
    {
        var words = RuntimeWords(run.Stderr, run.Filter, out int other);
        var record = run.Windows ? new SystemRecord() : Systemd(run);
        var engine = EngineRecord(run, record);
        var system = run.Windows ? WindowsEvents(run, record) : KernelLines(run, record);

        var sb = new StringBuilder();
        sb.Append("\n==== How this run ended, as far as the system knows (added by the next start, ").Append(Time(run.Now)).Append(") ====\n");
        sb.Append("End: ").Append(Reason(run, words, record)).Append('\n');
        if (record.Signal != null) sb.Append("Signal: ").Append(record.Signal).Append('\n');
        if (record.Time != null) sb.Append("Time: ").Append(record.Time).Append('\n');
        sb.Append("Run: process ").Append(run.Pid).Append(run.Started == DateTime.MinValue ? "" : ", started " + Time(run.Started)).Append('\n');
        foreach (var line in run.Build) sb.Append(run.Filter.Names(line)).Append('\n');

        Section(sb, "What the .NET runtime or the C library wrote last", words, run.Stderr == null
            ? "not kept (standard error went to a terminal or a file, or this system has none)"
            : "nothing" + (other > 0 ? $" ({other} lines of other output left out)" : ""));
        Section(sb, "The engine's record of the crash", engine, "none (it writes one for a crash in native code, since engine patch 0051)");
        if (!run.Windows) Section(sb, "The thread that crashed (systemd's crash record)", record.Frames,
            record.Found ? "the record holds no stack" : "none of this run (or this system keeps none)");
        Section(sb, run.Windows ? "Windows event log" : "Kernel log", system, "nothing on this run");
        return sb.ToString();
    }

    static void Section(StringBuilder sb, string title, List<string> lines, string none)
    {
        sb.Append("-- ").Append(title).Append(": ").Append(lines.Count == 0 ? none : "").Append('\n');
        foreach (var l in lines) sb.Append("   ").Append(l).Append('\n');
    }

    static string Time(DateTime utc) => utc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC";

    /// <summary>What a system source said of the run's end.</summary>
    sealed class SystemRecord
    {
        public bool Found, OutOfMemory, GpuReset, Unsure, Aborted;
        public string Signal, Time, WindowsCode, Thread;
        public int RuntimeEvent;
        public string EarlyCode;   // of an engine record written before any handler ran: the run may have gone on after it
        public List<string> Frames = new();
    }

    // ---- the reason in words ----

    static string Reason(Input run, List<string> words, SystemRecord record)
    {
        if (record.OutOfMemory) return "out of memory (the system ended the game)";
        if (run.Log.Contains("device was lost", StringComparison.OrdinalIgnoreCase)) return "the graphics device was lost";
        foreach (var w in words)
        {
            if (w.StartsWith("Unhandled exception.", StringComparison.OrdinalIgnoreCase)) return "an unhandled C# exception";
            if (w.StartsWith("Stack overflow", StringComparison.OrdinalIgnoreCase)) return "a stack overflow in C#";
            if (w.StartsWith("Fatal error.", StringComparison.Ordinal))
                return record.EarlyCode != null && words.Contains("0x" + record.EarlyCode, StringComparer.OrdinalIgnoreCase)
                    ? WindowsReason(record.EarlyCode) : "a fatal error of the .NET runtime";
            if (w.StartsWith("Process terminated.", StringComparison.Ordinal)) return "the C# code or the .NET runtime ended the process";
            if (Runtime.IsMatch(w)) return "the C or C++ library ended the process (heap corruption or an uncaught error)";
        }
        if (record.Aborted) return "the C or C++ library ended the process (abort)";
        if (record.WindowsCode != null) return WindowsReason(record.WindowsCode);
        if (record.RuntimeEvent != 0) return record.RuntimeEvent switch
        {
            1025 => "probably the C# code ended the process", 1026 => "probably an unhandled C# exception",
            1027 => "probably a stack overflow in C#", _ => "probably a fatal error of the .NET runtime",
        } + " (the event log names a program called " + run.Program + ", which can be another copy)";
        if (record.Signal != null) return record.Unsure
            ? "probably a crash in native code (the kernel names a thread of a program called " + run.Program + ", which can be another copy's)"
            : record.Signal.StartsWith("6 ", StringComparison.Ordinal) ? "the .NET runtime or a library ended the process (abort)"
            : "a crash in native code (engine, driver or system library)";
        if (record.EarlyCode != null) return "probably " + WindowsReason(record.EarlyCode);
        if (record.GpuReset) return "not known; the graphics driver reported an error after the run's start (below)";
        if (run.Booted is { } boot && run.Started != DateTime.MinValue && boot > run.Started + TimeSpan.FromMinutes(1))
            return "not known; the computer was started again after the run (" + Time(boot) + ")";
        return "not known; no record of a crash, so it may have been ended from outside";
    }

    static string WindowsReason(string code) => code switch
    {
        "c0000005" => "an access violation in native code (c0000005)",
        "c00000fd" => "a stack overflow (c00000fd)",
        "c0000374" => "heap corruption (c0000374)",
        "c0000409" => "a fail-fast or a stack buffer overrun (c0000409)",
        "c0000094" => "a division by zero in native code (c0000094)",
        "20474343" => "an uncaught C++ exception (20474343)",
        "c000001d" => "an illegal instruction (c000001d)",
        "c0000017" => "out of memory (c0000017)",
        "e0434352" => "an unhandled C# exception (e0434352)",
        "80131623" => "the C# code ended the process (80131623)",
        "80131506" => "a fatal error of the .NET runtime (80131506)",
        _ => "a crash with code " + code,
    };

    // ---- the runtime's last words ----

    // how the .NET runtime, glibc, libstdc++ and the C assert start what they write before they end the process
    static readonly Regex Runtime = new(
        @"^(?:Unhandled exception|Fatal error\.|Stack overflow|Process terminated\.|free\(\):|malloc\(|malloc[_:]|realloc\(|munmap_chunk|double free|corrupted |terminate called|\*\*\* |.*: Assertion .* failed)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // what follows the first line: a stack, an inner exception, the type and message on a line of their own, a stack overflow's repeats
    static readonly Regex More = new(@"^\s*(?:---> |--- End of |Repeated \d+ times:|-{8,}$|Internal CLR error|\(?0x[0-9A-Fa-f]{8}\)?\.?$|[A-Za-z_][\w.+`]*\.[\w+`]*(?:Exception|Error)\b)",
        RegexOptions.CultureInvariant);

    /// <summary>The runtime's message, from its first known line on, and only lines of a known form: a message can go on over
    /// more lines, and other programs may write to the file. What the engine and the game write there is in the log already.</summary>
    internal static List<string> RuntimeWords(string text, CrashLogText filter, out int other)
    {
        var kept = new List<string>();
        other = 0;
        if (string.IsNullOrEmpty(text)) return kept;
        bool on = false, message = false;
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.TrimEnd();
            if (line.Length == 0) continue;
            bool first = Runtime.IsMatch(line), known = first || CrashLogText.IsCode(line) || More.IsMatch(line);
            on |= first;
            if (!on || !(known || message) || kept.Count >= MaxRuntimeLines) { other++; message = false; continue; }
            message = line == "Process terminated.";   // FailFast: the message has the next line
            string safe = filter.Words(line);
            if (safe != null) kept.Add(Cut(safe)); else other++;
        }
        return kept;
    }

    // ---- the engine's record ----

    // its lines have a fixed form with no path in it; a file by that name that says something else gets nothing in
    static readonly Regex RecordLine = new(
        @"^(?:Engine: [\w .+-]{1,120}|Time: [\d :-]+ UTC|Process: \d+, thread \d+(?: ""[^""]{0,16}"")?|Signal: \d+ \(\w+\), code -?\d+|Exception: [\w +()]{1,80}|Written: [\w ,.#]{1,140}|Fault address: [\w ()+.,:-]{1,200}|" +
        @"Registers:|Stack trace of the thread:|Possible return addresses above it \([a-z ,]+\):|Modules named above \([a-z ,]+\):|Other libraries:[^/\\]*|End of the record|" +
        @"   (?:[a-z]\w\w? {1,2}(?:0x[0-9a-f]+(?: [^/\\]{1,130})?|\(left out: may be text\))|(?:#\d+|\+0x[0-9a-f]+) +0x[0-9a-f]+ n/a \([^/\\]{1,130}\)|\(more\)|\(not complete\)|[^/\\ ]{1,96} 0x[0-9a-f]+ [\w -]{1,100}))$",
        RegexOptions.CultureInvariant);
    static readonly Regex RecordSignal = new(@"^Signal: (\d+ \(\w+\))", RegexOptions.CultureInvariant);
    static readonly Regex RecordThread = new(@"^Process: (\d+), thread (\d+)", RegexOptions.CultureInvariant);
    static readonly Regex RecordTime = new(@"^Time: (\d{4}-\d\d-\d\d \d\d:\d\d:\d\d) UTC$", RegexOptions.CultureInvariant | RegexOptions.Multiline);

    /// <summary>A run that still writes to its log this long after an early record has survived the fault.</summary>
    static readonly TimeSpan WentOn = TimeSpan.FromSeconds(10);
    static readonly Regex RecordException = new(@"^Exception: ([0-9a-f]{8}) \(", RegexOptions.CultureInvariant);

    static List<string> EngineRecord(Input run, SystemRecord record)
    {
        var kept = new List<string>();
        if (run.Record == null || !run.Record.StartsWith("Crash record ", StringComparison.Ordinal)) return kept;
        string pid = run.Pid.ToString(CultureInfo.InvariantCulture);
        DateTime? time = RecordTime.Match(run.Record) is { Success: true } at
            && DateTime.TryParseExact(at.Groups[1].Value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var utc) ? utc : null;
        // an older run's, whose process had the same number
        if (time is { } old && run.Started != DateTime.MinValue && old < run.Started.AddSeconds(-2)) return kept;
        bool early = run.Record.Contains("\nWritten: before ", StringComparison.Ordinal);
        bool survived = early && time is { } fault && run.LastWrite is { } last && last > fault + WentOn;
        foreach (var raw in run.Record.Split('\n'))
        {
            string line = raw.TrimEnd();
            if (kept.Count >= MaxRecordLines || !RecordLine.IsMatch(line)) continue;
            string safe = run.Filter.Names(line);
            kept.Add(line.StartsWith("Other libraries:", StringComparison.Ordinal) ? safe : Cut(safe));
            if (RecordSignal.Match(line) is { Success: true } s && (record.Signal == null || record.Unsure))
            {
                record.Signal = s.Groups[1].Value;
                record.Unsure = false;
            }
            else if (RecordThread.Match(line) is { Success: true } t)
            {
                if (t.Groups[1].Value != pid) { kept.Clear(); return kept; }
                record.Thread = t.Groups[2].Value;
            }
            else if (RecordException.Match(line) is { Success: true } x)
            {
                if (!early) record.WindowsCode ??= x.Groups[1].Value;
                else if (!survived) record.EarlyCode = x.Groups[1].Value;
            }
            else if (line.StartsWith("Exception: abort()", StringComparison.Ordinal)) record.Aborted = true;
            else if (!early && line.StartsWith("Time: ", StringComparison.Ordinal)) record.Time ??= line["Time: ".Length..];
        }
        if (survived) kept.Insert(0, "This was not the end: the run wrote to its log until " + Time(run.LastWrite.Value) + ".");
        return kept;
    }

    // ---- systemd ----

    static readonly Regex ProgramLine = new(@"^\s*(?:PID: \d+ \((?<comm>.*)\)|Executable: (?<exe>.+?)(?: \(deleted\))?)\s*$", RegexOptions.CultureInvariant);
    static readonly Regex SignalLine = new(@"^\s*Signal: (\d+ \(\w+\))", RegexOptions.CultureInvariant);
    static readonly Regex TimeLine = new(@"^\s*Timestamp: (?:\w+ )?(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)", RegexOptions.CultureInvariant);
    static readonly Regex StackFrame = new(@"^\s*(#\d+ +0x[0-9a-f]+ .+ \(.+ \+ 0x[0-9a-f]+\))\s*$", RegexOptions.CultureInvariant);

    static SystemRecord Systemd(Input run)
    {
        var record = new SystemRecord();
        string Ask() => run.Tool("coredumpctl", new[] { "info", run.Pid.ToString(CultureInfo.InvariantCulture), "--no-pager", "-1", "--since", "@" + Since(run) });
        string text = Ask();
        if (run.RecordWait > TimeSpan.Zero && text?.Contains("Signal:", StringComparison.Ordinal) != true)
        {
            Thread.Sleep(run.RecordWait);
            text = Ask();
        }
        if (text == null || !OfProgram(text, run.Program)) return record;
        bool stack = false;
        foreach (var line in text.Split('\n'))
        {
            if (SignalLine.Match(line) is { Success: true } s) { record.Found = true; record.Signal = s.Groups[1].Value; }
            else if (TimeLine.Match(line) is { Success: true } t) record.Time = t.Groups[1].Value + " (local time)";
            else if (line.Contains("Stack trace of thread", StringComparison.Ordinal))
            {
                if (stack) break;   // the crashed thread comes first; the others are left out
                stack = true;
            }
            else if (stack && record.Frames.Count < MaxFrames && StackFrame.Match(line) is { Success: true } f) record.Frames.Add(run.Filter.Names(f.Groups[1].Value));
        }
        return record;
    }

    /// <summary>Whether systemd's record is one of this program: after the run its id can go to another. A record that names no program counts.</summary>
    static bool OfProgram(string text, string program)
    {
        bool named = false;
        foreach (var line in text.Split('\n'))
        {
            if (ProgramLine.Match(line) is not { Success: true } m) continue;
            named = true;
            string comm = m.Groups["comm"].Value, exe = m.Groups["exe"].Value;
            if (exe.Length > 0 ? exe[(exe.LastIndexOf('/') + 1)..] == program : comm == Comm(program)) return true;
        }
        return !named || program.Length == 0;
    }

    /// <summary>The name the kernel keeps of a program: 15 bytes.</summary>
    static string Comm(string program) => program.Length > 15 ? program[..15] : program;

    /// <summary>The run's start in seconds since 1970, a little earlier; a day back when it is not known.</summary>
    static string Since(Input run)
    {
        var from = run.Started == DateTime.MinValue ? run.Now.AddDays(-1) : run.Started.AddSeconds(-2);
        return new DateTimeOffset(from, TimeSpan.Zero).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
    }

    // ---- the kernel ----

    static readonly Regex KernelLine = new(@"^(\d+)\.\d+ \S+ (?:kernel|systemd-oomd(?:\[\d+\])?): (.*)$", RegexOptions.CultureInvariant);
    static readonly Regex Fault = new(@"^(.+)\[(\d+)\]: (?:segfault at|trap |general protection)", RegexOptions.CultureInvariant);
    static readonly Regex Killed = new(@"Killed process (\d+) \(", RegexOptions.CultureInvariant);
    // NVIDIA, AMD and Intel: the messages their drivers write when the GPU stops or is reset
    static readonly Regex Gpu = new(@"^(?:NVRM: Xid|amdgpu .*(?:ring .* timeout|GPU reset|reset)|\[drm.*(?:ring .* timeout|GPU HANG|GPU reset)|i915 .*GPU HANG|xe .*(?:GPU reset|Timedout job))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // the process a driver's message names: "pid=4242, name=..." (NVIDIA), "in name [4242]" (Intel)
    static readonly Regex GpuProcess = new(@"\bpid[= ]'?(\d+)|\bin .+ ?\[(\d+)\]", RegexOptions.CultureInvariant);

    static List<string> KernelLines(Input run, SystemRecord record)
    {
        var kept = new List<string>();
        // all boots since the run's start: a machine that froze was started again
        string text = run.Tool("journalctl", new[] { "_TRANSPORT=kernel", "+", "_SYSTEMD_UNIT=systemd-oomd.service", "--no-pager", "-q", "-n", "20000", "-o", "short-unix", "--since", "@" + Since(run) });
        if (text == null) return kept;
        string pid = run.Pid.ToString(CultureInfo.InvariantCulture), comm = Comm(run.Program);
        foreach (var raw in text.Split('\n'))
        {
            if (KernelLine.Match(raw.TrimEnd()) is not { Success: true } m) continue;
            string what = m.Groups[2].Value;
            if (Fault.Match(what) is { Success: true } f)
            {
                if (record.Thread != null && f.Groups[2].Value != record.Thread) continue;   // the engine's record says which one it was
                // the kernel names the thread; one of the game's own has the program's name, or the fault is in the program
                if (f.Groups[2].Value != pid && (comm.Length == 0 || (f.Groups[1].Value != comm && !what.Contains(" in " + run.Program + "[", StringComparison.Ordinal)))) continue;
                if (record.Signal == null && what.Contains("segfault", StringComparison.Ordinal))
                {
                    record.Signal = "11 (SEGV), from the kernel log";
                    record.Unsure = true;
                }
                if (f.Groups[2].Value == pid) record.Unsure = false;   // the run's own main thread
            }
            else if (Killed.Match(what) is { Success: true } k)
            {
                if (k.Groups[1].Value != pid) continue;
                record.OutOfMemory = true;
            }
            else if (what.StartsWith("Killed /", StringComparison.Ordinal)) what = "systemd-oomd ended a group of programs because memory ran short";   // it names a group, not the game
            else if (Gpu.IsMatch(what))
            {
                var named = GpuProcess.Match(what);
                if (named.Success && named.Groups[1].Value + named.Groups[2].Value != pid) what = "the graphics driver reported an error in another program";
                else record.GpuReset = true;
            }
            else continue;
            if (kept.Count >= MaxSystemLines) kept.RemoveAt(0);
            kept.Add(Time(DateTimeOffset.FromUnixTimeSeconds(long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).UtcDateTime) + " " + Cut(run.Filter.Names(what)));
        }
        return kept;
    }

    static string Cut(string line) => line.Length > DebugInfoText.MaxLineLength ? line[..DebugInfoText.MaxLineLength] + "..." : line;

    // ---- Windows ----

    // the runtime's event text (coreclr/vm/eventreporter.cpp): 1026 an unhandled exception, 1025 Environment.FailFast, 1023 an
    // error of the runtime itself, 1027 a stack overflow. Application, versions and description, then the message and the stack.
    static readonly Regex EventLine = new(@"^(?:Application|CoreCLR Version|\.NET Version|Description|Exception Info|Message|Stack): ?", RegexOptions.CultureInvariant);

    static List<string> WindowsEvents(Input run, SystemRecord record)
    {
        var kept = new List<string>();
        string since = "TimeCreated[@SystemTime>='" + (run.Started == DateTime.MinValue ? run.Now.AddDays(-1) : run.Started).ToString("yyyy-MM-ddTHH:mm:ss.000Z", CultureInfo.InvariantCulture) + "']";
        foreach (var e in Events(run, "Application", $"*[System[(EventID=1000 or EventID=1023 or EventID=1025 or EventID=1026 or EventID=1027) and {since}]]"))
        {
            if (e.Id == 1000 && e.Provider == "Application Error" && FaultOf(e) is { } fault && fault.Pid == run.Pid)
            {
                record.Found = true;
                record.WindowsCode = fault.Code;
                kept.Add($"{e.Time} the program faulted: code {fault.Code}, in {run.Filter.Names(fault.Module)} + 0x{fault.Offset}");
            }
            else if (e.Id != 1000 && e.Provider == ".NET Runtime" && run.Program.Length > 0 && e.Data.Count > 0
                     && e.Data[0].Value.Split('\n')[0].TrimEnd().Equals("Application: " + run.Program, StringComparison.OrdinalIgnoreCase))
            {
                // the runtime's event names the program, not the process; the newest comes first
                if (record.RuntimeEvent == 0) record.RuntimeEvent = e.Id;
                kept.Add($"{e.Time} the .NET runtime, of a program with this name:");
                foreach (var raw in e.Data[0].Value.Split('\n').Take(MaxFrames + 6))
                {
                    string line = raw.TrimEnd();
                    if (!EventLine.IsMatch(line) && !More.IsMatch(line) && !CrashLogText.IsCode(line)) continue;
                    if (run.Filter.Words(line) is { } safe) kept.Add("  " + Cut(safe));
                }
            }
        }
        foreach (var e in Events(run, "System", $"*[System[(EventID=4101 or EventID=2004 or EventID=153 or EventID=13 or EventID=14) and {since}]]"))
        {
            if (e.Provider == "Display" || e.Provider == "nvlddmkm")
            {
                record.GpuReset = true;
                kept.Add($"{e.Time} the graphics driver stopped or reported an error (event {e.Id}, {e.Provider})");
            }
            else if (e.Id == 2004 && e.Provider.Contains("Resource-Exhaustion", StringComparison.Ordinal)) kept.Add($"{e.Time} Windows ran short of memory");
        }
        return kept;
    }

    sealed record WindowsEvent(int Id, string Provider, string Time, List<(string Name, string Value)> Data);

    static List<WindowsEvent> Events(Input run, string log, string query)
    {
        var list = new List<WindowsEvent>();
        string text = run.Tool("wevtutil", new[] { "qe", log, "/q:" + query, "/f:xml", "/rd:true", "/c:20" });
        if (string.IsNullOrWhiteSpace(text)) return list;
        XElement root;
        // the tool writes one <Event> after another with no root; a message may hold characters XML does not allow
        try { root = XElement.Parse("<r>" + string.Concat(text.Where(System.Xml.XmlConvert.IsXmlChar)) + "</r>"); }
        catch (System.Xml.XmlException) { return list; }
        foreach (var e in root.Elements())
        {
            var system = Child(e, "System");
            if (system == null || !int.TryParse(Child(system, "EventID")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int id)) continue;
            string time = Child(system, "TimeCreated")?.Attribute("SystemTime")?.Value ?? "";
            time = DateTime.TryParse(time, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t) ? Time(t) : "";
            var data = Child(e, "EventData")?.Elements().Where(d => d.Name.LocalName == "Data").Select(d => ((string)d.Attribute("Name") ?? "", d.Value)).ToList();
            list.Add(new WindowsEvent(id, (string)Child(system, "Provider")?.Attribute("Name") ?? "", time, data ?? new()));
        }
        return list;
    }

    static XElement Child(XElement e, string name) => e.Elements().FirstOrDefault(c => c.Name.LocalName == name);

    /// <summary>Application Error 1000: newer systems name its values, older ones give them in the same fixed order.</summary>
    static (int Pid, string Code, string Module, string Offset)? FaultOf(WindowsEvent e)
    {
        string Value(string name, int index)
        {
            foreach (var d in e.Data) if (d.Name == name) return d.Value.Trim();
            return index < e.Data.Count && e.Data[index].Name.Length == 0 ? e.Data[index].Value.Trim() : "";
        }
        static string Hex(string s) => (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? s[2..] : s).ToLowerInvariant();
        string code = Hex(Value("ExceptionCode", 6)), offset = Hex(Value("FaultingOffset", 7)), pid = Hex(Value("ProcessId", 8));
        if (!int.TryParse(pid, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int id) || !code.All(char.IsAsciiHexDigit) || !offset.All(char.IsAsciiHexDigit)) return null;
        return (id, code, Path.GetFileName(Value("ModuleName", 3).Replace('\\', '/')), offset);
    }

    // ---- the system tools ----

    static readonly TimeSpan ToolTime = TimeSpan.FromSeconds(10);

    /// <summary>Runs a tool of the system and returns what it wrote, or null.</summary>
    public static string RunTool(string name, string[] args)
    {
        try
        {
            // Windows looks for a bare name beside the game and in the current folder first
            if (OperatingSystem.IsWindows()) name = Path.Combine(System.Environment.SystemDirectory, name + ".exe");
            var psi = new ProcessStartInfo(name) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in args) psi.ArgumentList.Add(a);
            psi.Environment["LC_ALL"] = "C";   // the words the parsers know
            psi.Environment.Remove("LD_LIBRARY_PATH");   // a launcher's libraries are not for a system tool
            psi.Environment.Remove("LD_PRELOAD");
            using var p = Process.Start(psi);
            if (p == null) return null;
            Task<string> output = p.StandardOutput.ReadToEndAsync(), errors = p.StandardError.ReadToEndAsync();
            if (!Task.WaitAll(new Task[] { output, errors }, ToolTime))
            {
                p.Kill();
                return null;
            }
            return output.Result;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or AggregateException) { return null; }
    }

    /// <summary>Whether this system's crash records come from systemd.</summary>
    public static bool KeepsRecords()
    {
        try { return OperatingSystem.IsLinux() && File.ReadAllText("/proc/sys/kernel/core_pattern").Contains("systemd-coredump", StringComparison.Ordinal); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>When the computer was started (UTC), or null.</summary>
    public static DateTime? BootTime()
    {
        if (OperatingSystem.IsWindows()) return DateTime.UtcNow - TimeSpan.FromMilliseconds(System.Environment.TickCount64);
        try
        {
            foreach (var line in File.ReadLines("/proc/stat"))
                if (line.StartsWith("btime ", StringComparison.Ordinal) && long.TryParse(line.AsSpan(6), NumberStyles.None, CultureInfo.InvariantCulture, out long s))
                    return DateTimeOffset.FromUnixTimeSeconds(s).UtcDateTime;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }
}
