using Godot;
using Ms2.Ui;
using Ms2.Ui.Skills;

namespace Ms2Godot.Net;

// The own player's skill sends (SendOp Skill 0x20).
public partial class LiveSession
{
    /// <summary>Harness counts of the own skill sends and the server's refusals (the scripted combat sweep reads them per
    /// cast): casts, mode 1 target sends (attack, region hit, splash) and SkillUseFailed packets.</summary>
    public int CastsSent { get; private set; }
    public int DamagesSent { get; private set; }
    public int HitsSent { get; private set; }
    public int SplashesSent { get; private set; }
    public int SkillUseFailures { get; private set; }

    /// <summary>
    /// The send of an own cast (StateSkill::FUN_1417ea570, stateskill.cpp:1807, <see cref="SkillCast.Use"/>): a state skill's
    /// SendOp StateSkill 0x21, else the mode 0 send (FUN_1417ebc00, :2079) with the server tick taken at the send; both with the
    /// client's elapsed time (CMainSystem::GetElapsedTime); feature 174 (HoldAttack) adds the attached target. False offline.
    /// </summary>
    public bool SendCast(CastRecord r, bool holdAttackFeature)
    {
        if (game == null) return false;
        // UseStateSkill kind 0x26 (stateskill.cpp:2009-2021): MyPC's class uses the record's item, no send
        if (!r.Skill.IsEmotion && r.Skill.ActionKind == 0x26 && r.ItemUid != 0) { UseStateSkillItem(r.ItemUid); return true; }
        if (SkillCast.Use(r, game.Session.ServerTick, game.Session.ElapsedMs, holdAttackFeature) is { } pk) { Send(pk); CastsSent++; }
        return true;
    }

    /// <summary>UseStateSkill kind 0x26's item (<see cref="RideItemUse.StateSkillItemKind"/>): a ride item to UseRideeItem
    /// (mypc.cpp:4627), a pet item to MyPC::FUN_14152aa90(item, 0) through <see cref="StateSkillPet"/> (the HUD shows its bind
    /// box), else nothing.</summary>
    void UseStateSkillItem(long uid)
    {
        var data = Items.Get(uid) is { } item ? ItemDataOf(item.Id) : null;
        switch (RideItemUse.StateSkillItemKind(data))
        {
            case SummonItemKind.Ride: UseRideeItem(uid); break;
            case SummonItemKind.Pet: StateSkillPet?.Invoke(uid); break;
        }
    }

    /// <summary>The HUD's MyPC::FUN_14152aa90(item, 0) for a pet item of UseStateSkill's kind 0x26: <see cref="UsePetItem"/>
    /// with the item's bind rule, and the bind box on <see cref="PetItemUse.Outcome.BindConfirm"/>.</summary>
    public System.Action<long> StateSkillPet;

    /// <summary>SendOp RequestAdditionalEffect 0x5C of the GM additional-effect dialog (uiadditionalcontroldialog.cpp:139-160).
    /// The dialog (UIAdditionalControlDialog, a developer tool of the debug hotkeys) has no port: no data set has its movie
    /// (AdditionalControlMovieTests), so nothing calls this. False offline.</summary>
    public bool SendAdditionalEffect(Ms2.Net.Packets.AdditionalEffectRequest req)
    {
        if (game == null) return false;
        Send(req);
        return true;
    }

    /// <summary>The mode 4 send of the running own cast's id when the skill state is left for the walk or the jump
    /// (StateSkill::SendSkillMode4 @0x1417f4e10, stateskill.cpp:1691; the swing cancel :1553, :1558). False offline.</summary>
    public bool SendSkillStop(long castId)
    {
        if (game == null) return false;
        Send(new Ms2.Net.Packets.SkillStopRequest(castId));
        return true;
    }

    /// <summary>StateSkill::vfunc_5 / vfunc_7 (stateskill.cpp:548-555, :585-589) for the own pc: leaving the skill state of
    /// <paramref name="skillId"/> lets the held item go and sends RequestCube 0x12 when <paramref name="heldSkill"/>, the held
    /// item's skill, is that skill (<see cref="Ms2.Ui.HeldItem.LeaveSkill"/>).</summary>
    public bool LeaveSkillHeldItem(int skillId, int heldSkill) => HeldItem.LeaveSkill(skillId, heldSkill, Send);

