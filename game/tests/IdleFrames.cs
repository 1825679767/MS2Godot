using System;
using System.Threading.Tasks;
using Godot;

namespace Ms2Godot.Tests;

/// <summary>What a frame allocates in which nothing happens. A slow frame runs more than one physics step and a fast one none, and
/// each step has bytes of its own, so only frames with exactly one step count.</summary>
public static class IdleFrames
{
    /// <summary>The lowest tenth of <paramref name="frames"/> frames, in bytes of the main thread.</summary>
    public static async Task<long> Bytes(Node node, int frames)
    {
        int most = Engine.MaxPhysicsStepsPerFrame;
        Engine.MaxPhysicsStepsPerFrame = 1;
        try
        {
            var each = new long[frames];
            int kept = 0;
            for (int tried = 0; kept < frames && tried < frames * 20; tried++)
            {
                ulong step = Engine.GetPhysicsFrames();
                long at = GC.GetAllocatedBytesForCurrentThread();
                await node.ToSignal(node.GetTree(), SceneTree.SignalName.ProcessFrame);
                long bytes = GC.GetAllocatedBytesForCurrentThread() - at;
                if (Engine.GetPhysicsFrames() - step == 1) each[kept++] = bytes;
            }
            if (kept == 0) throw new InvalidOperationException("no frame with one physics step");
            Array.Sort(each, 0, kept);
            return each[kept / 10];
        }
        finally { Engine.MaxPhysicsStepsPerFrame = most; }
    }
}
