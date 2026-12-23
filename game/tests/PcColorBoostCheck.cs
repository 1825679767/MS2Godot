using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;
using Ms2Godot.Look;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/pc_color_boost.tscn, game data) of a PC's colour boost (<see cref="PcColorBoost"/>) on a body
/// whose materials a texture override (<see cref="TextureOverrideEffect"/>, the freeze keep's part) swaps and frees while the
/// boost runs. SetColorScale (util.cpp:717) writes every render object drawn at the time of the write, so:
/// - a hit while the override is on, then the override's end before the boost's (it frees its copies): the next ticks write
///   no freed material, the material put back shows the running scale, and the boost's end leaves every drawn material at 1;
/// - a hit, then the override's start before the boost's end and its end after it: the override's copies show the running
///   scale, the boost's end leaves them at 1, and the material put back at the override's end is at 1 too;
/// - a mesh put in the INSTANCE_PARAMS form during the boost (ModelBuilder.UseInstanceParams: a fade or a chaos layer going
///   on), and a face frame's layer put on and taken off during it (FaceTexture), are written from the next tick and left at 1
///   at the end (a copy made mid-boost carries the boost's value at the copy);
/// - a swap on another actor (its face frame) leaves a boost alone, one on its own actor makes it gather again
///   (<see cref="BoostMaterials.Refreshes"/>);
/// - an equip change during the boost (EquipApplier.Reapply puts a mesh on the body) is written from the next tick and
///   left at 1 at the end;
/// - an override whose owner is the node above the body (a buff on an npc goes on its root) counts for the boost on the
///   body as one on the body does;
/// - a tick with no swap allocates nothing.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class PcColorBoostCheck : Node3D
{
    const string Items = "Resource/Model/Item", Freeze = "additional/freeze/eff_additional_freeze_keep.xml";
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _Ready() => Run();

    /// <summary>The colour boost of every character-shader material the actor draws now (a pass chain counts each pass).</summary>
    static void Drawn(Node n, List<(string Where, ShaderMaterial M)> into)
    {
        if (n is MeshInstance3D mi && mi.Mesh != null && mi.CastShadow != GeometryInstance3D.ShadowCastingSetting.ShadowsOnly)
            for (int s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
                for (var p = mi.GetActiveMaterial(s) as ShaderMaterial; p != null; p = p.NextPass as ShaderMaterial)
                    if (ModelBuilder.IsCharacterShader(p.Shader)) into.Add(($"{mi.Name}/{s}", p));
        for (int c = 0; c < n.GetChildCount(); c++) Drawn(n.GetChild(c), into);
    }

    /// <summary>The meshes under <paramref name="n"/> that draw a character material on their first surface.</summary>
    static List<MeshInstance3D> Meshes(Node n, List<MeshInstance3D> into = null)
    {
        into ??= new List<MeshInstance3D>();
        if (n is MeshInstance3D mi && mi.Mesh != null && mi.CastShadow != GeometryInstance3D.ShadowCastingSetting.ShadowsOnly
            && mi.GetActiveMaterial(0) is ShaderMaterial sm && ModelBuilder.IsCharacterShader(sm.Shader)) into.Add(mi);
        for (int c = 0; c < n.GetChildCount(); c++) Meshes(n.GetChild(c), into);
        return into;
    }

    static float BoostOf(ShaderMaterial m)
    {
        using var v = m.GetShaderParameter(ShaderParam.ColorBoost);
        return v.VariantType == Variant.Type.Nil ? 1f : (float)v.AsDouble();
    }

    /// <summary>Every drawn character material carries <paramref name="want"/>.</summary>
    void AllAt(Node3D actor, float want, string when)
    {
        var drawn = new List<(string Where, ShaderMaterial M)>();
        Drawn(actor, drawn);
        Check(drawn.Count > 0, $"{when}: no drawn character material");
        foreach (var (where, m) in drawn)
            Check(Mathf.Abs(BoostOf(m) - want) < 1e-4f, $"{when}: {where} color_boost {BoostOf(m)}, want {want}");
    }

    /// <summary>A tick that throws (a freed material written) is a failure, not the end of the check.</summary>
    bool Tick(PcColorBoost boost, double now, string when)
    {
        try { boost.Tick(now); return true; }
        catch (ObjectDisposedException e) { Check(false, $"{when}: the tick wrote a freed material ({e.Message})"); return false; }
    }

    void NoneFreed(PcColorBoost boost, string when)
    {
        foreach (var m in boost.Materials) Check(GodotObject.IsInstanceValid(m), $"{when}: the boost still lists a freed material");
    }

    void Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var spec = ModelBuilder.SharedSpec(Settings.NifXml);
        var builder = new ModelBuilder(spec, packs);
        var effects = new EffectTable(packs);
        EffectPart part = null;
        var list = effects.Get(Freeze);
        if (list != null) foreach (var p in list) if (p.TypeId == EffectSkipTable.TypeTextureOverride) { part = p; break; }
        Check(part != null, $"{Freeze}: no texture override part");

        // an item with character meshes as the body
        Node3D actor = null;
        ModelData actorModel = null;
        foreach (var entry in packs.List(Items))
        {
            if (!entry.StartsWith("1/") || !entry.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)) continue;
            ModelData md;
            try { md = ModelData.Load(NifFile.Load(spec, packs.Read(Items, entry))); } catch { continue; }
            var a = builder.Build(md, "Actor");
            AddChild(a);
            var probe = new List<(string, ShaderMaterial)>();
            Drawn(a, probe);
            if (probe.Count > 0) { actor = a; actorModel = md; GD.Print($"pc color boost: the body is {entry} ({probe.Count} character materials)"); break; }
            RemoveChild(a); a.Free();
        }
        Check(actor != null, "no item with a character mesh");
        if (actor == null || part == null) { Done(); return; }
        const double mid = PcHitFeedback.BoostDuration * 0.3, late = PcHitFeedback.BoostDuration * 0.6, end = 5.0;

        // 1. the override is on at the hit and ends before the boost: its copies are freed while the boost lists them
        {
            var boost = new PcColorBoost();
            var fx = TextureOverrideEffect.Make(part, actor, builder);
            actor.AddChild(fx);
            Check(fx.Swapped > 0, "1: the override swapped nothing");
            boost.Hit(0, actor, null);
            Tick(boost, mid, "1 mid");
            Check(boost.Scale != 1f, "1: the boost is not running");
            AllAt(actor, boost.Scale, "1 mid, override on");
            actor.RemoveChild(fx);   // the part's end (Stop): its copies are freed
            fx.Free();
            Tick(boost, late, "1 after the override");
            Tick(boost, late + 0.01, "1 after the override, again");
            NoneFreed(boost, "1 after the override");
            Check(boost.Scale != 1f, "1: the boost ended early");
            AllAt(actor, boost.Scale, "1 after the override");
            Tick(boost, end, "1 end");
            Check(boost.Scale == 1f && boost.Materials.Count == 0, "1: the boost did not end");
            AllAt(actor, 1f, "1 end");
        }

        // 2. the override starts during the boost and ends after it
        {
            var boost = new PcColorBoost();
            boost.Hit(10, actor, null);
            Tick(boost, 10 + mid * 0.5, "2 first");
            var fx = TextureOverrideEffect.Make(part, actor, builder);
            actor.AddChild(fx);
            Tick(boost, 10 + mid, "2 override on");
            Check(boost.Scale != 1f, "2: the boost is not running");
            AllAt(actor, boost.Scale, "2 override on");
            Tick(boost, 10 + end, "2 end");
            AllAt(actor, 1f, "2 end, override on");
            actor.RemoveChild(fx);
            fx.Free();
            AllAt(actor, 1f, "2 override off");
        }

        // 4. the meshes take the INSTANCE_PARAMS form during the boost: the copies are written, and left at 1
        {
            var boost = new PcColorBoost();
            boost.Hit(30, actor, null);
            Tick(boost, 30 + mid * 0.5, "4 first");
            int calls = 0;
            foreach (var mi in Meshes(actor)) { ModelBuilder.UseInstanceParams(mi); calls++; }
            Check(calls > 0, "4: no mesh");
            Tick(boost, 30 + mid, "4 instance form on");
            Check(boost.Scale != 1f, "4: the boost is not running");
            AllAt(actor, boost.Scale, "4 instance form on");
            Tick(boost, 30 + end, "4 end");
            AllAt(actor, 1f, "4 end");
        }

        // 5. a face frame's layer goes on and comes off during the boost
        {
            MeshInstance3D face = null;
            foreach (var mi in Meshes(actor)) { face = mi; break; }
            face.SetMeta("mesh", "boost_face");
            var frame = new FaceTexture(actor, builder);
            var boost = new PcColorBoost();
            boost.Hit(40, actor, null);
            Tick(boost, 40 + mid * 0.5, "5 first");
            Check(frame.Show("boost_face", "", ""), "5: the frame did not show");
            Tick(boost, 40 + mid, "5 frame on");
            Check(boost.Scale != 1f, "5: the boost is not running");
            AllAt(actor, boost.Scale, "5 frame on");
            frame.Stop();
            Tick(boost, 40 + late, "5 frame off");
            AllAt(actor, boost.Scale, "5 frame off");
            Check(frame.Show("boost_face", "", ""), "5: the frame did not show again");
            Tick(boost, 40 + end, "5 end");
            AllAt(actor, 1f, "5 end, frame on");
            frame.Stop();
            AllAt(actor, 1f, "5 end, frame off");
            face.RemoveMeta("mesh");
        }

        // 6. a swap on another actor does not make this boost gather again; one on its own actor does
        {
            var other = builder.Build(actorModel, "Other");
            AddChild(other);
            MeshInstance3D faceA = Meshes(actor)[0], faceB = Meshes(other)[0];
            faceA.SetMeta("mesh", "boost_face");
            faceB.SetMeta("mesh", "boost_face");
            var frameA = new FaceTexture(actor, builder);
            var frameB = new FaceTexture(other, builder);
            var boost = new PcColorBoost();
            boost.Hit(50, actor, null);
            Tick(boost, 50 + mid * 0.5, "6 first");
            int gathers = BoostMaterials.Refreshes;
            Check(frameB.Show("boost_face", "", ""), "6: the other actor's frame did not show");
            Tick(boost, 50 + mid, "6 other actor's frame on");
            frameB.Stop();
            Tick(boost, 50 + mid * 1.2, "6 other actor's frame off");
            Check(BoostMaterials.Refreshes == gathers, $"6: the other actor's face swaps made the boost gather {BoostMaterials.Refreshes - gathers} times");
            Check(frameA.Show("boost_face", "", ""), "6: the actor's frame did not show");
            Tick(boost, 50 + late, "6 own frame on");
            Check(BoostMaterials.Refreshes == gathers + 1, $"6: the actor's own face swap made the boost gather {BoostMaterials.Refreshes - gathers} times, want 1");
            AllAt(actor, boost.Scale, "6 own frame on");
            frameA.Stop();
            Tick(boost, 50 + end, "6 end");
            AllAt(actor, 1f, "6 end");
            faceA.RemoveMeta("mesh");
            RemoveChild(other);
            other.Free();
        }

        // 7. an equip change during the boost puts a mesh on the body: its materials show the running scale, then go back to 1
        {
            var mb = builder;
            string P(int prefix) => $"itemmodel/{prefix}.xml";
            List<int> Ids(int prefix)
            {
                var x = packs.Exists("Xml", P(prefix)) ? PackXml.Parse(packs.Read("Xml", P(prefix))) : PerFileTable.ItemModels(packs, prefix);
                return x == null ? new List<int>() : x.Descendants("ItemModel").Select(e => (int)e.Attribute("id")).Where(i => i / 100000 == prefix).Take(400).ToList();
            }
            var cl = Ids(114);
            Check(cl.Count >= 2, "7: no clothes item models");
            if (cl.Count >= 2)
            {
                var body = mb.LoadModel("male/m_body.nif");
                var applier = new EquipApplier(packs, mb);
                var v = mb.Build(body, "Male");
                AddChild(v);
                EquipItem Worn(int i, long uid) => new() { Id = cl[i], Uid = uid, Slot = EquipSlot.CL };
                applier.Apply(v, body, 0, new[] { Worn(0, 1) });
                var boost = new PcColorBoost();
                boost.Hit(60, v, null);
                Tick(boost, 60 + mid * 0.5, "7 first");
                Check(applier.Reapply(v, new[] { Worn(1, 2) }), "7: the put-on was not applied");
                Tick(boost, 60 + mid, "7 after the put-on");
                Check(boost.Scale != 1f, "7: the boost is not running");
                AllAt(v, boost.Scale, "7 after the put-on");
                Tick(boost, 60 + end, "7 end");
                AllAt(v, 1f, "7 end");
                RemoveChild(v);
                v.Free();
            }
        }

        // 8. the override's owner is the node above the boost's body (an npc's root over its model, a player over its body):
        // a buff's part goes on the actor's node, and its end and start count for the boost on the body all the same
        {
            var above = new Node3D { Name = "Above" };
            AddChild(above);
            RemoveChild(actor);
            above.AddChild(actor);
            var fx = TextureOverrideEffect.Make(part, above, builder);
            above.AddChild(fx);
            Check(fx.Swapped > 0, "8: the override swapped nothing");
            var boost = new PcColorBoost();
            boost.Hit(70, actor, null);
            Tick(boost, 70 + mid * 0.5, "8 override on");
            above.RemoveChild(fx);
            fx.Free();
            Tick(boost, 70 + mid, "8 after the override");
            NoneFreed(boost, "8 after the override");
            Check(boost.Scale != 1f, "8: the boost is not running");
            AllAt(actor, boost.Scale, "8 after the override");
            fx = TextureOverrideEffect.Make(part, above, builder);
            above.AddChild(fx);
            Tick(boost, 70 + late, "8 override on again");
            AllAt(actor, boost.Scale, "8 override on again");
            Tick(boost, 70 + end, "8 end");
            AllAt(actor, 1f, "8 end, override on");
            above.RemoveChild(fx);
            fx.Free();
            AllAt(actor, 1f, "8 end, override off");
            above.RemoveChild(actor);
            AddChild(actor);
            RemoveChild(above);
            above.Free();
        }

        // 3. a running boost's tick with no swap allocates nothing
        {
            var boost = new PcColorBoost();
            boost.Hit(20, actor, null);
            Tick(boost, 20.001, "3 warm");
            long b0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 2; i < 50; i++) boost.Tick(20 + i * 0.001);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - b0;
            Check(bytes == 0, $"3: {bytes} B over 48 ticks");
            boost.Tick(20 + end);
        }
        Done();
    }

    void Done()
    {
        foreach (var f in fails) GD.PrintErr("pc color boost: " + f);
        GD.Print(fails.Count == 0 ? "pc color boost: PASS" : $"pc color boost: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
