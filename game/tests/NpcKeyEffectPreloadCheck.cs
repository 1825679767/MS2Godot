using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/npc_key_effect_preload.tscn) that the effects an npc body's text keys play (an "effect_" or
/// "ani_eff_" key of any of its sequences, PCBase::TextKeyEvent on the npc: a regen pillar, body effects, dead effects)
/// are listed in the field's effect preload as the npc layer's model prep takes each row's model
/// (NpcLayer.ListKeyEffects, EffectPreload.AddBodyKeys), so a row's first death or regen in play reads, parses and decodes
/// none of them in its frame:
/// - every file the prepped rows' keys play (played here through PcEffectKeys as NpcLayer.StepNpcKeys hands them on) is
///   listed as an npc file, and nothing else is (the check lists no row effects or skills);
/// - the listed files are worked through by the preload's steps.
/// MS2_KEYFX_NPC (comma list, default 21000001,23000101,23000400,24000409: the bench's field mob and heavy bosses and a
/// field mob) names the rows; rows the data lacks are skipped. Quits with 0 when all hold, else 1.
/// </summary>
public partial class NpcKeyEffectPreloadCheck : Node3D
{
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    NpcLayer layer;
    EffectPreload pre;
    NifCache.Lease lease;
    List<int> ids;
    Func<bool> covered;
    long since;
    int frames;

    public override void _Ready()
    {
        covered = NpcBakes.Covered;
        NpcBakes.Covered = () => true;
        Settings.BakedNpcAnimation = false;
        var packs = PackSet.Shared(Settings.DataDir);
        var table = new NpcTable(packs);
        ids = (System.Environment.GetEnvironmentVariable("MS2_KEYFX_NPC") ?? "21000001,23000101,23000400,24000409")
            .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)
            .Where(id => table.Find(id) is { } r && !string.IsNullOrEmpty(r.Kfm)).ToList();
        if (ids.Count == 0) { fails.Add("none of the rows in this data"); Finish(); return; }
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        lease = new NifCache.Lease();
        AddChild(pre = new EffectPreload(packs, builder, lease));
        var gate = new World.OffscreenAnimation();
        AddChild(gate);
        layer = new NpcLayer(packs, builder, table, this) { GateOf = () => gate, Preload = pre };
        layer.PrepareModels(ids);
        since = Stopwatch.GetTimestamp();
    }

    public override void _Process(double delta)
    {
        if (layer == null) return;
        frames++;
        layer.Process((float)delta);
        if ((layer.ModelsQueued > 0 || layer.ClipsQueued > 0) && Stopwatch.GetElapsedTime(since).TotalSeconds < 120) return;
        Check(layer.ModelsQueued == 0, $"{layer.ModelsQueued} models still queued after {frames} frames");
        try
        {
            // what the rows' keys play on their bodies, as StepNpcKeys hands them to PcEffectKeys
            var played = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int handle = 0, keys = 0;
            var sink = new Ms2.Net.Replay.PcEffectKeys { Insert = f => played.Add(f), Spawn = f => { played.Add(f); return ++handle; }, Remove = _ => { } };
            foreach (int id in ids)
                foreach (var text in layer.ModelClipKeys(id))
                {
                    keys++;
                    if (!string.IsNullOrEmpty(text)) sink.Key(text, "s");
                }
            var listed = new HashSet<string>(pre.NpcFiles, StringComparer.OrdinalIgnoreCase);
            GD.Print($"npc key effect preload: {ids.Count} rows, {keys} keys, {played.Count} effects played, {listed.Count} listed ({NpcLayer.KeyEffectFiles} by the prep): {string.Join(", ", listed)}");
            Check(played.Count > 0, "the rows' keys play no effect (the check sees nothing)");
            var missing = played.Where(f => !listed.Contains(f)).ToList();
            Check(missing.Count == 0, $"key effects not in the preload: {string.Join(", ", missing)}");
            var extra = listed.Where(f => !played.Contains(f)).ToList();
            Check(extra.Count == 0, $"listed effects no key plays: {string.Join(", ", extra)}");
            int queued = EffectPreload.Queued, steps = 0;
            long t0 = Stopwatch.GetTimestamp();
            while (pre.Step() && Stopwatch.GetElapsedTime(t0).TotalSeconds < 120) steps++;
            GD.Print($"npc key effect preload: {queued} files queued, worked through in {steps} steps, {EffectPreload.Queued} left");
            Check(EffectPreload.Queued == 0, $"{EffectPreload.Queued} listed files left after the steps");
        }
        catch (Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        Finish();
    }

    void Finish()
    {
        SetProcess(false);
        try { layer?.DropModelPrep(); pre?.Free(); lease?.Dispose(); NifCache.Clear(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        if (covered != null) NpcBakes.Covered = covered;
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "npc key effect preload: ok" : $"npc key effect preload: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
