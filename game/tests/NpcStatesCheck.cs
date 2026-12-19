using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/npc_states.tscn) of the npc states NpcLayer runs from the sync blocks:
/// - StateHitNPC (0xd, statehit.cpp:251-345): a hit block (stay 0.1, push 0.5, lift 100) lifts the npc on the arc (100 up at
///   0.25 s, down at 0.5 s), the state ends by itself at the later of the sequence's end and the push plus the stay, and the
///   next block places the npc's own height again; a down hit plays Damg_C at the end, then idles;
/// - the spawn and removal fades (spawnAlphaAnimation): 0 to 1 over 0.5 s at the add, 1 to 0 at the removal and the body freed
///   past 0.5 s; a row with 0 neither fades, its removed body kept 0.5 s;
/// - StateRegen (0x17, statemanager.cpp:949-1056): a regen block hides the npc (reason 9) for its object id's delay, then
///   Regen_A plays, the row's regenEffect plays and the popup state 2 line is asked for, and Regen_A's end goes to idle; a body
///   without Regen_A idles at once; a dead npc does not take the block (its state stays 0xc).
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class NpcStatesCheck : Node3D
{
    const float Dt = 1f / 60f;

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var table = new Ms2.Formats.World.NpcTable(packs);
        var npcs = new NpcLayer(packs, builder, table, this);
        var fails = new System.Collections.Generic.List<string>();
        void Check(bool ok, string what) { if (!ok) fails.Add(what); }
        float lift = World.FieldNpcs.PacketLift;

        // the first npc row whose kfm has Damg_A and Damg_C (a field monster)
        var kfms = new System.Collections.Generic.Dictionary<string, string>();
        foreach (var e in packs.List(NpcLayer.NpcArchive))
            if (e.EndsWith(".kfm", System.StringComparison.OrdinalIgnoreCase)) kfms.TryAdd(System.IO.Path.GetFileNameWithoutExtension(e).ToLowerInvariant(), e);
        int npcId = 0, obj = 1;
        foreach (var row in System.Linq.Enumerable.OrderBy(table.Rows, r => r.Id))
        {
            if (row.Kfm == null || !kfms.TryGetValue(row.Kfm.ToLowerInvariant(), out var entry)) continue;
            var kfm = Ms2.Formats.Model.KfmFile.Load(packs.Read(NpcLayer.NpcArchive, entry));
            if (kfm.ByName("Damg_A") == null || kfm.ByName("Damg_C") == null) continue;
            npcs.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = obj, NpcId = row.Id }));
            if (npcs.SequenceId(obj, "Damg_C") >= 0) { npcId = row.Id; break; }
            npcs.Remove(obj, false);
        }
        Check(npcId != 0, "no npc with Damg_A and Damg_C");
        if (npcId != 0) HitState(npcs, obj, npcId, Check, lift);
        if (npcId != 0) Fades(npcs, table, kfms, npcId, Check);
        DespawnShakeReset(npcs, table, kfms, Check);
        Regen(npcs, packs, table, kfms, Check);
        if (npcId != 0) Cost(npcs, npcId);

        foreach (var f in fails) GD.PrintErr($"npc states: {f}");
        GD.Print(fails.Count == 0 ? "npc states: OK" : $"npc states: {fails.Count} failed");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    /// <summary>A body mesh's fade factor (NodeFade's node_alpha; 1 while none was set).</summary>
    static float MeshAlpha(MeshInstance3D mi)
    {
        var v = mi.GetInstanceShaderParameter(ShaderParam.NodeAlpha);
        return v.VariantType == Variant.Type.Nil ? 1f : v.AsSingle();
    }

    static MeshInstance3D FirstMesh(NpcLayer npcs, int obj)
    {
        if (!npcs.HoldInfo(obj, out _, out _, out var body) || body == null) return null;
        var list = new System.Collections.Generic.List<MeshInstance3D>();
        NodeFade.Collect(body, list);
        return list.Count > 0 ? list[0] : null;
    }

    /// <summary>
    /// The spawn and removal fades (CNpc::vfunc_12, OnFieldRemoveNpc): a row with spawnAlphaAnimation fades its body in over
    /// 0.5 s at the add, and out over 0.5 s at the removal, the body freed past 0.5 s; a row with 0 does neither, its body
    /// kept 0.5 s all the same.
    /// </summary>
    static void Fades(NpcLayer npcs, Ms2.Formats.World.NpcTable table, System.Collections.Generic.Dictionary<string, string> kfms, int npcId,
        System.Action<bool, string> Check)
    {
        const int obj = 2;
        Check(table.Find(npcId).SpawnAlphaAnimation != 0, $"npc {npcId}: its row does not fade");
        npcs.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = obj, NpcId = npcId }));
        var mesh = FirstMesh(npcs, obj);
        Check(mesh != null, $"npc {npcId}: no marked body mesh");
        if (mesh == null) return;
        Check(npcs.FadeAlpha(obj) == 0f && MeshAlpha(mesh) < 0.01f, $"npc {npcId}: the spawn fade starts at {npcs.FadeAlpha(obj)}, mesh {MeshAlpha(mesh)}, not 0");
        Run(npcs, 0.25f);
        Check(Mathf.Abs(MeshAlpha(mesh) - 0.5f) < 0.03f, $"npc {npcId}: the spawn fade is at {MeshAlpha(mesh)} at 0.25 s, not 0.5");
        Run(npcs, 0.3f);
        Check(npcs.FadeAlpha(obj) == null && MeshAlpha(mesh) == 1f, $"npc {npcId}: the spawn fade did not end at 1: {npcs.FadeAlpha(obj)}, mesh {MeshAlpha(mesh)}");

        var root = npcs.Info(obj)?.root;
        npcs.Remove(obj, false);
        Check(npcs.Info(obj) == null && npcs.Leaving == 1 && GodotObject.IsInstanceValid(root) && !root.IsQueuedForDeletion(),
            $"npc {npcId}: the removed body did not stay ({npcs.Leaving} staying)");
        Check(MeshAlpha(mesh) == 1f, $"npc {npcId}: the removal fade starts at {MeshAlpha(mesh)}, not 1");
        Check(mesh.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off, $"npc {npcId}: the removed body still casts a shadow");
        Run(npcs, 0.25f);
        Check(Mathf.Abs(MeshAlpha(mesh) - 0.5f) < 0.03f, $"npc {npcId}: the removal fade is at {MeshAlpha(mesh)} at 0.25 s, not 0.5");
        Run(npcs, 0.2f);
        Check(npcs.Leaving == 1 && !root.IsQueuedForDeletion(), $"npc {npcId}: the removed body went before 0.5 s");
        Run(npcs, 0.1f);
        Check(npcs.Leaving == 0 && root.IsQueuedForDeletion(), $"npc {npcId}: the removed body was not freed past 0.5 s");

        // two removed at once: one body is freed a frame, so the second waits past its fade's end: its faded meshes hidden and its
        // animation stopped, the rest of its tree (the effects on it) still processed
        npcs.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = 4, NpcId = npcId }));
        npcs.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = 5, NpcId = npcId }));
        Run(npcs, 0.6f);
        var second = npcs.Info(5)?.root;
        npcs.HoldInfo(5, out _, out _, out var secondBody);
        npcs.Remove(4, false);
        npcs.Remove(5, false);
        var secondPlayer = secondBody?.GetNodeOrNull<AnimationPlayer>("Model/AnimationPlayer");
        var secondMeshes = new System.Collections.Generic.List<MeshInstance3D>();
        NodeFade.Collect(secondBody, secondMeshes);
        Check(secondBody != null && secondMeshes.Count > 0 && secondMeshes.TrueForAll(m => m.Visible) && secondPlayer is { Active: true },
            $"npc {npcId}: a removed body was hidden or stopped at its removal");
        float waited = 0;
        while (npcs.Leaving == 2 && waited < 1f) { npcs.Process(Dt); waited += Dt; }
        Check(npcs.Leaving == 1 && GodotObject.IsInstanceValid(second) && !second.IsQueuedForDeletion(),
            $"npc {npcId}: {npcs.Leaving} bodies stay after the first was freed, not 1");
        Check(secondBody != null && secondMeshes.TrueForAll(m => !m.Visible) && secondPlayer is { Active: false } && second.ProcessMode != ProcessModeEnum.Disabled,
            $"npc {npcId}: a body waiting past its fade-out still shows its faded meshes or animates, or its effects stopped");
        Run(npcs, 0.05f);
        Check(npcs.Leaving == 0 && second.IsQueuedForDeletion(), $"npc {npcId}: the waiting body was not freed the next frame");

        // a hit during the spawn fade: its flash takes the materials the body draws then (the fade's blended copies); a hit after
        // the fade's end flashes the materials drawn after it (PCBase::AddColorBoost writes the render objects of the moment)
        const int hit = 3;
        var add = new FieldAddNpc { ObjectId = hit, NpcId = npcId };
        add.Stats[0].Health = 100; add.Stats[2].Health = 100;
        npcs.Add(new NpcAddedEvent(0, add));
        float scale = table.Find(npcId).DamagedColorScale;
        MeshInstance3D swapped = null;
        if (npcs.HoldInfo(hit, out _, out _, out var hitBody) && hitBody != null)
        {
            var list = new System.Collections.Generic.List<MeshInstance3D>();
            NodeFade.Collect(hitBody, list);
            swapped = list.Find(m => m.HasMeta(NodeFade.Swap));
        }
        float Drawn() => (swapped?.GetActiveMaterial(0) as ShaderMaterial)?.GetShaderParameter(ShaderParam.ColorBoost).AsSingle() ?? float.NaN;
        Check(swapped != null && scale != 0, $"npc {npcId}: no opaque body mesh or no damagedColorScale for the hit flash");
        Run(npcs, 0.1f);
        npcs.Hit(hit, NpcHitKind.Cast, -10, true, Ms2.Ui.Skills.HitOwner.Pc, null);
        npcs.Process(0);
        Check(npcs.FadeAlpha(hit) != null && Drawn() == 1 + scale, $"npc {npcId}: a hit during the spawn fade drew color_boost {Drawn()}, not {1 + scale}");
        Run(npcs, 0.6f);
        npcs.Hit(hit, NpcHitKind.Cast, -10, true, Ms2.Ui.Skills.HitOwner.Pc, null);
        npcs.Process(0);
        Check(npcs.FadeAlpha(hit) == null && Drawn() == 1 + scale,
            $"npc {npcId}: a hit after the spawn fade (with one during it) drew color_boost {Drawn()}, not {1 + scale}: the flash writes the fade's dropped copies");
        Run(npcs, 0.2f);
        Check(Drawn() == 1f, $"npc {npcId}: the flash after the fade did not run out ({Drawn()})");
        npcs.Remove(hit, false);
        Run(npcs, 0.6f);

        // a row that turns the fade off: the first by id with a body
        int still = 0;
        foreach (var row in System.Linq.Enumerable.OrderBy(table.Rows, r => r.Id))
            if (row.SpawnAlphaAnimation == 0 && row.Kfm != null && kfms.ContainsKey(row.Kfm.ToLowerInvariant())) { still = row.Id; break; }
        Check(still != 0, "no npc row with spawnAlphaAnimation 0 and a body");
        if (still == 0) return;
        npcs.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = obj, NpcId = still }));
        mesh = FirstMesh(npcs, obj);
        Check(npcs.FadeAlpha(obj) == null && (mesh == null || MeshAlpha(mesh) == 1f), $"npc {still}: a row without the fade faded in");
        root = npcs.Info(obj)?.root;
        npcs.Remove(obj, false);
        Run(npcs, 0.25f);
        Check(npcs.Leaving == 1 && (mesh == null || MeshAlpha(mesh) == 1f), $"npc {still}: a row without the fade faded out or went at once");
        Run(npcs, 0.3f);
        Check(npcs.Leaving == 0 && root.IsQueuedForDeletion(), $"npc {still}: the removed body was not freed past 0.5 s");
        GD.Print($"npc states: fades on npc {npcId}, none on npc {still}");
    }

    /// <summary>Despawning a shaking npc (Remove with dead=false) clears its active shake and snaps its visual back to
    /// VisualBase immediately so the fading-out body does not freeze off-center.</summary>
    static void DespawnShakeReset(NpcLayer npcs, Ms2.Formats.World.NpcTable table, System.Collections.Generic.Dictionary<string, string> kfms,
        System.Action<bool, string> Check)
    {
        const int obj = 6;
        int shakeNpc = 0;
        foreach (var row in System.Linq.Enumerable.OrderBy(table.Rows, r => r.Id))
            if (row.DamagedVibrateDuration > 0.05f && row.DamagedVibrateAmp > 0.1f && row.Kfm != null && kfms.ContainsKey(row.Kfm.ToLowerInvariant()))
            { shakeNpc = row.Id; break; }
        Check(shakeNpc != 0, "no npc row with damagedVibrateDuration/Amp and a body");
        if (shakeNpc == 0) return;
        npcs.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = obj, NpcId = shakeNpc }));
        Check(npcs.HoldInfo(obj, out _, out _, out var visual) && visual != null, $"npc {shakeNpc}: no visual for despawn shake check");
        if (visual == null) return;
        var basePos = visual.Position;
        bool armed = npcs.Hit(obj, NpcHitKind.Cast, -100, true, Ms2.Ui.Skills.HitOwner.Pc, null);
        Check(armed, $"npc {shakeNpc}: hit did not arm vibrate");
        npcs.Process(Dt);
        var shake = npcs.ShakeOf(obj);
        Check(shake is { } s && s.Length() > 0.01f && visual.Position.DistanceTo(basePos) > 0.01f,
            $"npc {shakeNpc}: active shake did not move visual ({shake})");
        npcs.Remove(obj, false);
        Check(visual.Position.DistanceTo(basePos) < 1e-4f,
            $"npc {shakeNpc}: despawn left visual frozen off-center by {visual.Position.DistanceTo(basePos):0.####}");
        Run(npcs, 0.25f);
        Check(visual.Position.DistanceTo(basePos) < 1e-4f,
            $"npc {shakeNpc}: fading body drifted from base during leave ({visual.Position.DistanceTo(basePos):0.####})");
        Run(npcs, 0.4f);
        GD.Print($"npc states: despawn shake reset on npc {shakeNpc}");
    }

    /// <summary>StateRegen on the first row by id with Regen_A and a regenEffect, on one without Regen_A, and on a dead npc.</summary>
    static void Regen(NpcLayer npcs, PackSet packs, Ms2.Formats.World.NpcTable table, System.Collections.Generic.Dictionary<string, string> kfms,
        System.Action<bool, string> Check)
    {
        const int obj = 3;
        int withA = 0, withoutA = 0;
        foreach (var row in System.Linq.Enumerable.OrderBy(table.Rows, r => r.Id))
        {
            if (row.Kfm == null || !kfms.TryGetValue(row.Kfm.ToLowerInvariant(), out var entry)) continue;
            if (withA != 0 && withoutA != 0) break;
            var kfm = Ms2.Formats.Model.KfmFile.Load(packs.Read(NpcLayer.NpcArchive, entry));
            bool has = kfm.ByName("Regen_A") != null;
            if (has && withA == 0 && !string.IsNullOrEmpty(row.RegenEffect)) withA = row.Id;
            else if (!has && withoutA == 0 && kfm.ByName("Idle_A") != null) withoutA = row.Id;
        }
        Check(withA != 0 && withoutA != 0, $"no npc rows with and without Regen_A ({withA}, {withoutA})");
        if (withA == 0 || withoutA == 0) return;
        var lines = new System.Collections.Generic.List<(int id, int kind)>();
        var effects = new System.Collections.Generic.List<string>();
        npcs.ScriptLine = (id, kind) => lines.Add((id, kind));
        var effectPlayed = npcs.EffectPlayed;
        npcs.EffectPlayed = (n, e) => effects.Add(e);
        NpcSync Block(ushort serial, byte state, short seq) =>
            new NpcSync { ObjectId = obj, Position = new Vector3S(0, 0, 0), State = state, Serial = serial, Sequence = seq, AnimSpeed = 1 };

        npcs.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = obj, NpcId = withA }));
        Run(npcs, 0.6f);
        short regenA = (short)npcs.SequenceId(obj, "Regen_A");
        int delay = Ms2.Ui.Skills.NpcSpawnState.DelayMs(obj);
        int shows = npcs.RegenShows;
        npcs.Move(new NpcMovedEvent(0, Block(10, 0x17, regenA)));
        Check(npcs.StateOf(obj) == 0x17 && npcs.IsHidden(obj), $"npc {withA}: a regen block left state {npcs.StateOf(obj)}, hidden {npcs.IsHidden(obj)}");
        Run(npcs, delay / 1000f - 0.03f);
        Check(npcs.IsHidden(obj) && lines.Count == 0 && effects.Count == 0, $"npc {withA}: shown before the {delay} ms delay");
        Run(npcs, 0.05f);
        Check(!npcs.IsHidden(obj) && npcs.RegenShows == shows + 1, $"npc {withA}: not shown after the {delay} ms delay");
        Check(npcs.PlayingSequence(obj) == regenA, $"npc {withA}: plays {npcs.PlayingSequence(obj)}, not Regen_A {regenA}");
        Check(effects.Count == 1 && effects[0] == table.Find(withA).RegenEffect, $"npc {withA}: regen effects [{string.Join(", ", effects)}]");
        Check(lines.Count == 1 && lines[0] == (obj, 2), $"npc {withA}: lines [{string.Join(", ", lines)}], not one of kind 2");
        // the same serial again changes nothing; Regen_A's end key idles
        npcs.Move(new NpcMovedEvent(0, Block(10, 0x17, regenA)));
        float t = 0;
        while (npcs.StateOf(obj) == 0x17 && t < 10f) { npcs.Process(Dt); t += Dt; }
        Check(npcs.StateOf(obj) == 1 && !npcs.IsHidden(obj) && lines.Count == 1, $"npc {withA}: state {npcs.StateOf(obj)} {t:0.00} s after the show");
        GD.Print($"npc states: regen on npc {withA}: hidden {delay} ms, Regen_A then idle after {t:0.00} s, effect {(effects.Count > 0 ? effects[0] : "none")}");
        npcs.Remove(obj, false);
        Run(npcs, 0.6f);

        // no Regen_A: idle at once, never hidden
        npcs.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = obj, NpcId = withoutA }));
        npcs.Move(new NpcMovedEvent(0, Block(11, 0x17, -1)));
        Check(npcs.StateOf(obj) == 1 && !npcs.IsHidden(obj), $"npc {withoutA}: no Regen_A but state {npcs.StateOf(obj)}, hidden {npcs.IsHidden(obj)}");
        Run(npcs, 0.5f);
        Check(lines.Count == 1 && effects.Count == 1, $"npc {withoutA}: lines {lines.Count}, effects {effects.Count} after a body without Regen_A, not 1 and 1");

        // a dead npc: the block does not enter (IsDead)
        npcs.Die(obj, false);
        npcs.Move(new NpcMovedEvent(0, Block(12, 0x17, -1)));
        Check(npcs.StateOf(obj) == 0xc && !npcs.IsHidden(obj), $"npc {withoutA}: dead, a regen block left state {npcs.StateOf(obj)}");
        npcs.Remove(obj, true);
        Run(npcs, 0.6f);
        npcs.EffectPlayed = effectPlayed;
        GD.Print($"npc states: no regen on npc {withoutA} (no Regen_A) nor on a dead npc");
    }

    /// <summary>
    /// The per-frame cost of the hit timeline and the fade, on 40 npcs of <paramref name="npcId"/>: NpcLayer.Process's µs and
    /// main-thread bytes per frame while they idle, while they are in the hit state (a lifting hit every 0.6 s), and while they
    /// fade in after their add. Printed for the report; no limit is checked here (the step classes' guard is a unit test).
    /// </summary>
    static void Cost(NpcLayer npcs, int npcId)
    {
        const int n = 40, first = 100, frames = 120;
        (double us, double bytes) Window()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            long b0 = System.GC.GetAllocatedBytesForCurrentThread();
            for (int f = 0; f < frames; f++) npcs.Process(Dt);
            return (sw.Elapsed.TotalMilliseconds * 1000.0 / frames, (System.GC.GetAllocatedBytesForCurrentThread() - b0) / (double)frames);
        }
        for (int k = 0; k < n; k++) npcs.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = first + k, NpcId = npcId }));
        var fade = Window();                  // the first 0.5 s: the spawn fades run
        Run(npcs, 1f);
        var idle = Window();
        short damg = (short)npcs.SequenceId(first, "Damg_A");
        ushort serial = 100;
        double us = 0, bytes = 0;
        for (int round = 0; round < 4; round++)
        {
            serial++;
            for (int k = 0; k < n; k++) npcs.Move(new NpcMovedEvent(0, Hit(first + k, serial, damg, 0.1f, 0.5f, 100f, false)));
            var w = Window();
            us += w.us / 4; bytes += w.bytes / 4;
        }
        for (int k = 0; k < n; k++) npcs.Remove(first + k, false);
        var leave = Window();
        Run(npcs, 0.6f);
        GD.Print($"npc states: cost of {n} npcs per frame: idle {idle.us:0} us {idle.bytes:0} B, hit {us:0} us {bytes:0} B, " +
            $"spawn fade {fade.us:0} us {fade.bytes:0} B, removal fade {leave.us:0} us {leave.bytes:0} B");
    }

    static NpcSync Hit(int obj, ushort serial, short seq, float delay, float push, float lift, bool down, short z = 0)
    {
        var tail = new byte[NpcHitData.Size];
        System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(tail, delay);
        System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(tail.AsSpan(4), push);
        System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(tail.AsSpan(8), lift);
        tail[12] = (byte)(down ? 1 : 0);
        return new NpcSync { ObjectId = obj, Position = new Vector3S(0, 0, z), State = 0xd, Serial = serial, Sequence = seq, AnimSpeed = 1, Tail = tail };
    }

    static void Run(NpcLayer npcs, float seconds)
    {
        for (float t = 0; t < seconds - 1e-4f; t += Dt) npcs.Process(Dt);
    }

    static void HitState(NpcLayer npcs, int obj, int npcId, System.Action<bool, string> Check, float lift)
    {
        float Y() => npcs.Info(obj)?.root.Position.Y ?? float.NaN;
        short damgA = (short)npcs.SequenceId(obj, "Damg_A");
        npcs.Move(new NpcMovedEvent(0, new NpcSync { ObjectId = obj, Position = new Vector3S(0, 0, 0), State = 1, Serial = 1, Sequence = -1, AnimSpeed = 1 }));
        npcs.Move(new NpcMovedEvent(0, Hit(obj, 2, damgA, 0.1f, 0.5f, 100f, false)));
        Check(npcs.StateOf(obj) == 0xd, $"npc {npcId}: the hit block did not enter the hit state: {npcs.StateOf(obj)}");
        Run(npcs, 0.25f);
        Check(Mathf.Abs(Y() - (lift + 100f)) < 2f, $"npc {npcId}: the arc is at {Y() - lift} at 0.25 s, want 100");
        Run(npcs, 0.25f);
        Check(Mathf.Abs(Y() - lift) < 0.01f, $"npc {npcId}: the arc did not land at 0.5 s: {Y() - lift}");
        // the state ends at the later of Damg_A's end and 0.6 s
        float t = 0.5f;
        while (npcs.StateOf(obj) == 0xd && t < 5f) { npcs.Process(Dt); t += Dt; }
        Check(npcs.StateOf(obj) == 1, $"npc {npcId}: the hit state did not end by itself ({t:0.00} s)");
        Check(t >= 0.6f - 1e-3f, $"npc {npcId}: the hit state ended at {t:0.00} s, before the push plus the stay");
        npcs.Move(new NpcMovedEvent(0, new NpcSync { ObjectId = obj, Position = new Vector3S(0, 0, 40), State = 1, Serial = 2, Sequence = -1, AnimSpeed = 1 }));
        Check(Mathf.Abs(Y() - (lift + 40f)) < 0.01f, $"npc {npcId}: after the hit state a block did not place its own height: {Y() - lift}");

        // a down hit: Damg_C at the end, then idle
        npcs.Move(new NpcMovedEvent(0, Hit(obj, 3, damgA, 0f, 0.2f, 0f, true, 40)));
        bool gotUp = false; t = 0;
        while (npcs.StateOf(obj) == 0xd && t < 10f) { npcs.Process(Dt); t += Dt; gotUp |= npcs.Motion(obj).Sequence == "Damg_C"; }
        Check(gotUp, $"npc {npcId}: a down hit did not play Damg_C");
        Check(npcs.StateOf(obj) == 1, $"npc {npcId}: the down hit's state did not end after Damg_C ({t:0.00} s)");
        GD.Print($"npc states: hit npc {npcId}, down hit over at {t:0.00} s");
    }
}
