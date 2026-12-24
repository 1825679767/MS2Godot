using Godot;
using Ms2.Formats.Options;

namespace Ms2Godot;

/// <summary>
/// The idle frame cap in the running game (<see cref="IdleFrameCap"/>): listens for input on the main window while the option
/// is on, looks once a second whether anything goes on, and has <see cref="RendererSettings.SetIdle"/> put the low cap in force
/// or take it off. The first input takes it off in the frame it arrives in.
/// </summary>
public partial class IdleFrameCapHost : Node
{
    /// <summary>A stick or trigger moved less than this is at rest: worn pads report small values all the time.</summary>
    const float AxisRest = 0.25f;

    IdleFrameCap cap;
    Window window;
    bool listening;
    /// <summary>The test's clock in milliseconds; null = the engine's.</summary>
    internal static System.Func<long> TestClock;
    static IdleFrameCapHost instance;
    internal static bool IsIdle => instance?.cap.Idle == true;

    public static void Ensure(Node parent)
    {
        if (instance != null && IsInstanceValid(instance)) return;
        instance = new IdleFrameCapHost { Name = "IdleFrameCap", ProcessMode = ProcessModeEnum.Always };
        parent.AddChild(instance);
    }

    static long Now => TestClock?.Invoke() ?? (long)Time.GetTicksMsec();

    public override void _Ready()
    {
        cap = new IdleFrameCap(Now);
        window = GetTree().Root;
        var timer = new Godot.Timer { WaitTime = 1, Autostart = true, IgnoreTimeScale = true };
        timer.Timeout += Look;
        AddChild(timer);
    }

    public override void _ExitTree()
    {
        Listen(false);
        RendererSettings.SetIdle(false);
        if (instance == this) instance = null;
    }

    void Listen(bool on)
    {
        if (listening == on) return;
        listening = on;
        if (on) window.WindowInput += OnInput;
        else window.WindowInput -= OnInput;
    }

    void OnInput(InputEvent e)
    {
        if (e is InputEventJoypadMotion axis && Mathf.Abs(axis.AxisValue) < AxisRest) return;
        Wake();
    }

    void Wake()
    {
        if (cap.Wake(Now)) RendererSettings.SetIdle(false);
    }

    internal void Look()
    {
        int minutes = Settings.IdleFrameCap;
        if (minutes > 0 && !listening) Wake();   // just switched on: the wait starts now
        Listen(minutes > 0);
        if (minutes <= 0 && !cap.Idle) return;
        if (cap.Check(Now, minutes, minutes > 0 && Busy())) RendererSettings.SetIdle(cap.Idle);
    }

    /// <summary>Whether something goes on that needs the full rate although nobody touches anything.</summary>
    bool Busy() =>
        Input.IsAnythingPressed()   // a held key repeats no event on every system
        || Flow.GameFlow.IsLoading
        || Net.LiveSession.Instance?.Busy == true   // logging in: the box that counts the players in front
        || (GetTree().CurrentScene as Ui.HudScene)?.SomethingGoesOn(cap) == true;
}
