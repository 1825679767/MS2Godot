using System.Collections.Generic;
using Godot;
using Ms2.Ui.Skills;

namespace Ms2Godot.Net;

// The buffs' motion effects (AdditionalCli's start, keep, stop, invoke and overlap effects, additionalcli_1.cpp) on the own PC,
// the other players and the npcs, through the field's region effects.
public partial class RemoteLayer
{
    /// <summary>The npcs' AdditionalCliLists by object id: FieldAddNpc's list (DecodeListPacket, scenestategame.cpp:3559), then
    /// the npc's OnBuff packets.</summary>
    readonly Dictionary<int, AdditionalBuffList> npcBuffs = new();
    BuffEffectService buffEffects;

    /// <summary>The effect service the buff lists play through.</summary>
    internal IBuffMotionEffects BuffEffects => buffEffects ??= new BuffEffectService(this);

    /// <summary>The kept and inserted buff effects (xml, owner object id, kept id or -1 for an inserted one), for the checks.</summary>
    internal static event System.Action<string, int, int> BuffEffectPlayed;

    /// <summary>The owner a buff effect hangs on (SetActor of the owner's object id): the own player's body, another player's
    /// visual, the own mount's visual or the own construction guide's root (each a PCBase actor of its own, its object id
    /// registered by WorldService::OnObjectCreated) or an npc's root; null when none is here.</summary>
    Node3D BuffActor(int objectId)
    {
        if (objectId == 0) return null;
        if (objectId == Tracker.SelfObjectId)
            return LiveSession.Instance?.OwnPlayer?.Visual is { } v && IsInstanceValid(v) ? v : null;
        if (users.TryGetValue(objectId, out var r)) return r.Visual != null && IsInstanceValid(r.Visual) ? r.Visual : null;
        if (LiveSession.Instance?.OwnHelperNode(objectId) is { } helper && IsInstanceValid(helper)) return helper;
        return npcs.RootOf(objectId);
    }

    /// <summary>The own list's entries a remove took before the queued records read ahead of it (<see cref="QueuedBuffRemovals"/>).</summary>
    readonly QueuedBuffRemovals ownRemovals = new();

    /// <summary>OnBuff mode 1 for the own PC, before its list takes it: the entry it held stays found by the queued records.
    /// Counted only when the tracker queued the packet (its owner in the field, as FieldTracker tests), so its drain comes.</summary>
    internal void OwnBuffRemoving(int ownerId, int key, AdditionalBuff held)
    {
        if (Tracker.HasObject(ownerId)) ownRemovals.Removed(key, held);
    }

    /// <summary>The own list's removes in flight, whose stop effects wait for their queued event.</summary>
    internal QueuedBuffRemovals OwnRemovals => ownRemovals;

    /// <summary>The own PC's entry of a key as a queued record sees it, in packet order.</summary>
    AdditionalBuff OwnEntry(int key) => ownRemovals.Find(LiveSession.Instance?.OwnBuffList, key);

    /// <summary>The AdditionalCliList of an object id: the own player's (the HUD's), another player's or an npc's; null for none.</summary>
    public AdditionalBuffList BuffsOf(int objectId)
    {
        if (objectId != 0 && objectId == Tracker.SelfObjectId) return LiveSession.Instance?.OwnBuffList;
        if (users.TryGetValue(objectId, out var r)) return r.Buffs;
        return npcBuffs.GetValueOrDefault(objectId);
    }

    /// <summary>The list's balloon (PC::vfunc_84 / CNpc::vfunc_84), read when a balloon level is added or removed.</summary>
    static Func<IBuffBalloon> BalloonOf(int objectId) => () => LiveBuffBalloons.Live?.Of(objectId);

