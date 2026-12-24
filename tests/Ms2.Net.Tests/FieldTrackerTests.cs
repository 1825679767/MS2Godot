using Maple2.PacketLib.Tools;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// The tracker's routing of the live field's stat and battle packets: the npc and PC forms of OnStat (the PC's reader is
/// PC::vfunc_90, pc.cpp:1645, not the own player's) and OnUserBattle, which the live head bars hang on. A stat for an id
/// nobody added is dropped, as the client's actor lookup drops it.
/// </summary>
public class FieldTrackerTests {
    static byte[] Bytes(ByteWriter w) => w.Buffer.AsSpan(0, w.Length).ToArray();
    static RawPacket Packet(Inbound op, byte[] body) => new((ushort) op, body);

    /// <summary>A FieldAddUser in the client's layout (the reader of Field.cs decodes to its last byte), a member of the
    /// field with no equips, no buffs and no pet, so the tracker's actor table has the id the stat packets name.</summary>
    static void AddUser(FieldTracker t, int objectId, long characterId, byte[] held = null, byte[] stats = null, byte[] ride = null) {
        var w = new ByteWriter();
        w.WriteInt(objectId);
        // UserBlock (locale KR)
        w.WriteLong(1); w.WriteLong(characterId); w.WriteUnicodeString("Member");
        w.WriteByte(0); w.WriteByte(0); w.WriteLong(0); w.WriteInt(0);
        w.WriteInt(8); w.WriteInt(0); w.WriteInt(0); w.WriteShort(21); w.WriteShort(1);
        w.WriteInt(10); w.WriteInt(100); w.WriteInt(2100); w.WriteInt(1630); w.WriteShort(0);
        w.WriteLong(0); w.WriteLong(0); w.WriteLong(0); w.WriteInt(0);
        w.WriteFloat(0); w.WriteFloat(0); w.WriteFloat(0);
        w.WriteInt(0);
        w.WriteByte(0); w.WriteByte(0); w.WriteByte(0); w.WriteByte(0); w.WriteByte(0); w.WriteByte(0); w.WriteByte(0); w.WriteByte(0);
        w.WriteLong(0); w.WriteInt(0); w.WriteInt(0); w.WriteInt(0);
        w.WriteLong(0); w.WriteUnicodeString(""); w.WriteUnicodeString(""); w.WriteUnicodeString("");
        w.WriteByte(0); w.WriteByte(0);
        for (int i = 0; i < 12; i++) w.WriteInt(0);
        w.WriteUnicodeString(""); w.WriteLong(0);
        w.WriteInt(0); w.WriteByte(0); w.WriteBool(false); w.WriteLong(0); w.WriteInt(0);
        w.WriteInt(0); w.WriteLong(0); w.WriteInt(0); w.WriteLong(0);
        w.WriteInt(0);                                    // LongListB
        w.WriteInt(0);                                    // the second count list
        w.WriteShort(0); w.WriteLong(0);                  // survival level, the last long
        // SkillBook: rank 1, job group 100, no skills
        w.WriteInt(1); w.WriteInt(100); w.WriteByte(0);
        w.WriteFloat(-900); w.WriteFloat(-900); w.WriteFloat(3175);     // position
        w.WriteFloat(0); w.WriteFloat(0); w.WriteFloat(135);            // rotation
        w.WriteByte(0);
        if (stats != null) w.WriteBytes(stats);                         // the stats block
        else { w.WriteByte(0x23); for (int i = 0; i < 3; i++) { w.WriteLong(2100); w.WriteInt(0); w.WriteInt(0); w.WriteInt(0); w.WriteInt(0); } }
        w.WriteBool(false);                                            // in battle
        w.WriteByte(0);
        w.WriteInt(0); w.WriteLong(0); w.WriteLong(0); w.WriteBool(false);   // held cube
        w.WriteInt(0);
        w.WriteByte(0); w.WriteByte(0); w.WriteByte(0); w.WriteByte(0); w.WriteByte(0); w.WriteByte(0); w.WriteByte(0); w.WriteByte(0);   // skin colors
        w.WriteUnicodeString(""); w.WriteBool(ride != null);
        if (ride != null) w.WriteBytes(ride);
        w.WriteInt(0); w.WriteLong(0); w.WriteInt(0); w.WriteInt(0);
        void Block(params byte[] body) { w.WriteBool(false); w.WriteInt(body.Length); w.WriteBytes(body); }
        Block(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0); // equips: none, no skin tabs
        Block(held ?? new byte[] { 0 });                               // the held items: none
        Block(0);                                                      // badges: none
        w.WriteShort(0);                                               // buffs
        w.WriteInt(0); w.WriteInt(0); w.WriteByte(0); w.WriteInt(0); w.WriteByte(0); w.WriteByte(0);
        w.WriteInt(0); w.WriteShort(0); w.WriteBool(false);            // title, insignia, shown
        w.WriteInt(0); w.WriteBool(false);
        w.WriteLong(0); w.WriteInt(0); w.WriteByte(0); w.WriteShort(0);
        t.Inbound(Packet(Inbound.FieldAddUser, Bytes(w)));
    }

