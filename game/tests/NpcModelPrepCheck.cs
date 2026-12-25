using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/npc_model_prep.tscn) of the npc layer's model prep (NpcLayer.PrepareModels): a field's
/// npcs have their model read and their textures decoded by workers, and their body built under the loading screen, so
/// that a spawn in play reads no model file and decodes no texture on the main thread.
/// - without the prep (the shape before it) a first spawn reads its model and decodes its textures on the main thread;
/// - a listed row spawned before its turn takes its prep (waits for its worker) and decodes nothing on the main thread,
///   and its clips are made under the loading screen (its attack in play makes none);
/// - under the loading screen the listed rows are built, a covered frame's steps within the budget plus one step;
/// - after that a spawn of each reads no model and decodes nothing, and has the body a spawn without the prep has (its
///   meshes and bones);
/// - a row no prep had (spawned in play) has its clips read by a worker from the spawn on: once that is done, a sequence
///   it had not played yet reads no clip on the main thread;
/// - out of the loading screen no body is built ahead, the workers still run through every listed row (more than run
///   ahead at once), and a field left drops the rest.
/// MS2_MODELPREP_NPC (comma list, default 23000101,23000400,24000409,21420102: the two heavy bosses, a field mob and the
/// many-mesh boss) names the rows; the first is the row without the prep, the second the row spawned before its turn, the
/// rest the prepped ones; rows the data lacks are skipped. Quits with 0 when all hold, else 1.
/// </summary>
public partial class NpcModelPrepCheck : Node3D
{
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    PackSet packs;
    NpcTable table;
    NpcLayer plain, layer;
    List<int> ids;
    int phase, frames, obj, builtAtPlay, takenObj, plainObj;
    string plainAttack;
    List<int> playIds;
    long playSince;
    System.Func<bool> covered;
    bool cover = true;

