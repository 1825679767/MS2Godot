using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;

namespace Ms2Godot.Look;

/// <summary>
/// The face texture layer on a built pc (<see cref="IFaceTexture"/>): the target is the first shown mesh of that name in
/// the model (FindTargetNode, textureanimationdata.cpp:440-463; the port keeps a replaced body mesh hidden where the client
/// swaps it out, so a hidden one is passed over). A frame sets the base texture and the dye control map on a copy of the
/// mesh's character material (TextureLayer::vfunc_19, :599-606: SetBaseTexture and shader map 0, which the port's material
/// holds as its control map, ColorOverrideMapIndex 0); a mesh with no control map keeps none. Stop puts the mesh's own
/// material back (TextureLayerManager::RemoveLayer).
/// The client keeps a property's layers sorted by kind and shows the top one (LayerEntry::AddLayer @0x1414436a0,
/// layer.cpp:51-77; RemoveLayer @0x141443930, :92-104): this layer is kind 1 (CTextureAnimation::ShowFrame @0x141848890,
/// textureanimationdata.cpp:380-384), a texture override kind 2 (textureoverrideeffectparam.cpp:144). So a frame shown while
/// an override is on the mesh goes under it (<see cref="Net.TextureOverrideEffect.Covers"/>) and comes on when the override
/// ends (<see cref="Uncovered"/>); a stop while it is under the override takes it out of the override's restore chain, so the
/// override's end puts the mesh's own material back, not this layer.
/// </summary>
public sealed class FaceTexture : IFaceTexture
{
    /// <summary>The face item a built look plays its emotions from (PC::vfunc_69), set on the visual by PlayerLook.</summary>
    public const string FaceItemMeta = "face_item";

    readonly Node3D visual;
    readonly ModelBuilder builder;
    MeshInstance3D target;              // the mesh found for targetName
    string targetName;
    MeshInstance3D layerOn;             // the mesh the layer is on, with its material before it and the layer's copy
    Material before;
    ShaderMaterial layer;
    bool hasCtrl;
    bool shown;                         // the layer was put on by the last Show and not taken off by a Stop since
    bool under;                         // the last Show's frame waits under a texture override on the mesh (Uncovered)
    MeshInstance3D underOn;             // that mesh

    public FaceTexture(Node3D visual, ModelBuilder builder)
    {
        this.visual = visual; this.builder = builder;
        // a face made anew on the same look (a face item change: PlayerLook.Dress, RemoteLayer.SetRemoteFace, FaceRest.Dress)
        // replaces the one before: that one's kept frames go now, not when the look leaves the tree
        if (visual != null && hooked.TryGetValue(visual.GetInstanceId(), out var was) && was != this) was.ReleaseFrames();
    }

    /// <summary>The meshes' "mesh" meta (EquipApplier: the NIF mesh name).</summary>
    static readonly StringName MeshMeta = "mesh";

    /// <summary>The version of every look's mesh set: EquipApplier raises it whenever it adds, frees, shows or hides a
    /// look's meshes (<see cref="MeshSetsChanged"/>). A target not found stays not found until it changes, so a pc whose
    /// face mesh an item cuts (rested again every frame, as the client does) walks its model once, not every frame.</summary>
    static int meshSets;
    int missAt = -1;                    // the version at which targetName was not found

    /// <summary>A look's meshes changed: the next lookup of every face walks its model again.</summary>
    public static void MeshSetsChanged() => meshSets++;

    MeshInstance3D Find(string name)
    {
        if (target != null && targetName == name && GodotObject.IsInstanceValid(target) && target.Visible) return target;
        if (target == null && targetName == name && missAt == meshSets) return null;
        targetName = name;
        missAt = meshSets;
        target = FindShown(visual, name, NodeName(name));
        return target;
    }

    /// <summary>The first shown mesh of that name under <paramref name="node"/>, in the order FindChildren("*",
    /// "MeshInstance3D", true, false) lists them (each child, then its subtree; internal children too), without its
    /// array.</summary>
    static MeshInstance3D FindShown(Node node, string name, string nodeName)
    {
        for (int i = 0, n = node.GetChildCount(true); i < n; i++)
        {
            var c = node.GetChild(i, true);
            if (c is MeshInstance3D mi && mi.Visible
                && (mi.HasMeta(MeshMeta) ? (string)mi.GetMeta(MeshMeta) == name : mi.Name.ToString() == nodeName)) return mi;
            if (FindShown(c, name, nodeName) is { } found) return found;
        }
        return null;
    }

