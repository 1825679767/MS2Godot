using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;
using V3 = System.Numerics.Vector3;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/npc_arrival_body.tscn) that an npc arriving in play whose row no prep had (a summon, a
/// script's spawn: not in the field's list) reads and decodes its model on worker threads, not in the packet's frame
/// (NpcLayer.ArrivalPrep, ArrivedBodies):
/// - the add reads no model and decodes no texture on the main thread; the npc waits hidden (root, so name tag and shadow)
///   with an empty stand-in body;
/// - a second npc of the same row arriving while the first waits takes the same prep;
/// - within a few frames each gets its body (a "Model" node), is shown, and no model was read on the main thread;
/// - the body holds its sequence's pose in the frame it comes (never drawn in the rest pose);
/// - a sequence asked while the body was pending plays when it comes;
/// - an npc of a row whose model is here by then builds in its add, posed in that frame too;
/// - an npc removed while it waits gets no body and leaves nothing behind;
/// - a model change (NpcNotice mode 2) asked while the body waits gives the body that comes that kfm, not the row's (with
///   two rows of different kfms).
/// MS2_ARRIVAL_NPC (comma list, default 23000101,21000001: a heavy boss and a field mob) names the rows; rows the data
/// lacks are skipped. Quits with 0 when all hold, else 1.
/// </summary>
public partial class NpcArrivalBodyCheck : Node3D
{
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    NpcLayer layer;
    List<int> ids;
    Func<bool> covered;
    bool baked;
    long since;
    int frames, reads0, decodes0, deferred0, arrived0;
    readonly List<int> waiting = new();
    readonly HashSet<int> posed = new();
    int rested, skeletons;
    const int Gone = 99, Ready = 98, Changed = 97;
    int Asked, changedReads;
    string changedKfm;

    public override void _Ready()
    {
        covered = NpcBakes.Covered;
        NpcBakes.Covered = () => false;     // in play, after the loading screen
        baked = Settings.BakedNpcAnimation;
        Settings.BakedNpcAnimation = false;
        NifCache.Clear();
        var packs = PackSet.Shared(Settings.DataDir);
        var table = new NpcTable(packs);
        ids = (System.Environment.GetEnvironmentVariable("MS2_ARRIVAL_NPC") ?? "23000101,21000001")
            .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)
            .Where(id => table.Find(id) is { } r && !string.IsNullOrEmpty(r.Kfm)).ToList();
        if (ids.Count == 0) { fails.Add("none of the rows in this data"); Finish(); return; }
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var gate = new World.OffscreenAnimation();
        AddChild(gate);
        layer = new NpcLayer(packs, builder, table, this) { GateOf = () => gate, BodiesOnWorkers = () => true };
        reads0 = NpcLayer.MainThreadModelReads; decodes0 = NpcLayer.SpawnDecodes;
        deferred0 = NpcLayer.BodiesDeferred; arrived0 = NpcLayer.BodiesArrived;
        try
        {
            int obj = 1;
            long t0 = Stopwatch.GetTimestamp();
            foreach (int id in ids)
            {
                Add(obj, id); waiting.Add(obj++);
                Add(obj, id); waiting.Add(obj++);   // the same row while the first waits
            }
            Asked = waiting[^2];
            Add(Gone, ids[0]);
            // a model change while the body waits: the first row's npc takes the last row's kfm
            changedKfm = table.Find(ids[^1]).Kfm;
            if (ids.Count > 1 && !string.Equals(changedKfm, table.Find(ids[0]).Kfm, StringComparison.OrdinalIgnoreCase))
            {
                Add(Changed, ids[0]); waiting.Add(Changed);
                changedReads = 1;   // the changed kfm's model, read in its body's frame as a change on a shown body reads it
            }
            else changedKfm = null;
            double addMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            GD.Print($"npc arrival body: {waiting.Count + 1} npcs of {ids.Count} rows added in {addMs:0.0} ms");
            Check(NpcLayer.MainThreadModelReads == reads0, $"the adds read {NpcLayer.MainThreadModelReads - reads0} models on the main thread");
            Check(NpcLayer.SpawnDecodes == decodes0, $"the adds decoded {NpcLayer.SpawnDecodes - decodes0} textures on the main thread");
            foreach (int o in waiting.Append(Gone))
            {
                var m = layer.ModelOf(o);
                Check(m is { Placeholder: true }, $"npc {o} has its body in the add's frame");
                Check(m?.Body?.GetParent() is Node3D { Visible: false }, $"npc {o} is shown before its body");
            }
            // a play asked while the body is pending (not the idle a body starts on): the last row's first npc
            layer.PlaySequence(Asked, "Walk_A");
            if (changedKfm != null)
            {
                Check(layer.ChangeModel(Changed, changedKfm), "the model change found no npc");
                Check(layer.ModelOf(Changed) is { Placeholder: true }, "the model change while pending built a body in its frame");
            }
            layer.Remove(Gone, false);
        }
        catch (Exception e) { fails.Add($"{e.InnerException ?? e}"); Finish(); return; }
        since = Stopwatch.GetTimestamp();
    }

    void CheckPosed(int o, Node3D body)
    {
        if (body.FindChildren("*", "Skeleton3D", true, false).FirstOrDefault() is not Skeleton3D sk) return;
        skeletons++;
        int moved = 0;
        for (int k = 0; k < sk.GetBoneCount(); k++) if (!sk.GetBonePose(k).IsEqualApprox(sk.GetBoneRest(k))) moved++;
        if (moved == 0) { rested++; fails.Add($"npc {o} is shown in its rest pose ({sk.GetBoneCount()} bones)"); }
    }

    void Add(int obj, int npcId)
    {
        var n = new FieldAddNpc { ObjectId = obj, NpcId = npcId, Position = new V3(obj * 300, 0, 0) };
        n.Stats[0] = (1000, 0); n.Stats[1] = (1000, 0); n.Stats[2] = (1000, 0);
        layer.Add(new NpcAddedEvent(0, n));
    }

    public override void _Process(double delta)
    {
        if (layer == null) return;
        frames++;
        try
        {
            layer.Process((float)delta);
            // the frame a body comes, before its player's own first process: it must already hold its sequence's pose
            foreach (int o in waiting)
                if (!posed.Contains(o) && layer.ModelOf(o) is { Placeholder: false, Body: { } b })
                {
                    posed.Add(o);
                    CheckPosed(o, b);
                }
            bool all = waiting.All(o => layer.ModelOf(o) is { Placeholder: false });
            if (!all && Stopwatch.GetElapsedTime(since).TotalSeconds < 120) return;
            foreach (int o in waiting)
            {
                var m = layer.ModelOf(o);
                Check(m is { Placeholder: false }, $"npc {o} has no body after {frames} frames");
                if (m is not { Placeholder: false, Body: { } body }) continue;
                Check(body.GetNodeOrNull("Model") != null, $"npc {o}'s body has no Model node");
                Check(body.GetParent() is Node3D { Visible: true }, $"npc {o} is still hidden with its body");
                Check(body.GetParent()?.GetNodeOrNull("Pending") == null, $"npc {o} kept its stand-in");
            }
            // a row whose model is here now builds in the add, as before, and is posed in that frame too
            Add(Ready, ids[^1]);
            Check(layer.ModelOf(Ready) is { Placeholder: false }, "an npc of a row with its model waited for workers");
            if (layer.ModelOf(Ready) is { Placeholder: false, Body: { } rb }) { posed.Add(Ready); CheckPosed(Ready, rb); }
            Check(skeletons > 0, "no body had a skeleton to check the pose of");
            Check(layer.ModelOf(Gone) == null, "the npc removed while it waited is still there");
            string playing = layer.Motion(Asked).Sequence;
            Check(playing == "Walk_A", $"the play asked while pending did not play (playing {playing ?? "nothing"})");
            if (changedKfm != null)
            {
                string want = layer.ModelOf(waiting[^2])?.Folder, got = layer.ModelOf(Changed)?.Folder;
                Check(layer.ModelOf(Changed)?.Kfm == changedKfm, $"the changed npc's kfm is {layer.ModelOf(Changed)?.Kfm}, want {changedKfm}");
                Check(want != null && got == want, $"the model change asked while pending was lost: the body is of {got}, want {want}");
            }
            int deferred = NpcLayer.BodiesDeferred - deferred0, arrived = NpcLayer.BodiesArrived - arrived0;
            GD.Print($"npc arrival body: {deferred} bodies waited, {arrived} built after {frames} frames (longest wait {NpcLayer.BodyWaitMaxFrames} frames, {NpcLayer.BodyWaitMaxMs:0} ms), {posed.Count - rested} posed at once, "
                + $"main-thread model reads {NpcLayer.MainThreadModelReads - reads0}, main-thread decodes {NpcLayer.SpawnDecodes - decodes0}");
            Check(deferred == waiting.Count + 1, $"{deferred} bodies waited, want {waiting.Count + 1}");
            Check(arrived == waiting.Count, $"{arrived} bodies built, want {waiting.Count} (none for the removed npc)");
            Check(NpcLayer.MainThreadModelReads == reads0 + changedReads, $"{NpcLayer.MainThreadModelReads - reads0} models read on the main thread, want {changedReads}");
            Check(NpcLayer.SpawnDecodes == decodes0, $"{NpcLayer.SpawnDecodes - decodes0} textures decoded on the main thread by the builds");
        }
        catch (Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        Finish();
    }

    void Finish()
    {
        SetProcess(false);
        try { layer?.DropModelPrep(); NifCache.Clear(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        if (covered != null) NpcBakes.Covered = covered;
        Settings.BakedNpcAnimation = baked;
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "npc arrival body: ok" : $"npc arrival body: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