    /// <summary>The balloon layer's actor of an object id: the local player, another player or an npc (its Eff_UI anchor).</summary>
    LiveBuffBalloons.Target? BalloonTarget(int objectId)
    {
        if (objectId == Tracker.SelfObjectId)
        {
            if (LiveSession.Instance?.OwnPlayer is not { } p || !IsInstanceValid(p)) return null;
            var dummies = Dummies().Pc(p.Gender);
            return new(p, () => World.DummyAnchor.Point(dummies, "Eff_UI", p.Visual?.GetNodeOrNull<Node3D>(ModelPath), p.RootName) ?? p.GlobalPosition,
                true, () => p.HudState);
        }
        if (users.TryGetValue(objectId, out var r))
            return r.Root != null && IsInstanceValid(r.Root) ? new(r.Root, r.Anchor, true, () => new(false, false, r.Pc?.States.Dead ?? false)) : null;
        return npcs.RootOf(objectId) is { } root ? new(root, npcs.AnchorOf(objectId), false, () => new(false, false, npcs.IsDead(objectId))) : null;
    }

    static readonly NodePath ModelPath = "Model";

    Ms2.Formats.World.EffectDummyTable dummyTable;
    /// <summary>The effect dummy table, read once per layer: the own PC's balloon and shield bar ask for their target on every
    /// balloon or shield change (a shield's value changes on each hit it takes).</summary>
    Ms2.Formats.World.EffectDummyTable Dummies() => dummyTable ??= Ms2.Formats.World.EffectDummyTable.Load(packs);

    /// <summary>The list's shield bar (MyPC::vfunc_81 / PC::vfunc_81), read when a shield level is added, changed or removed.</summary>
    public static Func<IShieldBar> ShieldBarOf(int objectId) => () => LiveShieldBars.Live?.Of(objectId);

    /// <summary>Unk_AcFindUI(20378) for another owner's list: the HUD's stance gauge, which a modify or stop of an effect the own
    /// PC cast moves or stops on any list (additionalcli_1.cpp:174-181, :302-309).</summary>
    static IStanceBar StanceBarLive() => LiveSession.Instance?.StanceBar;
    /// <summary>g_upperTargetId for another owner's list's stance hooks.</summary>
    static int UpperTargetLive() => LiveSession.Instance?.UpperTargetId ?? 0;

    /// <summary>The shield layer's player of an object id: the local player or another player (an npc has no shield bar).
    /// Its height is PCBase::FUN_141670390: OffsetPcHpbar, m_f174 and the mount's hpBarOffsetY.</summary>
    LiveShieldBars.Target? ShieldTarget(int objectId)
    {
        if (objectId == Tracker.SelfObjectId)
        {
            if (LiveSession.Instance?.OwnPlayer is not { } p || !IsInstanceValid(p)) return null;
            var dummies = Dummies().Pc(p.Gender);
            return new(p, () => World.DummyAnchor.Point(dummies, "Eff_UI", p.Visual?.GetNodeOrNull<Node3D>(ModelPath), p.RootName) ?? p.GlobalPosition,
                0, () => p.HudState, () => bars.PcHpBarHeight(p.HpBarOffset, p.Mount?.Data));
        }
        if (users.TryGetValue(objectId, out var r) && r.Root != null && IsInstanceValid(r.Root))
            return new(r.Root, r.Anchor, r.CharacterId, () => new(false, false, r.Pc?.States.Dead ?? false),
                () => bars.PcHpBarHeight(r.Pc?.HpBarExtra ?? 0, r.Ridee?.Mount?.Data));
        return null;
    }

    /// <summary>OnAddUser's DecodeListPacket (scenestategame.cpp:11278): the new PC's list entries, marked as the entry list's
    /// (m_b40), so they play no start effect. The client reads them after OnObjectCreated (:11214) has made and registered the
    /// PC, so the list's balloon (PC::vfunc_84) and keep effects find the PC: they run once the PC is in <c>users</c>, with its
    /// anchor and ride set. (An npc's list is read before its OnObjectCreated, :3559 and :3580, but our npc layer has the npc
    /// by then: <see cref="AddNpcBuffs"/>.)</summary>
    void AddUserBuffs(Remote r, Ms2.Net.Packets.FieldAddUser u)
    {
        foreach (var b in u.Buffs) r.Buffs.Apply(Ms2.Net.Packets.BuffPacket.FromAdd(b) with { FromList = true });
    }

