using System.Diagnostics;
using System.IO;
using Godot;

namespace Ms2Godot.Net;

/// <summary>
/// MS2_LIVE_PATH_TRACE=&lt;file&gt; (live runs only): each frame the own player, every other player as drawn and every npc as
/// drawn are written to a binary file, one 32-byte row each: the machine's monotonic clock in ms (double, shared by every
/// client on the machine), the kind (0 own, 1 other player, 2 npc, 3 a record read, see <see cref="Event"/>), the object id, the Godot position (3 floats) and the
/// drawn facing (the visual's yaw, radians). Two
/// clients on one machine give a sender's path and the path another client draws of it on the same clock, which is how
/// the live smoothing numbers are measured. Nothing is written without the hook.
/// </summary>
static class LivePathTrace
{
    static readonly BinaryWriter writer = Open();
    public static bool On => writer != null;
    static double frameMs;
    static int frames;

    static BinaryWriter Open()
    {
        string path = TestHooks.Env(Hook.LIVE_PATH_TRACE);
        return string.IsNullOrEmpty(path) ? null : new BinaryWriter(new FileStream(path, FileMode.Create, System.IO.FileAccess.Write, FileShare.Read, 1 << 16));
    }

    /// <summary>The frame's clock, read once before its rows.</summary>
    public static void Frame()
    {
        frameMs = Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;
        if (++frames % 240 == 0) writer.Flush();   // a run is stopped, not closed: at most a few seconds of rows are lost
    }

    public static void Row(int kind, int id, Vector3 at, float yaw) => Write(frameMs, kind, id, at, yaw);

    /// <summary>A row stamped now (not at the frame's start): kind 3 = a record read for another player (x its time,
    /// y its state, z 1 when it moves; the last float the playout delay in s).</summary>
    public static void Event(int kind, int id, Vector3 at, float yaw) => Write(Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency, kind, id, at, yaw);

    static void Write(double ms, int kind, int id, Vector3 at, float yaw)
    {
        writer.Write(ms);
        writer.Write(kind);
        writer.Write(id);
        writer.Write(at.X);
        writer.Write(at.Y);
        writer.Write(at.Z);
        writer.Write(yaw);
    }
}
