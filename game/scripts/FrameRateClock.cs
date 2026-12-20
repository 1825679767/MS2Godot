using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot;

/// <summary>
/// Ticks the process frame rate meter (<see cref="FrameRateMeter.Process"/>) every frame from start-up (autoload), as
/// CMainSystem::OnTick counts frames whatever the scene (mainsystem.cpp:540-561). It lives across scene changes, so the
/// frame rate dialog opened at game entry shows the rate already counted at login and through the load. It runs while
/// paused and first in the frame, before the scene reads the rate.
/// </summary>
public partial class FrameRateClock : Node
{
    public override void _Ready()
    {
        UiCode.ApplyGcLatency();                                        // first, before the game allocates much
        GD.Print(StartupDisplay.Read(GetWindow()));               // the window the engine opened, before anything changed it
        ProcessMode = ProcessModeEnum.Always;
        ProcessPriority = int.MinValue;
        if (StallRecorder.Enabled) AddChild(new StallRecorder());     // diagnostic, off unless MS2_STALL is set
        if (FirstUseCensus.Enabled) AddChild(new FirstUseCensus());     // diagnostic, off unless MS2_FIRSTUSE is set
        GcRecorder.Start();                                             // diagnostic, off unless MS2_GCLOG is set
        if (MemProbe.Enabled) AddChild(new MemProbe());                 // diagnostic, off unless MS2_MEMPROBE is set
    }

    /// <summary>The scene time the field and character shaders run their controllers on: the client's game clock
    /// (<see cref="SceneClock"/>), the scaled process steps summed from start-up, each cut to 0.25 s and never wrapped, handed
    /// to the shaders as the ms2_scene_time global every process frame, as a float as the client's scene update reads it.
    /// The shaders read it instead of TIME, which moves only on frames the renderer draws (a minimised window draws none),
    /// so the C# side reading this value (the traced signal lamps) stays in phase with the lens it follows.</summary>
    public static float ShaderTime => (float)shaderTime;
    static double shaderTime;
    static readonly StringName SceneTime = "ms2_scene_time";

    public override void _Process(double delta)
    {
        shaderTime = SceneClock.Advance(shaderTime, delta);
        RenderingServer.GlobalShaderParameterSet(SceneTime, (float)shaderTime);
        FrameRateMeter.Process.Tick(Time.GetTicksUsec() / 1_000_000.0);
        GcRecorder.Tick();
    }
}
