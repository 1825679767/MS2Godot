using System.Collections.Generic;
using Godot;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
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
/// - a fade (NodeFade) that ends while it is disabled leaves the mesh's own setting to come back with the enable;
/// - with the live shadow level (<see cref="FieldShadows.ModelCasters"/> raising it, <see cref="FieldShadows.CastersOff"/>
///   below it): a level rise while disabled casts nothing, and an enable while off for the level leaves the setting for the
///   level rise to give back.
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

        // The live shadow level (ModelCasters / CastersOff) and the disable meet in both orders: neither gives back what
        // the other still holds.
        FieldShadows.Begin(PackSet.Shared(Settings.DataDir), 5);
        var kind = GraphicOptionTable.Monster;
        Want("level 5 does not cast for a monster", FieldShadows.RealShadow(kind));
        var owner4 = new Node3D { Name = "Owner4" };
        AddChild(owner4);
        var model4 = new Node3D { Name = "Model4" };
        owner4.AddChild(model4);
        var cast4 = Mesh(model4, "Cast4", Cast.On);
        var twin4 = Mesh(Mesh(model4, "Blended4", Cast.Off), "Blended4_shadow", Cast.ShadowsOnly);
        FieldShadows.CastersOff(model4);
        FieldShadows.SetShadowEnabled(owner4, false);
        FieldShadows.ModelCasters(model4, kind);
        Want($"the level rising while disabled made the model cast ({cast4.CastShadow}, twin {twin4.Visible})",
            cast4.CastShadow == Cast.Off && !twin4.Visible);
        FieldShadows.SetShadowEnabled(owner4, true);
        Want($"an enable after the level rose lost the cast ({cast4.CastShadow}, twin {twin4.Visible})",
            cast4.CastShadow == Cast.On && twin4.Visible);

        var owner5 = new Node3D { Name = "Owner5" };
        AddChild(owner5);
        var model5 = new Node3D { Name = "Model5" };
        owner5.AddChild(model5);
        var cast5 = Mesh(model5, "Cast5", Cast.DoubleSided);
        var twin5 = Mesh(Mesh(model5, "Blended5", Cast.Off), "Blended5_shadow", Cast.ShadowsOnly);
        FieldShadows.SetShadowEnabled(owner5, false);
        FieldShadows.CastersOff(model5);
        FieldShadows.SetShadowEnabled(owner5, true);
        Want("an enable below the level made the model cast", cast5.CastShadow == Cast.Off && !twin5.Visible);
        FieldShadows.ModelCasters(model5, kind);
        Want($"the level rising after the enable lost the cast ({cast5.CastShadow}, twin {twin5.Visible})",
            cast5.CastShadow == Cast.DoubleSided && twin5.Visible);

        GD.Print($"shadow enabled casters: {(fails.Count == 0 ? "ok" : $"FAIL ({fails.Count})\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
