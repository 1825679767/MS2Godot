using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// The trigger mesh, rope and cube objects whose model animates itself (world/FieldProps draws them, not a MultiMesh), on
/// 02000331 (Twinkling Path, GitHub issue #134): the footprint sets 2001-2016 and on (bg/common/eff_light_footprint.nif),
/// whose materials store an alpha of 0 that an active CLAMP NiAlphaController raises and holds.
/// <list type="number">
/// <item>Every such object is built by FieldProps, whatever its load IsVisible (TriggerObjectMesh::vfunc_2,
/// triggeractioncli.cpp:643-651: FadeEntity acts on the entity's scene graph whatever draws it).</item>
/// <item>Each of their meshes draws with an alpha above 0: the controller's held last key (ModelData.ReadAlphaHold), not
/// the stored 0.</item>
/// <item>A Trigger packet hiding them hides each prop node; showing them shows it again.</item>
/// </list>
/// MS2_CHECK_FIELD picks another field.
/// </summary>
public partial class TriggerPropMeshCheck : Node
{
    static readonly int FieldId = int.TryParse(System.Environment.GetEnvironmentVariable("MS2_CHECK_FIELD"), out int f) ? f : 2000331;

    FieldTriggers triggers;
    FieldProps props;
    readonly List<(int Id, FieldEntity E)> objects = new();
    readonly List<string> fails = new();
    int frame;

    public override void _Ready()
    {
        try { Build(); }
        catch (Exception e) { fails.Add(e.ToString()); }
    }

    void Build()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var fd = FieldData.FindById(packs, FieldId) ?? throw new InvalidOperationException($"no field {FieldId}");
        var map = FieldMap.Load(packs, new FlatLibrary(packs), fd.XBlock);
        props = new FieldProps(builder) { Clock = () => 0 };
        var fb = new FieldBuilder(packs, AssetIndex.For(packs), builder) { DrawsInstance = props.TakesModel };
        foreach (var _ in fb.BuildSteps(map)) { }
        AddChild(fb.World);
        triggers = new FieldTriggers(map.Entities, fb.TriggerMeshDraws, fb.TriggerColliders, fb.TriggerFadeDraws);
        // the field's wiring (Field.cs): the trigger objects drawn as props, then the props built with the contents
        var use = typeof(FieldTriggers).GetMethod("UseProps");
        if (use != null) use.Invoke(triggers, new object[] { props, fb.DrawnElsewhere });
        else fails.Add("FieldTriggers has no UseProps: trigger events never reach a prop-drawn object");
        props.Entities.AddRange(fb.DrawnElsewhere);
        AddChild(props.Build());

        var taken = (System.Collections.IDictionary)typeof(FieldProps).GetField("byLlid", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(props);
        int hiddenAtLoad = 0;
        foreach (var e in map.Entities)
        {
            if (TriggerObjects.KindOf(e.HasMixin) is not (TriggerObjectKind.Mesh or TriggerObjectKind.Rope or TriggerObjectKind.Cube)) continue;
            if (e.Get("NifAsset") is not { } llid || !taken.Contains(llid)) continue;
            int id = (int)e.Number("TriggerObjectID");
            objects.Add((id, e));
            if (!e.Bool("IsVisible", true)) hiddenAtLoad++;
            if (props.NodeOf(e) == null) fails.Add($"{id} ({e.ModelName}, IsVisible {e.Get("IsVisible")}): no FieldProps node");
        }
        GD.Print($"trigger prop mesh check: {fd.XBlock} {objects.Count} trigger objects drawn as props ({hiddenAtLoad} loaded hidden)");
        if (objects.Count == 0) fails.Add($"no trigger object drawn as a prop on {fd.XBlock}");
    }

    public override void _Process(double delta)
    {
        if (++frame < 3) return;            // the players have applied their poses
        try { Check(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        Done();
    }

    /// <summary>The alpha a mesh draws with: its own material copy's, else its mesh's.</summary>
    static float Alpha(MeshInstance3D m) =>
        (m.GetSurfaceOverrideMaterial(0) ?? m.Mesh?.SurfaceGetMaterial(0)) is ShaderMaterial sm ? (float)sm.GetShaderParameter(ShaderParam.MatAlpha) : -1f;

    void Check()
    {
        // 1. every mesh draws with an alpha above 0 (eff_light_footprint.nif: 0 stored, its CLAMP controllers hold the last key)
        int meshes = 0, drawn = 0;
        foreach (var (id, e) in objects)
        {
            if (props.NodeOf(e) == null) continue;
            foreach (var pm in props.MeshesOf(e))
            {
                meshes++;
                float a = Alpha(pm.Node);
                if (a > 0f) drawn++;
                else if (fails.Count < 20) fails.Add($"{id} ({e.ModelName}) mesh {pm.Mesh.Name}: drawn alpha {a}");
            }
        }
        GD.Print($"trigger prop mesh check: {meshes} meshes, {drawn} drawn with an alpha above 0");
        if (drawn != meshes) fails.Add($"{meshes - drawn} of {meshes} meshes drawn with alpha 0");

        // 2. hide, then show, every mesh object by a Trigger packet: the prop nodes follow
        var ids = objects.Where(o => TriggerObjects.KindOf(o.E.HasMixin) == TriggerObjectKind.Mesh).Select(o => o.Id).Distinct().ToList();
        triggers.Apply(new Maple2.PacketLib.Tools.ByteReader(Packet(ids, false)));
        int hid = objects.Count(o => props.NodeOf(o.E) is { Visible: false });
        triggers.Apply(new Maple2.PacketLib.Tools.ByteReader(Packet(ids, true)));
        int shown = objects.Count(o => props.NodeOf(o.E) is { Visible: true });
        GD.Print($"trigger prop mesh check: {ids.Count} mesh objects, hide event hid {hid}, show event showed {shown}");
        if (hid != ids.Count) fails.Add($"hide event: {hid} of {ids.Count} prop nodes hidden");
        if (shown != ids.Count) fails.Add($"show event: {shown} of {ids.Count} prop nodes shown");
    }

    static byte[] Packet(IEnumerable<int> ids, bool show)
    {
        // TriggerObjects.Read: type 2 (the field entry's states), count, then per mesh object id, show, flag, fade, model
        // name (empty), skin scale
        var list = ids.ToList();
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(TriggerObjects.Load);
        w.Write(list.Count);
        foreach (int id in list)
        {
            w.Write(id);
            w.Write(show);
            w.Write((byte)0);
            w.Write(0);
            w.Write((short)0);
            w.Write(1f);
        }
        return ms.ToArray();
    }

    void Done()
    {
        GD.Print($"trigger prop mesh check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
