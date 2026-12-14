using Godot;
using Ms2.Ui.Skills;

namespace Ms2Godot.Net;

// The sounds of a damage record on one target besides the npc's own hit sound (NpcLayer.Hit): a PC's hit sound and death
// voice (PC::vfunc_33 / vfunc_34 / vfunc_35, pc.cpp:884-1085) and a dot's hit sound on an npc (CNpc::vfunc_34); the choices
// are Ms2.Ui.Skills.CombatVoice's.
public partial class RemoteLayer
{
    /// <summary>The own PC's <see cref="Remote.GrabPushRecord"/>: set by the own reaction (LiveSession.ReactToHits) at the
    /// packet, read by its hit sound here.</summary>
    CombatVoice.RecordKey ownGrabPush;

    /// <summary>The own reaction pushed the own PC out of the grab state with this record (PC::vfunc_33 / vfunc_35 bPush).</summary>
    public void NoteOwnGrabPush(Ms2.Net.Packets.SkillDamage d) => ownGrabPush = CombatVoice.RecordKey.Of(d);

    /// <summary>Whether <paramref name="noted"/> is this record's grab push; clears it when it is.</summary>
    static bool TakeGrabPush(ref CombatVoice.RecordKey noted, Ms2.Net.Packets.SkillDamage d)
    {
        if (noted != CombatVoice.RecordKey.Of(d)) return false;
        noted = default;
        return true;
    }

