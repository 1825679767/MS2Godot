using System.Collections.Concurrent;
using System.Numerics;
using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Net.Replay;

public abstract record ReplayEvent(double Time);
public sealed record FieldEnterEvent(double Time, RequestFieldEnter Enter) : ReplayEvent(Time);
public sealed record UserAddedEvent(double Time, FieldAddUser User, bool IsSelf) : ReplayEvent(Time);
public sealed record UserRemovedEvent(double Time, int ObjectId) : ReplayEvent(Time);
/// <summary>One movement record of a player. Position is in the packet's own units (MS2 file coordinates, Z up).</summary>
public sealed record UserMovedEvent(double Time, int ObjectId, bool IsSelf, Vector3 Position, float YawDegrees, StateSync Record) : ReplayEvent(Time) {
    /// <summary>The record came in RideSync (0x7A): CSceneStateGame::OnRideSync (scenestategame.cpp:2472-2482) gives it to the
    /// PC's ridee (none: dropped), not to the PC's own states.</summary>
    public bool Ride { get; init; }
    /// <summary>The record's early copy (extension RemoteMotion): the record itself comes later, in UserSync or RideSync.</summary>
    public bool Early { get; init; }
}

public sealed record NpcAddedEvent(double Time, FieldAddNpc Npc) : ReplayEvent(Time) {
    /// <summary>The FieldAddPet this npc came from (its <see cref="FieldAddPet.AsNpc"/>), null for a FieldAddNpc.</summary>
    public FieldAddPet Pet { get; init; }
}
public sealed record NpcRemovedEvent(double Time, int ObjectId, bool Dead) : ReplayEvent(Time) {
    /// <summary>A FieldRemovePet of a pet the field has (OnFieldRemovePet plays a sound, a FieldRemoveNpc does not).</summary>
    public bool Pet { get; init; }
}
/// <summary>PlayNpcSound (CSceneStateGame::OnPlayNpcSound, scenestategame.cpp:7302): a voice at an npc, queued behind the npc's
/// add, which the client has handled by then.</summary>
public sealed record NpcSoundEvent(double Time, NpcSound Sound) : ReplayEvent(Time);
/// <summary>SyncPetTamingPoint (CSceneStateGame::OnSyncPetTamingPoint @0x14171a5f0): a field pet's tamer (CPet::SetKind) and
/// taming point (CPet::SetTamingPoint), only for a pet the field has (FindPetById).</summary>
public sealed record PetTamingEvent(double Time, int PetId, int Kind, long Point) : ReplayEvent(Time);
/// <summary>One npc sync block (position, rotation, animation sequence id, state).</summary>
public sealed record NpcMovedEvent(double Time, NpcSync Sync) : ReplayEvent(Time);