    [Test]
    public void AUsersStatBlockMayListItsStats() {
        // PC::vfunc_91 (pc.cpp): a count other than 0x23 is that many (u8 stat, 3 values: i64 for health, i32 for the others)
        var w = new ByteWriter();
        w.WriteByte(2);
        w.WriteByte(PcStat.Health); w.WriteLong(500); w.WriteLong(400); w.WriteLong(300);
        w.WriteByte(PcStat.MovementSpeed); w.WriteInt(130); w.WriteInt(100); w.WriteInt(120);
        var t = new FieldTracker();
        AddUser(t, 77, 2, stats: Bytes(w));
        var user = t.Events.OfType<UserAddedEvent>().Single().User;
        Assert.That(user.Stats, Is.EqualTo(new[] { (500L, 0, 130, 0, 0), (400L, 0, 100, 0, 0), (300L, 0, 120, 0, 0) }));
        Assert.That(user.HeldItems, Is.Not.Null, "the records after the block are read");
    }

    [Test]
    public void AUserOnAnUnknownKindOfMountIsAddedWithoutIt() {
        // ReadRideOnAction (rideonaction.cpp:46) gives null for a type above 3; OnAddUser (scenestategame.cpp:11203-11213) reads on
        var t = new FieldTracker();
        AddUser(t, 77, 2, ride: new byte[] { 9, 0 });
        var user = t.Events.OfType<UserAddedEvent>().Single().User;
        Assert.That(user.Ride, Is.Null);
        Assert.That(user.HeldItems, Is.Not.Null, "the records after the ride are read");
    }

    [Test]
    public void TheEntrysObjectIdMakesTheOwnAddSelf() {
        // a live tracker is made after the entry took the ServerEnter: without its id the own records' owner reads as nobody's
        var t = new FieldTracker();
        t.Entered(77);
        AddUser(t, 77, 2);
        Assert.That(t.SelfObjectId, Is.EqualTo(77));
        Assert.That(t.Events.OfType<UserAddedEvent>().Single().IsSelf, Is.True);
    }

    /// <summary>The held items of a user added with these entries (PCItemCooldowns::ReadFromStream @0x140c860b0, pcitemcooldowns.cpp:45):
    /// u8 count, then i32 id, i64 uid, i16 slot, i32 rarity and the item body.</summary>
    static EquipItem[] Held(int count, params (int Id, short Slot)[] entries) {
        var r = new ByteReader(new byte[400]);
        ItemReader.ReadInventory(r, ProtocolProfile.Kms2525, false);
        int body = r.Position - 18;
        var w = new ByteWriter();
        w.WriteByte((byte) count);
        foreach (var (id, slot) in entries) { w.WriteInt(id); w.WriteLong(id + 1000L); w.WriteShort(slot); w.WriteInt(3); w.WriteBytes(new byte[body]); }
        var t = new FieldTracker();
        AddUser(t, 77, 2, Bytes(w));
        return t.Events.OfType<UserAddedEvent>().Single().User.HeldItems;
    }

    [Test]
    public void HeldItemsGoToTheirSlots() {
        var held = Held(3, (11, 0), (12, 3), (13, 0));
        Assert.That(held.Select(i => i?.Id), Is.EqualTo(new int?[] { 13, null, null, 12 }), "a later entry of a slot replaces the earlier one");
        Assert.That((held[3].Uid, held[3].Rarity), Is.EqualTo((1012L, 3)));
    }

    [Test]
    public void AHeldItemPastTheFourSlotsEndsTheBlock() =>
        Assert.That(Held(3, (11, 1), (12, 4), (13, 2)).Select(i => i?.Id), Is.EqualTo(new int?[] { null, 11, null, null }));

    [Test]
    public void AHeldItemBeforeTheFirstSlotIsRefused() =>
        Assert.Throws<PacketLayoutException>(() => Held(1, (11, -1)));

