using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/effect_preload.tscn) that a field's skill effects are built before their first play:
/// <list type="bullet">
/// <item>the preload (Net.EffectPreload) takes a skill, the own PC's level-up effects and npcs (their own spawn, keep, regen, damage and dead effects,
/// their row's skills, and the effects of the additional effects they have from their spawn), each skill and additional effect with
/// the skills and additional effects it hands on (the expected list is walked here from the client's PreloadSkill and
/// PreloadAdditional; files reached only through an actionAdditional row must be listed), and works the list through one
/// effect file per step;</item>
/// <item>after it every nif part's scene is in the model cache and every drawn mesh of it is built (EffectInstance's mesh
/// tables), so the first play neither parses nor builds: the model cache gains no entry and no mesh is built;</item>
/// <item>the preload holds the scenes in the field's lease once each, at the caster's class;</item>
/// <item>the effects it made wait in it, hidden, until a frame has drawn a camera with them (the renderer compiles their
/// shaders and pipelines then), and are freed after that; effects made after a camera frame (another npc's, while the
/// older ones are freed) are freed in their turn too.</item>
/// </list>
/// MS2_FXPRELOAD_SKILL (default 300001) and MS2_FXPRELOAD_NPC (comma list, default 23000101,24000405,21001036: a boss, a field
/// mob and a boss with spawn additional effects) name what is preloaded; MS2_FXPRELOAD_LATE (comma list, default 24000409,21420102) the npcs added after the camera
/// frame (the first whose effects are not made yet). Needs MS2_DATA and
/// MS2_NIFXML (or local.cfg). Quits with 0 when it holds, else 1.
/// </summary>
public partial class EffectPreloadCheck : Node
{
    readonly List<string> fails = new();
    bool sweeps;
    dynamic pre;
    NifCache.Lease lease;
    Node3D parent;
    int frame, warming, lateMade = -1;
    long drawn0;

    public override void _Ready()
    {
        sweeps = NifCache.TimerSweeps;
        NifCache.TimerSweeps = false;
        try { Run(fails); }
        catch (Exception e) { fails.Add(e.ToString()); }
        if (pre == null || fails.Count > 0) Finish();
        else warming = pre.Warming;
    }