public sealed record SkillUsedEvent(double Time, SkillUse Use) : ReplayEvent(Time);
public sealed record SkillCancelledEvent(double Time, int ActorId, long CastUid) : ReplayEvent(Time);
/// <summary>OnSkillSync (0x3E, scenestategame.cpp:3361): an actor's cast started or updated (<see cref="ActorCast.Sync"/>).</summary>
public sealed record SkillSyncedEvent(double Time, SkillSync Sync) : ReplayEvent(Time);
public sealed record SkillDamageEvent(double Time, SkillDamage Damage) : ReplayEvent(Time);
/// <summary>OnRegionSkill mode 1 (@0x141720e50, scenestategame.cpp:7740-7742): the region skill object of the id leaves the
/// field (WorldService::RemoveRegionSkillObject). The client handles it in the packet switch after every SkillDamage that came
/// before it (scenestategame.cpp:1528, :1537), so a region's last damage (mode 5, OnRegionSkillDamage :7766, whose record
/// takes the object's skill and level) still finds the object; queued here behind those damage events.</summary>
public sealed record RegionSkillRemovedEvent(double Time, int RegionId) : ReplayEvent(Time);
/// <summary>An npc's HP stat (OnStat, CNpc::vfunc_90): the current, the total max and the base max (FUN_141670a30(4)).</summary>
public sealed record NpcHpEvent(double Time, int ObjectId, long Current, long Max, long Base = 0) : ReplayEvent(Time);
/// <summary>An npc's current attack speed (stat 0xd) from a Stat packet (CNpc::vfunc_90), which its casts' speed reads.</summary>
public sealed record NpcAttackSpeedEvent(double Time, int ObjectId, long Current) : ReplayEvent(Time);
/// <summary>An npc's current movement speed (stat 0xe) from a Stat packet's one-stat form (CNpc::vfunc_90), which its
/// move-speed rate (PCBase::vfunc_96) reads.</summary>
public sealed record NpcMoveSpeedEvent(double Time, int ObjectId, long Current) : ReplayEvent(Time);
/// <summary>A player's stat list (OnStat for a PC, scenestategame.cpp:9424): the health pair (4) is the head bar's.</summary>
public sealed record UserStatEvent(double Time, PcStat Stat) : ReplayEvent(Time);
/// <summary>OnUserBattle (0x2F): a player's battle stance, SetEmotion's byte (1 in battle, 0 out).</summary>
public sealed record UserBattleEvent(double Time, int ObjectId, byte Emotion) : ReplayEvent(Time);
/// <summary>OnUserState (0x36, scenestategame.cpp:5759): a PC's state from the server (<see cref="RemotePcStates.UserState"/>).</summary>
public sealed record UserStateEvent(double Time, int ObjectId, byte State) : ReplayEvent(Time);
/// <summary>OnDeadUser (0xA6, scenestategame.cpp:6533): a set <paramref name="Flag"/> is PC::FUN_141661ba0(1) (the revival
/// flag m_n10f0), then PC::vfunc_137 (<see cref="RemotePcStates.Die"/>).</summary>
public sealed record UserDeadEvent(double Time, int ObjectId, bool Flag) : ReplayEvent(Time);
/// <summary>OnRevival (0x34, scenestategame.cpp:7387): PC::FUN_141661ba0(<paramref name="Flag"/>) (the revival flag
/// m_n10f0), then FUN_14166ce50(0), the dead flag cleared.</summary>
public sealed record UserRevivalEvent(double Time, int ObjectId, byte Flag) : ReplayEvent(Time);
/// <summary>OnRevivalConfirm (0x33, scenestategame.cpp:7356): FindPCById, then PC::FUN_141661a60(<paramref name="Count"/>)
/// (m_n10ec) and FUN_1416619d0(<paramref name="EndTick"/>) (m_n10e8) for any PC; the effect and guide trigger are MyPC's.</summary>
public sealed record UserRevivalConfirmEvent(double Time, int ObjectId, uint EndTick, int Count) : ReplayEvent(Time);
/// <summary>OnTombstone (0x5D, scenestategame.cpp:9644): FindPCById, then PC::FUN_14165d300(<paramref name="Kind"/>,
/// <paramref name="Value"/>, <paramref name="Hitter"/>) for any PC (the tomb's break or hit and its bar's stage).</summary>
public sealed record UserTombstoneEvent(double Time, int ObjectId, byte Kind, byte Value, int Hitter) : ReplayEvent(Time);
/// <summary>OnBuff (0x47, scenestategame.cpp:7591) for a PC or an npc in the field: the owner header names it (FUN_141bd1200;
/// an owner that is not here returns). The packet goes to that object's AdditionalCliList (FUN_1416749a0).</summary>
public sealed record UserBuffEvent(double Time, BuffPacket Buff) : ReplayEvent(Time);
/// <summary>An npc's emotion bit changed (CNpc::ApplySyncBlock @0x1410918e0 reads the block's flags bit 2 and calls
/// SetEmotion, whose change guard is pcbase.cpp:1268): the battle stance, true in battle. CNpc::vfunc_66 activates the
/// npc's hp bar on a change to true, only while it is alive.</summary>
public sealed record NpcStanceEvent(double Time, int ObjectId, bool Battle) : ReplayEvent(Time);

/// <summary>
/// Turns packets into field events and keeps the current player table. Fed from the read loop (inbound packets) and from the
/// recording's own client packets (the local player's movement); events can be drained from another thread.
/// Yaw: Rotation2 / 10 is degrees about +Z with 90 meaning facing +X (checked against the recorded walking direction).
/// </summary>
public sealed class FieldTracker {
    public sealed class Actor {
        public int ObjectId; public string Name; public byte Gender; public bool IsSelf;
        public Vector3 Position; public float YawDegrees; public int Moves;
        public FieldAddUser Add;
    }

    public sealed class NpcState { public int ObjectId, NpcId, Moves; public Vector3 Position; public float YawDegrees; public bool Emotion; }

