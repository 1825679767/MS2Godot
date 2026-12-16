using System;
using System.Globalization;

namespace Ms2.Formats.Options;

/// <summary>
/// Opacity group assigned to a skill effect instance. The shader reads the live <c>ms2_fx_opacity</c> global vec4 by group
/// so changing Experimental Combat opacity options updates every active effect immediately with zero per-frame work and zero
/// material duplication.
/// </summary>
public enum EffectOpacityGroup
{
    /// <summary>Full opacity (100%): local player (1), own pet (2), NPCs (5), bosses (6), system/world (0, 7).</summary>
    Full = 0,
    /// <summary>Party member's skill effect: scaled live by <c>ms2_fx_opacity.x</c>.</summary>
    Party = 1,
    /// <summary>Non-party other player's skill effect: scaled live by <c>ms2_fx_opacity.y</c>.</summary>
    OtherPlayer = 2,
    /// <summary>Friendly heal or party buff zone cast by a party member: scaled live by <c>ms2_fx_opacity.z</c> (1.0 when support zones stay full).</summary>
    PartySupport = 3,
    /// <summary>Friendly heal or party buff zone cast by a non-party player: scaled live by <c>ms2_fx_opacity.w</c> (1.0 when support zones stay full).</summary>
    OtherSupport = 4,
}

/// <summary>
/// Party and other-player skill effect opacity options beyond the original client (COptimizer in optimizer.cpp:512-871 only
/// supports binary hide via optimalHide 0/1/2). Stored in user://settings.cfg under [combat], never in GameOption.xml so
/// retail option files stay byte-compatible. Defaults (100% / 100% / full support zones) match the original client exactly.
/// </summary>
public static class EffectOpacityOptions
{
    /// <summary>Default opacity percentage (100% = original look).</summary>
    public const int DefaultOpacity = 100;

    /// <summary>Selectable opacity presets on the Experimental options page (index 0 = default 100%).</summary>
    public static readonly int[] OpacitySteps = { 100, 75, 50, 25, 10, 0 };

    /// <summary>Dropdown labels for <see cref="OpacitySteps"/>.</summary>
    public static readonly string[] OpacityLabels = { "100% (Default)", "75%", "50%", "25%", "10%", "0% (Hide)" };

    /// <summary>Dropdown labels for the party heal &amp; buff zone protection option (index 0 = keep full opacity).</summary>
    public static readonly string[] SupportZoneLabels = { "Full opacity (Default)", "Match party opacity" };

    /// <summary>Parses a [combat] party_effect_opacity / other_effect_opacity value: "default"/"full" -> 100, "off"/"hide" -> 0,
    /// or an integer percentage (optional trailing '%'), clamped to 0..100. Unknown text returns 100 and sets <paramref name="known"/> false.</summary>
    public static int ParseOpacity(string raw, out bool known)
    {
        if (string.IsNullOrWhiteSpace(raw)) { known = true; return DefaultOpacity; }
        var s = raw.Trim();
        if (s.Equals("default", StringComparison.OrdinalIgnoreCase) || s.Equals("full", StringComparison.OrdinalIgnoreCase))
        {
            known = true;
            return DefaultOpacity;
        }
        if (s.Equals("hide", StringComparison.OrdinalIgnoreCase) || s.Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            known = true;
            return 0;
        }
        if (s.EndsWith('%')) s = s[..^1].Trim();
        if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
        {
            known = true;
            return Math.Clamp(n, 0, 100);
        }
        known = false;
        return DefaultOpacity;
    }

    /// <summary>Dropdown index (0..5) for a stored opacity percentage; non-preset values snap to the nearest preset.</summary>
    public static int OpacityToIndex(int percent)
    {
        int clamped = Math.Clamp(percent, 0, 100);
        int best = 0, bestDiff = Math.Abs(clamped - OpacitySteps[0]);
        for (int i = 1; i < OpacitySteps.Length; i++)
        {
            int d = Math.Abs(clamped - OpacitySteps[i]);
            if (d < bestDiff) { best = i; bestDiff = d; }
        }
        return best;
    }

    /// <summary>Opacity percentage (0..100) for a dropdown index; out-of-range returns 100.</summary>
    public static int OpacityFromIndex(int index) =>
        (uint)index < (uint)OpacitySteps.Length ? OpacitySteps[index] : DefaultOpacity;

    /// <summary>Config text stored for an opacity percentage ("100" for default, else the clamped integer).</summary>
    public static string OpacityName(int percent) =>
        Math.Clamp(percent, 0, 100).ToString(CultureInfo.InvariantCulture);

