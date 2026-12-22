using System.Collections.Generic;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/magic_projectile.tscn, game data) that a skill's flying projectile is drawn and travels: the arrow
/// effect of a magic (CMagic::FUN_14145e960 @0x14145e960, magicdata.cpp:914-935) is played with the magic's own scene node as
/// the request's node, so its attachToNode parts (parentNode "Scene Root") hang on that node (CNifEffect::AttachToModelNode
/// @0x14154bdd0, nifeffectparam.cpp:1079-1113, falls back to m_hNode when GetObjectByName finds none) and move with it.
/// - The wizard's Ice Spear (10300051) fired at a target 600 away through <see cref="OwnTagMagics"/> and
///   <see cref="RemoteLayer.SyncOwnSceneEffects"/>: its ball nif is made under the magic's holder, sits at the magic's point,
///   and that point moves toward the target over the flight.
/// - The whole list: every arrow record attack (attackMethodType 1, or a GMS2 row with an arrow effect) of every skill in the
///   data set, one magic per distinct arrow effect file (a skill an npc row lists with an npc owner, whose flight has no
///   distance stop; every other one, job, item, object weapon or weapon basic, with a PC owner), each made on its holder: the nif parts of the file show (an EffectInstance under
///   the holder) whenever the file has a nif part, a part whose path doubles a separator too. Prints one "magic projectile: skill" line per player job
///   skill (ids 1xxxxxxx) and one total line; MS2_MAGIC_PROJECTILE_ALL=1 prints every effect.
/// - The held bomb of the Henesys defence (item 18100052, its skill 99900937: an arrow attack on the curved path 99900937,
///   effect Item/Skill/Eff_ObjectWeapon_Bomb2_Ball_01.xml whose one nif part attaches to "Extra_Point01", a node the magic
///   has not, so it hangs on the magic node) thrown at a target 600 away: shown on its point and travels, as the Ice Spear.
/// - The one path segment effect with a nif part (attackMethodType 2: Scar Burst 90000558, magic path 900005581, effect
///   Item/Use/SkillItem/Eff_Item_ScarBurst_Start_01.xml whose nif attaches to "Eff_Body_World", a node the magic has not, so
///   it hangs on the segment's node: CMagic FUN_141462900, magicdata.cpp:1287-1305) fired by a PC: through
///   <see cref="OwnTagMagics.RaySegments"/> and the layer's segment holders its nif shows on the holder at the segment's point.
/// - A frame of an Ice Spear, a bomb in flight or a laid segment allocates nothing past its spawn.
/// Quits 0 when all hold, else 1.
/// </summary>
public partial class MagicProjectileCheck : Node3D
{
    const uint IceSpear = 10300051;
    // the held Throwing Bomb (Henesys Invasion), item 18100052, whose property param1 is its skill (GitHub issue #86)
    const uint HenesysBomb = 99900937;
    // the one path segment (ray) effect with a nif part: the Scar Burst item skill
    const uint ScarBurst = 90000558;
    const int Me = 1, Target = 0x7701;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    RegionSkills fx;
    EffectTable effectTable;
    RemoteLayer layer;
    GameTables tables;
    PackSet packs;

    static HitCandidate[] Objects(System.Numerics.Vector3 target) => new[]
    {
        new HitCandidate { Id = Me, Position = System.Numerics.Vector3.Zero, Body = SkillHit.PlayerBody(System.Numerics.Vector3.Zero, 0), IsOwner = true, Kind = HitKind.Pc, Team = 1, Hp = 1 },
        new HitCandidate { Id = Target, Position = target, Body = SkillHit.PlayerBody(target, 0), Kind = HitKind.Npc, Team = 2, Hp = 1, HpMax = 1 },
    };

    public override void _Ready()
    {
        try { Run(); }
        catch (System.Exception ex) { Check(false, $"exception: {ex}"); }
        Done();
    }

