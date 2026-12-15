using System;
using System.Threading.Tasks;
using Godot;

namespace Ms2Godot;

/// <summary>
/// The wait for a frame that holds what the scene is now: a viewport just made, canvas layers just hidden. The render
/// thread is separate (project setting rendering/driver/threads/thread_model), and there RenderingServer.FramePostDraw
/// is no sign of such a frame: the render thread's draw ends by deferring the post-draw steps to the main thread
/// (RenderingServerDefault::_draw, rendering_server_default.cpp), so the signal that comes next can be an earlier
/// frame's, queued before the change. A read of a render target at that signal took a frame without it: a SubViewport
/// made that frame had never been drawn, and its texture showed whatever freed video memory held (after a field was
/// torn down, pieces of old UI atlas pages: GitHub issue #172). The main thread counts a frame in Engine.GetFramesDrawn
/// when it queues the frame's draw (Main::iteration, right after RenderingServer::draw), so once that count has passed
/// its value at the change, a frame with the change is queued, and a texture read (a synchronous rendering server call,
/// run after every queued command) returns it drawn.
/// </summary>
public static class DrawnFrame
{
    /// <summary>
    /// Runs <paramref name="then"/> once at a process frame: false when no window can draw (headless or minimized:
    /// Godot draws no frame, so a wait for one would never end; asked first, since a minimized window can still count
    /// a frame drawn for pending resource uploads, Main::iteration, without drawing the window), else true once a frame
    /// queued after this call is on its way. Godot also skips the draw in low-processor mode with nothing changed, or
    /// with the render loop disabled; neither is used by the game. Returns the cancel: <paramref name="then"/> does not
    /// run after it. A caller whose node can be freed during the wait checks it is still valid when this runs.
    /// </summary>
    public static Action After(SceneTree tree, Action<bool> then)
    {
        long at = Engine.GetFramesDrawn();
        bool done = false;
        void Cancel()
        {
            if (done) return;
            done = true;
            tree.ProcessFrame -= Process;
        }
        void Process()
        {
            bool canDraw = DisplayServer.WindowCanDraw();
            if (canDraw && Engine.GetFramesDrawn() <= at) return;
            Cancel();
            then(canDraw);
        }
        tree.ProcessFrame += Process;
        return Cancel;
    }

    /// <summary>
    /// <see cref="After"/> as a task: false when no window can draw, else true once a frame queued after the call is on its
    /// way. It resumes through the scene tree, not the caller: a caller node freed during the wait is not disconnected,
    /// so the caller checks IsInstanceValid(this) before it touches itself.
    /// </summary>
    public static async Task<bool> Next(SceneTree tree)
    {
        long at = Engine.GetFramesDrawn();
        while (true)
        {
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            if (!DisplayServer.WindowCanDraw()) return false;
            if (Engine.GetFramesDrawn() > at) return true;
        }
    }
}
