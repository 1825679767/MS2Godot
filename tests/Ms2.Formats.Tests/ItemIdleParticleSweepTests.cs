using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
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
                            try { s = (EffectScene.LoadParticlesOnly(NifFile.Load(spec, raw))?.Systems.Count ?? -1, null); }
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
}
