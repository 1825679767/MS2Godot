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
/// to the known names and the npc and item lists to their exact known counts (a new gap fails the test, and a fixed one lowers
/// the count here so slack cannot hide a later regression).
/// CFileSystem::FindTexturePath (filesystem.cpp:708, @0x14039a160) finds none of the unresolved names: it looks a name up beside
/// the nif and then in one table chosen by the nif's folder (effect, map, or model textures, built by FUN_14039ee50
/// @0x14039ee50 from the archives' textures/ folders, filename alone as the key), and the sheets these nifs name sit in the
/// effect table only (<see cref="ClientFinds"/> replays that lookup). Only that lookup is shown to miss them: whether the
/// client's process-wide texture cache (MS2DefaultTexturePalette) hands a map nif a sheet an effect nif loaded first is
/// Gamebryo behaviour not in the decomp and needs a retail capture, so these stay "unresolved by FindTexturePath".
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

    /// <summary>The client's lookup of a nif's texture name (FindTexturePath), with the .dds swap given the name: beside the nif
    /// (the nif's folder + the lowercased name), else the table of the nif's folder kind, keyed by file name: a map nif sees the
    /// map archive's textures/ folder, any other nif (npc, item, character) the model textures archive; the effect table
    /// (Resource/Model/Effect/textures) is only for nifs under the effect folder, so none of these nifs sees it. The replay reads
    /// the archives only (the client's tables come from its archives list, not the patch archives) and skips the "./" strip and
    /// space trim of FindTexturePath and FUN_14039ee50: none of these names carries either.</summary>
    static bool ClientFinds(PackSet packs, string archive, string entry, string name)
    {
        var names = new List<string> { name };
        if (!name.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)) names.Add(Path.ChangeExtension(name, ".dds"));
        var slash = entry.LastIndexOf('/');
        var folder = slash < 0 ? "" : entry[..(slash + 1)];
        var table = archive.Equals("Resource/Model/Map", StringComparison.OrdinalIgnoreCase)
            ? packs.List("Resource/Model/Map").Where(e => e.StartsWith("textures/", StringComparison.OrdinalIgnoreCase))
            : packs.List(TextureArchive);
        var keys = new HashSet<string>(table.Select(e => e[(e.LastIndexOf('/') + 1)..]), StringComparer.OrdinalIgnoreCase);
        return names.Any(n => packs.Exists(archive, folder + n.ToLowerInvariant()) || keys.Contains(n));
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
        var clientFinds = missing.Where(kv => { var i = kv.Value.IndexOf('/', "Resource/Model/".Length); var a = kv.Value[..i]; return ClientFinds(packs, a, kv.Value[(i + 1)..], kv.Key); }).ToList();
        Assert.That(clientFinds, Is.Empty, "names the client's lookup finds that ours does not:\n" + string.Join("\n", clientFinds.Select(kv => $"{kv.Key}\t{kv.Value}")));
        // the replay is not vacuous: the map table holds Crack009 (textures/effect/crack009.dds), a map prop finds it and an npc does not
        Assert.That(ClientFinds(packs, "Resource/Model/Map", "common/field/x.nif", "Crack009.dds"), Is.True, "control: map table");
        Assert.That(ClientFinds(packs, "Resource/Model/Npc", "11/11004870/x.nif", "Crack009.dds"), Is.False, "control: npc sees no map table");
        var newMapGaps = missing.Where(kv => kv.Value.StartsWith("Resource/Model/Map/", StringComparison.OrdinalIgnoreCase) && !KnownMapGaps.Contains(kv.Key)).ToList();
        Assert.That(newMapGaps, Is.Empty, "map texture names no archive holds:\n" + string.Join("\n", newMapGaps.Select(kv => $"{kv.Key}\t{kv.Value}")));
        // the later GMS2 build (its LithBalance_01 feature is on) ships more models with unreleased test textures: 23 and 46
        var known = env == "MS2_GMS2_DATA" && Ms2.Ui.LobbyFeatures.IsEnabledByName(packs, "LithBalance_01") ? (Npc: 23, Item: 46) : KnownCounts[env];
        Assert.That(unreadable, Is.Zero, "nifs the reader could not open hide their texture names");
        Assert.That(missPerArchive["Resource/Model/Npc"], Is.EqualTo(known.Npc), "npc texture names no archive holds:\n" + report);
        Assert.That(missPerArchive["Resource/Model/Item"], Is.EqualTo(known.Item), "item texture names no archive holds:\n" + report);
        Assert.That(missPerArchive["Resource/Model/Character"], Is.EqualTo(0), "character texture names no archive holds:\n" + report);
    }
}
