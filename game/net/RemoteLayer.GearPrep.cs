using System;
using System.Collections.Generic;
using Godot;
using Ms2.Net.Packets;
using Ms2.Net.Replay;

namespace Ms2Godot.Net;

/// <summary>
/// Another player's gear read ahead of its dress (<see cref="EquipApplier.Prepare"/>): the prep starts as the FieldAddUser
/// is read (<see cref="FieldTracker.UserAdded"/>), and <see cref="Drain"/> holds that add, with the events that name that
/// player only (its moves, stats, states, buffs and casts), until the workers are done; every other event drains as it
/// comes, so the field goes on and the frame goes on drawing. The held player's events run after its dress in their order;
/// its remove ends the hold (no dress), and a record that hits it, a packet that catches up to it (<see cref="CatchUp"/>) or
/// a packet that changes it (<see cref="TakeUser"/>) dresses it at once (the rest is read on the main thread as before). A
/// prep that takes longer than <see cref="GearHoldMs"/> is taken too. Lookups never dress it: they read the shown players,
/// and the ones that ask whether a player is here or where it stands (a pet's owner, a hold, couple or ride partner) read
/// the held add too (<see cref="HasUserOrHeld"/>, <see cref="PositionOf"/>).
/// </summary>
public sealed partial class RemoteLayer
{
    /// <summary>The longest an add waits for its gear prep. Past it the dress waits for the workers on the main thread: the
    /// frame stops and the player comes no sooner than by waiting on. So it only covers a worker that never ends (one that
    /// fails ends its prep by itself); a prep usually ends in a few frames, on a loaded machine or a slow disk past a second.</summary>
    public const double GearHoldMs = 10_000;
    /// <summary>Off: every add dresses with the main thread's reads (the shape before, for checks).</summary>
    public static bool GearPrepOff;
    /// <summary>Adds taken at <see cref="GearHoldMs"/> with their workers still on them (for logs and checks).</summary>
    public static int GearHoldTimeouts;
    /// <summary>Held adds dressed before their prep was done: a record hit them or a packet caught up to them or changed them
    /// (for logs and checks; each one waited for its workers on the main thread).</summary>
    public static int GearForcedTakes;
    /// <summary>Checks only: no prep counts as done until cleared, so an add stays held across frames.</summary>
    public static bool GearPrepPaused;

    /// <summary>An add waiting for its gear prep and the events that named its player meanwhile, in their order.</summary>
    sealed class HeldUser
    {
        public readonly UserAddedEvent Add;
        public readonly Queue<ReplayEvent> Pending = new();
        /// <summary>Counts up with each hold: the players ready in one frame are dressed as they came.</summary>
        public readonly long Order;
        public HeldUser(UserAddedEvent add, long order) { Add = add; Order = order; }
    }

    /// <summary>The time of one frame that goes to dressing players who came into view: past it the next ones wait for the next
    /// frame, held as for their prep, so a crowd does not stop one frame. At least one is dressed a frame. A replayed gate run
    /// dresses them all at once (its frames must not depend on the machine).</summary>
    public static double DressMs = Ui.HudScene.GateTickMs == null ? 4 : double.PositiveInfinity;
    /// <summary>The most players one frame dressed, and the players a frame left to the next (for logs and checks).</summary>
    public static int DressedAtOnce, DressesPutOff;
    double dressMs;        // this frame's dresses
    int dressed;
    bool inFrame;          // the frame's own drain: a packet that catches up to a player is not put off
    long holds;

    /// <summary>The frame has spent its dressing time (behind a loading cover nobody sees a long frame: no limit).</summary>
    bool DressLater()
    {
        if (!inFrame || dressed == 0 || dressMs < DressMs || Ms2.Ui.FieldMoveCover.Up || World.FieldContents.CoverUp) return false;
        DressesPutOff++;
        return true;
    }

    readonly Dictionary<int, HeldUser> heldUsers = new();
    readonly List<HeldUser> readyHeld = new();

    /// <summary>Players whose add waits for its gear prep.</summary>
    public int HeldUsers => heldUsers.Count;