    void Run()
    {
        packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        tables = GameTables.Shared(packs, "en");
        var field = new FieldStub(packs);
        AddChild(field);
        fx = new RegionSkills(packs, builder);
        effectTable = EffectTable.For(packs);
        field.AddChild(fx);
        layer = new RemoteLayer(field, builder, 1);

        CheckFlight(IceSpear, "Ice Spear");
        CheckFlight(HenesysBomb, "Henesys bomb throw");
        CheckRay(ScarBurst, "Scar Burst");
        var npcSkills = new HashSet<int>();
        foreach (var row in FieldContents.Npcs(packs).Rows)
            if (row.SkillIds != null) foreach (int s in row.SkillIds) npcSkills.Add(s);
        CheckWholeList(npcSkills);
    }

    /// <summary>The EffectInstances under the magic holders (fx's children that are not effects themselves).</summary>
    List<EffectInstance> HolderEffects()
    {
        var list = new List<EffectInstance>();
        for (int i = 0; i < fx.GetChildCount(); i++)
            if (fx.GetChild(i) is Node3D n && n is not EffectInstance && !n.IsQueuedForDeletion()) Collect(n, list);
        return list;
    }

    static void Collect(Node n, List<EffectInstance> into)
    {
        if (n.IsQueuedForDeletion()) return;   // a stopped effect's parts go at the frame's end; the check runs in one frame
        if (n is EffectInstance e) into.Add(e);
        for (int i = 0; i < n.GetChildCount(); i++) Collect(n.GetChild(i), into);
    }

    static Vector3 Godot(System.Numerics.Vector3 c) => new(c.X, c.Z, -c.Y);

    /// <summary>The first arrow record attack of <paramref name="skill"/>'s first level, with its motion and index.</summary>
    static SkillAttackData ArrowAttack(SkillData skill)
    {
        foreach (var level in skill.Levels)
        {
            foreach (var m in level.Motions)
                foreach (var a in m.Attacks)
                    if (a.ArrowRecord && OwnTagMagics.MagicEffect(a).Length != 0 && a.MagicPathId != 0) return a;
            break;
        }
        return null;
    }

    OwnTagMagics Fire(SkillData skill, SkillAttackData attack, System.Numerics.Vector3 target, int t, HitCandidate[] objects)
    {
        var magics = new OwnTagMagics();
        int made = magics.Add(skill, attack, new CastRecord { CastId = 0x55, Position = System.Numerics.Vector3.Zero },
            new List<SkillDamageTarget> { new(0x9901, Target, 0, System.Array.Empty<SkillDamageLink>()) }, t, tables.MagicPaths,
            _ => System.Numerics.Vector3.Zero, ownerId: Me, ownerPosition: System.Numerics.Vector3.Zero, objects: objects);
        return made > 0 ? magics : null;
    }

    void Step(OwnTagMagics magics, int t, HitCandidate[] objects, bool pc)
    {
        // a player's magic (the own one), or an npc's (no flight distance stop: CMagic::FUN_14145ec50, magicdata.cpp:983-996)
        var owner = new MagicOwner(System.Numerics.Vector3.Zero, 0, pc, false, false, Pc: pc);
        magics.Tick(t, 0, owner, objects, null, null, null, () => 0, null);
        layer.SyncOwnSceneEffects(magics);
    }

