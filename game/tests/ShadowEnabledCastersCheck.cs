using System.Collections.Generic;
using Godot;
using Cast = Godot.GeometryInstance3D.ShadowCastingSetting;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/shadow_enabled_casters.tscn) of <see cref="FieldShadows.SetShadowEnabled"/> on the sun's
/// shadow casters (GameObject::vfunc_31; CObjectShadow's "shown" needs the enabled flag, UpdateVisibility
/// unit_14160fb10.cpp:310-333, and UpdateShadow pushes it to the owner's scene as the caster flag, :238-262):
/// - disabled: every mesh under the owner casts nothing and a shadow-only twin is hidden;
/// - enabled again: each mesh gets its own setting back (on, double sided, off) and the twin shows again; a second call
///   with the same value changes nothing;
/// - a part built while it is disabled (<see cref="FieldShadows.Recast"/>) casts nothing and casts again once enabled;
/// - a model whose casters are off for the level (<see cref="FieldShadows.CastersOff"/>) stays off after the enable;
/// - a fade (NodeFade) that ends while it is disabled leaves the mesh's own setting to come back with the enable.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class ShadowEnabledCastersCheck : Node3D
{
    readonly List<string> fails = new();

    void Want(string what, bool ok) { if (!ok) fails.Add(what); }

    static MeshInstance3D Mesh(Node parent, string name, Cast cast)
    {
        var m = new MeshInstance3D { Name = name, Mesh = new BoxMesh(), CastShadow = cast };
        parent.AddChild(m);
        return m;
    }

    public override void _Ready()
    {
        var owner = new Node3D { Name = "Owner" };
        AddChild(owner);
        var model = new Node3D { Name = "Model" };
        owner.AddChild(model);
        var on = Mesh(model, "On", Cast.On);
        var both = Mesh(model, "Both", Cast.DoubleSided);
        var off = Mesh(model, "Off", Cast.Off);
        var blended = Mesh(model, "Blended", Cast.Off);
        var twin = Mesh(blended, "Blended_shadow", Cast.ShadowsOnly);

        FieldShadows.SetShadowEnabled(owner, false);
        Want("disabled: a casting mesh still casts", on.CastShadow == Cast.Off && both.CastShadow == Cast.Off);
        Want("disabled: the shadow-only twin is still drawn", !twin.Visible);
        FieldShadows.SetShadowEnabled(owner, false);
        FieldShadows.SetShadowEnabled(owner, true);
        Want($"enabled: settings not given back (on {on.CastShadow}, both {both.CastShadow}, off {off.CastShadow})",
            on.CastShadow == Cast.On && both.CastShadow == Cast.DoubleSided && off.CastShadow == Cast.Off);
        Want("enabled: the twin stays hidden", twin.Visible && twin.CastShadow == Cast.ShadowsOnly);
        FieldShadows.SetShadowEnabled(owner, true);
        Want("a repeated enable changed a setting", on.CastShadow == Cast.On && twin.Visible);

        FieldShadows.SetShadowEnabled(owner, false);
        var part = Mesh(model, "Part", Cast.On);
        FieldShadows.Recast(model);
        Want("a part built while disabled casts", part.CastShadow == Cast.Off);
        FieldShadows.SetShadowEnabled(owner, true);
        Want("a part built while disabled does not cast after the enable", part.CastShadow == Cast.On && on.CastShadow == Cast.On);

        var owner2 = new Node3D { Name = "Owner2" };
        AddChild(owner2);
        var model2 = new Node3D { Name = "Model2" };
        owner2.AddChild(model2);
        var low = Mesh(model2, "Low", Cast.On);
        FieldShadows.SetShadowEnabled(owner2, false);
        FieldShadows.CastersOff(model2);
        FieldShadows.SetShadowEnabled(owner2, true);
        Want("a model below the level casts after the enable", low.CastShadow == Cast.Off);

        var owner3 = new Node3D { Name = "Owner3" };
        AddChild(owner3);
        var shader = new Shader { Code = "shader_type spatial;" };
        var mat = new ShaderMaterial { Shader = shader };
        var box = new BoxMesh { Material = mat };
        var faded = new MeshInstance3D { Name = "Faded", Mesh = box, CastShadow = Cast.On };
        faded.SetMeta(NodeFade.Meta, shader);
        faded.SetMeta(NodeFade.Swap, true);
        owner3.AddChild(faded);
        NodeFade.Set(owner3, 0.5f, false);
        FieldShadows.SetShadowEnabled(owner3, false);
        NodeFade.Set(owner3, 1f, false);
        Want("a fade ending while disabled left the mesh casting", faded.CastShadow == Cast.Off);
        FieldShadows.SetShadowEnabled(owner3, true);
        Want($"a fade ending while disabled lost the mesh's cast ({faded.CastShadow})", faded.CastShadow == Cast.On);

        GD.Print($"shadow enabled casters: {(fails.Count == 0 ? "ok" : $"FAIL ({fails.Count})\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
