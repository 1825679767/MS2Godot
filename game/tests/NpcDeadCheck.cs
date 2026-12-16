using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Ui.Skills;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/npc_dead.tscn) of an npc's dead flag in NpcLayer (PCBase::IsDead, set by CNpc::vfunc_125):
/// - an npc added without the add packet's dead flag is alive;
/// - one added with it is dead at once (OnFieldAddNpc's vfunc_125(0));
/// - FieldDeadNpc makes the first dead (vfunc_125(1)), the body stays, a second one changes nothing;
/// - FieldRemoveNpc drops it.
/// - FieldAddNpc for an object id already present raises the old npc's Removed before the new one replaces it.
/// - the hold key's search (WorldService::FindNearestActor) finds a live npc's Hold_PointNN node and skips a dead one; a live
///   npc without such a node is passed before its player is settled or its bake posed.
/// - The HP stat before its last change (FUN_141670a60, the kill count's and target bar's read) is 0 at spawn and the old
///   current after a changed SetHp.
/// - An hp 0 stat never kills the npc (the client's OnStat runs no death): it stands, however long, until a hit record kills
///   it with the dead effect or a FieldRemoveNpc takes it away with no death.
/// - A hit record (CNpc::vfunc_33/34/35) kills a living npc whose current hp stat is 0, whatever the total, the owner or the
///   hit kind; one with hp left stays alive.
/// - A cast's hit below 0 by the own player adds the npc's colour boost (vfunc_33's AddColorBoost): the next frame writes
///   1 + the npc's damagedColorScale to the color_boost of its body's character materials, and 1 once the boost has run out;
///   another's hit adds none.
/// - FUN_141098fb0: a cast's or a splash's hit below 0 plays the row's damageEffect, a dot's or one of 0 none; a death with
///   its sound plays the deadEffect, the add packet's dead flag none; the effect is inserted with the npc's body as its actor.
/// - The hit sound (vfunc_33 :1874-1880, vfunc_35 :1979-1982): a cast's hit below 0 not by the own player and a splash's below
///   0 play the attack's material on the row's defence material at the relation's volume; the own cast, a cast of 0, a dot
///   and an attack whose material cannot be told play none.
/// - The corpse: a box row with &lt;corpse hitAble&gt; is hit by its corpse box once dead, turned by the rotation entry of its
///   death sequence; its corpseEffect is kept on the body while dead and stopped when it leaves; once the death sequence has
///   ended a cast's or a splash's hit below 0 plays Dead_Damg_A/B, a hit before that, a dot's or one of 0 none.
/// RemoteLayer's PlayCast returns for a dead npc on this flag. Quits with 0 when all hold, else 1.
/// </summary>
public partial class NpcDeadCheck : Node3D
{
    public override async void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var table = new Ms2.Formats.World.NpcTable(packs);
        var npcs = new NpcLayer(packs, builder, table, this);
        int npcId = 0;
        foreach (int id in new[] { 21000001, 21000002, 21000003, 11000001 })
            if (table.Find(id) != null) { npcId = id; break; }
        var fails = new System.Collections.Generic.List<string>();
        void Check(bool ok, string what) { if (!ok) fails.Add(what); }
        Check(npcId != 0, "no npc row");
        FieldAddNpc Npc(int obj, bool hidden) => new FieldAddNpc { ObjectId = obj, NpcId = npcId, Hidden = hidden };
        npcs.Add(new NpcAddedEvent(0, Npc(1, false)));
        npcs.Add(new NpcAddedEvent(0, Npc(2, true)));
        Check(npcs.Count == 2, $"count {npcs.Count} after the adds");
        Check(!npcs.IsDead(1), "npc without the dead flag is dead");
        Check(npcs.IsDead(2), "npc with the dead flag is alive");
        Check(npcs.Deaths == 1, $"deaths {npcs.Deaths} after the adds");
        HoldNodes(npcs, Check);
        // a live npc without a hold node is passed before the search settles its player or poses its bake: of npc 1
        // (a hold node), 2 (dead) and 3 (no hold node) only npc 1 is settled
        npcs.Add(new NpcAddedEvent(0, Npc(3, false)));
        int settles = NpcLayer.HoldSettles;
        float best3 = float.MaxValue; int got3 = 0; string node3 = null;
        npcs.NearestHold(default, float.MaxValue, ref best3, ref got3, ref node3);
        Check(NpcLayer.HoldSettles - settles == 1 && got3 == 1, $"npc hold: {NpcLayer.HoldSettles - settles} npcs settled (want npc 1 only), pick {got3}");
        npcs.Remove(3, false);
        Check(npcs.Count == 2, $"count {npcs.Count} after the hold check");
        npcs.Remove(1, true);
        Check(npcs.IsDead(1) && npcs.Count == 2, "FieldDeadNpc did not kill and keep the npc");
        npcs.Remove(1, true);
        npcs.SetHp(2, 0, 100);
        Check(npcs.Deaths == 2, $"deaths {npcs.Deaths} after a second dead packet and hp 0 on a dead npc");
        npcs.Remove(1, false);
        Check(npcs.Count == 1 && !npcs.IsDead(1), "FieldRemoveNpc did not drop the npc");
        // FieldAddNpc for a present object id replaces the npc: the old one's NotifyRemoveNpc goes out first, as when it
        // is removed, so a marker keyed by the id goes with it
        var removed = new System.Collections.Generic.List<int>();
        npcs.Removed = removed.Add;
        npcs.Add(new NpcAddedEvent(0, Npc(2, false)));
        Check(removed.Count == 1 && removed[0] == 2, $"the replaced npc's removal was not raised ({removed.Count})");
        Check(npcs.Count == 1 && !npcs.IsDead(2), "the replacing add did not keep one live npc");
        // the hit's hp 0 check (vfunc_33 :1890, vfunc_34, vfunc_35): stat row 2 (current) is FieldAddNpc's Stats[2]
        FieldAddNpc WithHp(int obj, long cur) { var n = Npc(obj, false); n.Stats[0].Health = 100; n.Stats[2].Health = cur; return n; }
        npcs.Add(new NpcAddedEvent(0, WithHp(10, 40)));
        npcs.Add(new NpcAddedEvent(0, WithHp(11, 0)));
        npcs.Add(new NpcAddedEvent(0, WithHp(12, 0)));
        int deaths0 = npcs.Deaths;
        npcs.Hit(10, NpcHitKind.Cast, -60, true, HitOwner.Pc, null);
        Check(!npcs.IsDead(10), "a hit on an npc with hp left killed it");
        npcs.Hit(11, NpcHitKind.Cast, 0, false, HitOwner.Pc, null);
        Check(npcs.IsDead(11), "a cast's hit on an npc at hp 0 did not kill it");
        npcs.Hit(12, NpcHitKind.Dot, -5, false, HitOwner.Pc, null);
        Check(npcs.IsDead(12), "a dot's or splash's hit on an npc at hp 0 did not kill it");
        npcs.Hit(12, NpcHitKind.Dot, -5, false, HitOwner.Pc, null);
        Check(npcs.Deaths == deaths0 + 2, $"deaths {npcs.Deaths - deaths0} from the hits, not 2");
        // the HP before its last change (FUN_141670a60(4), m_unk_508), what the kill count and the target bar read: 0 on a
        // new npc (pcbase.cpp:799), the old current once the current changes (SetCurrentStat, pcbase.cpp:2375-2380), kept
        // when the same value comes again
        npcs.Add(new NpcAddedEvent(0, WithHp(13, 40)));
        (long Prev, long Cur) PrevCur(int obj) { npcs.KillTarget(obj, out long p, out long cur, out _, out _); return (p, cur); }
        Check(PrevCur(13) == (0, 40), $"prev/cur {PrevCur(13)} at spawn, not (0, 40)");
        npcs.SetHp(13, 25, 100);
        Check(PrevCur(13) == (40, 25), $"prev/cur {PrevCur(13)} after 40 -> 25, not (40, 25)");
        npcs.SetHp(13, 25, 100);
        Check(PrevCur(13) == (40, 25), $"prev/cur {PrevCur(13)} after the same 25 again, not (40, 25)");
        npcs.SetHp(13, 0, 100);
        Check(PrevCur(13) == (25, 0), $"prev/cur {PrevCur(13)} after 25 -> 0, not (25, 0)");
        // an hp 0 stat leaves the npc standing (OnStat, scenestategame.cpp:9424-9442, runs no vfunc_125): a removal takes
        // it away with no death, a record kills it, however late; with neither it stands on
        npcs.Add(new NpcAddedEvent(0, WithHp(14, 40)));
        npcs.Add(new NpcAddedEvent(0, WithHp(15, 40)));
        npcs.Add(new NpcAddedEvent(0, WithHp(16, 40)));
        int deaths1 = npcs.Deaths;
        npcs.SetHp(14, 0, 100);
        npcs.SetHp(15, 0, 100);
        npcs.SetHp(16, 0, 100);
        Check(!npcs.IsDead(13) && !npcs.IsDead(14) && !npcs.IsDead(15) && !npcs.IsDead(16), "an hp 0 stat killed the npc");
        npcs.Process(2f);
        Check(!npcs.IsDead(13) && !npcs.IsDead(14) && !npcs.IsDead(15) && !npcs.IsDead(16) && npcs.Deaths == deaths1,
            $"an hp 0 stat with no record laid the npc down ({npcs.Deaths - deaths1} deaths)");
        npcs.Remove(14, false);
        npcs.Hit(15, NpcHitKind.Cast, -40, true, HitOwner.Pc, null);
        npcs.KillTarget(16, out _, out _, out bool standDead, out _);
        Check(npcs.IsDead(15) && !standDead && npcs.Deaths == deaths1 + 1,
            $"the removal and the late record left {npcs.Deaths - deaths1} deaths, not the record's one (or the standing npc read as dead)");
        // the colour boost: 1 + scale on its first frame (remain 1), back to 1 after its 0.1 s
        npcs.Add(new NpcAddedEvent(0, WithHp(20, 100)));
        npcs.Add(new NpcAddedEvent(0, WithHp(21, 100)));
        float scale = table.Find(npcId).DamagedColorScale;
        npcs.Hit(20, NpcHitKind.Cast, -10, true, HitOwner.Pc, null);
        npcs.Hit(21, NpcHitKind.Cast, -10, false, HitOwner.Pc, null);
        npcs.Process(0);
        Check(npcs.ColorBoostOf(20) == 1 + scale, $"boost {npcs.ColorBoostOf(20)} after the own hit, not {1 + scale}");
        Check(npcs.BoostMaterialsOf(20)?.Count > 0, "the boost found no character material on the npc's body");
        Check(BodyBoost(20) == 1 + scale, $"body color_boost {BodyBoost(20)} after the own hit");
        Check(npcs.ColorBoostOf(21) == 1, $"another's hit boosted the npc ({npcs.ColorBoostOf(21)})");
        npcs.Process(0.2f);
        Check(npcs.ColorBoostOf(20) == 1 && BodyBoost(20) == 1, $"boost {npcs.ColorBoostOf(20)}, body {BodyBoost(20)} after it ran out");
        // nOwnerRel 1 is the own PC's hit or its own ridee's (vfunc_33 :1846-1871; Ridee::vfunc_58 takes its rider's kind):
        // the own ridee's cast boosts the npc as the own PC's does
        npcs.Add(new NpcAddedEvent(0, WithHp(22, 100)));
        npcs.Hit(22, NpcHitKind.Cast, -10, false, HitOwner.OwnRidee, SkillAttackDamage.None);
        npcs.Process(0);
        Check(npcs.ColorBoostOf(22) == 1 + scale, $"boost {npcs.ColorBoostOf(22)} after the own ridee's hit, not {1 + scale}");
        npcs.Process(0.2f);
        // the damage and dead effects on the first row with a dead effect (a body without a model plays them too); the data
        // gives no npc a damageEffect, so this table's row takes one
        var played = new System.Collections.Generic.List<(int, string)>();
        npcs.EffectPlayed = (n, e) => played.Add((n, e));
        var deadRow = table.Rows.Where(r => !string.IsNullOrEmpty(r.DeadEffect)).MinBy(r => r.Id);
        var dmgRow = deadRow;
        Check(deadRow != null, "no row with a dead effect");
        if (deadRow != null)
        {
            if (string.IsNullOrEmpty(dmgRow.DamageEffect)) dmgRow.DamageEffect = dmgRow.DeadEffect + "#damage";
            FieldAddNpc Of(int obj, int id, bool dead) { var n = new FieldAddNpc { ObjectId = obj, NpcId = id, Hidden = dead }; n.Stats[0].Health = 100; n.Stats[2].Health = 100; return n; }
            npcs.Add(new NpcAddedEvent(0, Of(30, dmgRow.Id, false)));
            npcs.Hit(30, NpcHitKind.Cast, -10, false, HitOwner.Pc, null);
            npcs.Hit(30, NpcHitKind.Dot, -10, true, HitOwner.Pc, null);
            npcs.Hit(30, NpcHitKind.Cast, 0, true, HitOwner.Pc, null);
            npcs.Hit(30, NpcHitKind.Splash, -10, false, HitOwner.Pc, null);
            Check(played.Count == 2 && played.All(p => p == (dmgRow.Id, dmgRow.DamageEffect)),
                $"damage effects {played.Count} from a cast, a dot, a cast of 0 and a splash, not the cast's and the splash's");
            played.Clear();
            npcs.Add(new NpcAddedEvent(0, Of(31, deadRow.Id, true)));
            Check(played.Count == 0, "the add packet's dead flag played the dead effect");
            var inserted = new System.Collections.Generic.List<(string fx, Node3D actor, int kind)>();
            npcs.InsertOn = (fx, actor, kind) => inserted.Add((fx, actor, kind));
            npcs.Add(new NpcAddedEvent(0, Of(32, deadRow.Id, false)));
            inserted.Clear();
            npcs.Remove(32, true);
            Check(played.Count == 1 && played[0] == (deadRow.Id, deadRow.DeadEffect), $"dead effects {played.Count} from FieldDeadNpc, not its row's one");
            // FUN_141098fb0 sets the npc as the effect's actor (SetActor, no transform): the effect goes on its body
            npcs.HoldInfo(32, out _, out _, out var body32);
            int kind32 = deadRow.IsBoss ? Ms2.Audio.SoundMusicEffectState.CasterBoss : Ms2.Audio.SoundMusicEffectState.CasterNpc;
            Check(inserted.Count == 1 && inserted[0].fx == deadRow.DeadEffect && inserted[0].actor != null
                    && inserted[0].actor == (body32 ?? npcs.RootOf(32)) && inserted[0].kind == kind32,
                $"dead effect not inserted on the npc's body ({inserted.Count}: {string.Join(", ", inserted.Select(x => x.fx + " on " + x.actor?.Name))})");
            // an hp 0 stat plays no dead effect (OnStat runs no vfunc_125(1)); the record that kills the npc plays it once
            played.Clear();
            npcs.Add(new NpcAddedEvent(0, Of(33, deadRow.Id, false)));
            npcs.SetHp(33, 0, 100);
            npcs.Process(2f);
            Check(!npcs.IsDead(33) && played.Count == 0, $"the lone hp 0 stat played {played.Count} dead effects (dead {npcs.IsDead(33)})");
            npcs.Hit(33, NpcHitKind.Dot, -10, false, HitOwner.Pc, null);
            npcs.Hit(33, NpcHitKind.Dot, -10, false, HitOwner.Pc, null);
            Check(npcs.IsDead(33) && played.Count == 1 && played[0] == (deadRow.Id, deadRow.DeadEffect),
                $"dead effects {played.Count} from the records after the stat, not one");
        }
        // the hit sound (vfunc_33 :1874-1880, vfunc_35 :1979-1982): a cast's below 0 not by the own player, a splash's below 0
        // by anyone; the attack's material by the owner (1 for none, an npc's attack's, nothing when it cannot be told), the
        // row's defence material, the relation's volume (the data's VolumePcToNpc, read with atof, for none and for another
        // (0.3 on these tables, 0.5 only without the key), before FieldAudio's VolumeOtherPc; VolumeMyPcToNpc for the own player)
        var sounds = new System.Collections.Generic.List<(int npc, int atk, int def, int rel, float vol)>();
        npcs.HitSoundPlayed = (n, a, d, r, v) => sounds.Add((n, a, d, r, v));
        var soundRow = table.Find(npcId);
        if (soundRow != null)
        {
            npcs.Add(new NpcAddedEvent(0, WithHp(40, 100)));
            npcs.Hit(40, NpcHitKind.Cast, -10, true, HitOwner.None, null);
            npcs.Hit(40, NpcHitKind.Cast, -10, false, HitOwner.Npc, SkillAttackDamage.None);
            npcs.Hit(40, NpcHitKind.Cast, -10, false, HitOwner.Npc, SkillAttackDamage.None, ownerBoss: true);
            npcs.Hit(40, NpcHitKind.Cast, 0, false, HitOwner.Npc, SkillAttackDamage.None);
            npcs.Hit(40, NpcHitKind.Cast, -10, false, HitOwner.Pc, null);
            npcs.Hit(40, NpcHitKind.Dot, -10, false, HitOwner.None, null);
            npcs.Hit(40, NpcHitKind.Splash, -10, false, HitOwner.None, null);
            npcs.Hit(40, NpcHitKind.Splash, -10, true, HitOwner.Pc, SkillAttackDamage.None);
            int def = soundRow.DefenceMaterial;
            var constants = Ms2Godot.World.FieldContents.Constants(packs);
            float npcVol = NpcHitSound.Volume(CombatVoice.ObjectKind(HitOwner.Npc, false, false), constants);
            float noneVol = NpcHitSound.Volume(CombatVoice.ObjectKind(HitOwner.None, false, false), constants);
            Check(sounds.Count == 3 && sounds[0].npc == soundRow.Id && sounds[0].atk == 0 && sounds[0].def == def && sounds[0].rel == 5
                    && Mathf.IsEqualApprox(sounds[0].vol, npcVol) && sounds[1].atk == 0 && sounds[1].def == def && sounds[1].rel == 6
                    && Mathf.IsEqualApprox(sounds[1].vol, npcVol) && sounds[2].atk == 1 && sounds[2].def == def && sounds[2].rel == 0
                    && Mathf.IsEqualApprox(sounds[2].vol, noneVol),
                $"hit sounds [{string.Join(", ", sounds)}], not an npc owner's cast (relation 5) and a boss owner's (6) at {npcVol} and an ownerless splash (0) at {noneVol}");
            // the own ridee's cast: its id is not the player's, so it plays, at relation 1 and the own volume
            sounds.Clear();
            npcs.Hit(40, NpcHitKind.Cast, -10, false, HitOwner.OwnRidee, SkillAttackDamage.None);
            float ownVol = NpcHitSound.Volume(1, constants);
            Check(sounds.Count == 1 && sounds[0].rel == 1 && Mathf.IsEqualApprox(sounds[0].vol, ownVol),
                $"the own ridee's hit sounds [{string.Join(", ", sounds)}], not one at relation 1 and {ownVol}");
        }
        // the corpse (CNpc::vfunc_125 :2136-2143, vfunc_50 :2180-2197, StateDeadNPC vfunc_4/5/6): the first box row with a
        // hittable corpse, a corpse rotation list and a model whose death sequence has a corpse damage sequence
        var candidates = new System.Collections.Generic.List<HitCandidate>();
        HitCandidate? CandidateOf(int id) { candidates.Clear(); npcs.HitCandidates(candidates); foreach (var c in candidates) if (c.Id == id) return c; return null; }
        var spawnedKept = new System.Collections.Generic.List<(string fx, Node3D actor)>();
        var stoppedKept = new System.Collections.Generic.List<int>();
        npcs.SpawnKept = (fx, actor, kind) => { spawnedKept.Add((fx, actor)); return 77; };
        npcs.StopKept = stoppedKept.Add;
        var tags = new LiveNameTags(packs);
        AddChild(tags);
        npcs.Tags = tags;
        Ms2.Formats.World.NpcRow corpseRow = null;
        string corpseTag = "none";
        int corpseObj = 0, tried = 0, lacking = 0;
        foreach (var r in table.Rows.Where(r => r.CorpseHitAble && r.CollisionShape == "box" && r.CorpseWidth > 0 && r.CorpseRotation.Length > 0).OrderBy(r => r.Id).Take(12))
        {
            int obj = 60 + tried++;
            var add = new FieldAddNpc { ObjectId = obj, NpcId = r.Id }; add.Stats[0].Health = 100; add.Stats[2].Health = 100;
            npcs.Add(new NpcAddedEvent(0, add));
            var alive = CandidateOf(obj);
            if (alive is not { } a0) { npcs.Remove(obj, false); continue; }
            // alive: the body box (CorpseHit off)
            var pose0 = npcs.PoseOf(obj);
            var bodyBox = SkillHit.NpcBody(r.CollisionWidth, r.CollisionDepth, r.CollisionHeight, a0.Position, pose0?.RotZ ?? 0);
            if (string.IsNullOrEmpty(r.CorpseEffect)) r.CorpseEffect = "Eff_check_corpse.xml";   // no row of the data names one
            spawnedKept.Clear(); stoppedKept.Clear();
            npcs.Remove(obj, true);
            var st = npcs.DeadStateOf(obj);
            string damg = SkillHit.CorpseHitSequence(st?.Anim);
            if (damg != null && !npcs.HasSequence(obj, damg) && npcs.HasSequence(obj, st.Value.Anim))
            {
                // a model without the corpse damage sequence: a hit after the death sequence plays nothing (PlayAnimation
                // of a sequence the model lacks) and does not throw
                for (ulong until = Time.GetTicksMsec() + 20000; Time.GetTicksMsec() < until && npcs.DeadStateOf(obj) is { Finished: false };)
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                int lackHits = npcs.CorpseHits;
                try { npcs.Hit(obj, NpcHitKind.Cast, -10, true, HitOwner.Pc, null); }
                catch (System.Exception e) { Check(false, $"corpse row {r.Id} without {damg}: a hit threw {e.GetType().Name}"); }
                Check(npcs.CorpseHits == lackHits, $"corpse row {r.Id} without {damg}: a hit counted a damage sequence");
                lacking++;
            }
            if (damg == null || !npcs.HasSequence(obj, damg) || !npcs.HasSequence(obj, st.Value.Anim)) { npcs.Remove(obj, false); continue; }
            corpseRow = r; corpseObj = obj;
            Check(!a0.CorpseHit && a0.Body.Center == bodyBox.Center, $"corpse row {r.Id} alive: not hit by its body box");
            // dead: the corpse box, at the npc's facing turned by the rotation entry of its death sequence
            var dead = CandidateOf(obj);
            var pose = npcs.PoseOf(obj);
            int rot = SkillHit.CorpseRotation(r.CorpseRotation, st.Value.Anim) ?? 0;
            var want = SkillHit.CorpseBody(r.CorpseWidth, r.CorpseDepth, r.CorpseHeight, r.CorpseAdded, dead?.Position ?? default, (pose?.RotZ ?? 0) + rot);
            Check(dead is { CorpseHit: true } d && (d.Body.Center - want.Center).Length() < 1e-3f && (d.Body.Extents - want.Extents).Length() < 1e-3f
                    && (d.Body.AxisX - want.AxisX).Length() < 1e-4f,
                $"corpse row {r.Id} dead ({st.Value.Anim}, rotation {rot}): box {dead?.Body.Center}/{dead?.Body.Extents}/{dead?.Body.AxisX}, not the corpse box {want.Center}/{want.Extents}/{want.AxisX}");
            // the name tag: the corpse's offsetNametag, hung from Eff_Body (a row without a tag has none)
            var place = npcs.RootOf(obj) is { } root ? tags.NpcPlaceOf(root) : null;
            corpseTag = place?.ToString() ?? "none";
            Check(!r.Nametag || string.IsNullOrEmpty(r.Name) || place == (r.CorpseOffsetNametag, "Eff_Body"),
                $"corpse row {r.Id} dead: tag at {place}, not ({r.CorpseOffsetNametag}, Eff_Body)");
            // the corpse effect kept on the body while dead, stopped when the npc leaves
            Check(spawnedKept.Count == 1 && spawnedKept[0].fx == r.CorpseEffect && spawnedKept[0].actor != null && npcs.CorpseEffectOf(obj) == 77,
                $"corpse effect not kept on the dead npc ({spawnedKept.Count}, id {npcs.CorpseEffectOf(obj)})");
            // a hit before the death sequence ends plays nothing; after it, a cast's and a splash's below 0 play the damage
            // sequence, a dot's and one of 0 none
            int hits0 = npcs.CorpseHits;
            // the death sequence ends on the body's AnimationPlayer clock, real time: the waits below are 20 s of it, not a frame
            // count (an uncapped headless run passes 600 frames in a fraction of the sequence)
            npcs.Hit(obj, NpcHitKind.Cast, -10, true, HitOwner.Pc, null);
            Check(npcs.CorpseHits == hits0, "a hit before the death sequence ended played the corpse damage sequence");
            // (and the layer steps each frame as the field steps it: the death sequence's end is read there, DeadStep)
            for (ulong until = Time.GetTicksMsec() + 20000, last = Time.GetTicksMsec(); Time.GetTicksMsec() < until && npcs.DeadStateOf(obj) is { Finished: false };)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                ulong now = Time.GetTicksMsec();
                npcs.Process((now - last) / 1000f);
                last = now;
            }
            Check(npcs.DeadStateOf(obj) is { Finished: true }, $"the death sequence {st.Value.Anim} did not end");
            npcs.Hit(obj, NpcHitKind.Dot, -10, true, HitOwner.Pc, null);
            npcs.Hit(obj, NpcHitKind.Cast, 0, true, HitOwner.Pc, null);
            npcs.Hit(obj, NpcHitKind.Cast, -10, true, HitOwner.Pc, null);
            npcs.Hit(obj, NpcHitKind.Splash, -10, false, HitOwner.Pc, null);
            Check(npcs.CorpseHits == hits0 + 2, $"corpse damage sequences {npcs.CorpseHits - hits0} ({damg}) from a dot, a cast of 0, a cast and a splash, not 2");
            npcs.Remove(obj, false);   // ~CNpc runs with the body's release, after its stay (Leave)
            for (int f = 0; f < 600 && stoppedKept.Count == 0; f++) { npcs.Process(1 / 60f); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
            Check(stoppedKept.Count == 1 && stoppedKept[0] == 77, $"the corpse effect was not stopped when the npc left ({stoppedKept.Count})");
            break;
        }
        Check(corpseRow != null, "no corpse row with a corpse damage sequence on its model");
        GD.Print($"npc dead: npc {npcId}, deaths {npcs.Deaths}, corpse row {corpseRow?.Id} (tag {corpseTag}), rows without the damage sequence hit {lacking}, {(fails.Count == 0 ? "ok" : "FAIL " + string.Join("; ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);