    void CheckFlight(uint id, string name)
    {
        var skill = tables.Skills.GetSkillData(id);
        var attack = skill != null ? ArrowAttack(skill) : null;
        if (attack == null) { Check(false, $"no {name} arrow attack in the data"); return; }
        var target = new System.Numerics.Vector3(0, 600, 0);
        var objects = Objects(target);
        int t = 1000;
        var magics = Fire(skill, attack, target, t, objects);
        if (magics == null) { Check(false, $"{name}: no magic made"); return; }
        var scene = new List<MagicSceneEffect>();
        Vector3? first = null, last = null;
        int shownFrames = 0, onPoint = 0;
        float worst = 0;
        long bytes = 0;
        int measured = 0;
        for (int i = 0; i < 90; i++, t += 16)
        {
            long before = System.GC.GetAllocatedBytesForCurrentThread();
            Step(magics, t, objects, true);
            long spent = System.GC.GetAllocatedBytesForCurrentThread() - before;
            if (i > 2 && HolderEffects().Count > 0) { bytes += spent; measured++; }
            scene.Clear();
            magics.SceneEffects(scene);
            if (scene.Count == 0) continue;
            var fxs = HolderEffects();
            if (fxs.Count == 0) continue;
            shownFrames++;
            var at = Godot(scene[0].At);
            float d = fxs[0].GlobalPosition.DistanceTo(at);
            worst = Mathf.Max(worst, d);
            if (d < 1f) onPoint++;
            first ??= fxs[0].GlobalPosition;
            last = fxs[0].GlobalPosition;
        }
        float travelled = first != null && last != null ? first.Value.DistanceTo(last.Value) : 0;
        GD.Print($"magic projectile: {name} {attack.Arrow.Effect}: shown {shownFrames} frames, on the magic's point {onPoint}, " +
            $"worst {worst:0.0}, travelled {travelled:0}, {(measured > 0 ? bytes / measured : 0)} B per frame over {measured}");
        Check(shownFrames > 0, $"{name}: its projectile never shows on the magic's holder");
        Check(shownFrames == 0 || onPoint == shownFrames, $"{name}: the projectile is off the magic's point (worst {worst:0.0})");
        Check(travelled > 200, $"{name}: the projectile travelled {travelled:0} toward a target 600 away");
        Check(bytes == 0, $"{name}: {bytes} B over {measured} frames in flight");
        // drain: the magic ends, its holder goes
        for (int i = 0; i < 200 && magics.Count > 0; i++, t += 16) Step(magics, t, objects, true);
        Step(magics, t, objects, true);
    }

    /// <summary>The first path segment attack (attackMethodType 2, or a GMS2 row with a ray effect) of
    /// <paramref name="skill"/>'s first level.</summary>
    static SkillAttackData RayAttack(SkillData skill)
    {
        foreach (var level in skill.Levels)
        {
            foreach (var m in level.Motions)
                foreach (var a in m.Attacks)
                    if (a.RaySegments && a.RayEffect.Length != 0 && a.MagicPathId != 0) return a;
            break;
        }
        return null;
    }

    void CheckRay(uint id, string name)
    {
        var skill = tables.Skills.GetSkillData(id);
        var attack = skill != null ? RayAttack(skill) : null;
        if (attack == null) { Check(false, $"no {name} path segment attack in the data"); return; }
        var target = new System.Numerics.Vector3(0, 300, 0);
        var objects = Objects(target);
        int t = 50000;
        var magics = Fire(skill, attack, target, t, objects);
        if (magics == null) { Check(false, $"{name}: no magic made"); return; }
        var segs = new List<MagicRaySegment>();
        int shownFrames = 0, onPoint = 0, laid = 0, measured = 0;
        float worst = 0;
        long bytes = 0;
        bool first = true;
        for (int i = 0; i < 60 && magics.Count > 0; i++, t += 16)
        {
            long before = System.GC.GetAllocatedBytesForCurrentThread();
            Step(magics, t, objects, true);
            long spent = System.GC.GetAllocatedBytesForCurrentThread() - before;
            segs.Clear();
            magics.RaySegments(segs);
            if (segs.Count == 0) continue;
            laid++;
            var fxs = HolderEffects();
            if (fxs.Count == 0) continue;
            // the first shown frame spawns the effect; every later one only poses the holder
            if (!first) { bytes += spent; measured++; }
            first = false;
            shownFrames++;
            float d = fxs[0].GlobalPosition.DistanceTo(Godot(segs[0].At));
            worst = Mathf.Max(worst, d);
            if (d < 1f) onPoint++;
        }
        GD.Print($"magic projectile: {name} {attack.RayEffect}: laid {laid} frames, shown {shownFrames} frames, on the segment's point " +
            $"{onPoint}, worst {worst:0.0}, {(measured > 0 ? bytes / measured : 0)} B per frame over {measured}, segments spawned {layer.OwnRaysSpawned}");
        Check(shownFrames > 0, $"{name}: its segment nif never shows on the segment's holder");
        Check(shownFrames == 0 || onPoint == shownFrames, $"{name}: the segment nif is off the segment's point (worst {worst:0.0})");
        Check(bytes == 0, $"{name}: {bytes} B over {measured} frames laid");
        magics.Clear();
        Step(magics, t, objects, true);
    }

