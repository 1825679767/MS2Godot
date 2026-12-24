using Ms2.Net.Packets;

namespace Ms2.Ui.Skills;

/// <summary>
/// AdditionalCli (client/ms2/additionalcli_1.cpp): one additional effect on a PC or an npc: the parts the buff strip reads and
/// its motion effects (<see cref="AdditionalBuffList.Effects"/>). The stance bar, shield bar and skill sets the client also
/// drives from it are not here.
/// </summary>
public sealed class AdditionalBuff
{
    /// <summary>m_nKey (the effect's object id) and m_nCasterId (SetOwnerInfo @0x14096c2a0).</summary>
    public int Key, CasterId;
    /// <summary>The owner header's object id.</summary>
    public int OwnerId;
    /// <summary>ApplyState @0x14096c2e0: the start and end server ticks, id, level, overlap count and enabled flag.</summary>
    public uint StartTick, EndTick, Id;
    public ushort Level;
    /// <summary>m_nOverlapCount. A sum input: a change bumps the list's <see cref="AdditionalBuffList.Changes"/>.</summary>
    public int OverlapCount { get => overlapCount; set { if (overlapCount != value) { overlapCount = value; list.Bump(); } } }
    /// <summary>m_bEnabled. A sum input: a change bumps the list's <see cref="AdditionalBuffList.Changes"/>.</summary>
    public byte Enabled { get => enabled; set { if (enabled != value) { enabled = value; list.Bump(); } } }
    int overlapCount;
    byte enabled;
    /// <summary>m_nShieldValue.</summary>
    public long Shield;
    /// <summary>m_nShieldMax: the add's value (FUN_14096be10 SetShieldMax, additionalcli_1.cpp:141); a modify keeps it.</summary>
    public long ShieldMax;
    /// <summary>m_b40: brought by the field entry's list (DecodeListPacket, additionalcli_2.cpp:730), not added by an OnBuff.</summary>
    public bool FromList;
    /// <summary>m_bSuspended: set by <see cref="AdditionalBuffList.UpdateEffects"/> while the owner rides a battle mount and the level
    /// does not allow it (AdditionalCli::Update, additionalcli_1.cpp:269-296). A sum input (bumps the list's changes).</summary>
    public bool Suspended { get => suspended; set { if (suspended != value) { suspended = value; list.Bump(); } } }
    bool suspended;
    /// <summary>Disabled by <see cref="AdditionalBuffList.UpdateEffects"/>'s FUN_14096db40 step since the list's last sum: that
    /// step does not set m_bDirty (additionalcli_1.cpp:674-698), so the client's sums (FUN_140972a00) keep the effect until the
    /// next change sums again (<see cref="AdditionalBuffList.SumIfDirty"/> clears it). A sum input (bumps the list's changes).</summary>
    public bool HeldInSums { get => heldInSums; set { if (heldInSums != value) { heldInSums = value; list.Bump(); } } }
    bool heldInSums;
    /// <summary>The effect counts in FUN_140972a00's sums (additionalcli_2.cpp:1058-1110): enabled (or <see cref="HeldInSums"/>)
    /// and not suspended.</summary>
    public bool Summed => (Enabled != 0 || HeldInSums) && !Suspended;
    /// <summary>m_spLevel (SkillDataTableCli::FUN_140aafef0 of the id and level). A sum input (bumps the list's changes).</summary>
    public AdditionalLevelData LevelData { get => levelData; set { if (levelData != value) { levelData = value; list.Bump(); } } }
    AdditionalLevelData levelData;
    /// <summary>m_nKeepEffect: the kept keep effect's id, 0 for none.</summary>
    public int KeepEffect { get; internal set; }
    AdditionalBuffList list;

    internal AdditionalBuff(AdditionalBuffList list) => this.list = list;

    /// <summary>AdditionalCli::CloneFrom (additionalcli_1.cpp:103-115) without its RestartKeepEffect: a copy of every field on
    /// <paramref name="to"/> for the owner <paramref name="ownerId"/>, the caster moved to it when the source's owner cast it, no
    /// keep effect yet.</summary>
    internal AdditionalBuff CloneFor(AdditionalBuffList to, int ownerId)
    {
        var c = (AdditionalBuff)MemberwiseClone();
        c.list = to;
        if (OwnerId == CasterId) c.CasterId = ownerId;
        c.OwnerId = ownerId;
        c.KeepEffect = 0;
        return c;
    }

    /// <summary>IsValid (:313): an owner and a level.</summary>
    public bool IsValid => LevelData != null;

    /// <summary>Optional remaining-tick source (e.g. client-tracked invincible expiry); null uses EndTick - ServerTick.</summary>
    public Func<uint> RemainOverride;
    /// <summary>Optional duration override in ms matching <see cref="RemainOverride"/>; 0 uses EndTick - StartTick.</summary>
    public uint DurationOverride;
    /// <summary>When true, BuffEffect shows the countdown immediately on frame 0 without the 500 ms appear delay.</summary>
    public bool ImmediateTimer;

    /// <summary>
    /// GetRemainTicks @0x14096d2e0 (additionalcli_1.cpp:523): 0 without an end tick or past it, else the ticks left. The
    /// original tests <c>m_nEndTick &lt; GetServerTick()</c> on the raw unsigned ticks, so a buff whose end tick wrapped past
    /// 2^32 (cast within its duration of the server tick's wrap, every 49.7 days of server uptime) reads 0 left from its start.
    /// Ours compares the signed elapsed time instead, a deliberate deviation from the original (a bug there).
    /// </summary>
    public uint RemainTicks
    {
        get
        {
            if (RemainOverride != null) return RemainOverride();
            if (EndTick == 0) return 0;
            uint now = list.ServerTick();
            return unchecked((int)(EndTick - now)) <= 0 ? 0 : EndTick - now;
        }
    }

    /// <summary>FUN_14096d330: the end tick minus the start tick.</summary>
    public uint Duration => DurationOverride != 0 ? DurationOverride : EndTick - StartTick;

    /// <summary>GetSortOrder @0x14096d350: 0 without a level; +20 with a UI priority, else +10 for keep condition 99; then +2
    /// when the owner cast it, else +1 when the local player did.</summary>
    public int SortOrder
    {
        get
        {
            if (LevelData == null) return 0;
            int order = 0;
            if (LevelData.Priority != 0) order += 20;
            else if (LevelData.IsKeepCondition99) order += 10;
            if (CasterId == OwnerId) order += 2;
            else if (list.IsUpperTargetId(CasterId)) order += 1;
            return order;
        }
    }

    /// <summary>IsActive @0x14096d7a0: not suspended, and for keep condition 99 the enabled flag.</summary>
    public bool IsActive => !Suspended && (!LevelData.IsKeepCondition99 || Enabled != 0);

    /// <summary>FUN_14096d6b0 (additionalcli_1.cpp:598): the keep effect is the own cast's to play: a level, not a hidden
    /// disabled keep condition 99, cast by the owner, with a keep effect, and neither a cool down time nor a duration.
    /// Callers: ClonePC::vfunc_151 (clonepc.cpp:639, <see cref="AdditionalBuffList.CloneKeepEffects"/>) and UIMyInfoDialog
    /// FUN_141a5a640 (uimyinfodialog.cpp:679, <see cref="Hud.MyInfoController.OnBuffChanged"/>).</summary>
    public bool IsOwnContinuousKeepEffect =>
        LevelData != null
        && !(Enabled == 0 && LevelData.IsKeepCondition99)
        && OwnerId == CasterId
        && !string.IsNullOrEmpty(LevelData.KeepEffect)
        && !(LevelData.CoolDownTime > 0f || LevelData.DurationTick > 0);

    internal void ApplyState(BuffState s)
    {
        StartTick = s.StartTick;
        EndTick = s.EndTick;
        Id = s.Id;
        Level = s.Level;
        OverlapCount = s.OverlapCount;
        Enabled = s.Enabled;
    }
}

/// <summary>The panel the local player's buffs show on: UIMainPlayerInfo's AddBuffEffect, UpdateBuffEffect, RemoveBuffEffect and
/// FUN_1419f37f0 (the quick slot refresh).</summary>
public interface IBuffStrip
{
    void AddBuffEffect(AdditionalBuff buff);
    void UpdateBuffEffect(AdditionalBuff buff);
    void RemoveBuffEffect(int key);
    void QueueSlotRefresh(int flags);
}

/// <summary>UIUpperHpBar (20029) as another owner's list feeds it: AddBuff, UpdateBuff, RemoveBuff(owner, key)
/// (uiupperhpbar.cpp:363-365).</summary>
public interface IUpperBuffPanel
{
    void AddBuff(AdditionalBuff buff);
    void UpdateBuff(AdditionalBuff buff);
    void RemoveBuff(int ownerId, int key);
    /// <summary>GetCurrentEntity()'s id (m_current's m_id): the actor the bar last set; 0 without one.</summary>
    int CurrentId { get; }
}

/// <summary>UILapenshardShieldBar (0x4f73, uilapenshardsystemdialog.cpp:903-1065, :2229-2260) as the lists and the target bar
/// drive it.</summary>
public interface ILapenshardShieldBar
{
    /// <summary>FUN_141986d30: the movie is loaded.</summary>
    bool IsLoaded { get; }
    /// <summary>GetBuff (@0x140c5f990): m_spBuff.</summary>
    AdditionalBuff Buff { get; }
    /// <summary>SetBuff (@0x140c5f8f0).</summary>
    void SetBuff(AdditionalBuff buff);
    /// <summary>vfunc_3 (@0x140c5f5b0): unloaded, the buff dropped.</summary>
    void Hide();
    /// <summary>PlayEnd (@0x140c5faf0).</summary>
    void PlayEnd();
}

/// <summary>UINpcDuelHPBarDialog (20322) as an npc's list feeds it: AddBuffEffect, UpdateBuffEffect, RemoveBuffEffect(key)
/// (uinpcduelhpbardialog.cpp:166-197).</summary>
public interface IDuelBuffPanel
{
    void AddBuffEffect(AdditionalBuff buff);
    void UpdateBuffEffect(AdditionalBuff buff);
    void RemoveBuffEffect(int key);
}

/// <summary>UIStanceBar (0x4f9a, unit_140ba2180_uistancesbar.cpp) as the own effects drive it (additionalcli_1.cpp:245-257,
/// :299-310, :472-497).</summary>
public interface IStanceBar
{
    /// <summary>StartStance @0x140ba2390 with Unk_AcStanceInfo: <paramref name="remain"/> the ticks left (m_b, at most the
    /// duration), <paramref name="duration"/> the level's durationTick (m_a).</summary>
    void StartStance(uint remain, uint duration);
    /// <summary>StopStance @0x140ba2400.</summary>
    void StopStance();
    /// <summary>UpdateTime @0x140ba2420: the ticks left.</summary>
    void UpdateTime(uint remain);
    /// <summary>UpdateStep @0x140ba2490: the stance level's step.</summary>
    void UpdateStep(int step);
}

/// <summary>The owner's shield bar (PCBase vfunc_81, UIShieldBar::Entity, uishieldbar.cpp).</summary>
public interface IShieldBar
{
    /// <summary>FUN_140e85f10: the value pair, held and started.</summary>
    void Set(long cur, long max);
    /// <summary>FUN_140e85ed0: m_b0, the shield shown.</summary>
    void SetShown(bool shown);
    /// <summary>FUN_140e85fc0: the value pair; an active bar stops at 0.</summary>
    void Change(long cur, long max);
    /// <summary>vfunc_3: stopped.</summary>
    void Stop();
}

/// <summary>The owner's buff balloon (PCBase vfunc_84, UIBuffBalloon::Entity): FUN_14128ecf0 shows an effect's icon over the
/// owner's head, FUN_14128edb0 hides it when the key is the shown one.</summary>
public interface IBuffBalloon
{
    void Show(int key, string image, uint time);
    void Hide(int key);
}