    /// <summary>A target id for the packet log, with what it is here: the own pc, another pc or an npc.</summary>
    string TargetTag(int id) => id == selfObject ? $"{id}(own)" : remote?.HasUserOrHeld(id) == true ? $"{id}(pc)" : remote?.HasNpc(id) == true ? $"{id}(npc)" : $"{id}";

    /// <summary>The mode 1 sub-mode 0 send of an own attack's targets (StateSkill::FUN_1417ecce0, stateskill.cpp:1370). False offline.</summary>
    public bool SendDamage(Ms2.Net.Packets.SkillDamageRequest req)
    {
        if (game == null) return false;
        Send(req); DamagesSent++;
        if (req.Targets.Count > 0) MarkCombatNow();
        if (LogPackets)
            GD.Print($"live: Skill 1/0 sent, cast {req.CastId} attack {req.Attack} targets [{string.Join(' ', req.Targets.Select(t => TargetTag(t.TargetId)))}]");
        return true;
    }

    /// <summary>The mode 1 sub-mode 1 send of an own magic's region hits (CMagic::FUN_141464d00, magicdata.cpp:1830). False offline.</summary>
    public bool SendHit(Ms2.Net.Packets.SkillHitRequest req)
    {
        if (game == null) return false;
        Send(req); HitsSent++;
        if (req.Targets.Count > 0) MarkCombatNow();
        if (LogPackets)
            GD.Print($"live: Skill 1/1 sent, cast {req.CastId} serial {req.Serial} attack {req.Attack} targets [{string.Join(' ', req.Targets.Select(t => TargetTag(t.Id)))}]");
        return true;
    }

    /// <summary>"Instant hit feedback": a sent own hit's feedback on its living npc targets now, before the reply
    /// (<see cref="RemoteLayer.PredictOwnHit"/>); nothing before the field is built.</summary>
    public void PredictOwnHit(Ms2.Net.Packets.SkillHitRequest req, in Ms2.Ui.Hud.TagIdentity tag)
    {
        if (remote != null && IsInstanceValid(remote)) remote.PredictOwnHit(req, tag);
    }

    /// <summary>The mode 1 sub-mode 2 send of an own magic's splash (CMagic::FUN_14145f570, magicdata.cpp:1156): every own
    /// magic's end and a piercing arrow's intervals (OwnTagMagics, sent from HudScene.TickOwnTagMagics). False offline.</summary>
    public bool SendSplash(Ms2.Net.Packets.SkillSplashRequest req)
    {
        if (game == null) return false;
        Send(req); SplashesSent++;
        return true;
    }

    /// <summary>The mode 2 sync of the own skill state (StateSkill::SendChargeState, stateskill.cpp:1271). False offline.</summary>
    public bool SendSync(Ms2.Net.Packets.SkillSyncRequest req)
    {
        if (game == null) return false;
        Send(req);
        return true;
    }

    /// <summary>A continue round's mode 3 (CSkillRecord::SendSkill, skillrecord.cpp:441) at the server tick. False offline.</summary>
    public bool SendRound(CastRecord r)
    {
        if (game == null) return false;
        Send(SkillCast.SendSkill(r, game.Session.ServerTick));
        return true;
    }

    /// <summary>The field's other players and npcs an own attack can hit (cleared first); empty before the field is built.</summary>
    public void HitCandidates(System.Collections.Generic.List<HitCandidate> into)
    {
        into.Clear();
        remote?.HitCandidates(into);
    }

    /// <summary>Another player of the field as a hit candidate (<see cref="RemoteLayer.TryPcCandidate"/>); false for any
    /// other id and before the field is built.</summary>
    public bool TryPcCandidate(int id, out HitCandidate c)
    {
        c = default;
        return remote != null && remote.TryPcCandidate(id, out c);
    }

