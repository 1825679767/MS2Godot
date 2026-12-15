using System.Threading;
using Godot;

namespace Ms2Godot.Tests;

/// <summary>A compositor effect before the bloom's: while armed, the next frame's render callback tells the main thread
/// it is inside the frame and waits until the main thread lets it go.</summary>
public partial class PassFirstFrameGate : CompositorEffect
{
    public readonly ManualResetEventSlim Entered = new(false), Release = new(false);
    public volatile bool Armed, SameThread;
    public int MainThread;
    public PassFirstFrameGate() { EffectCallbackType = EffectCallbackTypeEnum.PreTransparent; }
    public override void _RenderCallback(int effectCallbackType, RenderData renderData)
    {
        if (!Armed) return;
        Armed = false;
        if (System.Environment.CurrentManagedThreadId == MainThread) { SameThread = true; Entered.Set(); return; }
        Entered.Set();
        Release.Wait(3000);
    }
}
