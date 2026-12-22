using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The transitions of every worn kfm model (an item asset that names a kfm, CKfmModel), both data sets: each pair of its
/// sequences by the transition type its kfm gives them (NiKFMTool::GetTransition). A worn kfm model follows the body's
/// sequences with its own actor manager, so a BLEND holds the destination on its first frame for the blend
/// (NiControllerSequence::StartBlend, NiControllerSequence.cpp:1096-1117; EquipApplier's KfmFollow) and a CROSSFADE plays both.
/// Restore: 496 kfm files, 1158 pairs BLEND (67 files), 116 BLEND 0 (a cut), 1220 CROSSFADE; GMS2: 451, 880 (49), 116, 1184.
/// </summary>
[DataFixture]
public class ItemKfmBlendSweepTests
{
    [Test, GameData]
    public void EveryWornKfmTransitionIsCounted()
    {
        using var packs = new PackSet(DataSets.Dir());
        var spec = new NifSpec(NifEnv.NifXml());
        var items = new EffectAttachSweepTests.ItemModels(packs, spec);
        const string archive = "Resource/Model/Item";
        var seen = new Dictionary<string, KfmFile>(StringComparer.Ordinal);
        var byType = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var defaults = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var firstBlend = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (id, slot, a, _) in items.Assets())
        {
            string name = ((string)a.Attribute("name") ?? "").Trim();
            if (name.Length == 0 || name.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)) continue;
            string kfmName = name.Replace("urn:gamebryo-animation:", "").Replace("urn:", "").ToLowerInvariant();
            if (!seen.TryGetValue(kfmName, out var kfm))
            {
                string entry = packs.FindByFileName(archive, kfmName + ".kfm");
                kfm = entry == null ? null : KfmFile.LoadEntry(packs, archive, entry);
                seen[kfmName] = kfm;
                if (kfm == null) continue;
                string d = $"{kfm.DefaultNonSync?.Type} {kfm.DefaultNonSync?.Duration:0.###}";
                defaults[d] = defaults.GetValueOrDefault(d) + 1;
                foreach (var s in kfm.Sequences)
                    foreach (var t in kfm.Sequences)
                    {
                        if (s.Id == t.Id) continue;
                        var tr = kfm.GetTransition(s.Id, t.Id);
                        string k = tr == null ? "none" : $"{tr.Type}{(tr.Duration > 0 ? "" : " 0")}";
                        byType[k] = byType.GetValueOrDefault(k) + 1;
                        if (tr?.Type == KfmFile.TransitionType.Blend && tr.Duration > 0)
                            firstBlend.TryAdd(kfmName, $"{id} {slot} {kfmName}: {s.Name} -> {t.Name} {tr.Duration:0.###} s");
                    }
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: {seen.Count(kv => kv.Value != null)} worn kfm files ({seen.Count(kv => kv.Value == null)} not found); " +
            $"default nonsync: {string.Join(", ", defaults.Select(kv => $"{kv.Key} x{kv.Value}"))}");
        TestContext.Out.WriteLine($"{DataSets.Var}: sequence pairs by transition: {string.Join(", ", byType.Select(kv => $"{kv.Key} {kv.Value}"))}");
        TestContext.Out.WriteLine($"{DataSets.Var}: {firstBlend.Count} kfm files with a BLEND; first: {string.Join(" | ", firstBlend.Values.Take(8))}");
        items.Unread.Check();
        Assert.That(seen.Count(kv => kv.Value != null), Is.GreaterThan(0), "items wear kfm models (capes, weapons)");
        Assert.That(byType.GetValueOrDefault("Blend"), Is.GreaterThan(0), "worn kfm models change sequences with a BLEND (11300136: Idle_A to Attack_Idle_A)");
    }
}