/// <summary>
/// The body an AdditionalCliList owner shows (the GameObject / PC calls AdditionalCliList::FUN_140972770 and ComputeAlphaBlending
/// make on m_pOwner): the buff body alpha, the shadow and hide reason 3 of a fully faded owner.
/// </summary>
public interface IBuffBody
{
    /// <summary>The owner is a PC (efd::DynamicCast&lt;PC&gt;, additionalcli_2.cpp:497).</summary>
    bool IsPc { get; }
    /// <summary>The owner is the local player (pPC == WorldService::GetLocalPlayer, :499).</summary>
    bool IsLocalPlayer { get; }
    /// <summary>GameObject::IsDead of the owner (FUN_140972770, :1023).</summary>
    bool IsDead { get; }
    /// <summary>A PC other than the local player that is hostile to it (PC::vfunc_122 of the local player) or whose PvP info has
    /// points (CPvPInfo::HasPoint): a hidden one is faded out entirely for the local player (:501-506).</summary>
    bool HiddenFromLocal { get; }
    /// <summary>vfunc_31 (:512, :514): the owner's shadow, off when the alpha is 0.</summary>
    void SetShadow(bool on);
    /// <summary>The list's IsHidden changed (FUN_141674bc0): UIHudEntity::Entity::vfunc_8 (uihudentity.cpp:200-210) takes the
    /// owner's name tag away while it holds, whatever the body alpha.</summary>
    void SetListHidden(bool hidden);
    /// <summary>AddHideReason(3) / RemoveHideReason(3) (FUN_140972770, :1032, :1037).</summary>
    void SetHideReason3(bool on);
    /// <summary>vfunc_42(alpha, true): the node alpha of the owner's body (<c>NodeFade.Set(root, alpha, true)</c>).</summary>
    void SetAlpha(float alpha);
    /// <summary>CEffectService::RemoveTracked(owner) @0x1411a6f00 (effectservice.cpp:1688-1701): the owner's running alpha
    /// animation (StartAlphaAnimation's AddTracked, alphaanimation.cpp:290-292) is dropped, so it stops where it is
    /// (~CAlphaAnimation, :326-338) and no longer drives the body's alpha; GameObject::vfunc_39 is empty. None by default.</summary>
    void RemoveTracked() { }
    /// <summary>PCBase::IsBattleRiding (pcbase.cpp:3182-3187): the owner's ridee is a battle mount; false for an owner that cannot ride.</summary>
    bool IsBattleRiding => false;
    /// <summary>PCBase::vfunc_52 (pcbase.cpp:1064-1081): the list's scale multiplier is the actor's m_fScaleA8, and the actor's
    /// scale eases to it over <paramref name="dt"/> (<see cref="BuffScale.Ease"/>); the Run_ rate (vfunc_97) follows the target.</summary>
    void SetScale(float multiplier, float dt);
    /// <summary>CostumeManager::FUN_140b1d360 (@0x140b1d360, costumemanager.cpp:46): wears Table/CostumeSet.xml row
    /// <paramref name="costumeSetId"/> on layer 4 (AdditionalCliList::Add, additionalcli_2.cpp:203-204). None by default.</summary>
    void ApplyCostumeSet(uint costumeSetId) { }
    /// <summary>CostumeManager::FUN_140b1d890 (@0x140b1d890, costumemanager.cpp:89): removes <paramref name="costumeSetId"/>
    /// from layer 4 (AdditionalCliList::Remove, additionalcli_2.cpp:253-254). None by default.</summary>
    void RemoveCostumeSet(uint costumeSetId) { }
    /// <summary>Clears any active costume set overlay when the buff list is cleared.</summary>
    void ClearCostumeSet() { }
    /// <summary>PC::AddAdditionalTailEffect @0x141663ef0 (pc.cpp:2422-2437): the PC's tail of Table/tailEffect.xml row
    /// <paramref name="tailId"/> for effect <paramref name="additionalId"/> at <paramref name="overlapCount"/> links (nothing
    /// when the id has one). None by default (an owner that is not a PC).</summary>
    void AddTail(uint additionalId, int tailId, int overlapCount) { }
    /// <summary>PC::FUN_1416640d0 (:2440-2446): the effect's tail takes the new overlap count.</summary>
    void SetTailCount(uint additionalId, int overlapCount) { }
    /// <summary>PC::RemoveAdditionalTailEffect @0x141664160 (:2449-2458): the effect's tail cleared and dropped.</summary>
    void RemoveTail(uint additionalId) { }
    /// <summary>~PC (pc.cpp:785-789): every additional tail cleared and dropped.</summary>
    void ClearTails() { }
}

/// <summary>The actor scale easing of PCBase::vfunc_52 (pcbase.cpp:1064-1081).</summary>
public static class BuffScale
{
    /// <summary>The ratio's change per second (fStep = 3 * fTime).</summary>
    public const float PerSecond = 3f;

    /// <summary>One frame's step of the actor's scale ratio (GetScale / GetScaleAC) toward <paramref name="target"/>
    /// (m_fScaleA8): a step of 3 * dt, never past the target.</summary>
    public static float Ease(float current, float target, float dt)
    {
        if (current == target) return current;
        float step = PerSecond * dt;
        return target < current ? Math.Max(current - step, target) : Math.Min(current + step, target);
    }
}

/// <summary>
/// What an AdditionalCli's effects go through: CEffectService with a query whose actor is the owner (SetActor), whose object
/// kind is the caster's (WorldService::FUN_141bd19d0) and whose lookup id is the caster's (SetLookupId).
/// </summary>
public interface IBuffMotionEffects
{
    /// <summary>FUN_1411a49c0 with m_b30 set (kept, not culled by sight): the kept effect's id, 0 when it did not spawn.</summary>
    int Keep(string effect, int ownerId, int casterId);
    /// <summary>InsertEffect: played once on the owner, kept by nothing.</summary>
    void Insert(string effect, int ownerId, int casterId);
    /// <summary>FUN_1411a6060: a kept effect stopped at once.</summary>
    void Stop(int id);
    /// <summary>FUN_141b6efc0 of the owner's entity: the owner has a scene node.</summary>
    bool OwnerShown(int ownerId);
    /// <summary>The object's GameObject::vfunc_25 (m_unk_40): true for a PC the "optimalHide" game option hides. FUN_14125ef90
    /// (gameoptionstruct.cpp:2360-2380) gives COptimizer the option's flags (1, |2 showParty, |4 showGuild, |8 showCustom; 0 with
    /// the option off), ApplyFlagsToPlayer (optimizer.cpp:795-836) passes them to every other PC, its ridee, world object and
    /// fishing guide (never the own PC), and PC::vfunc_24 (pc.cpp:2708-2735) sets 1 unless the flags are 0, the optimizer is on and
    /// not suppressed, or the PC is a shown party or guild member; every other object keeps 0 (GameObject::vfunc_24 does nothing).
    /// False here, as the client is with the option off; the field's service reads its <see cref="Hud.PlayerOptimizer"/>.</summary>
    bool OptimalHidden(int objectId) => false;
    /// <summary><see cref="Keep(string,int,int)"/> for a target whose m_b31 (the level's IgnoreOptimalHideStartEffect) is
    /// <paramref name="ownerHidden"/> false while the optimizer hides the owner: <paramref name="ownerHidden"/> true means
    /// NoticeMessage::CanShow is true and CEffectParam::vfunc_7 refuses each part without ignoreOptimize
    /// (<c>EffectOwner.OptimalHidden</c>).</summary>
    int Keep(string effect, int ownerId, int casterId, bool ownerHidden) => Keep(effect, ownerId, casterId);
    /// <summary><see cref="Insert(string,int,int)"/> with the same <paramref name="ownerHidden"/> test.</summary>
    void Insert(string effect, int ownerId, int casterId, bool ownerHidden) => Insert(effect, ownerId, casterId);
    /// <summary><see cref="Keep(string,int,int,bool)"/> tagged with whether the buff is a friendly heal/support buff.</summary>
    int Keep(string effect, int ownerId, int casterId, bool ownerHidden, bool support) => Keep(effect, ownerId, casterId, ownerHidden);
    /// <summary><see cref="Insert(string,int,int,bool)"/> tagged with whether the buff is a friendly heal/support buff.</summary>
    void Insert(string effect, int ownerId, int casterId, bool ownerHidden, bool support) => Insert(effect, ownerId, casterId, ownerHidden);
}

/// <summary>
/// A PC's or an npc's AdditionalCliList (additionalcli_2.cpp) as OnBuff (scenestategame.cpp:7591) and the FieldAddUser /
/// FieldAddNpc lists fill it. Ported: the buff strip parts and the motion effects (<see cref="Effects"/>, run each frame by
/// <see cref="UpdateEffects"/>); the costume sets, tail effects, skill sets, guild buffs and the shield bar are not.
/// STILL-OPEN in the effects: a portrait PC's list (IsPortraitOwner) is never made here; AdditionalCli::Update's battle riding
/// suspension is ported (m_bSuspended, <see cref="IBuffBody.IsBattleRiding"/>); FUN_14096db40's immediateActiveRequireSkill disable is ported (<see cref="CurrentSkillId"/>); the optimal hide
/// (<see cref="IBuffMotionEffects.OptimalHidden"/>: PlayStartEffect and PlayInvokeEffect skip a hidden caster, every effect is
/// refused its parts without ignoreOptimize for a hidden owner unless the level's IgnoreOptimalHideStartEffect is set) is wired
/// through the service; the hidden state is the "optimalHide" game option's, which the port does not apply yet, so nothing is
/// skipped in the game (the client's state with the option off).
/// Kept as the client has them: a keep effect that never spawns (its xml missing, every part refused, the owner not shown) is
/// tried again each frame, an overlap keep's start row inserted again with each try (AdditionalCli::Update,
/// additionalcli_1.cpp:269); a keep is not culled by the view (m_b30), so a far owner is not such a case. A Modify of a key not
/// held makes an effect that is never listed (DecodeModifyPacket @0x14096f820): a keep its overlap count change spawns is
/// stopped by nothing, as in the client.
/// </summary>
public sealed class AdditionalBuffList
{
    /// <summary>m_map, a CAtlMap by key. STILL-OPEN: ClearAll walks the CAtlMap's hash order; here it is the add order.
    /// Every change of its entries bumps <see cref="Changes"/> (Add, Remove, ClearAll).</summary>
    readonly Dictionary<int, AdditionalBuff> map = new();

    /// <summary>
    /// A change counter for readers that keep a result of the sums (<see cref="SpecialAbility"/>,
    /// <see cref="SpecialAbilities"/>): it moves whenever an effect joins or leaves the map, or an effect's
    /// <see cref="AdditionalBuff.Enabled"/>, <see cref="AdditionalBuff.HeldInSums"/>, <see cref="AdditionalBuff.Suspended"/>,
    /// <see cref="AdditionalBuff.OverlapCount"/> or <see cref="AdditionalBuff.LevelData"/> changes (their setters bump it). Not
    /// a client field: the client sums on m_bDirty, but the local flips in <see cref="UpdateEffects"/> do not set it and these
    /// sums are read live (see <see cref="SumIfDirty"/>). An unchanged counter means every sum reads the same.
    /// </summary>
    public int Changes { get; private set; }

    internal void Bump() => Changes = unchecked(Changes + 1);
    readonly Func<uint, ushort, AdditionalLevelData> levelOf;

    /// <summary>GetServerTick.</summary>
    public Func<uint> ServerTick = () => 0;
    /// <summary>g_upperTargetId: the first i32 of ServerEnter (CSceneStateGame::OnServerEnter, scenestategame.cpp:2071).</summary>
    public int UpperTargetId;
    /// <summary>FindMainPlayerInfo(20063); null = no panel.</summary>
    public IBuffStrip Strip;
    /// <summary>The effect service the effects play through; null = none are played.</summary>
    public IBuffMotionEffects Effects;

