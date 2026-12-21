using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Video;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/movie_start_cost.tscn, game data) of what starting a movie costs the main thread. A job change's quest
/// reload opens the learning quest dialog (UILearningQuestDialog), whose guide video (table/learningquest.xml's movie, played as
/// "Common/{movie}.usm" by the dialog's VideoPlayer) the HUD starts through VideoPlayerNode.Play in the same frame; reading the whole
/// file there took 150-200 ms of that frame. With the largest of the table's movies:
/// - Play returns at once (at most 10 ms, 64 KB allocated on the main thread) and the read runs on a worker;
/// - no frame from Play until the picture shows, and 10 frames after it, allocates over 512 KB or takes over 50 ms on the main thread;
/// - the movie that starts is the file's (its size as a direct read gives it); playing the same movie again while it is read keeps that read;
/// - a movie stopped while it is read never starts, and a name the movie archives do not have returns false.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class MovieStartCostCheck : Node
{
    const double PlayMs = 10, FrameMs = 50;
    const long PlayBytes = 64 << 10, FrameBytes = 512 << 10;
    readonly System.Collections.Generic.List<string> fails = new();
    PackSet packs;
    VideoPlayerNode player, stopped;
    string url;
    int width, height, stage, frame, shownFrames;
    ulong stoppedAt;
    long lastTs, lastAlloc;
    double worstMs; long worstBytes;
    readonly ulong startMs = Time.GetTicksMsec();

    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _Ready()
    {
        packs = PackSet.Shared(Settings.DataDir);
        var table = System.Xml.Linq.XDocument.Load(new System.IO.MemoryStream(packs.Read("Xml", "table/learningquest.xml")));
        int largest = 0;
        foreach (string movie in table.Descendants().Select(e => (string)e.Attribute("movie")).Where(m => !string.IsNullOrEmpty(m)).Distinct())
        {
            string entry = packs.FindByFileName("Resource/Movie/Common", movie + ".usm");
            if (entry == null) continue;
            int size = packs.Read("Resource/Movie/Common", entry).Length;
            if (size > largest) { largest = size; url = $"Common/{movie}.usm"; }
        }
        if (url == null) { Check(false, "table/learningquest.xml names no movie the Common archive has"); Finish(); return; }
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp(), a0 = System.GC.GetAllocatedBytesForCurrentThread();
        var direct = VideoPlayerNode.Load(packs, url);
        double readMs = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        width = direct.Width; height = direct.Height;
        GD.Print($"movie start cost: {url}, {largest / 1024} KB, {width}x{height}; its read, unXOR and demux: {readMs:F1} ms, {(System.GC.GetAllocatedBytesForCurrentThread() - a0) / 1024} KB");
    }

    public override void _Process(double delta)
    {
        if (url == null) return;
        if (Time.GetTicksMsec() - startMs > 60_000) { Check(false, $"timed out at stage {stage}"); Finish(); return; }
        long now = System.Diagnostics.Stopwatch.GetTimestamp(), alloc = System.GC.GetAllocatedBytesForCurrentThread();
        if (stage == 1)
        {
            // the frame just ended: from this check's last _Process to now, the player's _Process included
            double ms = System.Diagnostics.Stopwatch.GetElapsedTime(lastTs, now).TotalMilliseconds;
            long bytes = alloc - lastAlloc;
            worstMs = System.Math.Max(worstMs, ms); worstBytes = System.Math.Max(worstBytes, bytes);
            if (ms > FrameMs || bytes > FrameBytes) Check(false, $"frame {frame} after Play: {ms:F1} ms, {bytes / 1024} KB on the main thread");
            frame++;
            if (player.Video != null && ++shownFrames > 10) Stage2();
        }
        else if (stage == 2)
        {
            if (Time.GetTicksMsec() - stoppedAt > 3000)      // well past the read
            {
                Check(stopped.Video == null && !stopped.Playing, "a movie stopped while it was read started");
                Finish();
                return;
            }
        }
        else if (++frame == 5)
        {
            AddChild(player = new VideoPlayerNode());
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp(), a0 = System.GC.GetAllocatedBytesForCurrentThread();
            bool ok = player.Play(packs, url, true);
            double ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            long bytes = System.GC.GetAllocatedBytesForCurrentThread() - a0;
            GD.Print($"movie start cost: Play {ms:F2} ms, {bytes / 1024.0:F1} KB on the main thread, {(player.Video == null ? "still reading" : "started")}");
            Check(ok && player.Playing, "Play returned false or does not play");
            Check(ms <= PlayMs, $"Play took {ms:F1} ms on the main thread (bound {PlayMs} ms)");
            Check(bytes <= PlayBytes, $"Play allocated {bytes / 1024} KB on the main thread (bound {PlayBytes >> 10} KB)");
            var reading = player.LoadingTask;
            Check(reading != null && player.Play(packs, url, true) && player.LoadingTask == reading, "playing the same movie again restarted its read");
            stage = 1; frame = 0;
            now = System.Diagnostics.Stopwatch.GetTimestamp(); alloc = System.GC.GetAllocatedBytesForCurrentThread();
        }
        lastTs = now; lastAlloc = alloc;
    }

    void Stage2()
    {
        Check(player.Video.Width == width && player.Video.Height == height, $"the movie started at {player.Video.Width}x{player.Video.Height}, the file is {width}x{height}");
        GD.Print($"movie start cost: picture after {frame} frames, worst frame {worstMs:F1} ms, {worstBytes / 1024} KB");
        player.Stop();
        Check(!player.Playing && player.Video == null, "Stop left the movie playing");
        Check(!player.Play(packs, "Common/no_such_movie_here.usm", false) && !player.Playing, "a missing movie returned true or plays");
        Check(player.LastWarning != null, "a missing movie was not reported");
        // an empty name (a kind 1 side popup without a movie): the client's open of the bare movie folder fails without a log
        Check(!player.Play(packs, "", false) && !player.Playing, "an empty movie name returned true or plays");
        Check(player.LastWarning == null, $"an empty movie name warned: {player.LastWarning}");
        AddChild(stopped = new VideoPlayerNode());
        stopped.Play(packs, url, false);
        stopped.Stop();
        stoppedAt = Time.GetTicksMsec();
        stage = 2;
    }

    void Finish()
    {
        foreach (var f in fails) GD.Print("movie start cost: FAIL " + f);
        GD.Print("movie start cost: " + (fails.Count == 0 ? "OK" : $"FAIL {fails.Count}"));
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
        SetProcess(false);
    }
}
