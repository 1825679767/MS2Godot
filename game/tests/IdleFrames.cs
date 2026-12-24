using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>What a frame allocates in which nothing happens. A frame runs as many physics steps and rounds of the HUD's movies as its time
/// reached, none after a fast one and two after a slow one, and each has bytes of its own. So only frames with exactly one physics step
/// count, and of those the ones with one round: about as many movie frames as the middle one has (not exactly, since a few movies run at
/// another rate).</summary>
public static class IdleFrames
{
    /// <summary>The lowest tenth of such frames out of <paramref name="frames"/> with one physics step, in bytes of the main thread.</summary>
    public static async Task<long> Bytes(Node node, int frames)
    {
        int most = Engine.MaxPhysicsStepsPerFrame;
        Engine.MaxPhysicsStepsPerFrame = 1;
        try
        {
            var kept = new List<(long Ticks, long Bytes)>(frames);
            for (int tried = 0; kept.Count < frames && tried < frames * 20; tried++)
            {
                ulong step = Engine.GetPhysicsFrames();
                long ticks = As3View.Ticks, at = GC.GetAllocatedBytesForCurrentThread();
                await node.ToSignal(node.GetTree(), SceneTree.SignalName.ProcessFrame);
                long bytes = GC.GetAllocatedBytesForCurrentThread() - at;
                if (Engine.GetPhysicsFrames() - step == 1) kept.Add((As3View.Ticks - ticks, bytes));
            }
            if (kept.Count == 0) throw new InvalidOperationException("no frame with one physics step");
            long usual = kept.Select(f => f.Ticks).Order().ElementAt(kept.Count / 2);
            var each = kept.Where(f => f.Ticks * 2 >= usual && f.Ticks * 2 <= usual * 3).Select(f => f.Bytes).Order().ToArray();
            return each[each.Length / 10];
        }
        finally { Engine.MaxPhysicsStepsPerFrame = most; }
    }
}