    /// <param name="npcSkills">Every skill an npc row lists: those fly with an npc owner, every other one with a PC owner.</param>
    void CheckWholeList(HashSet<int> npcSkills)
    {
        bool all = System.Environment.GetEnvironmentVariable("MS2_MAGIC_PROJECTILE_ALL") == "1";
        var target = new System.Numerics.Vector3(0, 400, 0);
        var objects = Objects(target);
        var seen = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        int effects = 0, withNif = 0, shown = 0, noMagic = 0, jobSkills = 0, pcOwned = 0, npcOwned = 0, refired = 0, noFile = 0;
        int t = 100000;
        foreach (var skill in tables.Skills.Skills.Rows)
        {
            var attack = ArrowAttack(skill);
            if (attack == null) continue;
            bool job = skill.Id is >= 10000000 and < 20000000;
            string file = OwnTagMagics.MagicEffect(attack);
            if (!job && !seen.Add(file)) continue;
            if (job) seen.Add(file);
            effects++;
            if (job) jobSkills++;
            bool pc = !npcSkills.Contains((int)skill.Id);
            if (pc) pcOwned++; else npcOwned++;
            bool nif = HasNif(file);
            if (nif) withNif++;
            else if (NamesNif(file)) noFile++;
            var magics = Fire(skill, attack, target, t, objects);
            if (magics == null) { noMagic++; if (job || all) GD.Print($"magic projectile: skill {skill.Id} {tables.SkillName(skill.Id)} {file}: no magic (path {attack.MagicPathId})"); continue; }
            int frames = 0;
            bool ok = false;
            for (int i = 0; i < 120 && !ok && magics.Count > 0; i++, t += 16)
            {
                Step(magics, t, objects, pc);
                frames++;
                ok = HolderEffects().Count > 0;
            }
            // a skill no npc row lists may still be an npc's (one another skill or a trigger starts): a player's magic whose path
            // has distance 0 ends on its first step, an npc's flies on (magicdata.cpp:983-996)
            if (!ok && nif && pc && !job && magics.Count == 0)
            {
                pc = false;
                refired++;
                magics = Fire(skill, attack, target, t += 1000, objects);
                for (int i = 0; i < 120 && !ok && magics.Count > 0; i++, t += 16)
                {
                    Step(magics, t, objects, pc);
                    ok = HolderEffects().Count > 0;
                }
            }
            if (ok) shown++;
            if (nif) Check(ok, $"skill {skill.Id} {file}: its nif never shows on the magic's holder");
            if (job || all) GD.Print($"magic projectile: skill {skill.Id} {tables.SkillName(skill.Id)} {file}: {(ok ? "shown" : nif ? "NOT SHOWN" : "no nif part")}");
            // drop it: the holder goes with the magic
            magics.Clear();
            Step(magics, t, objects, pc);
            t += 1000;
        }
        GD.Print($"magic projectile: whole list: {effects} arrow effects ({jobSkills} player job skills; {pcOwned} PC-owned / {npcOwned} npc-owned), {withNif} with a nif part ({noFile} more name only files the data lacks), " +
            $"{shown} shown on the holder ({refired} only as an npc's), {noMagic} with no magic path row");
        Check(effects > 100, $"too few arrow effects in the data ({effects})");
    }

    bool NamesNif(string file) => effectTable.Get(file) is { } parts && parts.Any(p => p.Type == "nif" && !string.IsNullOrEmpty(p.FilePath));

    readonly Dictionary<string, bool> nifOf = new(System.StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether the effect has a nif part whose file the data has (some name a file no archive holds).</summary>
    bool HasNif(string file)
    {
        if (nifOf.TryGetValue(file, out var b)) return b;
        b = false;
        var parts = effectTable.Get(file);
        if (parts != null) foreach (var p in parts) if (p.Type == "nif" && !string.IsNullOrEmpty(p.FilePath) && packs.Exists(CombatLayer.EffectArchive, p.FilePath)) { b = true; break; }
        return nifOf[file] = b;
    }

    void Done()
    {
        foreach (var f in fails) GD.PrintErr("magic projectile: " + f);
        GD.Print(fails.Count == 0 ? "magic projectile: PASS" : $"magic projectile: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
