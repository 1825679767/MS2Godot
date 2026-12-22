using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Model;

namespace Ms2Godot.Tests;

/// <summary>
/// Field material list check (res://tests/field_material_form.tscn, no game data, runs headless): the list
/// <see cref="ModelBuilder.LampShadowForm"/> moves between the two forms of the field shaders.
/// - Copies whose last reference goes on the finalizer thread while the main thread goes through the list: the list must not
///   ask the engine for a material by its id then. The engine still finds the id while the object is being destroyed, and
///   making a C# object for it ends the process.
/// - A material that only an engine object holds (a mesh; no C# reference left, two collections run) still changes form.
/// - A disposed material leaves the list without an error, and the others still change form.
/// Quits with 0 when all hold, 1 when not; the first one ends the process when it does not hold.
/// </summary>
public partial class FieldMaterialFormCheck : Node3D
{
    const int Rounds = 400, PerRound = 1500;

    readonly List<string> fails = new();

    public override void _Ready()
    {
        try
        {
            using var shader = new Shader { Code = "shader_type spatial;" };
            var src = ModelBuilder.FadeMaterial(new ShaderMaterial { Shader = shader }, new ModelMesh());
            ModelBuilder.TrackFieldMaterial(src);
            var plain = src.Shader;
            HeldByMesh(src, plain);
            Disposed(src, plain);
            Destroyed(src);
            SetForm(false);
        }
        catch (Exception e) { fails.Add(e.ToString()); }
        foreach (var f in fails) GD.PrintErr("field material form: " + f);
        GD.Print($"field material form check: {(fails.Count == 0 ? "ok" : "FAILED")}, {Rounds} rounds of {PerRound}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static void SetForm(bool lamp)
    {
        ModelBuilder.LampShadowForm = lamp;
        ModelBuilder.StepLampShadowForm(int.MaxValue);
    }

    void Is(bool ok, string what) { if (!ok) fails.Add(what); }

    void HeldByMesh(ShaderMaterial src, Shader plain)
    {
        var mesh = new BoxMesh();
        PutCopy(mesh, src);
        for (int i = 0; i < 2; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
        SetForm(true);
        Is(((ShaderMaterial)mesh.Material).Shader != plain, "a material only its mesh holds kept the plain form");
        SetForm(false);
        Is(((ShaderMaterial)mesh.Material).Shader == plain, "a material only its mesh holds kept the lamp form");
        mesh.Dispose();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void PutCopy(BoxMesh mesh, ShaderMaterial src) => mesh.Material = MaterialCopy.Of(src);

    void Disposed(ShaderMaterial src, Shader plain)
    {
        var gone = MaterialCopy.Of(src);
        var kept = MaterialCopy.Of(src);
        gone.Dispose();
        SetForm(true);
        Is(kept.Shader != plain && src.Shader != plain, "a material after a disposed one kept the plain form");
        SetForm(false);
        Is(kept.Shader == plain && src.Shader == plain, "a material after a disposed one kept the lamp form");
    }

    void Destroyed(ShaderMaterial src)
    {
        bool lamp = false;
        for (int r = 0; r < Rounds; r++)
        {
            Drop(src);
            // the collection finds the copies unused and the finalizer thread destroys them
            var collect = Task.Run(() => { GC.Collect(); GC.WaitForPendingFinalizers(); });
            while (!collect.IsCompleted) SetForm(lamp = !lamp);
            collect.Wait();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Drop(ShaderMaterial src)
    {
        for (int i = 0; i < PerRound; i++) MaterialCopy.Of(src);
    }
}
