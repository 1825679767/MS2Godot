using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;

namespace Ms2.Formats.Options;

/// <summary>
/// CGameOption::GetBenchmarkLevel (@0x1412438f0, gameoption.cpp:1943-2035) and SetQuality (@0x14125e1f0,
/// gameoptionstruct.cpp:2059-2076): picks the first-run graphics quality tier from video memory, adapter name,
/// table/benchmark.xml and table/benchmarkOption.xml, and applies it to <see cref="GameOption.Graphic"/>.
/// </summary>
public static class GraphicsBenchmark
{
    /// <summary>Low-VRAM threshold (0x800 = 2048 MB) that forces tier 0 (gameoption.cpp:1950).</summary>
    public const long LowVideoMemMb = 0x800;

    /// <summary>
    /// Evaluates the client's hardware tier (gameoption.cpp:1943-2035):
    /// <list type="bullet">
    /// <item><paramref name="videoMemMb"/> &gt; 0 and &lt;= 2048 MB: tier 0.</item>
    /// <item><paramref name="isVendor2"/> (GPUManager::GetVendor() == 2): matches <paramref name="bandwidth"/> against
    /// <c>benchmarkOption.xml</c> &lt;option level bandWidth/&gt; in ascending level order.</item>
    /// <item>Otherwise: strips leading "NVIDIA ", lowercases, looks up &lt;vga name value/&gt; in <c>benchmark.xml</c>; if
    /// found with non-zero value, matches &lt;option level value/&gt; in <c>benchmarkOption.xml</c> in ascending level order,
    /// else returns default tier 1 (:2033).</item>
    /// </list>
    /// </summary>
    public static int Evaluate(
        long videoMemMb,
        string adapterName,
        XDocument benchmarkXml,
        XDocument benchmarkOptionXml,
        bool isVendor2 = false,
        ulong bandwidth = 0)
    {
        if (videoMemMb > 0 && videoMemMb <= LowVideoMemMb) return 0;

        if (isVendor2)
        {
            var levels = ReadOptionThresholds(benchmarkOptionXml, "bandWidth");
            int tier = 0;
            foreach (var (level, threshold) in levels)
            {
                tier = level;
                if (bandwidth <= (ulong)Math.Max(threshold, 0)) break;
            }
            return tier;
        }

        string name = adapterName ?? "";
        int nv = name.IndexOf("NVIDIA ", StringComparison.Ordinal);
        if (nv >= 0) name = name[(nv + "NVIDIA ".Length)..];
        name = name.ToLowerInvariant();

        int vgaValue = FindVgaValue(benchmarkXml, name);
        if (vgaValue == 0) return 1;

        var optLevels = ReadOptionThresholds(benchmarkOptionXml, "value");
        int result = 0;
        foreach (var (level, threshold) in optLevels)
        {
            result = level;
            if (vgaValue <= threshold) break;
        }
        return result;
    }

    static int FindVgaValue(XDocument benchmarkXml, string loweredAdapterName)
    {
        var root = benchmarkXml?.Root;
        if (root == null || root.Name != "ms2") return 0;
        foreach (var vga in root.Elements("vga"))
        {
            string vgaName = ((string)vga.Attribute("name") ?? "").ToLowerInvariant();
            if (vgaName == loweredAdapterName)
                return int.TryParse((string)vga.Attribute("value"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;
        }
        return 0;
    }

    static SortedDictionary<int, long> ReadOptionThresholds(XDocument optionXml, string attrName)
    {
        var map = new SortedDictionary<int, long>();
        var root = optionXml?.Root;
        if (root == null || root.Name != "ms2") return map;
        foreach (var opt in root.Elements("option"))
        {
            int level = int.TryParse((string)opt.Attribute("level"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int l) ? l : 0;
            long val = long.TryParse((string)opt.Attribute(attrName), NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : 0;
            map.TryAdd(level, val);
        }
        return map;
    }

    /// <summary>
    /// SetQuality(state, quality, bFollow = 1) (@0x14125e1f0, gameoptionstruct.cpp:2059-2076):
    /// sets Quality, ShadowLevel = quality, EffectStep = clamp(quality, 1, 3), and DisplayHdr = table.IsHdrSupported(quality).
    /// </summary>
    public static void ApplyQuality(GameOption.Graphic g, int quality, GraphicOptionTable table = null)
    {
        if (g == null) return;
        g.Quality = quality;
        g.ShadowLevel = quality;
        g.EffectStep = Math.Clamp(quality, 1, 3);
        if (table != null) g.DisplayHdr = table.IsHdrSupported(quality);
    }
}