    [Test]
    public void PlayerStatRoutesToUserStat() {
        var w = new ByteWriter();
        w.WriteInt(77); w.WriteByte(0); w.WriteByte(2);
        w.WriteByte(4); w.WriteLong(1000); w.WriteLong(900); w.WriteLong(650);   // health: total, base, current
        w.WriteByte(7); w.WriteInt(100); w.WriteInt(100); w.WriteInt(40);
        var t = new FieldTracker();
        AddUser(t, 77, 2);
        t.Events.Clear();
        t.Inbound(Packet(Inbound.Stat, Bytes(w)));
        var e = t.Events.Single() as UserStatEvent;
        Assert.That(e, Is.Not.Null);
        Assert.That(e.Stat.ObjectId, Is.EqualTo(77));
        Assert.That(e.Stat.TryGet(PcStat.Health, out long max, out long cur), Is.True);
        Assert.That((max, cur), Is.EqualTo((1000L, 650L)));
        Assert.That(t.StatDrops, Is.EqualTo(0));
    }

    [Test]
    public void ADroppedPlayerStatKeepsItsCause() {
        var w = new ByteWriter();
        w.WriteInt(77); w.WriteByte(0); w.WriteByte(2);
        w.WriteByte(4); w.WriteLong(1000);   // the count names two rows; the body ends inside the first
        var t = new FieldTracker();   // the PC's stat reader is one for both profiles
        AddUser(t, 77, 2);
        t.Events.Clear();
        t.Inbound(Packet(Inbound.Stat, Bytes(w)));
        Assert.That(t.StatDrops, Is.EqualTo(1));
        Assert.That(t.LastStatDrop, Does.Contain("PcStat.Read").And.Contain("(15 bytes)"));
    }

    [Test]
    public void PlayerStatFullBlockRoutesToUserStat() {
        // PC::vfunc_90's 0x23 branch: the block FieldAddUser also carries (the kms2525 server's StatsPacket.Update(entity)
        // broadcast), three stat rows of health and the four speeds
        var w = new ByteWriter();
        w.WriteInt(77); w.WriteByte(0); w.WriteByte(0x23);
        long[] health = { 500, 480, 470 };
        for (int row = 0; row < 3; row++) {
            w.WriteLong(health[row]); w.WriteInt(100 + 10 * row); w.WriteInt(0); w.WriteInt(0); w.WriteInt(0);
        }
        var t = new FieldTracker();
        AddUser(t, 77, 2);
        t.Events.Clear();
        t.Inbound(Packet(Inbound.Stat, Bytes(w)));
        var e = t.Events.Single() as UserStatEvent;
        Assert.That(e, Is.Not.Null);
        Assert.That(e.Stat.TryGet(PcStat.Health, out long max, out long cur), Is.True);
        Assert.That((max, cur), Is.EqualTo((500L, 470L)));       // row 0 is the total, row 2 the current
        Assert.That(e.Stat.TryGet(PcStat.AttackSpeed, out _, out var atk), Is.True);
        Assert.That(atk, Is.EqualTo(120));                        // row 2's attack speed
    }

    [Test]
    public void StatForAnUnknownIdIsDropped() {
        var w = new ByteWriter();
        w.WriteInt(88); w.WriteByte(0); w.WriteByte(0x23);
        for (int row = 0; row < 3; row++) { w.WriteLong(500); w.WriteInt(1); w.WriteInt(2); w.WriteInt(3); w.WriteInt(4); }
        var t = new FieldTracker();
        t.Inbound(Packet(Inbound.Stat, Bytes(w)));
        Assert.That(t.Events, Is.Empty);                        // no actor with that id: OnStat returns
        Assert.That(t.StatDrops, Is.EqualTo(0));
    }

    [Test]
    public void ABuffOfAPcInTheFieldRoutesToItsList() {
        // OnBuff (scenestategame.cpp:7591): FUN_141bd1200 of the owner header's id, nothing when it is not in the field
        static byte[] Remove(int owner) { var w = new ByteWriter(); w.WriteByte(1); w.WriteInt(owner); w.WriteInt(9); w.WriteInt(owner); return Bytes(w); }
        var t = new FieldTracker();
        t.Inbound(Packet(Inbound.Buff, Remove(77)));
        Assert.That(t.Events, Is.Empty);
        AddUser(t, 77, 2);
        t.Events.Clear();
        t.Inbound(Packet(Inbound.Buff, Remove(77)));
        Assert.That(t.Events.Single(), Is.EqualTo(new UserBuffEvent(0, new BuffPacket(BuffPacket.Remove, 77, 9, 77, 0, null, null))));
    }