    /// <summary>The own PC's list only: the removes the list takes before the field queue reaches them. A remove's stop
    /// effects wait for its queued event (<see cref="QueuedBuffRemovals.HoldStop"/>), as the client runs OnBuff in packet order
    /// after the damage records read ahead of it. Null = the stop effects play at once.</summary>
    public QueuedBuffRemovals QueuedRemovals;
    /// <summary>m_pOwner->vfunc_84(): the owner's buff balloon, null for none (no balloon movie, or a PC not yet added).</summary>
    public Func<IBuffBalloon> Balloon;
    /// <summary>Unk_AcFindUI(20029): the target bar, null when none is loaded.</summary>
    public Func<IUpperBuffPanel> UpperBar;
    /// <summary>Unk_AcFindUI(20322): the npc duel bar, null when none is loaded.</summary>
    public Func<IDuelBuffPanel> DuelBar;
    /// <summary>The owner is a CNpc (efd::DynamicCast&lt;CNpc&gt;), and CNpc::IsBoss (npcdata.cpp:819: not friendly, class 3 or more).</summary>
    public bool OwnerIsNpc, OwnerIsBoss;
    /// <summary>
    /// FUN_140973680's PC part (additionalcli_2.cpp:1196-1204) for another player: the field's PK mode, map type 3, or the PC's
    /// PvP info has points (the remote layer's lists ask the field data and the PC's CPvPInfo). Null = none of them holds.
    /// </summary>
    public Func<bool> OwnerPcOnTargetBar;
    /// <summary>m_pOwner->vfunc_81(): the owner's shield bar, null for none (an npc, an option off, a PC not in the party).</summary>
    public Func<IShieldBar> ShieldBar;
    /// <summary>m_pOwner->IsDead(): PCBase::UpdateShieldBar does nothing for a dead owner.</summary>
    public Func<bool> OwnerDead;
    /// <summary>Unk_AcFindUI(0x4f73): the lapenshard shield bar, null when there is none.</summary>
    public Func<ILapenshardShieldBar> LapenshardBar;
    /// <summary>Unk_AcFindUI(20378): the stance bar, null when none is loaded. Every list of the field has it: the add's start is
    /// the own list's (IsOwnerMyPC), the modify and stop hooks run on any list for an effect the own PC cast (bMe).</summary>
    public Func<IStanceBar> StanceBar;
    /// <summary>The own PC's skill system for the effects' skillSetID (AdditionalCliList::Add / Remove ask GetOwnerMyPC,
    /// additionalcli_2.cpp:208-216, :258-264); null on every other list.</summary>
    public BuffSkillSets SkillSets;
    /// <summary>g_upperTargetId as the stance hooks read it (bMe, additionalcli_1.cpp:174-181, :302-309); null reads
    /// <see cref="UpperTargetId"/>. The field's other lists keep UpperTargetId 0 (their icon rules read it), so they hand the
    /// session's id here.</summary>
    public Func<int> StanceUpperTargetId;
    /// <summary>TSingleton&lt;StanceTable&gt;: AdditionalData's m_b48 (HasStance) and m_b49 (HasHitCountStance) and the hit count rows.</summary>
    public StanceTable Stances = StanceTable.Empty;
    /// <summary>GetShield (@0x140972690): m_spShield, the last added effect whose shield has a uiType; cleared when it goes.</summary>
    public AdditionalBuff ShieldBuff { get; private set; }

    /// <summary>AdditionalCliList::GetTotalShieldValue (@0x1409708a0, additionalcli_2.cpp:521-534): the shield values of the
    /// enabled effects with a shield.</summary>
    public long TotalShieldValue()
    {
        long sum = 0;
        foreach (var b in map.Values)
            if (b.Shield != 0 && b.Enabled != 0) sum += b.Shield;
        return sum;
    }

    /// <param name="levelOf">SkillDataTableCli::FUN_140aafef0: the effect level, null when unknown.</param>
    public AdditionalBuffList(Func<uint, ushort, AdditionalLevelData> levelOf) => this.levelOf = levelOf;

    public IReadOnlyCollection<AdditionalBuff> Buffs => map.Values;

    /// <summary>FUN_14096fc80 @0x14096fc80 (additionalcli_2.cpp:336): the entry of the key (the effect's object id), null for none.</summary>
    public AdditionalBuff Find(int key) => map.GetValueOrDefault(key);

    /// <summary>
    /// FUN_140970020 @0x140970020 (additionalcli_2.cpp:383) through FUN_14096fe60 with bAll clear: an enabled effect of the id,
    /// at the level unless it is 0, whose overlap count passes <see cref="CompareOverlapCount"/> unless the count is 0.
    /// </summary>
    public bool Has(uint id, ushort level, uint count, int compare)
    {
        foreach (var b in map.Values)
        {
            if (b.Enabled == 0 || b.Id != id) continue;
            if (level != 0 && b.Level != level) continue;
            if (count != 0 && !CompareOverlapCount(compare, count, (uint)b.OverlapCount)) continue;
            return true;
        }
        return false;
    }

    /// <summary>FUN_14096fe60 with bAll set (guildmanager.cpp:807): a record of the id counts enabled or not, at the level unless it
    /// is 0; the overlap count is not asked.</summary>
    public bool HasAny(uint id, ushort level) => FindAny(id, level) != null;

    /// <summary>FUN_14096fe60 @0x14096fe60 (additionalcli_2.cpp:361) with bAll set and no overlap count (guildmanager.cpp:809,
    /// uiguilddialog.cpp:2334, :2618): the first record of the id, enabled or not, at the level unless it is 0; null for none.
    /// The client walks its CAtlMap's hash order, here the add order (the STILL-OPEN of <see cref="map"/>).</summary>
    public AdditionalBuff FindAny(uint id, ushort level)
    {
        foreach (var b in map.Values)
            if (b.Id == id && (level == 0 || b.Level == level)) return b;
        return null;
    }

    /// <summary>AdditionalCliList::HasEnabledWithId @0x140971260 (additionalcli_2.cpp:758): an enabled effect of the id (the
    /// client asks its level data's id, the id the level was found by), at any level and overlap count.</summary>
    public bool HasEnabledWithId(uint id)
    {
        foreach (var b in map.Values)
            if (b.Enabled != 0 && b.Id == id) return true;
        return false;
    }

    /// <summary>AdditionalCliList::HasEnabledWithIdAndCaster @0x140971300 (additionalcli_2.cpp:771): <see cref="HasEnabledWithId"/>
    /// whose caster (m_nCasterId) is the given object.</summary>
    public bool HasEnabledWithIdAndCaster(uint id, int caster)
    {
        foreach (var b in map.Values)
            if (b.Enabled != 0 && b.Id == id && b.CasterId == caster) return true;
        return false;
    }

    /// <summary>AdditionalCliList::HasEnabledInGroup @0x1409702d0 (additionalcli_2.cpp:1056): an enabled effect whose level data
    /// has the group (&lt;Basic group&gt;).</summary>
    public bool HasEnabledInGroup(int group)
    {
        foreach (var b in map.Values)
            if (b.Enabled != 0 && b.LevelData != null && b.LevelData.Group == group) return true;
        return false;
    }

    /// <summary>AdditionalCliList::HasEnabledWithEventBuffType (additionalcli_2.cpp:407): an enabled effect whose level data has
    /// the event buff type.</summary>
    public bool HasEnabledWithEventBuffType(int type)
    {
        foreach (var b in map.Values)
            if (b.Enabled != 0 && b.LevelData != null && b.LevelData.EventBuffType == (uint)type) return true;
        return false;
    }

    /// <summary>AdditionalCliList::GetOverlapCount (additionalcli_2.cpp:669): the overlap count of the first effect of the id, at the
    /// level unless it is 0, enabled or not; 0 when none.</summary>
    public int OverlapCountOf(uint id, ushort level)
    {
        foreach (var b in map.Values)
            if (b.Id == id && (level == 0 || b.Level == level)) return b.OverlapCount;
        return 0;
    }

    /// <summary>
    /// The overlap test @0x140975ed0 (additionalcli_2.cpp:142), the SkillCompareSign of the count against the effect's overlap:
    /// 1 equal, 2 count above it, 3 count at or above, 4 count below, 5 count at or below; any other sign fails.
    /// </summary>
    public static bool CompareOverlapCount(int compare, uint count, uint overlap) => compare switch
    {
        1 => count == overlap,
        2 => count > overlap,
        3 => count >= overlap,
        4 => count < overlap,
        5 => count <= overlap,
        _ => false,
    };

    /// <summary>
    /// AdditionalCustomCli's ctor @0x14096dcb0 (additionalcli_1.cpp:701): an effect the client makes itself, not held in the
    /// list (UIMainPlayerInfo::AddCustomBuffEffect hands it to the strip). The key; the caster (and owner) is the local
    /// player; the start is the server tick now and the end <paramref name="endTick"/>; the level is the id's level 1, and with
    /// one the overlap count is <paramref name="count"/> capped at its maxBuffCount. The id and level stay 0 and the effect
    /// enabled (the base ctor, :90).
    /// </summary>
    public AdditionalBuff Custom(int key, uint id, uint endTick, uint count, int ownerObjectId)
    {
        var b = new AdditionalBuff(this)
        {
            Key = key, CasterId = ownerObjectId, OwnerId = ownerObjectId, StartTick = ServerTick(), EndTick = endTick,
            OverlapCount = (int)count, Enabled = 1, LevelData = levelOf(id, 1),
        };
        if (b.LevelData != null) b.OverlapCount = (int)Math.Min(b.LevelData.MaxBuffCount, count);
        return b;
    }

    /// <summary>IsUpperTargetId @0x140930110 (unit_14092f420_accountsessionstate.cpp:523): <c>g_upperTargetId == nValue</c>.</summary>
    public bool IsUpperTargetId(int objectId) => UpperTargetId == objectId;

    /// <summary>bMe of the stance hooks: IsUpperTargetId with <see cref="StanceUpperTargetId"/> when the list has one.</summary>
    bool IsStanceCasterMe(int casterId) => (StanceUpperTargetId?.Invoke() ?? UpperTargetId) == casterId;

    /// <summary>
    /// IsPvpOnOff @additionalcli_2.cpp:563, m_bPvpOnOff as AdditionalCliList::FUN_140972a00 (:1059-1082) sums it: set when an
    /// effect is enabled (m_bEnabled, the state's flag), not suspended and its level has pvpOnOff. The client sums on the
    /// list's Update only when m_bDirty is set (additionalcli_2.cpp:450); this reads the held effects at the call. That gives
    /// the same set only while every change goes through SetDirty. FUN_14096db40 (additionalcli_1.cpp:687, :694) does not set
    /// it: its disabled effect stays in the sums until the next one (<see cref="AdditionalBuff.HeldInSums"/>). The
    /// battle-riding suspension (additionalcli_1.cpp:276-285) does not set it either, so the client's cached sums (this one,
    /// <see cref="ForceApplyTarget"/>, <see cref="IsHidden"/>) would keep a suspended effect until the next buff packet. That
    /// stale sum is a client quirk, not a rule: this drops the effect at once (the retail-deviation rule for a bug).
    /// </summary>
    public bool IsPvpOnOff
    {
        get
        {
            foreach (var b in map.Values)
                if (b.Summed && b.LevelData.PvpOnOff) return true;
            return false;
        }
    }

    /// <summary>IsDisableRevivalHere @0x140970ad0 (additionalcli_2.cpp:581), m_bDisableRevivalHere as FUN_140972a00 (:1100)
    /// sums it, like <see cref="IsPvpOnOff"/>: an enabled, unsuspended effect whose level has disableRevivalHere.</summary>
    public bool IsDisableRevivalHere
    {
        get
        {
            foreach (var b in map.Values)
                if (b.Summed && b.LevelData.DisableRevivalHere) return true;
            return false;
        }
    }

    /// <summary>The list is the own player's (AdditionalCliList::GetOwnerMyPC is set): only then the special effects run
    /// (<see cref="ReduceSkillGroupCooltime"/>).</summary>
    public bool OwnerIsMyPc;
    /// <summary>CGuildManager::FUN_1413bce40(id, level): an effect added to the own player (Add) or set by a modify with the state
    /// flag (Modify); the guild's pending skill uses (mode 0x5b) wait for it.</summary>
    public event Action<int, int> OwnEffectAdded;
    /// <summary>FUN_140768090 @0x140768090 (questmasktable.cpp:485): the roll in [0, 1) a special effect's probability is
    /// tested against.</summary>
    public Func<float> Roll = Random.Shared.NextSingle;

    /// <summary>
    /// The cooldown group reduce of FUN_1417664e0 (skillslot.cpp:2279-2284): a CSEReduceSkillGroupCooltimeCtx of
    /// <paramref name="groupId"/> through AdditionalCliList::FUN_140972380 @0x140972380 (additionalcli_2.cpp:956). Only on the own
    /// player's list; each enabled effect (FUN_14096d050: a level, enabled or ticks left; suspension is not tested) whose level's
    /// special effect is kind 4 and whose probability is not under the roll runs CSEReduceSkillGroupCooltime::vfunc_1
    /// @0x1408275a0 (specialeffectfunctionmanager.cpp:26): a matching "groupID" adds its "reduceRate".
    /// </summary>
    public float ReduceSkillGroupCooltime(uint groupId)
    {
        if (!OwnerIsMyPc) return 0f;
        float rate = 0f;
        foreach (var b in map.Values)
        {
            var lv = b.LevelData;
            if (b.Enabled == 0 || lv == null || lv.SpecialEffectType != 4) continue;
            if (lv.SpecialEffectProbability < Roll()) continue;
            if ((uint)lv.ValueInt("groupID") != groupId) continue;
            rate += lv.ValueFloat("reduceRate");
        }
        return rate;
    }

