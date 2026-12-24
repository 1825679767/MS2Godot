using System;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2Godot.Net;

namespace Ms2Godot.World;

/// <summary>
/// The own pc's guide cube (Unk_PCCubeCraft::m_spGuide, a CNifCubeGuide): CreateGuide (@0x1410a92c0,
/// cubecraft_2.cpp:421-464) loads the look's model (cubeMarkEnable when the build check passes, cubeMarkDisable when it
/// fails, cubeMarkEmpty in craft mode 1) at half alpha with no z write (vfunc_8(0.5f), cubecraft_3.cpp:171-197), and
/// hides it while the craft's m_bVisible is false (vfunc_6, :461). FUN_1410aa6f0 (:921-927) turns it by the guide yaw and
/// UpdateGuidePositions (:567-580) puts it on the craft's cell; a cell change slides it there in 200 ms with the ease-out
/// (Update, :1574-1618, <see cref="CubeGuidePose.Follow(CubeCraftState.Craft, long)"/>). <see cref="CubeGuidePose"/> says what changed, so a frame
/// where the guide stays allocates nothing and sets nothing; the three models are loaded once a field and swapped. A refused
/// placement swells it for 200 ms (vfunc_9, :1624-1640).
/// STILL-OPEN: the cube scale motions FUN_1410aa6f0 starts on the cube under the guide (:873-913; region CN only).
/// </summary>
public partial class CubeGuideMark : Node3D
{
    readonly Node3D[] looks = new Node3D[4];
    readonly bool[] tried = new bool[4];
    ModelBuilder builder; PackSet packs; Func<string, string> commonResource;
    CubeGuidePose pose;

    /// <summary>A hidden guide under <paramref name="field"/>; the models load when a look is first shown.</summary>
    public static CubeGuideMark Create(Node3D field, ModelBuilder builder, PackSet packs, Func<string, string> commonResource)
    {
        var m = new CubeGuideMark { Name = "CubeGuideMark", builder = builder, packs = packs, commonResource = commonResource, Visible = false };
        field.AddChild(m);
        return m;
    }

    /// <summary>Takes the own craft's guide (null: none), once a frame.</summary>
    public void Follow(CubeCraftState.Craft craft)
    {
        var change = pose.Follow(craft, (long)Time.GetTicksMsec());
        if (change == CubeGuidePose.Change.None) return;
        if ((change & CubeGuidePose.Change.Look) != 0)
        {
            for (int i = 0; i < looks.Length; i++) if (looks[i] != null) looks[i].Visible = false;
            if (Load(pose.Look) is { } shown) shown.Visible = true;
        }
        if ((change & (CubeGuidePose.Change.Place | CubeGuidePose.Change.Slide | CubeGuidePose.Change.Pulse)) != 0)
            Transform = new Transform3D(new Basis(Vector3.Up, Mathf.DegToRad(pose.Yaw)).Scaled(Vector3.One * pose.Scale), FieldBuilder.ToGodotPoint(new Vec3(pose.At.X, pose.At.Y, pose.At.Z)));
        if ((change & CubeGuidePose.Change.Shown) != 0) Visible = pose.Shown;
        if ((change & ~(CubeGuidePose.Change.Slide | CubeGuidePose.Change.Pulse)) == 0) return;   // a slide or pulse frame only: no log line per frame
        if (LiveSession.LiveCheck) GD.Print($"live: cube guide {pose.Look} at {pose.Cell} yaw {pose.Yaw} {(pose.Shown ? "shown" : "hidden")}{(looks[(int)pose.Look] == null && pose.Look != CubeGuideAsset.None ? " (no model)" : "")}");
    }

    /// <summary>CNifCubeGuide::LoadAsset (@0x1410afc10, cubecraft_3.cpp:146-152) of the look's CommonResource path, once.</summary>
    Node3D Load(CubeGuideAsset look)
    {
        int i = (int)look;
        if (look == CubeGuideAsset.None || tried[i]) return looks[i];
        tried[i] = true;
        string path = commonResource?.Invoke(CubeGuidePose.ResourceKey(look));
        string entry = CubeGuide.EffectEntry(path);
        if (entry == null) { GD.PushWarning($"cube guide: {look} path '{path}'"); return null; }
        try
        {
            var scene = EffectScene.Load(GlowWeights.Load(builder.Spec, packs, CubeGuide.Archive, entry), started: false);
            var fx = new EffectInstance(scene, builder, 1e7f, 1) { FileSpace = Transform3D.Identity, Name = look.ToString(), Visible = false };
            AddChild(fx);
            SetAlpha(fx);
            looks[i] = fx;
        }
        catch (Exception e) { GD.PushWarning($"cube guide {entry}: {e.Message}"); }
        return looks[i];
    }

    /// <summary>vfunc_8(0.5f): each mesh at half alpha, blended, with no depth write (the alpha pipeline writes none).</summary>
    static void SetAlpha(Node n)
    {
        if (n is GeometryInstance3D g) g.Transparency = 1f - CubeGuidePose.Alpha;
        for (int i = 0, k = n.GetChildCount(); i < k; i++) SetAlpha(n.GetChild(i));
    }
}