    [Test]
    public void DeathPacketsRouteForAPcInTheField() {
        // OnUserState / OnDeadUser (FindPCById) and OnRevival (FUN_141bd1200): an id that is not in the field returns
        static byte[] IdByte(int id, byte b) { var w = new ByteWriter(); w.WriteInt(id); w.WriteByte(b); return Bytes(w); }
        var t = new FieldTracker();
        t.Inbound(Packet(Inbound.UserState, IdByte(77, 12)));
        t.Inbound(Packet(Inbound.DeadUser, IdByte(77, 0)));
        t.Inbound(Packet(Inbound.Revival, IdByte(77, 0)));
        Assert.That(t.Events, Is.Empty);
        AddUser(t, 77, 2);
        t.Events.Clear();
        t.Inbound(Packet(Inbound.UserState, IdByte(77, 12)));
        t.Inbound(Packet(Inbound.DeadUser, IdByte(77, 1)));
        t.Inbound(Packet(Inbound.Revival, IdByte(77, 0)));
        Assert.That(t.Events, Is.EqualTo(new ReplayEvent[] { new UserStateEvent(0, 77, 12), new UserDeadEvent(0, 77, true), new UserRevivalEvent(0, 77, 0) }));
    }

    [Test]
    public void TombstoneAndRevivalConfirmRouteForAPcInTheField() {
        // OnTombstone / OnRevivalConfirm (FindPCById): an id that is not in the field returns; any PC in it takes them
        static byte[] Tomb(int id) { var w = new ByteWriter(); w.WriteInt(id); w.WriteByte(1); w.WriteByte(3); w.WriteInt(55); w.WriteByte(0); return Bytes(w); }
        static byte[] Confirm(int id) { var w = new ByteWriter(); w.WriteInt(id); w.WriteInt(9000); w.WriteInt(2); return Bytes(w); }
        var t = new FieldTracker();
        t.Inbound(Packet(Inbound.Tombstone, Tomb(77)));
        t.Inbound(Packet(Inbound.RevivalConfirm, Confirm(77)));
        Assert.That(t.Events, Is.Empty);
        AddUser(t, 77, 2);
        t.Events.Clear();
        t.Inbound(Packet(Inbound.Tombstone, Tomb(77)));
        t.Inbound(Packet(Inbound.RevivalConfirm, Confirm(77)));
        Assert.That(t.Events, Is.EqualTo(new ReplayEvent[] { new UserTombstoneEvent(0, 77, 1, 3, 55), new UserRevivalConfirmEvent(0, 77, 9000, 2) }));
    }

    [Test]
    public void UserBattleRoutesToTheStanceEvent() {
        var w = new ByteWriter();
        w.WriteInt(88); w.WriteByte(1);
        var t = new FieldTracker();
        t.Inbound(Packet(Inbound.UserBattle, Bytes(w)));
        Assert.That(t.Events.Single(), Is.EqualTo(new UserBattleEvent(0, 88, 1)));
    }

    static void AddNpc(FieldTracker t, int objectId) {
        var w = new ByteWriter();
        w.WriteInt(objectId); w.WriteInt(21000001);
        w.WriteFloat(1); w.WriteFloat(2); w.WriteFloat(3);
        w.WriteFloat(0); w.WriteFloat(0); w.WriteFloat(90);
        w.WriteByte(0);                                   // not the single-stat form
        for (int i = 0; i < 3; i++) { w.WriteLong(100); w.WriteInt(10); }
        w.WriteByte(0); w.WriteShort(0); w.WriteLong(0); w.WriteByte(1); w.WriteInt(1); w.WriteInt(0); w.WriteByte(1);
        t.Inbound(Packet(Inbound.FieldAddNpc, Bytes(w)));
    }

    static byte[] Block(int objectId, byte flags) {
        var b = new ByteWriter();
        b.WriteInt(objectId); b.WriteByte(flags);
        b.WriteShort(10); b.WriteShort(20); b.WriteShort(30);   // position
        b.WriteShort(0);                                          // rotation
        b.WriteShort(0); b.WriteShort(0); b.WriteShort(0);       // velocity
        b.WriteShort(100);                                        // animation speed
        b.WriteByte(0); b.WriteShort(1); b.WriteShort(1);        // state, sequence, serial
        return Bytes(b);
    }

