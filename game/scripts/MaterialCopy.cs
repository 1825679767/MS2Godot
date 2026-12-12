using System.Collections.Generic;
using Godot;

namespace Ms2Godot;

/// <summary>
/// A copy of a ShaderMaterial as <c>Duplicate()</c> makes it (same shader, render priority, next pass shared, the
/// parameters the material has set), without asking the rendering server each time. <c>Resource.Duplicate</c> walks the
/// material's property list: the shader's uniform list (<c>get_shader_parameter_list</c>) and each uniform's default
/// (<c>shader_get_parameter_default</c>). Both return a value, so with a separate render thread each one waits for the
/// render thread to finish the frame before: one NPC bake made 16 such waits per material, and the warp into a town of
/// NPCs held one frame for 3 s. Here the uniform names are asked once per shader and kept; a copy sets the parameters
/// the source holds (<see cref="ShaderMaterial.GetShaderParameter"/> reads the material's own cache, no server call).
/// </summary>
public static class MaterialCopy
{
    static readonly Dictionary<Shader, StringName[]> uniforms = new();
    static readonly StringName NameKey = "name";

    /// <summary>A new material equal to <paramref name="src"/>, as <c>(ShaderMaterial)src.Duplicate()</c>.</summary>
    public static ShaderMaterial Of(ShaderMaterial src)
    {
        var c = new ShaderMaterial
        {
            Shader = src.Shader,
            RenderPriority = src.RenderPriority,
            NextPass = src.NextPass,
            ResourceName = src.ResourceName,
            ResourceLocalToScene = src.ResourceLocalToScene,
        };
        if (src.Shader is { } shader)
            foreach (var name in UniformNames(shader))
            {
                // the Variant of a texture, transform or array value registers a disposer with GodotSharp's tracker;
                // SetShaderParameter copies the value, so it is disposed here instead of left to the finalizer
                using var v = src.GetShaderParameter(name);
                if (v.VariantType != Variant.Type.Nil) c.SetShaderParameter(name, v);
            }
        // a copy of a field material moves between the field forms with the rest (ModelBuilder.LampShadowForm)
        ModelBuilder.TrackFieldMaterial(c);
        return c;
    }

    /// <summary>The material uniforms of <paramref name="shader"/> (the names Duplicate copies), asked once per shader and
    /// kept (GetShaderUniformList waits on the render thread and builds a new array of dictionaries per call).</summary>
    public static StringName[] UniformNames(Shader shader)
    {
        lock (uniforms)
            if (uniforms.TryGetValue(shader, out var names)) return names;
        using var list = shader.GetShaderUniformList();
        var found = new StringName[list.Count];
        for (int i = 0; i < found.Length; i++)
        {
            using var item = list[i];
            using var d = item.AsGodotDictionary();
            using var n = d[NameKey];
            found[i] = n.AsStringName();
        }
        lock (uniforms) uniforms[shader] = found;
        return found;
    }

    static readonly StringName[] DecalParams =
    {
        ShaderParam.DecalTex, ShaderParam.DecalTransform, ShaderParam.DecalTint,
        ShaderParam.DecalColor[0], ShaderParam.DecalColor[1], ShaderParam.DecalColor[2],
    };

    /// <summary>
    /// The makeup decal (EquipApplier.ApplySkinDecal) is the skin mesh's own, not a texture layer's: in the client a texture
    /// layer (an emotion frame, a texture override) swaps the base texture and map 0 only (TextureLayer::vfunc_19,
    /// textureanimationdata.cpp:599-606) and leaves the decal maps on. A decal put on or taken off while the layer's copy
    /// <paramref name="from"/> was the surface's material went on that copy, so it is carried to the material put back when
    /// the layer goes: <paramref name="back"/>, or, when that is none (or the mesh's own material, which every instance of
    /// the model shares) and the decal is on, a new copy of the mesh's material, in the INSTANCE_PARAMS form when
    /// <paramref name="from"/> has it. Returns the material to put back.
    /// </summary>
    public static Material CarryDecal(ShaderMaterial from, Material back, MeshInstance3D mesh, int surface)
    {
        if (from == null || !ModelBuilder.IsCharacterShader(from.Shader)) return back;
        bool on = from.GetShaderParameter(ShaderParam.HasDecal).AsBool();
        var own = mesh.Mesh?.SurfaceGetMaterial(surface) as ShaderMaterial;
        var to = back as ShaderMaterial;
        if (to == null || to == own)
        {
            if (!on || own == null || !ModelBuilder.IsCharacterShader(own.Shader)) return back;
            to = (ModelBuilder.HasInstanceParams(from.Shader) ? ModelBuilder.InstanceCopy(own) : null) ?? Of(own);
        }
        else if (!ModelBuilder.IsCharacterShader(to.Shader) || !on && !to.GetShaderParameter(ShaderParam.HasDecal).AsBool()) return back;
        to.SetShaderParameter(ShaderParam.HasDecal, on);
        if (on)
            foreach (var p in DecalParams)
            {
                using var v = from.GetShaderParameter(p);
                to.SetShaderParameter(p, v);
            }
        return to;
    }
}
