using System.Collections.Generic;
using Godot;
using Ms2.Formats.World;

namespace Ms2Godot.Net;

/// <summary>
/// A textureoverride part on its owner (TextureOverrideEffect, textureoverrideeffectparam.cpp; type 0xf), a child of the actor:
/// - vfunc_3 @0x14184b840 (:88-112): the owner's nodes (GameObject::vfunc_44, the actor here) and the texture
///   (<see cref="EffectTextureOverride.Resolve"/>); none without an owner (<see cref="EffectTextureOverride.Makes"/>).
/// - vfunc_4 @0x14184baa0 / FUN_14184bbb0 (:115-145): at the part's start every character mesh below the owner (the
///   meshes <see cref="ChaosLayers.Meta"/> marks) shows the texture as its base texture and drops its control map
///   (TextureLayer kind 2: SetBaseTexture, shader map 0 set to null, textureanimationdata.cpp:599-605): a copy of each
///   surface's material in a surface override.
/// - vfunc_7 @0x14184bb80 / FUN_14184bd70 (:148-163): when the part ends or the effect is stopped (the node leaves the
///   tree) each surface gets back what it had, unless something else replaced the override since; an override the
///   INSTANCE_PARAMS form took over (a chaos layer or a fade going on after this one) gets the old material in that form.
///   A makeup decal put on or taken off meanwhile (EquipApplier.ApplySkinDecal writes the override) goes with it: the
///   client's layer leaves the decal maps alone (<see cref="MaterialCopy.CarryDecal"/>).
/// No per-frame work after the start: the copies are made once.
/// The client's TextureLayerManager stacks the layers of a property by kind (0 the property's own, 1 a CTextureAnimation, 2
/// this; LayerEntry::AddLayer @0x1414436a0, layer.cpp:51-77): a face frame (Look.FaceTexture) shown while the override is
/// on goes under it (<see cref="Covers"/>) and is shown at its end; a face layer stopped meanwhile leaves the restore chain.
/// Meshes added to the owner after the start (an equip change) get none, as in the client: vfunc_4 walks the nodes vfunc_3
/// took once (FUN_14184bbb0), and a new item's properties carry no layer.
/// STILL-OPEN: a dye change while the override is on stays under it in the client; here the last one to set the surface
/// override shows. Meshes not in a character material (the walk takes every NiTexturingProperty) are not changed.
/// </summary>
public sealed partial class TextureOverrideEffect : Node3D
{
    static readonly StringName NodeName = "TextureOverride";
    public static int Made;
    static readonly List<TextureOverrideEffect> Active = new();
    struct Swap { public MeshInstance3D Mesh; public int Surface; public Material Before; public ShaderMaterial Mine; }
    readonly List<Swap> swaps = new();
    List<Look.FaceTexture> under;       // face layers whose frame came while this was on (shown again at the end)
    Node3D owner;
    Texture2D texture;
    double wait, left;
    bool started, stopped;

    /// <summary>vfunc_3: null when the part makes none (no owner, neither looping nor lasting).</summary>
    public static TextureOverrideEffect Make(EffectPart part, Node3D actor, ModelBuilder builder)
    {
        if (!EffectTextureOverride.Makes(part, actor != null)) return null;
        Texture2D tex = null;
        if (builder != null && EffectTextureOverride.Resolve(part.OverrideTexture) is { } at) tex = builder.TextureEntry(at.Archive, at.Entry);
        var fx = ScriptKeep.Hold(new TextureOverrideEffect
        {
            Name = NodeName, owner = actor, texture = tex,
            wait = part.StartDelay, left = part.Loop ? double.PositiveInfinity : part.Duration,
        });
        Made++;
        return fx;
    }

    /// <summary>The surfaces swapped now (for the checks).</summary>
    public int Swapped => swaps.Count;

    /// <summary>A running override has swapped a material of <paramref name="mi"/> (RemoteBakes keeps it on the skeleton).</summary>
    internal static bool Touches(MeshInstance3D mi)
    {
        for (int i = 0; i < Active.Count; i++)
            for (int j = 0; j < Active[i].swaps.Count; j++)
                if (Active[i].swaps[j].Mesh == mi) return true;
        return false;
    }
    public Texture2D Texture => texture;

