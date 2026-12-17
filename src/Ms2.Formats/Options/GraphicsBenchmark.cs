using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;

namespace Ms2.Formats.Options;

/// <summary>Godot-free adapter device category (mirrors RenderingDevice.DeviceType).</summary>
public enum GpuDeviceKind
{
    Unknown = 0,
    Integrated = 1,
    Discrete = 2,
    Virtual = 3,
    Cpu = 4,
}

/// <summary>
/// CGameOption::GetBenchmarkLevel (@0x1412438f0, gameoption.cpp:1943-2035) and SetQuality (@0x14125e1f0,
/// gameoptionstruct.cpp:2059-2076): picks the first-run graphics quality tier from video memory, adapter name,
/// adapter kind, table/benchmark.xml and table/benchmarkOption.xml, and applies it to <see cref="GameOption.Graphic"/>.
/// </summary>
public static class GraphicsBenchmark
{
    /// <summary>Low-VRAM threshold (0x800 = 2048 MB) that forces tier 0 (gameoption.cpp:1950).</summary>
    public const long LowVideoMemMb = 0x800;

    static readonly string[] SoftwareAdapterTokens =
    {
        "llvmpipe", "lavapipe", "swiftshader", "microsoft basic display", "software rasterizer", "warp",
    };

    static readonly string[] ModernDiscreteTokens =
    {
        "rtx ", "rtx a", "rtx pro", "gtx 16", "gtx 1070 ti", "gtx 1080 ti", "titan xp",
        "rx 570", "rx 580", "rx 590", "rx 5500", "rx 5600", "rx 5700",
        "rx 6", "rx 7", "rx 8", "rx 9",
        "arc a", "arc b", "radeon vii", "rx vega",
        "quadro rtx", "titan rtx", "titan v", "radeon pro w6", "radeon pro w7",
    };

    static readonly string[] VariantSuffixes =
    {
        " laptop gpu", " /pcie/sse2",
        " 24gb", " 20gb", " 16gb", " 12gb", " 11gb", " 10gb", " 8gb", " 6gb", " 4gb", " 3gb", " 2gb",
    };

    /// <summary>
    /// Evaluates the hardware tier (gameoption.cpp:1943-2035, extended for post-2016 high-tier GPUs not present in the 2016 table):
    /// <list type="bullet">
    /// <item><paramref name="videoMemMb"/> &gt; 0 and &lt;= 2048 MB: tier 0.</item>
    /// <item><paramref name="deviceKind"/> == <see cref="GpuDeviceKind.Cpu"/> or a software adapter: tier 0.</item>
    /// <item><paramref name="isVendor2"/> with <paramref name="bandwidth"/> &gt; 0 (GPUManager::GetVendor() == 2): matches
    /// <paramref name="bandwidth"/> against <c>benchmarkOption.xml</c> &lt;option level bandWidth/&gt; in ascending level order.</item>
    /// <item>Otherwise: lowercases, removes trademark markers (<c>(r)</c>, <c>(tm)</c>) and repeated spaces, strips leading
    /// "nvidia " / "amd ", and looks up &lt;vga name value/&gt; in <c>benchmark.xml</c> (exact match first, then stripped of
    /// trailing VRAM/variant suffixes such as " 6gb"); if found with non-zero value, matches &lt;option level value/&gt; in
    /// <c>benchmarkOption.xml</c>.</item>
    /// <item>When unlisted: only named post-2016 high-tier discrete families receive the table's top tier so modern hardware
    /// is never downgraded; all other unlisted cards (old low-end discrete and unknown integrated GPUs) keep the client's
    /// tier 1 fallback (:2033).</item>
    /// </list>
    /// </summary>
    public static int Evaluate(
        long videoMemMb,
        string adapterName,
        XDocument benchmarkXml,
        XDocument benchmarkOptionXml,
        bool isVendor2 = false,
        ulong bandwidth = 0,
        GpuDeviceKind deviceKind = GpuDeviceKind.Unknown)
    {
        if (videoMemMb > 0 && videoMemMb <= LowVideoMemMb) return 0;

        string cleaned = CleanAdapterName(adapterName ?? "");
        if (deviceKind == GpuDeviceKind.Cpu || IsSoftwareAdapter(cleaned)) return 0;

        if (isVendor2 && bandwidth > 0)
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

        string name = StripVendorPrefix(cleaned);
        int vgaValue = FindVgaValue(benchmarkXml, name);
        if (vgaValue == 0)
        {
            string normalized = StripVariantSuffixes(name);
            if (normalized != name) vgaValue = FindVgaValue(benchmarkXml, normalized);
        }

        var optLevels = ReadOptionThresholds(benchmarkOptionXml, "value");
        if (vgaValue == 0)
        {
            if (IsModernDiscreteGpu(cleaned))
            {
                int top = 3;
                foreach (var level in optLevels.Keys) top = level;
                return top;
            }
            return 1;
        }

        int result = 0;
        foreach (var (level, threshold) in optLevels)
        {
            result = level;
            if (vgaValue <= threshold) break;
        }
        return result;
    }

    static string CleanAdapterName(string adapterName)
    {
        string s = adapterName.ToLowerInvariant().Replace("(r)", "").Replace("(tm)", "");
        var sb = new System.Text.StringBuilder(s.Length);
        bool prevSpace = true;
        foreach (char c in s)
        {
            if (char.IsWhiteSpace(c))
            {
                if (!prevSpace) { sb.Append(' '); prevSpace = true; }
            }
            else
            {
                sb.Append(c);
                prevSpace = false;
            }
        }
        if (sb.Length > 0 && sb[^1] == ' ') sb.Length--;
        return sb.ToString();
    }

    static string StripVendorPrefix(string cleanedLower)
    {
        int nv = cleanedLower.IndexOf("nvidia ", StringComparison.Ordinal);
        if (nv >= 0) return cleanedLower[(nv + "nvidia ".Length)..].TrimStart();
        if (cleanedLower.StartsWith("amd ", StringComparison.Ordinal)) return cleanedLower["amd ".Length..].TrimStart();
        return cleanedLower;
    }

    static string StripVariantSuffixes(string lowered)
    {
        string s = lowered.Trim();
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var suffix in VariantSuffixes)
            {
                if (s.EndsWith(suffix, StringComparison.Ordinal))
                {
                    s = s[..^suffix.Length].TrimEnd();
                    changed = true;
                }
            }
        }
        return s;
    }

    static bool IsSoftwareAdapter(string lowered)
    {
        foreach (var tok in SoftwareAdapterTokens)
            if (lowered.Contains(tok, StringComparison.Ordinal)) return true;
        return false;
    }

    static bool IsModernDiscreteGpu(string lowered)
    {
        foreach (var tok in ModernDiscreteTokens)
            if (lowered.Contains(tok, StringComparison.Ordinal)) return true;
        return false;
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
