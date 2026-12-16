namespace Ms2.Formats.Options;

/// <summary>
/// Combat quality-of-life options beyond the original client, stored in <c>user://settings.cfg</c> under
/// <c>[combat]</c> (never in <c>GameOption.xml</c> so retail option files stay compatible). Every option defaults to
/// off / original client look.
/// </summary>
public static class CombatOptions
{
    /// <summary>Experimental option key: distinct unusable quickslot visual cues (SP / EP / buff / lock).</summary>
    public const string QuickslotUnusableCuesKey = "quickslot_unusable_cues";
}