    readonly object gate = new();
    readonly Dictionary<int, NpcState> npcs = new();
    // FieldAddPet: pet object id -> owner object id (0 for a wild pet), the ids FindPetById's DynamicCast<CPet> finds. The pet is
    // also in the npc map (CPet is a CNpc in WorldService m_148). STILL-OPEN: every FieldAddPet is kept; the client makes the pet
    // only when CPet vfunc_124(skin id) and OnObjectCreated succeed (scenestategame.cpp:9699, :9710); the npc layer drops a pet
    // whose skin has no npc row, as it drops such an npc.
    readonly Dictionary<int, int> petOwners = new();
    /// <summary>The npc table's view of an npc id (boss layout, property tag). Without it every npc reads as a plain one.</summary>
    public Func<int, NpcLayout> NpcLayoutOf { get; set; } = _ => default;

    List<NpcSync> spareBlocks;
    Func<int, bool> isBossObject;
    /// <summary>Whether the npc of the object id is a boss (its sync block holds the owner actor); call under the gate.</summary>
    bool IsBossObject(int id) => npcs.TryGetValue(id, out var st) && NpcLayoutOf(st.NpcId).IsBoss;
    public IReadOnlyList<NpcState> NpcSnapshot() { lock (gate) return npcs.Values.Select(n => new NpcState { ObjectId = n.ObjectId, NpcId = n.NpcId, Moves = n.Moves, Position = n.Position, YawDegrees = n.YawDegrees }).ToList(); }
    readonly Dictionary<int, Actor> actors = new();
    public ConcurrentQueue<ReplayEvent> Events { get; } = new();
    /// <summary>Runs as a player's add is queued (on the thread that read it), before the queue's consumer reaches it: a
    /// consumer starts its slow work for the player there (the dress's model reads).</summary>
    public Action<UserAddedEvent> UserAdded;

    /// <summary>Queues a player's add and tells <see cref="UserAdded"/>.</summary>
    public void AddUser(UserAddedEvent e)
    {
        Events.Enqueue(e);
        UserAdded?.Invoke(e);
    }
    public int SelfObjectId { get; private set; }
    /// <summary>The own object id from a ServerEnter the tracker did not see (a live connection takes it at the entry, before
    /// the field's tracker is made): the own add, the own damage records (owner id) and the own syncs read it.</summary>
    public void Entered(int objectId) => SelfObjectId = objectId;
    public RequestFieldEnter Field { get; private set; }
    public double Time { get; set; }

    /// <summary>FindPCById's test (a PC in the field): the actor map has the object id.</summary>
    public bool HasActor(int objectId) { lock (gate) return actors.ContainsKey(objectId); }

    /// <summary>FindObjectById's test: an actor or an npc has the object id.</summary>
    public bool HasObject(int objectId) { lock (gate) return actors.ContainsKey(objectId) || npcs.ContainsKey(objectId); }

    /// <summary>FUN_141bd1980: the character id of the player object (FindPCById), 0 for any other id.</summary>
    public long CharacterIdOf(int objectId) { lock (gate) return actors.TryGetValue(objectId, out var a) ? a.Add?.User?.CharacterId ?? 0 : 0; }
    /// <summary>The FieldAddUser user block of an object id (account id, character id, name); null when none.</summary>
    public Ms2.Net.Packets.UserBlock UserOf(int objectId) { lock (gate) return actors.TryGetValue(objectId, out var a) ? a.Add?.User : null; }

    /// <summary>FindNpcById's npc id for the object, 0 without an npc.</summary>
    public int NpcIdOf(int objectId) { lock (gate) return npcs.TryGetValue(objectId, out var n) ? n.NpcId : 0; }

    /// <summary>CPet::GetOwnerId of a pet in the field (FindPetById), 0 for any other object.</summary>
    public int PetOwnerOf(int objectId) { lock (gate) return petOwners.TryGetValue(objectId, out var o) ? o : 0; }

    public IReadOnlyList<Actor> Snapshot() { lock (gate) return actors.Values.Select(a => new Actor { ObjectId = a.ObjectId, Name = a.Name, Gender = a.Gender, IsSelf = a.IsSelf, Position = a.Position, YawDegrees = a.YawDegrees, Moves = a.Moves, Add = a.Add }).ToList(); }

    /// <summary>Stat packets the reader could not take (a body shorter than the count's branch reads).</summary>
    public int StatDrops;

    /// <summary>The last such packet's description (opcode, size, reader and exception), null while none was dropped.</summary>
    public string LastStatDrop;

