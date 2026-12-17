using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/taxi_swap.tscn) of live taxi station model swapping (CSceneStateGame::FUN_141739450,
/// scenestategame.cpp:11876-11933, <see cref="TaxiStations"/>): on Tria (02000001_tw_tria, field 2000001), entering with the
/// station closed shows its DisabledAsset draws and hides its enabled NifAsset draws; calling <see cref="TaxiStations.Found"/>
/// (OnTaxi in-field) swaps the MultiMesh instances live so the enabled draws show and the disabled draws hide without
/// rebuilding the field. Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when every check holds, else 1.
/// </summary>
public partial class TaxiSwapCheck : Node3D
{
    const string XBlock = "02000001_tw_tria";
    const int FieldId = 2000001;
    readonly List<string> fails = new();

    public override void _Ready()
    {
        var found = Ui.StubHudData.Instance.FoundTaxis;
        bool hadField = found.Contains(FieldId);
        try { Run(found); }
        catch (Exception ex) { fails.Add(ex.ToString()); }
        finally
        {
            if (hadField) found.Add(FieldId);
            else found.Remove(FieldId);
        }
        GD.Print($"taxi swap: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Run(HashSet<int> found)
    {
        found.Remove(FieldId);
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var map = FieldMap.Load(packs, new FlatLibrary(packs), XBlock);
        var stations = TaxiStations.BeforeBuild(map, false);
        Expect(stations.Count > 0, $"{XBlock} has MS2TaxiStation ({stations.Count})");
        var station = stations.FirstOrDefault(e => e.Get("DisabledAsset") is { Length: > 0 });
        Expect(station != null, $"{XBlock} station has DisabledAsset");
        if (station == null) return;

        var fb = new FieldBuilder(packs, AssetIndex.For(packs), builder);
        foreach (var _ in fb.BuildSteps(map)) { }
        AddChild(fb.World);

        Expect(fb.TaxiEnabledDraws.TryGetValue(station, out var enDraws) && enDraws.Count > 0,
            $"enabled draws batched ({enDraws?.Count ?? 0})");
        Expect(fb.TaxiDisabledDraws.TryGetValue(station, out var disDraws) && disDraws.Count > 0,
            $"disabled draws batched ({disDraws?.Count ?? 0})");
        if (enDraws == null || disDraws == null || enDraws.Count == 0 || disDraws.Count == 0) return;

        var taxi = TaxiStations.Start(packs, builder, stations, FieldId, fb.TaxiEnabledDraws, fb.TaxiDisabledDraws);
        AddChild(taxi);

        Expect(AllHidden(enDraws), "closed on field enter: enabled draws hidden");
        Expect(AllShown(disDraws), "closed on field enter: disabled draws shown");

        found.Add(FieldId);
        taxi.Found();
        Expect(AllShown(enDraws), "after OnTaxi Found() in-field: enabled draws shown");
        Expect(AllHidden(disDraws), "after OnTaxi Found() in-field: disabled draws hidden");

        found.Remove(FieldId);
        taxi.Found();
        Expect(AllHidden(enDraws), "after re-closing: enabled draws hidden again");
        Expect(AllShown(disDraws), "after re-closing: disabled draws shown again");

        RemoveChild(taxi);
        taxi.Free();
    }

    static bool IsShown(MultiMesh mm, int idx) => InstanceRows.Transform(mm, idx).Basis.Scale.LengthSquared() > 1e-6f;
    static bool AllShown(List<(MultiMesh Mm, int Index)> draws) => draws.All(d => IsShown(d.Mm, d.Index));
    static bool AllHidden(List<(MultiMesh Mm, int Index)> draws) => draws.All(d => !IsShown(d.Mm, d.Index));

    void Expect(bool ok, string what)
    {
        if (!ok) fails.Add(what);
        else GD.Print($"taxi swap:   ok {what}");
    }
}
