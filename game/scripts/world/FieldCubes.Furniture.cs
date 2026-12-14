using Godot;
using Ms2.Ui;
using N = System.Numerics;

namespace Ms2Godot.World;

public sealed partial class FieldCubes
{
    const int RootBone = -2;

    /// <summary>
    /// The furniture cube's <c>firstPCBone</c> in the world for StateUseFurniture::vfunc_3 (stateusefurnituredata.cpp:230-241,
    /// <see cref="UseFurnitureState.BoneLookup"/>), MS2 axes: on an animated cube's actor (a KFM or actor preset), its
    /// skeleton's bone as it is posed now, or its scene root; on a cube drawn from its NIF, the bone found by
    /// <see cref="UseFurnitureState.FindModelBone"/> at the cube's placement, kept per cube and bone name (the cube does not
    /// move; a turn places it anew). <c>NoNode</c> for a cube this layer does not draw. Nothing is allocated per frame.
    /// </summary>
    public UseFurnitureState.BoneFind FurnitureBone(string cubeKey, string bone, out N.Vector3 position, out N.Matrix4x4 rotation)
    {
        position = default;
        rotation = N.Matrix4x4.Identity;
        var cube = string.IsNullOrEmpty(cubeKey) ? null : cells.Functions.Find(cubeKey);
        if (cube == null) return UseFurnitureState.BoneFind.NoNode;
        bone ??= "";
        if (animByCell.TryGetValue(cube.CellKey, out var a)) return ActorBone(a, bone, out position, out rotation);
        if (!placed.TryGetValue(cube.CellKey, out var p) || p.Node == null) return UseFurnitureState.BoneFind.NoNode;
        if (p.BoneName != bone)
        {
            p.BoneFound = UseFurnitureState.FindModelBone(p.Model, p.Entity.Transform, bone, out p.BonePos, out p.BoneRot);
            p.BoneName = bone;
        }
        position = p.BonePos;
        rotation = p.BoneRot;
        return p.BoneFound;
    }

    /// <summary>The furniture cube entity's active sequence time for StateUseFurniture::vfunc_3's sync
    /// (stateusefurnituredata.cpp:212-229, <see cref="UseFurnitureState.SequenceTimeLookup"/>): false for a cube with no
    /// actor (a cube drawn from its NIF has no actor manager) or no sequence playing. No allocation.</summary>
    public bool FurnitureSequenceTime(string cubeKey, out double seconds)
    {
        seconds = 0;
        var cube = string.IsNullOrEmpty(cubeKey) ? null : cells.Functions.Find(cubeKey);
        return cube != null && animByCell.TryGetValue(cube.CellKey, out var a) && a.Actor != null && a.Actor.SequenceTime(out seconds);
    }

    /// <summary>The bone on the actor's Body/Model/Skeleton (<see cref="ModelBuilder.FindBone"/>, the file's names as
    /// GetObjectByName compares them), or the Model node itself for the scene root's name; the node path looked up once per
    /// bone name.</summary>
    UseFurnitureState.BoneFind ActorBone(AnimatedNode a, string bone, out N.Vector3 position, out N.Matrix4x4 rotation)
    {
        position = default;
        rotation = N.Matrix4x4.Identity;
        var root = a.Actor?.Root;
        if (root == null || !IsInstanceValid(root)) return UseFurnitureState.BoneFind.NoNode;
        if (a.BoneName != bone)
        {
            a.BoneName = bone;
            a.Model = root.GetNodeOrNull<Node3D>("Body/Model");
            a.Skeleton = a.Model?.GetNodeOrNull<Skeleton3D>(ModelBuilder.SkeletonName);
            a.Bone = a.Model == null ? -1
                   : bone == a.Actor.Model?.RootName ? RootBone
                   : a.Skeleton != null ? ModelBuilder.FindBone(a.Skeleton, bone) : -1;
        }
        if (a.Model == null || !IsInstanceValid(a.Model)) return UseFurnitureState.BoneFind.NoNode;
        if (a.Bone == -1) return UseFurnitureState.BoneFind.NoBone;
        var g = a.Bone == RootBone ? a.Model.GlobalTransform : a.Skeleton.GlobalTransform * a.Skeleton.GetBoneGlobalPose(a.Bone);
        // into the field's MS2-axes node; the rotation without the entity's scale, row i the image of axis i
        var w = fb.World.GlobalTransform.AffineInverse() * g;
        var b = w.Basis.Orthonormalized();
        position = new N.Vector3(w.Origin.X, w.Origin.Y, w.Origin.Z);
        rotation = new N.Matrix4x4(b.Column0.X, b.Column0.Y, b.Column0.Z, 0,
                                   b.Column1.X, b.Column1.Y, b.Column1.Z, 0,
                                   b.Column2.X, b.Column2.Y, b.Column2.Z, 0,
                                   0, 0, 0, 1);
        return UseFurnitureState.BoneFind.Found;
    }
}
