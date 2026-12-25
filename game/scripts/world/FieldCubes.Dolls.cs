using System;
using Godot;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.World;

/// <summary>
/// The fitting doll cubes before their doll comes (CreateCube, cubemapinformationservice_3.cpp:2624-2656). With the FittingDoll
/// spawn there already the cube's entity is that doll (net/FittingDollLayer draws it). Else, in plot mode 1 (the interior
/// planner), a FittingDollPC of the item alone (FUN_1410bc7f0, :3221-3239: InitFromItem's default clothes, vfunc_19's hover);
/// else the install's own entity, the bare doll, until the spawn at its cell swaps it (f128; FUN_1410cb4c0, :3600-3630).
/// </summary>
public sealed partial class FieldCubes
{
    /// <summary>The session's dolls; null: none ever spawns. Set before the layer enters the tree.</summary>
    public FittingDollStore Dolls { get; init; }
    /// <summary>The model of a doll item with its default clothes, Y up (FittingDollLayer.BuildGuideDoll); null: the install's
    /// entity stands in plot mode 1 too.</summary>
    public Func<int, Node3D> DollModel { get; init; }

    /// <summary>FUN_1407072e0 (objectdata.cpp:420).</summary>
    static bool IsDoll(ObjectData.FunctionCube cube) => cube.ControlType == 3 && cube.UiFunction == 2;

    bool IsDoll(int itemId) => itemOf(itemId) is { InstallObjCode: not 0 }
        && cells.InstallObjectOf?.Invoke(itemId) is { Object.Cube: { Enabled: true } cube } && IsDoll(cube);

    static int KeyOf(FittingDollEntity d) => CubeCell.Key(d.Position);

    bool DollSpawnedAt(int key)
    {
        if (Dolls == null) return false;
        foreach (var d in Dolls.All)
            if (KeyOf(d) == key) return true;
        return false;
    }

    // the doll stands Y up under the cubes' Z-up parent, 10 above the cell
    Node3D PlannerDoll(FieldEntity e, int itemId)
    {
        if (DollModel?.Invoke(itemId) is not { } model) return null;
        var at = ModelBuilder.ToGodot(e.Transform);
        model.Transform = new Transform3D(at.Basis, at.Origin + new Vector3(0, 0, FittingDollEntity.HoverZ)) * FieldBuilder.ZupToYup.AffineInverse();
        parent.AddChild(model);
        return model;
    }

    void OnDollSpawned(FittingDollEntity d)
    {
        int key = KeyOf(d);
        if (!placed.TryGetValue(key, out var p) || !p.Doll) return;
        Remove(key);
        NodeChanged?.Invoke(key);
    }
}