    /// <summary>OnFieldAddNpc's DecodeListPacket: a new list for the npc, its entries marked as the entry list's (m_b40), so they
    /// play no start effect. A list the id had is cleared first (the old npc's ~AdditionalCliList ClearAll).</summary>
    void AddNpcBuffs(Ms2.Net.Packets.FieldAddNpc n)
    {
        DropNpcBuffs(n.ObjectId);
        if (!npcs.Has(n.ObjectId)) return;
        levelOf ??= Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage).Additional.GetLevel;
        var list = new AdditionalBuffList(levelOf)
        {
            Effects = BuffEffects, ServerTick = BuffTick, Balloon = BalloonOf(n.ObjectId),
            OwnerIsNpc = true, OwnerIsBoss = npcs.RowOf(n.ObjectId)?.IsBoss == true, UpperBar = TargetBar, DuelBar = () => DuelBarOf?.Invoke(),
            LapenshardBar = () => TargetBar()?.Lapenshard,
            Body = new NpcBuffBody(this, n.ObjectId),
            Stances = stances ??= Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage).Stances,
            StanceBar = StanceBarLive, StanceUpperTargetId = UpperTargetLive,
        };
        foreach (var b in n.Buffs) list.Apply(Ms2.Net.Packets.BuffPacket.FromAdd(b) with { FromList = true });
        npcBuffs[n.ObjectId] = list;
    }

    /// <summary>The npc's list's effects (AdditionalCliList::FUN_1409725f0), null when the npc has no list.</summary>
    public IEnumerable<AdditionalBuff> NpcBuffsOf(int objectId) => npcBuffs.TryGetValue(objectId, out var l) ? l.Buffs : null;

    /// <summary>An npc's list gone with the npc: FieldRemoveNpc's object release (PCBase::vfunc_15, pcbase.cpp:873, the list's
    /// ClearAll: the keep effects removed). FieldDeadNpc does not drop it: CNpc::vfunc_125 (the dead state, the corpse box, the
    /// dead effect) leaves the AdditionalCliList, so a corpse keeps its keep effects until the server removes the buffs or the
    /// body (scenestategame.cpp:3604-3612).</summary>
    void DropNpcBuffs(int objectId)
    {
        // the inserts its pending body still held go with it, never onto a later npc of the same id
        if (pendingInserts.Count > 0) pendingInserts.RemoveAll(e => e.OwnerId == objectId);
        if (!npcBuffs.TryGetValue(objectId, out var old)) return;
        // cleared while it is still the npc's list (ClearAll empties m_spShield last, additionalcli_2.cpp:470): the target bar's
        // RemoveBuff of the shield effect finds it through GetShield and ends the lapenshard shield bar (uiupperhpbar.cpp:160-170)
        old.ClearAll();
        npcBuffs.Remove(objectId);
    }

    /// <summary>WorldService::FUN_141bbc580 (worldservice_1.cpp:10029-10075): on field unload every GameObject in m_0b8 runs
    /// PCBase::vfunc_15 (pcbase.cpp:873 -> AdditionalCliList::ClearAll) before the object maps are emptied and the target bar
    /// untracks, so RemoveBuffUI -> UIUpperHpBar::RemoveBuff still finds GetShield and plays the lapenshard shield bar's end.</summary>
    internal void UnloadFieldBuffs(Action afterClear, Ms2.Ui.Hud.UpperHpBarController targetBar) =>
        FieldBuffUnload.UnloadField(npcBuffs, UserBuffLists(), afterClear, targetBar);

    IEnumerable<AdditionalBuffList> UserBuffLists()
    {
        foreach (var r in users.Values) if (r.Buffs != null) yield return r.Buffs;
    }

    /// <summary>
    /// CameraMgr FUN_140a18070 (m_1b0), the balloon's camera test (UIBuffBalloon vfunc_2 / vfunc_5): set by FUN_140ae9ed0
    /// (camera.cpp:803) when FUN_140aec4c0 makes the field's camera entity, which WorldService::OnObjectCreated runs for the
    /// MyPC right after SetMyPC (worldservice_1.cpp:3132); cleared by FUN_140aead90 (camera.cpp:855) at the field's unload,
    /// before SetMyPC(0) (worldservice_1.cpp:10103). So: the own FieldAddUser of this field was read (the session's own object
    /// id is set there and dropped with the old field's PC). With no live session (a headless check) the camera counts as ready.
    /// </summary>
    static bool OwnPcInField() => LiveSession.Instance is not { } s || s.SelfObjectId > 0;

    static uint BuffTick() => unchecked((uint)(LiveSession.Instance?.ServerTick ?? 0));

    /// <summary>
    /// AdditionalCliList::Update (@0x140970420, additionalcli_2.cpp:448-452) for the other players' lists, once per frame after
    /// their state frames (PCBase::vfunc_53, pcbase.cpp:3727-3743; the npcs' is <see cref="TickNpcBuffs"/>, the own one runs in
    /// the HUD and LiveSession with its list): UpdateEffects, then the stun steps (<see cref="AdditionalBuffList.UpdateStun"/>): a changed
    /// list sums again, and FUN_1409713b0 keeps the stun of a living owner whose state is not StateGrabTarget (and, for a
    /// PC, that no riding PC with event buff 2 holds, <see cref="Ms2.Net.Replay.StunState.BuffMayEnter"/>). The kept stun is what
    /// their skill state's exit and their magics read (IsStunned: <see cref="RemotePcStates.Stunned"/>,
    /// <see cref="EndNpcSkill"/>, <see cref="TickRemoteMagics"/>), and its entry enters StateStun (vfunc_59(0x12,
    /// StateStunData(stun), sub), :831): another player's through <see cref="RemotePcStates.BuffStun"/>, an npc's through
    /// <see cref="NpcLayer.BuffStun"/>, whose sync blocks then neither play their sequence nor change its state
    /// (<see cref="NpcLayer.Move"/>, CNpc @0x1410918e0 :953 and :1025).
    /// </summary>
    void TickBuffEffects(float dt)
    {
        foreach (var a in users.Values)
        {
            if (a.Buffs == null)
            {
                a.Body?.Tails?.Tick(a.Visual, a.ObjectId, a.Pc?.States.Dead ?? false);   // its own tail (a global survival field's) needs no buff
                continue;
            }
            a.Buffs.UpdateEffects();
            if (a.Buffs.UpdateStun(RemoteStunMayEnter(a), true) is { } s && a.Pc?.States is { } st
                && st.BuffStun(s.Stun, s.Sub, s.Animation, a.HpCur, a.HpMax) && LiveSession.LiveCheck)
                GD.Print($"remote stun: {a.Name} enters StateStun, stun {s.Stun}, sub 0x{s.Sub:x}, plays {st.Stun.Played ?? "nothing"}");
            a.Buffs.UpdateBody(dt);   // FUN_140972770, after the stun steps (:453)
            a.Body?.Tails?.Tick(a.Visual, a.ObjectId, a.Pc?.States.Dead ?? false);   // PC::Update's tail loop (pc.cpp:4478-4484)
        }
    }

    /// <summary>The npcs' lists' AdditionalCliList::Update, as <see cref="TickBuffEffects"/> for the other players: after the
    /// npcs' state frames (<see cref="NpcLayer.Process"/>), in PCBase::vfunc_53's order (<see cref="NpcFrame"/>).</summary>
    void TickNpcBuffs(float dt)
    {
        if (pendingInserts.Count > 0) FlushPendingInserts();
        if (npcBuffs.Count == 0) return;
        foreach (var (id, l) in npcBuffs)
        {
            // a body still with its workers (NpcLayer.ArrivalPrep): its keep effects start in the frame it comes (the npcs'
            // state frames run first), not on the hidden stand-in, where the effect parsed in the packet's frame showed nothing
            if (!npcs.BodyPending(id)) l.UpdateEffects();
            if (l.UpdateStun(npcs.BuffStunMayEnter(id), false) is { } s) npcs.BuffStun(id, s.Stun, s.Sub, s.Animation);
            l.UpdateBody(dt);   // FUN_140972770, after the stun steps (:453)
        }
    }

    /// <summary>The start, stop, invoke and overlap inserts on an npc whose body was pending (<see cref="BuffEffectService.Insert"/>),
    /// in their order: each plays in the frame its body comes, with its keep effects.</summary>
    readonly List<(string Effect, int OwnerId, int CasterId, bool OwnerHidden, bool Support)> pendingInserts = new();

    void FlushPendingInserts()
    {
        var fx = (BuffEffectService)BuffEffects;
        for (int k = 0; k < pendingInserts.Count; k++)
        {
            var e = pendingInserts[k];
            if (npcs.BodyPending(e.OwnerId)) continue;
            pendingInserts.RemoveAt(k--);
            fx.Insert(e.Effect, e.OwnerId, e.CasterId, e.OwnerHidden, e.Support);   // none when the npc left meanwhile
        }
    }

    /// <summary>The npcs' frame (CNpc::vfunc_53 -> PCBase::vfunc_53, <see cref="Ms2.Net.Replay.ActorFrame"/>): their state frames,
    /// then their buff lists.</summary>
    readonly struct NpcFrame : Ms2.Net.Replay.IActorFrame
    {
        readonly RemoteLayer layer;
        readonly float dt;
        public NpcFrame(RemoteLayer layer, float dt) { this.layer = layer; this.dt = dt; }
        public void StateFrame() => layer.npcs.Process(dt);
        public void BuffUpdate() => layer.TickNpcBuffs(dt);
    }

    /// <summary>FUN_1409713b0's owner checks (additionalcli_2.cpp:788-797) for another player: current health, the state's
    /// vfunc_17 and PC::FUN_141660120's hold by a riding PC with event buff 2 (<see cref="HolderOf"/>).</summary>
    bool RemoteStunMayEnter(Remote a)
    {
        var st = a.Pc?.States;
        if (st == null) return false;
        bool held = false;
        if (st.Cur == Ms2.Net.Replay.StunState.StateHold)
        {
            var h = HolderOf(st.HoldTargetId, 2);
            held = Ms2.Net.Replay.StunState.HeldByRidingPc(st.Cur, h.IsPc, h.Rides, h.EventBuff);
        }
        return Ms2.Net.Replay.StunState.BuffMayEnter(a.HpCur, st.Cur, held);
    }

    /// <summary>
    /// The buffs' invoke effects of a damage record's target, a PC's or an npc's: the event of
    /// <see cref="AdditionalBuffList.HitInvokeEvent"/> (1 for a cast's or a splash's hit whose attack has invokeEffectDisable 0,
    /// 0 for a dot).
    /// The own PC's list is read in packet order (<see cref="QueuedBuffRemovals"/>): a remove read after the record does not hide
    /// its entry, so a dot's last tick still plays its invoke effect.
    /// </summary>
    void PlayHitInvokeEffects(int targetId, int mode, SkillAttackDamage attack)
    {
        var list = BuffsOf(targetId);
        if (list == null) return;
        var removed = targetId == Tracker.SelfObjectId ? ownRemovals : null;
        int invokeEvent = AdditionalBuffList.HitInvokeEvent(mode, attack);
        if (invokeEvent >= 0) list.PlayInvokeEffectsByEvent(invokeEvent, removed);
    }

    /// <summary>The effects of the buff lists (<see cref="IBuffMotionEffects"/>): FUN_1411a49c0 / InsertEffect on the owner's node
    /// with the caster's object kind (WorldService::FUN_141bd19d0: 0 for no object), FUN_1411a6060 to stop. A keep sets the
    /// target's m_b30 (additionalcli_1.cpp:347, :403), so its nif parts are never out of view (effectskipmgr.cpp:138) and a
    /// far owner's keep spawns at once; the start, stop, invoke and overlap start / end inserts do not set it.</summary>
    sealed class BuffEffectService : IBuffMotionEffects
    {
        readonly RemoteLayer layer;
        public BuffEffectService(RemoteLayer layer) => this.layer = layer;

        // the live session's GetObjectKind (the own PC 1); without one (a check) the field's: another player 3, an npc 5 or 6
        int KindOf(int casterId) => LiveSession.Instance is { } s ? s.ObjectKind(casterId) : layer.ObjectKind(casterId);
        bool HostileOf(int casterId) => LiveSession.Instance is { } s ? s.IsHostileOwner(casterId) : layer.IsHostileOwner(casterId);

        public int Keep(string effect, int ownerId, int casterId) => Keep(effect, ownerId, casterId, false, false);

        public bool OptimalHidden(int objectId) => layer.OptimalHidden(objectId);

        public int Keep(string effect, int ownerId, int casterId, bool ownerHidden) => Keep(effect, ownerId, casterId, ownerHidden, false);

        public int Keep(string effect, int ownerId, int casterId, bool ownerHidden, bool support)
        {
            // an npc whose body is pending: none yet, so the list's next update after the body comes plays it (TickNpcBuffs)
            if (layer.npcs.BodyPending(ownerId)) return 0;
            var actor = layer.BuffActor(ownerId);
            if (actor == null) return 0;
            int kind = KindOf(casterId);
            int h = layer.SpawnKeptEffect(effect, actor, kind, noCull: true, ownerHidden: ownerHidden, danger: HostileOf(casterId),
                opacityGroup: layer.OpacityGroupOf(casterId, kind, support));
            layer.RegionFx?.TagOpacityOwner(h, casterId, kind, support);
            if (h != 0) Trace(effect, ownerId, h);
            return h;
        }

        public void Insert(string effect, int ownerId, int casterId) => Insert(effect, ownerId, casterId, false, false);

        public void Insert(string effect, int ownerId, int casterId, bool ownerHidden) => Insert(effect, ownerId, casterId, ownerHidden, false);

        public void Insert(string effect, int ownerId, int casterId, bool ownerHidden, bool support)
        {
            if (layer.npcs.BodyPending(ownerId)) { layer.pendingInserts.Add((effect, ownerId, casterId, ownerHidden, support)); return; }
            var actor = layer.BuffActor(ownerId);
            if (actor == null) return;
            int kind = KindOf(casterId);
            int inserted = layer.SpawnKeptEffect(effect, actor, kind, ownerHidden: ownerHidden, danger: HostileOf(casterId),
                opacityGroup: layer.OpacityGroupOf(casterId, kind, support));
            if (inserted != 0) Trace(effect, ownerId, -1);
            layer.ReleaseKeptEffect(inserted);
        }

        public void Stop(int id)
        {
            if (FxTrace) GD.Print($"fx: buff stop {id} at {Time.GetTicksMsec()}");
            layer.StopKeptEffect(id);
        }

        public bool OwnerShown(int ownerId) => layer.BuffActor(ownerId) != null;

        void Trace(string effect, int ownerId, int h)
        {
            BuffEffectPlayed?.Invoke(effect, ownerId, h);
            if (!FxTrace) return;
            var actor = layer.BuffActor(ownerId);
            float away = actor != null && EffectView.Viewer is { } eye ? System.Numerics.Vector3.Distance(eye, EffectView.Client(actor.GlobalPosition)) : -1;
            GD.Print($"fx: buff {(h < 0 ? "insert" : "keep")} {effect} on {ownerId}{(h < 0 ? "" : $" -> {h}")}, viewer {away:F0} away, at {Time.GetTicksMsec()}");
        }
    }
}
