using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/trigger_actor.tscn) of the actor trigger objects, on three fields and the actors their server
/// trigger scripts set:
/// - 02000241, the quest doors 501-512 (trigger/02000241_bf/trigger_01_02.xml, trigger_01_03.xml, trigger_01_05.xml: shown
///   with Closed in the first state, Opened when their button is pressed). The server's field entry load (type 2) has
///   each door as 01 "Closed" and a type 3 event per door of 01 "Opened".
/// - 02000290, the doors 3000 / 3010 (trigger/02000290_bf/main.xml) and 3110 / 3120 (trigger/02000290_bf/main_2.xml):
///   shown Closed at first, then shown Opened (their kfm chains Closed to Opened through Opening, which plays first), then
///   hidden with Opened. The field entry load has each as 01 "Closed",
///   then type 3 events of 01 "Opened" and 00 "Opened".
/// - 02020100, the actors 1401-1404, placed with IsVisible unset: drawn, hidden, until a packet shows them.
/// - 61000001 (the trap master), the stairs 251-260 before the entrance gate (trigger massive00.xml: shown Opened or Closed).
///   Their mesh's stored material alpha is 0 and each sequence's NiAlphaController evaluator sets it (Opened 1, Closed 0;
///   NiMultiTargetPoseHandler::FillInfo binds it, NiAlphaController::Update writes NiMaterialProperty::SetAlpha), so the
///   stairs are drawn only through the sequence. Opened to Closed is a kfm chain through _Closing (the fade out), checked
///   once it has played.
/// The client's reader takes the body as bool, string (TriggerObjectActor::vfunc_2 @0x140de74b0, triggeractioncli.cpp:718-719);
/// its apply step sets the entity's IsVisible flag to the bool (:720) and plays the named sequence (:721-723), which a name
/// the kfm lacks leaves as it was (Unk_AnimSvc::PlayAnimation, animationmanager.cpp:396-398).
/// What the player should see, per door: after the load, the door is drawn closed; after its event, it opens; after a
/// hide event, it is gone.
/// Events only: nothing runs per frame. Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when it holds, else 1.
/// </summary>
public partial class TriggerActorCheck : Node
{
    static readonly int[] Doors241 = { 501, 502, 503, 504, 505, 506, 507, 508, 509, 510, 511, 512 };
    static readonly int[] Doors290 = { 3000, 3010, 3110, 3120 };
    static readonly int[] Hidden2020100 = { 1401, 1402, 1403, 1404 };
    static readonly int[] Stairs61000001 = { 251, 252, 253, 254, 255, 256, 257, 258, 259, 260 };

    readonly List<string> fails = new();

    public override void _Ready()
    {
        try
        {
            Check(2000241, Doors241, hides: false);
            Check(2000290, Doors290, hides: true);
            Placed(2020100, Hidden2020100);
            Stairs(61000001, Stairs61000001);
        }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"trigger actor check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static void Write(BinaryWriter w, int id, bool on, string seq)
    {
        w.Write(id); w.Write(on);
        w.Write((ushort)seq.Length);
        foreach (char ch in seq) w.Write((ushort)ch);
    }

    static byte[] Load(IReadOnlyList<int> ids, bool on, string seq)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(TriggerObjects.Load);
        w.Write(ids.Count);
        foreach (int id in ids) Write(w, id, on, seq);
        return ms.ToArray();
    }