    /// <summary>The add of a player held for its gear prep; null when none of the id is held.</summary>
    FieldAddUser HeldAdd(int objectId) => heldUsers.Count > 0 && heldUsers.TryGetValue(objectId, out var h) ? h.Add.User : null;

    /// <summary>WorldService::FindPCById for a question that changes nothing (is the player here): a shown player, or one
    /// whose add is held for its gear prep (it is in the field; its body comes when the prep is done).</summary>
    public bool HasUserOrHeld(int objectId) => users.ContainsKey(objectId) || HeldAdd(objectId) != null;

    /// <summary>The held player's PCBase IsDead as its dress will find it: no current health in the add (scenestategame.cpp:11185),
    /// then what its waiting packets change (the stat, death and revival handlers). False when none of the id is held.</summary>
    bool HeldDead(int objectId)
    {
        if (heldUsers.Count == 0 || !heldUsers.TryGetValue(objectId, out var h)) return false;
        long hp = h.Add.User.Stats[2].Health;
        bool dead = hp == 0, down = false;   // down: in the death state 12, where a death sets no dead flag (RemotePcStates.Die)
        foreach (var ev in h.Pending)
            switch (ev)
            {
                case UserStateEvent us when us.State is 12 or 0x18 || !dead && hp != 0: down = us.State == 12; break;
                case UserStatEvent st when st.Stat.TryGet(PcStat.Health, out long _, out long cur): hp = cur; break;
                case UserDeadEvent: dead |= hp == 0 && !down; break;
                case UserRevivalEvent: dead = false; break;
            }
        return dead;
    }

    /// <summary>The held add of that character id, or null (read only, the by-character twin of <see cref="HeldAdd"/>).</summary>
    FieldAddUser HeldOfCharacter(long characterId)
    {
        if (heldUsers.Count == 0 || characterId == 0) return null;
        foreach (var h in heldUsers.Values)
            if (h.Add.User.User.CharacterId == characterId) return h.Add.User;
        return null;
    }

    /// <summary>The shown player a packet changes (FindPCById, then the change): a player of the id held for its gear prep is
    /// dressed first, so the change lands on its body as with no hold. Only packet handlers call it: a per-frame lookup never
    /// dresses (it may run while the shown players are walked).</summary>
    bool TakeUser(int objectId, out Remote r)
    {
        TakeHeldId(objectId);
        return users.TryGetValue(objectId, out r);
    }

    /// <summary><see cref="TakeUser"/> for a packet that names the player by its character id.</summary>
    void TakeHeldByCharacter(long characterId)
    {
        if (HeldOfCharacter(characterId) is { } add) TakeHeldId(add.ObjectId);
    }

    /// <summary><see cref="TakeUser"/> for a packet that names the player by its name.</summary>
    void TakeHeldByName(string name)
    {
        if (heldUsers.Count == 0 || string.IsNullOrEmpty(name)) return;
        foreach (var h in heldUsers.Values)
            if (h.Add.User.User.Name == name) { TakeHeld(h); return; }
    }

    /// <summary>A player of that name has come into the field and is not shown yet: its add is queued or held.</summary>
    public bool AwaitsDress(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        foreach (var h in heldUsers.Values) if (h.Add.User.User.Name == name) return true;
        foreach (var ev in Tracker.Events) if (ev is UserAddedEvent u && u.User.User?.Name == name) return true;
        return false;
    }

    readonly Dictionary<UserAddedEvent, EquipApplier.GearPrep> gearPreps = new(ReferenceEqualityComparer.Instance);
    int mainThread;

    void HookGearPrep()
    {
        mainThread = System.Environment.CurrentManagedThreadId;
        Tracker.UserAdded = e => { if (System.Environment.CurrentManagedThreadId == mainThread) StartGearPrep(e); };
    }

