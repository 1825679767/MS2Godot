using System;
using Godot;

namespace Ms2Godot;

/// <summary>
/// Runs the finalizers of the engine objects' C# wrappers that are already unreachable at the quit, while the engine is
/// still up (autoload, listed first). A wrapper's finalizer calls into the engine (GodotObject.~GodotObject -> Dispose(false)
/// -> godotsharp_internal_object_get_associated_gchandle, GodotObject.base.cs:98-124). The engine's own shutdown pass
/// disposes only the wrappers whose weak reference still resolves (DisposablesTracker.cs:46-49), from
/// CSharpLanguage::finish (csharp_script.cpp:146) inside Main::cleanup. So a wrapper the GC had found dead but not yet
/// finalized was skipped there, and its finalizer later ran on the .NET finalizer thread into the freed C# language and
/// crashed the exit (SIGSEGV, exit 139: one field run in 24, two Images and an ImageTexture pending).
/// The tree's children leave it last-first, each before its own _exit_tree (node.cpp:421-427), so the first autoload's
/// <see cref="_ExitTree"/> runs after every other node's, still before Main::cleanup frees anything.
/// It also writes the worker threads' log lines on the main thread (<see cref="EngineCalls"/>) and closes their queue there,
/// and frees the shared gamma conversion's render device ids (<see cref="Ms2Bloom.ReleaseGammaOut"/>). Its exit is the clean
/// quit's mark for the crash report (<see cref="CrashReport.CleanExit"/>); on Android the app's pause and resume take the mark
/// away and back (<see cref="CrashReport.Pause"/>), since the system ends a paused app without a quit.
/// </summary>
public partial class QuitFinalizers : Node
{
    public override void _EnterTree()
    {
        EngineCalls.Open();
        CrashReport.Begin();   // the run's mark for the crash report, first thing in the game's own start
        Ms2.Net.Packets.GuildMessage.Warning = EngineCalls.Warn;
        Ms2.Formats.World.GameStrings.Warning = EngineCalls.Warn;   // a translation file left out (any thread)
        AddChild(new AlphaSortGuard { Name = nameof(AlphaSortGuard) });   // the main window's world
        ProcessMode = ProcessModeEnum.Always;   // a paused tree still writes the workers' lines
    }

    public override void _Process(double delta)
    {
        CrashReport.Beat();
        EngineCalls.Drain();
    }

    // the engine sends the application pause and resume on Android and iOS only; the check keeps the desktop path explicit
    public override void _Notification(int what)
    {
        if (!OperatingSystem.IsAndroid()) return;
        if (what == NotificationApplicationPaused) CrashReport.Pause();
        else if (what == NotificationApplicationResumed) CrashReport.Resume();
    }

    // the engine takes the root's first node's focused element as the window's focus when no Control holds the GUI focus
    // (Window::get_focused_accessibility_element): the screen reader's focused control, while it reads a window
    public override Rid _GetFocusedAccessibilityElement() =>
        Ui.ScreenReaderLayer.FocusedElement(out var id) ? id : GetAccessibilityElement();

    public override void _ExitTree()
    {
        CrashReport.CleanExit();   // the clean quit: no crash report on the next launch
        GameTts.Stop();
        DiscordPresence.Shutdown();
        EngineCalls.Close();
        // the UI views' shared gamma conversion (Ms2Bloom.GammaOut) frees its device ids on the render thread; wait for it
        // here, while the C# side the queued call runs in is still up
        Ms2Bloom.ReleaseGammaOut();
        RenderingServer.ForceSync();
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }
}
