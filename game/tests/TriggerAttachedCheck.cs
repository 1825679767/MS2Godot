using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/trigger_attached.tscn) of the attached nifs on 02000241 (GitHub issue #95): its pressure
/// plates, MS2TriggerMesh objects 301-308, each carry Eff_Quest_Target_Area (the red ring at the plate's foot) in
/// AttachedObjects, 125 above the plate. SceneGraphService::AttachSceneGraph hangs it under the entity's scene root, so it
/// draws at the plate and goes with it when the trigger hides the plate (TriggerObjectMesh::vfunc_2, triggeractioncli.cpp:
/// 651,679). Each plate gets one playing effect at its placement plus (0, 0, 125); a type 3 hide of one plate hides that
/// plate's ring alone, a show draws it again.
/// 52000050 (Ms2TriggerActor): its two actors carry two attached effects each, placed at the entity's transform composed
/// with each entry; a type 3 Actor event (TriggerObjectActor::vfunc_2, triggeractioncli.cpp:716-726) hides or shows that
/// actor's effects alone. Data without that field (the older global data) skips this part.
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when it holds, else 1.
/// </summary>
public partial class TriggerAttachedCheck : Node
{
    const int FieldId = 2000241;
    const int Hidden = 303;

    FieldBuilder fb;
    FieldTriggers triggers;
    readonly Dictionary<int, FieldEntity> plates = new();
    readonly Dictionary<FieldEntity, List<Node3D>> attached = new();
    readonly List<string> fails = new();
    bool done;

    const int ActorField = 52000050;
    FieldBuilder actorFb;
    FieldTriggers actorTriggers;
    readonly Dictionary<FieldEntity, List<Node3D>> actorAttached = new();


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
        fb = new FieldBuilder(packs, AssetIndex.For(packs), builder);
        foreach (var _ in fb.BuildSteps(map)) { }
        AddChild(fb.World);
        triggers = new FieldTriggers(map.Entities, fb.TriggerMeshDraws, fb.TriggerColliders, fb.TriggerFadeDraws);
        AddChild(triggers.Fader);
        AddChild(FieldEffects.BuildAttached(packs, builder, fb.AttachedEffects, attached));
        triggers.BindAttached(attached);
        foreach (var e in map.Entities)
            if (TriggerObjects.KindOf(e.HasMixin) == TriggerObjectKind.Mesh && (int)e.Number("TriggerObjectID") is >= 301 and <= 308 and var id)
                plates[id] = e;
        if (plates.Count != 8) fails.Add($"{plates.Count} of 8 plates on {fd.XBlock}");

        if (FieldData.FindById(packs, ActorField) == null)
        {
            GD.Print($"trigger attached check: {ActorField}: SKIPPED, this data has no such field");
            return;
        }
        (actorFb, var actorMap) = Load(packs, builder, ActorField);
        actorTriggers = new FieldTriggers(actorMap.Entities, actorFb.TriggerMeshDraws, actorFb.TriggerColliders, actorFb.TriggerFadeDraws);
        AddChild(actorTriggers.Fader);
        AddChild(FieldEffects.BuildAttached(packs, builder, actorFb.AttachedEffects, actorAttached));
        actorTriggers.BindAttached(actorAttached);
    }

    (FieldBuilder, FieldMap) Load(PackSet packs, ModelBuilder builder, int fieldId)
    {
        var fd = FieldData.FindById(packs, fieldId) ?? throw new InvalidOperationException($"no field {fieldId}");
        var map = FieldMap.Load(packs, new FlatLibrary(packs), fd.XBlock);
        var b = new FieldBuilder(packs, AssetIndex.For(packs), builder);
        foreach (var _ in b.BuildSteps(map)) { }
        AddChild(b.World);
        return (b, map);
    }

    static byte[] ActorPacket(int id, bool show)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(TriggerObjects.Update);
        w.Write(id); w.Write(show); w.Write((short)0);   // bool on, ReadUnicodeStringA animation (empty)
        return ms.ToArray();
    }

    static byte[] Packet(int id, bool show)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(TriggerObjects.Update);
        w.Write(id); w.Write(show); w.Write((byte)0); w.Write(0); w.Write((short)0); w.Write(1f);
        return ms.ToArray();
    }

    void Tick(double seconds) => ((Node)triggers.Fader).Call(Node.MethodName._Process, seconds);


    public override void _PhysicsProcess(double delta)
    {
        if (triggers == null || fails.Count > 0) { Done(); return; }
        try { Check(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        try { if (actorFb != null) CheckActors(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        Done();
    }

    List<Node3D> Of(int id) => attached.TryGetValue(plates[id], out var l) ? l : new List<Node3D>();

    void Check()
    {
        int rings = 0, placed = 0, shown = 0;
        foreach (var (id, e) in plates)
        {
            var list = Of(id);
            if (list.Count != 1) { fails.Add($"plate {id}: {list.Count} attached effects"); continue; }
            rings++;
            var fx = list[0];
            var want = FieldBuilder.ToGodotPoint(e.Position + new Ms2.Formats.Model.Vec3(0, 0, 125));
            if (fx.Position.DistanceTo(want) < 0.01f) placed++;
            else fails.Add($"plate {id}: ring at {fx.Position}, want {want}");
            if (fx.Visible) shown++;
        }
        var entries = fb.AttachedEffects.Where(a => plates.ContainsValue(a.entity)).Select(a => a.entry).Distinct().ToList();
        if (entries.Count != 1 || entries[0] != "ugc_test/eff_quest_target_area.nif") fails.Add($"plate rings: {string.Join(",", entries)}");
        if (shown != plates.Count) fails.Add($"load: {plates.Count - shown} of {plates.Count} rings not shown");

        triggers.Apply(new Maple2.PacketLib.Tools.ByteReader(Packet(Hidden, false)));
        Tick(0.1);
        bool goneWith = triggers.MeshShown(Hidden) == false && Of(Hidden).All(f => !f.Visible);
        int othersShown = plates.Keys.Count(id => id != Hidden && Of(id).All(f => f.Visible));
        if (!goneWith) fails.Add($"hide: plate {Hidden}'s ring still drawn (plate shown {triggers.MeshShown(Hidden)})");
        if (othersShown != plates.Count - 1) fails.Add($"hide: {plates.Count - 1 - othersShown} other rings hidden");

        triggers.Apply(new Maple2.PacketLib.Tools.ByteReader(Packet(Hidden, true)));
        Tick(0.1);
        bool back = Of(Hidden).Count == 1 && Of(Hidden).All(f => f.Visible);
        if (!back) fails.Add($"show: plate {Hidden}'s ring not drawn again");

        GD.Print($"trigger attached check: {plates.Count} plates, {rings} rings ({string.Join(",", entries)}), {placed} placed, {shown} shown; " +
                 $"hide {Hidden}: ring gone {goneWith}, {othersShown} others kept; show: back {back}; field {fb.AttachedEffects.Count} attached, {fb.AttachedNotPlaced} not placed");
    }

    // the entries the data gives each actor: (offset, scale), rotation 0
    static readonly (double X, double Y, double Z, double S)[][] ActorEntries =
    {
        new[] { (0d, 0d, -75d, 1.5d), (0d, 0d, 0d, 2.5d) },
        new[] { (-30d, -30d, -70d, 1.35d), (0d, -75d, 0d, 2d) },
    };

    void CheckActors()
    {
        var actors = actorFb.AttachedEffects.Select(a => a.entity).Distinct()
            .Where(e => TriggerObjects.KindOf(e.HasMixin) == TriggerObjectKind.Actor).ToList();
        if (actors.Count != 2) { fails.Add($"{ActorField}: {actors.Count} actors with attached effects, want 2"); return; }
        int placed = 0, total = 0;
        var idOf = new Dictionary<FieldEntity, int>();
        var matched = new HashSet<int>();
        foreach (var e in actors)
        {
            idOf[e] = (int)e.Number("TriggerObjectID");
            var list = actorAttached.TryGetValue(e, out var l) ? l : new List<Node3D>();
            total += list.Count;
            var entries = e.AttachedObjects();
            int which = Array.FindIndex(ActorEntries, want => want.Length == entries.Count && want.All(w => entries.Any(a =>
                Math.Abs(a.Local.T.X - w.X) < 1e-3 && Math.Abs(a.Local.T.Y - w.Y) < 1e-3 && Math.Abs(a.Local.T.Z - w.Z) < 1e-3 && Math.Abs(a.Local.S - w.S) < 1e-3)));
            if (which < 0 || !matched.Add(which)) { fails.Add($"{ActorField} actor {idOf[e]}: entries {string.Join(" ", entries.Select(a => $"{a.Local.T} s{a.Local.S}"))}"); continue; }
            if (list.Count != ActorEntries[which].Length) { fails.Add($"{ActorField} actor {idOf[e]}: {list.Count} attached effects"); continue; }
            foreach (var (x, y, z, sc) in ActorEntries[which])
            {
                var want = e.Transform.Compose(new Ms2.Formats.Model.Xform(new Ms2.Formats.Model.Vec3(x, y, z), Ms2.Formats.Model.Xform.Identity.R, sc));
                var at = FieldBuilder.ToGodotPoint(want.T);
                if (list.Any(fx => fx.Position.DistanceTo(at) < 0.01f && fx.Visible)) placed++;
                else fails.Add($"{ActorField} actor {idOf[e]}: no shown effect at {at} (offset {x},{y},{z} s{sc})");
            }
        }
        if (total != 4) fails.Add($"{ActorField}: {total} attached effects on the actors, want 4");

        var hid = actors[0];
        var kept = actors[1];
        List<Node3D> OfActor(FieldEntity e) => actorAttached.TryGetValue(e, out var l) ? l : new List<Node3D>();
        actorTriggers.Apply(new Maple2.PacketLib.Tools.ByteReader(ActorPacket(idOf[hid], false)));
        bool gone = OfActor(hid).Count == 2 && OfActor(hid).All(f => !f.Visible);
        bool keptShown = OfActor(kept).Count == 2 && OfActor(kept).All(f => f.Visible);
        if (!gone) fails.Add($"{ActorField} actor {idOf[hid]} hide: its effects still drawn");
        if (!keptShown) fails.Add($"{ActorField} actor {idOf[hid]} hide: actor {idOf[kept]}'s effects hidden");
        actorTriggers.Apply(new Maple2.PacketLib.Tools.ByteReader(ActorPacket(idOf[hid], true)));
        bool back = OfActor(hid).Count == 2 && OfActor(hid).All(f => f.Visible);
        if (!back) fails.Add($"{ActorField} actor {idOf[hid]} show: its effects not drawn again");
        GD.Print($"trigger attached check: {ActorField}: {actors.Count} actors, {total} effects, {placed} placed+shown; " +
                 $"hide {idOf[hid]}: gone {gone}, actor {idOf[kept]} kept {keptShown}; show: back {back}");
    }

    void Done()
    {
        if (done) return;
        done = true;
        GD.Print($"trigger attached check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
