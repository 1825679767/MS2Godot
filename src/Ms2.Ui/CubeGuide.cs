using System;
using System.Numerics;

namespace Ms2.Ui;

/// <summary>
/// The cube craft's placement guide (m_spGuide, a CNifCubeGuide, cubecraft_3.cpp:117-247) as the client moves it: the
/// asset path mapping and the 200 ms ease-out slide to a new cell (GitHub issue #70). <see cref="CubeGuidePose"/> keeps
/// the drawn state; the view that plays the NIF is game/scripts/world/CubeGuideMark.
/// </summary>
public static class CubeGuide
{
    /// <summary>m_tSlide.Start(200) (cubecraft_2.cpp:1580): the guide's move to a new cell, in milliseconds.</summary>
    public const int SlideMs = 200;

    /// <summary>The pack the guide assets are in (commonResource.xml names them "./Data/Resource/Model/Effect/...").</summary>
    public const string Archive = "Resource/Model/Effect";

    /// <summary>The <see cref="Archive"/> entry of a commonResource.xml asset path (its "./Data/Resource/Model/Effect/" prefix
    /// cut, lower case, forward slashes); null when the path is empty or is in another folder.</summary>
    public static string EffectEntry(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        path = path.Replace('\\', '/');
        const string prefix = "./Data/" + Archive + "/";
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        return path[prefix.Length..].ToLowerInvariant();
    }

    /// <summary>Unk_EaseOut::Evaluate (@0x140cd8c20, fishingmanager.cpp:312-320): the ratio clamped to 0..1, then
    /// sqrt(1 - (t - 1)^2).</summary>
    public static float EaseOut(float t)
    {
        if (t < 0f) return 0f;
        if (1f < t) return 1f;
        return MathF.Sqrt(1f - (t - 1f) * (t - 1f));
    }

    /// <summary>
    /// The guide's translation during the slide (Update, cubecraft_2.cpp:1607-1618): from <paramref name="from"/> (m_ptLast, the
    /// translation the guide had when the cell changed) toward <paramref name="cell"/> by the eased ratio of
    /// <paramref name="elapsedMs"/> over <see cref="SlideMs"/>; the cell itself once it ran out or when both are the same
    /// point (the client's Unitize of a zero delta leaves it zero).
    /// </summary>
    public static Vector3 Slide(Vector3 from, Vector3 cell, float elapsedMs)
    {
        float len = (cell - from).Length();
        if (len <= 0f || elapsedMs >= SlideMs) return cell;
        return from + (cell - from) / len * (EaseOut(elapsedMs / SlideMs) * len);
    }

    /// <summary>m_tPulse.Start(200) (cubecraft_2.cpp:703): the guide's scale pulse after a refused placement, in milliseconds.</summary>
    public const int PulseMs = 200;

    /// <summary>
    /// The guide's scale (CNifCubeGuide::vfunc_9) <paramref name="elapsedMs"/> after the pulse's start (Update,
    /// cubecraft_2.cpp:1624-1640): in the first half 1 to 1.2 by <see cref="EaseOut"/>, in the second back to 1 by
    /// Unk_C2Ease::FUN_1410af700 (@0x1410af700: 1 - sqrt(1 - t^2), t clamped to 0..1).
    /// </summary>
    public static float Pulse(float elapsedMs)
    {
        float r = elapsedMs / PulseMs;
        if (r <= 0.5f) return 1f + 0.2f * EaseOut(r * 2f);
        float t = MathF.Min((r - 0.5f) * 2f, 1f);
        return 1.2f - 0.2f * (1f - MathF.Sqrt(1f - t * t));
    }
}
