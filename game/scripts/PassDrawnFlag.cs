using Godot;

namespace Ms2Godot;

/// <summary>Whether a pass's target is drawn in the frame the render thread is drawing, kept on the render thread.
/// The main thread changes a pass's state while the render thread is still drawing the previous frame (a separate render
/// thread), so a flag set on the main thread reaches that frame too, whose commands still have the target idle and not drawn;
/// read there, the target's old (empty) contents go into the picture. Set through the server's command queue, this flag
/// changes between the same commands that turn the target's drawing on and off. With no separate render thread the call
/// runs at once. The two calls are made once.</summary>
public sealed class PassDrawnFlag
{
    volatile bool drawn;
    readonly Callable on, off;

    public PassDrawnFlag()
    {
        on = Callable.From(On);
        off = Callable.From(Off);
    }

    void On() => drawn = true;
    void Off() => drawn = false;

    /// <summary>Render thread: whether the target is drawn in this frame.</summary>
    public bool Drawn => drawn;

    /// <summary>Main thread, after the commands that make the target drawn (size, update mode).</summary>
    public void QueueOn() => RenderingServer.CallOnRenderThread(on);

    /// <summary>Main thread, before the commands that stop the target being drawn (update mode, idle size).</summary>
    public void QueueOff() => RenderingServer.CallOnRenderThread(off);
}
