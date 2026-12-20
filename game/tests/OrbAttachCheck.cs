using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/orb_attach.tscn): an item asset whose target node is the body's root ("Scene Root": the orbs,
/// itemmodel 156, a mantle of 118) hangs on the body's own frame, as CEquipModel::CreateAttachNode (@0x141202ea0,
/// equipmodel.cpp:1165-1213) finds it with GetObjectByName on the actor's root, and CKfmModel's self-node attach
/// (@0x14143e670, kfmmodel.cpp:518-544) places the kfm's self node there at its own local. Before, the root was no skeleton
/// bone and the asset fell back to Bip01 Head, turned by the head's frame (the orb at the right of the waist). Checks: the
/// orb (15600514) and the mantle (11800263) attach is a plain node at the skeleton's identity; the orb's Move_Point01 sits
/// at the body's right, above the head; the mantle's MT_Point01 at the body's root; a longsword (13200149) still hangs on
/// bone attachments. Quits with 0 when all hold, else 1.
/// </summary>
public partial class OrbAttachCheck : Node3D
{
    int frame;
    bool done;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _Process(double delta)
    {
        if (done) return;
        if (++frame != 2) return;
        try { Run(); }
        catch (System.Exception ex) { Check(false, "threw " + ex); }
        done = true;
        foreach (string f in fails) GD.PrintErr("ORB_ATTACH FAIL " + f);
        GD.Print(fails.Count == 0 ? "ORB_ATTACH OK" : $"ORB_ATTACH {fails.Count} failed");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static Skeleton3D Wear(Node3D parent, PackSet packs, ModelBuilder builder, ModelData md, string name, int id, EquipSlot slot)
    {
        var visual = builder.Build(md, name);
        parent.AddChild(visual);
        new EquipApplier(packs, builder) { Palettes = new Look.ColorPalettes(packs) }
            .Apply(visual, md, 0, new[] { new EquipItem { Id = id, Slot = slot } });
        return visual.GetNode<Skeleton3D>("Model/Skeleton");
    }

    // a bone in the body visual's frame (Godot axes: +Y up, +X the body's left, facing +Z)
    static Vector3 InVisual(Skeleton3D body, Skeleton3D s, int b) =>
        body.GetParent().GetParent<Node3D>().GlobalTransform.AffineInverse() * (s.GlobalTransform * s.GetBoneGlobalPose(b)).Origin;

    static Vector3? KfmBone(Skeleton3D body, Node attach, string bone)
    {
        foreach (var s in attach.FindChildren("*", "Skeleton3D", true, false).Cast<Skeleton3D>())
            if (s.FindBone(bone) is int b and >= 0) return InVisual(body, s, b);
        return null;
    }

    void RootAttach(Skeleton3D skel, int id, string what)
    {
        var att = skel.GetNodeOrNull<Node3D>($"eq{id}_kfm_attach");
        Check(att != null, $"{what}: no eq{id}_kfm_attach on the body skeleton");
        if (att == null) return;
        Check(att is not BoneAttachment3D, $"{what}: attach is a bone attachment ({(att as BoneAttachment3D)?.BoneName})");
        Check(att.Transform.IsEqualApprox(Transform3D.Identity), $"{what}: attach not at the skeleton's identity ({att.Transform})");
    }

    void Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var md = builder.LoadModel("male/m_body.nif");
        Check(md.RootName == "Scene Root", $"body root is {md.RootName}");

        var orb = Wear(this, packs, builder, md, "orb", 15600514, EquipSlot.RH);
        RootAttach(orb, 15600514, "orb");
        var head = InVisual(orb, orb, orb.FindBone("Bip01 Head"));
        var point = KfmBone(orb, orb.GetNodeOrNull($"eq15600514_kfm_attach") ?? orb, "Move_Point01");
        Check(point != null, "orb: no Move_Point01");
        if (point is { } p)
        {
            // +X is the body's left: the orb floats at the right, above the head, behind the shoulder line
            Check(p.X < -30 && p.Y > head.Y + 10 && p.Z < 0, $"orb: Move_Point01 at {p}, head at {head}");
            Check(p.DistanceTo(new Vector3(-46.865f, 106.867f, -33.617f)) < 1f, $"orb: Move_Point01 at {p}, not at its kfm local");
        }

        var mantle = Wear(this, packs, builder, md, "mantle", 11800263, EquipSlot.MT);
        RootAttach(mantle, 11800263, "mantle");
        var mp = KfmBone(mantle, mantle.GetNodeOrNull("eq11800263_kfm_attach") ?? mantle, "MT_Point01");
        Check(mp is { } m && m.Length() < 0.01f, $"mantle: MT_Point01 at {mp}, not at the body root");

        var sword = Wear(this, packs, builder, md, "sword", 13200149, EquipSlot.RH);
        var atts = sword.GetChildren().OfType<Node3D>().Where(n => n.Name.ToString().EndsWith("_attach")).ToList();
        Check(atts.Count > 0, "longsword: no attach node");
        foreach (var n in atts)
            Check(n is BoneAttachment3D, $"longsword: {n.Name} is not a bone attachment");
    }
}