        float? BodyBoost(int id)
        {
            // every character material on the npc's body carries the written scale, the nif's own value replaced
            var mats = npcs.BoostMaterialsOf(id);
            if (mats == null || mats.Count == 0) return null;
            float v = mats[0].GetShaderParameter(ShaderParam.ColorBoost).AsSingle();
            foreach (var m in mats) if (m.GetShaderParameter(ShaderParam.ColorBoost).AsSingle() != v) return float.NaN;
            return v;
        }
    }

    /// <summary>The hold key's nearest-actor search over the npcs: a live npc's Hold_PointNN bone is found within range,
    /// the dead one is skipped, a range below the distance or a nearer pick finds none, and the poll allocates nothing.</summary>
    static void HoldNodes(NpcLayer npcs, System.Action<bool, string> check)
    {
        Vector3 at = default;
        foreach (int id in new[] { 1, 2 })
        {
            if (!npcs.HoldInfo(id, out _, out _, out var visual) || visual == null) { check(false, $"npc {id}: no model for the hold check"); return; }
            var sk = visual.GetNodeOrNull<Skeleton3D>("Model/" + ModelBuilder.SkeletonName);
            if (sk == null) { check(false, $"npc {id}: no skeleton"); return; }
            int b = sk.AddBone("Hold_Point00");
            sk.SetBonePosePosition(b, new Vector3(0, 100, 0));
            at = sk.GlobalTransform * sk.GetBoneGlobalPose(b).Origin;
        }
        var from = at + new Vector3(10, 0, 0);
        float best = float.MaxValue;
        int got = 0;
        string node = null;
        npcs.NearestHold(from, 230, ref best, ref got, ref node);
        check(got == 1 && node == "Hold_Point00" && Mathf.Abs(best - 10) < 0.01f, $"npc hold: {got} '{node}' at {best} (want the live npc 1 at 10)");
        float d1 = best;
        best = float.MaxValue; int none = 0; string n0 = null;
        check(!npcs.NearestHold(from, 5, ref best, ref none, ref n0) && none == 0, "npc hold: found beyond the range");
        best = 5;
        check(!npcs.NearestHold(from, 230, ref best, ref none, ref n0) && best == 5, "npc hold: replaced a nearer pick");
        // FindNearestActor's tie: of equal distances the lowest object id wins
        best = d1; int tie = 5; string tn = "x";
        check(npcs.NearestHold(from, 230, ref best, ref tie, ref tn) && tie == 1, $"npc hold tie: npc 1 did not beat id 5 ({tie})");
        best = d1; tie = 1; tn = "x";
        check(!npcs.NearestHold(from, 230, ref best, ref tie, ref tn) && tn == "x", "npc hold tie: an equal pick was replaced");
        long a0 = System.GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) { best = float.MaxValue; none = 0; npcs.NearestHold(from, 230, ref best, ref none, ref n0); }
        long alloc = System.GC.GetAllocatedBytesForCurrentThread() - a0;
        check(alloc == 0, $"npc hold poll allocates {alloc} B per 100");
        GD.Print($"npc dead: hold node of npc {got} '{node}' at {best:0.##}, {alloc} B per 100 lookups");
    }
}
