using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Skills;

namespace Ms2Godot.Net;

// The own PC's reaction to the hits that land on it (PC::vfunc_33, pc.cpp:885; vfunc_35, :1010): its push and its StateHit.
public partial class LiveSession : IOwnHitField
{
    /// <summary>The own special ability 0x27 total (CEquipment::GetAbilityTotal, the push resistance level); set by the HUD
    /// that keeps the worn part and the own buffs.</summary>
    public Func<int> OwnPushResistLevel = () => 0;
    /// <summary>The own buffs' super armor (AdditionalCliList::GetSuperArmor's buff part) on a field of map type 9 or not.</summary>
    public Func<bool, uint> OwnBuffSuperArmor = _ => 0;

    /// <summary>The objects' hit effect throttle (the GameObject's +0x11c state FUN_14146c990 reads): one for the own and the
    /// other players' magics and the damage's hit effect, emptied with each field and an object's entry when it leaves.</summary>
    public readonly Ms2.Ui.Hud.HitEffectThrottle HitEffects = new();

    readonly StateHitData ownHitData = new();
    int hitMapId = -1, hitMapType;

    /// <summary>The current field's map type (CFieldData), read once per field.</summary>
    int HitMapType()
    {
        int id = FieldId ?? 0;
        if (id != hitMapId)
        {
            hitMapId = id;
            hitMapType = FieldData.FindById(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), id)?.MapType ?? 0;
        }
        return hitMapType;
    }

    /// <summary>The current field's map type.</summary>
    public int FieldMapType => HitMapType();

    /// <summary>CFieldData::FUN_1403744a0 of the current field: its map type is 9 (a PvP field).</summary>
    public bool FieldIsPvp => HitMapType() == 9;

    /// <summary>Live check only: the records that reached the own PC's hit reaction, and those that entered StateHit.</summary>
    public int LiveOwnHits, LiveOwnHitStates;

    /// <summary>
    /// OnSkillDamage's records on the own PC (<see cref="OwnHitRecords"/>): each record goes to the magic service and on to
    /// the PC's hit reaction: PC::vfunc_33 for a skill hit (mode 1), vfunc_35 for a region (mode 5) or splash (mode 6) hit.
    /// A mode 1 record that reaches the PC ends the auto-find first (PC::vfunc_33, pc.cpp:895-896); vfunc_35 does not.
    /// The ground of GetPush is a map type of 9 or 3; the buffs' super armor counts as on map type 9 for type 9.
    /// The magic service hands each record over at the packet (<see cref="HitRecordGate"/>: FUN_14146b440's callers pass
    /// bTracked 1), and a cast record with no hits never reaches vfunc_33 (FUN_14146b440 returns on an empty m_arrB0,
    /// magicdata.cpp:2738). STILL-OPEN: an npc caster with property tag 0x11 moves the record's position to the aimed one
    /// (needs FUN_14145e1a0). Mode 3 is PC::vfunc_34 (<see cref="ReactToDot"/>).
    /// The super armor is GetSuperArmor's: the cast's (<see cref="Player.CastSuperArmor"/>) in StateSkill and the buffs'. The buffs' invoke effects of the hit
    /// (event 1, pc.cpp:891 and :1016) play in the remote layer (RemoteLayer.PlayHitInvokeEffects), not here.
    /// A mode 5 packet ends at a target npc with property tag 0x1d and no collision anchors (RemoteLayer.RecordsReached).
    /// </summary>
    void ReactToHits(SkillDamage d)
    {
        if (player == null || remote == null) return;
        // a mode 5 target npc with property tag 0x1d and no anchors ends the packet (scenestategame.cpp:7802-7803)
        int reached = remote.RecordsReached(d);
        for (int i = 0; i < reached; i++)
        {
            var t = d.Targets[i];
            if (t.TargetId != selfObject) continue;
            if (d.Mode == 3) { ReactToDot(d, t); continue; }
            if (!OwnHitRecords.TryRecord(d, t, this, out var record)) return;
            if (!HitRecordGate.Runs(d.Mode, t.Hits.Length)) continue;
            if (d.Mode == 1) autoFind?.CancelUnlessFound();   // PC::vfunc_33 (pc.cpp:895-896): a record on the own pc ends the auto-find
            long total = OwnHitRecords.Total(t);
            int mapType = HitMapType();
            bool ground = mapType is 9 or 3;
            uint armor = HitReaction.SuperArmor(player.ClientStateId, player.CastSuperArmor(mapType == 9), OwnBuffSuperArmor(mapType == 9));
            ownHitData.Clear();
            bool flashes = PcHitFeedback.Flashes(record.Attack, total, player.ClientStateId, ground);   // the state before the change
            if (PcHitFeedback.GrabPush(record.Attack, player.ClientStateId, ground)) remote?.NoteOwnGrabPush(d);   // its hit sound's bPush
            var change = OwnHitRecords.React(record, total, player, this, armor, Invincible.Active, ground, OwnPushResistLevel(),
                ownHitData, out string grabNode);
            if (LiveCheck)
            {
                LiveOwnHits++;
                if (change == HitReaction.Change.Hit) LiveOwnHitStates++;
                Godot.GD.Print($"live: mode {d.Mode} hit on the own player: {change}, total {total}, flash {flashes}, push {player.Push.Running}, up {ownHitData.UpDistance}, grab {record.OwnerId} {grabNode}, kind {record.Attack.GetPush(ground)}, armor {armor}, invincible {Invincible.Active}, state 0x{player.ClientStateId:x}, map type {mapType}, skill {d.SkillId}/{d.Level} {d.Motion}/{d.AttackPoint}");
            }
            if (change != HitReaction.Change.None) LeaveCallsByHit();   // vfunc_59 runs the left state's vfunc_5 before the new one
            // The state change, or the kept state's vfunc_6 (pc.cpp:952), leaves a running interaction, npc interaction,
            // react, summon or recall cast: the bar is cancelled and nothing is sent
            if ((change != HitReaction.Change.None || total < 0)
                && InteractKey.LeaveForHit(InteractObjects, InteractNpcs, reactState, summonCast, recallCast) && LiveCheck)
                Godot.GD.Print($"live: own cast left by a hit, change {change}, total {total}");
            if (change != HitReaction.Change.None || total < 0) autoInteraction?.Cancel();
            if (change == HitReaction.Change.Hit) player.EnterHit(ownHitData, ownHitData.Duration > 0f);   // vfunc_59(0xd, data, 0, duration > 0), pc.cpp:943
            else if (change == HitReaction.Change.Idle) player.ReactIdle();
            else if (change == HitReaction.Change.Grab) player.GrabOn(record.OwnerId, grabNode);   // PC::FUN_1416538d0's vfunc_59(0x2b)
            else if (total < 0)
            {
                HitCalls();   // StateCashCall::vfunc_6 and StateTaxiCall::vfunc_6
                // pc.cpp:952: the state kept takes vfunc_6; StateSummon, StateRecall and StateTreeWatering enter StateIdle
                int st = ownStateExit.State;
                if (st != 0 && Me.State == st && ownStateExit.Hit() && Me.LeaveServerState(st))
                {
                    if (LiveCheck) Godot.GD.Print($"live: server state 0x{st:x} left by a hit");
                    SyncOwnStateCast();
                    player.ReactIdle();
                }
                EndTalkOfOwnState();
                // StateFishing::vfunc_6 (statefishingdata.cpp:428-432): the hit puts the own pc in StateIdle; its vfunc_5 sends mode 1
                if (player.FishingHit() && LiveCheck) Godot.GD.Print("live: fishing left by a hit");
                // StateBanner / StateMicroGameRps / StateMicroGameCoupleDance::vfunc_6 (pc.cpp:952, 1075): hit leaves to StateIdle
                if (player.MicrogameHit() && LiveCheck) Godot.GD.Print("live: microgame/banner left by a hit");
            }
            if (flashes) player.HitFlash();   // AddColorBoost(0.7, 0.1, 0.1), pc.cpp:953-954, :1074-1075
        }
    }

    /// <summary>
    /// PC::vfunc_34 (@0x1416529f0, pc.cpp:968-985) on the own PC: a dot (a total below 0) with no super armor
    /// (GetSuperArmor, the cast's in StateSkill and the buffs'), a state that takes hits and its buff's hitImmuneBreak above
    /// PC::vfunc_64's 0 (pc.cpp:1294) enters StateHit with no data (vfunc_59(0xd, 0, 0, 0)); every dot then flashes
    /// (AddColorBoost, pc.cpp:986-989), here by its share of the max hp (<see cref="PcHitFeedback.DotFlashStrength"/>). The buff is the own list's entry of the packet's key at its arrival.
    /// </summary>
    void ReactToDot(SkillDamage d, HitTarget t)
    {
        long total = OwnHitRecords.Total(t);
        bool mapType9 = HitMapType() == 9;
        uint armor = HitReaction.SuperArmor(player.ClientStateId, player.CastSuperArmor(mapType9), OwnBuffSuperArmor(mapType9));
        int hib = HitReaction.DotHitImmuneBreak(OwnBuffList?.Find(d.BuffId));
        bool enters = HitReaction.DotEntersHit(total, armor, player.StateTakesHits, hib);
        if (LiveCheck)
        {
            LiveOwnHits++;
            if (enters) LiveOwnHitStates++;
            Godot.GD.Print($"live: mode 3 dot on the own player: {(enters ? "Hit" : "None")}, total {total}, buff {d.BuffId} hitImmuneBreak {hib}, armor {armor}, state 0x{player.ClientStateId:x}");
        }
        if (enters)
        {
            LeaveCallsByHit();   // vfunc_59 runs the left state's vfunc_5 before the new one
            InteractKey.LeaveForHit(InteractObjects, InteractNpcs, reactState, summonCast, recallCast);
            autoInteraction?.Cancel();
            player.EnterHit(null, false);
        }
        player.HitFlash(PcHitFeedback.DotFlashStrength(total, Ms2Godot.Ui.StubHudData.Instance.Player.HpMax));
    }

    SkillAttackDamage IOwnHitField.AttackDamage(int skillId, short level, int motion, int attack) =>
        remote?.AttackDamage(skillId, level, motion, attack);

    (int Skill, short Level)? IOwnHitField.RegionSkill(int regionId) =>
        regionSkills.TryGetValue(regionId, out var s) ? s : null;

    string IOwnHitField.NearestGrabNode(int ownerId, System.Numerics.Vector3 pos) => remote?.NearestGrabNode(ownerId, pos);

    bool IOwnHitField.HolderRidesWithEventBuff2(int holderId) => remote?.HolderOf(holderId, 2) is (true, true, true);

    bool IOwnHitField.ArrowRecord(int skillId, short level, int motion, int attack) =>
        remote?.AttackData(skillId, level, motion, attack)?.ArrowRecord ?? false;

    (System.Numerics.Vector3 Pos, System.Numerics.Vector3 Forward)? IOwnHitField.Owner(int objectId)
    {
        if (remote?.PoseOf(objectId) is not { } pose) return null;
        SkillHit.Axes(pose.RotZ, out var forward, out _);
        return (pose.Pos, forward);
    }
}