    /// <summary>std::numeric_limits&lt;float&gt;::epsilon() of InvokeEffectOption::HasAmount (@0x140267120,
    /// unit_140267090_gaugestate.cpp:60), FLT_EPSILON; C#'s float.Epsilon is the smallest subnormal instead.</summary>
    const float FltEpsilon = 1.1920929e-7f;

    /// <summary>
    /// The skill stat option <paramref name="type"/> of <paramref name="skillId"/> (in skill group <paramref name="skillGroupId"/>)
    /// as CEquipment::FUN_1411e1250 / FUN_1411e13e0 (equipment.cpp:751, :770) read it from the stats
    /// AdditionalCliList::CollectInvokeEffectStats @0x140971720 (additionalcli_2.cpp:851) builds: each enabled effect with a
    /// level (FUN_14096d050) and an invoke effect (FUN_140192ac0) adds, for each listed type that is a skill option
    /// (FUN_14081d8a0: 0x3e9-0x3ec, and <see cref="AdditionalTable.TargetCountOption"/> of the GMS2 rows), its value and rate times the overlap count, when its skillID is the skill or, without one
    /// and without an effectID, its skillGroupID is the skill's group. The first adds set the option; later ones add only
    /// when their count is over 0 or their rate over epsilon (InvokeEffectOption::Accumulate @0x140267220). Returns the count
    /// (GetCount) and the rate (GetAmount) in <paramref name="amount"/>.
    /// STILL-OPEN: the client collects only when the equipment refreshes (CEquipment::FUN_1411e7320, equipment.cpp:3054), so
    /// its stats can lag the buffs; this reads the held effects at the call. The effect options (effectID / effectGroupID with
    /// the effects whose first level's &lt;Basic groupIDs&gt; is that group, SkillDataTableCli::GetAdditionalGroup,
    /// skilldatatablecli.cpp:333, :370-381; types of FUN_14081d8e0) go to CEquipment::m_effectStats, which only
    /// CDPSMeterSystem reads (type 5, a dot record's rate, dpsmetersystem.cpp:1145); that log is developer-only (only the
    /// GfxDebug.m2d DPS dialog starts it, uidpsdialog.cpp:146), so they have no reader here.
    /// </summary>
    public int SkillInvokeOption(int type, uint skillId, uint skillGroupId, out float amount)
    {
        amount = 0f;
        if (type < 0x3e9 || type > AdditionalTable.TargetCountOption) return 0;
        int count = 0;
        bool set = false;
        foreach (var b in map.Values)
        {
            var lv = b.LevelData;
            if (b.Enabled == 0 || lv == null || !lv.HasInvokeEffect) continue;
            bool hit = lv.InvokeSkillId != 0 ? lv.InvokeSkillId == skillId
                : lv.InvokeEffectId == 0 && lv.InvokeSkillGroupId != 0 && skillGroupId != 0 && lv.InvokeSkillGroupId == skillGroupId;
            if (!hit) continue;
            for (int i = 0; i < lv.InvokeTypes.Length; i++)
            {
                if (lv.InvokeTypes[i] != type) continue;
                int c = (i < lv.InvokeValues.Length ? lv.InvokeValues[i] : 0) * b.OverlapCount;
                float r = (i < lv.InvokeRates.Length ? lv.InvokeRates[i] : 0f) * b.OverlapCount;
                if (!set) { count = c; amount = r; set = true; }
                else if (c > 0 || r > FltEpsilon) { count += c; amount += r; }   // HasCount || HasAmount
            }
        }
        return count;
    }

    /// <summary>
    /// AdditionalCliList::OnPCBangEffectAdded / OnPCBangEffectRemoved (@0x140973f40, @0x140974090, additionalcli_2.cpp:1296-1325)
    /// and PC::FUN_141658fa0 (m_nFF9, pc.cpp:1830): returns the PC bang bonus bitmask from the active effect whose id matches
    /// <paramref name="pcBangEffectId"/> (SA type 1 sets <paramref name="expFlag"/>, SA type 2 sets <paramref name="mesoFlag"/>).
    /// Returns 0 when the effect is absent or disabled (automatically cleared on buff removal, field change, or session reset).
    /// </summary>
    public byte PcBangBonusFlags(uint pcBangEffectId, uint expFlag, uint mesoFlag)
    {
        foreach (var b in map.Values)
        {
            if (b.Id != pcBangEffectId || b.Enabled == 0) continue;
            var sa = b.LevelData?.SpecialAbilities;
            if (sa == null) return 0;
            byte flags = 0;
            if (sa.ContainsKey(1)) flags |= (byte)expFlag;
            if (sa.ContainsKey(2)) flags |= (byte)mesoFlag;
            return flags;
        }
        return 0;
    }

    /// <summary>
    /// GetSpecialAbility @0x140970c70 (additionalcli_2.cpp:844), m_status.m_mapSA[<paramref name="type"/>] as FUN_140972a00
    /// (:1058-1110) sums it: over the enabled, unsuspended effects with a level (FUN_14096d050), each level's
    /// <see cref="AdditionalLevelData.SpecialAbilities"/> value of the type times the overlap count.
    /// </summary>
    public int SpecialAbility(int type)
    {
        int sum = 0;
        foreach (var b in map.Values)
            if (b.Summed && b.LevelData?.SpecialAbilities is { } sa && sa.TryGetValue(type, out int v))
                sum += v * b.OverlapCount;
        return sum;
    }

    /// <summary>
    /// <see cref="SpecialAbility"/> of every type from <paramref name="first"/> to <paramref name="first"/> +
    /// <paramref name="sums"/>.Length - 1 in one walk over the held effects: the same sums, by type - first. No allocation.
    /// </summary>
    public void SpecialAbilities(int first, Span<int> sums)
    {
        sums.Clear();
        foreach (var b in map.Values)
        {
            if (!b.Summed || b.LevelData?.SpecialAbilities is not { } sa) continue;
            foreach (var (type, v) in sa)
                if ((uint)(type - first) < (uint)sums.Length) sums[type - first] += v * b.OverlapCount;
        }
    }

    /// <summary>
    /// GetSpRate @0x140970fd0 (additionalcli_2.cpp:715), m_consume.m_fSpRate as FUN_140972a00 (:1112) sums it: over the enabled,
    /// unsuspended effects with a level (FUN_14096d050), each level's &lt;Consume spRate&gt; times the overlap count. The skill SP
    /// cost (<see cref="SlotWorld.SpCostOf"/>) takes it.
    /// </summary>
    public float SpRate
    {
        get
        {
            float sum = 0f;
            foreach (var b in map.Values)
                if (b.Summed && b.LevelData is { } l) sum += l.ConsumeSpRate * (float)b.OverlapCount;
            return sum;
        }
    }

    /// <summary>
    /// GetSpConsumeChangeHpRate @0x140970fb0 (additionalcli_2.cpp:709), m_consume.m_fSpConsumeChangeHpRate as FUN_140972a00
    /// (:1113-1114) sums it, like <see cref="SpRate"/>. Its one reader is UIMainPlayerInfo::vfunc_oa0_3 (uimainplayerinfo.cpp:733):
    /// an HP change refreshes the slots only while it is not nearly 0.
    /// </summary>
    public float SpConsumeChangeHpRate
    {
        get
        {
            float sum = 0f;
            foreach (var b in map.Values)
                if (b.Summed && b.LevelData is { } l) sum += l.ConsumeSpChangeHpRate * (float)b.OverlapCount;
            return sum;
        }
    }

    /// <summary>
    /// IsInfinitySP @0x140970d70 (additionalcli_2.cpp:663), m_bInfinitySP as FUN_140972a00 (:1092-1093) sums it, like
    /// <see cref="IsPvpOnOff"/>: an enabled, unsuspended effect whose level has &lt;UI infinitySP&gt;. UpdateInfinitySP shows it on
    /// the own SP bar (<see cref="Hud.MainPlayerInfoController.UpdateInfinitySp"/>).
    /// </summary>
    public bool IsInfinitySp
    {
        get
        {
            foreach (var b in map.Values)
                if (b.Summed && b.LevelData.InfinitySp) return true;
            return false;
        }
    }

    /// <summary>
    /// GetInvincible @additionalcli_2.cpp:587, m_nInvincible as FUN_140972a00 (:1075) sums it: the last enabled, unsuspended
    /// effect (in the map's walk) whose level's invincible is not 0 gives it, else 0.
    /// STILL-OPEN: the client walks the CAtlMap's hash order; here it is the add order (they differ only with two such effects).
    /// </summary>
    public int Invincible
    {
        get
        {
            int kind = 0;
            foreach (var b in map.Values)
                if (b.Summed && b.LevelData.Invincible != 0) kind = b.LevelData.Invincible;
            return kind;
        }
    }

    /// <summary>
    /// m_motion.m_fFixedZRotation as FUN_140972a00 (additionalcli_2.cpp:1098-1099) sums it: the last enabled, unsuspended
    /// effect whose level's fixedZRotation is above 0 sets it; 0 for none. TryGetFixedZRotation @0x140970eb0
    /// (additionalcli_2.cpp:686-691) gives it only when it is not 0 (<see cref="SkillCast.Aim(CastRecord, System.Numerics.Vector3, float, System.Numerics.Vector3, CastRecord, bool, float)"/>).
    /// STILL-OPEN: the client walks the CAtlMap's hash order; here it is the add order (they differ only with two such effects).
    /// </summary>
    public float FixedZRotation
    {
        get
        {
            float z = 0f;
            foreach (var b in map.Values)
                if (b.Summed && b.LevelData is { FixedZRotation: > 0f } l) z = l.FixedZRotation;
            return z;
        }
    }

    /// <summary>
    /// PCBase::vfunc_21 (@0x14166bb60, pcbase.cpp:930-936) and Ridee::vfunc_21 (@0x1417053a0, ridee.cpp:575-584, the
    /// rider's list): every body rotation a PC (or its ridee) is given takes the list's fixed Z rotation in place of its own
    /// z when TryGetFixedZRotation has one (not 0).
    /// </summary>
    public float FixRotationZ(float z) => FixedZRotation is var f && f != 0f ? f : z;

    /// <summary>
    /// GetForceApplyTarget @0x140970b10 (additionalcli_2.cpp:593), m_nForceApplyTarget as FUN_140972a00 (:1096) sums it: the OR
    /// of the levels' forceApplyTarget over the enabled, unsuspended effects.
    /// </summary>
    public int ForceApplyTarget
    {
        get
        {
            int bits = 0;
            foreach (var b in map.Values)
                if (b.Summed) bits |= b.LevelData.ForceApplyTarget;
            return bits;
        }
    }

    /// <summary>
    /// AdditionalCliList::FUN_1409713b0 (additionalcli_2.cpp:786-833), each frame: the first enabled effect whose level has a
    /// &lt;Motion stun&gt;, its stun, the sub StateStun is entered with (<see cref="Ms2.Net.Replay.StunState.BuffSub"/>) and its stun
    /// animation; null when none. The owner's checks (alive, the current state's vfunc_17) are the caller's.
    /// STILL-OPEN: m_map is a CAtlMap walked in its hash order; here it is the add order.
    /// </summary>
    public (int Stun, int Sub, string Animation)? StunEntry(bool ownerIsPc)
    {
        foreach (var b in map.Values)
        {
            if (b.Enabled == 0 || b.LevelData.Stun == 0) continue;
            int stun = unchecked((int)b.LevelData.Stun);
            return (stun, Ms2.Net.Replay.StunState.BuffSub(stun, ownerIsPc, b.FromList), b.LevelData.StunAnimation);
        }
        return null;
    }

    // m_bDirty (SetDirty @0x1409725d0, additionalcli_2.cpp:985) and m_motion.m_nStun (FUN_1409709b0, :543)
    bool dirty;
    int stun;

