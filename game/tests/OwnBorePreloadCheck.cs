using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/own_bore_preload.tscn, game data; pass -- --gender m for the male body) of the own PC's idle
/// bore effects in the field's own preload (Field.ListOwnBoreEffects):
/// - the effects the bores' text keys play on the own body (the emo_ keys through the face item's emotion group, PCBase::
///   TextKeyEvent pcbase.cpp:1009-1039, and the effect_/ani_eff_ keys) are all listed as own files
///   (EffectPreload.AddOwnBodyKeys with ActionAnims.ActTextKeys), so the first bore after BoreWaitingTickMs reads and
///   builds none of them, nor their sounds, in its frame;
/// - nothing else is listed (only the own body's group, not every emotion of every character);
/// - the key read after the bore prefetch reads no kf again (ActionAnims.KfRead).
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class OwnBorePreloadCheck : Node3D
{
    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    int frames;

    void Expect(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _Process(double delta)
    {
        if (++frames != 3) return;
        SetProcess(false);
        NifCache.Lease lease = null;
        Net.EffectPreload pre = null;
        try
        {
            var packs = PackSet.Shared(Settings.DataDir);
            var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
            builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
            var (visual, anim, md, bodyDir) = Look.PlayerLook.Build(builder, packs);
            var pc = Player.Create(visual, anim, faceGrids);
            pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
            AddChild(pc);
            pc.SetProcess(false);
            pc.SetPhysicsProcess(false);
            pc.SetFace(Look.FaceTexture.For(visual, builder, packs, pc.Gender));
            Expect(pc.FaceEmotion?.Group != null, $"{bodyDir}: the face item has no emotion group");

            // as SpawnPlayer: the bore prefetch, then the keys read after it
            var bores = Enumerable.Range(0, pc.Anims.Count(ActionAnims.Act.Bore)).Select(i => pc.Anims.EntryName(ActionAnims.Act.Bore, i))
                .Where(n => n != null).ToList();
            Expect(bores.Count > 0, $"{bodyDir}: the body has no BORE entries");
            int read0 = ActionAnims.KfRead;
            pc.Anims.PrefetchAct(ActionAnims.Act.Bore);
            var task = pc.Anims.ActTextKeys(ActionAnims.Act.Bore);
            if (!task.Wait(TimeSpan.FromSeconds(60))) throw new TimeoutException("the bore keys task did not finish");
            int reads = ActionAnims.KfRead - read0;
            int distinct = bores.Select(n => n.ToLowerInvariant()).Distinct().Count();
            Expect(reads <= distinct, $"{bodyDir}: {reads} kf reads for {distinct} bore sequences (the key read read them again)");

            // as ListOwnBoreEffects
            lease = new NifCache.Lease();
            pre = new Net.EffectPreload(packs, builder, lease);
            pre.AddOwnBodyKeys(task.Result, pc.FaceEmotion?.Group);
            var listed = new HashSet<string>(pre.OwnFiles, StringComparer.OrdinalIgnoreCase);

            // what each bore's keys play on the own body: the face's emotion effects and the body's effect keys
            var played = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int handle = 0;
            if (pc.FaceEmotion != null) pc.FaceEmotion.EffectHost = (f => { played.Add(f); return ++handle; }, _ => { });
            var bodyKeys = new Ms2.Net.Replay.PcEffectKeys { Insert = f => played.Add(f), Spawn = f => { played.Add(f); return ++handle; }, Remove = _ => { } };
            long now = 100_000;
            foreach (var bore in bores)
            {
                var kf = pc.Anims.KfOf(bore);
                if (kf == null) continue;
                foreach (var (_, text) in kf.TextKeys)
                {
                    now += 60_000;
                    pc.FaceEmotion?.TextKey(text, now);
                    bodyKeys.Key(text, bore);
                }
            }
            GD.Print($"own bore preload: {bodyDir}, {bores.Count} bores, {task.Result.Count} keys, {reads} kf reads, {played.Count} played, {listed.Count} listed: {string.Join(", ", listed)}");
            Expect(played.Count > 0, $"{bodyDir}: the bores play no effect (the check sees nothing)");
            var missing = played.Where(f => !listed.Contains(f)).ToList();
            Expect(missing.Count == 0, $"{bodyDir}: bore effects not in the own preload: {string.Join(", ", missing)}");
            var extra = listed.Where(f => !played.Contains(f)).ToList();
            Expect(extra.Count == 0, $"{bodyDir}: listed effects no bore plays: {string.Join(", ", extra)}");
        }
        catch (Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        try { pre?.Free(); lease?.Dispose(); NifCache.Clear(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "own bore preload: ok" : $"own bore preload: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