    /// <summary>The cast id of a new own cast: GenerateUniqueId over the server time (offline the local clock).</summary>
    public static long NewCastId() =>
        Ms2.Net.Packets.UniqueId.Next(Instance?.GameSession?.ServerTime ?? System.DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    /// <summary>The server tick a new record takes (CMainSystem::GetServerTick); offline the elapsed time.</summary>
    public static int CastTick() => Instance?.GameSession?.ServerTick ?? (int)Time.GetTicksMsec();

    /// <summary>A skill motion's effect in the field, through the combat layer the other players' casts use;
    /// <paramref name="casterKind"/> is the effect's object relation (FUN_141bd19d0: 1 the own PC).</summary>
    public void PlayFieldEffect(string effect, Vector3 at, float yawRadians, int casterKind)
        => remote?.PlayEffect(effect, at, yawRadians, casterKind);

    /// <summary>A bServer SkillDamage mode 0 of the local player (<see cref="RemoteLayer"/>'s OnRemoteMagics), with its skill
    /// and attack (null when the tables have none): the HUD makes its magics among the own ones.</summary>
    public event Action<Ms2.Net.Packets.SkillDamage, SkillData, SkillAttackData> OwnServerMagics;
    internal void OnOwnServerMagics(Ms2.Net.Packets.SkillDamage d, SkillData skill, SkillAttackData attack) => OwnServerMagics?.Invoke(d, skill, attack);

    /// <summary>The own magics' scene effects (an arrow's "effect" while it flies) after their tick, in the field.</summary>
    public void SyncOwnMagicEffects(Ms2.Ui.Hud.OwnTagMagics own) => remote?.SyncOwnSceneEffects(own);

    /// <summary>WorldService::GetObjectKind of an object id (worldservice_1.cpp:6296-6309): MyPC::vfunc_58 1 for the own PC
    /// (mypc.cpp:1247), PCBase::vfunc_58 3 for another (pcbase.cpp:1092), an npc's 5 or 6 for a boss; 0 for no object.</summary>
    public int ObjectKind(int objectId) =>
        objectId != 0 && objectId == SelfObjectId ? Ms2.Audio.SoundMusicEffectState.CasterMyPc : remote?.ObjectKind(objectId) ?? 0;

    /// <summary>Whether an object id is a hostile NPC (Friendly == 0, not a pet or player).</summary>
    public bool IsHostileOwner(int objectId) =>
        objectId != 0 && objectId != SelfObjectId && (remote?.IsHostileOwner(objectId) ?? false);

    /// <summary>COptimizer::FUN_14161ce60 (@0x14161ce60, optimizer.cpp:559-573): true for another PC hidden by the
    /// optimizer.</summary>
    public bool OptimalHidden(int objectId) => remote?.OptimalHidden(objectId) == true;

    /// <summary>Party / other-player opacity group for an effect owned by <paramref name="ownerId"/> (<see cref="Ms2.Formats.Options.EffectOpacityOptions"/>).</summary>
    public Ms2.Formats.Options.EffectOpacityGroup EffectOpacityGroup(int ownerId, bool support)
    {
        int kind = ObjectKind(ownerId);
        return remote != null ? remote.OpacityGroupOf(ownerId, kind, support) : Ms2.Formats.Options.EffectOpacityOptions.Classify(kind, false, support);
    }

    /// <summary>A kept effect on <paramref name="actor"/> (FUN_1411a49c0, SetActor) in the field's region skill node: its id,
    /// 0 when it did not spawn.</summary>
    public int SpawnKeptEffect(string effect, Node3D actor, int casterKind) => remote?.SpawnKeptEffect(effect, actor, casterKind) ?? 0;
    /// <summary>A kept effect stopped at once (CEffectService::FUN_1411a6060).</summary>
    public void StopKeptEffect(int id) => remote?.StopKeptEffect(id);
    /// <summary>The field's effect layer the kept ids belong to (null between fields).</summary>
    public object KeptEffectScope => remote?.KeptEffectScope;
    /// <summary>Whether a kept effect is still in (for the live checks).</summary>
    public bool IsKeptEffect(int id) => remote?.IsKeptEffect(id) == true;

    /// <summary>The buff lists' effect service through the field of the moment (none between fields).</summary>
    public Ms2.Ui.Skills.IBuffMotionEffects BuffEffects => buffEffects ??= new FieldBuffEffects(this);
    FieldBuffEffects buffEffects;

    sealed class FieldBuffEffects : Ms2.Ui.Skills.IBuffMotionEffects
    {
        readonly LiveSession s;
        public FieldBuffEffects(LiveSession s) => this.s = s;
        public int Keep(string effect, int ownerId, int casterId) => s.remote?.BuffEffects.Keep(effect, ownerId, casterId) ?? 0;
        public int Keep(string effect, int ownerId, int casterId, bool ownerHidden) => s.remote?.BuffEffects.Keep(effect, ownerId, casterId, ownerHidden) ?? 0;
        public int Keep(string effect, int ownerId, int casterId, bool ownerHidden, bool support) => s.remote?.BuffEffects.Keep(effect, ownerId, casterId, ownerHidden, support) ?? 0;
        public void Insert(string effect, int ownerId, int casterId) => s.remote?.BuffEffects.Insert(effect, ownerId, casterId);
        public void Insert(string effect, int ownerId, int casterId, bool ownerHidden) => s.remote?.BuffEffects.Insert(effect, ownerId, casterId, ownerHidden);
        public void Insert(string effect, int ownerId, int casterId, bool ownerHidden, bool support) => s.remote?.BuffEffects.Insert(effect, ownerId, casterId, ownerHidden, support);
        public void Stop(int id) => s.remote?.BuffEffects.Stop(id);
        public bool OwnerShown(int ownerId) => s.remote?.BuffEffects.OwnerShown(ownerId) == true;
        public bool OptimalHidden(int objectId) => s.remote?.OptimalHidden(objectId) == true;
    }
    /// <summary>A kept effect let go of, as an insert (<see cref="RemoteLayer.ReleaseKeptEffect"/>).</summary>
    public void ReleaseKeptEffect(int id) => remote?.ReleaseKeptEffect(id);
    /// <summary>A skill state's kept effect released (<see cref="RemoteLayer.ReleaseStateEffect"/>).</summary>
    public void ReleaseStateEffect(int id) => remote?.ReleaseStateEffect(id);

    /// <summary>The same turned by a full rotation (godot space), as an own magic's end effect.</summary>
    public void PlayFieldEffect(string effect, Vector3 at, Basis rotation, int casterKind)
        => remote?.PlayEffect(effect, at, rotation, casterKind);

    /// <summary>
    /// A CommonResource effect on the own PC (CEffectService::InsertEffect with SetActor of the PC and its object kind 1):
    /// <paramref name="key"/> is the commonResource.xml key; played by <see cref="PlayOwnEffect"/>. StateDead's death
    /// effect (statedead.cpp:161-166), the revival penalty and fall damage effects (CSceneStateGame), the ride on and off
    /// effects (PCBase::vfunc_120 / 121, pcbase.cpp:3325-3329, :3416-3422). StateDead's kept one (m_nEffect) is
    /// <see cref="StartDeathEffect"/>.
    /// </summary>
    internal void PlayOwnCommonEffect(string key)
    {
        if (player == null || !IsInstanceValid(player)) return;
        string path;
        try { path = Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage).CommonResource(key); }
        catch (Exception ex) { GD.PushWarning($"common effect {key}: {ex.Message}"); return; }
        PlayOwnEffect(path);
    }