    /// <summary>Parses [combat] party_support_zones / MS2_PARTY_SUPPORT_ZONES: "full"/"keep"/"default"/"on"/"true"/"1" -> true;
    /// "match"/"dim"/"off"/"false"/"0" -> false. Unknown text returns true and sets <paramref name="known"/> false.</summary>
    public static bool ParseKeepSupportZones(string raw, out bool known)
    {
        if (string.IsNullOrWhiteSpace(raw)) { known = true; return true; }
        switch (raw.Trim().ToLowerInvariant().Replace("-", "_").Replace(" ", "_"))
        {
            case "full" or "keep" or "default" or "on" or "true" or "1":
                known = true;
                return true;
            case "match" or "dim" or "off" or "false" or "0":
                known = true;
                return false;
            default:
                known = false;
                return true;
        }
    }

    /// <summary>Dropdown index for <paramref name="keepFull"/>: 0 = Full opacity (Default), 1 = Match party opacity.</summary>
    public static int KeepSupportZonesToIndex(bool keepFull) => keepFull ? 0 : 1;

    /// <summary>Whether dropdown <paramref name="index"/> keeps support zones at full opacity (index 0 = true, 1 = false).</summary>
    public static bool KeepSupportZonesFromIndex(int index) => index != 1;

    /// <summary>Config value stored for the support-zone setting ("full" or "match").</summary>
    public static string KeepSupportZonesName(bool keepFull) => keepFull ? "full" : "match";

    /// <summary>
    /// Classifies an effect's opacity group from its owner's WorldService::GetObjectKind (@0x141bd1a10,
    /// worldservice_1.cpp:6304-6309: MyPC 1, OwnPet 2, OtherPC 3, OtherPet 4, Npc 5, Boss 6, System/World 0/7), whether the
    /// owner belongs to the local player's party, and whether the skill/buff is a friendly heal or party support zone.
    /// Own effects (1, 2), NPC/boss effects (5, 6), and system/world effects (0, 7) always stay <see cref="EffectOpacityGroup.Full"/>.
    /// </summary>
    public static EffectOpacityGroup Classify(int casterKind, bool isPartyMember, bool isSupport = false)
    {
        if (casterKind is not (3 or 4)) return EffectOpacityGroup.Full;
        if (isPartyMember) return isSupport ? EffectOpacityGroup.PartySupport : EffectOpacityGroup.Party;
        return isSupport ? EffectOpacityGroup.OtherSupport : EffectOpacityGroup.OtherPlayer;
    }

    /// <summary>Effective opacity multiplier in [0, 1] for <paramref name="group"/> under the active settings.</summary>
    public static float EffectiveAlpha(EffectOpacityGroup group, int partyOpacity, int otherOpacity, bool keepSupportZonesFull) => group switch
    {
        EffectOpacityGroup.Party => Math.Clamp(partyOpacity, 0, 100) * 0.01f,
        EffectOpacityGroup.OtherPlayer => Math.Clamp(otherOpacity, 0, 100) * 0.01f,
        EffectOpacityGroup.PartySupport => keepSupportZonesFull ? 1f : Math.Clamp(partyOpacity, 0, 100) * 0.01f,
        EffectOpacityGroup.OtherSupport => keepSupportZonesFull ? 1f : Math.Clamp(otherOpacity, 0, 100) * 0.01f,
        _ => 1f,
    };

    /// <summary>True when visual parts for <paramref name="group"/> have 0% effective opacity and can skip spawning entirely.</summary>
    public static bool ShouldSkipVisualSpawn(EffectOpacityGroup group, int partyOpacity, int otherOpacity, bool keepSupportZonesFull) =>
        group != EffectOpacityGroup.Full && EffectiveAlpha(group, partyOpacity, otherOpacity, keepSupportZonesFull) <= 0f;

    /// <summary>The four components packed into the global shader uniform <c>ms2_fx_opacity</c>:
    /// (x = party, y = other player, z = party support, w = other support).</summary>
    public static (float Party, float Other, float PartySupport, float OtherSupport) ShaderVector(int partyOpacity, int otherOpacity, bool keepSupportZonesFull)
    {
        float p = Math.Clamp(partyOpacity, 0, 100) * 0.01f;
        float o = Math.Clamp(otherOpacity, 0, 100) * 0.01f;
        return (p, o, keepSupportZonesFull ? 1f : p, keepSupportZonesFull ? 1f : o);
    }

    /// <summary>Linear radiance scale for a path-tracer effect glow light (<c>EffectGlow.IGlowing.Sample</c>): 1.0 for Full,
    /// 0.0 when effective opacity is &lt;= 0.001 (suppressing the glow light entirely), else the active effective alpha. 0 B/call.</summary>
    public static float GlowScale(EffectOpacityGroup group, int partyOpacity, int otherOpacity, bool keepSupportZonesFull)
    {
        if (group == EffectOpacityGroup.Full) return 1f;
        float oa = EffectiveAlpha(group, partyOpacity, otherOpacity, keepSupportZonesFull);
        return oa <= 0.001f ? 0f : oa;
    }
}
