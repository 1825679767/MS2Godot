using System.Globalization;
using System.Text;

namespace Ms2.Ui.Hud;

/// <summary>
/// Opt-in daily plain-text chat logger (off by default, matching retail where only GM /ChatLog dumps a snapshot in
/// UIMessengerBrowser::DumpChatLog @0x141a26680, uimessenger.cpp:3653). Buffers chat lines on a dedicated background
/// thread, strips HTML markup, prepends local [HH:MM:SS] timestamps, writes UTF-8 lines to &lt;dir&gt;/YYYY-MM-DD.log,
/// and enforces a per-day byte cap.
/// </summary>
public sealed class ChatFileLogger : IDisposable
{
    public const long DefaultMaxFileBytes = 10L * 1024 * 1024;
    public const int DefaultMaxQueue = 4096;

    static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

    readonly string directory;
    readonly long maxFileBytes;
    readonly int maxQueue;
    readonly object sync = new();
    readonly Queue<(DateTime Time, string Html)> queue = new();

    Thread worker;
    bool enabled;
    bool stopping;
    bool disposed;
    int flushRequested;
    int flushCompleted;
    int lastWriteThreadId;

    /// <summary>Directory holding daily YYYY-MM-DD.log files.</summary>
    public string DirectoryPath => directory;

    /// <summary>Whether logging is active (off by default). Turning it on or off takes effect immediately.</summary>
    public bool Enabled
    {
        get => Volatile.Read(ref enabled);
        set => Volatile.Write(ref enabled, value);
    }

    /// <summary>Managed thread id that performed the last file write (0 until a write runs; used by tests to verify off-main-thread I/O).</summary>
    public int LastWriteThreadId => Volatile.Read(ref lastWriteThreadId);

    public ChatFileLogger(string directory, long maxFileBytes = DefaultMaxFileBytes, int maxQueue = DefaultMaxQueue)
    {
        if (string.IsNullOrWhiteSpace(directory)) throw new ArgumentException("Chat log directory is required.", nameof(directory));
        this.directory = directory;
        this.maxFileBytes = Math.Max(1, maxFileBytes);
        this.maxQueue = Math.Max(1, maxQueue);
    }

    /// <summary>Queues a chat HTML line for off-thread plain-text logging. Returns immediately with zero allocations when disabled.</summary>
    public void Enqueue(DateTime localTime, string html)
    {
        if (!Volatile.Read(ref enabled) || string.IsNullOrEmpty(html)) return;
        lock (sync)
        {
            if (stopping || disposed || !enabled) return;
            if (queue.Count >= maxQueue) return;
            queue.Enqueue((localTime, html));
            if (worker == null)
            {
                worker = new Thread(WorkerLoop) { IsBackground = true, Name = "Ms2ChatFileLogger" };
                worker.Start();
            }
            Monitor.PulseAll(sync);
        }
    }

    /// <summary>Waits until all lines enqueued so far have been written and flushed by the background thread.</summary>
    public void Flush(int timeoutMs = 5000)
    {
        lock (sync)
        {
            if (worker == null || disposed) return;
            int target = ++flushRequested;
            Monitor.PulseAll(sync);
            long deadline = Environment.TickCount64 + timeoutMs;
            while (flushCompleted < target && !stopping)
            {
                int left = (int)(deadline - Environment.TickCount64);
                if (left <= 0) break;
                Monitor.Wait(sync, left);
            }
        }
    }

    /// <summary>Returns the daily log path for <paramref name="localDate"/>.</summary>
    public string PathForDay(DateTime localDate) =>
        Path.Combine(directory, localDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".log");

    /// <summary>Formats one chat HTML line as "[HH:MM:SS] &lt;plain text&gt;", or "" when no text remains after stripping tags.</summary>
    public static string FormatLine(DateTime localTime, string html)
    {
        string plain = StripHtml(html);
        if (plain.Length == 0) return "";
        return $"[{localTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture)}] {plain}";
    }

