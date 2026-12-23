using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Every additional effect level of the data set (the table the game reads, GameTables.NewAdditionalTable) and the effect xmls its
/// motion effects name (start, keep, stop, invoke, the overlap start / keep / end rows): each part type of each of them is one the
/// port draws or one listed here as ignored. The counts are printed in the shape of the status visual census (levels with an
/// effect, referenced files, files the data lacks, files with a part the port does not draw), so a part type that
/// is new in the data, or a level whose effect xml went missing, fails here before a live run shows it.
/// </summary>
[DataFixture]
public class BuffVisualSweepTests
{
    /// <summary>The part kinds the effect layer makes (RegionSkills.Play, the strip, light, sound and screen parts).</summary>
    static readonly HashSet<int> Drawn = new()
    {
        EffectSkipTable.TypeNif, EffectSkipTable.TypeSoundEvent, EffectSkipTable.ParseEffectType("soundMusic"), EffectSkipTable.TypeLight,
        EffectSkipTable.TypeSwoosh, EffectSkipTable.TypeVibrate, EffectSkipTable.TypeChaosLight, EffectSkipTable.TypeLightning,
        EffectSkipTable.TypeBeam, EffectSkipTable.TypeScreenMasking, EffectSkipTable.TypeRandom,
        EffectSkipTable.TypeMonochrome, EffectSkipTable.TypeRadialBlur, EffectSkipTable.TypeGaussianBlur, EffectSkipTable.TypePostShimmer,
    };

    /// <summary>The part kinds a buff effect names that the effect layer does not draw: textureoverride (a model texture swap).
    /// Each is listed with the reason it stays out; any other part
    /// type the data names makes the sweep fail until it is drawn or listed.</summary>
    static readonly Dictionary<string, string> Ignored = new(StringComparer.OrdinalIgnoreCase)
    {
        ["textureoverride"] = "swaps a texture of the target's model; no model texture override is ported",
    };

    static IEnumerable<(string Field, string Effect)> Effects(AdditionalLevelData l)
    {
        yield return ("start", l.StartEffect);
        yield return ("keep", l.KeepEffect);
        yield return ("stop", l.StopEffect);
        yield return ("invoke", l.InvokeEffect);
        if (l.OverlapKeep is not { } o) yield break;
        foreach (var r in o.Start) yield return ("overlapstart", r.Effect);
        foreach (var r in o.Keep) yield return ("overlapkeep", r.Effect);
        foreach (var r in o.End) yield return ("overlapend", r.Effect);
    }

    [Test, GameData]
    public void EveryEffectOfEveryLevelResolvesAndEveryPartTypeIsDrawnOrListedAsIgnored()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var effects = new EffectTable(packs);
        var table = GameTables.NewAdditionalTable(packs);

        var files = new Dictionary<string, (bool Found, HashSet<string> Types)>(StringComparer.OrdinalIgnoreCase);
        var byField = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int ids = 0, levels = 0, withEffect = 0, allDraw = 0, partial = 0, withMissing = 0;
        var unknown = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var d in table.LoadAll())
        {
            ids++;
            foreach (var l in d.Levels)
            {
                levels++;
                bool any = false, missing = false, unsupported = false;
                foreach (var (field, effect) in Effects(l))
                {
                    if (string.IsNullOrEmpty(effect)) continue;
                    any = true;
                    byField[field] = byField.GetValueOrDefault(field) + 1;
                    if (!files.TryGetValue(effect, out var f))
                    {
                        var parts = effects.Get(effect);
                        var types = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        if (parts != null)
                            foreach (var p in parts)
                                if (!Drawn.Contains(p.TypeId)) types.Add(p.Type ?? "");
                        files[effect] = f = (parts != null, types);
                    }
                    if (!f.Found) missing = true;
                    foreach (var t in f.Types)
                    {
                        unsupported = true;
                        if (!Ignored.ContainsKey(t)) unknown.Add(t);
                    }
                }
                if (!any) continue;
                withEffect++;
                if (missing) withMissing++;
                if (unsupported) partial++;
                if (!missing && !unsupported) allDraw++;
            }
        }
        var missingFiles = files.Where(f => !f.Value.Found).Select(f => f.Key).OrderBy(f => f, StringComparer.Ordinal).ToList();
        var partialFiles = files.Where(f => f.Value.Types.Count > 0).ToList();
        var ignoredLevels = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var f in partialFiles) foreach (var t in f.Value.Types) ignoredLevels[t] = ignoredLevels.GetValueOrDefault(t) + 1;
        TestContext.Out.WriteLine($"{ids} ids, {levels} levels; levels with an effect {withEffect}, all parts drawn {allDraw}, with an ignored part {partial}, with a missing xml {withMissing}");
        TestContext.Out.WriteLine("references by field: " + string.Join(", ", byField.Select(kv => $"{kv.Key} {kv.Value}")));
        TestContext.Out.WriteLine($"referenced effect files {files.Count}, missing {missingFiles.Count}, with an ignored part {partialFiles.Count}");
        TestContext.Out.WriteLine("ignored part types by file: " + string.Join(", ", ignoredLevels.Select(kv => $"{kv.Key} {kv.Value}")));
        TestContext.Out.WriteLine("missing files: " + string.Join(" | ", missingFiles));

        Assert.That(levels, Is.GreaterThan(10000), "the table is read");
        Assert.That(files.Count, Is.GreaterThan(1000), "the effects are read");
        Assert.That(unknown, Is.Empty, "a part type that is neither drawn nor listed as ignored");
        Assert.That(allDraw, Is.GreaterThan(withEffect * 0.97), "nearly every level with an effect draws all of its parts");
        // the data lacks a few files the client's xml also names; more than that is a lookup that broke
        Assert.That(missingFiles.Count, Is.InRange(1, 60), "the effect xmls the table names that the data lacks");
    }
}
