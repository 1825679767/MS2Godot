using System;
using System.Collections.Generic;
using Ms2.Formats.Model;

namespace Ms2.Formats.World;

/// <summary>
/// Which of the raster's lamp lights (<see cref="LampGrid.Lights"/>) cast a real shadow this frame (game/scripts/LampShadows.cs:
/// one engine omni light with a shadow map each, whose shadow field_lit.gdshader's light() takes off that lamp's grid light):
/// the <see cref="Cap"/> lamps that light the focus (the own character) most. Not the client's (it has no night); the path
/// tracer's lamps all cast, the raster can afford a few.
/// <para>A slot changes hands by fading: a lamp that leaves the best set fades its shadow out over <see cref="FadeSeconds"/>,
/// and only then does the slot take the next lamp, which fades in; a held lamp keeps its slot while it gives at least
/// <see cref="Keep"/> of the weakest best lamp's light, so two lamps of about the same light do not swap back and forth.</para>
/// <para>No allocation per step: the best set is kept in fixed arrays.</para>
/// </summary>
public sealed class LampShadowSlots
{
    /// <summary>The seconds a slot's shadow takes to fade in or out.</summary>
    public const float FadeSeconds = 0.5f;
    /// <summary>The share of the weakest best lamp's light a held lamp needs to keep its slot.</summary>
    public const float Keep = 0.6f;

    public readonly int Cap;
    /// <summary>Each slot's lamp (an index into the grid's lights), -1 none.</summary>
    public readonly int[] Lamp;
    /// <summary>Each slot's shadow share, 0 (the grid's unshadowed light) .. 1 (the shadow map's).</summary>
    public readonly float[] Fade;

    readonly int[] best;
    readonly float[] bestScore;
    int bestCount;

    public LampShadowSlots(int cap)
    {
        Cap = Math.Max(cap, 0);
        Lamp = new int[Cap];
        Fade = new float[Cap];
        best = new int[Cap];
        bestScore = new float[Cap];
        Array.Fill(Lamp, -1);
    }

    /// <summary>The light lamp <paramref name="l"/> gives a white surface facing it at <paramref name="focus"/> (y-up), by
    /// its brightness (luma), the inverse square outside its lit parts' sphere and the omni range window: 0 out of its reach.</summary>
    public static float Score(in LampGrid.Light l, Vec3 focus)
    {
        double dx = l.At.X - focus.X, dy = l.At.Y - focus.Y, dz = l.At.Z - focus.Z;
        float d2 = (float)(dx * dx + dy * dy + dz * dz), r2 = l.Range * l.Range;
        if (d2 >= r2) return 0f;
        float x = d2 / r2, w = 1f - x * x;
        float luma = 0.2126f * l.R + 0.7152f * l.G + 0.0722f * l.B;
        return luma * w * w / MathF.Max(d2, MathF.Max(l.Size * l.Size, 1f));
    }

    /// <summary>One frame of <paramref name="dt"/> seconds with the focus at <paramref name="focus"/>: picks the best set,
    /// fades the slots toward it and hands a faded-out slot to a best lamp without one. True when a slot's lamp or fade changed.</summary>
    public bool Step(IReadOnlyList<LampGrid.Light> lights, Vec3 focus, float dt)
    {
        bestCount = 0;
        if (Cap == 0) return false;
        for (int i = 0; i < lights.Count; i++)
        {
            float s = Score(lights[i], focus);
            if (s <= 0f || (bestCount == Cap && s <= bestScore[Cap - 1])) continue;
            int at = bestCount < Cap ? bestCount++ : Cap - 1;
            while (at > 0 && bestScore[at - 1] < s) { best[at] = best[at - 1]; bestScore[at] = bestScore[at - 1]; at--; }
            best[at] = i; bestScore[at] = s;
        }
        float weakest = bestCount == Cap ? bestScore[Cap - 1] : 0f;
        float step = FadeSeconds > 0 ? dt / FadeSeconds : 1f;
        bool changed = false;
        for (int k = 0; k < Cap; k++)
        {
            int id = Lamp[k];
            if (id < 0) continue;
            bool wanted = id < lights.Count && (InBest(id) || Score(lights[id], focus) >= Keep * weakest && Score(lights[id], focus) > 0f);
            float f = Math.Clamp(Fade[k] + (wanted ? step : -step), 0f, 1f);
            if (f != Fade[k]) { Fade[k] = f; changed = true; }
            if (!wanted && f == 0f) { Lamp[k] = -1; changed = true; }
        }
        for (int b = 0; b < bestCount; b++)
        {
            int id = best[b];
            if (Holds(id)) continue;
            int free = Array.IndexOf(Lamp, -1);
            if (free < 0) break;
            Lamp[free] = id;
            Fade[free] = Math.Min(step, 1f);
            changed = true;
        }
        return changed;
    }

    /// <summary>Drops every slot at once (the lamps turned off, a field change).</summary>
    public void Clear()
    {
        Array.Fill(Lamp, -1);
        Array.Clear(Fade);
        bestCount = 0;
    }

    bool InBest(int id)
    {
        for (int b = 0; b < bestCount; b++) if (best[b] == id) return true;
        return false;
    }

    bool Holds(int id)
    {
        for (int k = 0; k < Cap; k++) if (Lamp[k] == id) return true;
        return false;
    }

    /// <summary>The linear colour that codes lamp <paramref name="id"/> (0 .. <see cref="LampGrid.MaxLamps"/> - 1) at shadow
    /// share <paramref name="fade"/> on its omni light, as field_lit.gdshader's light() reads it back (<see cref="Decode"/>):
    /// (t, 1 - t, fade) with t = (id + 0.5) / 256. Any energy times it reads the same.</summary>
    public static (float R, float G, float B) Code(int id, float fade)
    {
        float t = (id + 0.5f) / 256f;
        return (t, 1f - t, fade);
    }

    /// <summary>The lamp and shadow share light() reads from a light's linear colour, at any energy: -1 for a light with no
    /// red or green (not a lamp shadow). Mirrors field_lit.gdshader.</summary>
    public static (int Id, float Fade) Decode(float r, float g, float b)
    {
        float rg = r + g;
        return rg > 0f ? ((int)(r / rg * 256f), b / rg) : (-1, 0f);
    }
}