    /// <summary>
    /// A record's sounds on <paramref name="t"/>, after its hit on the target:
    /// - on the own PC or another PC: the hit sound (<see cref="CombatVoice.PcHitSound"/>: the record's attack material, or a
    ///   dot's buff level's soundMaterial, on defence material 1, the owner's object kind, the PC's place), then, when the PC
    ///   is dead (IsDead), its death voice (PC::FUN_141653740, <see cref="CombatVoice.PcDeathVoice"/>);
    /// - on an npc, a dot's hit sound (<see cref="CombatVoice.NpcDotSound"/>, on the npc's defenceMaterial).
    /// A dot's buff is the target's list entry of the packet's buff id (CDotDamageRecord m_nEffectLevel, FUN_14096fc80).
    /// The own PC's is looked up in packet order (<see cref="QueuedBuffRemovals"/>): a remove read after the record does not hide it.
    /// STILL-OPEN: a server that writes the dot's tick count there, not the buff's key, finds another entry or none.
    /// A cast's or splash's hit sound needs its total below 0 (the client's sign for health taken, PC::vfunc_33
    /// pc.cpp:923 GetTotalDamage() &lt; 0, CDamageRecord::AddDamage skillrecord.cpp:554 storing the raw amounts); a server that
    /// writes those amounts positive is read as health taken on the GMS2 profile (SkillDamage.Read), so its hits play it too.
    /// A record that pushed the PC out of the grab state (bPush, noted by the reaction off the state before its change,
    /// <see cref="TakeGrabPush"/>) plays it whatever its total.
    /// The dead flag is the client's: PCBase::IsDead (@0x14166ce30, pcbase.cpp:1256) reads m_unk_15c, which only
    /// PC::vfunc_137 (pc.cpp:4600; called by OnDeadUser scenestategame.cpp:6542 and OnUserState state 12 :5768) and
    /// OnAddUser (:11186) set and OnRevival (:7397) clears; the record's damage part (FUN_141671c20) does not. So a killing
    /// record read before its DeadUser finds the PC alive in the client too and plays no death voice (PC::vfunc_33
    /// pc.cpp:960-961), and one read after it plays the voice.
    /// </summary>
    void PlayRecordSounds(Ms2.Net.Packets.SkillDamage d, Ms2.Net.Packets.HitTarget t, HitOwner owner, bool byLocal, bool ownerBoss, int ownerWeapon = -1)
    {
        var audio = FieldAudio.Instance;
        if (audio == null || t.TargetId == 0) return;
        bool self = t.TargetId == Tracker.SelfObjectId;
        Remote target = null;
        if (!self && !users.TryGetValue(t.TargetId, out target) && !npcs.Has(t.TargetId)) return;
        int ownerKind = CombatVoice.ObjectKind(owner, byLocal, ownerBoss);
        var constants = World.FieldContents.Constants(packs);
        var dotBuffs = d.Mode == 3 ? BuffsOf(t.TargetId) : null;
        var dotBuff = d.Mode != 3 ? null : self ? OwnEntry(d.BuffId) : dotBuffs?.Find(d.BuffId);
        int dotMaterial = dotBuff?.LevelData?.DotSoundMaterial ?? 0;
        if (d.Mode == 3 && dotMaterial == 0 && LiveSession.LiveCheck)
            GD.Print($"audio: dot {t.TargetId} buff key {d.BuffId}: list {(dotBuffs == null ? "none" : string.Join(" ", System.Linq.Enumerable.Select(dotBuffs.Buffs, b => $"{b.Key}:{b.Id}")))}, entry {(dotBuff == null ? "none" : $"{dotBuff.Id} level {dotBuff.Level} data {dotBuff.LevelData != null}")}");
        if (!self && target == null)
        {
            if (CombatVoice.NpcDotSound(ownerKind, d.Mode == 3 ? dotMaterial : 0, constants) is { } dot
                && npcs.RootOf(t.TargetId) is { } root && npcs.RowOf(t.TargetId) is { } row)
            {
                bool played = audio.PlayHitSound(dot.Attack, row.DefenceMaterial, ownerKind, root.GlobalPosition, dot.Volume, ViewerPosition, HitSoundRand);
                if (LiveSession.LiveCheck) GD.Print($"audio: npc dot sound {t.TargetId} buff {d.BuffId} material {dot.Attack}/{row.DefenceMaterial} owner kind {ownerKind} volume {dot.Volume:F2} played {played}");
            }
            return;
        }
        var live = LiveSession.Instance;
        Node3D body = self ? live?.OwnPlayer : target.Visual;
        if (body == null || !IsInstanceValid(body)) return;
        int targetKind = self ? 1 : 3;
        int attack = d.Mode == 3 ? 0 : NpcHitSound.AttackMaterial(owner, NpcHitSound.RecordAttack(d, RegionSkillOf, attackOf), ownerWeapon);
        long total = Ms2.Ui.Skills.NpcVibrate.TotalDamage(t.Hits);
        bool grabPush = d.Mode != 3 && TakeGrabPush(ref self ? ref ownGrabPush : ref target.GrabPushRecord, d);
        if (CombatVoice.PcHitSound(d.Mode, total, targetKind, attack, dotMaterial, constants, grabPush) is not { } hit)
        {
            if (LiveSession.LiveCheck) GD.Print($"audio: pc hit sound {t.TargetId} mode {d.Mode} none: material {attack} total {total} skill {d.SkillId}");
        }
        else
        {
            bool played = audio.PlayHitSound(hit.Attack, CombatVoice.PcDefenceMaterial, ownerKind, body.GlobalPosition, hit.Volume, ViewerPosition, HitSoundRand);
            if (LiveSession.LiveCheck) GD.Print($"audio: pc hit sound {t.TargetId} mode {d.Mode} material {hit.Attack} owner kind {ownerKind} target kind {targetKind} volume {hit.Volume:F2} grab push {grabPush} played {played}");
        }
        bool dead = self ? live?.Me.Dead ?? false : target.Pc?.States.Dead ?? false;
        if (!dead) return;
        var (type, actor) = CombatVoice.PcDeathVoice(ownerKind, targetKind);
        if (LiveSession.LiveCheck) GD.Print($"audio: pc death voice {t.TargetId} owner kind {ownerKind} target kind {targetKind}: type {type} for {actor}");
        if (actor == VoiceActor.Target && self)
            audio.PlayEventVoice(type, live.Me.User.Gender, live.Me.User.JobCode, true, Ms2.Audio.SoundMusicEffectState.CasterMyPc, body.GlobalPosition, ViewerPosition, live.OwnBuffList?.SoundPitch ?? 0);
        else if (actor == VoiceActor.Owner && byLocal && live?.OwnPlayer is { } me && IsInstanceValid(me))
            audio.PlayEventVoice(type, live.Me.User.Gender, live.Me.User.JobCode, true, Ms2.Audio.SoundMusicEffectState.CasterMyPc, me.GlobalPosition, ViewerPosition, live.OwnBuffList?.SoundPitch ?? 0);
        else if (actor == VoiceActor.Owner && users.TryGetValue(d.OwnerId, out var o) && o.Visual != null && IsInstanceValid(o.Visual))
            audio.PlayEventVoice(type, o.Gender, o.Pc.JobGroup, false, Ms2.Audio.SoundMusicEffectState.CasterOtherPc, o.Visual.GlobalPosition, ViewerPosition, o.Buffs?.SoundPitch ?? 0);
    }
}
