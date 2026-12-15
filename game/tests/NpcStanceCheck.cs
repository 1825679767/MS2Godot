using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Ui.Hud;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/npc_stance.tscn) of an npc's battle stance in NpcLayer (CNpc::vfunc_66, the battle emotion):
/// - Stance(id, true) on a class 4 or 6 npc sets the target bar's m_delayHide (UIUpperHpBar UpdateHp: IsClass4Or6 and the
///   battle emotion) and makes the npc's head HP bar active (FUN_141992180);
/// - Stance(id, false) clears m_delayHide and leaves the head bar as it is (an npc's bar has no time-out);
/// - a stance of any other class (1, 2) does not set m_delayHide, a stance for an npc not here changes nothing, and a dead
///   npc's stance leaves its head bar;
/// - a sync block with owner actor 0 releases a kept owner effect (CNpc::SetOwnerEffectActor with no actor: ReleaseOwnerEffect).
/// - the emotion (PCBase::SetEmotion): a sync block's emotion bit sets and clears it with no stance event (ApplySyncBlock :960),
///   and a cast of a battle skill sets it (StateSkill stateskill.cpp:431-432) with its m_delayHide and head bar, while a cast
///   of a skill with stateAttr battle off leaves it; the next block's bit sets it again.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class NpcStanceCheck : Node3D
{
    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var table = new Ms2.Formats.World.NpcTable(packs);
        var bars = new LiveHpBars(packs);
        AddChild(bars);
        var target = new UpperHpBarController();
        var npcs = new NpcLayer(packs, builder, table, this) { Bars = bars, TargetBar = () => target };
        var fails = new System.Collections.Generic.List<string>();
        void Check(bool ok, string what) { if (!ok) fails.Add(what); }
        // a hostile npc with a head bar that is not always shown (property tag 2), of class 4 or 6 (the delayed-hide case) and one of class 1 or 2 (not)
        int boss = 0, plain = 0;
        foreach (var row in table.Rows)
        {
            if (!row.HpBar || row.AlwaysDisplayHpBar || row.Friendly != 0) continue;
            if (boss == 0 && row.Class is 4 or 6) boss = row.Id;
            if (plain == 0 && row.Class is 1 or 2) plain = row.Id;
            if (boss != 0 && plain != 0) break;
        }
        Check(boss != 0, "no class 4/6 npc row with a head bar");
        Check(plain != 0, "no class 1/2 npc row with a head bar");
        var pc = new Node3D { Name = "Pc" };
        AddChild(pc);
        var kept = new System.Collections.Generic.Dictionary<int, (string Fx, Node3D On, int Kind)>();
        var stopped = new System.Collections.Generic.List<int>();
        int next = 100;
        npcs.FindPc = id => id == 11 ? pc : null;
        npcs.SpawnKept = (fx, on, kind) => { kept[++next] = (fx, on, kind); return next; };
        npcs.StopKept = stopped.Add;
        npcs.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = 1, NpcId = boss }));
        npcs.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = 2, NpcId = plain }));
        Check(target.Tracked(1) is { NpcClass: 4 or 6, DelayHide: false }, "the class 4/6 npc is not tracked with no delayed hide");
        Check(npcs.HeadBarActive(1) == false, $"the head bar was active before the stance: {npcs.HeadBarActive(1)}");
        npcs.Stance(99, true);
        npcs.Stance(1, true);
        Check(target.Tracked(1)?.DelayHide == true, "Stance(true) did not set DelayHide on a class 4/6 npc");
        Check(npcs.HeadBarActive(1) == true, $"Stance(true) did not activate the head bar: {npcs.HeadBarActive(1)}");
        npcs.Stance(1, false);
        Check(target.Tracked(1)?.DelayHide == false, "Stance(false) did not clear DelayHide");
        Check(npcs.HeadBarActive(1) == true, "Stance(false) deactivated the head bar");
        npcs.Stance(2, true);
        Check(target.Tracked(2)?.DelayHide == false, "Stance(true) set DelayHide on a class 1/2 npc");
        Check(npcs.HeadBarActive(2) == true, $"Stance(true) did not activate a class 1/2 npc's head bar: {npcs.HeadBarActive(2)}");
        // a dead npc's stance leaves its head bar (vfunc_66 activates it only while IsDead() is 0)
        npcs.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = 3, NpcId = plain }));
        npcs.Remove(3, true);
        npcs.Stance(3, true);
        Check(npcs.HeadBarActive(3) == false, $"Stance(true) activated a dead npc's head bar: {npcs.HeadBarActive(3)}");
        // an owner actor 0 releases the kept owner effect
        void Sync(int obj, int owner) =>
            npcs.Move(new NpcMovedEvent(0, new NpcSync { ObjectId = obj, Sequence = -1, OwnerActor = owner }));
        npcs.SetOwnerEffect(1, "Etc/Eff_Battle_Target_Balrog.xml");
        Sync(1, 11);
        Check(kept.Count == 1 && npcs.OwnerEffectOf(1)?.Kept == 101, "the owner pc's effect was not kept");
        Sync(1, 0);
        Check(stopped.SequenceEqual(new[] { 101 }) && npcs.OwnerEffectOf(1) is { Actor: 0, Kept: 0 }, $"owner 0 did not release the marker: stopped {string.Join(",", stopped)}, {npcs.OwnerEffectOf(1)}");
        Sync(1, 0);
        Check(stopped.Count == 1 && kept.Count == 1, "owner 0 again changed the effect");
        // the emotion from the blocks and from a battle skill's cast
        void Block(int obj, byte flags, ushort serial = 0) =>
            npcs.Move(new NpcMovedEvent(0, new NpcSync { ObjectId = obj, Flags = flags, Sequence = -1, Serial = serial }));
        npcs.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = 4, NpcId = boss }));
        Block(4, 2);
        Check(npcs.EmotionOf(4) == true && target.Tracked(4)?.DelayHide == true && npcs.HeadBarActive(4) == true,
            $"a block's emotion bit did not set the battle emotion: {npcs.EmotionOf(4)}, delay hide {target.Tracked(4)?.DelayHide}, bar {npcs.HeadBarActive(4)}");
        Block(4, 0);
        Check(npcs.EmotionOf(4) == false && target.Tracked(4)?.DelayHide == false, $"a block without the bit did not clear it: {npcs.EmotionOf(4)}");
        var motion = new Ms2.Formats.World.SkillMotion { SequenceName = "Attack_01_A" };
        npcs.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = 5, NpcId = boss }));
        Check(npcs.BeginCast(5, 7001, 0, true, motion, null, battle: false), "the non-battle cast did not enter the skill state");
        Check(npcs.EmotionOf(5) == false && npcs.HeadBarActive(5) == false, $"a non-battle cast set the emotion: {npcs.EmotionOf(5)}, bar {npcs.HeadBarActive(5)}");
        Check(npcs.BeginCast(5, 7002, 0, true, motion, null, battle: true), "the battle cast did not enter the skill state");
        Check(npcs.EmotionOf(5) == true && target.Tracked(5)?.DelayHide == true && npcs.HeadBarActive(5) == true,
            $"a battle cast did not set the emotion: {npcs.EmotionOf(5)}, delay hide {target.Tracked(5)?.DelayHide}, bar {npcs.HeadBarActive(5)}");
        Block(5, 0, 1);
        Check(npcs.EmotionOf(5) == false, "the block after the cast did not clear the emotion");
        Check(npcs.BeginCast(5, 7003, 0, true, motion, null, battle: true) && npcs.EmotionOf(5) == true, "a second battle cast did not set it again");
        GD.Print($"npc stance: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