    /// <summary>PC::CanUseItem of the added PC (pc.cpp:4683): the add record's PC bang grade (scenestategame.cpp:11151),
    /// premium time and wedding state (m_n1190 / m_n1220) and character id; the bind and the PCBang / VIP tags of
    /// FUN_1411e46b0 read it.</summary>
    Ms2.Ui.Hud.PcItemUse.WornRule RuleOf(FieldAddUser u, out Ms2.Ui.Hud.PcItemUse.Pc itemUse)
    {
        var pc = itemUse = new Ms2.Ui.Hud.PcItemUse.Pc { PcBangGrade = u.User.PcBangGrade, PremiumTime = u.PremiumTime, WeddingState = u.WeddingState,
            CharacterId = u.User.CharacterId, ServerTime = () => ServerNow() };
        return Ms2.Ui.Hud.PcItemUse.WornRule.Of(LiveSession.ItemDataOf, () => pc);
    }

    /// <summary>The items the add's dress wears (<see cref="Spawn"/>'s look).</summary>
    IEnumerable<EquipItem> WornOf(FieldAddUser u) => WornEquips.Look(u.Equips, u.Outfit2, OutfitShown(u.SkinTabStart, u.SkinTabEnd));

    void StartGearPrep(UserAddedEvent e)
    {
        if (GearPrepOff || e.User.User.CharacterId == selfCharacter || gearPreps.ContainsKey(e) || !IsInsideTree()) return;
        SpawnCost.Enter(SpawnCost.Part.Prep);
        gearPreps[e] = equip.Prepare(WornOf(e.User), e.User.User.Gender, RuleOf(e.User, out _), e.User.InBattle,
            e.User.Ride?.RideId ?? 0);
        SpawnCost.Leave();
    }

    /// <summary>The add may run: its prep is done or past <see cref="GearHoldMs"/>.</summary>
    bool GearReady(UserAddedEvent e)
    {
        if (GearPrepOff || e.User.User.CharacterId == selfCharacter) return true;
        if (!gearPreps.TryGetValue(e, out var p)) { StartGearPrep(e); if (!gearPreps.TryGetValue(e, out p)) return true; }
        if (GearPrepPaused) return false;
        SpawnCost.Enter(SpawnCost.Part.Prep);
        bool done = equip.Advance(p, false);
        SpawnCost.Leave();
        if (done) return true;
        if (p.Ms < GearHoldMs) return false;
        if (!p.Late) { p.Late = true; GearHoldTimeouts++; }
        return true;
    }

    /// <summary>The add's prep, taken for its dress (null without one).</summary>
    EquipApplier.GearPrep TakeGear(UserAddedEvent e)
    {
        if (!gearPreps.Remove(e, out var p)) return null;
        SpawnCost.Enter(SpawnCost.Part.Prep);
        equip.Take(p);
        SpawnCost.Leave();
        return p;
    }

    /// <summary>
    /// Whether <see cref="Drain"/> leaves the event to a hold: an add whose prep is not done is held; an event that names a
    /// held player (<see cref="HeldPcOf"/>) waits with it. A remove ends the hold and still runs (a shown player of that id,
    /// from an earlier add, leaves); a second add replaces the held one. A damage record that names a held player dresses
    /// it first.
    /// </summary>
    bool HoldFor(ReplayEvent ev)
    {
        switch (ev)
        {
            case UserAddedEvent add:
                if (heldUsers.Remove(add.User.ObjectId, out var replaced)) DropHeld(replaced);
                if (add.User.User.CharacterId == selfCharacter || GearReady(add) && !DressLater()) return false;
                heldUsers[add.User.ObjectId] = new HeldUser(add, ++holds);
                return true;
            case UserRemovedEvent rem:
                if (heldUsers.Remove(rem.ObjectId, out var gone)) DropHeld(gone);
                return false;
        }
        if (heldUsers.Count == 0) return false;
        if (ev is SkillDamageEvent dmg) { TakeHeldIn(dmg.Damage); return false; }
        if (!heldUsers.TryGetValue(HeldPcOf(ev), out var h)) return false;
        h.Pending.Enqueue(ev);
        return true;
    }

