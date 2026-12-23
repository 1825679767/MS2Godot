using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Pack;

namespace Ms2.Formats.World;

/// <summary>
/// The client's tunable constants (Common::Constants): Xml.m2d : table/constants.xml and table/colorconstants.xml
/// (&lt;v key value/&gt;), which override the defaults compiled into the client (passed in by the caller).
/// </summary>
public sealed class ClientConstants
{
    readonly Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);
    readonly BalanceOverlay overlay;

    /// <summary>A constant's text: the connected server's number (<see cref="BalanceOverlay"/>), else the tables'; none for one past
    /// the server's count of its list.</summary>
    bool TryGet(string key, out string text)
    {
        text = null;
        var server = overlay?.Current ?? BalanceSet.Empty;
        return !server.IsPastCount(key) && (server.Constants.TryGetValue(key, out text) || values.TryGetValue(key, out text));
    }

    /// <summary>The constants whose number the connected server has otherwise than the tables: key, the tables' text (null without a
    /// row) and the server's (null for one past its count of the list).</summary>
    public IEnumerable<(string Key, string Own, string Server)> ServerChanges()
    {
        if (overlay == null) yield break;
        foreach (var (key, text) in overlay.Current.Constants)
        {
            var own = values.GetValueOrDefault(key);
            // Without a row the client's own number is in its code, so the server's is always told, a 0 too.
            if (own == null || Ms2.Formats.Text.ArgumentFormat.Atof(own) != Ms2.Formats.Text.ArgumentFormat.Atof(text)) yield return (key, own, text);
        }
        foreach (var (key, own) in values)
            if (overlay.Current.IsPastCount(key)) yield return (key, own, null);
    }

    /// <summary>Constants from key/value pairs (tests, tools).</summary>
    public ClientConstants(IEnumerable<KeyValuePair<string, string>> pairs)
    {
        foreach (var (k, v) in pairs) values[k] = v;
    }

    /// <summary>
    /// Common::Constants::LoadFiles (unit_1402ab440_constantsblocks.cpp:1354) reads each file's &lt;ms2&gt; through
    /// FUN_14028faa0(root, "v", "key"): one row per key, picked by locale and feature, and sets each picked row's value.
    /// <paramref name="rows"/> is that pick (Ms2.Ui FeatureElements.Constants passes it).
    /// </summary>
    public ClientConstants(PackSet packs, Func<XElement, IEnumerable<XElement>> rows)
    {
        overlay = BalanceOverlay.Of(packs);
        foreach (var entry in new[] { "table/constants.xml", "table/colorconstants.xml" })
        {
            if (!packs.Exists("Xml", entry)) continue;
            var root = GameStrings.Parse(packs.Read("Xml", entry)).Root;
            if (root == null || root.Name != "ms2") continue;
            foreach (var v in rows(root))
            {
                var k = (string)v.Attribute("key");
                if (k != null) values[k] = (string)v.Attribute("value");
            }
        }
    }

    /// <summary>A string constant (Value&lt;CString&gt;); <paramref name="def"/> when the tables do not set it.</summary>
    public string String(string key, string def) => TryGet(key, out var s) && s != null ? s : def;
    /// <summary>A constant's text; null when it is not in the tables.</summary>
    public string String(string key) => TryGet(key, out var s) ? s : null;

    /// <summary>A list constant (Values&lt;CString&gt;): Values&lt;T&gt;::Define (unit_1402ab440_constantsblocks.cpp:366) collects
    /// key0, key1, ... until one is missing; empty when the tables do not set key0.</summary>
    public string[] Strings(string key)
    {
        List<string> list = null;
        for (int i = 0; TryGet(key + i.ToString(CultureInfo.InvariantCulture), out var s); i++)
            (list ??= new()).Add(s ?? "");
        return list?.ToArray() ?? Array.Empty<string>();
    }

    /// <summary>The keys the tables set (each one's picked row).</summary>
    public IEnumerable<string> Keys => values.Keys;

    /// <summary>An int constant (Value&lt;int&gt;, GetOr): Constants::Lookup(int*) (@0x1402bb340,
    /// unit_1402ab440_constantsblocks.cpp:477) reads a set key with FUN_140718170, atoi (packetlogger.cpp:144): the leading
    /// number, 0 without one, never the default. <paramref name="def"/> only when the tables do not set the key.</summary>
    public int Int(string key, int def) =>
        TryGet(key, out var s) && s != null ? ReservedWords.Atoi(s) : def;

    /// <summary>An unsigned int constant (Value&lt;unsigned int&gt;, GetOr): Constants::Lookup(unsigned int*) (@0x1402bb470,
    /// unit_1402ab440_constantsblocks.cpp:497) reads a set key with ParseUInt (@0x1407181d0, packetlogger.cpp:149),
    /// (unsigned int)atoi: the leading number, 0 without one, never the default. <paramref name="def"/> only when the tables do not set the key.</summary>
    public uint UInt(string key, uint def) =>
        TryGet(key, out var s) && s != null ? unchecked((uint)ReservedWords.Atoi(s)) : def;

    /// <summary>A 64-bit int constant (Value&lt;__int64&gt;, GetOr): Constants::Lookup(__int64*) (@0x1402bbbd0,
    /// unit_1402ab440_constantsblocks.cpp:614) reads a set key with FUN_1407182f0 (@0x1407182f0, packetlogger.cpp:166),
    /// _atoi64: the leading number, 0 without one, never the default. <paramref name="def"/> only when the tables do not set the key.</summary>
    public long Long(string key, long def) =>
        TryGet(key, out var s) && s != null ? ReservedWords.Atoi64(s) : def;

    /// <summary>A float constant (Value&lt;float&gt;, GetOr @0x1402bb710): Constants::Lookup(float*) (@0x1402bb680, :532) reads a
    /// set key with FUN_140718450, (float)atof (packetlogger.cpp:186), so the tables' "0.8f" is 0.8 and a value without a
    /// leading number is 0. <paramref name="def"/> only when the tables do not set the key.</summary>
    public float Float(string key, float def) =>
        TryGet(key, out var s) && s != null ? (float)Ms2.Formats.Text.ArgumentFormat.Atof(s) : def;

    /// <summary>A bool constant (Value&lt;bool&gt;, GetOr): FUN_140718390 (packetlogger.cpp:180), true when the text holds any of
    /// "1oOtT"; <paramref name="def"/> when the tables do not set it.</summary>
    public bool Bool(string key, bool def) =>
        TryGet(key, out var s) && s != null ? s.IndexOfAny(BoolChars) >= 0 : def;
    static readonly char[] BoolChars = { '1', 'o', 'O', 't', 'T' };

    /// <summary>A colour constant ("0xa2ff8c" or "8cafff") as r, g, b in 0..1.</summary>
    public (float r, float g, float b) Color(string key, (float, float, float) def)
    {
        if (!TryGet(key, out var s) || s == null) return def;
        s = s.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s[2..];
        if (!uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint c)) return def;
        return (((c >> 16) & 0xff) / 255f, ((c >> 8) & 0xff) / 255f, (c & 0xff) / 255f);
    }
}
