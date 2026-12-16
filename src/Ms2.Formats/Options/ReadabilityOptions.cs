using System;
using System.Globalization;

namespace Ms2.Formats.Options;

/// <summary>
/// Combat readability options beyond the original client (stored in user://settings.cfg under [readability], never in
/// GameOption.xml so retail option files stay compatible). Defaults match the original client exactly.
/// </summary>
public static class ReadabilityOptions
{
    /// <summary>The selectable damage text scale overrides on the Experimental options page: 0 uses the Interface tab's
    /// DamageTextScaleStep (default 100%); 125..200 override it up to 200%.</summary>
    public static readonly int[] DamageTextScaleSteps = { 0, 125, 150, 175, 200 };

    /// <summary>The labels shown for <see cref="DamageTextScaleSteps"/> in the Experimental options dropdown.</summary>
    public static readonly string[] DamageTextScaleLabels = { "Default (Interface)", "125%", "150%", "175%", "200%" };

    /// <summary>Parses a [readability] damage_text_scale / MS2_DAMAGE_TEXT_SCALE value: "default"/"off"/"0" -> 0, or an integer
    /// percentage (optional trailing '%'), clamped to 50..200. Unknown text returns 0 and sets <paramref name="known"/> false.</summary>
    public static int ParseDamageTextScale(string raw, out bool known)
    {
        if (string.IsNullOrWhiteSpace(raw)) { known = true; return 0; }
        var s = raw.Trim();
        if (s.Equals("default", StringComparison.OrdinalIgnoreCase) || s.Equals("off", StringComparison.OrdinalIgnoreCase) || s == "0")
        {
            known = true;
            return 0;
        }
        if (s.EndsWith('%')) s = s[..^1].Trim();
        if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
        {
            known = true;
            return n <= 0 ? 0 : Math.Clamp(n, GameOption.Interface.MinDamageTextScaleStep, GameOption.Interface.MaxDamageTextScaleStep);
        }
        known = false;
        return 0;
    }

    /// <summary>The dropdown index (0..4) for a stored damage text scale step; a non-preset positive value snaps to the nearest preset.</summary>
    public static int DamageTextScaleToIndex(int step)
    {
        if (step <= 0) return 0;
        int best = 1, bestDiff = Math.Abs(step - DamageTextScaleSteps[1]);
        for (int i = 2; i < DamageTextScaleSteps.Length; i++)
        {
            int d = Math.Abs(step - DamageTextScaleSteps[i]);
            if (d < bestDiff) { best = i; bestDiff = d; }
        }
        return best;
    }

    /// <summary>The damage text scale step (0 or 125..200) for a dropdown index; out-of-range returns 0.</summary>
    public static int DamageTextScaleFromIndex(int index) =>
        (uint)index < (uint)DamageTextScaleSteps.Length ? DamageTextScaleSteps[index] : 0;

    /// <summary>The config text stored for a damage text scale step ("default" for 0, else the integer).</summary>
    public static string DamageTextScaleName(int step) =>
        step <= 0 ? "default" : Math.Clamp(step, GameOption.Interface.MinDamageTextScaleStep, GameOption.Interface.MaxDamageTextScaleStep).ToString(CultureInfo.InvariantCulture);

    /// <summary>Colour-blind accessibility presets applied only to damage numbers (by grade) and enemy danger markers
    /// (RegionSkills ground telegraphs and enemy-owned cast effects, OwnerKind 5/6). Default is Off (original look).</summary>
    public enum ColourBlindMode
    {
        Off = 0,
        Protanopia = 1,
        Deuteranopia = 2,
        Tritanopia = 3,
        HighContrast = 4,
    }

    /// <summary>Damage number grade buckets remapped by colour-blind presets.</summary>
    public enum DamageGradeBucket
    {
        None = 0,
        OwnHit = 1,
        Crit = 2,
        Incoming = 3,
        Heal = 4,
        Miss = 5,
    }

    /// <summary>Luminance-guided colour ramp for a damage grade bucket: preserves dark outlines while remapping glyph fill.</summary>
    public readonly record struct GradeRamp(float DarkR, float DarkG, float DarkB, float LightR, float LightG, float LightB, float OutlineBoost = 0f);

    /// <summary>The dropdown labels shown for <see cref="ColourBlindMode"/> on the Experimental options page.</summary>
    public static readonly string[] ColourBlindLabels = { "Off", "Protanopia", "Deuteranopia", "Tritanopia", "High contrast" };

