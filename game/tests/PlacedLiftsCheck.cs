using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/placed_lifts.tscn) of the placed cubes that are lifts. A cube with the liftable byte is its lift's
/// (FUN_1410cf5c0, cubemapinformationservice_3.cpp:5689-5696): it can be lifted, state 1 takes it out of collision and fades it
/// out in 500 ms, state 0 brings it back at once (CLiftableObject::SetState / SetActive, liftableobject.cpp:292-311, :375-392),
/// and it goes with its cube.
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when every check holds, else 1.
/// </summary>
public partial class PlacedLiftsCheck : Node3D
{
    int fails;

    void Expect(bool ok, string what)
    {
        if (!ok) fails++;
        GD.Print($"placed lifts: {(ok ? "OK" : "FAIL")} {what}");
    }

    async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception ex) { fails++; GD.PrintErr("placed lifts: " + ex); }
        GD.Print(fails == 0 ? "placed lifts: PASS" : $"placed lifts: FAIL ({fails})");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }

    async Task Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var flats = new FlatLibrary(packs);
        var map = FieldMap.Load(packs, flats, "62000000_UGC");
        var fb = new FieldBuilder(packs, AssetIndex.For(packs), builder) { IndexCubes = true };
        foreach (var _ in fb.BuildSteps(map)) { }
        AddChild(fb.World);
        var cells = Movement.CubeGrid.From(map).Cells;
        cells.InstallObjectOf = Net.LiveSession.InstallObjectOf;
        cells.ItemDataOf = Net.LiveSession.ItemDataOf;
        var lifts = new LiftableObjects();
        var cubes = new FieldCubes(fb, cells, flats, Net.LiveSession.ItemDataOf) { Lifts = lifts };
        AddChild(cubes);
        await Lifts(cells, cubes, lifts);
    }

    async Task Lifts(CubeCellMap cells, FieldCubes cubes, LiftableObjects lifts)
    {
        // a furnishing with a body of its own and see-able meshes
        int item = 0;
        for (int id = 50200001; id < 50202000 && item == 0; id++)
            if (Net.LiveSession.ItemDataOf(id) is { InstallObjCode: 0, InstallGeneratePhysX: not 0 } d && cubes.EntityOf(CubeCell.Key(0, 0, 5), id, 0, out _, count: false) is not null) item = id;
        int key = CubeCell.Key(-3, -3, 1);
        string name = FunctionCubes.Key(FunctionCubes.ObjCodeOf(Net.LiveSession.ItemDataOf(item).Subtype), key);
        LiftableUpdate Update(int state) => new(LiftableUpdate.ModeUpdate, new[] { new LiftableEntry(name, true, 1, (byte)state, "", "", "", "", true) });
        var highlighted = new List<bool>();
        lifts.HighlightSet = (_, on) => highlighted.Add(on);
        lifts.Apply(new LiftableUpdate(LiftableUpdate.ModeAdd, new[] { new LiftableEntry(name, false, 1, 0, "", "", "", "", true) }));
        bool added = cells.Apply(new ResponseCubePlace(ResponseCubePlace.ModePlace, 0, 7, key, Item: new CubeItemInfo { ItemId = item, Count = 1 }, Liftable: true), _ => true);
        lifts.Apply(Update(0));
        Expect(added && cubes.NodeAt(key) != null, $"the lift's cube is drawn (item {item})");
        Expect(cubes.LiftShown(key) == true && cubes.PlacedColliding(key) == true, "shown and in collision");
        Expect(cubes.BodyAt(key)?.CollisionLayer == 1u << FieldLiftables.ActiveGroup, $"in group {FieldLiftables.ActiveGroup} (layer {cubes.BodyAt(key)?.CollisionLayer})");
        var beside = new Vec3(-3 * 150, -3 * 150 - 100, 150);
        Expect(lifts.Poll(beside) && lifts.Polled == name && highlighted.Count == 1, "the action key finds it");
        Expect(lifts.Use(null)?.Name == name, "and asks for it");
        lifts.Apply(Update(1));
        await Frames(2);
        Expect(cubes.LiftFading(key) && cubes.PlacedColliding(key) == false, "lifted: fading, out of collision at once");
        Expect(!lifts.Poll(beside), "a lifted one is not found again");
        await ToSignal(GetTree().CreateTimer(0.8), SceneTreeTimer.SignalName.Timeout);
        await Frames(2);
        Expect(!cubes.LiftFading(key) && cubes.LiftShown(key) == false && Drawn(cubes.NodeAt(key)) == 0, "gone after the fade");
        cells.Rotate(key, 90);
        Expect(cubes.LiftShown(key) == false && cubes.PlacedColliding(key) == false, "a turned one stays gone");
        lifts.Apply(Update(0));
        Expect(cubes.LiftShown(key) == true && cubes.PlacedColliding(key) == true && Drawn(cubes.NodeAt(key)) > 0, "back at once with state 0");
        lifts.Apply(Update(1));
        cells.RemoveCube(key);
        await Frames(3);
        Expect(lifts.Find(name) == null && cubes.NodeAt(key) == null, "the removed cube takes its lift in mid fade");
        int plain = CubeCell.Key(-5, -3, 1);
        cells.Place(plain, new CubeItemInfo { ItemId = item, Count = 1 }, _ => true);
        Expect(cubes.LiftShown(plain) == null, "a cube without the byte is none");
        cells.RemoveCube(plain);
    }

    // the node's instances with a basis (a hidden one has none)
    static int Drawn(Node3D node)
    {
        int n = 0;
        if (node != null)
            foreach (var child in node.GetChildren())
                if (child is MultiMeshInstance3D { Multimesh: { } mm } && !TriggerFade.Hidden(mm, 0)) n++;
        return n;
    }
}