    /// <summary>
    /// An effect xml inserted on the own PC as <see cref="PlayOwnCommonEffect"/> plays it (InsertEffect with SetActor: the
    /// effect follows the PC's node for its own life, kept by nothing); nothing for an empty path. A hidden body keeps it
    /// too: the client inserts on the PC whatever its hide reasons (the ride-on effect before a hideRider row's
    /// AddHideReason(2), pcbase.cpp:3324-3333; StateDead's after its vfunc_23(1), statedead.cpp:103-166), so the parts
    /// attached to the hidden body do not show while its placed parts and sounds play. <paramref name="actor"/> is another
    /// node of the own PC the client sets as the actor (its ridee); null is the body.
    /// </summary>
    void PlayOwnEffect(string path, Node3D actor = null)
    {
        if (string.IsNullOrEmpty(path) || player == null || !IsInstanceValid(player)) return;
        OwnEffectsPlayed?.Invoke(path);
        if ((actor ?? player.Visual) is { } visual)
            ReleaseKeptEffect(SpawnKeptEffect(path, visual, Ms2.Audio.SoundMusicEffectState.CasterMyPc));
    }

    /// <summary>An effect xml at an offset from the own PC (godot axes) turned to a yaw, as an effect inserted with its own transform.</summary>
    void PlayOwnEffectAt(string path, Vector3 offset, float yawRadians)
    {
        if (string.IsNullOrEmpty(path) || player == null || !IsInstanceValid(player)) return;
        OwnEffectsPlayed?.Invoke(path);
        remote?.PlayEffect(path, player.GlobalPosition + offset, yawRadians, Ms2.Audio.SoundMusicEffectState.CasterMyPc);
    }