    /// <summary>
    /// IsStunned @0x1409709d0 (additionalcli_2.cpp:549): the stun <see cref="LatchStun"/> keeps, which only the next sum of a
    /// changed list clears (<see cref="SumIfDirty"/>). The magic fill and the ray skip a stunned owner (magicdata.cpp:1230,
    /// :1764), and StateStun runs on while it is set.
    /// </summary>
    public bool IsStunned => stun != 0;

    /// <summary>
    /// AdditionalCliList::Update @0x140970420 (additionalcli_2.cpp:450-451): a list changed since its last sum (Add :235,
    /// Remove :274, DecodeModifyPacket :305, ClearAll :471 set m_bDirty) sums again (FUN_140972a00), whose ResetSums
    /// (:1160-1163) clears the stun. The other sums here read the held effects at the call.
    /// </summary>
    public void SumIfDirty()
    {
        if (!dirty) return;
        dirty = false;
        stun = 0;
        foreach (var b in map.Values) b.HeldInSums = false;
    }

    /// <summary>PCBase::GetCurrentSkillId @pcbase.cpp:2934 of the own player for <see cref="UpdateEffects"/>' FUN_14096db40 step:
    /// the skill of its StateSkill while its state is 0x10, else 0; null = not wired (the step is skipped).</summary>
    public Func<uint> CurrentSkillId;

    /// <summary>FUN_1409713b0 (additionalcli_2.cpp:829): the stun of the effect that enters StateStun (<see cref="StunEntry"/>
    /// once the owner's checks pass) is kept as the list's.</summary>
    public void LatchStun(int value) => stun = value;

    /// <summary>
    /// AdditionalCliList::Update's stun steps (@0x140970420, additionalcli_2.cpp:450-452) for any owner, after its
    /// UpdateEffects: a changed list sums again (<see cref="SumIfDirty"/>), then FUN_1409713b0 (:786-833): when the owner's
    /// checks pass (<paramref name="mayEnter"/>, <see cref="Ms2.Net.Replay.StunState.BuffMayEnter"/>) the first stun effect's stun is
    /// kept as the list's (:829) and returned for the owner's StateStun entry (:831); null when none entered.
    /// PCBase::vfunc_53 (pcbase.cpp:3727-3743) runs it each frame for every pc and npc after the state frame (m_unk_748's
    /// Update, the only call of @0x140970420, at 0x1416795ba).
    /// </summary>
    public (int Stun, int Sub, string Animation)? UpdateStun(bool mayEnter, bool ownerIsPc)
    {
        SumIfDirty();
        if (!mayEnter || StunEntry(ownerIsPc) is not { } s) return null;
        stun = s.Stun;
        return s;
    }

    /// <summary>The owner's body (<see cref="IBuffBody"/>); null = the alpha is computed but nothing is drawn.</summary>
    public IBuffBody Body;
    /// <summary>m_fAlpha (FUN_140972770): the alpha last applied to the owner's body, 1 for none.</summary>
    float alpha = 1f;
    bool listHidden;
    /// <summary>The shadow state last given to <see cref="IBuffBody.SetShadow"/>, null when not known (none given yet, or a dead
    /// owner's frames skipped it and its death or revival set the shadow itself).</summary>
    bool? shadowOn;
    /// <summary>GetAlpha @0x140970700.</summary>
    public float Alpha => alpha;

    static bool NearlyEqual(float a, float b) => MathF.Abs(a - b) <= 1e-6f;

    /// <summary>
    /// m_motion.m_fAlphaBlending as FUN_140972a00 (additionalcli_2.cpp:1069-1070) sums it: the last &lt;Motion alphaBlending&gt; of
    /// the enabled, unsuspended effects that is not nearly 1, else 1. The client sums it only on a dirty list; here it is read live,
    /// as <see cref="IsHidden"/> is.
    /// </summary>
    public float SumAlphaBlending
    {
        get
        {
            float a = 1f;
            foreach (var b in map.Values)
                if (b.Summed && !NearlyEqual(b.LevelData.AlphaBlending, 1f)) a = b.LevelData.AlphaBlending;
            return a;
        }
    }

    /// <summary>
    /// GetScaleMultiplier @0x1409705d0 (additionalcli_2.cpp:475-486): 1 + scale * overlap count of the last enabled effect (the
    /// list's tail first) whose level has a scale, else 1. A suspended one still counts: the client's walk tests only m_bEnabled.
    /// </summary>
    public float GetScaleMultiplier()
    {
        float m = 1f;
        foreach (var b in map.Values)
            if (b.Enabled != 0 && b.LevelData.Scale != 0f) m = 1f + b.LevelData.Scale * b.OverlapCount;
        return m;
    }

    /// <summary>
    /// ComputeAlphaBlending @0x140970720 (additionalcli_2.cpp:495-518): the summed alpha; 0 instead when it is not nearly 1, the
    /// owner is a PC other than the local player, the list <see cref="IsHidden"/> and that PC is hostile to the local player or
    /// has a PvP point. Then the owner's shadow is switched off for an alpha of 0, on otherwise.
    /// </summary>
    public float ComputeAlphaBlending()
    {
        float a = SumAlphaBlending;
        var body = Body;
        if (!NearlyEqual(a, 1f) && body != null && body.IsPc && !body.IsLocalPlayer && IsHidden && body.HiddenFromLocal) a = 0f;
        // vfunc_31 each frame in the client; here only on a change of it (a node lookup per owner and frame otherwise)
        bool shadow = !NearlyEqual(a, 0f);
        if (body != null && shadowOn != shadow) { shadowOn = shadow; body.SetShadow(shadow); }
        return a;
    }

    /// <summary>
    /// ApplyAlphaBlending @0x140971150: the body alpha again for an alpha that is not nearly 1 (PC::FUN_141656710, from a PC's
    /// own equipment changes, which rebuild the body the alpha was set on).
    /// </summary>
    public void ApplyAlphaBlending()
    {
        float a = ComputeAlphaBlending();
        if (!NearlyEqual(a, 1f)) Body?.SetAlpha(a);
    }

    /// <summary>
    /// AdditionalCliList::Update's alpha step FUN_140972770 @0x140972770 (additionalcli_2.cpp:1019-1041), once per frame after
    /// <see cref="SumIfDirty"/>: a dead owner is left as it is; on a change of the alpha an alpha of 0 adds hide reason 3, any other
    /// stops the owner's tracked alpha animation (CEffectService::RemoveTracked, :1036, <see cref="IBuffBody.RemoveTracked"/>),
    /// removes hide reason 3 and sets the body alpha.
    /// </summary>
    public void UpdateBody(float dt = 0f)
    {
        var body = Body;
        if (body == null) return;
        body.SetScale(GetScaleMultiplier(), dt);   // PCBase::vfunc_52 (pcbase.cpp:1065): m_fScaleA8 from the list, every frame
        bool hidden = IsHidden;
        if (hidden != listHidden) { listHidden = hidden; body.SetListHidden(hidden); }
        if (body.IsDead && (OwnerIsMyPc || body.IsPc)) { shadowOn = null; return; }
        float a = ComputeAlphaBlending();
        if (a == alpha) return;
        alpha = a;
        if (NearlyEqual(a, 0f)) body.SetHideReason3(true);
        else
        {
            body.RemoveTracked();
            body.SetHideReason3(false);
            body.SetAlpha(a);
        }
    }

    /// <summary>
    /// IsHidden @0x140970990 (additionalcli_2.cpp:537), m_motion.m_nHide as FUN_140972a00 (:1072) sums it: set when an enabled,
    /// unsuspended effect's level has a nonzero &lt;Motion hide&gt;.
    /// </summary>
    public bool IsHidden
    {
        get
        {
            foreach (var b in map.Values)
                if (b.Summed && b.LevelData.Hide != 0) return true;
            return false;
        }
    }

    /// <summary>
    /// FUN_140970a40 @0x140970a40 (additionalcli_2.cpp:569), m_motion.m_nConfusionMove as FUN_140972a00 (:1094-1095) sums it: set
    /// when an enabled, unsuspended effect's level has a nonzero &lt;Motion confusionMove&gt;. Only the own player's move reads it
    /// (Unk_PCMove's GetMoveDirection, GetPressedMoveDirection and UpdateMoveDirection, unit_141682f80.cpp:342-350, :417-418,
    /// :486-488, and CMouseController::FUN_140ad3040, mousecontroller.cpp:734); see <see cref="Ms2.Ui.ConfusionMove"/>.
    /// </summary>
    public bool ConfusionMove
    {
        get
        {
            foreach (var b in map.Values)
                if (b.Summed && b.LevelData.ConfusionMove != 0) return true;
            return false;
        }
    }

    /// <summary>
    /// FUN_140970a00 @0x140970a00 (additionalcli_2.cpp:557), m_motion.m_nNoFly as FUN_140972a00 (:1073-1074) sums it: set when an
    /// enabled, unsuspended effect's level has a nonzero &lt;Motion noFly&gt;. MyPC::FUN_141525580 refuses a glide skill (action
    /// 0x1e) with it (mypc.cpp:2472, <see cref="UseCheckWorld.NoFly"/>).
    /// </summary>
    public bool NoFly
    {
        get
        {
            foreach (var b in map.Values)
                if (b.Summed && b.LevelData.NoFly != 0) return true;
            return false;
        }
    }

    /// <summary>
    /// FUN_140970bf0 @0x140970bf0 (additionalcli_2.cpp:616), m_motion.m_nSkillUseDisable as FUN_140972a00 (:1086-1088) sums it:
    /// the OR of the &lt;Motion skillUseDisable&gt; masks (bit 1 &lt;&lt; skill main type) of the enabled, unsuspended effects.
    /// PCBase::GetSkillUseDisableMask (pcbase.cpp:3461-3470) ORs the field's in; SkillSlot::IsDisabled greys a slot of such a
    /// main type and the cast check gives 0x1e (skillslot.cpp:1370-1380, :3311-3325; <see cref="SlotWorld.BuffSkillMask"/>).
    /// </summary>
    public uint SkillUseDisableMask
    {
        get
        {
            uint mask = 0;
            foreach (var b in map.Values)
                if (b.Summed) mask |= b.LevelData.SkillUseDisable;
            return mask;
        }
    }

    /// <summary>
    /// IsSkillUseDisabled @0x140970a60 (additionalcli_2.cpp:575), m_motion.m_setSkillUseDisableIDs as FUN_140972a00 (:1089-1091)
    /// joins it: the skill is in the &lt;Motion skillUseDisableIDs&gt; of an enabled, unsuspended effect. The slot greys and the
    /// cast check gives 0x1f (<see cref="SlotWorld.SkillUseDisabled"/>).
    /// </summary>
    public bool IsSkillUseDisabled(uint skillId)
    {
        foreach (var b in map.Values)
            if (b.Summed && b.LevelData.SkillUseDisableIds is { } ids && Array.BinarySearch(ids, skillId) >= 0)
                return true;
        return false;
    }

    /// <summary>
    /// m_nItemSlotDisable as FUN_140972a00 (additionalcli_2.cpp:1105-1106) sums it: the &lt;Basic itemSlotDisable&gt; of the last
    /// enabled, unsuspended effect (in the map's walk) that has one, else 0.
    /// STILL-OPEN: the client walks the CAtlMap's hash order; here it is the add order (they differ only with two such effects).
    /// </summary>
    public int ItemSlotDisable
    {
        get
        {
            int slot = 0;
            foreach (var b in map.Values)
                if (b.Summed && b.LevelData.ItemSlotDisable != 0) slot = (int)b.LevelData.ItemSlotDisable;
            return slot;
        }
    }

    /// <summary>IsItemSlotDisabled @0x1409703d0 (additionalcli_2.cpp:439-444): never slot 0, else the slot is the list's
    /// <see cref="ItemSlotDisable"/>. CEquipment::FUN_1411e76c0 leaves such an item's stats out (equipment.cpp:3005,
    /// <see cref="Items.WornEquipment.Abilities"/>) and the cast check's weapon condition refuses a hand in it (skillslot.cpp:3285,
    /// :3293, <see cref="SlotWorld.ItemSlotDisabled"/>).</summary>
    public bool IsItemSlotDisabled(int slot) => slot != 0 && ItemSlotDisable == slot;

