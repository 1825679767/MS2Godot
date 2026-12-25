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
/// - an npc removed while it waits gets no body and leaves nothing behind; its row's prep (started by its arrival, no other npc
///   waiting for it) is let go, so no row is left counted in ModelsQueued, while one another npc still waits for stays;
/// - an npc that dies while it waits (a removal as dead) shows its dead effect once, in its body's frame, on the body: never on
///   the hidden stand-in;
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
    long since;
    int frames, reads0, decodes0, deferred0, arrived0;
    readonly List<int> waiting = new();
    readonly HashSet<int> posed = new();
    int rested, skeletons;
    const int Gone = 99, Ready = 98, Changed = 97, Lone = 96, Dying = 95;
    int Asked, changedReads, dropped0, dyingFrame = -1;
    string changedKfm;
    NpcRow loneRow, dyingRow;
    readonly List<(int Frame, bool Pending)> deathShows = new();

    public override void _Ready()
    {
        covered = NpcLayer.Covered;
        NpcLayer.Covered = () => false;     // in play, after the loading screen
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
        deferred0 = NpcLayer.BodiesDeferred; arrived0 = NpcLayer.BodiesArrived; dropped0 = NpcLayer.ArrivalPrepsDropped;
        // a row of its own for the npc that dies while it waits (one with a dead effect, of a model the rows above use when one
        // does) and for the one removed alone while it waits
        var kfms = ids.Select(id => table.Find(id).Kfm).ToHashSet(StringComparer.OrdinalIgnoreCase);
        dyingRow = table.Rows.Where(r => !ids.Contains(r.Id) && !string.IsNullOrEmpty(r.Kfm) && !string.IsNullOrEmpty(r.DeadEffect))
            .OrderBy(r => kfms.Contains(r.Kfm) ? 0 : 1).ThenBy(r => r.Id).FirstOrDefault();
        loneRow = table.Rows.Where(r => !ids.Contains(r.Id) && r != dyingRow && !string.IsNullOrEmpty(r.Kfm))
            .OrderBy(r => kfms.Contains(r.Kfm) ? 0 : 1).ThenBy(r => r.Id).FirstOrDefault();
        if (dyingRow == null || loneRow == null) { fails.Add("no row of its own with a dead effect, or none for the lone npc"); Finish(); return; }
        layer.EffectPlayed = (npcId, fx) => { if (npcId == dyingRow.Id && fx == dyingRow.DeadEffect) deathShows.Add((frames, layer.BodyPending(Dying))); };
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
            // the only npc of its row leaves while it waits: its prep goes with it
            Add(Lone, loneRow.Id);
            Check(layer.BodyPending(Lone), $"npc {Lone} (row {loneRow.Id}) has its body in the add's frame");
            layer.Remove(Lone, false);
            Check(NpcLayer.ArrivalPrepsDropped == dropped0 + 1, $"{NpcLayer.ArrivalPrepsDropped - dropped0} preps let go by the removals, want 1 (the lone npc's, not the one another npc waits for)");
            // an npc dies while it waits (the server removes it as dead): nothing shows on the hidden stand-in
            Add(Dying, dyingRow.Id);
            Check(layer.BodyPending(Dying), $"npc {Dying} (row {dyingRow.Id}) has its body in the add's frame");
            layer.Remove(Dying, true);
            Check(deathShows.Count == 0, $"the dead effect {dyingRow.DeadEffect} played on the hidden stand-in of a pending npc");
        }
        catch (Exception e) { fails.Add($"{e.InnerException ?? e}"); Finish(); return; }
        since = Stopwatch.GetTimestamp();
    }

    void CheckPosed(int o, Node3D body)
    {
        if (body.FindChildren("*", "Skeleton3D", true, false).FirstOrDefault() is not Skeleton3D sk) return;
        skeletons++;
        // a body the engine poses gives its bones to the skeleton only when they are asked for; without a sequence they stay at rest
        BakedPlayer.Pose(sk);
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
            if (dyingFrame < 0 && !layer.BodyPending(Dying)) dyingFrame = frames;
            bool all = waiting.All(o => layer.ModelOf(o) is { Placeholder: false }) && dyingFrame >= 0;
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
            Check(layer.ModelsQueued == 0, $"{layer.ModelsQueued} rows left counted in ModelsQueued after every body came (a removed npc's prep held)");
            Check(layer.ModelOf(Dying) is { Placeholder: false, Body: not null }, $"the npc that died while it waited (row {dyingRow.Id}, {dyingRow.Kfm}) has no body");
            Check(deathShows.Count == 1, $"the dead effect {dyingRow.DeadEffect} played {deathShows.Count} times, want once");
            Check(deathShows.All(d => !d.Pending && d.Frame == dyingFrame), $"the dead effect played at frames {string.Join(", ", deathShows.Select(d => $"{d.Frame}{(d.Pending ? " (pending)" : "")}"))}, want the body's frame {dyingFrame}");
            int deferred = NpcLayer.BodiesDeferred - deferred0, arrived = NpcLayer.BodiesArrived - arrived0;
            GD.Print($"npc arrival body: lone row {loneRow.Id}, dying row {dyingRow.Id} ({dyingRow.DeadEffect}, body after {dyingFrame} frames); {deferred} bodies waited, {arrived} built after {frames} frames (longest wait {NpcLayer.BodyWaitMaxFrames} frames, {NpcLayer.BodyWaitMaxMs:0} ms), {posed.Count - rested} posed at once, "
                + $"main-thread model reads {NpcLayer.MainThreadModelReads - reads0}, main-thread decodes {NpcLayer.SpawnDecodes - decodes0}");
            Check(deferred == waiting.Count + 3, $"{deferred} bodies waited, want {waiting.Count + 3}");
            Check(arrived == waiting.Count + 1, $"{arrived} bodies built, want {waiting.Count + 1} (none for the removed npcs)");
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
        if (covered != null) NpcLayer.Covered = covered;
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "npc arrival body: ok" : $"npc arrival body: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