    /// <summary>The effect xml of each own CommonResource effect played (for the checks).</summary>
    public Action<string> OwnEffectsPlayed;

    /// <summary>The skill rows the cooldowns look up (SkillDataTableCli); the HUD sets it once its tables are read.</summary>
    public System.Func<uint, SkillData> SkillRows;
    SkillCooltimes cooltimes;
    /// <summary>The own player's CSkillSystem cooldowns and charge uses, fed by the cooldown packets.</summary>
    public SkillCooltimes Cooltimes => cooltimes ??= new SkillCooltimes(id => SkillRows?.Invoke(id)) { AttackSpeed = () => OwnAttackSpeed, MapType = HitMapType };
    /// <summary>The own PC's current attack speed (stat 0xd of row 2, FUN_141670a00), which PCBase::vfunc_98 hands to
    /// CLua::CalcPcAsiR for the skill state's motion speed (<see cref="SkillCast.MotionSpeedScale"/>).</summary>
    public long OwnAttackSpeed => Me.Stats2[Ms2.Net.Replay.AttackSpeedRate.AttackSpeedStat];

    /// <summary>
    /// The own state's cancel (State::vfunc_7(1)): the cast uid to match (0 for any) and the state id the player must be in
    /// (0x10, the skill state, for OnSkillCancel and OnSkillUseFailed mode 5; mode 6's own state id).
    /// </summary>
    public event System.Action<long, int> OwnStateCancelled;

    /// <summary>OnSkillSync @0x141718150 (scenestategame.cpp:3361) for the own player: the HUD tests it against the own cast.</summary>
    public event System.Action<Ms2.Net.Packets.SkillSync> OwnSkillSync;

    /// <summary>OnSkillUse @0x141717b40 (scenestategame.cpp:3297) for the own player: the HUD offers its record to
    /// <see cref="OwnKept"/> (FUN_141673b40, :3341).</summary>
    public event System.Action<Ms2.Net.Packets.SkillUse> OwnSkillUse;
#if MS2_TESTHOOKS
    /// <summary>Harness: another actor's SkillUse as it comes (the live watchcasts step); null outside that step.</summary>
    public System.Action<Ms2.Net.Packets.SkillUse> OtherSkillUseSeen;
#endif

    /// <summary>PCBase m_unk_8e8, the own PC's kept cast records; a new MyPC (the own FieldAddUser) starts it empty.</summary>
    public readonly Ms2.Ui.Skills.KeptCastRecords OwnKept = new();

