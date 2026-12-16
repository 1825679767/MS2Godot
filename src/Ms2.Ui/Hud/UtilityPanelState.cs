namespace Ms2.Ui.Hud;

/// <summary>
/// Opt-in character dialog settings helper for remembering open/closed state and display mode of lightweight HUD utility
/// panels (DPS meters, quest guide, minimap) across relog in <c>&lt;TypeName&gt;.xml</c> inside
/// <see cref="ICharacterFolder"/>. Intentional QoL extension over the original client (which keeps transform only on most
/// utility dialogs and resets DPS meter open/mode and quest guide collapse on relog).
/// </summary>
public static class UtilityPanelState
{
    public const string PanelElement = "panel";

    /// <summary>Reads the saved open/closed flag from <c>&lt;typeName&gt;.xml</c>, or null when no flag was stored.</summary>
    public static bool? ReadOpen(ICharacterFolder folder, string typeName)
    {
        if (folder == null || string.IsNullOrEmpty(typeName)) return null;
        var s = DialogSettings.Parse(typeName, folder.Read(typeName + ".xml"));
        if (s?.Root.Element(PanelElement)?.Attribute("open") == null) return null;
        bool open = false;
        s.Get(PanelElement, "open", ref open);
        return open;
    }

    /// <summary>Updates the saved open/closed flag in <c>&lt;typeName&gt;.xml</c> while preserving any existing transform
    /// or other elements stored in that file.</summary>
    public static void WriteOpen(ICharacterFolder folder, string typeName, bool open, int? mode = null)
    {
        if (folder == null || string.IsNullOrEmpty(typeName)) return;
        var s = DialogSettings.Parse(typeName, folder.Read(typeName + ".xml")) ?? new DialogSettings(typeName);
        s.Set(PanelElement, "open", open);
        if (mode is int m) s.Set(PanelElement, "mode", m);
        folder.Write(typeName + ".xml", s.ToString());
    }

    /// <summary>Reads a clamped display mode from <paramref name="s"/>, keeping <paramref name="fallback"/> when absent.</summary>
    public static int ReadMode(DialogSettings s, int maxExclusive, int fallback = 0)
    {
        if (s == null || maxExclusive <= 0) return fallback;
        int m = fallback;
        s.Get(PanelElement, "mode", ref m);
        return m >= 0 && m < maxExclusive ? m : fallback;
    }

    /// <summary>Writes <c>&lt;panel open="..." mode="..." /&gt;</c> into <paramref name="s"/>.</summary>
    public static void WritePanel(DialogSettings s, bool open, int mode)
    {
        if (s == null) return;
        s.Set(PanelElement, "open", open);
        s.Set(PanelElement, "mode", mode);
    }
}
