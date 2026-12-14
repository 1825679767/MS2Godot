using System;

namespace Ms2.Ui;

/// <summary>What the sight band last did to one object: PCBase m_unk_c0c (the last state, FUN_141679090) and the alpha
/// pair it wrote (alpha and the buff alpha it was computed from).</summary>
public sealed class SightMemo
{
    public int State;
    public float Alpha = 1f, Buff = 1f;
}

/// <summary>
/// The per-object half of UpdateNpcVisibility's SetAlpha (worldservice_1.cpp:7897-7937) over <see cref="FieldSightBand.Alpha"/>:
/// the buff list's alpha is looked up by the OBJECT id (the key the layer keeps its buff lists under, not the npc's
/// template id), the new alpha is reported only when the value or the buff alpha changed, and the edge fade ends with
/// the band. Allocation free: the memo is the object's own.
/// </summary>
public static class SightFade
{
    /// <summary>One frame of one object. True when the body alpha must be written (<paramref name="alpha"/>).</summary>
    public static bool Step(Func<int, float> buffAlpha, int objectId, SightMemo m, int state, bool hadReason, bool special, float fade, out float alpha) =>
        Step(buffAlpha(objectId), m, state, hadReason, special, fade, out alpha);

    /// <summary>The same with the object's buff alpha already at hand (an object that holds its own buff list).</summary>
    public static bool Step(float buff, SightMemo m, int state, bool hadReason, bool special, float fade, out float alpha)
    {
        bool write = FieldSightBand.Alpha(state, m.State, hadReason, special, fade, buff, out alpha) && (alpha != m.Alpha || buff != m.Buff);
        if (write) { m.Alpha = alpha; m.Buff = buff; }   // the buff list's own SetAlpha on a change of it is put right again
        m.State = state;
        return write;
    }

    /// <summary>The band is gone: the state is forgotten and an edge fade that was written ends at the buff alpha.</summary>
    public static bool End(Func<int, float> buffAlpha, int objectId, SightMemo m, out float alpha)
    {
        bool write = End(1f, m, out alpha);
        if (write) alpha = buffAlpha(objectId);
        return write;
    }

    /// <summary>The same with the object's buff alpha already at hand.</summary>
    public static bool End(float buff, SightMemo m, out float alpha)
    {
        m.State = 0;
        alpha = 1f;
        if (m.Alpha == 1f) return false;
        m.Alpha = 1f;
        alpha = buff;
        return true;
    }
}