    /// <summary>The own player's skill packets; false when the packet is not one of them.</summary>
    bool HandleOwnSkill(Ms2.Net.Wire.RawPacket p)
    {
        if (game.Is(p, Ms2.Net.Inbound.SkillUseFailed))
        {
            // OnSkillUseFailed @0x1417187b0 (scenestategame.cpp:3425): only with MyPC; mode 5 cancels the own skill state of the
            // uid, mode 6 the own state of the id; then the cooldown and the uses
            var f = Ms2.Net.Packets.SkillUseFailed.Read(p.Reader());
            if (selfObject < 0) return true;
            if (f.Mode == 5) OwnStateCancelled?.Invoke(f.SkillUid, 0x10);
            else if (f.Mode == 6) OwnStateCancelled?.Invoke(0, f.State);
            Cooltimes.Apply(f);
            GD.Print($"live: skill use failed, skill {f.SkillId} error {f.Error} mode {f.Mode}");
            SkillUseFailures++;
        }
        else if (game.Is(p, Ms2.Net.Inbound.SkillCooldown))
        {
            // OnSkillCooldown @0x14172f030 (scenestategame.cpp:7856), only with MyPC
            var c = Ms2.Net.Packets.SkillCooldown.Read(p.Reader());
            if (selfObject >= 0) Cooltimes.Apply(c, (uint)game.Session.ServerTick);
        }
        else if (game.Is(p, Ms2.Net.Inbound.SkillResetCooldown))
        {
            // OnSkillResetCooldown @0x14172f1c0 (scenestategame.cpp:4231): FUN_141765de0, only with MyPC
            if (selfObject >= 0) Cooltimes.ResetAll();
        }
        else if (game.Is(p, Ms2.Net.Inbound.SkillRechargeUses))
        {
            // CSceneStateGame::FUN_14173fc40 (scenestategame.cpp:8959): charges given back, only with MyPC; a malformed body is ignored
            if (selfObject >= 0 && Ms2.Net.Packets.RechargeRefund.TryReadRechargeUses(p.Body, out var back))
            {
                Cooltimes.GiveBack(back);
                if (LiveCheck) GD.Print($"live: skill {back.SkillId} gets {back.Count} charges back (floor {back.Floor})");
            }
        }
        else if (game.Is(p, Ms2.Net.Inbound.SkillCancel))
        {
            // OnSkillCancel @0x141718680 (scenestategame.cpp:3409): the actor's skill state of the uid is cancelled; the other
            // players' go through the field tracker, the own one here
            var c = Ms2.Net.Packets.SkillCancel.Read(p.Reader());
            if (c.ActorId == selfObject) OwnStateCancelled?.Invoke(c.CastUid, 0x10);
            return false;
        }
        else if (game.Is(p, Ms2.Net.Inbound.SkillUse))
        {
            // the other actors' casts go through the field tracker; the own one's record to the HUD as well
#if MS2_TESTHOOKS
            if (selfObject >= 0 && (OwnSkillUse != null || OtherSkillUseSeen != null))
#else
            if (selfObject >= 0 && OwnSkillUse != null)
#endif
            {
                var u = Ms2.Net.Packets.SkillUse.Read(p.Reader());
                if (u.ActorId == selfObject) OwnSkillUse?.Invoke(u);
#if MS2_TESTHOOKS
                else OtherSkillUseSeen?.Invoke(u);
#endif
            }
            return false;
        }
        else if (game.Is(p, Ms2.Net.Inbound.SkillSync))
        {
            // the other actors' syncs go through the field tracker, the own one to the HUD's cast
            var s = Ms2.Net.Packets.SkillSync.Read(p.Reader());
            if (selfObject >= 0 && s.ActorId == selfObject) OwnSkillSync?.Invoke(s);
            return false;
        }
        else if (game.Is(p, Ms2.Net.Inbound.StateSkill))
        {
            // OnStateSkill @0x141718b80 (scenestategame.cpp:3476-3496): type 6 calls the PC's current state's vfunc_33(true),
            // which only StateHit overrides (statehit.cpp:350, its m_bC8): another player's hit takes records again.
            // The own pc's m_bC8 is read only by CStateManager::FUN_1417dc4c0 (statemanager.cpp:624), which it reaches only
            // through an own UserSync (scenestategame.cpp:2490-2502) the server never sends, so for it the packet is logged only
            var st = Ms2.Net.Packets.StateSkill.Read(p.Reader(), game.Profile);
            if (st.Type != 6) return false;
            if (selfObject >= 0 && st.ActorId == selfObject)
            {
                if (LogPackets) GD.Print($"live: state skill 6, skill {st.SkillId} level {st.Level}");
            }
            else remote?.TakeRecordsAgain(st.ActorId);
            return false;
        }
        else return false;
        return true;
    }
}