    /// <summary>
    /// m_motion.m_nSuperArmor as FUN_140972a00 (additionalcli_2.cpp:1077-1080) sums it: the largest &lt;Motion superArmor&gt;
    /// of the enabled, unsuspended effects that <see cref="SuperArmorApplies"/> lets count in the field.
    /// </summary>
    /// <param name="mapType9">CFieldData::FUN_1403744a0 of the field id: its map type is 9.</param>
    public uint SuperArmor(bool mapType9)
    {
        uint v = 0;
        foreach (var b in map.Values)
        {
            if (!b.Summed) continue;
            uint armor = b.LevelData.SuperArmor;
            if (SuperArmorApplies(armor, b.LevelData.SuperArmorApplyFieldType, mapType9) && armor > v) v = armor;
        }
        return v;
    }

    /// <summary>
    /// m_motion.m_nSoundPitch as FUN_140972a00 (additionalcli_2.cpp:1083-1085) sums it: the last nonzero &lt;Motion soundPitch&gt; of
    /// the enabled, unsuspended effects, 0 with none. UpdateSoundPitch (:1129) hands it to the PC (SetSoundPitch); the only reader,
    /// CEffectService::PlayEventVoice (effectservice.cpp:1388), passes it as FUN_1411a5110's last argument, which that call stores as the
    /// sound effect's object code (SetObjectCode). The sound event's start (soundeventmgr.cpp:483-487) reads it back
    /// (NoticeMessage::GetObjectCode @0x140a53090) and, for a group under ms2sound/sound/voice, looks it up as an id of
    /// Table/pitchSound.xml (SoundPropertyMgr::FindPitch, soundproperty.cpp:724; LoadPitchSound @0x141792570, attributes id,
    /// pitch and pitchUnit), so it picks the voice's pitch (PitchSoundTable in Ms2.Audio; FieldAudio plays the voice at that rate).
    /// </summary>
    public int SoundPitch
    {
        get
        {
            int v = 0;
            foreach (var b in map.Values)
                if (b.Summed && b.LevelData.SoundPitch != 0) v = b.LevelData.SoundPitch;
            return v;
        }
    }

    /// <summary>AdditionalCliList::FUN_1409726e0 @0x1409726e0 (additionalcli_2.cpp:1008): no armor never counts, field type 0
    /// counts everywhere, else type 2 counts only on map type 9 and the others only off it.</summary>
    public static bool SuperArmorApplies(uint armor, int applyFieldType, bool mapType9)
    {
        if (armor == 0) return false;
        if (applyFieldType == 0) return true;
        return (applyFieldType == 2) == mapType9;
    }

    /// <summary>OnBuff's three modes for the local player.</summary>
    public void Apply(BuffPacket p)
    {
        QueuedRemovals?.Flush(p.Key);   // an earlier remove of the key ran before this packet in the client
        switch (p.Mode)
        {
            case BuffPacket.Add: Add(p); break;
            case BuffPacket.Remove: Remove(p.Key, p.CasterObjectId); break;
            case BuffPacket.Modify: Modify(p); break;
        }
    }

    /// <summary>Mode 0: AdditionalCli::FUN_14096be10 (owner, state, value, then the level), then AdditionalCliList::Add
    /// @0x14096f070: nothing for an invalid effect or a key already held; else kept, for the own PC the stance start
    /// (FUN_14096c3f0, additionalcli_2.cpp:195-196), FUN_14096c4c0 (the start effect), AddBuffUI, and FUN_1419f37f0(0xd).</summary>
    public bool Add(BuffPacket p)
    {
        var b = new AdditionalBuff(this) { OwnerId = p.OwnerObjectId, Key = p.Key, CasterId = p.CasterObjectId };
        if (p.State is { } s) b.ApplyState(s);
        b.Shield = p.Shield ?? 0;
        b.ShieldMax = p.Shield ?? 0;
        b.FromList = p.FromList;
        b.LevelData = levelOf(b.Id, b.Level);
        return Add(b);
    }

    /// <summary>AdditionalCliList::Add @0x14096f070 of a made effect (a packet's, or a clone's, <see cref="CloneKeepEffects"/>).</summary>
    bool Add(AdditionalBuff b)
    {
        if (!b.IsValid || map.ContainsKey(b.Key)) return false;
        map[b.Key] = b;
        Bump();
        if (OwnerIsMyPc) StartStance(b);
        StartIfNotListed(b);
        AddBuffUI(b);
        if (b.LevelData.CostumeSetId != 0 && Body is { IsPc: true } pcCostume) pcCostume.ApplyCostumeSet(b.LevelData.CostumeSetId);   // (additionalcli_2.cpp:203-204)
        if (b.LevelData.TailEffect != 0 && Body is { IsPc: true } pc) pc.AddTail(b.Id, b.LevelData.TailEffect, b.OverlapCount);   // (additionalcli_2.cpp:205-206)
        SkillSets?.On(b.LevelData.SkillSetId);   // AddSkillSet, ApplySkillSet (additionalcli_2.cpp:208-215)
        if (OwnerIsMyPc) OwnEffectAdded?.Invoke((int) b.Id, b.Level);   // CGuildManager FUN_1413bce40 (additionalcli_2.cpp:216)
        Strip?.QueueSlotRefresh(0xd);
        if (b.LevelData.ShieldUiType != 0) KeepShield(b);
        dirty = true;   // SetDirty (:235)
        return true;
    }

    /// <summary>Mode 1: Remove @0x14096f500: StopEffects with the packet's caster, RemoveBuffUI, drop it, FUN_1419f37f0(0xd).</summary>
    public void Remove(int key, int casterId)
    {
        if (!map.TryGetValue(key, out var b)) return;
        if (QueuedRemovals?.HoldStop(key, () => StopEffects(b, casterId)) != true) StopEffects(b, casterId);
        map.Remove(key);
        Bump();
        RemoveBuffUI(b);
        if (b.LevelData.CostumeSetId != 0 && Body is { IsPc: true } pcCostume) pcCostume.RemoveCostumeSet(b.LevelData.CostumeSetId);   // (additionalcli_2.cpp:253-254)
        if (b.LevelData.TailEffect != 0 && Body is { IsPc: true } pc) pc.RemoveTail(b.Id);   // (additionalcli_2.cpp:255-256)
        SkillSets?.Off(b.LevelData.SkillSetId);   // RemoveSkillSet, ApplySkillSet (additionalcli_2.cpp:258-264)
        Strip?.QueueSlotRefresh(0xd);
        if (b.LevelData.ShieldUiType != 0 && ShieldBuff == b) ShieldBuff = null;     // (:269-273), after RemoveBuffUI
        dirty = true;   // SetDirty (:274)
    }

    /// <summary>
    /// Mode 2: DecodeModifyPacket @0x14096f820. A key not held with flag 1 decodes into a new effect (the ctor's enabled flag
    /// and overlap count 1) that is never kept (the client's start effect and UpdateBuffUI still run for it, and its strip has
    /// no such key). AdditionalCli::DecodeModifyPacket @0x14096bf40: the owner header, then flag 1 the state (its level must
    /// exist, else nothing more): a changed enabled flag of a keep condition 99 effect stops its effects (StopEffects with its
    /// caster) when it was enabled, else restarts the keep effect (RestartKeepEffect); else a changed overlap count of an effect
    /// with an overlap keep effect plays the overlap effects and returns before the shield. Flag 2 the shield. After flag 1 a
    /// valid effect gets FUN_14096c4c0 (the start effect) and UpdateBuffUI, and for the own PC the quick slot refresh 0xd (an
    /// effect turned on or off swaps the slots' changeSkill replacements).
    /// </summary>
    public void Modify(BuffPacket p)
    {
        if (!map.TryGetValue(p.Key, out var b))
        {
            if ((p.Flags & BuffPacket.ModifyState) == 0) return;
            b = new AdditionalBuff(this) { Enabled = 1, OverlapCount = 1 };
        }
        b.OwnerId = p.OwnerObjectId;
        b.Key = p.Key;
        b.CasterId = p.CasterObjectId;
        bool overlapReturn = false;
        if ((p.Flags & BuffPacket.ModifyState) != 0 && p.State is { } s)
        {
            if (levelOf(s.Id, s.Level) is not { } level) return;
            byte wasEnabled = b.Enabled;
            b.LevelData = level;
            bool countChanged = b.OverlapCount != s.OverlapCount;
            bool timeChanged = b.EndTick != s.EndTick;
            b.ApplyState(s);
            if (StanceBar != null && IsStanceCasterMe(b.CasterId))    // bMe (additionalcli_1.cpp:174-181), before the enabled check
            {
                if (timeChanged) UpdateStanceBarTime(b);
                if (countChanged) UpdateStanceBarLevel(b);
            }
            if (wasEnabled != b.Enabled)
            {
                if (level.IsKeepCondition99)
                {
                    if (wasEnabled != 0) StopEffects(b, b.CasterId);
                    else RestartKeepEffect(b);
                }
            }
            else if (countChanged && level.HasOverlapKeepEffect)
            {
                PlayOverlapEffects(b);
                overlapReturn = true;
            }
        }
        if (!overlapReturn && (p.Flags & BuffPacket.ModifyValue) != 0)
        {
            b.Shield = p.Shield ?? 0;       // SetShieldValue
            UpdateShieldBar(b);             // AdditionalCli::UpdateShieldBar (additionalcli_1.cpp:205)
        }
        if (!b.IsValid) return;
        if ((p.Flags & BuffPacket.ModifyState) != 0)
        {
            StartIfNotListed(b);
            UpdateBuffUI(b);
            if (b.LevelData.TailEffect != 0 && Body is { IsPc: true } pc) pc.SetTailCount(b.Id, b.OverlapCount);   // (additionalcli_2.cpp:294-295)
            if (OwnerIsMyPc)
            {
                OwnEffectAdded?.Invoke((int) b.Id, b.Level);   // CGuildManager FUN_1413bce40 (additionalcli_2.cpp:301)
                Strip?.QueueSlotRefresh(0xd);                  // FUN_1419f37f0(0xd) (:302-303)
            }
            dirty = true;   // SetDirty (:305)
        }
    }

    /// <summary>AdditionalCliList::Add's shield part (additionalcli_2.cpp:220-234): the effect becomes m_spShield, and when the
    /// target bar's current entity is this owner the lapenshard shield bar takes it (SetBuff).</summary>
    void KeepShield(AdditionalBuff b)
    {
        ShieldBuff = b;
        if (UpperBar?.Invoke() is not { } bar || bar.CurrentId == 0 || bar.CurrentId != b.OwnerId) return;
        LapenshardBar?.Invoke()?.SetBuff(b);
    }

    /// <summary>ClearAll @0x140970490: RemoveKeepEffect and RemoveBuffUI for each, then empty.</summary>
    public void ClearAll()
    {
        foreach (var b in map.Values)
        {
            RemoveKeepEffect(b);
            RemoveBuffUI(b);
        }
        map.Clear();
        if (Body is { IsPc: true } pc) { pc.ClearCostumeSet(); pc.ClearTails(); }
        Bump();
        SkillSets?.Clear();     // the old MyPC's skill system went with it
        ShieldBuff = null;      // (:470)
        dirty = true;   // SetDirty (:471)
    }

    /// <summary>
    /// ClonePC::vfunc_151 (@0x141087d20, clonepc.cpp:580-650) for a clone with no effects of its own (the character window's
    /// AvatarPC, built from the own PC, m_kClis empty): ClearAll; then the (id, level) pairs the clone's shown items grant
    /// (vfunc_152's FUN_1411e3000(list, 4, 0, false): <paramref name="shown"/>; CItemData::HasAdditionalEffect with id and level
    /// lists of one length, clonepc.cpp:604-626) and this list does not hold (FUN_140970020(id, level, 0, 1)); then each of the
    /// source's effects (FUN_1409725f0, the map) that is an own continuous keep effect (FUN_14096d6b0) of a granted pair is cloned
    /// onto <paramref name="ownerId"/> (CloneFrom: a copy that restarts its keep effect here) and added (Add, which plays its
    /// start effect unless it came with the field's list). Run on a change only (the dialog's m_210, the avatar's build).
    /// </summary>
    public void CloneKeepEffects(AdditionalBuffList source, IEnumerable<Items.ItemData> shown, int ownerId)
    {
        ClearAll();
        if (source == null || shown == null) return;
        granted.Clear();
        foreach (var d in shown)
        {
            if (d == null || !d.HasAdditionalEffect || d.AdditionalEffectIds.Count != d.AdditionalEffectLevels.Count) continue;
            for (int i = 0; i < d.AdditionalEffectIds.Count; i++)
            {
                if (!uint.TryParse(d.AdditionalEffectIds[i], out uint id)) continue;
                ushort level = d.AdditionalEffectLevels[i];
                if (Has(id, level, 0, 1)) continue;
                granted.Add((id, level));
            }
        }
        if (granted.Count == 0) return;
        foreach (var s in source.map.Values)
        {
            if (!s.IsOwnContinuousKeepEffect || !granted.Contains((s.Id, s.Level))) continue;
            var c = s.CloneFor(this, ownerId);
            if (c.IsValid) RestartKeepEffect(c);
            Add(c);
        }
    }
    readonly HashSet<(uint, ushort)> granted = new();

