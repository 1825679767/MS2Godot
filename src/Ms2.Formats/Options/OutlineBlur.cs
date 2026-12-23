namespace Ms2.Formats.Options;

/// <summary>
/// The pickup / click outline's blur (OutlineRenderStep, outlinerenderstep.cpp:19-77; postprocessing.fxo OuterBlur_H /
/// OuterBlur_V, the OuterGaussianBlur ps). The mask (the outlined object in one channel, the player cut out in black) goes
/// through an across pass and a down pass, then the OutlineClick composite blends the blurred mask's colour around it.
/// Each pass is 9 point-sampled taps at the pixel's texel centre plus (i - 4) times a step, weights <see cref="Weights"/>.
/// SetTexelSizeAndBlurOffsets (postprocessingservice.cpp:2543-2560) fills g_afBlurOffsetU[i] = (i - 4) / width and
/// g_afBlurOffsetV[i] = (i - 4) / height, but the ps's preshader scales them by two global shader constants:
/// across c[i].x = gfGaussianValueY * g_afBlurOffsetU[i], down c[i].x = gfGaussianValueX * g_afBlurOffsetV[i].
/// ApplyEffect::ResetScreenRatio (applyeffect.cpp:427-450, at every map load, worldservice_1.cpp:3379) sets them from the
/// window: at least as wide as tall, X = height / width and Y = 0; taller, X = 0 and Y = width / height. So exactly one pass
/// steps, one texel of the window's longer side, along the shorter side, and the other pass is a copy (<see cref="Steps"/>).
/// At 16:9 the down taps land 0.5625 texel apart: the ring is a thin line above and below the mask's edges, nothing beside a
/// vertical edge and single-pixel steps along a near-vertical one.
/// <para>Not ported, for the ring only: the gaussianBlur screen effect (GaussianBlurEffect::vfunc_7,
/// gaussianblureffectparam.cpp:80-111) and the visual effect dialog's blur slider (ApplyEffect::SetScreenRatio,
/// applyeffect.cpp:452-470) set both values while they run, which makes the ring a 2D blur scaled by the effect's offset. The
/// screen effect itself plays (ScreenPassNode), but no skill, buff or map of the KMS or GMS2 data uses one, so an outline is
/// never up beside it. GaussianBlurRenderStep::vfunc_22 (postprocessingservice.cpp:880-886) zeroes both when step 0xb
/// toggles, hiding the ring until the next map load: an original bug, not ported.</para>
/// </summary>
public static class OutlineBlur
{
    /// <summary>The 9 tap weights (the ps's def c9 / c10), sum 1.</summary>
    public static readonly float[] Weights = { 0.05f, 0.09f, 0.13f, 0.15f, 0.16f, 0.15f, 0.13f, 0.09f, 0.05f };

    /// <summary>The across pass's step in u and the down pass's step in v, as ResetScreenRatio's values leave them through
    /// the preshader: a window at least as wide as tall steps down one texel of the width, a taller one steps across one
    /// texel of the height. The other step is zero (that pass is a copy).</summary>
    public static (float Across, float Down) Steps(int width, int height)
        => width >= height ? (0f, 1f / width) : (1f / height, 0f);

    /// <summary>The across pass's step in u.</summary>
    public static float AcrossStep(int width, int height) => Steps(width, height).Across;

    /// <summary>The down pass's step in v.</summary>
    public static float DownStep(int width, int height) => Steps(width, height).Down;

    /// <summary>The 9 offsets as the pass's constant registers c0..c8.x hold them.</summary>
    public static float[] Offsets(float step)
    {
        var o = new float[Weights.Length];
        for (int i = 0; i < o.Length; i++) o[i] = (i - 4) * step;
        return o;
    }

    /// <summary>The stepping pass's taps gathered by the texel they point-sample along its axis (rows for the down pass,
    /// columns for the across pass), relative to the pixel.</summary>
    public static SortedDictionary<int, float> Rows(int width, int height)
    {
        var rows = new SortedDictionary<int, float>();
        var (across, down) = Steps(width, height);
        double texels = down != 0 ? down * (double)height : across * (double)width;
        for (int i = 0; i < Weights.Length; i++)
        {
            int row = (int)Math.Floor(0.5 + (i - 4) * texels);
            rows[row] = (rows.TryGetValue(row, out var w) ? w : 0f) + Weights[i];
        }
        return rows;
    }
}