    [Test]
    public void NpcControlEmotionBitGivesStanceEventsOnlyOnChanges() {
        var t = new FieldTracker { NpcLayoutOf = _ => default };
        AddNpc(t, 5);
        void Control(params byte[][] blocks) {
            var w = new ByteWriter();
            w.WriteShort((short) blocks.Length);
            foreach (var bl in blocks) { w.WriteShort((short) bl.Length); w.WriteBytes(bl); }
            t.Inbound(Packet(Inbound.NpcControl, Bytes(w)));
        }
        Control(Block(5, 2));              // ApplySyncBlock's emotion bit set: a change from the spawn's 0
        Assert.That(t.Events.OfType<NpcStanceEvent>().Single(), Is.EqualTo(new NpcStanceEvent(0, 5, true)));
        Control(Block(5, 2));              // unchanged: SetEmotion's guard skips it
        Control(Block(5, 0));              // cleared: one change event, out of battle
        Assert.That(t.Events.OfType<NpcStanceEvent>().Last(), Is.EqualTo(new NpcStanceEvent(0, 5, false)));
        Assert.That(t.Events.Count(e => e is NpcStanceEvent), Is.EqualTo(2));
    }

    static byte[] AddPet(int objectId, int ownerId) {
        var w = new ByteWriter();
        w.WriteInt(objectId); w.WriteInt(61000001); w.WriteInt(61000001);  // object id, skin id, npc id
        for (int i = 0; i < 6; i++) w.WriteFloat(i);                       // position, rotation
        w.WriteFloat(1); w.WriteInt(ownerId);                              // scale, owner
        w.WriteByte(35); for (int i = 0; i < 3; i++) { w.WriteLong(100); w.WriteInt(100); }   // stats
        w.WriteLong(5); w.WriteByte(0); w.WriteShort(3); w.WriteShort(1); w.WriteInt(0); w.WriteUnicodeString("");   // uid, u8, level, rank, i32, name
        return Bytes(w);
    }

    [Test]
    public void APetsDamageGoesToItsOwnersRecordUntilThePetIsRemoved() {
        var t = new FieldTracker();
        AddUser(t, 77, 2000);
        t.Inbound(Packet(Inbound.FieldAddPet, AddPet(500, 77)));
        Assert.That((t.PetOwnerOf(500), t.PetOwnerOf(77)), Is.EqualTo((77, 0)), "FieldAddPet: SetOwnerId");
        var m = new BattleRecordManager { Tick = () => 1000, CharacterIdOf = id => t.CharacterIdOf(id), PetOwnerOf = t.PetOwnerOf };
        m.AddPartyMemberRecord(2000);
        m.StartGroup(1);
        m.RecordDamage(500, 9, new[] { new Hit(0, -40) });
        Assert.That(m.GetRecord(1, 2000).Amount(BattleRecord.Dealt), Is.EqualTo(40), "the pet's hit on the owner's record");
        var w = new ByteWriter(); w.WriteInt(500);
        t.Inbound(Packet(Inbound.FieldRemovePet, Bytes(w)));
        Assert.That(t.PetOwnerOf(500), Is.Zero, "FieldRemovePet");
        m.RecordDamage(500, 9, new[] { new Hit(0, -40) });
        Assert.That(m.GetRecord(1, 2000).Amount(BattleRecord.Dealt), Is.EqualTo(40), "a removed pet credits no one");
    }

    static byte[] AddPet(int objectId, int skinId, int npcId, float scale, int ownerId, byte talkable) {
        var w = new ByteWriter();
        w.WriteInt(objectId); w.WriteInt(skinId); w.WriteInt(npcId);
        w.WriteFloat(100); w.WriteFloat(200); w.WriteFloat(300); w.WriteFloat(0); w.WriteFloat(0); w.WriteFloat(45);
        w.WriteFloat(scale); w.WriteInt(ownerId);
        w.WriteByte(35); for (int i = 0; i < 3; i++) { w.WriteLong(900 + i); w.WriteInt(10); }
        w.WriteLong(1234); w.WriteByte(talkable); w.WriteShort(7); w.WriteShort(2); w.WriteInt(0); w.WriteUnicodeString("Pet");
        return Bytes(w);
    }

