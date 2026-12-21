using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Ui.Skills;
using Ms2Godot.Net;
using V3 = System.Numerics.Vector3;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/npc_spawn_effects.tscn) of the effects an npc's spawn plays when the npc arrives in play with
/// its body on workers (NpcLayer.ArrivalPrep), through the real remote layer, its effect preload and its region effects:
/// - its spawn files (keep and create effects, its &lt;additionalEffect&gt; buffs' effects) are listed ahead of its skills
///   (<see cref="EffectPreload.AddNpc"/>), and the body waits for their steps (<see cref="EffectPreload.SpawnReady"/>), not
///   past the cap;
/// - while the body is pending no buff effect of the npc plays: the keep effect of a buff it has and the start effect of a
///   buff applied meanwhile wait (on the hidden stand-in they showed nothing and parsed their scenes in the packet's frame);
/// - in the frame the body comes, the keep effect and the start effects play, the starts in the order they were applied,
///   and that frame and the add's parse no effect scene on the main thread; two starts are always applied (the row's own
///   spawn buff with a start effect if it has one, else other npcs' spawn buffs with a start effect, listed in the preload
///   ahead of the npc's add as its field lists other npcs' buffs);
/// - a start queued on a pending npc that leaves before its body comes plays on no later npc of the same id;
/// - an npc of a row whose model is here already but whose spawn effects are not built yet (another row with a keep effect, its
///   model built by an npc added before: its add lists them) waits for them too, as a body whose prep runs does, then comes.
/// MS2_SPAWNFX_NPC names the npc row (default: the first row with a model and a spawn buff with a keep effect). Quits with 0
/// when all hold, else 1.
/// </summary>
public partial class NpcSpawnEffectsCheck : Node3D
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    const int Obj = 77, Gone = 78, Built = 80;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    RemoteLayer layer;
    NpcLayer npcs;
    EffectPreload pre;
    NpcRow row;
    string keepXml;
    readonly List<(uint Id, ushort Lv, string Xml)> starts = new();
    Func<bool> covered;
    bool baked, keepScene, workers = true;
    NpcRow[] keepRows;
    int frames, arrivedFrame = -1, capped0, waits0;
    readonly List<(string Xml, int Handle, int Frame)> played = new(), gonePlayed = new();
    long since;

    void Played(string xml, int owner, int h)
    {
        if (owner == Obj) played.Add((xml, h, frames));
        else if (owner == Gone) gonePlayed.Add((xml, h, frames));
    }

    public override void _Ready()
    {
        covered = NpcBakes.Covered;
        NpcBakes.Covered = () => false;     // in play, after the loading screen
        baked = Settings.BakedNpcAnimation;
        Settings.BakedNpcAnimation = false;
        NifCache.Clear();
        var packs = PackSet.Shared(Settings.DataDir);
        var table = new NpcTable(packs);
        var buffs = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage).Additional;
        AdditionalLevelData Level(NpcRow r, int i) => buffs.GetLevel((uint)r.BuffIds[i], (ushort)Math.Max(1, r.BuffLevel(i)));
        bool HasKeep(NpcRow r)
        {
            if (string.IsNullOrEmpty(r.Kfm)) return false;
            for (int i = 0; i < r.BuffIds.Length; i++) if (Level(r, i) is { KeepEffect.Length: > 0 }) return true;
            return false;
        }
        // a spawn buff of the row with a start effect, other than the keep one: applied while the body is pending (its file is
        // one of the npc's spawn files, so it too must play built)
        int StartAt(NpcRow r, uint keepId)
        {
            for (int i = 0; i < r.BuffIds.Length; i++) if ((uint)r.BuffIds[i] != keepId && Level(r, i) is { StartEffect.Length: > 0 }) return i;
            return -1;
        }
        int KeepAt(NpcRow r) => Enumerable.Range(0, r.BuffIds.Length).FirstOrDefault(i => Level(r, i) is { KeepEffect.Length: > 0 });
        string env = System.Environment.GetEnvironmentVariable("MS2_SPAWNFX_NPC");
        keepRows = env != null ? new[] { table.Find(int.Parse(env)) } : table.Rows.Where(r => r.BuffIds.Length > 0 && HasKeep(r)).OrderBy(r => r.Id).ToArray();
        // prefer a keep effect with a model part (a scene the preload builds), so the frames below can parse one on the main thread
        var effects = EffectTable.For(packs);
        bool Scene(string xml) => !string.IsNullOrEmpty(xml) && effects.Get(xml) is { } parts
            && parts.Any(p => p.Type == "nif" && p.FilePath?.EndsWith(".nif", StringComparison.OrdinalIgnoreCase) == true);
        bool KeepScene(NpcRow r) => r != null && HasKeep(r) && Scene(Level(r, KeepAt(r)).KeepEffect);
        bool WithStart(NpcRow r) => r != null && HasKeep(r) && StartAt(r, (uint)r.BuffIds[KeepAt(r)]) >= 0;
        row = keepRows.FirstOrDefault(r => KeepScene(r) && WithStart(r)) ?? keepRows.FirstOrDefault(KeepScene)
            ?? keepRows.FirstOrDefault(WithStart) ?? keepRows.FirstOrDefault();
        keepScene = KeepScene(row);
        if (row == null || !HasKeep(row)) { fails.Add($"no npc row with a model and a spawn buff with a keep effect ({env ?? "searched"})"); Finish(); return; }
        int keepAt = KeepAt(row);
        uint keepId = (uint)row.BuffIds[keepAt];
        ushort keepLv = (ushort)Math.Max(1, row.BuffLevel(keepAt));
        keepXml = Level(row, keepAt).KeepEffect;
        int startAt = StartAt(row, keepId);
        if (startAt >= 0) starts.Add(((uint)row.BuffIds[startAt], (ushort)Math.Max(1, row.BuffLevel(startAt)), Level(row, startAt).StartEffect));
        // other npcs' spawn buffs with a start effect, each its own file, till two starts are applied: first those whose start
        // has a model part (a scene the preload builds), then any
        foreach (bool scene in new[] { true, false })
            foreach (var r in table.Rows.OrderBy(r => r.Id))
                for (int i = 0; i < r.BuffIds.Length && starts.Count < 2; i++)
                    if ((uint)r.BuffIds[i] != keepId && starts.All(t => t.Id != (uint)r.BuffIds[i]) && Level(r, i) is { StartEffect: { Length: > 0 } sx }
                        && sx != keepXml && starts.All(t => t.Xml != sx) && (!scene || Scene(sx)))
                        starts.Add(((uint)r.BuffIds[i], (ushort)Math.Max(1, r.BuffLevel(i)), sx));
        if (starts.Count < 2) { fails.Add($"{starts.Count} spawn buffs with a start effect found, want 2"); Finish(); return; }

        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var field = new FieldStub(packs);
        AddChild(field);
        field.AddChild(new World.RegionSkills(packs, builder) { Name = "RegionSkills" });
        AddChild(pre = new EffectPreload(packs, builder, new NifCache.Lease()));
        layer = new RemoteLayer(field, builder, 1);
        layer.SetProcess(false);            // its frames are this check's (_Process), so the body's frame is seen as it ends
        npcs = (NpcLayer)typeof(RemoteLayer).GetField("npcs", Private).GetValue(layer);
        npcs.Preload = pre;
        npcs.BodiesOnWorkers = () => workers;
        int kind = row.IsBoss ? Ms2.Audio.SoundMusicEffectState.CasterBoss : Ms2.Audio.SoundMusicEffectState.CasterNpc;
        // the other npcs' buffs' files (start, keep, ...), built by the field's load before this npc comes in play
        foreach (var t in starts)
            foreach (var f in EffectPreload.BuffFiles(buffs.GetLevel(t.Id, t.Lv))) pre.AddFile(f, kind);
        while (pre.Step()) { }
        capped0 = NpcLayer.SpawnWaitCapped; waits0 = NpcLayer.SpawnWaits;
        RemoteLayer.BuffEffectPlayed += Played;
        try
        {
            int parses0 = CombatLayer.CallerParses;
            void Add(int obj)
            {
                var n = new FieldAddNpc { ObjectId = obj, NpcId = row.Id, Position = new V3(obj == Obj ? 0 : 300, 0, 0) };
                n.Stats[0] = (1000, 0); n.Stats[1] = (1000, 0); n.Stats[2] = (1000, 0);
                n.Buffs.Add(new Buff(obj, 1, obj, 0, int.MaxValue, (int)keepId, (short)keepLv, 1, 1, 0));   // the spawn buff in the npc's entry list
                layer.Tracker.Events.Enqueue(new NpcAddedEvent(0, n));
            }
            AdditionalBuffList ListOf(int obj) => (AdditionalBuffList)((IDictionary)typeof(RemoteLayer).GetField("npcBuffs", Private).GetValue(layer))[obj];
            // cast by the npc itself, as the server applies its spawn buffs (the preload built them at its class)
            void Apply(int obj, int at, (uint Id, ushort Lv, string Xml) t) =>
                ListOf(obj).Apply(new BuffPacket(BuffPacket.Add, obj, at, obj, 0, new BuffState(0, uint.MaxValue, t.Id, t.Lv, 1, 1), 0));
            Add(Obj); Add(Gone);
            layer._Process(0);
            Check(ListOf(Obj) != null && ListOf(Gone) != null, "the npcs have no buff lists");
            for (int k = 0; k < starts.Count; k++) Apply(Obj, 2 + k, starts[k]);
            Apply(Gone, 2, starts[0]);
            // the npc of the queued start leaves while pending; a new npc of its id comes (pending too) and gets no start
            layer.Tracker.Events.Enqueue(new NpcRemovedEvent(0, Gone, false));
            Add(Gone);
            layer._Process(0);
            Check(npcs.ModelOf(Obj) is { Placeholder: true }, $"npc {row.Id}'s body came in its add's frame (its model was here)");
            Check(npcs.BodyPending(Obj), "the npc's body is not pending");
            Check(played.Count == 0, $"{played.Count} buff effects played on the npc in its add's frame: {string.Join(", ", played.Select(p => p.Xml))}");
            Check(CombatLayer.CallerParses == parses0, $"the add parsed {CombatLayer.CallerParses - parses0} effect scenes on the main thread");
        }
        catch (Exception e) { fails.Add($"{e.InnerException ?? e}"); Finish(); return; }
        since = System.Diagnostics.Stopwatch.GetTimestamp();
    }

    public override void _Process(double delta)
    {
        if (layer == null) return;
        frames++;
        try
        {
            bool pending = npcs.BodyPending(Obj);
            int parses0 = CombatLayer.CallerParses, played0 = played.Count;
            layer._Process((float)delta);
            if (pending && !npcs.BodyPending(Obj))
            {
                arrivedFrame = frames;
                Check(CombatLayer.CallerParses == parses0, $"the body's frame parsed {CombatLayer.CallerParses - parses0} effect scenes on the main thread");
                Check(pre.SpawnReady(row.Id), "the body came before its spawn effects were built");
                Check(!keepScene || pre.Built > 0, $"the keep effect {keepXml} has a model but the preload built none");
                return;
            }
            else if (npcs.BodyPending(Obj))
            {
                Check(played.Count == played0, $"buff effects played on npc {row.Id} while its body was pending: {string.Join(", ", played.Skip(played0).Select(p => p.Xml))}");
                if (System.Diagnostics.Stopwatch.GetElapsedTime(since).TotalSeconds < 120) return;
                fails.Add($"npc {row.Id} has no body after {frames} frames");
            }
            else if (frames < arrivedFrame + 2) return;   // a frame after the body's: nothing more of the spawn plays late
            else if (npcs.BodyPending(Gone) && System.Diagnostics.Stopwatch.GetElapsedTime(since).TotalSeconds < 120) return;
            if (arrivedFrame > 0)
            {
                Check(played.Any(p => p.Frame == arrivedFrame && p.Handle > 0 && p.Xml == keepXml), $"the spawn buff's keep effect {keepXml} did not play in the body's frame");
                foreach (var t in starts)
                    Check(played.Any(p => p.Frame == arrivedFrame && p.Handle < 0 && p.Xml == t.Xml), $"the start effect {t.Xml} applied while pending did not play in the body's frame");
                Check(played.All(p => p.Frame >= arrivedFrame), "a buff effect played before the body");
                var inserted = played.Where(p => p.Handle < 0 && starts.Any(t => t.Xml == p.Xml)).ToList();
                Check(inserted.Select(p => p.Xml).SequenceEqual(starts.Select(t => t.Xml)),
                    $"the starts played as {string.Join(", ", inserted.Select(p => p.Xml))}, want {string.Join(", ", starts.Select(t => t.Xml))} in the body's frame");
            }
            Check(!npcs.BodyPending(Gone), $"the npc that came in place of the one that left has no body after {frames} frames");
            Check(!gonePlayed.Any(p => p.Handle < 0), $"a start queued on an npc that left played on the next npc of its id: {string.Join(", ", gonePlayed.Where(p => p.Handle < 0).Select(p => p.Xml))}");
            int capped = NpcLayer.SpawnWaitCapped - capped0;
            Check(capped == 0, $"{capped} bodies came at the spawn effects' wait cap");
            ModelHereWaits();
            GD.Print($"npc spawn effects: npc {row.Id}, keep {keepXml} (model part {keepScene}), starts {string.Join(", ", starts.Select(t => t.Xml))}; body after {arrivedFrame} frames "
                + $"({NpcLayer.SpawnWaits - waits0} held for spawn effects, longest {NpcLayer.SpawnWaitMaxFrames} frames, {NpcLayer.SpawnWaitMaxMs:0} ms past the model), "
                + $"{played.Count} buff effects played, preload: {pre.Files} files, {pre.Built} built, longest step {pre.MaxStepMs:0.0} ms");
        }
        catch (Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        Finish();
    }

    /// <summary>An npc of another row with a keep effect is added with its body built in the add (its model read now; the add
    /// lists its spawn files, not built yet); a second npc of the row then comes with the model here: its body waits for
    /// those files as one whose prep runs does, and comes once they are built.</summary>
    void ModelHereWaits()
    {
        int obj = Built;
        foreach (var r in keepRows.Where(r => r != null && r.Id != row.Id).Take(8))
        {
            void Add(int o)
            {
                var n = new FieldAddNpc { ObjectId = o, NpcId = r.Id, Position = new V3(600 + o, 0, 0) };
                n.Stats[0] = (1000, 0); n.Stats[1] = (1000, 0); n.Stats[2] = (1000, 0);
                layer.Tracker.Events.Enqueue(new NpcAddedEvent(0, n));
            }
            workers = false;
            Add(obj);
            layer._Process(0);
            workers = true;
            bool built = npcs.ModelOf(obj) is { Placeholder: false };
            obj++;
            if (!built || pre.SpawnReady(r.Id)) continue;   // no model in this data, or its spawn files were built already
            int second = obj++;
            Add(second);
            layer._Process(0);
            Check(npcs.BodyPending(second), $"npc {r.Id} (model here, spawn effects not built) has its body in the add's frame");
            for (int k = 0; k < 4000 && npcs.BodyPending(second); k++) { pre.Step(); layer._Process(0); }
            Check(!npcs.BodyPending(second) && npcs.ModelOf(second) is { Placeholder: false }, $"npc {r.Id} with its model here has no body");
            Check(pre.SpawnReady(r.Id), $"npc {r.Id}'s body came before its spawn effects were built");
            GD.Print($"npc spawn effects: npc {r.Id} with its model here waited for its spawn effects");
            return;
        }
        fails.Add("no other row with a model and spawn effects not built to add with its model here");
    }

    void Finish()
    {
        SetProcess(false);
        RemoteLayer.BuffEffectPlayed -= Played;
        try { npcs?.DropModelPrep(); NifCache.Clear(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        if (covered != null) NpcBakes.Covered = covered;
        Settings.BakedNpcAnimation = baked;
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "npc spawn effects: ok" : $"npc spawn effects: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
