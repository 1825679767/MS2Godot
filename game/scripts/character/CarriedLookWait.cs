using System;
using Godot;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Look;

/// <summary>
/// CNifCubeGuide's pendingTexture for the carried model (Unk_PCCubeCraft::FUN_1410a9630, cubecraft_2.cpp:509-519, vfunc_15):
/// each frame until the item's UGC look file is in the cache, then FUN_1410b0680 (cubecraft_3.cpp:247-266) puts it on the
/// look mesh and the wait ends. It hangs under the carried model, so a rebuild or a release frees it with the model. The
/// per-frame step is one cache lookup, nothing made until the file is there.
/// </summary>
public partial class CarriedLookWait : Node
{
    MeshInstance3D mesh;
    string name;
    Func<string, Texture2D> source = ProfileImageService.LookTexture;

    /// <summary>The look mesh and the look's file name to wait for; <paramref name="textures"/> is the cache lookup (the look
    /// cache of <see cref="ProfileImageService"/> when null).</summary>
    public void Begin(MeshInstance3D target, string fileName, Func<string, Texture2D> textures = null)
    {
        mesh = target;
        name = fileName;
        if (textures != null) source = textures;
        SetProcess(true);
    }

    public override void _Process(double delta)
    {
        if (!IsInstanceValid(mesh)) { End(); return; }
        var tex = source(name);
        if (tex == null) return;
        CubeLookDraw.Apply(mesh, tex);
        End();
    }

    void End()
    {
        mesh = null;
        SetProcess(false);
        QueueFree();
    }
}
