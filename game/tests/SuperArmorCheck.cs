using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Ui.Skills;
using Ms2Godot.Movement;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/super_armor.tscn, game data) of the super armor a hit's push meets:
/// AdditionalCliList::GetSuperArmor (additionalcli_2.cpp:599-612), the larger of the cast skill's in StateSkill
/// (CSkillRecord::GetSuperArmor, skillrecord.cpp:410-415) and the buffs', and FUN_140970c10's hold (:622-660).
/// - The own player: a pushing record (OnSkillDamage mode 1 through LiveSession) on a cast of a superArmor 3 skill neither
///   pushes it nor puts it in StateHit; a superArmorBreak record does; a cast of a skill with no armor is pushed, and so is
///   the player once the armored cast's sequence is over; a cast started in StateHit leaves that state.
/// - Other players (PC::vfunc_33 runs for every PC with its own state): a mode 1 pushing record pushes a plain one into
///   StateHit, and one casting a skill of no armor; it does not push one with a superArmor 3 buff, one casting a superArmor 3
///   skill, nor one in its invincible time (m_n1058); one with a push resistance of level 2 (special ability 0x27) is pushed
///   1 unit a frame slower (CEquipment::FUN_1411e0f90, equipment.cpp:705-718).
/// - Npcs: a non-boss npc casting a superArmor 3 skill keeps the common resource's NPC_SuperArmor effect on it while in
///   StateSkill and drops it when it leaves (StateSkill::vfunc_4 / vfunc_5, stateskill.cpp:489-490, :566); a cast of no
///   armor keeps none, nor does a boss's armored cast (CNpcData::IsBoss).
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class SuperArmorCheck : Node3D
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    const int Self = 9, Owner = 99;
    const string CastSeq = "attack_01_a";
    // the remote players: plain, a superArmor 3 buff, invincible, casting an armored skill, casting a plain one, push resist 2
    const int Plain = 21, Buffed = 22, Invincible = 23, ArmoredCast = 24, PlainCast = 25, Resist = 26;
    static readonly int[] Users = { Plain, Buffed, Invincible, ArmoredCast, PlainCast, Resist };
    const int ArmorBuff = 70000118;          // <MotionProperty superArmor="3">, no stun (both data sets)
    const int ArmoredSkill = 10100021, PlainSkill = 10100031;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    PackSet packs;
    ModelBuilder builder;
    RegionSkills fx;
    RemoteLayer layer;
    LiveSession session;
    Player pc;
    readonly NxController.FaceGrids faceGrids = new();
    int frame;

    public override void _Ready()
    {
        packs = PackSet.Shared(Settings.DataDir);
        builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var field = new FieldStub(packs);
        AddChild(field);
        fx = new RegionSkills(packs, builder);
        field.AddChild(fx);
        var floor = new StaticBody3D { CollisionLayer = 1, Position = new Vector3(0, -50, 0) };
        floor.SetMeta(FieldBuilder.GroupMeta, 0);
        var cs = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(4000, 100, 4000) } };
        FieldBuilder.TagGround(cs, "stone");
        floor.AddChild(cs);
        field.AddChild(floor);
        layer = new RemoteLayer(field, builder, 1);
        foreach (int id in Users)
        {
            // alive: the add's current hp (stat row 2) above 0 (RemoteLayer's hp 0 check)
            var u = new FieldAddUser { ObjectId = id, User = new UserBlock { Name = "r" + id, CharacterId = 100 + id, Gender = 1 } };
            u.Stats[0].Health = 100; u.Stats[2].Health = 100;
            layer.Tracker.Events.Enqueue(new UserAddedEvent(0, u, false));
        }
        var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs);
        pc = Player.Create(visual, anim, faceGrids);
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        session = new LiveSession();
        typeof(LiveSession).GetField("player", Private).SetValue(session, pc);
        typeof(LiveSession).GetField("remote", Private).SetValue(session, layer);
        typeof(LiveSession).GetField("selfObject", Private).SetValue(session, Self);
        layer._Process(0);
    }

    public override void _PhysicsProcess(double delta)
    {
        // the shown players land on the floor first
        if (++frame < 60) { layer._Process(1f / 60f); return; }
        if (frame > 60) return;
        var tables = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage);
        var (push, breaker) = Attacks(tables);
        Check(push.Skill != 0, "no pushing attack without superArmorBreak in the table");
        Check(breaker.Skill != 0, "no pushing attack with superArmorBreak in the table");
        var armored = tables.Skills.Skills.GetSkillData(10100021);
        SkillData plain = null;
        foreach (var s in tables.Skills.Skills.Values)
            if (s.SuperArmor == 0 && s.Id >= 10000000) { plain = s; break; }
        Check(armored is { SuperArmor: 3, SuperArmorApplyFieldType: 0 }, $"skill 10100021's armor {armored?.SuperArmor}/{armored?.SuperArmorApplyFieldType}, not 3 everywhere");
        Check(plain != null, "no skill without a super armor");
        if (fails.Count == 0) OwnPlayer(push, breaker, armored, plain);
        if (fails.Count == 0) Remotes(push);
        head = $"push {push.Skill}, break {breaker.Skill}";
        if (fails.Count == 0) _ = Guarded(tables);
        else Done();
    }

    string head = "";

    void Done()
    {
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? $"super armor: {head}, ok" : $"super armor: {fails.Count} FAILED");
        session.Free();
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async System.Threading.Tasks.Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    static bool OneShot(string n) => n.Length > 0 && !n.Contains("Idle", System.StringComparison.OrdinalIgnoreCase)
        && !n.StartsWith("Walk", System.StringComparison.OrdinalIgnoreCase) && !n.StartsWith("Run", System.StringComparison.OrdinalIgnoreCase)
        && !n.StartsWith("Dead", System.StringComparison.OrdinalIgnoreCase) && !n.Contains("Loop", System.StringComparison.OrdinalIgnoreCase);

    /// <summary>The npc skill state's NPC_SuperArmor handle of <paramref name="obj"/> (RemoteLayer's npcSkillEffects entry), -1
    /// when it has no entry, -2 when the entry has no handle field.</summary>
    int NpcArmorHandle(int obj)
    {
        var map = (System.Collections.IDictionary)typeof(RemoteLayer).GetField("npcSkillEffects", Private).GetValue(layer);
        var e = map[obj];
        // -2: the entry keeps no such handle (a build without the effect)
        return e == null ? -1 : e.GetType().GetField("SuperArmor") is { } f ? (int)f.GetValue(e) : -2;
    }

    /// <summary>A throw fails the check: a task nobody waits for keeps it to itself, and the scene never ended.</summary>
    async System.Threading.Tasks.Task Guarded(Ms2.Ui.GameTables tables)
    {
        try { await Npcs(tables); }
        catch (System.Exception e) { fails.Add(e.ToString()); Done(); }
    }

    async System.Threading.Tasks.Task Npcs(Ms2.Ui.GameTables tables)
    {
        var npcs = (NpcLayer)typeof(RemoteLayer).GetField("npcs", Private).GetValue(layer);
        var kept = (System.Collections.IDictionary)typeof(RegionSkills).GetField("kept", Private).GetValue(fx);
        string armorFx = tables.CommonResource("NPC_SuperArmor");
        Check(armorFx.Length > 0 && fx.Has(armorFx), $"the common resource NPC_SuperArmor ({armorFx}) is not an effect of the data");
        var table = Ms2.Formats.World.NpcTable.For(packs);
        int obj = 1000;
        void Add(int o, int npcId) => layer.Tracker.Events.Enqueue(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = o, NpcId = npcId }));
        // a non-boss and a boss whose bodies have a one-shot sequence (the cast holds the state until it ends)
        async System.Threading.Tasks.Task<(int Obj, int Id, string Seq)> Pick(System.Collections.Generic.IEnumerable<Ms2.Formats.World.NpcRow> rows)
        {
            int tries = 0;
            foreach (var row in rows)
            {
                if (string.IsNullOrEmpty(row.Kfm) || ++tries > 25) continue;
                Add(++obj, row.Id);
                await Frame();
                string picked = null;
                if (npcs.SequenceId(obj, n => OneShot(n) && (picked = n) != null) >= 0) return (obj, row.Id, picked);
            }
            return default;
        }
        var mob = await Pick(new[] { 21000001, 21000002, 21000003, 21000004, 21000005, 11000001, 11000002, 11000003 }
            .Select(table.Find).Where(r => r is { IsBoss: false }));
        var boss = await Pick(table.Rows.Where(r => r.IsBoss).OrderBy(r => r.Id));
        Check(mob.Obj != 0, "no non-boss npc with a one-shot sequence");
        Check(boss.Obj != 0, "no boss npc with a one-shot sequence");
        if (fails.Count != 0) { Done(); return; }
        // the casts' motions: one motion of the npc's own sequence each, under the real skill ids, whose rows give the armor
        var motions = new Ms2.Formats.World.SkillTable();
        Ms2.Formats.World.SkillLevelRow Row(string seq)
        {
            var r = new Ms2.Formats.World.SkillLevelRow { Level = 1 };
            r.Motions.Add(new Ms2.Formats.World.SkillMotion { SequenceName = seq });
            return r;
        }
        void Cast(int o, long uid, int skill) => layer.Tracker.Events.Enqueue(new SkillUsedEvent(0,
            new SkillUse(uid, 0, o, skill, 1, 0, default, new System.Numerics.Vector3(1, 0, 0), default, 1f, false, false, 0, null)));
        typeof(RemoteLayer).GetField("skillMotions", Private).SetValue(layer, motions);

        motions.Put(ArmoredSkill, Row(mob.Seq));
        motions.Put(PlainSkill, Row(mob.Seq));
        Cast(mob.Obj, 801, ArmoredSkill);
        await Frame();
        int h = NpcArmorHandle(mob.Obj);
        Check(npcs.StateOf(mob.Obj) == 0x10, $"npc {mob.Id}'s armored cast left it in {npcs.StateOf(mob.Obj)}, not 0x10");
        Check(h > 0 && kept.Contains(h), $"npc {mob.Id} casting {ArmoredSkill} keeps no NPC_SuperArmor effect (handle {h})");
        for (int i = 0; i < 1200 && npcs.StateOf(mob.Obj) == 0x10; i++) await Frame();
        await Frame();
        Check(npcs.StateOf(mob.Obj) != 0x10, $"npc {mob.Id} never left the skill state");
        Check(h <= 0 || !kept.Contains(h), $"npc {mob.Id}'s NPC_SuperArmor effect {h} is still kept after its skill state");
        Cast(mob.Obj, 802, PlainSkill);
        await Frame();
        Check(npcs.StateOf(mob.Obj) == 0x10 && NpcArmorHandle(mob.Obj) is 0 or -2, $"npc {mob.Id} casting {PlainSkill}: state {npcs.StateOf(mob.Obj)}, armor handle {NpcArmorHandle(mob.Obj)}");
        // the armored cast over a running one: the old record's exit, then the new entry keeps the effect again
        Cast(mob.Obj, 803, ArmoredSkill);
        await Frame();
        int h2 = NpcArmorHandle(mob.Obj);
        Check(h2 > 0 && kept.Contains(h2), $"npc {mob.Id}'s armored cast after a plain one keeps no effect (handle {h2})");

        motions.Put(ArmoredSkill, Row(boss.Seq));
        Cast(boss.Obj, 804, ArmoredSkill);
        await Frame();
        Check(npcs.StateOf(boss.Obj) == 0x10 && NpcArmorHandle(boss.Obj) is 0 or -2,
            $"boss {boss.Id} casting {ArmoredSkill}: state {npcs.StateOf(boss.Obj)}, armor handle {NpcArmorHandle(boss.Obj)}");
        // the npc removed mid-cast (despawn, field leave): its state is left, so the effect does not outlive it
        layer.Tracker.Events.Enqueue(new NpcRemovedEvent(0, mob.Obj, false));
        for (int i = 0; i < 5 && h2 > 0 && kept.Contains(h2); i++) await Frame();
        Check(h2 <= 0 || !kept.Contains(h2), $"npc {mob.Id}'s NPC_SuperArmor effect {h2} is still kept after the npc was removed mid-cast");
        GD.Print($"super armor: npc {mob.Id} ({mob.Seq}) keeps {armorFx} for {ArmoredSkill} and drops it on exit, none for {PlainSkill}; boss {boss.Id} none");
        Done();
    }

    /// <summary>The first level-1 attack that pushes (kind 1, a distance and a duration, no lift so a superArmor 2 would hold it
    /// too) without superArmorBreak, and the first that pushes with it.</summary>
    (( int Skill, int Motion, int Attack) Push, (int Skill, int Motion, int Attack) Break) Attacks(Ms2.Ui.GameTables tables)
    {
        (int, int, int) push = default, breaker = default;
        foreach (uint id in tables.SkillDamage.SkillIds)
        {
            for (int m = 0; m < 4; m++)
                for (int a = 0; a < 4; a++)
                {
                    if (layer.AttackDamage((int)id, 1, m, a) is not { } d || d.GetPush(false) != 1 || d.PushDuration <= 0f || d.PushDistance <= 0f) continue;
                    if (d.SuperArmorBreak == 0 && push.Item1 == 0 && d.PushUpDistance == 0f && d.GrabTargetType != 1) push = ((int)id, m, a);
                    if (d.SuperArmorBreak != 0 && breaker.Item1 == 0) breaker = ((int)id, m, a);
                }
            if (push.Item1 != 0 && breaker.Item1 != 0) break;
        }
        return (push, breaker);
    }

    static SkillDamage Record((int Skill, int Motion, int Attack) at, int target) => new()
    {
        Mode = 1, OwnerId = Owner, SkillId = at.Skill, Level = 1, Motion = (byte)at.Motion, AttackPoint = (byte)at.Attack,
        Position = new Vector3S(-200, 0, 0), DirectionShort = new Vector3S(1, 0, 0),
        Targets = { new HitTarget(target, new[] { new Hit(0, -10) }, default, default) },
    };

    /// <summary>The own player hit through LiveSession's OnSkillDamage reaction (PC::vfunc_33): whether its push started and
    /// whether it entered StateHit. The player is put back to idle with no push after.</summary>
    (bool Pushed, bool Hit) HitOwn((int, int, int) at)
    {
        typeof(LiveSession).GetMethod("ReactToHits", Private).Invoke(session, new object[] { Record(at, Self) });
        var r = (pc.Push.Running, pc.State == Player.MoveState.Hit);
        pc.Push.Reset();
        pc.CancelSkillSequence();
        pc.ReactIdle();
        return r;
    }

    /// <summary>A shown player's private Remote record.</summary>
    object RemoteOf(int id) => ((System.Collections.IDictionary)typeof(RemoteLayer).GetField("users", Private).GetValue(layer))[id];
    RemotePc PcOf(int id) => (RemotePc)RemoteOf(id)?.GetType().GetField("Pc").GetValue(RemoteOf(id));

    void Remotes((int, int, int) push)
    {
        foreach (int id in Users)
            Check(PcOf(id)?.ClientStateId == Ms2.Net.Replay.RemotePcStates.StateIdle, $"player {id} did not land: state {PcOf(id)?.ClientStateId}");
        if (fails.Count != 0) return;
        layer.BuffsOf(Buffed).Apply(new BuffPacket(BuffPacket.Add, Buffed, 1, Buffed, 0, new BuffState(0, 1_000_000, ArmorBuff, 1, 1, 1), 0));
        Check(layer.BuffsOf(Buffed).SuperArmor(false) == 3, $"buff {ArmorBuff} gives armor {layer.BuffsOf(Buffed).SuperArmor(false)}, not 3");
        var inv = (RemoteInvincible)RemoteOf(Invincible).GetType().GetField("Invincible").GetValue(RemoteOf(Invincible));
        inv.Blink.Start(60_000, 100000004, (uint)Time.GetTicksMsec());
        // the worn special abilities kept for the PC (CEquipment m_abilities): a knockback resistance of level 2
        RemoteOf(Resist).GetType().GetField("WornAbilities").SetValue(RemoteOf(Resist), new Dictionary<int, int> { [0x27] = 2 });
        void CastOf(int id, int skill) => layer.Tracker.Events.Enqueue(new SkillUsedEvent(0, new SkillUse(500 + id, 0, id, skill, 1, 0,
            default, new System.Numerics.Vector3(1, 0, 0), default, 1f, false, false, 0, null)));
        CastOf(ArmoredCast, ArmoredSkill);
        CastOf(PlainCast, PlainSkill);
        layer._Process(0);
        Check(PcOf(ArmoredCast).ClientStateId == Ms2.Net.Replay.RemotePcStates.StateSkill, $"the cast of {ArmoredSkill} left its player in state {PcOf(ArmoredCast).ClientStateId}");
        Check(PcOf(PlainCast).ClientStateId == Ms2.Net.Replay.RemotePcStates.StateSkill, $"the cast of {PlainSkill} left its player in state {PcOf(PlainCast).ClientStateId}");
        foreach (int id in Users) layer.Tracker.Events.Enqueue(new SkillDamageEvent(0, Record(push, id)));
        // a frame with a delta: a tick of 0 moves the push by 0, which ends it (CPushControl::vfunc_1)
        layer._Process(1f / 60f);
        string Of(int id) => $"pushed {PcOf(id).Pushed}, state {PcOf(id).ClientStateId}";
        bool Hit(int id) => PcOf(id) is { Pushed: true, ClientStateId: Ms2.Net.Replay.RemotePcStates.StateHit };
        Check(Hit(Plain), "a plain player: " + Of(Plain));
        Check(Hit(PlainCast), $"a player casting {PlainSkill}: " + Of(PlainCast));
        Check(PcOf(Buffed) is { Pushed: false, ClientStateId: Ms2.Net.Replay.RemotePcStates.StateIdle }, "a player with a superArmor 3 buff: " + Of(Buffed));
        Check(PcOf(Invincible) is { Pushed: false, ClientStateId: Ms2.Net.Replay.RemotePcStates.StateIdle }, "an invincible player: " + Of(Invincible));
        Check(PcOf(ArmoredCast) is { Pushed: false, ClientStateId: Ms2.Net.Replay.RemotePcStates.StateSkill }, $"a player casting {ArmoredSkill}: " + Of(ArmoredCast));
        float plainSpeed = PcOf(Plain).Push.Speed, resisted = PcOf(Resist).Push.Speed;
        Check(Hit(Resist) && Mathf.IsEqualApprox(resisted, Mathf.Max(0f, plainSpeed - 1f)),
            $"a player with push resistance 2: {Of(Resist)}, speed {resisted} against {plainSpeed}");
        GD.Print($"super armor: other players: plain and {PlainSkill} cast pushed, buff {ArmorBuff}, invincible and {ArmoredSkill} cast held, resist 2 speed {resisted} of {plainSpeed}");
    }

    bool Cast(SkillData skill) => pc.PlaySkillSequence(CastSeq, 1f, default, 0f, skill);

    void OwnPlayer((int, int, int) push, (int, int, int) breaker, SkillData armored, SkillData plain)
    {
        Check(HitOwn(push) == (true, true), "an idle player was not pushed into StateHit by the pushing attack");
        Check(Cast(armored), $"no {CastSeq} on the body");
        Check(pc.ClientStateId == Ms2.Ui.Skills.HitReaction.StateSkill, $"the cast left the player in state {pc.ClientStateId}");
        Check(pc.CastSuperArmor(false) == 3, $"the armored cast holds armor {pc.CastSuperArmor(false)}");
        var held = HitOwn(push);
        Check(held == (false, false), $"a cast of superArmor 3: pushed {held.Pushed}, StateHit {held.Hit}");
        Cast(armored);
        var broken = HitOwn(breaker);
        Check(broken.Pushed, "a superArmorBreak attack did not push the armored cast");
        Cast(plain);
        var normal = HitOwn(push);
        Check(normal == (true, true), $"a cast of no armor ({plain.Id}): pushed {normal.Pushed}, StateHit {normal.Hit}");
        Cast(armored);
        pc.CancelSkillSequence();
        Check(pc.CastSuperArmor(false) == 0, "the cast's armor stayed after its sequence");
        Check(HitOwn(push).Pushed, "the player was not pushed after the armored cast ended");
        // a cast started in StateHit leaves it (vfunc_59(0x10) runs StateHit::vfunc_5, statehit.cpp:135-145)
        typeof(LiveSession).GetMethod("ReactToHits", Private).Invoke(session, new object[] { Record(push, Self) });
        bool wasHit = pc.State == Player.MoveState.Hit;
        bool castInHit = Cast(plain);
        Check(wasHit && castInHit && pc.State != Player.MoveState.Hit && pc.ClientStateId == Ms2.Ui.Skills.HitReaction.StateSkill,
            $"a cast in StateHit: hit {wasHit}, cast {castInHit}, move state {pc.State}, state {pc.ClientStateId:x}");
        pc.Push.Reset();
        pc.CancelSkillSequence();
        pc.ReactIdle();
        GD.Print($"super armor: own cast of {armored.Id} holds the push, {plain.Id} is pushed, the break pushes {broken.Pushed}");
    }
}
