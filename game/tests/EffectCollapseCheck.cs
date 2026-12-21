using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/effect_collapse.tscn, no game data): an effect with a billboard node (it reads the camera
/// each step) whose world transform collapses to scale 0 for some frames, as under a node scaled to 0. The client inverts
/// that transform with NiTransform::Invert (NiTransform.cpp:40-45, 1/scale: an infinite inverse, never an error), so the
/// step goes on. Every collapsed step must run without an exception, the keyed node's mesh must follow the time as a twin
/// effect's that never collapses, every mesh transform stays finite, and once the scale is back the billboard faces the
/// camera as the twin's does. Before the fix Advance threw "Matrix determinant is zero" (Godot's AffineInverse) and the
/// step was lost. Quits with 0 when all hold, else 1.
/// </summary>
public partial class EffectCollapseCheck : Node
{
    static ModelMesh Quad(string name) => new()
    {
        Name = name, FileName = name, Positions = new float[] { -1, -1, 0, 1, -1, 0, 1, 1, 0, -1, 1, 0 },
        Normals = new float[] { 0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1 }, Indices = new[] { 0, 1, 2, 0, 2, 3 },
        Ambient = new float[] { 0, 0, 0 }, Diffuse = new float[] { 0, 0, 0 }, Emissive = new float[] { 1, 1, 1 },
    };

    static EffectScene Scene()
    {
        var sc = new EffectScene { Duration = 5 };
        sc.Nodes.Add(new EffectNode { Name = "face", Billboard = true });
        sc.Nodes.Add(new EffectNode { Name = "mover", Anim = new KfChannel { T = t => new Vec3(10 * t, 0, 0) } });
        for (int i = 0; i < 2; i++) sc.Meshes.Add(new EffectMesh { Mesh = Quad("m" + i), Node = i });
        return sc;
    }

    static List<MeshInstance3D> Meshes(EffectInstance fx)
    {
        var meshes = new List<MeshInstance3D>();
        foreach (var c in fx.GetChild<Node3D>(0).GetChildren()) if (c is MeshInstance3D m) meshes.Add(m);
        return meshes;
    }

    public override void _Ready()
    {
        var fails = new List<string>();
        var root = new Node3D { Name = "Root" };
        AddChild(root);
        var cam = new Camera3D { Position = new Vector3(30, 40, 200) };
        root.AddChild(cam);
        cam.LookAt(Vector3.Zero);
        cam.MakeCurrent();
        Node3D Holder(string name) { var h = new Node3D { Name = name, Position = new Vector3(5, 0, 0) }; root.AddChild(h); return h; }
        var holder = Holder("Collapsing"); var twinHolder = Holder("Twin");
        EffectInstance Make(Node3D h)
        {
            var fx = new EffectInstance(Scene(), new ModelBuilder(null, null), 5, 1);
            h.AddChild(fx);
            fx.FileSpace = Transform3D.Identity;
            return fx;
        }
        var fx = Make(holder); var twin = Make(twinHolder);
        var ms = Meshes(fx); var tw = Meshes(twin);
        if (ms.Count != 2 || tw.Count != 2) fails.Add($"meshes {ms.Count}/{tw.Count}, want 2");
        else
        {
            void Step(double dt, string at)
            {
                try { fx._Process(dt); }
                catch (Exception e) { fails.Add($"{at}: step threw {e.GetType().Name}: {e.Message}"); }
                twin._Process(dt);
                for (int i = 0; i < 2; i++)
                    if (!ms[i].Transform.IsFinite()) fails.Add($"{at}: mesh {i} transform {ms[i].Transform}");
                if (!ms[1].Transform.Origin.IsEqualApprox(tw[1].Transform.Origin))
                    fails.Add($"{at}: keyed mesh at {ms[1].Transform.Origin}, the twin's at {tw[1].Transform.Origin}");
            }
            Step(0.1, "t 0.1");
            holder.Scale = Vector3.Zero;
            Step(0.2, "t 0.3 collapsed");
            Step(0.2, "t 0.5 collapsed");
            holder.Scale = Vector3.One;
            Step(0.2, "t 0.7");
            if (!ms[0].Transform.IsEqualApprox(tw[0].Transform))
                fails.Add($"t 0.7: billboard {ms[0].Transform}, the twin's {tw[0].Transform}");
        }
        foreach (var f in fails) GD.PrintErr("effect collapse: " + f);
        GD.Print(fails.Count == 0 ? "effect collapse: PASS" : $"effect collapse: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
