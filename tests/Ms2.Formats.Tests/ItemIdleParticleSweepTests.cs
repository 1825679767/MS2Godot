using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Census of the item idle effects (idle, battleIdle, characterIdle, characterBattleIdle) whose nif parts hold emitting
/// particle systems, both data sets. CNifEffect attaches the whole loaded nif under the effect root (nifeffectparam.cpp:779-780), so each of these runs its
/// systems on the item; EffectNif.Build runs them as a particle-only scene (<see cref="EffectScene.LoadParticlesOnly"/>).
/// Every such nif reads as one, and the staff of #224's (Eff_Item_BalrogStaff_Keep_01) is among them.
/// </summary>
[DataFixture]
public class ItemIdleParticleSweepTests
{
    [Test, GameData]
    public void ItemIdleNifPartsWithParticleSystemsReadAsParticleScenes()
    {
        var dir = DataSets.Dir();
        using var packs = new PackSet(dir);
        var spec = new NifSpec(NifEnv.NifXml());
        var table = new EffectTable(packs);
        var scenes = new Dictionary<string, (int Systems, string Error)>(StringComparer.Ordinal);
        int nifParts = 0, particleParts = 0;
        var items = new SortedSet<int>();
        var failed = new List<string>();
        foreach (var (id, names) in ItemIdleStripSweepTests.IdleNames(packs))
            foreach (var name in names)
            {
                if (name.Length == 0 || table.Get(name) is not { } parts) continue;
                foreach (var p in parts)
                {
                    if (p.TypeId != EffectSkipTable.TypeNif || string.IsNullOrEmpty(p.FilePath)) continue;
                    string entry = p.FilePath.Replace('\\', '/').ToLowerInvariant();
                    if (!packs.Exists("Resource/Model/Effect", entry)) continue;
                    nifParts++;
                    if (!scenes.TryGetValue(entry, out var s))
                    {
                        var raw = packs.Read("Resource/Model/Effect", entry);
                        if (raw.AsSpan().IndexOf("NiPSParticleSystem"u8) < 0 && raw.AsSpan().IndexOf("NiPSMeshParticleSystem"u8) < 0) s = (0, null);
                        else
                        {
                            try { s = (EffectScene.LoadParticlesOnly(NifFile.Load(spec, raw), started: true)?.Systems.Count ?? -1, null); }
                            catch (Exception ex) { s = (-1, ex.Message); }
                        }
                        scenes[entry] = s;
                        if (s.Systems < 0) failed.Add($"{entry}: {s.Error ?? "no emitting system read"}");
                    }
                    if (s.Systems > 0) { particleParts++; items.Add(id); }
                }
            }
        int nifs = scenes.Count(kv => kv.Value.Systems > 0);
        TestContext.Progress.WriteLine($"{DataSets.Var}: {nifParts} item idle nif parts, {particleParts} with particle systems " +
            $"({nifs} nifs, {scenes.Where(kv => kv.Value.Systems > 0).Sum(kv => kv.Value.Systems)} systems, {items.Count} items); " +
            $"{failed.Count} nifs with particle blocks but no emitting system");
        foreach (var f in failed.Take(30)) TestContext.Progress.WriteLine("  " + f);
        Assert.That(scenes.TryGetValue("item/passive/eff_item_balrogstaff_keep_01.nif", out var staff) && staff.Systems == 6,
            "the staff's idle nif runs its six systems");
        Assert.That(particleParts, Is.GreaterThan(0));
    }
    /// <summary>
    /// Every weapon effect file a worn item can play, both data sets: each item idle effect (the four idle slots) and each
    /// enchant glow (<see cref="EnchantEffectTable.Nif"/> for every weapon kind that can glow, every glow grade, with and
    /// without a limit break, in shape 1 and every enchantShape an item of that kind names). Each of their nif parts is built
    /// the way EffectNif.Build does: the nif from the effect package with its glow weights (<see cref="GlowWeights.Load"/>),
    /// its model (<see cref="ModelData.Load"/>) and, where it holds particle blocks, its particle-only scene, which must run
    /// at least one system. A part draws when it has a mesh or a system. Counted per kind of file.
    /// </summary>
    [Test, GameData]
    public void EveryWeaponEffectNifPartResolvesBuildsAndEmits()
    {
        const string archive = "Resource/Model/Effect";
        var dir = DataSets.Dir();
        using var packs = new PackSet(dir);
        var spec = new NifSpec(NifEnv.NifXml());
        var table = new EffectTable(packs);
        var enchants = new EnchantEffectTable(packs);
        // the effect files: item idle ones, then the glow of every (weapon kind, grade, limit break, shape)
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);   // file -> "idle" or "glow"
        foreach (var (_, names) in ItemIdleStripSweepTests.IdleNames(packs))
            foreach (var name in names)
                if (name.Length > 0) files.TryAdd(name, "idle");
        var shapes = new SortedDictionary<int, SortedSet<int>>();
        // the items as IdleNames reads them: rows of the itemdata/ files (KMS), one item/ file per item (GMS2)
        foreach (var entry in packs.List("Xml").Where(e => (e.StartsWith("itemdata/", StringComparison.Ordinal) || e.StartsWith("item/", StringComparison.Ordinal)) && e.EndsWith(".xml", StringComparison.Ordinal)))
        {
            XDocument x;
            try { x = PackXml.Parse(packs.Read("Xml", entry)); } catch (System.Xml.XmlException) { continue; }
            bool perFile = entry.StartsWith("item/", StringComparison.Ordinal);
            var rows = perFile ? new[] { x.Root } : x.Root?.Elements("item") ?? Enumerable.Empty<XElement>();
            foreach (var it in rows)
            {
                if (it == null) continue;
                var prop = it.Descendants("property").FirstOrDefault();
                if (!int.TryParse((string)prop?.Attribute("type"), out int type) || type != 1
                    || !int.TryParse((string)prop.Attribute("subtype"), out int sub)) continue;
                // a GMS2 item file writes 16 for every weapon; the weapon kind is the id group (ItemData.Gms2EquipSubtype)
                if (perFile && int.TryParse(Path.GetFileNameWithoutExtension(entry), out int id)
                    && id / 100000 is (>= 130 and <= 134) or 140 or 141 or (>= 150 and <= 156) or (>= 180 and <= 183)) sub = id / 100000 % 100;
                if (!EnchantEffectTable.CanGlow(1, sub)) continue;
                var set = shapes.TryGetValue(sub, out var s0) ? s0 : shapes[sub] = new SortedSet<int> { 1 };
                if (int.TryParse((string)it.Descendants("effect").FirstOrDefault()?.Attribute("enchantShape"), out int shape)) set.Add(shape);
            }
        }
        int glowKinds = 0;
        var missingGlow = new List<string>();
        foreach (var (sub, set) in shapes)
        {
            bool any = false;
            foreach (int shape in set)
                foreach (int level in new[] { 5, 10, 13, 15 })
                    foreach (int lb in new[] { 0, 1 })
                    {
                        string name = enchants.Nif(sub, level, lb, shape);
                        if (name.Length == 0) continue;
                        any = true;
                        if (table.Get(name) == null) { missingGlow.Add($"weapon {sub} level {level} limit break {lb} shape {shape}: {name}"); continue; }
                        files.TryAdd(name, "glow");
                    }
            if (any) glowKinds++;
        }
        var count = new SortedDictionary<string, int>(StringComparer.Ordinal);
        void Count(string k) => count[k] = count.GetValueOrDefault(k) + 1;
        var built = new Dictionary<string, (int Meshes, int Systems, string Error)>(StringComparer.Ordinal);
        var bad = new List<string>();
        var gaps = new List<string>();   // what the data names but does not hold: the client opens nothing there either
        var silent = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (file, kind) in files)
        {
            if (table.Get(file) is not { } parts) { Count($"{kind} file missing"); gaps.Add($"{file}: no such effect file"); continue; }
            Count($"{kind} file");
            foreach (var p in parts)
            {
                if (p.TypeId != EffectSkipTable.TypeNif || string.IsNullOrEmpty(p.FilePath)) continue;
                string entry = p.FilePath.Replace('\\', '/').ToLowerInvariant();
                if (!packs.Exists(archive, entry)) { Count($"{kind} nif part missing"); gaps.Add($"{file}: {entry} not in the effect package"); continue; }
                if (!built.TryGetValue(entry, out var b))
                {
                    try
                    {
                        var raw = packs.Read(archive, entry);
                        var md = ModelData.Load(GlowWeights.Load(spec, packs, archive, entry));
                        int systems = 0;
                        if (raw.AsSpan().IndexOf("NiPSParticleSystem"u8) >= 0 || raw.AsSpan().IndexOf("NiPSMeshParticleSystem"u8) >= 0)
                            systems = EffectScene.LoadParticlesOnly(NifFile.Load(spec, raw), started: true)?.Systems.Count ?? -1;
                        b = (md.Meshes.Count, systems, systems < 0 ? "particle blocks but no emitting system" : null);
                    }
                    catch (Exception ex) { b = (0, 0, ex.GetType().Name + ": " + ex.Message); }
                    built[entry] = b;
                }
                Count($"{kind} nif part");
                if (b.Error != null) { bad.Add($"{file}: {entry}: {b.Error}"); continue; }
                if (b.Systems > 0) Count($"{kind} nif part emits");
                if (b.Meshes > 0) Count($"{kind} nif part has meshes");
                if (b.Meshes == 0 && b.Systems <= 0) silent.Add(entry);
            }
        }
        TestContext.Progress.WriteLine($"{DataSets.Var}: {files.Count} weapon effect files ({glowKinds} weapon kinds with glow rows), " +
            $"{built.Count} distinct nifs, {silent.Count} that draw nothing");
        foreach (var (k, c) in count) TestContext.Progress.WriteLine($"  {k}: {c}");
        foreach (var m in missingGlow.Take(40)) TestContext.Progress.WriteLine("  data has no glow file for " + m);
        foreach (var g in gaps) TestContext.Progress.WriteLine("  data gap " + g);
        foreach (var e in silent.Take(20)) TestContext.Progress.WriteLine("  draws nothing " + e);
        foreach (var e in bad.Take(30)) TestContext.Progress.WriteLine("  " + e);
        Assert.That(glowKinds, Is.EqualTo(12), "the twelve weapon kinds with glow rows (mace to orb)");
        // every glow of the default shape is in the data; a missing one is a limit break row of a shape the kind's
        // unlimited set does not draw (the dagger's and throwing star's numbered shapes)
        Assert.That(missingGlow.Where(m => m.Contains(" shape 1:", StringComparison.Ordinal) || m.Contains("limit break 0", StringComparison.Ordinal)), Is.Empty);
        // the later build (Steam depot) names five the data lacks: three fishing rod nifs its effect package does not hold and two effect files that do not exist
        Assert.That(gaps.Count, Is.LessThanOrEqualTo(DataSets.IsLaterGms2Build(packs) ? 5 : 4), "the fishing rods' rod nifs and the effect files the data names but does not hold");
        Assert.That(count.GetValueOrDefault("glow nif part emits"), Is.GreaterThan(0));
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)));
    }
}