    /// <summary>The effects went with the field (the client's MyPC and its list are made anew in the next field, whose entry list
    /// plays no start effect): the keep effect ids are forgotten, not stopped, and the next update keeps them anew; the stun
    /// is cleared as the new list's is.</summary>
    /// <summary>The held effects' tails made again on a new body (the next field's PC, whose list's entries each run
    /// AdditionalCliList::Add's AddAdditionalTailEffect, additionalcli_2.cpp:205-206).</summary>
    public void AddHeldTails()
    {
        if (Body is not { IsPc: true } pc) return;
        foreach (var b in map.Values)
        {
            if (b.LevelData?.CostumeSetId is uint cs && cs != 0) pc.ApplyCostumeSet(cs);
            if (b.LevelData?.TailEffect is int t && t != 0) pc.AddTail(b.Id, t, b.OverlapCount);
        }
    }

    public void ForgetEffects()
    {
        foreach (var b in map.Values) b.KeepEffect = 0;
        stun = 0;       // the new list's ResetSums (its ctor, :178)
        dirty = true;   // the next field's entry list adds its effects anew (SetDirty, :235)
    }

    /// <summary>
    /// UpdateEffects @0x1409728b0's AdditionalCli::Update @0x14096c520 for each effect, once per frame: nothing for a disabled keep
    /// condition 99 effect; else, with no keep effect, the overlap effects when it has an overlap keep effect, else the keep
    /// effect. A keep effect that did not spawn is tried again the next frame, as the client does.
    /// </summary>
    public void UpdateEffects()
    {
        if (map.Count == 0) return;
        bool battleRiding = Body?.IsBattleRiding == true;
        foreach (var b in map.Values)
        {
            DisableWithoutRequiredSkill(b);
            if (b.Enabled == 0 && b.LevelData.IsKeepCondition99) continue;
            if (battleRiding && !b.LevelData.AllowBattleRidingState)
            {
                // a battle mount suspends the effect: its effects stop and its icon goes, once (m_bSuspended)
                if (b.Suspended) continue;
                b.Suspended = true;
                StopEffects(b, b.CasterId);
                UpdateBuffUI(b);
                continue;
            }
            if (b.Suspended)
            {
                b.Suspended = false;
                UpdateBuffUI(b);
                RestartKeepEffect(b);
            }
            if (Effects == null || b.KeepEffect != 0) continue;
            if (b.LevelData.HasOverlapKeepEffect) PlayOverlapEffects(b);
            else PlayKeepEffect(b);
        }
    }

    /// <summary>
    /// AdditionalCli::FUN_14096db40 @0x14096db40 (additionalcli_1.cpp:674-698), the first step of AdditionalCli::Update (:269):
    /// on the own player's list an enabled effect whose level has immediateActiveRequireSkill and usedSkillIDs is disabled once
    /// the player is not in StateSkill (GetCurStateId != 16) or its skill is not one of them; a disabled keep condition 99
    /// effect stops its effects (StopEffects of its caster). m_bDirty is not set: the sums keep it (<see cref="AdditionalBuff.HeldInSums"/>).
    /// </summary>
    void DisableWithoutRequiredSkill(AdditionalBuff b)
    {
        if (b.Enabled == 0 || !OwnerIsMyPc || CurrentSkillId == null) return;
        var lv = b.LevelData;
        if (lv == null || !lv.ImmediateActiveRequireSkill || lv.UsedSkillIds is not { Length: > 0 } used) return;
        if (Array.BinarySearch(used, CurrentSkillId()) >= 0) return;
        b.Enabled = 0;
        b.HeldInSums = true;
        if (lv.IsKeepCondition99) StopEffects(b, b.CasterId);
    }

    /// <summary>
    /// The invoke event a damage record of <paramref name="mode"/> plays on its target's list, -1 for none: a dot tick (mode 3)
    /// plays 0 whatever its attack (PC::vfunc_34 pc.cpp:990, CNpc::vfunc_34 @0x141098390); a cast's hit (mode 1, PC::vfunc_33
    /// pc.cpp:891, CNpc::vfunc_33 @0x141097c40) and a splash's (modes 5 and 6, PC::vfunc_35 pc.cpp:1016, CNpc::vfunc_35
    /// @0x141098940, the call at 0x141098aa1) play 1 when the record's attack is found with invokeEffectDisable 0. The npc's
    /// splash plays it as the PC's does.
    /// </summary>
    public static int HitInvokeEvent(int mode, SkillAttackDamage attack) =>
        mode == 3 ? 0 : mode is 1 or 5 or 6 && attack is { InvokeEffectDisable: 0 } ? 1 : -1;

    /// <summary>PlayInvokeEffectsByEvent @0x14096fb20: the invoke effect of each enabled effect whose level's invoke event is
    /// <paramref name="invokeEvent"/> (<see cref="HitInvokeEvent"/>).</summary>
    public void PlayInvokeEffectsByEvent(int invokeEvent)
    {
        if (Effects == null) return;
        foreach (var b in map.Values)
        {
            if (b.Enabled == 0) continue;
            if (b.LevelData.InvokeEvent == invokeEvent) PlayInvokeEffect(b);
        }
    }

    /// <summary>
    /// <see cref="PlayInvokeEffectsByEvent(int)"/> as a queued record sees the list, in packet order: the entries a remove read
    /// after the record already took from it (<paramref name="removed"/>, the own PC's) play too, after the list's. Such a
    /// remove's stop effect waits for the remove's queued event (<see cref="QueuedRemovals"/>), so the invoke effect plays
    /// first, as in the client's packet order.
    /// </summary>
    public void PlayInvokeEffectsByEvent(int invokeEvent, QueuedBuffRemovals removed)
    {
        PlayInvokeEffectsByEvent(invokeEvent);
        if (Effects == null || removed == null || removed.Count == 0) return;
        foreach (var b in removed.Held)
        {
            if (map.ContainsKey(b.Key) || b.Enabled == 0) continue;
            if (b.LevelData.InvokeEvent == invokeEvent) PlayInvokeEffect(b);
        }
    }

    /// <summary>FUN_14096fc00 @0x14096fc00 (0x3d mode 4, scenestategame.cpp:5697): the invoke effect of the effect of the key.</summary>
    public void PlayInvokeEffect(int key)
    {
        if (Effects != null && map.TryGetValue(key, out var b)) PlayInvokeEffect(b);
    }

    /// <summary>FUN_14096c4c0 @0x14096c4c0: nothing for a disabled keep condition 99 effect; the start effect unless the field
    /// entry's list brought it (m_b40).</summary>
    void StartIfNotListed(AdditionalBuff b)
    {
        if (b.Enabled == 0 && b.LevelData.IsKeepCondition99) return;
        if (!b.FromList) PlayStartEffect(b);
    }

    /// <summary>NoticeMessage::CanShow of the effect's target (the owner): the owner's vfunc_25 unless the level's
    /// IgnoreOptimalHideStartEffect is set (the target's m_b31, additionalcli_1.cpp:348, :367, :404, :425, :454, :643, :660).</summary>
    bool OwnerHidden(AdditionalBuff b) => !b.LevelData.IgnoreOptimalHideStartEffect && Effects.OptimalHidden(b.OwnerId);

    /// <summary>Friendly heal or positive buff on a PC (or IgnoreOptimalHideStartEffect): kept at full opacity when party
    /// DPS effects are dimmed (<see cref="Ms2.Formats.Options.EffectOpacityOptions"/>).</summary>
    bool IsSupportBuff(AdditionalBuff b) => b.LevelData is { } ld && (ld.IgnoreOptimalHideStartEffect || ld.IsRecovery || (ld.IsBuff && !OwnerIsNpc));

    /// <summary>PlayStartEffect @0x14096d860: the start effect on the owner when it has one and the owner is shown.</summary>
    void PlayStartEffect(AdditionalBuff b)
    {
        if (Effects == null || b.LevelData.StartEffect.Length == 0) return;
        if (!Effects.OwnerShown(b.OwnerId)) return;
        if (Effects.OptimalHidden(b.CasterId)) return;   // pCaster->vfunc_25() (additionalcli_1.cpp:639)
        Effects.Insert(b.LevelData.StartEffect, b.OwnerId, b.CasterId, OwnerHidden(b), IsSupportBuff(b));
    }

    /// <summary>PlayStopEffect @0x14096d9d0: the stop effect on the owner, kind and lookup from <paramref name="casterId"/>.</summary>
    void PlayStopEffect(AdditionalBuff b, int casterId)
    {
        if (Effects == null || b.LevelData.StopEffect.Length == 0) return;
        Effects.Insert(b.LevelData.StopEffect, b.OwnerId, casterId, OwnerHidden(b), IsSupportBuff(b));
    }

    /// <summary>PlayKeepEffect @0x14096c7a0: the keep effect kept on the owner.</summary>
    void PlayKeepEffect(AdditionalBuff b)
    {
        if (Effects == null || b.LevelData.KeepEffect.Length == 0) return;
        b.KeepEffect = Effects.Keep(b.LevelData.KeepEffect, b.OwnerId, b.CasterId, OwnerHidden(b), IsSupportBuff(b));
    }

    /// <summary>PlayInvokeEffect @0x14096cec0: nothing for a disabled keep condition 99 effect; else the invoke effect on the owner.</summary>
    void PlayInvokeEffect(AdditionalBuff b)
    {
        if (b.Enabled == 0 && b.LevelData.IsKeepCondition99) return;
        if (b.LevelData.InvokeEffect.Length == 0) return;
        if (Effects.OptimalHidden(b.CasterId)) return;   // pCaster->vfunc_25() (additionalcli_1.cpp:450)
        Effects.Insert(b.LevelData.InvokeEffect, b.OwnerId, b.CasterId, OwnerHidden(b), IsSupportBuff(b));
    }

    /// <summary>StopEffects @0x14096c650: RemoveKeepEffect, then the stop effect with <paramref name="casterId"/>; an effect the own
    /// PC cast (IsUpperTargetId of its own caster, not the argument) that is a stance stops the stance bar (:302-309).</summary>
    void StopEffects(AdditionalBuff b, int casterId)
    {
        RemoveKeepEffect(b);
        PlayStopEffect(b, casterId);
        if (StanceBar != null && IsStanceCasterMe(b.CasterId) && Stances.HasStance(b.Id)) StanceBar()?.StopStance();
    }

    /// <summary>FUN_14096c3f0 (additionalcli_1.cpp:245-257): a stance effect starts the stance bar with its level's durationTick
    /// and the ticks left, at most that.</summary>
    void StartStance(AdditionalBuff b)
    {
        if (b.LevelData == null || !Stances.HasStance(b.Id)) return;
        uint duration = b.LevelData.DurationTick;
        StanceBar?.Invoke()?.StartStance(Math.Min(b.RemainTicks, duration), duration);
    }

    /// <summary>UpdateStanceBarTime @0x14096d0c0 (additionalcli_1.cpp:473): a stance effect hands the bar its ticks left.</summary>
    void UpdateStanceBarTime(AdditionalBuff b)
    {
        if (!Stances.HasStance(b.Id)) return;
        StanceBar?.Invoke()?.UpdateTime(b.RemainTicks);
    }

    /// <summary>UpdateStanceBarLevel @0x14096d130 (additionalcli_1.cpp:483): a hit count effect's overlap count picks its stance
    /// row's level, whose number is the bar's step.</summary>
    void UpdateStanceBarLevel(AdditionalBuff b)
    {
        if (!Stances.HasHitCountStance(b.Id)) return;
        if (Stances.HitCountStance(b.Id)?.LevelData(unchecked((uint)b.OverlapCount)) is not { } level) return;
        StanceBar?.Invoke()?.UpdateStep((int)level.Level);
    }

