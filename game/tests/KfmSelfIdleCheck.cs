using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/kfm_self_idle.tscn): a worn kfm model whose Idle_A keys its self node. The self node hangs
/// under the attach node (CKfmModel::vfunc_12, kfmmodel.cpp:518-544) and the sequence's controllers keep writing its local
/// transform there, so the self bone's pose is the placement (its rest over its file rest) times the kf's local at that
/// time, each part the kf keys. Five items of both data sets (ItemKfmSelfBoneIdleSweepTests): the sunglasses 11300558
/// (CP, Bip01 Head), the toy tube 11050025 (FH, Point01) and the pilot helmet 11300136 (CP, CP_sub_01) on their head
/// bone, and the cannon 15300001 (LH) and the sword 15000013 (RH), whose dummies move the stance carrier, each on a male
/// body, sought to a third of their Idle_A. Quits with 0 when every keyed part is where it should be, else 1.
/// </summary>
public partial class KfmSelfIdleCheck : Node3D
{
    static readonly (int Id, EquipSlot Slot, string Self)[] Items =
    {
        (11300558, EquipSlot.CP, "Bip01 Head"),
        (11050025, EquipSlot.FH, "Point01"),
        (11300136, EquipSlot.CP, "CP_sub_01"),
        (15300001, EquipSlot.LH, "Move_Point01"),
        (15000013, EquipSlot.RH, "Move_Point01"),
    };

    int frame;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _Process(double delta)
    {
        if (++frame != 3) return;
        try { Run(); }
        catch (Exception ex) { Check(false, "threw " + ex); }
        GD.Print($"kfm self idle: {(fails.Count == 0 ? "ok" : $"FAIL ({fails.Count})\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static Quaternion Q(Quat q) => new Quaternion((float)q.X, (float)q.Y, (float)q.Z, (float)q.W).Normalized();

    void Run()
    {
        const string archive = "Resource/Model/Item";
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var body = builder.LoadModel("male/m_body.nif");
        var probe = new EquipApplier(packs, builder);
        foreach (var (id, slot, self) in Items)
        {
            var visual = builder.Build(body, $"b{id}");
            AddChild(visual);
            new EquipApplier(packs, builder) { Palettes = new Look.ColorPalettes(packs) }
                .Apply(visual, body, 0, new[] { new EquipItem { Id = id, Slot = slot } });
            var asset = probe.WornModel(id)?.Descendants("asset").FirstOrDefault(a => (string)a.Attribute("selfnode") is { Length: > 0 } sn && self.StartsWith(sn, StringComparison.Ordinal) && !((string)a.Attribute("name") ?? "").EndsWith(".nif", StringComparison.OrdinalIgnoreCase));
            string kfmName = ((string)asset?.Attribute("name") ?? "").Trim().Replace("urn:gamebryo-animation:", "").Replace("urn:", "").ToLowerInvariant();
            string entry = kfmName.Length > 0 ? packs.FindByFileName(archive, kfmName + ".kfm") : null;
            Check(entry != null, $"{id}: no kfm asset with selfnode {self}");
            if (entry == null) continue;
            var kfm = KfmFile.Load(packs, archive, entry);
            string dir = entry[..(entry.LastIndexOf('/') + 1)];
            var md = ModelData.Load(NifFile.Load(builder.Spec, packs.Read(archive, dir + System.IO.Path.GetFileName(kfm.Nif.Replace('\\', '/')).ToLowerInvariant())));
            var seq = kfm.ByName("Idle_A");
            var kf = seq == null ? null : KfAnimation.Read(builder.Spec, packs.Read(archive, dir + System.IO.Path.GetFileName(seq.KfPath.Replace('\\', '/')).ToLowerInvariant()), seq.Name);
            Check(kf != null && kf.Channels.ContainsKey(self), $"{id}: its Idle_A does not key {self}");
            if (kf == null || !kf.Channels.TryGetValue(self, out var ch)) continue;
            var root = visual.FindChild($"eq{id}_kfm", true, false) as Node3D;
            var skel = root?.GetNodeOrNull<Skeleton3D>("Model/" + ModelBuilder.SkeletonName);
            var player = root?.GetNodeOrNull<AnimationPlayer>("Model/AnimationPlayer");
            int b = skel?.FindBone(md.Bones[md.BoneIndex(self)].SkeletonName) ?? -1;
            Check(b >= 0 && player != null, $"{id}: the worn model, its self bone or its player is missing");
            if (b < 0 || player == null) continue;
            Check(player.CurrentAnimation == "Idle_A", $"{id}: plays '{player.CurrentAnimation}', not Idle_A");
            int nfr = ModelBuilder.FrameCount(kf);
            double t = kf.Duration * (nfr / 3) / (nfr - 1);
            player.Seek(t, true);
            // the placement: the self bone's rest is the prefix times its file local (EquipApplier.AttachKfm)
            var place = skel.GetBoneRest(b) * ModelBuilder.ToGodot(md.Bones[md.BoneIndex(self)].Rest).AffineInverse();
            if (ch.T != null)
            {
                var v = ch.T(t);
                var want = place * new Vector3((float)v.X, (float)v.Y, (float)v.Z);
                var got = skel.GetBonePosePosition(b);
                Check(got.DistanceTo(want) < 1e-2f * Math.Max(1f, want.Length()), $"{id}: {self} at {got}, the attach node puts it at {want}");
            }
            if (ch.R != null)
            {
                var want = place.Basis.Orthonormalized().GetRotationQuaternion() * Q(ch.R(t));
                var got = skel.GetBonePoseRotation(b);
                Check(Math.Abs(got.Dot(want)) > 0.9999f, $"{id}: {self} turned {got}, the attach node turns it {want}");
            }
            if (ch.S != null)
            {
                float want = place.Basis.Scale.X * (float)ch.S(t);
                float got = skel.GetBonePoseScale(b).X;
                Check(Math.Abs(got - want) < 1e-3f * Math.Max(1f, Math.Abs(want)), $"{id}: {self} scale {got}, the attach node scales it {want}");
            }
            GD.Print($"kfm self idle: {id} {slot} {self} at t {t:0.###}: T {ch.T != null} R {ch.R != null} S {ch.S != null}, place origin {place.Origin}");
        }
    }
}
