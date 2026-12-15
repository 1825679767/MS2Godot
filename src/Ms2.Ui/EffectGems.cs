using System.Collections.Generic;
using System.Globalization;
using Ms2.Formats.Pack;

namespace Ms2.Ui;

/// <summary>
/// The effect gems of CItemGemPropertyTable (table/itemgemproperty_effect.xml, itemgempropertytable.cpp:73-75): each row's gem
/// id and the effect its CGemEffect (type 10) keeps on the wearer (CGemEffectData::vfunc_1, @0x1405acd40: the "Effect" attribute).
/// </summary>
public sealed class EffectGems
{
    /// <summary>GEM_EFFECT (itemgem.h): the gem type of an effect gem (CGemEffect, itemgem.cpp:843).</summary>
    public const int GemType = 10;

    readonly Dictionary<int, string> effects = new();

    public int Count => effects.Count;
    public IEnumerable<KeyValuePair<int, string>> All => effects;

    /// <summary>CGemEffect::GetData (@0x1405a68d0)'s m_strEffect for a gem id; null when the table has no such gem.</summary>
    public string Find(int id) => effects.TryGetValue(id, out var e) ? e : null;

    /// <summary>
    /// LoadGems&lt;CGemEffectData&gt;(..., "effect") (itemgempropertytable.cpp:306-345): each available &lt;effect&gt; under
    /// &lt;ms2&gt; with a nonzero id, a later one of the same id replacing the kept one. No file: none.
    /// </summary>
    public static EffectGems Load(PackSet packs)
    {
        var t = new EffectGems();
        const string path = "table/itemgemproperty_effect.xml";
        if (packs == null || !packs.Exists("Xml", path)) return t;
        var root = Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", path)).Root;
        if (root == null || root.Name.LocalName != "ms2") return t;
        foreach (var e in root.Elements("effect"))
        {
            if (!FeatureElements.IsAvailable(packs, e)) continue;
            if (!uint.TryParse((string)e.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint id) || id == 0) continue;
            t.effects[(int)id] = (string)e.Attribute("Effect") ?? "";
        }
        return t;
    }

    /// <summary>A table made from rows (the tests).</summary>
    public static EffectGems Of(params (int Id, string Effect)[] rows)
    {
        var t = new EffectGems();
        foreach (var (id, effect) in rows) t.effects[id] = effect;
        return t;
    }
}