    /// <summary>RestartKeepEffect @0x14096c740: the overlap effects with an overlap keep effect, else the keep effect anew.</summary>
    void RestartKeepEffect(AdditionalBuff b)
    {
        if (b.LevelData.HasOverlapKeepEffect) PlayOverlapEffects(b);
        else
        {
            RemoveKeepEffect(b);
            PlayKeepEffect(b);
        }
    }

    /// <summary>RemoveKeepEffect @0x14096ce50: the keep effect stopped, then with an overlap keep effect the end effect of the
    /// current count.</summary>
    void RemoveKeepEffect(AdditionalBuff b)
    {
        if (b.KeepEffect == 0) return;
        Effects?.Stop(b.KeepEffect);
        b.KeepEffect = 0;
        if (b.LevelData.HasOverlapKeepEffect) PlayOverlapEndEffect(b, 0);
    }

    /// <summary>PlayOverlapEffects @0x14096ca50: the start effect of the count, then FUN_14096ca80 (the count's keep effect).</summary>
    void PlayOverlapEffects(AdditionalBuff b)
    {
        if (Effects == null) return;
        uint count = (uint)b.OverlapCount;
        var o = b.LevelData.OverlapKeep;
        // PlayOverlapStartEffect @0x14096c8e0: the start row of exactly the count
        if (OverlapKeepEffects.Exact(o.Start, count) is { } start) Effects.Insert(start, b.OwnerId, b.CasterId, OwnerHidden(b), IsSupportBuff(b));
        // FUN_14096ca80: a kept effect is replaced only when the keep rows have the count itself, ending with the end effect of
        // the count below (at least 1); then the keep row of the largest count not above it
        if (b.KeepEffect != 0)
        {
            if (OverlapKeepEffects.Exact(o.Keep, count) == null) return;
            Effects.Stop(b.KeepEffect);
            b.KeepEffect = 0;
            PlayOverlapEndEffect(b, (int)Math.Max(1u, count - 1));
        }
        if (OverlapKeepEffects.Floor(o.Keep, count) is { } keep) b.KeepEffect = Effects.Keep(keep, b.OwnerId, b.CasterId, OwnerHidden(b), IsSupportBuff(b));
    }

    /// <summary>PlayOverlapEndEffect @0x14096ccc0: 0 = the current count; the end row of the largest count not above it.</summary>
    void PlayOverlapEndEffect(AdditionalBuff b, int count)
    {
        if (Effects == null) return;
        if (count == 0) count = b.OverlapCount;
        if ((uint)count == uint.MaxValue) return;   // upper_bound(count + 1) of the unsigned count wraps to 0: no row
        if (OverlapKeepEffects.Floor(b.LevelData.OverlapKeep.End, (uint)count) is { } end) Effects.Insert(end, b.OwnerId, b.CasterId, OwnerHidden(b), IsSupportBuff(b));
    }

    /// <summary>Gives every held effect to a panel that was made after them (AddBuffUI again).</summary>
    public void ReplayTo(IBuffStrip strip)
    {
        foreach (var b in map.Values)
            if (b.LevelData.ShowIcon(IsUpperTargetId(b.CasterId))) strip.AddBuffEffect(b);
    }

    /// <summary>IsOwnerMyPC: the own list (the HUD's, the one with the main player info strip).</summary>
    bool OwnerMine => OwnerIsMyPc || Strip != null;

    /// <summary>FUN_140973680 @0x140973680 (additionalcli_2.cpp:1192-1213): the owner's effects show on the target and duel bars:
    /// not a portrait PC (none is made here); a PC in a PK field, a map of type 3 or with PvP points
    /// (<see cref="OwnerPcOnTargetBar"/>); an npc that is a boss, or whose effect's category is 9.</summary>
    bool OnTargetPanels(AdditionalBuff b)
    {
        if (!OwnerIsNpc) return OwnerPcOnTargetBar?.Invoke() == true;
        if (OwnerIsBoss) return true;
        return b?.LevelData?.Parent?.Category == 9;
    }

    /// <summary>AddBuffUI @0x140973950 (additionalcli_2.cpp:1222-1255): when the UI property shows the icon for the caster
    /// (FUN_1401927c0), the local player's goes to UIMainPlayerInfo::AddBuffEffect, another owner's that
    /// <see cref="OnTargetPanels"/> passes to UIUpperHpBar::AddBuff and UINpcDuelHPBarDialog::AddBuffEffect. Then, whatever the icon
    /// state, a level with iconBalloonOnOff gives the owner's balloon its key, icon and remaining ticks (:1243-1251; the portrait
    /// PC's test always passes, as no portrait list is made here). Last, a shield level (hpByTargetMaxHP or hpValue above 0)
    /// gives the owner's shield bar its value (PCBase::UpdateShieldBar((int)m_nShieldValue, true), :1253-1254).</summary>
    void AddBuffUI(AdditionalBuff b)
    {
        if (b.LevelData.ShowIcon(IsUpperTargetId(b.CasterId)))
        {
            if (OwnerMine) Strip?.AddBuffEffect(b);
            else if (OnTargetPanels(b))
            {
                UpperBar?.Invoke()?.AddBuff(b);
                DuelBar?.Invoke()?.AddBuffEffect(b);
            }
        }
        if (b.LevelData?.IconBalloonOnOff == true && Balloon?.Invoke() is { } balloon) balloon.Show(b.Key, b.LevelData.Icon, b.RemainTicks);
        if (b.LevelData?.HasShieldGauge == true) OwnerUpdateShieldBar(unchecked((int)b.Shield), true);
    }

    /// <summary>PCBase::UpdateShieldBar @0x141670260 (pcbase.cpp:2314): nothing for a dead owner; else the owner's bar
    /// (vfunc_81) takes (n, n) and, when shown is asked, m_b0.</summary>
    void OwnerUpdateShieldBar(int shield, bool show)
    {
        if (OwnerDead?.Invoke() == true) return;
        if (ShieldBar?.Invoke() is not { } bar) return;
        bar.Set(shield, shield);
        if (show) bar.SetShown(true);
    }

    /// <summary>AdditionalCli::UpdateShieldBar @0x14096d5c0 (additionalcli_1.cpp:583): for a shield level, the owner's bar
    /// (vfunc_81) takes the value and the max (FUN_140e85fc0).</summary>
    void UpdateShieldBar(AdditionalBuff b)
    {
        if (b.LevelData?.HasShieldGauge != true) return;
        ShieldBar?.Invoke()?.Change(b.Shield, b.ShieldMax);
    }

    /// <summary>RemoveBuffUI @0x140973cc0 (additionalcli_2.cpp:1258-1285), whatever the icon state: the local player's
    /// UIMainPlayerInfo::RemoveBuffEffect(key), another owner's that <see cref="OnTargetPanels"/> passes UIUpperHpBar::RemoveBuff(owner,
    /// key) and UINpcDuelHPBarDialog::RemoveBuffEffect(key); any shield buff that <see cref="KeepShield"/> (additionalcli_2.cpp:220-234)
    /// could hand to UILapenshardShieldBar (0x4f73) also notifies UIUpperHpBar::RemoveBuff even when OnTargetPanels is false so
    /// add and remove agree; then a level with iconBalloonOnOff hides the owner's balloon by the key (:1275-1280); last, a shield
    /// level stops the owner's shield bar (vfunc_81's vfunc_3, :1281-1285).</summary>
    void RemoveBuffUI(AdditionalBuff b)
    {
        bool upperRemoved = false;
        if (OwnerMine) Strip?.RemoveBuffEffect(b.Key);
        else if (OnTargetPanels(b))
        {
            UpperBar?.Invoke()?.RemoveBuff(b.OwnerId, b.Key);
            DuelBar?.Invoke()?.RemoveBuffEffect(b.Key);
            upperRemoved = true;
        }
        if (!upperRemoved && !OwnerMine && (b == ShieldBuff || b.LevelData is { ShieldUiType: not 0 }))
            UpperBar?.Invoke()?.RemoveBuff(b.OwnerId, b.Key);
        if (b.LevelData?.IconBalloonOnOff == true && Balloon?.Invoke() is { } balloon) balloon.Hide(b.Key);
        if (b.LevelData?.HasShieldGauge == true) ShieldBar?.Invoke()?.Stop();
    }

    /// <summary>AdditionalCli::UpdateBuffUI @0x14096d430 (additionalcli_1.cpp:556-580), when the icon shows for the caster: the
    /// local player's UIMainPlayerInfo::UpdateBuffEffect; an npc's UIUpperHpBar::UpdateBuff when the npc is a boss (not for a
    /// category 9 effect of another npc), and UINpcDuelHPBarDialog::UpdateBuffEffect for any npc. Another PC's goes nowhere.</summary>
    void UpdateBuffUI(AdditionalBuff b)
    {
        if (!b.LevelData.ShowIcon(IsUpperTargetId(b.CasterId))) return;
        if (OwnerMine) Strip?.UpdateBuffEffect(b);
        else if (OwnerIsNpc)
        {
            if (OwnerIsBoss) UpperBar?.Invoke()?.UpdateBuff(b);
            DuelBar?.Invoke()?.UpdateBuffEffect(b);
        }
    }
}

/// <summary>
/// The own PC's entries that a remove packet (OnBuff mode 1) took from its list while the damage records read before that packet
/// still wait in the field's event queue. The client handles both in packet order, so a dot's last tick read before the remove
/// still finds its entry (CDotDamageRecord m_nEffectLevel through FUN_14096fc80, PC::vfunc_34 pc.cpp:990-998). Here the own list
/// takes the remove at once and the records later, when the queue drains, so the entry is kept until the remove's own queued
/// event drains.
/// </summary>
public sealed class QueuedBuffRemovals
{
    readonly Dictionary<int, AdditionalBuff> leaving = new();
    readonly Dictionary<int, int> inFlight = new();
    readonly Dictionary<int, Action> stops = new();

    /// <summary>A remove of <paramref name="key"/> taken by the list, with the entry it held then (null for none).</summary>
    public void Removed(int key, AdditionalBuff entry)
    {
        if (entry != null) leaving[key] = entry;
        else leaving.Remove(key);
        inFlight[key] = inFlight.GetValueOrDefault(key) + 1;
    }

    /// <summary>The remove of <paramref name="key"/> reached in the queue: the records after it see the list alone. The last
    /// remove of the key in flight plays its held stop effects (Remove @0x14096f500's StopEffects, in the client's order).</summary>
    public void Drained(int key)
    {
        leaving.Remove(key);
        int n = inFlight.GetValueOrDefault(key) - 1;
        if (n > 0) { inFlight[key] = n; return; }
        inFlight.Remove(key);
        Flush(key);
    }

    /// <summary>The list's remove of <paramref name="key"/> keeps its stop effects until the remove drains; false when no
    /// remove of the key is in flight (it drained already, or the packet was not counted), so they play at once.</summary>
    public bool HoldStop(int key, Action stop)
    {
        if (inFlight.GetValueOrDefault(key) == 0) return false;
        Flush(key);
        stops[key] = stop;
        return true;
    }

    /// <summary>Plays the held stop effects of <paramref name="key"/> now: a later packet of the key comes after them.</summary>
    public void Flush(int key)
    {
        if (stops.Remove(key, out var stop)) stop();
    }

    /// <summary>The entry of <paramref name="key"/> a queued record sees: the list's, else the one a later remove took.</summary>
    public AdditionalBuff Find(AdditionalBuffList list, int key) => list?.Find(key) ?? leaving.GetValueOrDefault(key);

    /// <summary>The entries the removes took, not yet drained.</summary>
    public Dictionary<int, AdditionalBuff>.ValueCollection Held => leaving.Values;

    public int Count => leaving.Count;
    /// <summary>The field is left with its queue unread: the held stop effects play now, in the order they were held (the
    /// client played them at the remove, before the field went; a stance's stops the stance bar, which outlives the field),
    /// and the entries are dropped.</summary>
    public void FieldLeft()
    {
        leaving.Clear();
        inFlight.Clear();
        if (stops.Count == 0) return;
        var held = new Action[stops.Count];
        stops.Values.CopyTo(held, 0);
        stops.Clear();
        foreach (var stop in held) stop();
    }
}