    /// <summary>Parses a [readability] colour_blind / MS2_COLOUR_BLIND value; unknown text returns Off and sets <paramref name="known"/> false.</summary>
    public static ColourBlindMode ParseColourBlind(string raw, out bool known)
    {
        if (string.IsNullOrWhiteSpace(raw)) { known = true; return ColourBlindMode.Off; }
        switch (raw.Trim().ToLowerInvariant().Replace("-", "_").Replace(" ", "_"))
        {
            case "off" or "none" or "0": known = true; return ColourBlindMode.Off;
            case "protanopia" or "1": known = true; return ColourBlindMode.Protanopia;
            case "deuteranopia" or "2": known = true; return ColourBlindMode.Deuteranopia;
            case "tritanopia" or "3": known = true; return ColourBlindMode.Tritanopia;
            case "high_contrast" or "highcontrast" or "4": known = true; return ColourBlindMode.HighContrast;
            default: known = false; return ColourBlindMode.Off;
        }
    }

    /// <summary>The config value stored for a <see cref="ColourBlindMode"/>.</summary>
    public static string ColourBlindName(ColourBlindMode mode) => mode switch
    {
        ColourBlindMode.Protanopia => "protanopia",
        ColourBlindMode.Deuteranopia => "deuteranopia",
        ColourBlindMode.Tritanopia => "tritanopia",
        ColourBlindMode.HighContrast => "high_contrast",
        _ => "off",
    };

    /// <summary>Converts a dropdown index (0..4) to a <see cref="ColourBlindMode"/>.</summary>
    public static ColourBlindMode ColourBlindFromIndex(int index) =>
        (uint)index <= (uint)ColourBlindMode.HighContrast ? (ColourBlindMode)index : ColourBlindMode.Off;

    /// <summary>
    /// Whether an NPC is hostile (CNpc::vfunc_116 / NpcRow.Friendly == 0 and not a pet). Friendly town NPCs, quest allies,
    /// story companions (Friendly &gt; 0), and pets are never hostile even though CNpc::vfunc_58 assigns all non-boss NPCs
    /// OwnerKind 5 (CasterNpc).
    /// </summary>
    public static bool IsHostileNpc(int friendly, bool isPet) => !isPet && friendly == 0;

    /// <summary>
    /// Whether an effect is an enemy danger marker: boss-owned effects (OwnerKind 6 = CasterBoss, which requires
    /// Friendly == 0 and Class &gt;= 3; WorldService::GetObjectKind @0x141bd1a10, worldservice_1.cpp:6304-6309) or
    /// hostile monster-owned effects (OwnerKind 5 = CasterNpc AND <paramref name="hostileNpc"/> is true). Friendly NPCs,
    /// players, pets, scenery, and boss bodies remain untouched.
    /// </summary>
    public static bool IsEnemyDanger(int casterKind, bool hostileNpc) =>
        casterKind == 6 || (casterKind == 5 && hostileNpc);

    /// <summary>
    /// Maps a damage number (UIDamageText @0x141911e90, uidamagetext.cpp:350-373) to its colour-blind grade bucket.
    /// <paramref name="userTarget"/> matches the client's font-selection condition (target == "User", i.e. the local player
    /// or any non-hostile party member taking damage; hostile monsters and hostile PvP PCs pass false). Gains (type != 0)
    /// stay None.
    /// </summary>
    public static DamageGradeBucket ClassifyDamageGrade(int type, int grade, bool userTarget)
    {
        if (type != 0) return DamageGradeBucket.None;
        if (grade is 5 or 6 or 7) return DamageGradeBucket.Heal;
        if (grade is 2 or 3 or 4) return DamageGradeBucket.Miss;
        if (userTarget) return DamageGradeBucket.Incoming;
        if (grade == 1) return DamageGradeBucket.Crit;
        if (grade == 0) return DamageGradeBucket.OwnHit;
        return DamageGradeBucket.None;
    }