    /// <summary>A NIF node name as a Godot node keeps it: Node.Name turns each character a node name may not hold
    /// (". : @ / \" %") into '_' (a npc's "FA:0" is the node FA_0). The client finds the NIF name itself
    /// (FindNodeByName, textureanimationdata.cpp:452).</summary>
    static string NodeName(string nif)
    {
        if (nif.IndexOfAny(Invalid) < 0) return nif;
        var c = nif.ToCharArray();
        for (int k = 0; k < c.Length; k++) if (System.Array.IndexOf(Invalid, c[k]) >= 0) c[k] = '_';
        return new string(c);
    }

    static readonly char[] Invalid = { '.', ':', '@', '/', '"', '%' };

    public bool Has(string name) => Find(name) != null;

    /// <summary>The texture entries of an animation's frames in a folder (base and control) with their texture keys, made
    /// once, so the check of an emotion start allocates nothing.</summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<EmotionTextureAnimation, Dictionary<string, (string Entry, string Key)[]>> frameEntries = new();

    static (string Entry, string Key)[] Entries(EmotionTextureAnimation t, string dir)
    {
        var byDir = frameEntries.GetOrCreateValue(t);
        if (byDir.TryGetValue(dir, out var e)) return e;
        var list = new List<(string, string)>(t.Frames.Count * 2);
        foreach (var f in t.Frames)
            foreach (var entry in new[] { f.BaseEntry(dir), f.ControlEntry(dir) })
                if (entry.Length != 0) list.Add((entry, ModelBuilder.TextureKey(EmotionTextureFrame.Archive, entry)));
        return byDir[dir] = list.ToArray();
    }

    /// <summary>The frames' textures are in the cache, else their read and decode run on a worker while the actor waits
    /// (<see cref="ModelBuilder.TextureEntryLoaded"/>): a npc or another player shows its first frame once they are done,
    /// so no frame it shows reads Textures on the main thread.</summary>
    public bool? FramesLoaded(EmotionTextureAnimation t, string dir)
    {
        bool all = true;
        foreach (var (entry, key) in Entries(t, dir))
            all &= builder.TextureEntryLoaded(EmotionTextureFrame.Archive, entry, key);
        return all;
    }

    string shownName, shownBase, shownCtrl;    // the last Show's frame (Restore)

    /// <summary>
    /// Before the body's materials are replaced (a body moved to the baked route, AnimBake.Apply): the layer comes off (the
    /// mesh's material before it is put back, for the replacement to take) and is forgotten, with the mesh found.
    /// <see cref="Restore"/> puts the frame shown on again on the new materials.
    /// </summary>
    public void Release()
    {
        bool was = shown;
        Stop();
        shown = was;
        layer = null; layerOn = null; before = null; target = null; targetName = null;
    }

    /// <summary>After <see cref="Release"/>: the frame shown then, shown again (a layer copied from the mesh's new material).</summary>
    public void Restore()
    {
        if (!shown || shownName == null) return;
        shown = false;
        Show(shownName, shownBase, shownCtrl);
    }

