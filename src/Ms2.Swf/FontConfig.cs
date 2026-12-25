using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Ms2.Swf;

/// <summary>
/// One [FontConfig "name"] section of the client's Data/Resource/gfx/fontconfig.txt (FontConfigSet::Parse @0x1422f9fb0,
/// fontconfig.cpp:389-507): the movie that holds the language's fonts and which of them stands for each flash font class.
/// The client gives both to the loader (FontConfig::Apply @0x1422f9dd0), so a text of a mapped class draws with that font
/// in place of the font library's own.
/// </summary>
public sealed class FontConfig
{
    /// <summary>The fontlib movie without its extension ("fonts_cn"); null when the section names none.</summary>
    public string Library { get; private set; }

    readonly Dictionary<string, string> map = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The name of the library's font for <paramref name="fontClass"/>; null when the section does not map it.</summary>
    public string FontOf(string fontClass) => fontClass != null && map.TryGetValue(fontClass, out var f) ? f : null;

    static readonly Regex Section = new(@"^\[\s*FontConfig\s*""([^""]*)""\s*\]", RegexOptions.CultureInvariant);
    static readonly Regex FontLib = new(@"^fontlib\s*""([^""]*)""", RegexOptions.CultureInvariant);
    static readonly Regex Map = new(@"^map\s*""([^""]*)""\s*=\s*""([^""]*)""", RegexOptions.CultureInvariant);

    /// <summary>The section <paramref name="name"/> of the file's text; null when it is not there or names no library.</summary>
    public static FontConfig Parse(string text, string name)
    {
        FontConfig found = null;
        bool inside = false;
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var line = raw.Trim(' ', '\t', '\r', '\uFEFF');
            if (Section.Match(line) is { Success: true } s)
            {
                inside = found == null && string.Equals(s.Groups[1].Value, name, StringComparison.OrdinalIgnoreCase);
                if (inside) found = new FontConfig();
            }
            else if (!inside) continue;
            else if (FontLib.Match(line) is { Success: true } l)
                found.Library ??= System.IO.Path.GetFileNameWithoutExtension(l.Groups[1].Value);
            else if (Map.Match(line) is { Success: true } m) found.map[m.Groups[1].Value] = m.Groups[2].Value;
        }
        return found?.Library == null ? null : found;
    }
}
