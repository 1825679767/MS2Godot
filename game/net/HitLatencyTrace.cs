using Godot;

namespace Ms2Godot.Net;

/// <summary>
/// A live run's own-hit timing rows (MS2_LIVE_FX_TRACE=1): the attack point, the fill (its local hit sound, its hit send, the
/// pause arm), the pause start, the SkillDamage packet taken off the queue and handled, the npc's hit reaction and the
/// hit spark, each with the millisecond tick and the process frame, so a run splits an own hit's wait into the server's
/// round trip and our own queueing. Nothing is printed (or built) when the trace is off.
/// </summary>
public static class HitLatencyTrace
{
    public static readonly bool On = TestHooks.Env(Hook.LIVE_FX_TRACE) == "1";


    public static void Row(string what, long cast, int attack, long target)
    {
        if (!On) return;
        GD.Print($"hitlat: {what} cast {cast} ap {attack} tgt {target} t {Time.GetTicksUsec() / 1000.0:0.0} f {Engine.GetProcessFrames()}");
    }
}
