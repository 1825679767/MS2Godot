using System;
using System.Collections.Generic;

namespace Ms2.Net.Replay;

/// <summary>
/// When a played body sequence throws its "end" text key, the key NiActorManager turns into the EndOfSequence callback
/// (NiAnimationConstants::ms_kEndTextKey / GetEndOfSequenceMatch, NiAnimationConstants.cpp:52,56; NiActorManager::TextKeyEvent,
/// NiActorManager.cpp:1079-1093; registered for every sequence, animationcallbackmanager.cpp:163-164, and handed to the
/// running state, PCBase::EndOfSequence pcbase.cpp:1045-1048 and CStateManager::OnEndOfSequence statemanager.cpp:510-514).
/// NiControllerSequence::ThrowAllTextKeys (NiControllerSequence.cpp:542-589) throws a LOOP sequence's key once per pass
/// (ComputeScaledTime wraps with fmod, :1381-1401) and a CLAMP sequence's once, on the update that reaches it (the time is
/// clamped at the duration, :1403-1405, so later updates throw nothing). A sequence without an "end" key, or with one past its
/// duration, never throws it.
/// The times are the caller's clock in seconds (a layer's time or a state's own frame sum), the sequence's at its play speed.
/// </summary>
public struct SequenceEndClock
{
    bool set;        // default: no sequence end to come
    double first;    // the caller's time of the first throw
    double period;   // a LOOP sequence's pass in the caller's seconds; 0 a CLAMP one

    /// <summary>No sequence end to come (the default).</summary>
    public static SequenceEndClock None => default;

    /// <summary>
    /// The sequence activated at <paramref name="now"/> (PlayAnimation's SetTargetAnimation; an activation throws its keys
    /// from 0): its "end" key at <paramref name="endKey"/> seconds (negative none), its <paramref name="duration"/>, whether it
    /// loops (cycle 0) and its <paramref name="speed"/>.
    /// </summary>
    public static SequenceEndClock Start(double now, double endKey, double duration, bool loops, double speed = 1)
    {
        if (endKey < 0 || duration <= 0 || endKey > duration + KeySlack || speed <= 0) return None;
        return new SequenceEndClock { set = true, first = now + endKey / speed, period = loops ? duration / speed : 0 };
    }

    /// <summary>The kf's duration as a float and its keys' times can differ in the last bit.</summary>
    const double KeySlack = 1e-4;

    /// <summary>Whether the key is thrown in the time step (<paramref name="from"/>, <paramref name="to"/>]: once per pass a loop
    /// passes in it (a step over several passes throws it for each, which StateStun's handlers take as one), once for a clamp.
    /// A loop's passes are counted by the same pass index at both ends, so frames that meet at a pass's end throw it exactly
    /// once whatever the last bit of the sum.</summary>
    public readonly bool Thrown(double from, double to)
    {
        if (!set || to < first) return false;
        if (from < first) return true;
        if (period <= 0) return false;
        return Math.Floor((to - first) / period) > Math.Floor((from - first) / period);
    }

    /// <summary>The time of the next throw after <paramref name="now"/>; NaN when none is to come.</summary>
    public readonly double Next(double now)
    {
        if (!set) return double.NaN;
        if (now < first) return first;
        if (period <= 0) return double.NaN;
        return first + (Math.Floor((now - first) / period) + 1) * period;
    }

    /// <summary>The clock of a sequence that stood still from <paramref name="from"/> to <paramref name="to"/> (a paused
    /// NiActorManager updates nothing, and at the resume each sequence goes on from its place: NiControllerManager::SetPaused and
    /// Update, NiControllerManager.cpp:1380, :175-196): what was to come at <paramref name="from"/> comes as much later.</summary>
    public readonly SequenceEndClock Resumed(double from, double to)
    {
        double next = Next(from);
        return double.IsNaN(next) ? None : new SequenceEndClock { set = true, first = to + (next - from), period = period };
    }

    /// <summary>The time of the "end" text key in a sequence's keys (the first such key); -1 when it has none.</summary>
    public static double EndKey(IReadOnlyList<(double time, string text)> keys)
    {
        if (keys == null) return -1;
        for (int i = 0; i < keys.Count; i++)
            if (string.Equals(keys[i].text, EndText, StringComparison.Ordinal)) return keys[i].time;
        return -1;
    }

    /// <summary>NiAnimationConstants::ms_kEndTextKey.</summary>
    public const string EndText = "end";
}
