using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/design_lab_field.tscn) of the Design Lab's map (62900000_UGD, the room of the GameMaker instance type).
/// The field is resolved the way Field resolves it (FieldData.FindByXBlock, which finds our own named row, DesignLabField, as
/// the data's row is empty), built with the cube index its map type 3 asks for, and checked against the xblock: the entity
/// list is printed beside the floor, the spawn and the lights it finds; a cube placed on the floor (ResponseCube place, as a
/// CubePacket gives it) is drawn and a ground ray hits its top, then the removal returns the floor. MS2_LAB_SHOT=&lt;png&gt; saves
/// the view from an angle; MS2_LAB_NOINDEX builds the field as a non-home one (no map cube index) and the same placement checks hold. There is no client pair: the played client's fielddata row for the id is empty, so it cannot load the room.
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when every check holds, else 1.
/// </summary>
public partial class DesignLabFieldCheck : Node3D
{
    const int Preset = 50100101;
    const uint GroundGroups = 0x389;
    const float Top = 150f;

    readonly List<string> fails = new();
    readonly RayQuery ray = RayQuery.CastRay();
    FieldBuilder fb;
    CubeCellMap cells;
    FieldCubes cubes;
    int frame;
    string shot;
    bool noIndex;

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        noIndex = System.Environment.GetEnvironmentVariable("MS2_LAB_NOINDEX") != null;
        var fd = FieldData.FindByXBlock(packs, DesignLabField.XBlock);
        Expect(fd != null && fd.Id == DesignLabField.MapId, $"FindByXBlock({DesignLabField.XBlock}) gives map {fd?.Id}");
        Expect(fd?.MapType == Ms2.Ui.Hud.HomeMenuEntry.HomeMapType, $"map type {fd?.MapType} builds the cube index{(noIndex ? " (turned off: a non-home field)" : "")}");
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var flats = new FlatLibrary(packs);
        var map = FieldMap.Load(packs, flats, DesignLabField.XBlock);
        Print(map);
        fb = new FieldBuilder(packs, AssetIndex.For(packs), builder) { IndexCubes = !noIndex && fd?.MapType == Ms2.Ui.Hud.HomeMenuEntry.HomeMapType };
        foreach (var _ in fb.BuildSteps(map)) { }
        AddChild(fb.World);
        var grid = Movement.CubeGrid.From(map);
        cells = grid.Cells;
        cells.InstallObjectOf = Net.LiveSession.InstallObjectOf;
        AddChild(cubes = new FieldCubes(fb, cells, flats, Net.LiveSession.ItemDataOf));
        GD.Print($"design lab: map cubes indexed {fb.MapCubes.Count}, cube cells {grid.Count}");
        Expect(grid.Count > 0, "the floor has cube cells");
        shot = System.Environment.GetEnvironmentVariable("MS2_LAB_SHOT");
        var cam = new Camera3D { Far = 40000 };
        AddChild(cam);
        cam.LookAtFromPosition(new Vector3(1700, 1500, 1700), new Vector3(0, 0, 0));
        cam.Current = true;
    }

    void Print(FieldMap map)
    {
        GD.Print($"design lab: xblock {map.XBlockName}, {map.Entities.Count} entities");
        foreach (var g in map.Entities.GroupBy(e => e.ModelName).OrderBy(g => g.Key))
            GD.Print($"design lab:   {g.Count(),3} x {g.Key}");
        var spawn = map.Entities.Where(e => e.HasMixin("MS2SpawnPointNPC") || e.HasMixin("MS2SpawnPoint") || e.ModelName.Contains("Spawn", StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var s in spawn) GD.Print($"design lab:   spawn {s.ModelName} {s.Name} at {s.Get("Position")}");
        int cubesCount = map.Entities.Count(e => e.HasMixin("MS2CubeProp"));
        int lights = map.Entities.Count(e => e.ModelName.Contains("Light", StringComparison.OrdinalIgnoreCase));
        GD.Print($"design lab: cube props {cubesCount}, light entities {lights}");
        Expect(cubesCount == 25, $"5x5 floor: {cubesCount} cube props");
        Expect(lights > 0, $"lights {lights}");
    }

    RayQuery.Hit? Down(int x, int y)
    {
        var at = FieldBuilder.ToGodotPoint(new Vec3(x * CubeCell.Size, y * CubeCell.Size, 0));
        return ray.Nearest(GetWorld3D().DirectSpaceState, at + Vector3.Up * 1000, at + Vector3.Down * 1000, default, GroundGroups);
    }

    void Top1(int x, int y, int z, string what)
    {
        var h = Down(x, y);
        if (h is not { } hit) { fails.Add($"{what}: no hit at ({x}, {y})"); return; }
        float want = z * CubeCell.Size + Top;
        if (Mathf.Abs(hit.Position.Y - want) > 1f) fails.Add($"{what}: hit at height {hit.Position.Y:F1}, want {want}");
        else GD.Print($"design lab:   ok {what}: hit height {hit.Position.Y:F1}");
    }

    public override void _Process(double delta)
    {
        frame++;
        int key = CubeCell.Key(0, 0, 1);
        if (frame == 5) Top1(0, 0, 0, "floor before any cube");
        if (frame == 6) cells.Place(key, new CubeItemInfo { ItemId = Preset }, _ => true, 0);
        if (frame == 12)
        {
            Expect(cubes.NodeAt(key) is { Visible: true }, "placed cube drawn on the lab floor");
            Top1(0, 0, 1, "placed cube's top");
        }
        if (frame == 14 && shot != null)
        {
            var img = GetViewport().GetTexture().GetImage();
            img.SavePng(shot);
            GD.Print($"design lab: shot {shot}");
        }
        if (frame == 15) cells.RemoveCube(key, true);
        if (frame == 21)
        {
            Expect(cubes.NodeAt(key) == null, "removed cube has no node");
            Top1(0, 0, 0, "floor after the remove");
            Finish();
        }
    }

    void Expect(bool ok, string what)
    {
        if (!ok) fails.Add(what);
        else GD.Print($"design lab:   ok {what}");
    }

    void Finish()
    {
        SetProcess(false);
        RemoveChild(cubes); cubes.Free();
        var w = fb.World; RemoveChild(w); w.Free();
        ColliderGroups.Clear();
        GD.Print($"design lab: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
