using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The whole list of model textures: every NiSourceTexture of every map, npc, item and character nif names a file the texture
/// archive holds, looked up as the client port looks it up (the file name alone, then the same base name as .dds), so no model
/// falls back to a missing or white material for want of its texture. A name no model of the list can resolve is a data or
/// lookup gap, listed per archive with the first nif that names it (MS2_TEXTURE_SWEEP_OUT: the file the list is written to).
/// The retail data leaves a few names unresolved (effect sheets of a map prop, unreleased test models), so the map list is held
/// to the known names and the npc and item lists to their known counts: a new gap fails the test.
/// </summary>
[DataFixture]
public class ModelTextureResolveSweepTests
{
    const string TextureArchive = "Resource/Model/Textures";
    static readonly HashSet<string> KnownMapGaps = new(StringComparer.OrdinalIgnoreCase)
    {
        "aura_texture_01.dds", "hit_ssd_tr.dds", "Star_sheet_glow.dds", "co_fi_cubric_building_B01.dds",
        "ke_fi_prop_car_R_A03.dds", "LoopFractal_007.dds",
    };
    /// <summary>Unresolved npc and item names at the time of writing, per data set.</summary>
    static readonly Dictionary<string, (int Npc, int Item)> KnownCounts = new() { ["MS2_DATA"] = (23, 46), ["MS2_GMS2_DATA"] = (19, 38) };
    static readonly string[] Archives = { "Resource/Model/Map", "Resource/Model/Npc", "Resource/Model/Item", "Resource/Model/Character" };

    /// <summary>The nif's own archive first (the models of a map, npc or item archive keep their textures beside them), then the
    /// shared texture archive; each by the name, then by the same base name as .dds.</summary>
    static bool Resolves(PackSet packs, string own, string name)
    {
        foreach (var archive in new[] { own, TextureArchive })
        {
            if (packs.FindByFileName(archive, name) != null) return true;
            if (!name.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)
                && packs.FindByFileName(archive, Path.ChangeExtension(name, ".dds")) != null) return true;
        }
        return false;
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void EveryModelTextureNameResolves(string env)
    {
        var dir = DataSets.DirOf(env);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) Assert.Ignore($"{env} not set");
        using var packs = new PackSet(dir);
        var spec = new NifSpec(NifEnv.NifXml());
        var missing = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // texture name -> first nif naming it
        var counts = new List<string>();
        var missPerArchive = new Dictionary<string, int>();
        int unreadable = 0;
        foreach (var archive in Archives)
        {
            int nifs = 0, names = 0, miss = 0;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in packs.List(archive).Where(e => e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)))
            {
                NifFile nif;
                try { nif = NifFile.Load(spec, packs.Read(archive, entry)); }
                catch (Exception) { unreadable++; continue; }
                nifs++;
                foreach (var b in nif.Blocks.Where(b => b.Type == "NiSourceTexture"))
                {
                    var name = nif.StrField(b, "File Name");
                    if (string.IsNullOrEmpty(name) || !seen.Add(name)) continue;
                    names++;
                    if (Resolves(packs, archive, name)) continue;
                    miss++;
                    missing.TryAdd(name, $"{archive}/{entry}");
                }
            }
            missPerArchive[archive] = miss;
            counts.Add($"{archive}: {nifs} nifs, {names} distinct texture names, {miss} unresolved");
        }
        var report = string.Join("\n", counts) + $"\nunreadable nifs: {unreadable}\n"
            + string.Join("\n", missing.Select(kv => $"{kv.Key}\t{kv.Value}"));
        if (Environment.GetEnvironmentVariable("MS2_TEXTURE_SWEEP_OUT") is { Length: > 0 } outFile)
            File.WriteAllText($"{outFile}.{env}", report + "\n");
        TestContext.Out.WriteLine(report.Length > 4000 ? report[..4000] : report);
        var newMapGaps = missing.Where(kv => kv.Value.StartsWith("Resource/Model/Map/", StringComparison.OrdinalIgnoreCase) && !KnownMapGaps.Contains(kv.Key)).ToList();
        Assert.That(newMapGaps, Is.Empty, "map texture names no archive holds:\n" + string.Join("\n", newMapGaps.Select(kv => $"{kv.Key}\t{kv.Value}")));
        var known = KnownCounts[env];
        Assert.That(missPerArchive["Resource/Model/Npc"], Is.LessThanOrEqualTo(known.Npc), "npc texture names no archive holds:\n" + report);
        Assert.That(missPerArchive["Resource/Model/Item"], Is.LessThanOrEqualTo(known.Item), "item texture names no archive holds:\n" + report);
        Assert.That(missPerArchive["Resource/Model/Character"], Is.EqualTo(0), "character texture names no archive holds:\n" + report);
    }
}
