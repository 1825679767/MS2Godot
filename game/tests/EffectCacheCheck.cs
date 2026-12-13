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
/// Headless check (res://tests/effect_cache.tscn) that a skill's effect files are read and parsed once per process, not once
/// per field:
/// <list type="bullet">
/// <item>the effect xml table is one per data set (EffectTable.For), the ground effects', region skills' and taxi
/// stations' too;</item>
/// <item>after a field change (the first field's lease released, a new effect layer with its own model builder) the new
/// layer plays the same effects from the scenes the first one parsed (the old per-layer parse fails here);</item>
/// <item>repeated plays hold each scene once in the field's lease;</item>
/// <item>the scenes follow the model cache's rules: held while a field's lease holds them; once released a played scene goes
/// after the lifetime whoever cast it, since a play loads at DependTime (CNifEffect::FUN_14154d0d0, nifeffectparam.cpp:1268),
/// the own PC's too; a scene the own PC's skill preload listed (MySkill) never, and a play of it keeps that class;</item>
/// <item>a skill a field's preload listed for an npc first and then for the own PC (a skill the book gains in the field)
/// ends at the own PC's class, whether the npc's listing had stepped already or not: its scenes stay without a hold.</item>
/// </list>
/// MS2_FXCACHE_SKILL names the skill whose effects play (default 300001). Needs MS2_DATA and MS2_NIFXML (or local.cfg).
/// Quits with 0 when it holds, else 1.
/// </summary>
public partial class EffectCacheCheck : Node
{
    public override void _Ready()
    {
        var fails = new List<string>();
        bool sweeps = NifCache.TimerSweeps;
        NifCache.TimerSweeps = false;
        try { Run(fails); }
        catch (Exception e) { fails.Add(e.ToString()); }
        NifCache.TimerSweeps = sweeps;
        GD.Print($"effect cache: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static readonly MethodInfo SceneOf = typeof(CombatLayer).GetMethod("Scene", BindingFlags.NonPublic | BindingFlags.Instance);
    static readonly MethodInfo KeyOf = typeof(CombatLayer).GetMethod("SceneKey", BindingFlags.NonPublic | BindingFlags.Static);
    static readonly MethodInfo TableFor = typeof(EffectTable).GetMethod("For", BindingFlags.Public | BindingFlags.Static);
    static readonly FieldInfo LeaseOf = typeof(CombatLayer).GetField("Lease");
    static readonly FieldInfo Held = typeof(NifCache.Lease).GetField("held", BindingFlags.NonPublic | BindingFlags.Instance);

    PackSet packs;
    Ms2.Formats.Nif.NifSpec spec;

    static EffectTable Table(PackSet packs) => TableFor?.Invoke(null, new object[] { packs }) as EffectTable ?? new EffectTable(packs);

    CombatLayer Layer(NifCache.Lease lease)
    {
        var parent = new Node3D();
        AddChild(parent);
        var c = new CombatLayer(packs, new ModelBuilder(spec, packs), Table(packs), parent);
        LeaseOf?.SetValue(c, lease);
        return c;
    }

    static EffectScene Scene(CombatLayer c, string nif) => (EffectScene)SceneOf.Invoke(c, new object[] { nif });

    void Play(CombatLayer c, IEnumerable<string> xmls, int kind)
    {
        foreach (var x in xmls) c.PlayEffect(x, Vector3.Zero, 0f, kind);
    }

    void Run(List<string> fails)
    {
        void Check(bool ok, string what) { if (!ok) fails.Add(what); }
        packs = PackSet.Shared(Settings.DataDir);
        spec = ModelBuilder.SharedSpec(Settings.NifXml);
        NifCache.Clear();

        // the skill's effect xmls (its motions' files, as the client's PreloadSkill walks them) and their nif files
        int skill = int.TryParse(System.Environment.GetEnvironmentVariable("MS2_FXCACHE_SKILL"), out var s) ? s : 300001;
        var skills = SkillTable.For(packs);
        var xmls = new List<string>();
        for (int i = 0, n = skills.MotionCount(skill, 1); i < n; i++)
        {
            var mo = skills.Motion(skill, 1, i);
            var files = new List<string> { mo.MotionEffect, mo.EndEffect, mo.LoopEffect, mo.SplashInvokeEffect };
            if (mo.TagEffects != null) files.AddRange(mo.TagEffects.Values);
            files.AddRange(mo.HitEffects);
            xmls.AddRange(files.Where(f => !string.IsNullOrEmpty(f) && !xmls.Contains(f)));
        }
        var table = Table(packs);
        var nifs = xmls.SelectMany(x => table.Get(x) ?? new List<EffectPart>()).Select(p => p.FilePath)
            .Where(f => f != null && f.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (nifs.Count == 0) { fails.Add($"skill {skill}: no effect nif to play"); return; }

        Check(TableFor != null && ReferenceEquals(Table(packs), Table(packs)), "the effect xml table is not one per data set");
        // the field's other effect players (ground effects, region skills, taxi stations) read the same table
        var mb0 = new ModelBuilder(spec, packs);
        var players = new object[]
        {
            new Ms2Godot.World.GroundEffects(packs, mb0), new Ms2Godot.World.RegionSkills(packs, mb0),
            Activator.CreateInstance(typeof(Ms2Godot.World.TaxiStations), BindingFlags.NonPublic | BindingFlags.Instance, null,
                new object[] { packs, mb0, new List<FieldEntity>(), 0, (Func<bool>)(() => false) }, null),
        };
        foreach (var p in players)
        {
            var t = p.GetType().GetField("table", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(p);
            Check(ReferenceEquals(t, Table(packs)), $"{p.GetType().Name} reads its own effect xml table, not the data set's");
            ((Node)p).Free();
        }
        Check(LeaseOf != null, "an effect layer takes no field lease");
        Check(KeyOf != null, "no cache key for effect scenes");

        // field 1: an npc's effects, then the field goes (its lease released)
        var l1 = new NifCache.Lease();
        var c1 = Layer(l1);
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        Play(c1, xmls, Ms2.Audio.SoundMusicEffectState.CasterNpc);
        double ms1 = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        var first = nifs.Select(f => Scene(c1, f)).ToList();
        int loaded = first.Count(x => x != null);
        Check(loaded > 0, "no effect scene loaded");
        l1.Dispose();

        // field 2: a new layer and model builder play the same effects
        var l2 = new NifCache.Lease();
        var c2 = Layer(l2);
        t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        Play(c2, xmls, Ms2.Audio.SoundMusicEffectState.CasterNpc);
        double ms2 = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        var second = nifs.Select(f => Scene(c2, f)).ToList();
        int same = first.Zip(second).Count(p => p.First != null && ReferenceEquals(p.First, p.Second));
        Check(same == loaded, $"after a field change {loaded - same} of {loaded} effect scenes were parsed again");
        GD.Print($"effect cache: skill {skill}, {xmls.Count} effect files, {loaded} scenes; first field plays {ms1:0.0} ms, second field {ms2:0.0} ms");

        // repeated plays: each scene once in the lease
        int heldBefore = (Held?.GetValue(l2) as System.Collections.ICollection)?.Count ?? -1;
        Play(c2, xmls, Ms2.Audio.SoundMusicEffectState.CasterNpc);
        Play(c2, xmls, Ms2.Audio.SoundMusicEffectState.CasterNpc);
        int heldAfter = (Held?.GetValue(l2) as System.Collections.ICollection)?.Count ?? -1;
        Check(heldBefore == loaded && heldAfter == heldBefore, $"the field's lease holds {heldBefore} entries for {loaded} scenes, {heldAfter} after two more plays");

        if (KeyOf == null) return;
        bool Kept(string nif)
        {
            string key = (string)KeyOf.Invoke(null, new object[] { nif.Replace('\\', '/').ToLowerInvariant() });
            // DependTime is the weakest class: asking at it never changes a kept entry's class
            return NifCache.Model<object>(packs, key, NifCache.CacheClass.DependTime, null, () => null) != null;
        }
        var loadedNifs = nifs.Where((f, i) => first[i] != null).ToList();
        double Far() => NifCache.Clock() + NifCache.LifetimeSec * 10;

        NifCache.Sweep(Far());
        Check(loadedNifs.All(Kept), "a scene the field holds went in a sweep");
        l2.Dispose();
        NifCache.Sweep(Far());
        Check(!loadedNifs.Any(Kept), "an npc's effect scene stayed after its lifetime with no field holding it");

        // the own PC's plays load at DependTime: a scene only a play loaded goes 121 s after its last use once no field holds it
        var l3 = new NifCache.Lease();
        var c3 = Layer(l3);
        Play(c3, xmls, Ms2.Audio.SoundMusicEffectState.CasterMyPc);
        foreach (var f in loadedNifs) Scene(c3, f);
        l3.Dispose();
        NifCache.Sweep(NifCache.Clock() + NifCache.LifetimeSec + 1);
        int stayed = loadedNifs.Count(Kept);
        Check(stayed == 0, $"{stayed} of {loadedNifs.Count} own PC effect scenes only a play loaded stayed 121 s idle with no field holding them");

        // the same files listed by the own PC's skill preload (PreloadSkill, class MySkill) stay without a hold, plays too
        var mbPre = new ModelBuilder(spec, packs);
        foreach (var f in loadedNifs)
            CombatLayer.SharedScene(packs, mbPre, f.Replace('\\', '/').ToLowerInvariant(), CombatLayer.ClassOf(Ms2.Audio.SoundMusicEffectState.CasterMyPc), null, "preload");
        var l4 = new NifCache.Lease();
        var c4 = Layer(l4);
        Play(c4, xmls, Ms2.Audio.SoundMusicEffectState.CasterMyPc);
        foreach (var f in loadedNifs) Scene(c4, f);
        l4.Dispose();
        NifCache.Sweep(NifCache.Clock() + NifCache.LifetimeSec + 1);
        NifCache.Sweep(Far());
        Check(loadedNifs.All(Kept), "the own PC's preloaded effect scenes went in a sweep after a play");

        // a field's preload: the skill listed for an npc, then for the own PC (before or after the npc's steps)
        var preType = typeof(CombatLayer).Assembly.GetType("Ms2Godot.Net.EffectPreload");
        Check(preType != null, "no effect preload");
        if (preType != null)
            foreach (bool steppedFirst in new[] { false, true })
            {
                NifCache.Clear();
                var l5 = new NifCache.Lease();
                dynamic pre = Activator.CreateInstance(preType, packs, new ModelBuilder(spec, packs), l5);
                AddChild(pre);
                pre.AddSkill(skill, 1, Ms2.Audio.SoundMusicEffectState.CasterNpc);
                if (steppedFirst) while (pre.Step()) { }
                pre.AddSkill(skill, 1, Ms2.Audio.SoundMusicEffectState.CasterMyPc);
                while (pre.Step()) { }
                l5.Dispose();
                pre.Free();
                NifCache.Sweep(NifCache.Clock() + NifCache.LifetimeSec + 1);
                NifCache.Sweep(Far());
                int went = loadedNifs.Count(n => !Kept(n));
                Check(went == 0, $"{went} of {loadedNifs.Count} effect scenes the preload listed for an npc and then for the own PC "
                    + $"({(steppedFirst ? "after" : "before")} the npc's steps) went in a sweep");
            }
        NifCache.Clear();
    }
}
