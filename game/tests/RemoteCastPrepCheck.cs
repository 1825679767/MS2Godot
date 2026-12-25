using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;
using V3 = System.Numerics.Vector3;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/remote_cast_prep.tscn) of another player's casts listed in the field's effect preload at its
/// spawn (RemoteLayer.PrefetchCasts, EffectPreload.AddSkill with the other-player kind), on a field stub that has a preload:
/// - the job is the one whose tab skills chain to the most effect files of their own (the actionSkill skills and the
///   additional effects a skill's attacks and level give, which <see cref="EffectPreload.SkillFiles"/> does not name), taken
///   from the preload's own walk on a preload outside the tree; the player levels as many of them as the field's budgets let
///   the prefetch take;
/// - after the spawn and the preload's steps, the first cast's effects (the cast's own files, then the chained skills' and
///   additional effects' files, played where a cast plays them) decode no texture or flipbook frame on the main thread;
/// - the other player's skills are not kept with the npcs' (their hit sounds stay the own pc's and the npcs');
/// - a second player of the same job and skills (the other gender) lists no file again.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class RemoteCastPrepCheck : Node3D
{
    const int Self = 1;
    const int OtherPc = Ms2.Audio.SoundMusicEffectState.CasterOtherPc;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    PackSet packs;
    ModelBuilder mb;
    FieldStub field;
    EffectPreload preload;
    RemoteLayer layer;

    public override void _Ready()
    {
        try { SetUp(); }
        catch (Exception ex) { fails.Add($"set up: {ex.GetType().Name}: {ex.Message}"); Done(); return; }
        _ = Guarded();
    }

    async System.Threading.Tasks.Task Guarded()
    {
        try { await Run(); }
        catch (Exception ex) { fails.Add($"run: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}"); }
        Done();
    }

    void SetUp()
    {
        Settings.BakedRemoteAnimation = false;
        packs = PackSet.Shared(Settings.DataDir);
        mb = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        field = new FieldStub(packs);
        AddChild(field);
        AddChild(new Camera3D { Current = true });   // the preload frees the effects it made once a frame drew them with a camera
        // the field's preload as Field's load makes it (Field.cs), before the layer reads it
        preload = new EffectPreload(packs, mb, field.ModelLease) { FrameBudgetMs = 50 };
        typeof(Field).GetProperty("EffectPreloader", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(field, preload);
        field.AddChild(preload);
        layer = new RemoteLayer(field, mb, Self) { ItemExists = _ => true };
        layer.Tracker.Entered(Self);
        layer.Numbered = (_, _, _) => { };
        layer.OwnPosition = () => V3.Zero;
    }

    async System.Threading.Tasks.Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    FieldAddUser User(int id, int gender, int job, IEnumerable<(int Id, int Level)> skills)
    {
        var u = new FieldAddUser { ObjectId = id, Position = new V3(id * 300, 0, 0), User = new UserBlock { Name = "r" + id, CharacterId = 1000 + id, Gender = (byte)gender, Job = job, JobCode = job, Level = 50 } };
        u.Stats[0].Health = 100; u.Stats[2].Health = 100;
        var (items, _) = Look.StarterLook.Build(packs, gender, job, new Dictionary<string, int>(), 0);
        for (int i = 0; i < items.Count; i++) if (items[i].Uid == 0) items[i].Uid = id * 100 + i;
        u.Equips.AddRange(items);
        foreach (var (s, lv) in skills) u.Skills.Add((s, lv, false, true));
        return u;
    }

    /// <summary>The files <see cref="EffectPreload.AddSkill"/> lists for another player's skill, on a preload outside the tree
    /// (nothing is built): the walk the prefetch hands the field's preload.</summary>
    List<string> Walk(int id, int level)
    {
        var probe = new EffectPreload(packs, mb, field.ModelLease);
        probe.AddSkill(id, level, OtherPc);
        var files = probe.NpcFiles.ToList();
        probe.Free();
        return files;
    }

    /// <summary>The main-thread decodes since <see cref="ModelBuilder.DecodedKeys"/> was set, less the face texture
    /// animation's frames (item_face/&lt;folder&gt;/&lt;file&gt;), which a shown face loads on its own clock.</summary>
    static List<string> Decodes(ModelBuilder b)
    {
        var n = new List<string>();
        foreach (var k in b.DecodedKeys)
            if (k.IndexOf("/item_face/", StringComparison.Ordinal) is int i && (i < 0 || k.IndexOf('/', i + 11) < 0)) n.Add(k);
        b.DecodedKeys = null;
        return n;
    }

    async System.Threading.Tasks.Task<List<string>> Play(IEnumerable<string> files)
    {
        mb.DecodedKeys = new();
        foreach (var f in files) layer.PlayEffect(f, Vector3.Zero, 0f, OtherPc);
        for (int i = 0; i < 60; i++) await Frame();   // flipbooks step their frames as they play
        return Decodes(mb);
    }

    async System.Threading.Tasks.Task Run()
    {
        await Frame();
        var skillTable = Ms2.Formats.World.SkillTable.For(packs);
        var jobs = Ms2.Ui.Skills.JobTable.Load(packs);
        const int gender = 1;

        // the job whose tab skills chain to the most files of their own, and its skills that the budgets let in
        (int Job, List<(int Id, int Level)> Skills, List<string> Own, List<string> Chain) best = (0, null, null, null);
        foreach (int job in new[] { 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110 })
        {
            if (jobs.GetJobData(job) is not { } jd) continue;
            var normals = CastPrefetch.Casts(packs, User(9, gender, job, Array.Empty<(int, int)>()).Equips, null);
            var own = new List<string>();
            var chain = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int seqs = 0;
            void Take((int Id, int Level) c)
            {
                var cast = EffectPreload.SkillFiles(skillTable, c.Id, Math.Max(1, c.Level)).ToList();
                foreach (var f in cast) if (seen.Add(f)) own.Add(f);
                foreach (var f in Walk(c.Id, c.Level)) if (seen.Add(f)) chain.Add(f);
            }
            foreach (var c in normals) { Take(c); seqs += CastPrefetch.Sequences(skillTable, new List<(int, int)> { c }).Count; }
            var ranked = new List<(int Id, int Level, int Chain, int Files, int Seqs)>();
            foreach (var sd in jd.Skills)
            {
                if (sd.JobLevel > 1) continue;
                int id = (int)sd.SkillId, lv = Math.Max(1, (int)jobs.GetSkillMaxLevel(sd.SkillId));
                var cast = EffectPreload.SkillFiles(skillTable, id, lv).ToList();
                var walk = Walk(id, lv);
                int extra = walk.Count(f => !cast.Contains(f, StringComparer.OrdinalIgnoreCase));
                if (extra > 0) ranked.Add((id, lv, extra, walk.Count, CastPrefetch.Sequences(skillTable, new List<(int, int)> { (id, lv) }).Count));
            }
            var picked = new List<(int Id, int Level)>();
            int files = own.Count + chain.Count;
            foreach (var r in ranked.OrderByDescending(r => r.Chain))
            {
                if (picked.Count == RemoteLayer.RemoteSkillsPerPlayer) break;
                // within the field's budgets, so the prefetch takes each (a cast past them is left to its first cast)
                if (files + r.Files > RemoteLayer.RemoteFileBudget - 8 || seqs + r.Seqs > RemoteLayer.RemoteSeqBudget - 8) continue;
                files += r.Files; seqs += r.Seqs;
                picked.Add((r.Id, r.Level));
                Take((r.Id, r.Level));
            }
            if (best.Chain == null || chain.Count > best.Chain.Count) best = (job, picked, own, chain);
        }
        Check(best.Chain is { Count: > 0 }, "no job's tab skills chain to a file of their own");
        if (best.Chain is not { Count: > 0 }) return;
        var levelled = best.Skills.Select(s => (s.Id, s.Level)).ToList();
        GD.Print($"remote cast prep: job {best.Job}, skills {string.Join(" ", levelled.Select(s => $"{s.Id}/{s.Level}"))}: {best.Own.Count} files of the casts, {best.Chain.Count} of their chained skills and additional effects");

        int skipped0 = layer.CastSkillsSkipped;
        layer.Tracker.AddUser(new UserAddedEvent(0, User(10, gender, best.Job, levelled), false));
        // by the clock: without a window 600 frames pass in less time than the workers need for the player's gear
        int n = 0;
        ulong until = Time.GetTicksMsec() + 5000;
        while ((!layer.Tracker.Events.IsEmpty || layer.HeldUsers > 0 || !layer.HasUser(10)) && (n++ < 600 || Time.GetTicksMsec() < until)) await Frame();
        Check(layer.HasUser(10), "the player was not shown");
        Check(layer.CastSkillsSkipped == skipped0, $"the prefetch left {layer.CastSkillsSkipped - skipped0} of the player's skills out (the scene picks them within the budgets)");
        n = 0;
        while (preload.Pending > 0 && n++ < 6000) await Frame();
        for (int i = 0; i < 4; i++) await Frame();
        Check(preload.Pending == 0, $"the preload still had {preload.Pending} files after {n} frames");
        int listed = preload.NpcFiles.Count;
        var chainSet = new HashSet<string>(preload.NpcFiles, StringComparer.OrdinalIgnoreCase);
        int chainListed = best.Chain.Count(chainSet.Contains);
        Check(preload.NpcSkills.Count == 0, $"the other player's skills were kept with the npcs' ({preload.NpcSkills.Count})");
        Check(layer.CastFilesPrefetched <= RemoteLayer.RemoteFileBudget,
            $"the prefetch took {layer.CastFilesPrefetched} files, past the field's {RemoteLayer.RemoteFileBudget} (chained files counted)");

        // the texture overrides the preload made stay in the cache until the field goes: before the cast no material holds
        // one, so the preload's own reference is what the cache's sweep sees (else it drops them after their lifetime)
        int overridesUnheld = preload.OverrideKeys.Count(k => NifCache.Texture(packs, k, NifCache.CacheClass.DependTime, () => null) is not { } t || t.GetReferenceCount() <= 1);
        Check(preload.Overrides == 0 || preload.OverrideKeys.Count > 0, $"the preload made {preload.Overrides} texture overrides and held none");
        Check(overridesUnheld == 0, $"{overridesUnheld} of the {preload.OverrideKeys.Count} texture overrides the preload made are held by nothing before the cast (the cache's sweep drops them)");
        // the first cast: its own files, then the chained skills' and additional effects' files
        var ownDecodes = await Play(best.Own);
        var chainDecodes = await Play(best.Chain);
        GD.Print($"remote cast prep: preload listed {listed} files ({chainListed} of {best.Chain.Count} chain files), built {preload.Built} and {preload.Overrides} texture overrides ({preload.OverrideKeys.Count} held), workers decoded {preload.DecodedOff} textures; "
            + $"first cast main-thread decodes: {ownDecodes.Count} for the cast's files, {chainDecodes.Count} for the chain files");
        foreach (var k in chainDecodes.Take(8)) GD.Print($"remote cast prep: chain decode on the main thread: {k}");
        Check(ownDecodes.Count == 0, $"the cast's own files decoded {ownDecodes.Count} textures on the main thread");
        Check(chainDecodes.Count == 0, $"the chained skills' and additional effects' files decoded {chainDecodes.Count} textures on the main thread (first {string.Join(", ", chainDecodes.Take(3))})");

        // the same job and skills on the other gender: its casts are new keys, the skills are walked already
        layer.Tracker.AddUser(new UserAddedEvent(0, User(11, 1 - gender, best.Job, levelled), false));
        n = 0;
        until = Time.GetTicksMsec() + 5000;
        while ((!layer.Tracker.Events.IsEmpty || layer.HeldUsers > 0 || !layer.HasUser(11)) && (n++ < 600 || Time.GetTicksMsec() < until)) await Frame();
        Check(layer.HasUser(11), "the second player was not shown");
        Check(preload.NpcFiles.Count == listed && preload.Pending == 0,
            $"a second player of the same skills listed {preload.NpcFiles.Count - listed} files again ({preload.Pending} pending)");
        GD.Print($"remote cast prep: second player, files listed {preload.NpcFiles.Count - listed} more");
    }

    void Done()
    {
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "remote cast prep: ALL OK" : $"remote cast prep: {fails.Count} failed");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