    /// <summary>The one player an event is about (0 for an event about none, or about several: a damage record).</summary>
    static int HeldPcOf(ReplayEvent ev) => ev switch
    {
        UserMovedEvent e => e.ObjectId,
        UserStatEvent e => e.Stat.ObjectId,
        UserBattleEvent e => e.ObjectId,
        UserStateEvent e => e.ObjectId,
        UserDeadEvent e => e.ObjectId,
        UserRevivalEvent e => e.ObjectId,
        UserRevivalConfirmEvent e => e.ObjectId,
        UserTombstoneEvent e => e.ObjectId,
        UserBuffEvent e => e.Buff.OwnerObjectId,
        SkillUsedEvent e => e.Use.ActorId,
        SkillSyncedEvent e => e.Sync.ActorId,
        SkillCancelledEvent e => e.ActorId,
        _ => 0,
    };

    /// <summary>Dresses every held player a damage record names (owner, caster, targets, each projectile's hits and bounces,
    /// released PCs), and a held player riding the owner (a ridee's record finds its rider, <see cref="RiderOf"/>), before it
    /// runs.</summary>
    void TakeHeldIn(SkillDamage d)
    {
        TakeHeldId(d.OwnerId); TakeHeldId(d.TargetId); TakeHeldId(d.CasterId);
        foreach (var t in d.Targets) TakeHeldId(t.TargetId);
        if (d.Projectiles != null)
            foreach (var t in d.Projectiles)
            {
                TakeHeldId(t.TargetId);
                if (t.Links != null) foreach (var l in t.Links) TakeHeldId(l.TargetId);
            }
        if (d.Released != null) foreach (var id in d.Released) TakeHeldId(id);
        TakeHeldRider(d.OwnerId);
    }

    /// <summary>Dresses the held player whose add rides the ridee of this object id.</summary>
    void TakeHeldRider(int rideeId) => TakeHeldId(HeldRiderOf(rideeId));

    /// <summary>The object id of the held player whose add rides the ridee of this object id, -1 for none (read only).</summary>
    int HeldRiderOf(int rideeId)
    {
        if (heldUsers.Count == 0 || rideeId == 0) return -1;
        foreach (var h in heldUsers.Values)
            if (h.Add.User.Ride is { } ride && ride.ObjectId == rideeId) return h.Add.User.ObjectId;
        return -1;
    }

    void TakeHeldId(int objectId)
    {
        if (heldUsers.Count > 0 && heldUsers.TryGetValue(objectId, out var h)) TakeHeld(h);
    }

    /// <summary>Dresses the held players whose prep is done, as they came, as far as the frame's time goes (each frame before
    /// the queue).</summary>
    void TakeReadyHeld()
    {
        try
        {
            foreach (var h in heldUsers.Values) if (GearReady(h.Add)) readyHeld.Add(h);
            if (readyHeld.Count > 1) readyHeld.Sort(static (a, b) => a.Order.CompareTo(b.Order));
            foreach (var h in readyHeld)
            {
                if (DressLater()) break;
                TakeHeld(h, ready: true);
            }
        }
        finally { readyHeld.Clear(); }
    }

    /// <summary>Ends a hold: the add's dress (waiting for its workers when they are still on it), then its player's events.
    /// A hold another take ended already (a handler of an earlier dress in the same pass) is not dressed again.</summary>
    void TakeHeld(HeldUser h, bool ready = false)
    {
        if (!heldUsers.TryGetValue(h.Add.User.ObjectId, out var cur) || cur != h) return;
        heldUsers.Remove(h.Add.User.ObjectId);
        if (!ready && !GearReady(h.Add)) GearForcedTakes++;
        Apply(h.Add);
        while (h.Pending.TryDequeue(out var ev)) Apply(ev);
    }

    void DropHeld(HeldUser h)
    {
        if (gearPreps.Remove(h.Add, out var p)) equip.Drop(p);
    }

    void DropGearPreps()
    {
        heldUsers.Clear();
        foreach (var p in gearPreps.Values) equip.Drop(p);
        gearPreps.Clear();
    }
}
