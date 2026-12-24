namespace Ms2.Ui;

/// <summary>
/// One of a ridee's two repeating sprint effects (m_nRunFx for pressXEffectIdleNonstop, m_nRunFx2 for
/// pressXEffectRunNonstop): Ridee::UpdateRunEffects (@0x141705b60, ridee.cpp:736-751, :781-796) spawns the group again only
/// once the last one has no live effect (GetGroupEffects), so a 5 s effect plays every 5 s and never over itself. The key
/// up leaves it to run out; ~Ridee (ridee.cpp:392-400) stops it.
/// As with <see cref="RideeLoopEffect"/>, a handle belongs to the effect layer it came from.
/// </summary>
public sealed class RideeRunEffect
{
    /// <summary>Ours: the least time between two spawns, for an effect that is hidden or has nothing that draws, which would
    /// else be made again each frame.</summary>
    public const double MinSeconds = 0.6;

    object scope;
    double next = double.NegativeInfinity;

    /// <summary>The kept effect's handle, 0 without one.</summary>
    public int Handle { get; private set; }

    /// <summary>One frame with the sprint on: true when a new effect was made. <paramref name="now"/> is in seconds.</summary>
    public bool Keep(string effect, object effects, double now, Func<int, bool> live, Func<string, int> spawn, Action<int> stop)
    {
        if (string.IsNullOrEmpty(effect) || effects == null || spawn == null) return false;
        bool same = ReferenceEquals(scope, effects);
        if (same && Handle != 0 && live?.Invoke(Handle) == true) return false;
        if (same && now < next) return false;
        Stop(effects, stop);            // the ended one's handle goes from the layer's table
        Handle = spawn(effect);
        scope = effects;
        next = now + MinSeconds;
        return Handle != 0;
    }

    /// <summary>~Ridee's stop, and a new ridee's start: nothing kept, no wait. False when nothing was stopped.</summary>
    public bool Stop(object effects, Action<int> stop)
    {
        int h = Handle;
        object s = scope;
        Handle = 0;
        scope = null;
        next = double.NegativeInfinity;
        if (h == 0 || stop == null || effects == null || !ReferenceEquals(s, effects)) return false;
        stop(h);
        return true;
    }
}