    /// <summary>The colour ramp for a damage grade bucket under <paramref name="mode"/> (identity white for Off / None).</summary>
    public static GradeRamp DamageGradeRamp(ColourBlindMode mode, DamageGradeBucket bucket) => (mode, bucket) switch
    {
        // Protanopia (red-blind): separate grades cleanly along the Blue-Yellow + Luminance axes
        (ColourBlindMode.Protanopia, DamageGradeBucket.OwnHit) => new(0.78f, 0.58f, 0.04f, 1.00f, 0.92f, 0.28f),
        (ColourBlindMode.Protanopia, DamageGradeBucket.Crit) => new(0.00f, 0.55f, 0.85f, 0.35f, 0.95f, 1.00f),
        (ColourBlindMode.Protanopia, DamageGradeBucket.Incoming) => new(0.12f, 0.22f, 0.72f, 0.38f, 0.52f, 1.00f),
        (ColourBlindMode.Protanopia, DamageGradeBucket.Heal) => new(0.48f, 0.78f, 0.96f, 0.86f, 0.97f, 1.00f),
        (ColourBlindMode.Protanopia, DamageGradeBucket.Miss) => new(0.45f, 0.45f, 0.48f, 0.82f, 0.82f, 0.85f),

        // Deuteranopia (green-blind): warm amber vs sky cyan vs deep indigo-purple vs ice-white
        (ColourBlindMode.Deuteranopia, DamageGradeBucket.OwnHit) => new(0.85f, 0.52f, 0.02f, 1.00f, 0.84f, 0.22f),
        (ColourBlindMode.Deuteranopia, DamageGradeBucket.Crit) => new(0.04f, 0.46f, 0.88f, 0.36f, 0.82f, 1.00f),
        (ColourBlindMode.Deuteranopia, DamageGradeBucket.Incoming) => new(0.28f, 0.14f, 0.68f, 0.62f, 0.42f, 0.98f),
        (ColourBlindMode.Deuteranopia, DamageGradeBucket.Heal) => new(0.18f, 0.72f, 0.84f, 0.72f, 0.96f, 1.00f),
        (ColourBlindMode.Deuteranopia, DamageGradeBucket.Miss) => new(0.48f, 0.50f, 0.54f, 0.84f, 0.86f, 0.90f),

        // Tritanopia (blue-yellow blind): separate grades cleanly along the Red/Rose vs Cyan/Teal axis
        (ColourBlindMode.Tritanopia, DamageGradeBucket.OwnHit) => new(0.86f, 0.34f, 0.24f, 1.00f, 0.68f, 0.56f),
        (ColourBlindMode.Tritanopia, DamageGradeBucket.Crit) => new(0.78f, 0.05f, 0.16f, 1.00f, 0.26f, 0.38f),
        (ColourBlindMode.Tritanopia, DamageGradeBucket.Incoming) => new(0.58f, 0.06f, 0.36f, 0.96f, 0.36f, 0.68f),
        (ColourBlindMode.Tritanopia, DamageGradeBucket.Heal) => new(0.00f, 0.58f, 0.64f, 0.24f, 0.96f, 0.96f),
        (ColourBlindMode.Tritanopia, DamageGradeBucket.Miss) => new(0.50f, 0.50f, 0.50f, 0.88f, 0.88f, 0.88f),

        // High contrast: vivid high-separation fills + deepened dark outlines
        (ColourBlindMode.HighContrast, DamageGradeBucket.OwnHit) => new(0.90f, 0.74f, 0.00f, 1.00f, 1.00f, 0.25f, 1.0f),
        (ColourBlindMode.HighContrast, DamageGradeBucket.Crit) => new(0.00f, 0.76f, 1.00f, 0.60f, 1.00f, 1.00f, 1.0f),
        (ColourBlindMode.HighContrast, DamageGradeBucket.Incoming) => new(0.88f, 0.00f, 0.58f, 1.00f, 0.42f, 0.90f, 1.0f),
        (ColourBlindMode.HighContrast, DamageGradeBucket.Heal) => new(0.08f, 0.78f, 0.16f, 0.52f, 1.00f, 0.46f, 1.0f),
        (ColourBlindMode.HighContrast, DamageGradeBucket.Miss) => new(0.72f, 0.72f, 0.72f, 1.00f, 1.00f, 1.00f, 1.0f),

        _ => new(1f, 1f, 1f, 1f, 1f, 1f),
    };

    /// <summary>
    /// CPU mirror of the EffectInstance shader's ms2_cb_remap(vec3, int) for enemy danger markers: identity for Off,
    /// linear chromatic remapping (preserving black = (0,0,0) for additive effects) for Protanopia / Deuteranopia /
    /// Tritanopia, and saturation + luminance boost for HighContrast.
    /// </summary>
    public static (float R, float G, float B) RemapDangerRgb(ColourBlindMode mode, float r, float g, float b)
    {
        switch (mode)
        {
            case ColourBlindMode.Protanopia:
                return (r + 0.05f * g + 0.10f * b, 0.80f * r + 0.70f * g + 0.16f * b, 0.04f * r + 0.95f * g + b);
            case ColourBlindMode.Deuteranopia:
                return (r + 0.08f * g + 0.34f * b, 0.62f * r + 0.76f * g + 0.20f * b, 0.04f * r + 0.98f * g + b);
            case ColourBlindMode.Tritanopia:
                return (0.88f * r + 0.04f * g + 0.86f * b, 0.04f * r + 0.86f * g + 0.34f * b, 0.06f * r + 0.68f * g + 0.72f * b);
            case ColourBlindMode.HighContrast:
            {
                float lum = 0.299f * r + 0.587f * g + 0.114f * b;
                float nr = MathF.Max(lum + (r - lum) * 1.65f, 0f) * 1.35f;
                float ng = MathF.Max(lum + (g - lum) * 1.65f, 0f) * 1.35f;
                float nb = MathF.Max(lum + (b - lum) * 1.65f, 0f) * 1.35f;
                return (nr, ng, nb);
            }
            default:
                return (r, g, b);
        }
    }
}
