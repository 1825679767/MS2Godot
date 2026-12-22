using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>Every map's MS2TaxiStation models. FieldBuilder swaps a station's open and closed model through its static draws
/// (TaxiEnabledDraws, TaxiDisabledDraws); a model that animates itself is drawn elsewhere and would get no swap. The data has
/// none: a station with one fails here.</summary>
[DataFixture]
public class TaxiStationModelTests
{
    [Test]
    [GameData]
    public void NoStationModelAnimatesItself()
    {
        var (packs, spec) = NifEnv.Open();
        var flats = new FlatLibrary(packs);
        var assets = AssetIndex.For(packs);
        int maps = 0, stations = 0, twins = 0;
        var models = new SortedDictionary<string, string>(StringComparer.Ordinal);   // llid: where it is first used
        foreach (var entry in packs.List(XBlock.Archive).Where(n => n.StartsWith("xblock/") && n.EndsWith(".xblock")).OrderBy(n => n, StringComparer.Ordinal))
        {
            string name = entry["xblock/".Length..^".xblock".Length];
            if (!SweepMap.TryLoad(packs, flats, name, out var map)) continue;
            bool any = false;
            foreach (var e in map.Entities.Where(e => e.HasMixin("MS2TaxiStation")))
            {
                any = true;
                stations++;
                foreach (var prop in new[] { "NifAsset", "DisabledAsset" })
                    if (e.Get(prop) is { Length: > 0 } llid)
                    {
                        models.TryAdd(llid, $"{name} {prop}");
                        if (prop == "DisabledAsset") twins++;
                    }
            }
            if (any) maps++;
        }
        var unread = new Ms2Godot.Tests.UnreadFiles();
        var moving = new List<string>();
        foreach (var (llid, where) in models)
        {
            var (archive, entry) = assets.Resolve(llid);
            if (entry == null || !packs.Exists(archive, entry)) { TestContext.Out.WriteLine($"{where}: {llid} is not a model"); continue; }
            bool moves = unread.Read(entry, () =>
            {
                var nif = NifFile.Load(spec, packs.Read(archive, KfmFile.ModelEntry(packs, archive, entry)));
                return SelfAnimation.MovesModel(KfAnimation.FromControllers(nif, loopWhenAnyLoops: true), ModelData.Load(nif));
            });
            TestContext.Out.WriteLine($"{where}: {entry}, animates itself {moves}");
            if (moves) moving.Add($"{where}: {entry}");
        }
        TestContext.Out.WriteLine($"{maps} maps, {stations} stations, {twins} with a closed model, {models.Count} models");
        unread.Check();
        Assert.That(stations, Is.GreaterThan(0));
        Assert.That(moving, Is.Empty);
    }
}