    /// <summary>Strips HTML tags, decodes basic HTML entities, folds line breaks to spaces, and trims.</summary>
    public static string StripHtml(string html)
    {
        if (string.IsNullOrEmpty(html)) return "";
        var sb = new StringBuilder(html.Length);
        bool inTag = false;
        char quote = '\0';
        for (int i = 0; i < html.Length; i++)
        {
            char c = html[i];
            if (inTag)
            {
                if (quote != '\0') { if (c == quote) quote = '\0'; }
                else if (c is '\'' or '"') quote = c;
                else if (c == '>') inTag = false;
                continue;
            }
            if (c == '<') { inTag = true; quote = '\0'; continue; }
            if (c is '\r' or '\n') { sb.Append(' '); continue; }
            if (c == '&')
            {
                int semi = html.IndexOf(';', i + 1);
                if (semi > i && semi - i <= 8)
                {
                    var ent = html.AsSpan(i + 1, semi - i - 1);
                    char? decoded = ent switch
                    {
                        _ when ent.Equals("lt", StringComparison.OrdinalIgnoreCase) => '<',
                        _ when ent.Equals("gt", StringComparison.OrdinalIgnoreCase) => '>',
                        _ when ent.Equals("amp", StringComparison.OrdinalIgnoreCase) => '&',
                        _ when ent.Equals("quot", StringComparison.OrdinalIgnoreCase) => '"',
                        _ when ent.Equals("apos", StringComparison.OrdinalIgnoreCase) => '\'',
                        _ when ent.Equals("nbsp", StringComparison.OrdinalIgnoreCase) => ' ',
                        _ => null,
                    };
                    if (decoded is char d) { sb.Append(d); i = semi; continue; }
                }
            }
            sb.Append(c);
        }
        return sb.ToString().Trim();
    }

    void WorkerLoop()
    {
        var batch = new List<(DateTime Time, string Html)>(32);
        while (true)
        {
            int targetFlush;
            bool exitAfter;
            lock (sync)
            {
                while (queue.Count == 0 && !stopping && flushCompleted >= flushRequested)
                    Monitor.Wait(sync);
                while (queue.Count > 0) batch.Add(queue.Dequeue());
                targetFlush = flushRequested;
                exitAfter = stopping;
            }

            if (batch.Count > 0)
            {
                WriteBatch(batch);
                batch.Clear();
            }

            lock (sync)
            {
                if (flushCompleted < targetFlush)
                {
                    flushCompleted = targetFlush;
                    Monitor.PulseAll(sync);
                }
                if (exitAfter && queue.Count == 0) return;
            }
        }
    }

    void WriteBatch(List<(DateTime Time, string Html)> batch)
    {
        try
        {
            Directory.CreateDirectory(directory);
            int i = 0;
            while (i < batch.Count)
            {
                var day = batch[i].Time.Date;
                string path = PathForDay(day);
                long existing = File.Exists(path) ? new FileInfo(path).Length : 0;
                long remaining = maxFileBytes - existing;
                var sb = new StringBuilder();
                while (i < batch.Count && batch[i].Time.Date == day)
                {
                    string line = FormatLine(batch[i].Time, batch[i].Html);
                    i++;
                    if (line.Length == 0 || remaining <= 0) continue;
                    string entry = line + "\n";
                    int bytes = Utf8NoBom.GetByteCount(entry);
                    if (bytes > remaining) { remaining = 0; continue; }
                    sb.Append(entry);
                    remaining -= bytes;
                }
                if (sb.Length == 0) continue;
                using var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
                byte[] data = Utf8NoBom.GetBytes(sb.ToString());
                fs.Write(data, 0, data.Length);
                fs.Flush();
                Volatile.Write(ref lastWriteThreadId, Environment.CurrentManagedThreadId);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        Thread w;
        lock (sync)
        {
            if (disposed) return;
            stopping = true;
            w = worker;
            Monitor.PulseAll(sync);
        }
        w?.Join(5000);
        lock (sync)
        {
            disposed = true;
            worker = null;
            Monitor.PulseAll(sync);
        }
    }
}