    public bool Show(string name, string baseEntry, string controlEntry)
    {
        shownName = name; shownBase = baseEntry; shownCtrl = controlEntry;
        var mi = Find(name);
        if (mi == null) return false;
        // a texture override (kind 2) on the mesh stays on top: the frame goes under it (LayerEntry::AddLayer :65-75,
        // Refresh :81-88 applies only the top layer) and is shown when the override ends
        if (Net.TextureOverrideEffect.Covers(mi, this)) { shown = true; under = true; underOn = mi; return true; }
        under = false;
        if (mi == layerOn) FollowInstanceForm();
        // the layer's material is made once per mesh and kept while the mesh's own material stays as it was
        var cur = mi.GetSurfaceOverrideMaterial(0);
        if (layerOn != mi || layer == null || (cur != layer && cur != before))
        {
            if (NodeFade.Unfaded(mi, 0) is not ShaderMaterial sm || !ModelBuilder.IsCharacterShader(sm.Shader)) return false;
            Stop();
            before = cur;
            layer = MaterialCopy.Of(sm);
            hasCtrl = sm.GetShaderParameter(ShaderParam.HasCtrl).AsBool();
            layerOn = mi;
        }
        // a colour boost running on the actor writes the layer now (a layer copied mid-boost would keep the boost's value)
        if (mi.GetSurfaceOverrideMaterial(0) != layer) { mi.SetSurfaceOverrideMaterial(0, layer); BoostMaterials.Swapped(mi); }
        var tex = FrameTexture(baseEntry);
        layer.SetShaderParameter(ShaderParam.HasTex, tex.T != null);
        if (tex.T != null) layer.SetShaderParameter(ShaderParam.BaseTex, tex.V);
        if (hasCtrl)
        {
            var ctrl = controlEntry.Length == 0 ? default : FrameTexture(controlEntry);
            layer.SetShaderParameter(ShaderParam.HasCtrl, ctrl.T != null);
            if (ctrl.T != null) layer.SetShaderParameter(ShaderParam.CtrlTex, ctrl.V);
        }
        // a fade running on the mesh draws its blended copy of the surface's material (NodeFade.SwapOverride): the frame
        // goes on it too (SetNodeAlpha leaves the texturing as it is)
        NodeFade.Resync(mi);
        shown = true;
        return true;
    }

    /// <summary>
    /// A frame's texture and its Variant, made once per entry and kept by this face: the builder's lookup makes its cache
    /// key, the keep's name and a load closure on every call, and a Variant made from a texture for SetShaderParameter is a
    /// new 112 B object, so each frame shown (again at each blink) allocated; a null texture (kept too) when the textures
    /// archive lacks the entry. Bounded by the frames of the face's group; a texture held here stays in the shared texture
    /// cache (its sweep keeps what something else holds), as the layer's material holds the one shown.
    /// </summary>
    (Texture2D T, Variant V) FrameTexture(string entry)
    {
        if (string.IsNullOrEmpty(entry)) return default;
        if (frameTextures.TryGetValue(entry, out var t))
        {
            if (t.T == null || GodotObject.IsInstanceValid(t.T)) return t;
            t.V.Dispose();                     // a texture freed under it: its Variant goes with it
        }
        var tex = builder.TextureEntry(EmotionTextureFrame.Archive, entry);
        t = (tex, tex != null ? Variant.From(tex) : default);
        frameTextures[entry] = t;
        if (!releaseHooked)
        {
            releaseHooked = true;
            visual.TreeExiting += ReleaseFrames;
            hooked[hookedId = visual.GetInstanceId()] = this;
        }
        return t;
    }

    /// <summary>The look leaves the tree (a model view closed, an npc gone), or a face made anew on it replaces this one: the
    /// kept Variants are disposed, else each stays registered with GodotSharp's tracker until a finalizer runs (a closed
    /// character window left its face's 2 behind after the closing full collection) and holds its texture in the shared
    /// cache. The look's signal lets go of this face (it held a replaced face, and its textures, until the look left the
    /// tree). A look put back fills the cache again at its next frame.</summary>
    void ReleaseFrames()
    {
        foreach (var t in frameTextures.Values) t.V.Dispose();
        frameTextures.Clear();
        if (!releaseHooked) return;
        releaseHooked = false;
        if (hooked.TryGetValue(hookedId, out var cur) && cur == this) hooked.Remove(hookedId);
        if (GodotObject.IsInstanceValid(visual)) visual.TreeExiting -= ReleaseFrames;
    }
    bool releaseHooked;
    ulong hookedId;
    /// <summary>The face whose kept frames each look holds, by the look's instance id: a look in the tree with a face that
    /// showed a frame (main thread).</summary>
    static readonly System.Collections.Generic.Dictionary<ulong, FaceTexture> hooked = new();
    /// <summary>How many looks hold a face's kept frames (the test's view).</summary>
    public static int LooksHeld => hooked.Count;
    /// <summary>The look the face is on.</summary>
    public Node3D Visual => visual;
    readonly System.Collections.Generic.Dictionary<string, (Texture2D T, Variant V)> frameTextures = new(System.StringComparer.Ordinal);
    /// <summary>The frame textures this face keeps (the test's view).</summary>
    public int FrameTexturesHeld => frameTextures.Count;

