using System;

namespace Ms2Godot;

/// <summary>
/// The scene time the field and character shaders run their controllers on (FrameRateClock.ShaderTime, the ms2_scene_time
/// global): the client's GameTimeClock, which MS2SceneGraphService::UpdateDynamicEntities (@0x1414f12f0,
/// ms2scenegraphservice.cpp:299) reads as a float every tick for the scene graph update (NiUpdateProcess::SetTime) and
/// MS2RenderService (ms2renderservice.cpp:774) for the render. GameTimeClock::Update (GameTimeClock.cpp:83-128) moves it by
/// the scaled real step (CMainSystem::SetTimeScale, mainsystem.cpp:218: here Engine.TimeScale, GameClock), at most
/// m_maxDelta a tick (0.25 s, GameTimeClock ctor :34; the client never sets another), never back, and never wraps it.
/// MS2 never pauses it (no GameTimeClock::Pause caller) and keeps one for the process, so a field change or a reload
/// keeps the phase running.
/// - Precision: the time is a double here and a float in the shaders (as the client reads it), so a controller's time
///   steps by the float's spacing at the time: about 3.9 ms after 10 hours, 7.8 ms after 24 (a frame at 60 fps is 16.7 ms);
///   the shaders' GLSL mod rounds once more than a CPU fmod. The client's float read loses the same.
/// - The cap: a clock that sums the raw frame step (a lamp cycle, a C# timer) runs ahead of this one after a stall of more
///   than 0.25 s, as the client's do against its GameTimeClock.
/// </summary>
public static class SceneClock
{
    /// <summary>GameTimeClock's m_maxDelta: the most a tick moves the time (a stall's step is cut to it).</summary>
    public const double MaxStep = 0.25;

    /// <summary>The time after a tick of <paramref name="scaledDelta"/> seconds (the frame's step times the time scale).</summary>
    public static double Advance(double time, double scaledDelta) => scaledDelta > 0.0 ? time + Math.Min(scaledDelta, MaxStep) : time;
}
