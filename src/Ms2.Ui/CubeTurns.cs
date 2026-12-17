using System;
using System.Collections.Generic;

namespace Ms2.Ui;

/// <summary>
/// The placed cubes' turns in flight: CCubeMotionManager's rotate map (cubemotionmanager.cpp). FUN_1410c2840
/// (@0x1410c2840, cubemapinformationservice_3.cpp:1586-1600) adds one per rotate answer, AddRotate (@0x14115b260,
/// cubemotionmanager.cpp:241-245) from the entity's z rotation now (0x68c7c29d, so a turn still in flight starts where it
/// is) to the new one over 200 ms, SetAt replacing a turn of the same entity. Unk_CmRotate::Unk_CmRotate (@0x14115e2c0,
/// cubemotionmanager.cpp:100-107) wraps m_fFrom to 360 when IsNearlyEqual(m_fFrom, 0.0f) (@0x14028d470,
/// commonfiles/commonutil.cpp:669-674: |a - b| &lt; 1e-6f) and 180.0f &lt; m_fTo - m_fFrom, so the clockwise 0 to 270 step
/// turns from 360 down to 270 (-90 degrees) instead of +270 degrees counterclockwise. Update (@0x14115b540, :291-327),
/// each CubeMapInformationService::OnTick (:4847-4856), sets the z rotation to from + (to - from) * Unk_EaseOut(ratio)
/// (<see cref="CubeGuide.EaseOut"/>), and drops the turn once its timer ran out (the last value is the target) or its
/// entity is gone. Keyed here by the cube's cell key.
/// </summary>
public sealed class CubeTurns
{
    /// <summary>IsNearlyEqual (@0x14028d470, commonfiles/commonutil.cpp:669-674): |a - b| &lt; 1e-6f.</summary>
    const float NearlyEqualEps = 1e-6f;

    sealed class Turn
    {
        public float From, To, Ms, Elapsed;
    }

    readonly Dictionary<int, Turn> turns = new();
    readonly List<int> finished = new();

    /// <summary>The turns in flight.</summary>
    public int Count => turns.Count;

    /// <summary>Unk_CmRotate::Unk_CmRotate (@0x14115e2c0, cubemotionmanager.cpp:105-106): the starting angle after the
    /// client's 0-to-360 wrap when <paramref name="from"/> is nearly 0 and <paramref name="to"/> is more than 180 degrees
    /// ahead (so a clockwise 0 to 270 step blends 360 down to 270).</summary>
    public static float StartDegrees(float from, float to)
        => MathF.Abs(from) < NearlyEqualEps && 180f < to - from ? 360f : from;

    /// <summary>AddRotate: the cube at <paramref name="key"/> turns from <see cref="StartDegrees"/>(<paramref name="from"/>,
    /// <paramref name="to"/>) to <paramref name="to"/> degrees over <paramref name="ms"/>, replacing a turn it had.</summary>
    public void Add(int key, float from, float to, int ms)
    {
        if (!turns.TryGetValue(key, out var t)) turns[key] = t = new Turn();
        t.From = StartDegrees(from, to);
        t.To = to;
        t.Ms = ms;
        t.Elapsed = 0f;
    }

    /// <summary>The z rotation the cube's turn has now, false when it has none in flight.</summary>
    public bool TryAt(int key, out float degrees)
    {
        if (turns.TryGetValue(key, out var t)) { degrees = At(t); return true; }
        degrees = 0f;
        return false;
    }

    /// <summary>Drops the cube's turn (its entity is gone).</summary>
    public void Remove(int key) => turns.Remove(key);

    /// <summary>Drops every turn in flight (~CCubeMotionManager @0x14115b120, cubemotionmanager.cpp:224-230: m_rotate.RemoveAll).</summary>
    public void Clear() => turns.Clear();

    /// <summary>
    /// Update's rotate pass: each turn advances by <paramref name="elapsedMs"/> and hands its z rotation to
    /// <paramref name="apply"/>; one whose apply answers false (no entity) or whose time ran out is dropped.
    /// </summary>
    public void Update(float elapsedMs, Func<int, float, bool> apply)
    {
        foreach (var (key, t) in turns)
        {
            t.Elapsed += elapsedMs;
            if (!apply(key, At(t)) || t.Elapsed >= t.Ms) finished.Add(key);
        }
        for (int i = 0; i < finished.Count; i++) turns.Remove(finished[i]);
        finished.Clear();
    }

    static float At(Turn t) => t.From + (t.To - t.From) * CubeGuide.EaseOut(t.Ms <= 0f ? 1f : t.Elapsed / t.Ms);
}