    static byte[] Update(int id, bool on, string seq)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(TriggerObjects.Update);
        Write(w, id, on, seq);
        return ms.ToArray();
    }

    static int Apply(FieldTriggers t, byte[] body) => t.Apply(new Maple2.PacketLib.Tools.ByteReader(body));

    /// <summary>A field whose actor objects have IsVisible unset: each is drawn, hidden, before any packet.</summary>
    void Placed(int fieldId, int[] hidden)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var fd = FieldData.FindById(packs, fieldId) ?? throw new InvalidOperationException($"no field {fieldId}");
        var map = FieldMap.Load(packs, new FlatLibrary(packs), fd.XBlock);
        var people = new Node3D { Name = $"Characters{fieldId}" };
        AddChild(people);
        var fnpcs = new FieldNpcs(packs, AssetIndex.For(packs), builder);
        fnpcs.PlaceActors(people, map);
        string tag = $"{fieldId:D8}";
        int n = 0;
        foreach (int id in hidden)
        {
            var a = fnpcs.TriggerActors.FirstOrDefault(x => (int)x.Entity.Number("TriggerObjectID") == id);
            if (a == null) fails.Add($"{tag} {id}: not drawn");
            else if (a.Entity.Bool("IsVisible", true)) fails.Add($"{tag} {id}: its IsVisible is set");
            else if (a.Root.Visible) fails.Add($"{tag} {id}: IsVisible unset, drawn shown before any packet");
            else n++;
        }
        GD.Print($"trigger actor check: {tag} {n} of {hidden.Length} actors with IsVisible unset drawn hidden");
    }

    void Check(int fieldId, int[] doors, bool hides)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var fd = FieldData.FindById(packs, fieldId) ?? throw new InvalidOperationException($"no field {fieldId}");
        var map = FieldMap.Load(packs, new FlatLibrary(packs), fd.XBlock);
        var people = new Node3D { Name = $"Characters{fieldId}" };
        AddChild(people);
        var fnpcs = new FieldNpcs(packs, AssetIndex.For(packs), builder);
        fnpcs.PlaceActors(people, map);
        var triggers = new FieldTriggers(map.Entities, new Dictionary<FieldEntity, List<(MultiMesh, int)>>());
        triggers.Bind(fnpcs.TriggerActors);
        string tag = $"{fieldId:D8}";

        // the scripts' ids are actor objects of the field, each drawn with a kfm that has both sequences
        foreach (int id in doors)
        {
            if (triggers.KindOf(id) != TriggerObjectKind.Actor) fails.Add($"{tag} {id}: kind {triggers.KindOf(id)?.ToString() ?? "none"}, not an actor");
            else if (triggers.Actor(id) == null) fails.Add($"{tag} {id}: not drawn");
        }
        if (fails.Count > 0) return;

        var player = new Dictionary<int, AnimationPlayer>();
        foreach (int id in doors)
            player[id] = ((FieldNpcs.TriggerActor)triggers.Actor(id)).Root.GetNode<AnimationPlayer>("Body/Model/AnimationPlayer");
        bool Is(int id, bool visible, string seq)
        {
            var a = (FieldNpcs.TriggerActor)triggers.Actor(id);
            // a kfm chain transition to seq plays its chain first, seq queued after it (NiActorManager.cpp:626-664)
            return a.Root.Visible == visible && a.Sequence == seq && player[id].IsPlaying()
                   && (player[id].CurrentAnimation == seq || player[id].GetQueue().Contains(seq));
        }

        // before any packet: every trigger actor of the field is drawn as its entity's IsVisible flag says (unset is drawn,
        // hidden)
        int asPlaced = 0, placedHidden = 0;
        foreach (var a in fnpcs.TriggerActors)
        {
            bool want = a.Entity.Bool("IsVisible", true);
            if (!want) placedHidden++;
            if (a.Root.Visible == want) asPlaced++;
            else fails.Add($"{tag} {a.Entity.Number("TriggerObjectID")}: drawn {a.Root.Visible} before any packet, its IsVisible is {want}");
        }

        // the field entry's load: every door shown, closed
        int n = Apply(triggers, Load(doors, true, "Closed"));
        if (n != doors.Length) fails.Add($"{tag}: load applied {n} of {doors.Length}");
        int closed = doors.Count(id => Is(id, true, "Closed"));

        // a name the kfm lacks: the door keeps its sequence, and the bool still applies
        Apply(triggers, Update(doors[0], true, "NoSuchSequence"));
        bool kept = Is(doors[0], true, "Closed");

        // the doors open one event at a time, then (02000290) hide
        int opened = 0, hidden = 0;
        foreach (int id in doors)
        {
            Apply(triggers, Update(id, true, "Opened"));
            if (Is(id, true, "Opened")) opened++;
            if (!hides) continue;
            Apply(triggers, Update(id, false, "Opened"));
            var a = (FieldNpcs.TriggerActor)triggers.Actor(id);
            if (!a.Root.Visible && a.Sequence == "Opened") hidden++;
        }

        // the same name again (show, hide, show "Opened") once it has finished: not started over; a clamp sequence stays
        // stopped at its end, a looping one where it was
        int stayed = 0;
        foreach (int id in doors)
        {
            var anim = player[id];
            bool loops = anim.GetAnimation("Opened").LoopMode != Animation.LoopModeEnum.None;
            for (int i = 0; i < 4 && anim.IsPlaying() && anim.CurrentAnimation != "Opened"; i++)
                anim.Advance(anim.CurrentAnimationLength + 1);   // the chain's items (02000290: Opening), then Opened
            anim.Advance(anim.CurrentAnimationLength + 1);
            double at = loops ? anim.CurrentAnimationPosition : -1;
            Apply(triggers, Update(id, false, "Opened"));
            Apply(triggers, Update(id, true, "Opened"));
            var a = (FieldNpcs.TriggerActor)triggers.Actor(id);
            bool still = loops ? anim.IsPlaying() && Math.Abs(anim.CurrentAnimationPosition - at) < 1e-6 : !anim.IsPlaying();
            if (a.Root.Visible && a.Sequence == "Opened" && anim.AssignedAnimation == "Opened" && still) stayed++;
            else fails.Add($"{tag} {id}: \"Opened\" again (loops {loops}) playing {anim.IsPlaying()} at " +
                           $"{(anim.IsPlaying() ? anim.CurrentAnimationPosition : -1):0.###}, was {at:0.###}");
        }
        GD.Print($"trigger actor check: {tag} {doors.Length} doors; after the load {closed} shown closed; unknown name kept {kept}; " +
                 $"after their events {opened} opened{(hides ? $", {hidden} hidden" : "")}; {asPlaced} of {fnpcs.TriggerActors.Count} actors drawn as placed, {placedHidden} hidden; {stayed} kept at the end on the same name");
        if (closed != doors.Length) fails.Add($"{tag}: after the load {doors.Length - closed} not shown closed");
        if (!kept) fails.Add($"{tag} {doors[0]}: an unknown sequence name changed it");
        if (opened != doors.Length) fails.Add($"{tag}: after the events {doors.Length - opened} not shown opened");
        if (hides && hidden != doors.Length) fails.Add($"{tag}: after the hide events {doors.Length - hidden} still drawn");

        // the field stays for another channel: every door is back as its entity was loaded, before the new server's states
        triggers.ResetToLoad();
        foreach (int id in doors)
        {
            var a = (FieldNpcs.TriggerActor)triggers.Actor(id);
            bool want = a.Entity.Bool("IsVisible", true);
            string first = a.Entity.Get("InitialSequence");
            if (a.Root.Visible != want) fails.Add($"{tag} {id}: drawn {a.Root.Visible} after the reset to the load, its IsVisible is {want}");
            if (!string.IsNullOrEmpty(first) && a.Sequence != first) fails.Add($"{tag} {id}: plays {a.Sequence} after the reset to the load, not {first}");
        }
    }

    /// <summary>The alpha the actor's current sequence gives its mesh: the seq_alpha the playing animation wrote to the drawn mesh; null when the sequence drives no material alpha.</summary>
    static float? SeqAlpha(AnimationPlayer player, List<string> why)
    {
        var anim = player.GetAnimation(player.CurrentAnimation);
        var root = player.GetNode(player.RootNode);
        for (int t = 0; t < anim.GetTrackCount(); t++)
        {
            var path = anim.TrackGetPath(t);
            if (anim.TrackGetType(t) != Animation.TrackType.Value || path.GetConcatenatedSubNames() != ModelBuilder.SeqAlphaProperty) continue;
            var node = root.GetNodeOrNull<GeometryInstance3D>(new NodePath(path.ToString().Split(':')[0]));
            if (node == null) { why.Add($"track {path} names no drawn mesh"); return null; }
            var mat = (node as MeshInstance3D)?.Mesh?.SurfaceGetMaterial(0) as ShaderMaterial;
            if (!ModelBuilder.HasInstanceParams(mat?.Shader)) { why.Add($"{node.Name}: its material has no seq_alpha"); return null; }
            // the value the player wrote to the mesh (and its glow twin, when it has one), not the track's
            var applied = node.GetInstanceShaderParameter("seq_alpha");
            if (applied.VariantType != Variant.Type.Float) { why.Add($"{node.Name}: the player wrote no seq_alpha ({applied.VariantType})"); return null; }
            float value = applied.AsSingle();
            if (node.GetParent()?.GetNodeOrNull<GeometryInstance3D>(node.Name + ModelBuilder.GlowSuffix) is { } twin
                && Math.Abs(twin.GetInstanceShaderParameter("seq_alpha").AsSingle() - value) > 1e-4f) { why.Add($"{node.Name}: its glow twin has another seq_alpha"); return null; }
            return value;
        }
        return null;
    }

    /// <summary>The trap master stairs: after the trigger's load and each sequence, the mesh alpha is the sequence's.</summary>
    void Stairs(int fieldId, int[] stairs)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var fd = FieldData.FindById(packs, fieldId) ?? throw new InvalidOperationException($"no field {fieldId}");
        var map = FieldMap.Load(packs, new FlatLibrary(packs), fd.XBlock);
        var people = new Node3D { Name = $"Characters{fieldId}" };
        AddChild(people);
        var fnpcs = new FieldNpcs(packs, AssetIndex.For(packs), builder);
        fnpcs.PlaceActors(people, map);
        var triggers = new FieldTriggers(map.Entities, new Dictionary<FieldEntity, List<(MultiMesh, int)>>());
        triggers.Bind(fnpcs.TriggerActors);
        string tag = $"{fieldId:D8}";
        foreach (int id in stairs)
            if (triggers.Actor(id) == null) fails.Add($"{tag} {id}: not drawn");
        if (fails.Count > 0) return;

        int opened = 0, closed = 0, chained = 0;
        const string Opened = "Eff_MassiveEvent_Stair_Opened", Closed = "Eff_MassiveEvent_Stair_Closed";
        foreach (string seq in new[] { Opened, Closed, Opened })
        {
            int n = Apply(triggers, Load(stairs, true, seq));
            if (n != stairs.Length) fails.Add($"{tag}: load {seq} applied {n} of {stairs.Length}");
            foreach (int id in stairs)
            {
                var a = (FieldNpcs.TriggerActor)triggers.Actor(id);
                var player = a.Root.GetNode<AnimationPlayer>("Body/Model/AnimationPlayer");
                // Opened to Closed is a kfm chain through Eff_MassiveEvent_Stair_Closing (the fade out), played first
                if (player.CurrentAnimation != seq) chained++;
                for (int i = 0; i < 4 && player.IsPlaying() && player.CurrentAnimation != seq; i++)
                    player.Advance(player.CurrentAnimationLength + 0.01);
                player.Advance(0.25);
                var why = new List<string>();
                float? alpha = SeqAlpha(player, why);
                float want = seq == Opened ? 1f : 0f;
                if (alpha is { } v && Math.Abs(v - want) < 1e-4f && a.Root.Visible && player.CurrentAnimation == seq)
                {
                    if (seq == Opened) opened++; else closed++;
                }
                else fails.Add($"{tag} {id} {seq}: mesh alpha {(alpha?.ToString("0.###") ?? "not set")}, want {want}; shown {a.Root.Visible}, sequence {a.Sequence}, playing \"{player.CurrentAnimation}\" {string.Join("; ", why)}");
            }
        }
        GD.Print($"trigger actor check: {tag} {stairs.Length} stairs; drawn at alpha 1 after Opened {opened} of {2 * stairs.Length}, alpha 0 after Closed {closed} of {stairs.Length}; {chained} changes through a chain sequence first");

        // a model whose mesh names hold characters a node name cannot ("Editable Poly@#4"): the alpha track names each mesh's node
        const string Tree = "common/interaction/interaction_lapentatree_a01/interaction_lapentatree_a01.nif";
        var md = ModelData.Load(NifFile.Load(ModelBuilder.SharedSpec(Settings.NifXml), packs.Read("Resource/Model/Map", Tree)));
        var body = builder.Build(md, "Tree");
        AddChild(body);
        var model = body.GetNode("Model");
        int named = 0, odd = 0;
        foreach (var m in md.Meshes)
        {
            if (m.Name.AsSpan().IndexOfAny(".:@/\"%") >= 0) odd++;
            if (model.GetNodeOrNull<MeshInstance3D>(ModelBuilder.MeshNodePath(md, m)) != null) named++;
            else fails.Add($"{Tree} {m.Name}: no node at {ModelBuilder.MeshNodePath(md, m)}");
        }
        GD.Print($"trigger actor check: {Tree} {named} of {md.Meshes.Count} mesh paths name their node ({odd} names with characters a node name cannot hold)");
        if (odd == 0) fails.Add($"{Tree}: no mesh name with such a character");
    }
}
