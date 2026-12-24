using System;
using System.Numerics;

namespace Ms2.Ui;

/// <summary>
/// What the drawn guide cube (m_spGuide, a CNifCubeGuide) last took from the craft, so the host moves its model only when
/// something changed. CreateGuide (@0x1410a92c0, cubecraft_2.cpp:421-464) loads the look's model and hides it while the
/// craft's m_bVisible is false (vfunc_6(m_bVisible == 0), :461); FUN_1410aa6f0 (:869-933) turns it by the guide yaw
/// (vfunc_4, :921-927) and UpdateGuidePositions (:567-580) puts it on m_ptCell (vfunc_2). Only the local pc's craft has
/// a guide (CreateGuide returns for another owner, :425-428), so only the own guide is drawn.
/// </summary>
public struct CubeGuidePose
{
    /// <summary>What <see cref="Follow"/> found changed.</summary>
    [Flags]
    public enum Change : byte
    {
        None = 0,
        /// <summary>Another look (or none): the host shows that look's model.</summary>
        Look = 1,
        /// <summary>Another cell or yaw: the host moves the model.</summary>
        Place = 2,
        /// <summary>Shown or hidden.</summary>
        Shown = 4,
        /// <summary>The slide to a new cell moved the model (<see cref="At"/>) this frame.</summary>
        Slide = 8,
        /// <summary>The pulse of a refused placement changed the model's <see cref="Scale"/> this frame.</summary>
        Pulse = 16,
    }

    /// <summary>The look shown; <see cref="CubeGuideAsset.None"/> while there is no guide.</summary>
    public CubeGuideAsset Look;
    /// <summary>m_ptCell as the model took it (MS2 units).</summary>
    public Vector3 Cell;
    /// <summary>The guide yaw as the model took it, in degrees about z.</summary>
    public float Yaw;
    /// <summary>Whether the model is shown.</summary>
    public bool Shown;
    /// <summary>The model's translation now (MS2 units): <see cref="Cell"/>, or on the way there during the slide.</summary>
    public Vector3 At;
    Vector3 slideFrom;
    long slideStart;
    bool sliding;
    CubeCraftState.Craft pulseCraft;
    int pulses;
    long pulseStart;
    bool pulsing;
    float swell;

    /// <summary>The model's scale (vfunc_9): 1, or on the way through <see cref="CubeGuide.Pulse"/>.</summary>
    public readonly float Scale => 1f + swell;

    /// <summary>
    /// <see cref="Follow(CubeCraftState.Craft)"/> plus the slide (Update, cubecraft_2.cpp:1574-1618): a new guide (no look
    /// before) stands on its cell at once (CreateGuide's FUN_1410aa6f0 then UpdateGuidePositions, :463, :567-580); a cell
    /// change of a guide already drawn starts the 200 ms slide from where the model is (m_ptLast = vfunc_3,
    /// m_tSlide.Start(200), :1576-1580) and each later call moves <see cref="At"/> along it (<see cref="CubeGuide.Slide"/>)
    /// with <see cref="Change.Slide"/>, the guide shown or not. A pulse the craft started since the last call
    /// (<see cref="CubeCraftState.Craft.Pulses"/>, m_tPulse) runs the same way through <see cref="Scale"/> with
    /// <see cref="Change.Pulse"/> (:1624-1640); a start while one runs begins it again. <paramref name="nowMs"/> is a millisecond
    /// clock. It allocates nothing.
    /// </summary>
    public Change Follow(CubeCraftState.Craft craft, long nowMs)
    {
        var oldLook = Look;
        var oldCell = Cell;
        var change = Follow(craft);
        if (!ReferenceEquals(craft, pulseCraft))
        {
            if (swell != 0f) change |= Change.Pulse;   // the last craft's swell ends here: the drawn guide's scale goes back
            pulseCraft = craft;
            pulses = 0;
            pulsing = false;
            swell = 0f;
        }
        if (Look == CubeGuideAsset.None) { if (swell != 0f) change |= Change.Pulse; sliding = pulsing = false; swell = 0f; pulses = craft?.Pulses ?? 0; return change; }
        if (oldLook == CubeGuideAsset.None) { At = Cell; sliding = false; }
        else if (Cell != oldCell) { slideFrom = At; slideStart = nowMs; sliding = true; }
        if (sliding)
        {
            long ms = nowMs - slideStart;
            At = CubeGuide.Slide(slideFrom, Cell, ms);
            if (ms >= CubeGuide.SlideMs) sliding = false;
            change |= Change.Slide;
        }
        if (craft.Pulses != pulses) { pulses = craft.Pulses; pulseStart = nowMs; pulsing = true; }
        if (pulsing)
        {
            long ms = nowMs - pulseStart;
            pulsing = ms < CubeGuide.PulseMs;
            swell = pulsing ? CubeGuide.Pulse(ms) - 1f : 0f;
            change |= Change.Pulse;
        }
        return change;
    }

    /// <summary>Takes the craft's guide state (null: no craft) and says what changed. It allocates nothing.</summary>
    public Change Follow(CubeCraftState.Craft craft)
    {
        var look = craft is { HasGuide: true } ? craft.GuideAsset : CubeGuideAsset.None;
        bool shown = look != CubeGuideAsset.None && craft.GuideVisible;
        var change = Change.None;
        if (look != Look) { Look = look; change |= Change.Look; }
        if (shown != Shown) { Shown = shown; change |= Change.Shown; }
        if (look == CubeGuideAsset.None) return change;
        if (craft.Cell != Cell || craft.GuideYaw != Yaw || (change & Change.Look) != 0)
        {
            Cell = craft.Cell;
            Yaw = craft.GuideYaw;
            change |= Change.Place;
        }
        return change;
    }

    /// <summary>The CommonResource key of a look (commonresource.cpp:142-144): cubeMarkEnable, cubeMarkDisable or
    /// cubeMarkEmpty; null for none.</summary>
    public static string ResourceKey(CubeGuideAsset look) => look switch
    {
        CubeGuideAsset.Build => "cubeMarkEnable",
        CubeGuideAsset.Move => "cubeMarkDisable",
        CubeGuideAsset.Inventory => "cubeMarkEmpty",
        _ => null,
    };

    /// <summary>The alpha CreateGuide gives the guide (m_spGuide-&gt;vfunc_8(0.5f), :460): CNifCubeGuide::vfunc_8
    /// (cubecraft_3.cpp:171-197) sets each mesh's material alpha with alpha blending on and no z write.</summary>
    public const float Alpha = 0.5f;
}
