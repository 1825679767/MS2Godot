using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using Ms2.Audio;

namespace Ms2Godot;

/// <summary>
/// The waves decoded on the main thread at their play (<see cref="SafeDecode.Decode(SoundClip)"/>): a kept wave's first play,
/// or each play of a wave decoded for that play only. The live check logs each with its bank and time and sums them by bank
/// (<see cref="Report"/>); outside it this is the plain decode.
/// </summary>
static class PlayDecodes
{
    static readonly Dictionary<string, (int Count, double Ms, double Max)> byBank = new();

    /// <summary>The main thread's decodes so far, for the checks.</summary>
    internal static int Count;

    /// <summary>The decode of <paramref name="clip"/> for a play (<paramref name="where"/>: "3d", "footstep", ...).</summary>
    public static Pcm16 Decode(SoundClip clip, string where)
    {
        Count++;
        if (!Ms2Godot.Net.LiveSession.LiveCheck) return SafeDecode.Decode(clip);
        long t0 = Stopwatch.GetTimestamp();
        var pcm = SafeDecode.Decode(clip);
        double ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        string bank = clip.BankFile ?? "-";
        byBank.TryGetValue(bank, out var sum);
        byBank[bank] = (sum.Count + 1, sum.Ms + ms, System.Math.Max(sum.Max, ms));
        GD.Print($"audio: play decode {where} {bank} {clip.Name} {ms:F2} ms");
        return pcm;
    }

    /// <summary>The live check's sums by bank since the last report, then cleared.</summary>
    public static void Report(string when)
    {
        if (!Ms2Godot.Net.LiveSession.LiveCheck) return;
        foreach (var (bank, s) in byBank)
            GD.Print($"audio: play decodes {when} {bank} n {s.Count} total {s.Ms:F1} ms max {s.Max:F1} ms");
        byBank.Clear();
    }
}