    /// <summary>The made effects wait in the preload, hidden, until a frame has drawn a camera with them: three frames
    /// without a camera keep them all, then another npc's effects are made beside them after a camera frame, and the
    /// frames after free them all.</summary>
    public override void _Process(double delta)
    {
        if (pre == null) return;
        frame++;
        if (frame == 4)
        {
            if (pre.Warming != warming) fails.Add($"{warming - pre.Warming} made effects freed before a frame drew a camera");
            var cam = new Camera3D { Current = true };
            AddChild(cam);
            drawn0 = Engine.GetFramesDrawn();
        }
        if (frame == 5)
        {
            // made while the older ones are freed: the same sweep frees some and keeps others
            int built = pre.Built;
            foreach (int npc in (System.Environment.GetEnvironmentVariable("MS2_FXPRELOAD_LATE") ?? "24000409,21420102")
                .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse))
            {
                pre.AddNpc(npc);
                while (pre.Step()) { }
                if (pre.Built > built) break;
            }
            lateMade = pre.Built - built;
        }
        if (frame == 9)
        {
            // a headless run draws no frame (Engine.GetFramesDrawn stays), so nothing is freed there either
            if (Engine.GetFramesDrawn() == drawn0) GD.Print("effect preload: no frame drawn (headless), the free after a camera frame is not checked");
            else
            {
                if (lateMade <= 0) fails.Add("the npcs added after the camera frame made no effect");
                if (pre.Warming != 0) fails.Add($"{pre.Warming} of {warming + lateMade} made effects still held after frames with a camera");
            }
            Finish();
        }
    }

    void Finish()
    {
        try
        {
            if (pre != null) pre.Free();
            lease?.Dispose();
            parent?.QueueFree();
            NifCache.Clear();
        }
        catch (Exception e) { fails.Add(e.ToString()); }
        pre = null;
        NifCache.TimerSweeps = sweeps;
        GD.Print($"effect preload: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static readonly Type PreloadType = typeof(CombatLayer).Assembly.GetType("Ms2Godot.Net.EffectPreload");
    static int QueuedAll() => (int)PreloadType.GetProperty("Queued", BindingFlags.Public | BindingFlags.Static).GetValue(null);
    static readonly FieldInfo Meshes = typeof(EffectInstance).GetField("builtMeshes", BindingFlags.NonPublic | BindingFlags.Static);
    static readonly FieldInfo SkinMeshes = typeof(EffectInstance).GetField("builtSkinMeshes", BindingFlags.NonPublic | BindingFlags.Static);
    static readonly FieldInfo Held = typeof(NifCache.Lease).GetField("held", BindingFlags.NonPublic | BindingFlags.Instance);

    static bool IsBuilt(EffectMesh em)
    {
        foreach (var f in new[] { Meshes, SkinMeshes })
            if (f?.GetValue(null) is System.Runtime.CompilerServices.ConditionalWeakTable<EffectMesh, ArrayMesh> t && t.TryGetValue(em, out _)) return true;
        return false;
    }

    void Run(List<string> fails)
    {
        void Check(bool ok, string what) { if (!ok) fails.Add(what); }
        var packs = PackSet.Shared(Settings.DataDir);
        var spec = ModelBuilder.SharedSpec(Settings.NifXml);
        NifCache.Clear();
        int skill = int.TryParse(System.Environment.GetEnvironmentVariable("MS2_FXPRELOAD_SKILL"), out var s) ? s : 300001;
        var npcs = (System.Environment.GetEnvironmentVariable("MS2_FXPRELOAD_NPC") ?? "23000101,24000405,21001036")
            .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToList();
        if (PreloadType == null) { fails.Add("no effect preload"); return; }

        // the files: the skill's (as the own PC's) and the npc's skills' (as an npc's)
        var skills = SkillTable.For(packs);
        var table = EffectTable.For(packs);
        var npcTable = World.FieldContents.Npcs(packs);
        var buffs = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage).Additional;
        var mine = Walk(skills, buffs, skill, 1).ToList();
        // the own PC's level-up and job change effects (OnLevelUp, OnPrestige kind 2, the Job packet mode 2: CommonResource
        // paths), which play without a skill
        var tables = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage);
        var common = EffectPreload.OwnCommonEffectKeys.Select(tables.CommonResource).ToList();
        Check(common.All(x => !string.IsNullOrEmpty(x) && table.Get(x) is { Count: > 0 }), $"an own common effect names no effect file: {string.Join(", ", common)}");
        mine = mine.Union(common, StringComparer.OrdinalIgnoreCase).ToList();
        var own = new List<string>();
        var theirs = new List<string>();
        var spawnBuffs = new List<string>();
        var npcChainOnly = new List<string>();
        foreach (int npc in npcs)
        {
            var row = npcTable.Find(npc);
            Check(row != null, $"npc {npc} not in the npc table");
            if (row == null) continue;
            own.AddRange(new[] { row.KeepEffect, row.CreateEffect, row.RegenEffect, row.DamageEffect, row.DeadEffect }.Where(x => !string.IsNullOrEmpty(x)));
            var rowSkills = row.SkillIds.Select((id, i) => (id, row.SkillLevel(i))).ToList();
            theirs.AddRange(Walk(skills, buffs, rowSkills));
            // the files its skills reach only through an additional effect (an attack's or the level's actionAdditional)
            npcChainOnly.AddRange(Walk(skills, buffs, rowSkills).Except(Walk(skills, buffs, rowSkills, false), StringComparer.OrdinalIgnoreCase));
            // the additional effects it has from its spawn, with what they hand on
            spawnBuffs.AddRange(WalkBuffs(skills, buffs, row.BuffIds.Select((id, i) => (id, row.BuffLevel(i)))));
        }
        npcChainOnly = npcChainOnly.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        own = own.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        spawnBuffs = spawnBuffs.Distinct(StringComparer.OrdinalIgnoreCase).Except(own.Concat(theirs), StringComparer.OrdinalIgnoreCase).ToList();
        theirs = own.Concat(theirs).Concat(spawnBuffs).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        GD.Print($"effect preload: npcs {string.Join(",", npcs)} have {spawnBuffs.Count} effect files of spawn additional effects alone");
        Check(spawnBuffs.Count > 0, $"npcs {string.Join(",", npcs)} have no effect file of a spawn additional effect (<additionalEffect>) the rest lacks");
        Check(mine.Count > 0, $"skill {skill} names no effect file");
        GD.Print($"effect preload: npcs {string.Join(",", npcs)} reach {npcChainOnly.Count} effect files only through an actionAdditional row");
        Check(mine.Count > 0 && npcChainOnly.Count > 0, "no file reached only through an actionAdditional row");
        Check(own.Count > 0, $"npcs {string.Join(",", npcs)} name no spawn, keep, regen, damage or dead effect");
        Check(theirs.Count > own.Count, $"npcs {string.Join(",", npcs)} name no skill effect file");

        lease = new NifCache.Lease();
        var mb = new ModelBuilder(spec, packs);
        pre = Activator.CreateInstance(PreloadType, packs, mb, lease);
        AddChild(pre);     // a field's preload is in the tree (Field adds it before its list); Queued counts those
        pre.AddSkill(skill, 1, Ms2.Audio.SoundMusicEffectState.CasterMyPc);
        pre.AddOwnCommon(new Func<string, string>(tables.CommonResource));
        foreach (int npc in npcs) pre.AddNpc(npc);
        var preListed = new HashSet<string>(((IEnumerable<string>)pre.OwnFiles).Concat((IEnumerable<string>)pre.NpcFiles), StringComparer.OrdinalIgnoreCase);
        var unlisted = npcChainOnly.Where(x => !preListed.Contains(x)).ToList();
        Check(unlisted.Count == 0, $"{unlisted.Count} files reached only through an actionAdditional row not listed: {string.Join(", ", unlisted.Take(5))}");
        int files = mine.Union(theirs, StringComparer.OrdinalIgnoreCase).Count();
        // the queued count the field's loading screen waits on (FieldContents' settle): every listed file until its step
        Check(QueuedAll() == files, $"{QueuedAll()} files counted queued for {files} listed");
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        // a step makes at most one effect, after workers read and parsed its file's new scenes and decoded their textures:
        // the steps neither parse a scene nor decode a texture themselves (the model and texture caches were cleared above)
        int steps = 0, most = 0;
        double longest = 0;
        var slow = new List<string>();
        for (;;)
        {
            int made0 = pre.Built;
            var s0 = System.Diagnostics.Stopwatch.GetTimestamp();
            if (!pre.Step()) break;
            double sm = System.Diagnostics.Stopwatch.GetElapsedTime(s0).TotalMilliseconds;
            longest = Math.Max(longest, sm);
            if (sm > 16) slow.Add($"{steps}:{sm:0}");
            steps++;
            most = Math.Max(most, pre.Built - made0);
        }
        double ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        GD.Print($"effect preload: steps over 16 ms (step:ms): {string.Join(' ', slow)}");
        Check(most <= 1, $"a step made {most} effects (one a step)");
        GD.Print($"effect preload: {files} files in {steps} steps, {pre.Built} effects made, {ms:0} ms (longest step {longest:0} ms); " +
                 $"workers parsed {pre.ParsedOff} scenes and decoded {pre.DecodedOff} textures, the steps {pre.ParsedInStep} and {pre.DecodedInStep}");
        Check(pre.Files == files && steps >= files, $"{pre.Files} files worked through in {steps} steps for {files} effect files");
        Check(pre.ParsedOff > 0 && pre.DecodedOff > 0, $"workers parsed {pre.ParsedOff} scenes and decoded {pre.DecodedOff} textures");
        Check(pre.ParsedInStep == 0 && pre.DecodedInStep == 0, $"the steps parsed {pre.ParsedInStep} scenes and decoded {pre.DecodedInStep} textures themselves");
        Check(QueuedAll() == 0, $"{QueuedAll()} files counted queued after the list was worked through");

        // a worker's texture decode (ModelBuilder.DecodeOffThread, each field's effects and npcs) reads the file into a reused
        // buffer and hands the engine a span of it: the same texture decoded again allocates no array of the file (a texture
        // over 1 MB was a new large-object array per decode, and the stock GC never compacts that heap)
        var texArchive = mb.TextureArchives[0];
        string big = null;
        int scanned = 0;
        foreach (var e in packs.List(texArchive).Where(e => e.EndsWith(".dds", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(e => e, StringComparer.Ordinal))
        {
            scanned++;
            int size = packs.Read(texArchive, e).Length;
            if (size >= 1 << 20 && size <= 4 << 20) { big = e; break; }
        }
        Check(big != null, $"no texture of 1-4 MB in {texArchive} ({scanned} read)");
        if (big != null)
        {
            using (var first = mb.DecodeOffThread(texArchive, big)) Check(first != null, $"{big} not decoded");
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            using var again = mb.DecodeOffThread(texArchive, big);
            long took = GC.GetAllocatedBytesForCurrentThread() - a0;
            GD.Print($"effect preload: {big} ({scanned} read to find it) decoded again allocated {took / 1024} KB, {again?.GetWidth()}x{again?.GetHeight()} {again?.GetFormat()}");
            Check(again != null && !again.IsEmpty(), $"{big} decoded again is empty");
            Check(took < 256 << 10, $"{big} decoded again allocated {took / 1024} KB (a new array of the file)");
        }

        // only a preload in the tree counts its files: one given files out of the tree counts none (no count is left
        // behind if it is freed there), counts them once added, and no longer once it leaves the tree or is freed
        dynamic gone = Activator.CreateInstance(PreloadType, packs, new ModelBuilder(spec, packs), lease);
        foreach (int npc in npcs) gone.AddNpc(npc);
        int left = gone.Pending;
        Check(left > 0 && QueuedAll() == 0, $"{QueuedAll()} files counted queued for a preload out of the tree with {left} listed");
        AddChild(gone);
        Check(QueuedAll() == left, $"{QueuedAll()} files counted queued for a second preload's {left}");
        RemoveChild(gone);
        Check(QueuedAll() == 0, $"{QueuedAll()} files still counted queued after the preload holding them left the tree");
        AddChild(gone);
        Check(QueuedAll() == left, $"{QueuedAll()} files counted queued after the preload came back to the tree with {left} listed");
        RemoveChild(gone);
        gone.Free();
        Check(QueuedAll() == 0, $"{QueuedAll()} files still counted queued after the preload holding them was freed");

        // every nif part's scene is in the model cache and its drawn meshes are built
        var nifs = mine.Concat(theirs).SelectMany(x => table.Get(x) ?? new List<EffectPart>())
            .Where(p => p.Type == "nif" && p.FilePath != null && p.FilePath.EndsWith(".nif", StringComparison.OrdinalIgnoreCase))
            .Select(p => p.FilePath.Replace('\\', '/').ToLowerInvariant()).Distinct().ToList();
        int scenes = 0, meshes = 0, unbuilt = 0;
        foreach (var nif in nifs)
        {
            var sc = NifCache.Model<EffectScene>(packs, CombatLayer.SceneKey(nif), NifCache.CacheClass.DependTime, null, () => null);
            if (sc == null) { if (packs.Exists(CombatLayer.EffectArchive, nif)) fails.Add($"{nif}: not in the model cache after the preload"); continue; }
            scenes++;
            foreach (var em in sc.Meshes.Where(m => !m.Master)) { meshes++; if (!IsBuilt(em)) unbuilt++; }
        }
        Check(scenes > 0, "no scene preloaded");
        Check(unbuilt == 0, $"{unbuilt} of {meshes} drawn meshes not built by the preload");
        int heldN = (Held?.GetValue(lease) as System.Collections.ICollection)?.Count ?? -1;
        Check(heldN == scenes, $"the lease holds {heldN} entries for {scenes} scenes");

        // the first play through the field's effect layer: no parse, no mesh build
        parent = new Node3D();
        AddChild(parent);
        var combat = new CombatLayer(packs, mb, table, parent) { Lease = lease };
        var before = NifCache.Count.Models;
        int built0 = BuiltCount();
        t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        foreach (var x in mine) combat.PlayEffect(x, Vector3.Zero, 0f, Ms2.Audio.SoundMusicEffectState.CasterMyPc);
        foreach (var x in theirs) combat.PlayEffect(x, Vector3.Zero, 0f, Ms2.Audio.SoundMusicEffectState.CasterBoss);
        double play = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        Check(NifCache.Count.Models == before, $"the first play parsed {NifCache.Count.Models - before} scenes the preload did not");
        Check(BuiltCount() == built0, $"the first play built {BuiltCount() - built0} meshes the preload did not");
        GD.Print($"effect preload: skill {skill} + npcs {string.Join(",", npcs)} ({own.Count} own effects): {steps} effect files, {scenes} scenes, {meshes} meshes in {ms:0.0} ms; first play {play:0.0} ms");
        int made = pre.Built, waiting = pre.Warming;
        Check(made > 0 && waiting == made, $"{waiting} made effects wait for a frame, {made} made");
    }

    /// <summary>The drawn meshes built so far in the mesh tables (both kinds).</summary>
    static int BuiltCount()
    {
        int c = 0;
        foreach (var f in new[] { Meshes, SkinMeshes })
            if (f?.GetValue(null) is System.Runtime.CompilerServices.ConditionalWeakTable<EffectMesh, ArrayMesh> t) c += t.Count();
        return c;
    }

    /// <summary>
    /// The effect files the client's preload loads for skills at their levels, written from SkillDataTableCli::PreloadSkill
    /// (skilldatatablecli.cpp:102-190) and PreloadAdditional (:194-232), not from the preload it checks: per motion its
    /// effects (with the loop keep and loop end effects the preload adds), tag effects, attack and hit effects; each
    /// attack's actionSkill skills but the skill itself; with <paramref name="chains"/> each attack's and the level's
    /// actionAdditional effects, and each additional effect's files, its Skill skills and its Additional effects but itself.
    /// Each skill or effect and level once; empty files dropped, each file once.
    /// </summary>
    static List<string> Walk(SkillTable skills, Ms2.Ui.Skills.AdditionalTable buffs, IEnumerable<(int Id, int Level)> roots, bool chains = true)
    {
        var into = new List<string>();
        var seenSkills = new HashSet<(int, int)>();
        var seenBuffs = new HashSet<(int, int)>();
        foreach (var (id, level) in roots) WalkSkill(skills, buffs, id, level, into, seenSkills, seenBuffs, chains);
        return into.Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    static List<string> Walk(SkillTable skills, Ms2.Ui.Skills.AdditionalTable buffs, int id, int level) => Walk(skills, buffs, new[] { (id, level) });

    /// <summary>The files of additional effects at their levels and what they hand on (<see cref="Walk"/>).</summary>
    static List<string> WalkBuffs(SkillTable skills, Ms2.Ui.Skills.AdditionalTable buffs, IEnumerable<(int Id, int Level)> roots)
    {
        var into = new List<string>();
        var seenSkills = new HashSet<(int, int)>();
        var seenBuffs = new HashSet<(int, int)>();
        foreach (var (id, level) in roots) WalkBuff(skills, buffs, id, level, into, seenSkills, seenBuffs);
        return into.Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    static void WalkSkill(SkillTable skills, Ms2.Ui.Skills.AdditionalTable buffs, int id, int level, List<string> into,
        HashSet<(int, int)> seenSkills, HashSet<(int, int)> seenBuffs, bool chains)
    {
        int lv = Math.Max(1, level);
        if (id <= 0 || !seenSkills.Add((id, lv))) return;
        for (int i = 0, n = skills.MotionCount(id, lv); i < n; i++)
        {
            if (skills.Motion(id, lv, i) is not { } mo) continue;
            into.AddRange(new[] { mo.MotionEffect, mo.SplashInvokeEffect, mo.LoopEffect, mo.EndEffect, mo.SplashEndEffect,
                mo.SplashDurationCastEffect, mo.LoopKeepEffect, mo.LoopEndEffect });
            if (mo.TagEffects != null) into.AddRange(mo.TagEffects.Values);
            into.AddRange(mo.AttackEffects);
            into.AddRange(mo.HitEffects);
            foreach (var (s, sl) in mo.ActionSkills)
                if (s != id) WalkSkill(skills, buffs, s, sl, into, seenSkills, seenBuffs, chains);
            if (chains)
                foreach (var (b, bl) in mo.ActionAdditionals) WalkBuff(skills, buffs, b, bl, into, seenSkills, seenBuffs);
        }
        if (chains)
            foreach (var (b, bl) in skills.LevelAdditionals(id, lv)) WalkBuff(skills, buffs, b, bl, into, seenSkills, seenBuffs);
    }

    static void WalkBuff(SkillTable skills, Ms2.Ui.Skills.AdditionalTable buffs, int id, int level, List<string> into,
        HashSet<(int, int)> seenSkills, HashSet<(int, int)> seenBuffs)
    {
        int lv = Math.Max(1, level);
        if (id <= 0 || !seenBuffs.Add((id, lv)) || buffs.GetLevel((uint)id, (ushort)lv) is not { } data) return;
        into.AddRange(new[] { data.StartEffect, data.KeepEffect, data.StopEffect, data.InvokeEffect });
        if (data.OverlapKeep is { } o)
            foreach (var rows in new[] { o.Start, o.Keep, o.End })
                if (rows != null) into.AddRange(rows.Select(e => e.Effect));
        foreach (var (s, sl) in data.Skills) WalkSkill(skills, buffs, (int)s, sl, into, seenSkills, seenBuffs, true);
        foreach (var (b, bl) in data.Additionals)
            if (b != (uint)id) WalkBuff(skills, buffs, (int)b, bl, into, seenSkills, seenBuffs);
    }
}
