using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Net.Packets;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/cap_place.tscn) of EquipApplier's cap placement, CEquipment::FUN_1411e5c10
/// (@0x1411e5c10, equipment.cpp:2794-2917): a cap whose model head has capAttach (customize@capAttach, GMS2 customize/CP@attach)
/// is put at the worn hair's capTransform and moved onto the hair by a pick along its own -z.
/// <list type="bullet">
/// <item>the crown (11300000, capAttach on both data sets) worn over the starter hair sits on the hair: its centre is inside
/// the hair's bounds grown by the crown's half size, and above the head bone;</item>
/// <item>the hair changed (Reapply of the HR slot alone) moves the crown with it onto the new hair;</item>
/// <item>the crown taken off and put on again lands where it was;</item>
/// <item>worn while the body holds idle_a's first frame, the crown sits on the hair as posed and where it sat on the head
/// at rest (the pick reads the current pose, as FUN_141424d00 skins the hair before it picks);</item>
/// <item>the horn caps without capAttach (11300050, 11300349) draw their "Editable Mesh" morph at CCapExtraData m_f58
/// (SetMorphWeight, equipment.cpp:2833; CheckHornMorph), also when their values change in place (OnItemUpdate;
/// CheckHornEditedInPlace).</item>
/// <item>the items drawn follow the client's Lower and Expired tags: an outfit overall hides the gear top and pants, outfit
/// pants hide a gear overall, an expired cap lets the hat under it show, daggers draw in both hands and a held object
/// hides the worn left hand item (CheckLayerPick).</item>
/// </list>
/// Positions are the drawn vertices in the skeleton's space (skinned ones through the Godot skin and pose).
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when it holds, else 1.
/// </summary>
public partial class CapPlaceCheck : Node3D
{
    public override async void _Ready()
    {
        var fails = new List<string>();
        try { await Run(fails); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"cap place: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    const int Crown = 11300000;
    const int NonCapAttachHat = 11300001;
    const int Dagger = 13100001;            // itemmodel/131.xml: one group, slot OH
    const int HeldObject = 18100005;        // itemmodel/181.xml: RH and LH groups

    async System.Threading.Tasks.Task Run(List<string> fails)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var (visual, _, md, bodyDir) = Look.PlayerLook.Build(builder, packs);
        int gender = bodyDir == "male" ? 0 : 1;
        visual.Free();
        var start = Look.PlayerLook.OfflineWorn.Where(i => i.Slot != EquipSlot.CP).ToList();
        var hair = start.FirstOrDefault(i => i.Slot == EquipSlot.HR);
        if (hair == null) { fails.Add("the starter look has no hair"); return; }

        // another hair of the same gender with a capTransform, for the hair change
        var hairs = packs.Exists("Xml", "itemmodel/102.xml") ? PackXml.Parse(packs.Read("Xml", "itemmodel/102.xml"))
            : Ms2.Formats.World.PerFileTable.ItemModels(packs, 102);
        var other = (hairs?.Descendants("ItemModel") ?? Enumerable.Empty<System.Xml.Linq.XElement>())
            .Where(e => (int)e.Attribute("id") != hair.Id && (int)e.Attribute("id") / 1000 == hair.Id / 1000)
            .Where(e => e.Element("customize") is { } c && (c.Element("capTransform") ?? c.Element("CP")?.Element("transform")) != null)
            .Select(e => (int)e.Attribute("id")).FirstOrDefault();

        var v = builder.Build(md, "Capped");
        AddChild(v);
        var equip = new EquipApplier(packs, builder);
        var cap = new EquipItem { Id = Crown, Uid = 9001, Slot = EquipSlot.CP };
        equip.Apply(v, md, gender, start.Append(cap));
        await Settle();
        var skel = v.GetNode<Skeleton3D>("Model/" + ModelBuilder.SkeletonName);
        var first = OnHair(fails, skel, hair.Id, "worn");

        if (other != 0)
        {
            var newHair = new EquipItem { Id = other, Uid = hair.Uid, Slot = EquipSlot.HR };
            equip.Reapply(v, start.Select(i => i.Slot == EquipSlot.HR ? newHair : i).Append(cap));
            await Settle();
            var moved = OnHair(fails, skel, other, $"hair {hair.Id} -> {other}");
            if (first is { } a && moved is { } b && a.DistanceTo(b) < 0.5f)
                fails.Add($"hair {hair.Id} -> {other}: the crown stayed at {a} (the hairs' cap points differ)");
            equip.Reapply(v, start.Append(cap));
            await Settle();
        }
        else GD.Print($"cap place: no other hair of {hair.Id / 1000}xxx with a capTransform; hair change not checked");

        equip.Reapply(v, start);
        await Settle();
        if (Meshes(skel, Crown).Any()) fails.Add("taken off: a crown mesh is still under the skeleton");
        equip.Reapply(v, start.Append(cap));
        await Settle();
        var again = OnHair(fails, skel, hair.Id, "put on again");
        int head = skel.FindBone("Bip01 Head");
        Vector3? restOnHead = head >= 0 && again is { } ag ? skel.GetBoneGlobalPose(head).AffineInverse() * ag : null;
        if (first is { } f && again is { } g && f.DistanceTo(g) > 0.01f)
            fails.Add($"put on again: the crown is at {g}, first worn at {f}");

        // the pick reads the pose the body stands in when the cap is worn: the client runs the hair's mesh modifiers
        // (skinning) before it picks (FUN_141424d00), and SkeletonPositions reads the skeleton's current pose. Held at
        // idle_a's first frame, the crown worn again sits on the hair as posed there, and keeps its place on the head.
        var player = v.GetNode<AnimationPlayer>("Model/AnimationPlayer");
        player.GetAnimationLibrary("").AddAnimation("idle", ModelBuilder.BuildAnimation(builder.LoadKf($"{bodyDir}/idle_a.kf"), md));
        player.Play("idle");
        player.Seek(0, true);
        player.Pause();
        equip.Reapply(v, start);
        await Settle();
        equip.Reapply(v, start.Append(cap));
        await Settle();
        var posed = OnHair(fails, skel, hair.Id, "worn in idle_a at 0 s");
        if (restOnHead is { } r && posed is { } q)
        {
            // the crown in the head bone's space at rest and posed: the hair is skinned to the head, so the pick on the
            // posed hair lands where it did on the rest hair (a pick on the rest hair while posed would leave it behind)
            var onHead = skel.GetBoneGlobalPose(head).AffineInverse() * q;
            GD.Print($"cap place posed: crown on the head bone at {onHead}, at rest {r}");
            if (onHead.DistanceTo(r) > 0.5f) fails.Add($"worn in idle_a at 0 s: the crown is at {onHead} on the head bone, at rest {r}");
            if (skel.GetBoneGlobalPose(head).Origin.DistanceTo(skel.GetBoneGlobalRest(head).Origin) < 0.01f)
                fails.Add("idle_a at 0 s leaves the head bone at its rest: the posed case checks nothing");
        }
        v.Free();

        // 20 unrelated Reapply calls (toggling SH) must not drift either a capAttach hat (11300000) or a non-capAttach
        // hat (11300001 with nonzero CCapExtraData Appearance[6..11]).
        await CheckTwentyReapplies(fails, builder, packs, md, gender, start,
            new EquipItem { Id = Crown, Uid = 9002, Slot = EquipSlot.CP }, "capAttach crown");
        var customApp = new float[13];
        customApp[6] = 5f; customApp[7] = 0f; customApp[8] = 3f;
        customApp[9] = 0f; customApp[10] = 0f; customApp[11] = 15f;
        await CheckTwentyReapplies(fails, builder, packs, md, gender, start,
            new EquipItem { Id = NonCapAttachHat, Uid = 9003, Slot = EquipSlot.CP, Appearance = customApp }, "non-capAttach hat");
        foreach (var horn in HornCaps) await CheckHornMorph(fails, builder, packs, md, gender, start, horn);
        await CheckLayerPick(fails, builder, packs, md, gender, start);
    }

    /// <summary>
    /// The items drawn are the client's (EquipApplier.Drawn, WornEquips.Drawn: the Lower and Expired tags of
    /// CEquipment::FUN_1411e46b0, equipment.cpp:1290-1320, and FUN_1411e2e40's per-slot pick, :970-985):
    /// an outfit overall (CL+PA) over the starter top and pants draws neither of them; outfit pants over a gear overall hide
    /// the whole overall (CL draws nothing); an expired outfit cap over a gear hat draws the hat (the cap the hair and ears
    /// take their variant from), and the same cap not expired draws itself. The last item per primary slot drew the pants
    /// under the overall, the overall under the pants, and the expired cap.
    /// </summary>
    async System.Threading.Tasks.Task CheckLayerPick(List<string> fails, ModelBuilder builder, PackSet packs,
        Ms2.Formats.Model.ModelData md, int gender, List<EquipItem> start)
    {
        var top = start.FirstOrDefault(i => i.Slot == EquipSlot.CL);
        var pants = start.FirstOrDefault(i => i.Slot == EquipSlot.PA);
        if (top == null || pants == null) { fails.Add("layer pick: the starter look has no separate top and pants"); return; }
        var v = builder.Build(md, "LayerPick");
        AddChild(v);
        var equip = new EquipApplier(packs, builder) { ServerNow = () => 1000 };
        var skel = v.GetNode<Skeleton3D>("Model/" + ModelBuilder.SkeletonName);
        var overalls = packs.Exists("Xml", "itemmodel/122.xml") ? PackXml.Parse(packs.Read("Xml", "itemmodel/122.xml"))
            : Ms2.Formats.World.PerFileTable.ItemModels(packs, 122);
        // the first overall that draws on this body
        int overallId = 0;
        bool applied = false;
        foreach (var id in (overalls?.Descendants("ItemModel") ?? Enumerable.Empty<System.Xml.Linq.XElement>()).Select(e => (int)e.Attribute("id")).Take(40))
        {
            var probe = start.Where(i => i.Slot != EquipSlot.CL && i.Slot != EquipSlot.PA).Append(new EquipItem { Id = id, Uid = 9400 + id % 100, Slot = EquipSlot.CL }).ToList();
            if (!applied) { equip.Apply(v, md, gender, probe); applied = true; } else equip.Reapply(v, probe);
            await Settle();
            if (Meshes(skel, id).Count > 0) { overallId = id; break; }
        }
        if (overallId == 0) { fails.Add("layer pick: no overall of itemmodel/122 draws on the starter body"); v.Free(); return; }
        var overall = new EquipItem { Id = overallId, Uid = 9501, Slot = EquipSlot.CL };

        // an outfit overall over the gear top and pants (the outfit layer is listed after the gear, WornEquips.Look)
        long bytes = GC.GetAllocatedBytesForCurrentThread(), t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        equip.Reapply(v, start.Append(overall));
        GD.Print($"cap place layer pick: overall {overallId} over top {top.Id} and pants {pants.Id}: {System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0.00} ms, {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024.0:0.0} KB");
        await Settle();
        int pa = equip.BuiltItem(v, EquipSlot.PA), cl = equip.BuiltItem(v, EquipSlot.CL);
        GD.Print($"cap place layer pick: outfit overall: CL {cl}, PA {pa}, pants meshes {Meshes(skel, pants.Id).Count}, top meshes {Meshes(skel, top.Id).Count}");
        if (cl != overallId) fails.Add($"layer pick: the outfit overall {overallId} is not drawn in CL ({cl})");
        if (pa != 0 || Meshes(skel, pants.Id).Count > 0) fails.Add($"layer pick: the gear pants {pants.Id} under the outfit overall are drawn (PA {pa})");
        if (Meshes(skel, top.Id).Count > 0) fails.Add($"layer pick: the gear top {top.Id} under the outfit overall is drawn");

        // outfit pants over a gear overall
        var gearOverall = new EquipItem { Id = overallId, Uid = 9502, Slot = EquipSlot.CL };
        var outfitPants = new EquipItem { Id = pants.Id, Uid = 9503, Slot = EquipSlot.PA };
        equip.Reapply(v, start.Where(i => i.Slot != EquipSlot.CL && i.Slot != EquipSlot.PA).Append(gearOverall).Append(outfitPants));
        await Settle();
        pa = equip.BuiltItem(v, EquipSlot.PA); cl = equip.BuiltItem(v, EquipSlot.CL);
        GD.Print($"cap place layer pick: outfit pants over a gear overall: CL {cl}, PA {pa}, overall meshes {Meshes(skel, overallId).Count}");
        if (pa != pants.Id) fails.Add($"layer pick: the outfit pants {pants.Id} are not drawn over the gear overall (PA {pa})");
        if (cl != 0 || Meshes(skel, overallId).Count > 0) fails.Add($"layer pick: the gear overall {overallId} under the outfit pants is drawn (CL {cl})");

        // an expired outfit cap over a gear hat, then the same cap not expired. Neither cap's data names a layer (both 0), so
        // the cap is worn on the outfit layer as a packet places it (Variant 1, WornEquips.Layer); on one layer the later cap
        // would take the hat's slot and leave none.
        var hat = new EquipItem { Id = NonCapAttachHat, Uid = 9504, Slot = EquipSlot.CP };
        var expired = new EquipItem { Id = Crown, Uid = 9505, Slot = EquipSlot.CP, ExpiryTime = 500, Variant = 1 };
        equip.Reapply(v, start.Append(hat).Append(expired));
        await Settle();
        int cp = equip.BuiltItem(v, EquipSlot.CP);
        GD.Print($"cap place layer pick: expired cap {Crown} over hat {NonCapAttachHat}: CP {cp}");
        if (cp != NonCapAttachHat || Meshes(skel, Crown).Count > 0) fails.Add($"layer pick: the expired cap {Crown} is drawn over the hat (CP {cp})");
        var live = new EquipItem { Id = Crown, Uid = 9506, Slot = EquipSlot.CP, ExpiryTime = 2000, Variant = 1 };
        equip.Reapply(v, start.Append(hat).Append(live));
        await Settle();
        cp = equip.BuiltItem(v, EquipSlot.CP);
        GD.Print($"cap place layer pick: cap {Crown} expiring later over hat: CP {cp}");
        if (cp != Crown) fails.Add($"layer pick: the cap {Crown} not expired is not drawn over the hat (CP {cp})");

        // a dagger in each hand: the model's one group is OH, the hand each is worn in (FUN_141420990), so both draw
        var daggerR = new EquipItem { Id = Dagger, Uid = 9507, Slot = EquipSlot.RH };
        var daggerL = new EquipItem { Id = Dagger, Uid = 9508, Slot = EquipSlot.LH };
        var hands = start.Where(i => i.Slot != EquipSlot.RH && i.Slot != EquipSlot.LH).Append(daggerR).Append(daggerL).ToList();
        equip.Reapply(v, hands);
        await Settle();
        int rhId = equip.BuiltItem(v, EquipSlot.RH), lhId = equip.BuiltItem(v, EquipSlot.LH);
        GD.Print($"cap place layer pick: dagger {Dagger} in both hands: RH {rhId}, LH {lhId}");
        if (rhId != Dagger || lhId != Dagger) fails.Add($"layer pick: daggers {Dagger} in both hands draw RH {rhId}, LH {lhId}");

        // a held object (RH+LH groups, layer 5) covers the worn left hand dagger too (FUN_1411e46b0 over every group)
        var held = new EquipItem { Id = HeldObject, Uid = 9509, Slot = EquipSlot.RH, Amount = 1 };
        equip.Reapply(v, hands, held: held);
        await Settle();
        rhId = equip.BuiltItem(v, EquipSlot.RH); lhId = equip.BuiltItem(v, EquipSlot.LH);
        GD.Print($"cap place layer pick: holding {HeldObject} over the daggers: RH {rhId}, LH {lhId}");
        if (rhId != HeldObject) fails.Add($"layer pick: the held {HeldObject} is not drawn in RH ({rhId})");
        if (lhId != 0) fails.Add($"layer pick: the worn left hand dagger is drawn under the held {HeldObject} (LH {lhId})");
        equip.Reapply(v, hands);
        await Settle();
        lhId = equip.BuiltItem(v, EquipSlot.LH);
        if (lhId != Dagger) fails.Add($"layer pick: let go of {HeldObject}: the left hand dagger is not back (LH {lhId})");
        v.Free();
    }

    /// <summary>The caps whose "Editable Mesh" has a morph, both data sets (CapMorphSweepTests): the junior evil horn and the
    /// little goblin horn.</summary>
    static readonly int[] HornCaps = { 11300050, 11300349 };

    /// <summary>
    /// SetMorphWeight(spRoot, "Editable Mesh", m_f58) (equipment.cpp:2833): the horn cap worn with CCapExtraData m_f58
    /// (Appearance[12]) 0, 0.6 and 1.3 draws its "Editable Mesh" at target 0 plus each target times m_f58, so the drawn
    /// vertices move from the m_f58 = 0 ones in proportion to m_f58, and the same weight worn again keeps the same mesh.
    /// </summary>
    async System.Threading.Tasks.Task CheckHornMorph(List<string> fails, ModelBuilder builder, PackSet packs,
        Ms2.Formats.Model.ModelData md, int gender, List<EquipItem> start, int id)
    {
        var v = builder.Build(md, "HornCap");
        AddChild(v);
        var equip = new EquipApplier(packs, builder);
        var skel = v.GetNode<Skeleton3D>("Model/" + ModelBuilder.SkeletonName);
        // a new uid each time: the slot is rebuilt (Reapply keys a slot by id, uid and colour)
        int uid = 9100;
        EquipItem Horn(float w) { var a = new float[13]; a[12] = w; return new EquipItem { Id = id, Uid = uid++, Slot = EquipSlot.CP, Appearance = a }; }
        var drawn = new Dictionary<float, (Mesh Mesh, Vector3[] Verts)>();
        bool first = true;
        foreach (float w in new[] { 0f, 0.6f, 1.3f, 0.6f })
        {
            long bytes = GC.GetAllocatedBytesForCurrentThread(), t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            if (first) equip.Apply(v, md, gender, start.Append(Horn(w)));
            else equip.Reapply(v, start.Append(Horn(w)));
            if (!first) GD.Print($"cap place horn {id} equip m_f58 {w}: {System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0.00} ms, {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024.0:0.0} KB");
            first = false;
            await Settle();
            var mi = Meshes(skel, id).FirstOrDefault(m => m.HasMeta("mesh") && (string)m.GetMeta("mesh") == "Editable Mesh");
            if (mi?.Mesh is not ArrayMesh am) { fails.Add($"horn {id}: no \"Editable Mesh\" drawn at m_f58 {w}"); v.Free(); return; }
            var verts = Enumerable.Range(0, am.GetSurfaceCount()).SelectMany(si => am.SurfaceGetArrays(si)[(int)Mesh.ArrayType.Vertex].AsVector3Array()).ToArray();
            if (drawn.TryGetValue(w, out var was))
            {
                if (was.Mesh != am && !was.Verts.SequenceEqual(verts)) fails.Add($"horn {id}: m_f58 {w} worn again draws other vertices");
                continue;
            }
            drawn[w] = (am, verts);
        }
        var (zero, mid, high) = (drawn[0f].Verts, drawn[0.6f].Verts, drawn[1.3f].Verts);
        float moved = 0, off = 0;
        for (int i = 0; i < zero.Length && i < mid.Length && i < high.Length; i++)
        {
            var d = mid[i] - zero[i];
            moved = Math.Max(moved, d.Length());
            off = Math.Max(off, (high[i] - zero[i] - d * (1.3f / 0.6f)).Length());
        }
        GD.Print($"cap place horn {id}: {zero.Length} vertices, m_f58 0 -> 0.6 moves up to {moved:0.####}, 1.3 off the line by {off:0.######}");
        if (moved < 0.01f) fails.Add($"horn {id}: the \"Editable Mesh\" draws the same at m_f58 0 and 0.6 (moved {moved})");
        if (off > 1e-3f) fails.Add($"horn {id}: m_f58 1.3 is {off} off target 0 + 1.3 * the targets");
        await CheckHornEditedInPlace(fails, equip, v, skel, start, id, uid);
        v.Free();
    }

    /// <summary>
    /// CSceneStateGame::OnItemUpdate (scenestategame.cpp:3214-3235): the worn cap's values change in place (same id and uid,
    /// the models kept) and CEquipItem::FUN_1411dd1c0 (equipitem.cpp:483-495) runs FUN_1411dd090 (equipitem.cpp:455-460),
    /// which runs the cap placement CEquipment::FUN_1411e5c10 again: the m_f58 morph (equipment.cpp:2829-2834) and the
    /// Appearance[6..11] pos/rot delta (:2824-2836) edited this way draw as the same values worn fresh do.
    /// </summary>
    async System.Threading.Tasks.Task CheckHornEditedInPlace(List<string> fails, EquipApplier equip, Node3D v, Skeleton3D skel,
        List<EquipItem> start, int id, int uid)
    {
        EquipItem At(int u, float w, float z) { var a = new float[13]; a[8] = z; a[12] = w; return new EquipItem { Id = id, Uid = u, Slot = EquipSlot.CP, Appearance = a }; }
        Vector3[] Editable()
        {
            var mi = Meshes(skel, id).FirstOrDefault(m => m.HasMeta("mesh") && (string)m.GetMeta("mesh") == "Editable Mesh");
            return mi?.Mesh is ArrayMesh am
                ? Enumerable.Range(0, am.GetSurfaceCount()).SelectMany(si => am.SurfaceGetArrays(si)[(int)Mesh.ArrayType.Vertex].AsVector3Array()).ToArray()
                : null;
        }
        int kept = uid++;
        equip.Reapply(v, start.Append(At(kept, 0f, 0f)));
        await Settle();
        var before = Bounds(skel, Meshes(skel, id));
        equip.Reapply(v, start.Append(At(kept, 1.3f, 4f)));
        if (equip.SlotsRebuilt != 0) fails.Add($"horn {id}: the in-place edit rebuilt {equip.SlotsRebuilt} slots");
        await Settle();
        var (edited, editedBox) = (Editable(), Bounds(skel, Meshes(skel, id)));
        equip.Reapply(v, start.Append(At(uid, 1.3f, 4f)));
        await Settle();
        var (fresh, freshBox) = (Editable(), Bounds(skel, Meshes(skel, id)));
        if (edited == null || fresh == null || before == null || editedBox == null || freshBox == null)
        {
            fails.Add($"horn {id}: no \"Editable Mesh\" drawn for the in-place edit");
            return;
        }
        float vert = edited.Length != fresh.Length ? float.MaxValue : edited.Zip(fresh, (a, b) => (a - b).Length()).DefaultIfEmpty().Max();
        float box = Math.Max((editedBox.Value.Position - freshBox.Value.Position).Length(), (editedBox.Value.End - freshBox.Value.End).Length());
        float moved = (freshBox.Value.GetCenter() - before.Value.GetCenter()).Length();
        GD.Print($"cap place horn {id} edited in place: vertices off the fresh ones by {vert:0.######}, bounds by {box:0.####} (a fresh one moved {moved:0.####})");
        if (vert > 1e-4f) fails.Add($"horn {id}: m_f58 edited in place draws other vertices than worn fresh (off by {vert})");
        if (moved < 0.01f) fails.Add($"horn {id}: Appearance[8] 4 worn fresh does not move the cap (moved {moved})");
        if (box > 1e-3f) fails.Add($"horn {id}: the pos edited in place sits {box} off where it sits worn fresh");
    }

    async System.Threading.Tasks.Task CheckTwentyReapplies(List<string> fails, ModelBuilder builder, PackSet packs,
        Ms2.Formats.Model.ModelData md, int gender, List<EquipItem> start, EquipItem cap, string label)
    {
        var v = builder.Build(md, "ReapplyCap");
        AddChild(v);
        var equip = new EquipApplier(packs, builder);
        var withoutShoes = start.Where(i => i.Slot != EquipSlot.SH).Append(cap).ToList();
        var withShoes = start.Append(cap).ToList();
        equip.Apply(v, md, gender, withShoes);
        await Settle();
        var skel = v.GetNode<Skeleton3D>("Model/" + ModelBuilder.SkeletonName);
        var initial = Bounds(skel, Meshes(skel, cap.Id));
        if (initial == null) { fails.Add($"{label}: no cap vertices after Apply"); v.Free(); return; }
        for (int i = 0; i < 20; i++)
            equip.Reapply(v, (i & 1) == 0 ? withoutShoes : withShoes);
        await Settle();
        var after = Bounds(skel, Meshes(skel, cap.Id));
        if (after == null) { fails.Add($"{label}: no cap vertices after 20 Reapplies"); v.Free(); return; }
        float centerDrift = initial.Value.GetCenter().DistanceTo(after.Value.GetCenter());
        float sizeDrift = initial.Value.Size.DistanceTo(after.Value.Size);
        GD.Print($"cap place 20x reapply ({label}): init={initial.Value.GetCenter()} size={initial.Value.Size} after={after.Value.GetCenter()} size={after.Value.Size} drift=({centerDrift:F5}, {sizeDrift:F5})");
        if (centerDrift > 1e-3f || sizeDrift > 1e-3f)
            fails.Add($"{label}: drifted after 20 unrelated Reapplies: init center {initial.Value.GetCenter()} size {initial.Value.Size}, after center {after.Value.GetCenter()} size {after.Value.Size}");
        v.Free();
    }

    /// <summary>The crown's centre when it sits on the hair <paramref name="hairId"/>, else a failure.</summary>
    static Vector3? OnHair(List<string> fails, Skeleton3D skel, int hairId, string what)
    {
        var crown = Bounds(skel, Meshes(skel, Crown));
        var hairBox = Bounds(skel, Meshes(skel, hairId));
        if (crown == null) { fails.Add($"{what}: no crown vertices under the skeleton"); return null; }
        if (hairBox == null) { fails.Add($"{what}: no hair {hairId} vertices under the skeleton"); return null; }
        var c = crown.Value.GetCenter();
        var grown = hairBox.Value.Grow(crown.Value.Size.Length() / 2);
        int head = skel.FindBone("Bip01 Head");
        var headAt = head >= 0 ? skel.GetBoneGlobalPose(head).Origin : Vector3.Zero;
        GD.Print($"cap place {what}: crown centre {c} size {crown.Value.Size}, hair {hairId} {hairBox.Value.Position}..{hairBox.Value.End}, head {headAt}");
        if (!grown.HasPoint(c)) fails.Add($"{what}: the crown centre {c} is off the hair {hairId} ({hairBox.Value.Position}..{hairBox.Value.End})");
        // the head bone's +x runs up the head (Biped); the cap point is above the bone
        if (head >= 0)
        {
            var up = skel.GetBoneGlobalPose(head).Basis.Orthonormalized() * Vector3.Right;
            if ((c - headAt).Dot(up) <= 0) fails.Add($"{what}: the crown centre {c} is not above the head bone {headAt}");
        }
        return c;
    }

    static List<MeshInstance3D> Meshes(Skeleton3D skel, int id) =>
        skel.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>()
            .Where(m => !m.IsQueuedForDeletion() && m.Visible && Under(m, skel, $"eq{id}_")).ToList();

    internal static bool Under(Node n, Node top, string prefix)
    {
        for (; n != null && n != top; n = n.GetParent())
            if (n.Name.ToString().StartsWith(prefix, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>The bounds of the meshes' drawn vertices in the skeleton's space.</summary>
    internal static Aabb? Bounds(Skeleton3D skel, List<MeshInstance3D> meshes)
    {
        Aabb? box = null;
        var toSkel = skel.GlobalTransform.AffineInverse();
        foreach (var mi in meshes)
        {
            if (mi.Mesh is not ArrayMesh am) continue;
            var s = mi.Skin != null ? mi.GetNodeOrNull<Skeleton3D>(mi.Skeleton) : null;
            for (int si = 0; si < am.GetSurfaceCount(); si++)
            {
                var arr = am.SurfaceGetArrays(si);
                var verts = arr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                int[] bones = s != null ? arr[(int)Mesh.ArrayType.Bones].AsInt32Array() : null;
                float[] weights = s != null ? arr[(int)Mesh.ArrayType.Weights].AsFloat32Array() : null;
                Transform3D[] binds = null;
                if (s != null)
                {
                    binds = new Transform3D[mi.Skin.GetBindCount()];
                    var sk = toSkel * s.GlobalTransform;
                    for (int j = 0; j < binds.Length; j++)
                    {
                        int b = mi.Skin.GetBindBone(j);
                        if (b < 0) b = s.FindBone(mi.Skin.GetBindName(j));
                        binds[j] = sk * (b >= 0 ? s.GetBoneGlobalPose(b) : Transform3D.Identity) * mi.Skin.GetBindPose(j);
                    }
                }
                var rigid = toSkel * mi.GlobalTransform;
                int per = bones != null && verts.Length > 0 ? bones.Length / verts.Length : 0;
                for (int i = 0; i < verts.Length; i++)
                {
                    Vector3 p;
                    if (binds != null && per > 0)
                    {
                        p = Vector3.Zero;
                        for (int k = 0; k < per; k++)
                        {
                            float w = weights[i * per + k];
                            int j = bones[i * per + k];
                            if (w != 0 && j >= 0 && j < binds.Length) p += binds[j] * verts[i] * w;
                        }
                    }
                    else p = rigid * verts[i];
                    box = box is { } bx ? bx.Expand(p) : new Aabb(p, Vector3.Zero);
                }
            }
        }
        return box;
    }

    async System.Threading.Tasks.Task Settle()
    {
        for (int i = 0; i < 3; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
}