    public override void _Ready()
    {
        covered = NpcLayer.Covered;
        NpcLayer.Covered = () => cover;
        packs = PackSet.Shared(Settings.DataDir);
        table = new NpcTable(packs);
        ids = (System.Environment.GetEnvironmentVariable("MS2_MODELPREP_NPC") ?? "21420102,24000409,23000101,23000400")
            .Split(',', System.StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)
            .Where(id => table.Find(id) is { } r && !string.IsNullOrEmpty(r.Kfm)).ToList();
        if (ids.Count < 3) { fails.Add($"{ids.Count} of the rows in this data, 3 needed"); Finish(); return; }
        var gate = new OffscreenAnimation();
        AddChild(gate);
        plain = new NpcLayer(packs, new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs), table, this) { GateOf = () => gate };
        layer = new NpcLayer(packs, new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs), table, this) { GateOf = () => gate };

        // without the prep: the spawn reads its model and decodes its textures on the main thread. Its worker clip read is
        // held until the first attack has played, so that attack comes before the read is done (an early cast still plays,
        // reading its clip in its frame) whatever the spawn's length
        NpcLayer.SpawnClipHold.Reset();
        var (ms, reads, decodes, _) = Spawn(plain, ids[0]);
        GD.Print($"npc model prep: without the prep npc {ids[0]} spawned in {ms:0.0} ms, {reads} model reads and {decodes} texture decodes on the main thread");
        Check(reads >= 2 && decodes > 0, $"npc {ids[0]} without the prep: {reads} model and clip reads, {decodes} decodes (the model, its idle clip and some decodes expected)");
        int clips0 = NpcLayer.MainThreadClipReads;
        string attack = Attack(plain, obj);
        Check(attack == null || NpcLayer.MainThreadClipReads > clips0, $"npc {ids[0]} without the prep: {attack} played with no clip read");
        plainObj = obj; plainAttack = attack;
        NpcLayer.SpawnClipHold.Set();

        layer.PrepareModels(ids.Skip(1));
        Check(layer.ModelsQueued == ids.Count - 1, $"{layer.ModelsQueued} models queued of {ids.Count - 1}");
        // a listed row spawned before its turn takes its prep
        int taken0 = NpcLayer.PrepTakenBySpawn;
        (ms, reads, decodes, _) = Spawn(layer, ids[1]);
        GD.Print($"npc model prep: npc {ids[1]} spawned before its turn in {ms:0.0} ms (its workers waited for), {reads} model reads and {decodes} texture decodes on the main thread");
        Check(NpcLayer.PrepTakenBySpawn == taken0 + 1, "the spawn before its turn did not take its prep");
        Check(reads == 0 && decodes == 0, $"npc {ids[1]} before its turn: {reads} model reads, {decodes} decodes on the main thread");
        takenObj = obj;
        AddChild(new Step { Run = Frame });
    }

    (double Ms, int Reads, int Decodes, Node3D Body) Spawn(NpcLayer l, int id)
    {
        int reads0 = NpcLayer.MainThreadModelReads + NpcLayer.MainThreadClipReads, decodes0 = NpcLayer.SpawnDecodes;
        long t0 = Stopwatch.GetTimestamp();
        l.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = ++obj, NpcId = id }));
        double ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        var body = l.ModelOf(obj) is { Placeholder: false, Body: { } b } ? b : null;
        Check(body != null, $"npc {id}: the spawn has no body of the row's model");
        return (ms, NpcLayer.MainThreadModelReads + NpcLayer.MainThreadClipReads - reads0, NpcLayer.SpawnDecodes - decodes0, body);
    }

    void Frame(double dt)
    {
        frames++;
        if (phase == 0 && frames > 5000) { fails.Add($"timed out in phase {phase}"); Finish(); return; }
        long t0 = Stopwatch.GetTimestamp();
        int built0 = NpcLayer.PrepBuilt;
        layer.Process((float)dt);
        double ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        if (phase == 0)
        {
            // under the loading screen: the frame's steps stay within the budget, one step (a body or a clip) over it at most.
            // The span measured is the prep's own (PrepFrameMs): the layer's frame around it (the workers' hand-over, the
            // rest of the layer) has no budget and runs longer on a loaded machine, which is not the prep going over
            if (NpcLayer.PrepBuilt - built0 > 1 && NpcLayer.PrepFrameMs > NpcLayer.PrepCoveredMs + System.Math.Max(NpcLayer.PrepMaxStepMs, NpcLayer.PrepClipMaxMs))
                fails.Add($"a covered frame built {NpcLayer.PrepBuilt - built0} bodies in {NpcLayer.PrepFrameMs:0.0} ms ({ms:0.0} ms with the layer's frame)");
            if (layer.ModelsQueued > 0 || layer.ClipsQueued > 0) return;
            GD.Print($"npc model prep: {NpcLayer.PrepBuilt} bodies built and {NpcLayer.PrepClipsMade} clips made under the loading screen in {NpcLayer.PrepMs:0.0} ms (longest body {NpcLayer.PrepMaxStepMs:0.0} ms, clip {NpcLayer.PrepClipMaxMs:0.0} ms) over {frames} frames; workers read {NpcLayer.PrepReadOff} models with {NpcLayer.PrepClipsRead} clips and decoded {NpcLayer.PrepDecodedOff} textures; managed heap {System.GC.GetTotalMemory(false) / 1048576.0:0} MB");
            Check(NpcLayer.PrepBuilt == ids.Count - 2, $"{NpcLayer.PrepBuilt} bodies built under the loading screen, {ids.Count - 2} expected");
            cover = false;
            // the row a spawn took under the loading screen had its clips made there: its attack in play makes none
            int made0 = NpcLayer.ClipsMade;
            string taken = Attack(layer, takenObj);
            Check(taken == null || NpcLayer.ClipsMade == made0, $"npc {ids[1]} taken by a spawn: {taken} made {NpcLayer.ClipsMade - made0} clips in play");
            foreach (int id in ids.Skip(2))
            {
                var (sms, reads, decodes, body) = Spawn(layer, id);
                GD.Print($"npc model prep: npc {id} spawned in play in {sms:0.0} ms, {reads} model reads and {decodes} texture decodes on the main thread");
                Check(reads == 0 && decodes == 0, $"npc {id} in play: {reads} model and clip reads, {decodes} decodes on the main thread");
                int at = obj, clips0 = NpcLayer.MainThreadClipReads, made1 = NpcLayer.ClipsMade;
                string attack = Attack(layer, at);
                Check(NpcLayer.MainThreadClipReads == clips0, $"npc {id} in play: {attack} read its clip on the main thread");
                Check(NpcLayer.ClipsMade == made1, $"npc {id} in play: {attack} made {NpcLayer.ClipsMade - made1} clips");
                // the same body a spawn without the prep has
                var (_, _, _, other) = Spawn(plain, id);
                if (attack != null) plain.PlaySequence(obj, attack);
                if (body != null && other != null)
                {
                    Check(Count<MeshInstance3D>(body) == Count<MeshInstance3D>(other), $"npc {id}: {Count<MeshInstance3D>(body)} meshes, {Count<MeshInstance3D>(other)} without the prep");
                    Check(Bones(body) == Bones(other), $"npc {id}: {Bones(body)} bones, {Bones(other)} without the prep");
                    // the same clips: the idle and the attack played, with their length and loop mode
                    foreach (var name in new[] { "Idle_A", attack })
                        if (name != null && Clip(layer, at, name) is var (len, loop) && Clip(plain, obj, name) is var (len2, loop2)
                            && (System.Math.Abs(len - len2) > 1e-4f || loop != loop2))
                            fails.Add($"npc {id} {name}: {len:0.000} s {loop}, {len2:0.000} s {loop2} without the prep");
                }
            }
            // out of the loading screen (a field whose loading screen let go with rows left): no body built ahead, and the
            // workers of every listed row get done, more rows than run ahead at once too, so that a spawn of any of them
            // waits for no worker
            var kfms = ids.Select(id => table.Find(id).Kfm).ToHashSet(System.StringComparer.OrdinalIgnoreCase);
            playIds = new[] { ids[0] }.Concat(table.Rows.Where(r => !string.IsNullOrEmpty(r.Kfm)).OrderBy(r => r.Id)
                .Where(r => kfms.Add(r.Kfm)).Take(6).Select(r => r.Id)).ToList();
            layer.PrepareModels(playIds);
            builtAtPlay = NpcLayer.PrepBuilt;
            playSince = Stopwatch.GetTimestamp();
            phase = 1; frames = 0;
            return;
        }
        if (frames < 30) return;
        // (its own model's read: the plain spawns of the prepped rows above started reads of their own)
        if ((layer.ModelsReady < layer.ModelsQueued || !plain.WorkerClipsDone(plainObj)) && Stopwatch.GetElapsedTime(playSince).TotalSeconds < 20) return;
        // the row without the prep: its spawn's worker read its clips meanwhile, so its next attack reads none in its frame
        Check(NpcLayer.SpawnClipReadsDone > 0 && plain.WorkerClipsDone(plainObj), $"npc {ids[0]} without the prep: its spawn's clip read not done after {frames} frames");
        int clipReads0 = NpcLayer.MainThreadClipReads;
        string next = Attack(plain, plainObj, plainAttack);
        GD.Print($"npc model prep: npc {ids[0]} without the prep played {next ?? "no second attack"} after its spawn's worker clip read, {NpcLayer.MainThreadClipReads - clipReads0} clip reads on the main thread");
        Check(NpcLayer.MainThreadClipReads == clipReads0, $"npc {ids[0]} without the prep: {next} read its clip on the main thread after the spawn's worker read");
        GD.Print($"npc model prep: in play the workers of {layer.ModelsReady} of {layer.ModelsQueued} listed rows done after {frames} frames");
        Check(NpcLayer.PrepBuilt == builtAtPlay && layer.ModelsQueued == playIds.Count, $"out of the loading screen {NpcLayer.PrepBuilt - builtAtPlay} bodies built ahead, {layer.ModelsQueued} queued of {playIds.Count}");
        Check(layer.ModelsReady == playIds.Count, $"out of the loading screen the workers of {layer.ModelsReady} of {playIds.Count} listed rows done (the rest never started)");
        layer.DropModelPrep();
        Check(layer.ModelsQueued == 0, "the field left keeps its queue");
        Finish();
    }

    /// <summary>Plays the first Attack_ sequence of the npc other than <paramref name="skip"/> (null when it has none).</summary>
    static string Attack(NpcLayer l, int at, string skip = null)
    {
        string found = null;
        l.SequenceId(at, n => { if (found == null && n.StartsWith("Attack_", System.StringComparison.OrdinalIgnoreCase) && n != skip) found = n; return found != null; });
        if (found != null) l.PlaySequence(at, found);
        return found;
    }

    /// <summary>The length and loop mode of the npc's clip of a sequence, as its player holds it.</summary>
    static (float, Animation.LoopModeEnum) Clip(NpcLayer l, int at, string name)
    {
        int seq = l.SequenceId(at, name);
        var player = l.RootOf(at) is { } root ? Player(root) : null;
        return player != null && player.HasAnimation($"s{seq}") && player.GetAnimation($"s{seq}") is { } a ? ((float)a.Length, a.LoopMode) : (-1f, Animation.LoopModeEnum.None);
    }

    static AnimationPlayer Player(Node n)
    {
        if (n is AnimationPlayer p) return p;
        foreach (var c in n.GetChildren()) if (Player(c) is { } q) return q;
        return null;
    }

    static int Count<T>(Node n) => (n is T ? 1 : 0) + n.GetChildren().Sum(c => Count<T>(c));
    static int Bones(Node3D body) => body.FindChild(ModelBuilder.SkeletonName, true, false) is Skeleton3D s ? s.GetBoneCount() : -1;

    void Finish()
    {
        NpcLayer.SpawnClipHold.Set();
        NpcLayer.Covered = covered ?? NpcLayer.Covered;
        GD.Print($"npc model prep: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    sealed partial class Step : Node
    {
        public System.Action<double> Run;
        public override void _Process(double delta) => Run?.Invoke(delta);
    }
}