    /// <summary>
    /// OnFieldAddPet (scenestategame.cpp:9682-9710): a CPet is a CNpc of the skin id, in the npc map FindNpcById reads
    /// (worldservice_1.cpp:6176-6194), so the field gets an npc add of the skin's row and NpcControl moves it.
    /// </summary>
    [Test]
    public void AFieldPetIsAnNpcOfItsSkinThatNpcControlMoves() {
        var t = new FieldTracker { NpcLayoutOf = _ => default };
        t.Inbound(Packet(Inbound.FieldAddPet, AddPet(600, 61100010, 61100020, 1.5f, 0, 1)));
        var add = t.Events.OfType<NpcAddedEvent>().Single();
        Assert.That((add.Npc.ObjectId, add.Npc.NpcId, add.Npc.Talkable, add.Npc.Level, add.Npc.MaidUid, add.Npc.Rotation.Z),
            Is.EqualTo((600, 61100010, true, 7, 1234L, 45f)), "the npc of the skin id, with OnFieldAddNpc's setters' values");
        Assert.That(add.Npc.Position, Is.EqualTo(new System.Numerics.Vector3(100, 200, 300)));
        Assert.That(add.Npc.Stats[2].Health, Is.EqualTo(902L));
        Assert.That((add.Pet.ObjectId, add.Pet.NpcId), Is.EqualTo((600, 61100020)), "the event keeps the pet");
        Assert.That((t.HasObject(600), t.NpcIdOf(600), t.PetOwnerOf(600)), Is.EqualTo((true, 61100010, 0)), "a wild pet: no owner");

        var w = new ByteWriter();
        var bl = Block(600, 0);
        w.WriteShort(1); w.WriteShort((short) bl.Length); w.WriteBytes(bl);
        t.Inbound(Packet(Inbound.NpcControl, Bytes(w)));
        Assert.That(t.Events.OfType<NpcMovedEvent>().Single().Sync.ObjectId, Is.EqualTo(600), "NpcControl's FindNpcById finds the pet");
        Assert.That(t.NpcSnapshot().Single().Moves, Is.EqualTo(1));
    }

    /// <summary>OnSyncPetTamingPoint (scenestategame.cpp:4068, @0x14171a5f0): i32 pet id, i32 tamer, i32 point read unsigned;
    /// FindPetById, so only a field pet's id gives the tamer and point (both servers write the same 12 bytes).</summary>
    [Test]
    public void SyncPetTamingPointGoesToAFieldPetOnly() {
        var t = new FieldTracker { NpcLayoutOf = _ => default };
        AddNpc(t, 5);
        t.Inbound(Packet(Inbound.FieldAddPet, AddPet(600, 61100010, 61100020, 1f, 0, 0)));
        void Sync(int id, int kind, int point) {
            var w = new ByteWriter(); w.WriteInt(id); w.WriteInt(kind); w.WriteInt(point);
            t.Inbound(Packet(Inbound.SyncPetTamingPoint, Bytes(w)));
        }
        Sync(5, 77, 300);
        Assert.That(t.Events.OfType<PetTamingEvent>(), Is.Empty, "a plain npc is no pet: FindPetById finds nothing");
        Sync(600, 77, 300);
        Sync(600, 77, -1);
        Assert.That(t.Events.OfType<PetTamingEvent>(), Is.EqualTo(new[] {
            new PetTamingEvent(0, 600, 77, 300), new PetTamingEvent(0, 600, 77, 4294967295L) }), "the point is read unsigned");
        var r = new ByteReader(new byte[] { 1, 0, 0, 0, 2, 0, 0, 0, 0x10, 0x27, 0, 0, 9 });
        Assert.Throws<PacketLayoutException>(() => Ms2.Net.Packets.SyncPetTamingPoint.Read(r), "the whole body: a trailing byte is an error");
    }

    /// <summary>OnFieldRemovePet (scenestategame.cpp:9614-9620): FindPetById, so only a pet's id removes an object.</summary>
    [Test]
    public void FieldRemovePetRemovesOnlyAPet() {
        var t = new FieldTracker { NpcLayoutOf = _ => default };
        AddNpc(t, 5);
        t.Inbound(Packet(Inbound.FieldAddPet, AddPet(600, 61100010, 61100020, 1f, 77, 0)));
        void Remove(int id) { var w = new ByteWriter(); w.WriteInt(id); t.Inbound(Packet(Inbound.FieldRemovePet, Bytes(w))); }
        Remove(5);
        Assert.That(t.Events.OfType<NpcRemovedEvent>(), Is.Empty, "a plain npc is no pet: FindPetById finds nothing");
        Assert.That(t.HasObject(5), Is.True);
        Remove(600);
        Assert.That(t.Events.OfType<NpcRemovedEvent>().Single(), Is.EqualTo(new NpcRemovedEvent(0, 600, false) { Pet = true }));
        Assert.That((t.HasObject(600), t.PetOwnerOf(600)), Is.EqualTo((false, 0)));
        Remove(600);
        Assert.That(t.Events.OfType<NpcRemovedEvent>().Count(), Is.EqualTo(1), "a second remove finds no pet");
    }