    /// <summary>A running override has swapped the face layer's surface (0) of <paramref name="mi"/>: a face frame goes under
    /// it (kind 1 under kind 2, LayerEntry::AddLayer :65-75), and <paramref name="face"/>, when given, is shown again when
    /// that override ends (<see cref="Look.FaceTexture.Uncovered"/>).</summary>
    internal static bool Covers(MeshInstance3D mi, Look.FaceTexture face)
    {
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            var fx = Active[i];
            for (int j = 0; j < fx.swaps.Count; j++)
            {
                if (fx.swaps[j].Mesh != mi || fx.swaps[j].Surface != 0) continue;
                if (face != null)
                {
                    fx.under ??= new List<Look.FaceTexture>();
                    if (!fx.under.Contains(face)) fx.under.Add(face);
                }
                return true;
            }
        }
        return false;
    }

    /// <summary>A running override puts <paramref name="m"/> back on that surface at its end (its start found it there).</summary>
    internal static bool Restores(MeshInstance3D mesh, int surface, Material m)
    {
        for (int i = 0; i < Active.Count; i++)
            for (int j = 0; j < Active[i].swaps.Count; j++)
                if (Active[i].swaps[j].Mesh == mesh && Active[i].swaps[j].Surface == surface && Active[i].swaps[j].Before == m) return true;
        return false;
    }

    /// <summary>What the oldest running override on that surface puts back at its end: the material under every override
    /// there (a later override's own Before is the copy under it; UnlinkBefore keeps the chain when one ends).</summary>
    internal static Material Underneath(MeshInstance3D mesh, int surface)
    {
        for (int i = 0; i < Active.Count; i++)
            for (int j = 0; j < Active[i].swaps.Count; j++)
                if (Active[i].swaps[j].Mesh == mesh && Active[i].swaps[j].Surface == surface) return Active[i].swaps[j].Before;
        return null;
    }

    public override void _Ready()
    {
        if (wait <= 0) Start();
    }

    public override void _Process(double delta)
    {
        if (stopped) return;
        if (!started)
        {
            wait -= delta;
            if (wait > 0) return;
            Start();
        }
        left -= delta;
        if (left <= 0) { Stop(); QueueFree(); }
    }

    public override void _ExitTree() => Stop();

    void Start()
    {
        if (started) return;
        started = true;
        // a null texture still makes the layers (the client's layer takes a null base texture): the mesh shows no texture
        if (owner != null && IsInstanceValid(owner)) { RemoteBakes.Leave(owner); Walk(owner); }
        if (swaps.Count > 0) Active.Add(this);
    }

    void Walk(Node n)
    {
        if (n is MeshInstance3D mi && mi.HasMeta(ChaosLayers.Meta) && mi.Mesh != null)
        {
            int count = mi.Mesh.GetSurfaceCount();
            for (int i = 0; i < count; i++)
            {
                var before = mi.GetSurfaceOverrideMaterial(i);
                if ((before ?? mi.Mesh.SurfaceGetMaterial(i)) is not ShaderMaterial src || !ModelBuilder.IsCharacterShader(src.Shader)) continue;
                var mine = MaterialCopy.Of(src);
                mine.SetShaderParameter(ShaderParam.HasTex, texture != null);
                if (texture != null)
                {
                    using var v = Variant.From(texture);
                    mine.SetShaderParameter(ShaderParam.BaseTex, v);
                }
                mine.SetShaderParameter(ShaderParam.HasCtrl, false);
                mi.SetSurfaceOverrideMaterial(i, mine);
                swaps.Add(new Swap { Mesh = mi, Surface = i, Before = before, Mine = mine });
            }
        }
        int c = n.GetChildCount();
        for (int i = 0; i < c; i++) Walk(n.GetChild(i));
    }

    void Stop()
    {
        if (stopped) return;
        stopped = true;
        // the last first, as the layers came on (TextureOverrideEffect::FUN_14184bd70 @0x14184bd70, textureoverrideeffectparam.cpp:152-160)
        Active.Remove(this);
        for (int k = swaps.Count - 1; k >= 0; k--)
        {
            var s = swaps[k];
            bool disposeMine = false;
            var before = s.Before != null && IsInstanceValid(s.Before) ? s.Before : null;
            if (IsInstanceValid(s.Mesh) && s.Mesh.Mesh != null && s.Surface < s.Mesh.GetSurfaceOverrideMaterialCount())
            {
                var now = s.Mesh.GetSurfaceOverrideMaterial(s.Surface);
                // a makeup decal put on or taken off while the override showed went on our copy: it goes with the
                // material put back (MaterialCopy.CarryDecal)
                if (now == s.Mine)
                {
                    s.Mesh.SetSurfaceOverrideMaterial(s.Surface, MaterialCopy.CarryDecal(s.Mine, before, s.Mesh, s.Surface));
                    disposeMine = true;
                }
                // another active override stacked on top of ours: splice our slot out of its restore chain (TextureLayerManager::RemoveLayer);
                // its copy took ours at its start and carries the decal when it stops
                else if (UnlinkBefore(s.Mesh, s.Surface, s.Mine, before))
                    disposeMine = true;
                // the INSTANCE_PARAMS copy of this override (ModelBuilder.UseInstanceParams after the start): match HasCtrl == false
                // and BaseTex so a dye-less material upgraded with a different texture is not clobbered
                else if (now is ShaderMaterial cur && ModelBuilder.HasInstanceParams(cur.Shader) && !ModelBuilder.HasInstanceParams(s.Mine.Shader)
                    && !HasCtrlParam(cur) && SameOverrideTex(cur, texture) && !OwnedByActive(s.Mesh, s.Surface, cur)
                    && (before ?? s.Mesh.Mesh.SurfaceGetMaterial(s.Surface)) is ShaderMaterial old)
                {
                    s.Mesh.SetSurfaceOverrideMaterial(s.Surface, MaterialCopy.CarryDecal(cur, ModelBuilder.InstanceCopy(old) ?? old, s.Mesh, s.Surface));
                    disposeMine = true;
                }
            }
            else
            {
                UnlinkBefore(s.Mesh, s.Surface, s.Mine, before);
                disposeMine = true;
            }
            if (disposeMine) s.Mine?.Dispose();
        }
        swaps.Clear();
        // the face frames that went under this override: the new top layer is applied (LayerEntry::RemoveLayer :101-103)
        if (under != null)
        {
            var faces = under;
            under = null;
            for (int i = 0; i < faces.Count; i++) faces[i].Uncovered();
        }
    }

    /// <summary>The overrides that put <paramref name="mine"/> back on that surface put <paramref name="before"/> back
    /// instead (a layer under them left the stack).</summary>
    internal static bool UnlinkBefore(MeshInstance3D mesh, int surface, ShaderMaterial mine, Material before)
    {
        bool unlinked = false;
        for (int i = 0; i < Active.Count; i++)
        {
            var other = Active[i];
            for (int j = 0; j < other.swaps.Count; j++)
            {
                var os = other.swaps[j];
                if (os.Mesh == mesh && os.Surface == surface && os.Before == mine)
                {
                    os.Before = before;
                    other.swaps[j] = os;
                    unlinked = true;
                }
            }
        }
        return unlinked;
    }

    static bool OwnedByActive(MeshInstance3D mesh, int surface, ShaderMaterial mat)
    {
        for (int i = 0; i < Active.Count; i++)
        {
            var other = Active[i];
            for (int j = 0; j < other.swaps.Count; j++)
            {
                var os = other.swaps[j];
                if (os.Mesh == mesh && os.Surface == surface && os.Mine == mat) return true;
            }
        }
        return false;
    }

    static bool HasCtrlParam(ShaderMaterial cur)
    {
        using var hc = cur.GetShaderParameter(ShaderParam.HasCtrl);
        return hc.AsBool();
    }

    static bool SameOverrideTex(ShaderMaterial cur, Texture2D tex)
    {
        if (tex == null)
        {
            using var ht = cur.GetShaderParameter(ShaderParam.HasTex);
            return !ht.AsBool();
        }
        using var bt = cur.GetShaderParameter(ShaderParam.BaseTex);
        return bt.As<Texture2D>() == tex;
    }
}