    public void Stop()
    {
        FollowInstanceForm();
        shown = false;
        under = false;
        if (layerOn == null || layer == null || !GodotObject.IsInstanceValid(layerOn)) return;
        if (layerOn.GetSurfaceOverrideMaterial(0) == layer)
        {
            // the makeup decal put on or taken off while the frame showed (MaterialCopy.CarryDecal)
            before = MaterialCopy.CarryDecal(layer, before, layerOn, 0);
            layerOn.SetSurfaceOverrideMaterial(0, before);
            BoostMaterials.Swapped(layerOn);
            // the fade's blended copy took the frame: it takes back the material put back
            NodeFade.Resync(layerOn);
        }
        // a texture override went on over the layer and holds it as the material it puts back: the layer leaves the stack
        // under it (LayerEntry::RemoveLayer :92-100, not the top: nothing shown changes), so the override's end puts back
        // what was under the layer
        else if (Net.TextureOverrideEffect.Restores(layerOn, 0, layer))
        {
            before = MaterialCopy.CarryDecal(layer, before, layerOn, 0);
            Net.TextureOverrideEffect.UnlinkBefore(layerOn, 0, layer, before);
        }
    }

    /// <summary>The texture override the last frame went under ended (LayerEntry::RemoveLayer :101-103: the new top layer is
    /// applied): the frame is shown now, unless a Stop came since.</summary>
    internal void Uncovered()
    {
        // only on the mesh the frame went under: a face rebuilt meanwhile (a face item change) is not this layer's mesh
        if (!under || !shown || shownName == null || !GodotObject.IsInstanceValid(visual)
            || !GodotObject.IsInstanceValid(underOn) || Find(shownName) != underOn) return;
        under = false;
        shown = false;
        Show(shownName, shownBase, shownCtrl);
    }

    /// <summary>
    /// The layer put in the INSTANCE_PARAMS form while it shows (ModelBuilder.UseInstanceParams: a chaos layer going on, or a
    /// fade of a blended face mesh, replaces the surface override with a copy in that form) is still the layer, not a new
    /// material to put back; and what Stop puts back takes that form too, so the instance values set on the mesh (chaos_on,
    /// node_alpha) stay declared after it. Without this the next Show kept that copy, an emotion frame, as the material to
    /// put back, and a Stop before it left the frame on. Only while the layer is on: after a Stop the mesh's material is its
    /// own again (a later dye copy included), which the next Show keeps as the material to put back.
    /// </summary>
    void FollowInstanceForm()
    {
        if (!shown || under || layer == null || layerOn == null || !GodotObject.IsInstanceValid(layerOn)) return;
        if (layerOn.GetSurfaceOverrideMaterial(0) is not ShaderMaterial cur || cur == layer || cur == before) return;
        // an override's copy (or its instance form) is on top of the layer, not the layer in another form: the layer is what
        // the overrides put back (it may have taken the instance form before the first of them went on)
        if (Net.TextureOverrideEffect.Covers(layerOn, null)
            && (Net.TextureOverrideEffect.Underneath(layerOn, 0) is not ShaderMaterial u || (cur = u) == layer || u == before)) return;
        if (!ModelBuilder.HasInstanceParams(cur.Shader) || ModelBuilder.HasInstanceParams(layer.Shader)) return;
        layer = cur;
        if ((before ?? layerOn.Mesh?.SurfaceGetMaterial(0)) is ShaderMaterial b && ModelBuilder.InstanceCopy(b) is { } bc) before = bc;
    }

    /// <summary>The own pc's face emotion on a look PlayerLook built: the group of its face item (the item table's
    /// emotion/item file), null when the look has no face item or the data no group for it.</summary>
    public static (FaceEmotion face, EmotionGroup group) For(Node3D visual, ModelBuilder builder, PackSet packs, int gender)
    {
        int worn = visual.HasMeta(FaceItemMeta) ? (int)visual.GetMeta(FaceItemMeta) : 0;
        int id = FaceEmotion.FaceItem(worn, worn != 0, packs, gender);
        var group = id > 0 ? ItemEmotions.GetValue(packs, p => new EmotionTable(p, EmotionTable.Item)).Group((uint)id) : null;
        return (new FaceEmotion(new FaceTexture(visual, builder)), group);
    }

    /// <summary>The face items' emotion table per pack set: its groups are parsed once (EmotionTable.Group caches them under
    /// a lock), not again at every window open or re-dress of a model view.</summary>
    static readonly PackCache<EmotionTable> ItemEmotions = new();
}