    /// <summary>The wire numbering the packets arrive in (the connection's profile).</summary>
    public ProtocolProfile Profile = ProtocolProfile.Kms2525;

    public void Inbound(RawPacket p) {
        if (!Profile.TryInbound(p.Opcode, out var op)) return;
        switch (op) {
            case Ms2.Net.Inbound.ServerEnter: SelfObjectId = ServerEnter.Read(p.Reader(), Profile).ObjectId; break;
            case Ms2.Net.Inbound.RequestFieldEnter: {
                var e = RequestFieldEnter.Read(p.Reader());
                if (e.Error != 0) break;
                lock (gate) { Field = e; actors.Clear(); npcs.Clear(); petOwners.Clear(); }
                Events.Enqueue(new FieldEnterEvent(Time, e));
                break;
            }
            case Ms2.Net.Inbound.FieldAddUser: {
                var u = FieldAddUser.Read(p.Reader(), Profile);
                bool self = u.ObjectId == SelfObjectId;
                lock (gate) actors[u.ObjectId] = new Actor { ObjectId = u.ObjectId, Name = u.User.Name, Gender = u.User.Gender, IsSelf = self, Position = u.Position, YawDegrees = u.Rotation.Z, Add = u };
                AddUser(new UserAddedEvent(Time, u, self));
                break;
            }
            case Ms2.Net.Inbound.FieldRemoveUser: {
                int id = FieldRemoveUser.Read(p.Reader()).ObjectId;
                lock (gate) actors.Remove(id);
                Events.Enqueue(new UserRemovedEvent(Time, id));
                break;
            }
            case Ms2.Net.Inbound.FieldAddNpc: {
                var n = FieldAddNpc.Read(p.Reader(), NpcLayoutOf);
                lock (gate) npcs[n.ObjectId] = new NpcState { ObjectId = n.ObjectId, NpcId = n.NpcId, Position = n.Position, YawDegrees = n.Rotation.Z };
                Events.Enqueue(new NpcAddedEvent(Time, n));
                break;
            }
            case Ms2.Net.Inbound.FieldRemoveNpc:
            case Ms2.Net.Inbound.FieldDeadNpc: {
                int id = NpcObjectId.Read(p.Reader()).ObjectId;
                bool dead = op == Ms2.Net.Inbound.FieldDeadNpc;
                if (!dead) lock (gate) npcs.Remove(id);
                Events.Enqueue(new NpcRemovedEvent(Time, id, dead));
                break;
            }
            case Ms2.Net.Inbound.FieldAddPet: {
                // CSceneStateGame::OnFieldAddPet @0x141719a60 (scenestategame.cpp:9682-9710): a CPet, the npc of its skin id, made
                // through OnObjectCreated into the npc map, so it is added as an npc of the skin's row.
                // The owner part (:9712-9731: the own pet's RequestPetInventory mode 7 and hide reason 1, the summon sound) runs in
                // the live session once the npc is made. The name FUN_140b10c80 takes (:9709) is the pet's own: the live name tags use
                // FieldAddPet.Name (Ms2.Ui.Items.PetActor.TagText); the npc made here is the skin's row without it.
                var pet = FieldAddPet.Read(p.Reader(), Profile);
                var n = pet.AsNpc();
                lock (gate) {
                    petOwners[pet.ObjectId] = pet.OwnerId;
                    npcs[n.ObjectId] = new NpcState { ObjectId = n.ObjectId, NpcId = n.NpcId, Position = n.Position, YawDegrees = n.Rotation.Z };
                }
                Events.Enqueue(new NpcAddedEvent(Time, n) { Pet = pet });
                break;
            }
            case Ms2.Net.Inbound.FieldRemovePet: {
                // OnFieldRemovePet @0x14171a2e0 (scenestategame.cpp:9614-9638): FindPetById, nothing without a pet of the id; else
                // FUN_141bbbcf0(id, 1) removes the object
                int id = PetObjectId.Read(p.Reader()).ObjectId;
                bool pet;
                lock (gate) { pet = petOwners.Remove(id); if (pet) npcs.Remove(id); }
                if (pet) Events.Enqueue(new NpcRemovedEvent(Time, id, false) { Pet = true });
                break;
            }
            case Ms2.Net.Inbound.PlayNpcSound: Events.Enqueue(new NpcSoundEvent(Time, NpcSound.Read(p.Reader()))); break;
            case Ms2.Net.Inbound.SyncPetTamingPoint: {
                // OnSyncPetTamingPoint @0x14171a5f0 (scenestategame.cpp:4068): FindPetById, nothing without a pet of the id; else
                // SetKind(tamer), then SetTamingPoint(point)
                var t = SyncPetTamingPoint.Read(p.Reader());
                bool pet;
                lock (gate) pet = petOwners.ContainsKey(t.PetId);
                if (pet) Events.Enqueue(new PetTamingEvent(Time, t.PetId, t.Kind, t.Point));
                break;
            }
            case Ms2.Net.Inbound.NpcControl: {
                // the blocks go in a list kept for the next packet (taken, so a second caller makes its own) and the boss lookup is one
                // delegate per tracker: the packet comes several times a second per field
                var blocks = Interlocked.Exchange(ref spareBlocks, null) ?? new List<NpcSync>();
                blocks.Clear();
                lock (gate) NpcControl.ReadBlocks(p.Reader(), isBossObject ??= IsBossObject, blocks);
                foreach (var b in blocks) {
                    lock (gate) {
                        if (!npcs.TryGetValue(b.ObjectId, out var st)) continue;
                        st.Position = b.Position.ToVector3(); st.YawDegrees = b.RotationZ; st.Moves++;
                        // ApplySyncBlock -> SetEmotion: the block's emotion bit, the event only on a change
                        bool emotion = b.Emotion;
                        if (st.Emotion != emotion) { st.Emotion = emotion; Events.Enqueue(new NpcStanceEvent(Time, b.ObjectId, emotion)); }
                    }
                    Events.Enqueue(new NpcMovedEvent(Time, b));
                }
                blocks.Clear();
                spareBlocks = blocks;
                break;
            }
            case Ms2.Net.Inbound.SkillUse: Events.Enqueue(new SkillUsedEvent(Time, SkillUse.Read(p.Reader()))); break;
            case Ms2.Net.Inbound.SkillSync: Events.Enqueue(new SkillSyncedEvent(Time, SkillSync.Read(p.Reader()))); break;
            case Ms2.Net.Inbound.SkillCancel: { var c = SkillCancel.Read(p.Reader()); Events.Enqueue(new SkillCancelledEvent(Time, c.ActorId, c.CastUid)); break; }
            case Ms2.Net.Inbound.RegionSkill: {
                // only the removal is queued here (the add is the session's): read the mode and the id the way
                // RegionSkillMessage.Read starts, without building the add's points and record for every region
                var r = p.Reader();
                if (r.ReadByte() == 1) Events.Enqueue(new RegionSkillRemovedEvent(Time, r.ReadInt()));
                break;
            }
            case Ms2.Net.Inbound.SkillDamage: {
                var d = SkillDamage.Read(p.Reader(), Profile);
                // mode 0 (CSceneStateGame::FUN_14171c1d0, scenestategame.cpp:5511) names no hit targets, only the magics'
                // records: its owner's magics are made from it, whoever the owner is; mode 7 (GrabRelease, FUN_14171e860,
                // scenestategame.cpp:7127-7143) names only the grabber and the PCs it lets go; mode 8 (the link magic,
                // FUN_14171e9a0, scenestategame.cpp:7149-7181) names none, only its tag, owner and caster
                if (d.Raw == null && (d.Targets.Count > 0 || d.Mode is 0 or 4 or 7 or 8)) Events.Enqueue(new SkillDamageEvent(Time, d));
                break;
            }
            case Ms2.Net.Inbound.Stat: {
                // OnStat picks the actor first (WorldService::FUN_141bd1200): the npc's reader (CNpc::vfunc_90's form),
                // a PC's PC::vfunc_90 (pc.cpp:1645), and an id nobody added is dropped as the client drops it.
                bool isNpc, isPc; int id = BitConverter.ToInt32(p.Body, 0);
                lock (gate) { isNpc = npcs.ContainsKey(id); isPc = !isNpc && actors.ContainsKey(id); }
                if (isNpc) {
                    var st = NpcStat.Read(p.Reader());
                    if (st.IsHealth) Events.Enqueue(new NpcHpEvent(Time, id, st.Current, st.Max, st.Values[1]));
                    if (st.AttackSpeeds is { } asp) Events.Enqueue(new NpcAttackSpeedEvent(Time, id, asp[2]));
                    if (st.Stat == MoveSpeedRate.MovementSpeedStat) Events.Enqueue(new NpcMoveSpeedEvent(Time, id, st.Current));
                } else if (isPc) {
                    try { Events.Enqueue(new UserStatEvent(Time, PcStat.Read(p.Reader()))); } catch (Exception e) { StatDrops++; LastStatDrop = Ms2.Net.Wire.InboundFault.Describe(p, Profile, e); }
                }
                break;
            }
            case Ms2.Net.Inbound.Buff: {
                // the owner is a PC or an npc (FUN_141bd1200 finds both)
                var b = BuffPacket.Read(p.Reader());
                if (HasObject(b.OwnerObjectId)) Events.Enqueue(new UserBuffEvent(Time, b));
                break;
            }
            case Ms2.Net.Inbound.UserBattle: {
                var b = UserBattle.Read(p.Reader());
                Events.Enqueue(new UserBattleEvent(Time, b.ObjectId, b.Emotion));
                break;
            }
            // FindPCById (OnUserState, OnDeadUser) / FUN_141bd1200 (OnRevival): an id nobody added returns
            case Ms2.Net.Inbound.UserState: {
                var u = UserState.Read(p.Reader());
                if (HasActor(u.ObjectId)) Events.Enqueue(new UserStateEvent(Time, u.ObjectId, u.State));
                break;
            }
            case Ms2.Net.Inbound.DeadUser: {
                var d = DeadUser.Read(p.Reader());
                if (HasActor(d.ObjectId)) Events.Enqueue(new UserDeadEvent(Time, d.ObjectId, d.Flag));
                break;
            }
            case Ms2.Net.Inbound.Revival: {
                var v = Revival.Read(p.Reader());
                if (HasActor(v.ObjectId)) Events.Enqueue(new UserRevivalEvent(Time, v.ObjectId, v.Flag));
                break;
            }
            case Ms2.Net.Inbound.RevivalConfirm: {
                var c = RevivalConfirm.Read(p.Reader());
                if (HasActor(c.ObjectId)) Events.Enqueue(new UserRevivalConfirmEvent(Time, c.ObjectId, c.EndTick, c.Count));
                break;
            }
            case Ms2.Net.Inbound.Tombstone: {
                var u = TombstoneUpdate.Read(p.Reader());
                if (HasActor(u.ObjectId)) Events.Enqueue(new UserTombstoneEvent(Time, u.ObjectId, u.Kind, u.Value, u.Hitter));
                break;
            }
            case Ms2.Net.Inbound.Prestige: {
                // OnPrestige kind 2 (scenestategame.cpp:8829-8836): FindPCById, then the PC's adventure level (vfunc_140,
                // the user block's m_530) for any PC in the field; a PC not here drops it
                if (PrestigeMessage.Read(p.Reader()) is not PrestigeMessage.LevelUp up) break;
                lock (gate) if (actors.TryGetValue(up.ObjectId, out var a) && a.Add?.User != null) a.Add.User.PrestigeLevel = up.Value;
                break;
            }
            case Ms2.Net.Inbound.UserSync:
            case Ms2.Net.Inbound.RideSync: {
                var s = UserSyncIn.Read(p.Reader(), Profile);
                bool ride = op == Ms2.Net.Inbound.RideSync;
                foreach (var r in s.Records) Moved(s.ObjectId, r, false, ride);
                break;
            }
        }
    }

    /// <summary>The recording's own client packets: the local player's movement.</summary>
    public void Outbound(MsbPacket p) {
        if (p.Opcode != (ushort) Ms2.Net.Outbound.UserSync || SelfObjectId == 0) return;
        var o = UserSyncOut.Read(new Maple2.PacketLib.Tools.ByteReader(p.Data), Profile);
        foreach (var (rec, _) in o.Records) Moved(SelfObjectId, rec, true);
    }

    /// <summary>The early copy of another player's record, from a server that agreed on the extension RemoteMotion.</summary>
    public void InboundEarly(RemoteMotionIn m) => Moved(m.ObjectId, m.Record, false, m.Ride, early: true);

    void Moved(int id, StateSync r, bool self, bool ride = false, bool early = false) {
        var pos = r.Position.ToVector3();
        float yaw = r.Rotation2 / 10f;
        lock (gate) {
            if (!actors.TryGetValue(id, out var a)) return;   // a sync for somebody we never saw added
            a.Position = pos; a.YawDegrees = yaw; a.Moves++;
        }
        Events.Enqueue(new UserMovedEvent(Time, id, self, pos, yaw, r) { Ride = ride, Early = early });
    }
}