    /// <summary>OnPlayNpcSound (scenestategame.cpp:7302): an npc's object id and a voice name, on each profile's own number;
    /// queued behind the npc's add.</summary>
    [TestCase(false, (ushort) 0x95), TestCase(true, (ushort) 0x97)]
    public void AnNpcSoundIsQueuedBehindItsNpcsAdd(bool gms2, ushort number) {
        var profile = gms2 ? ProtocolProfile.Gms2 : ProtocolProfile.Kms2525;
        Assert.That(profile.Number(Inbound.PlayNpcSound), Is.EqualTo(number));
        var t = new FieldTracker { NpcLayoutOf = _ => default };
        AddNpc(t, 5);
        t.Profile = profile;
        var w = new ByteWriter();
        w.WriteInt(5); w.WriteUnicodeString("ko/Npc/01000022");
        t.Inbound(new RawPacket(number, Bytes(w)));
        Assert.That(t.Events.Select(e => e.GetType().Name), Is.EqualTo(new[] { nameof(NpcAddedEvent), nameof(NpcSoundEvent) }));
        Assert.That(t.Events.OfType<NpcSoundEvent>().Single().Sound, Is.EqualTo(new Ms2.Net.Packets.NpcSound(5, "ko/Npc/01000022")));
        var longer = new ByteWriter();
        longer.WriteInt(5); longer.WriteUnicodeString("a"); longer.WriteByte(0);
        Assert.Throws<PacketLayoutException>(() => Ms2.Net.Packets.NpcSound.Read(new ByteReader(Bytes(longer))), "the whole body");
    }

    /// <summary>SetScaleAC only when the packet's scale is not nearly 1 (scenestategame.cpp:9701-9702), else the row's scale.</summary>
    [Test]
    public void APetsScaleReplacesTheRowsOnlyWhenNotOne() {
        static FieldAddPet Pet(float scale) => FieldAddPet.Read(new ByteReader(AddPet(1, 2, 3, scale, 0, 0)));
        Assert.That(Pet(1f).ScaleAc(0.8f), Is.EqualTo(0.8f));
        Assert.That(Pet(1.0000001f).ScaleAc(0.8f), Is.EqualTo(0.8f), "nearly 1 (closer than 1e-6)");
        Assert.That(Pet(1.5f).ScaleAc(0.8f), Is.EqualTo(1.5f));
        Assert.That(Pet(0.5f).ScaleAc(0.8f), Is.EqualTo(0.5f));
    }

    [Test]
    public void ThePetOpcodesFollowTheRecvOpTable() {
        Assert.That(((int) Inbound.FieldAddPet, (int) Inbound.FieldRemovePet), Is.EqualTo((0x5A, 0x5B)));
    }

    [Test]
    public void AMagicTargetPacketIsQueuedForAnyOwner() {
        // mode 0 (FUN_14171c1d0) names no hit targets, only the magics' records; an npc owner's as a player's
        var w = new ByteWriter();
        w.WriteByte(0); w.WriteLong(0x55); w.WriteInt(50000225); w.WriteInt(40057001); w.WriteShort(1); w.WriteByte(1); w.WriteByte(0);
        w.WriteShort(10); w.WriteShort(20); w.WriteShort(30); w.WriteFloat(0); w.WriteFloat(-1); w.WriteFloat(0); w.WriteByte(1);
        w.WriteByte(1); w.WriteLong(0); w.WriteLong(2); w.WriteInt(0); w.WriteByte(0); w.WriteByte(0);
        var t = new FieldTracker();
        t.Inbound(Packet(Inbound.SkillDamage, Bytes(w)));
        var e = t.Events.Single() as SkillDamageEvent;
        Assert.That((e?.Damage.Mode, e?.Damage.OwnerId, e?.Damage.Motion, e?.Damage.FromServer, e?.Damage.Projectiles?.Count),
            Is.EqualTo(((byte?) 0, (int?) 50000225, (byte?) 1, (bool?) true, (int?) 1)));
    }

    [Test]
    public void AGrabReleasePacketWithNoTargetsIsQueued() {
        // mode 7 (FUN_14171e860, scenestategame.cpp:7127-7143) names the grabber and the PCs it lets go, no hit targets
        var w = new ByteWriter();
        w.WriteByte(7); w.WriteInt(50000277); w.WriteInt(2); w.WriteInt(11); w.WriteInt(12);
        var t = new FieldTracker();
        t.Inbound(Packet(Inbound.SkillDamage, Bytes(w)));
        var e = t.Events.Single() as SkillDamageEvent;
        Assert.That((e?.Damage.Mode, e?.Damage.TargetId), Is.EqualTo(((byte?) 7, (int?) 50000277)));
        Assert.That(e?.Damage.Released, Is.EqualTo(new[] { 11, 12 }));
    }

    [Test]
    public void ARecoveryDamagePacketWithNoTargetsIsQueued() {
        // mode 4 (FUN_14171d820) names no hit targets, only the owner its numbers go on
        var w = new ByteWriter();
        w.WriteByte(4); w.WriteInt(31); w.WriteInt(77); w.WriteInt(0); w.WriteInt(120); w.WriteInt(0); w.WriteInt(0); w.WriteByte(1);
        var t = new FieldTracker();
        t.Inbound(Packet(Inbound.SkillDamage, Bytes(w)));
        var e = t.Events.Single() as SkillDamageEvent;
        Assert.That((e?.Damage.Mode, e?.Damage.OwnerId, e?.Damage.Value1), Is.EqualTo(((byte?) 4, (int?) 77, (long?) 120)));
    }

    [Test]
    public void ALinkMagicPacketWithNoTargetsIsQueued() {
        // mode 8 (FUN_14171e9a0, scenestategame.cpp:7149-7181) names no hit targets: the tag, create, and when created the
        // skill, level, owner and caster; the destroy is the tag alone
        var w = new ByteWriter();
        w.WriteByte(8); w.WriteLong(0x1234); w.WriteByte(1); w.WriteInt(50101800); w.WriteShort(1); w.WriteInt(31); w.WriteInt(77);
        w.WriteByte(8); w.WriteLong(0x1234); w.WriteByte(0);
        var t = new FieldTracker();
        var b = Bytes(w);
        t.Inbound(Packet(Inbound.SkillDamage, b[..24]));
        t.Inbound(Packet(Inbound.SkillDamage, b[24..]));
        var e = t.Events.Cast<SkillDamageEvent>().Select(x => x.Damage).ToList();
        Assert.That(e.Select(d => (d.Mode, d.CastUid, d.Create, d.SkillId, d.Level, d.OwnerId, d.CasterId)),
            Is.EqualTo(new[] { ((byte) 8, 0x1234L, true, 50101800, (short) 1, 31, 77), ((byte) 8, 0x1234L, false, 0, (short) 0, 0, 0) }));
    }
    /// <summary>
    /// A region's last damage and its removal often come in one burst (the server sends the damage, then mode 1). The client
    /// runs both in its packet switch in that order (scenestategame.cpp:1528, :1537), so OnRegionSkillDamage (:7766) still
    /// finds the region skill object whose skill and level its record takes; OnRegionSkill mode 1 (@0x141720e50, :7740-7742)
    /// then removes it. The tracker queues the removal behind the damage, so the drain sees the same order.
    /// </summary>
    [Test]
    public void ARegionsRemovalIsQueuedBehindItsDamage() {
        var add = new ByteWriter();
        add.WriteByte(0); add.WriteInt(50000144); add.WriteInt(10000001); add.WriteInt(0); add.WriteByte(1);
        add.WriteFloat(3600); add.WriteFloat(-7050); add.WriteFloat(2700); add.WriteInt(10600052); add.WriteShort(4); add.WriteFloat(0); add.WriteFloat(0);
        var hit = new ByteWriter();
        hit.WriteByte(5); hit.WriteLong(0x77); hit.WriteInt(10000001); hit.WriteInt(50000144); hit.WriteByte(0); hit.WriteByte(1);
        hit.WriteInt(50000143); hit.WriteByte(1); hit.WriteShort(0); hit.WriteShort(0); hit.WriteShort(0);
        hit.WriteFloat(0); hit.WriteFloat(1); hit.WriteFloat(0); hit.WriteByte(1); hit.WriteLong(31);
        var remove = new ByteWriter();
        remove.WriteByte(1); remove.WriteInt(50000144);
        var t = new FieldTracker();
        t.Inbound(Packet(Inbound.RegionSkill, Bytes(add)));
        t.Inbound(Packet(Inbound.SkillDamage, Bytes(hit)));
        t.Inbound(Packet(Inbound.RegionSkill, Bytes(remove)));
        var events = t.Events.ToArray();
        Assert.That(events.Select(e => e.GetType().Name), Is.EqualTo(new[] { "SkillDamageEvent", "RegionSkillRemovedEvent" }));
        Assert.That(((SkillDamageEvent) events[0]).Damage.RegionId, Is.EqualTo(50000144));
        Assert.That(events[1] is RegionSkillRemovedEvent { RegionId: 50000144 }, Is.True);
    }
}
