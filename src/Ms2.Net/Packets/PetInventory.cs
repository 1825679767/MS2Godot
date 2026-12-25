// Layouts from the restored client's CSceneStateGame::OnPetInventory (scenestategame.cpp:2615-2727, @0x1417132b0) and the bag
// sends of CPetInventory (petmanager.cpp:476-590).
using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>
/// Inbound 0xCE (RecvOp::PetInventory): the summoned pet's bag, by the mode byte. An item record is i32 id, i64 uid, i16 slot,
/// i32 rarity, then the item body (the client's local is named amount, but it goes to SetSlot). An id the item data does not
/// know fails the client's create (FUN_140523c40): no body is read, so the rest of the packet is not read either.
/// </summary>
public abstract record PetInventoryMessage {
    /// <summary>Mode 6: CPetInventory::ResetSlots.</summary>
    public sealed record Reset : PetInventoryMessage;
    /// <summary>Mode 4: u16 n item records, each added (AddItem) with its new mark cleared.</summary>
    public sealed record Load(IReadOnlyList<EquipItem> Items) : PetInventoryMessage;
    /// <summary>Mode 0: one item record, added.</summary>
    public sealed record Add(EquipItem Item) : PetInventoryMessage;
    /// <summary>Mode 1: i64 uid, taken out.</summary>
    public sealed record Remove(long Uid) : PetInventoryMessage;
    /// <summary>Mode 2: i64 uid, i32 amount (SetCountClamped).</summary>
    public sealed record Update(long Uid, int Amount) : PetInventoryMessage;
    /// <summary>Mode 3: two (i64 uid, i16 slot) entries, each the item that now sits in that slot; uid 0 for an emptied slot.</summary>
    public sealed record Move(long UidA, short SlotA, long UidB, short SlotB) : PetInventoryMessage;
    public sealed record Other(int Mode) : PetInventoryMessage;

    public static PetInventoryMessage Read(ByteReader r) => Read(r, ProtocolProfile.Kms2525);

    /// <summary>The read for <paramref name="profile"/>. The GMS2 server's add record carries one unicode string after the
    /// rarity (as its item inventory add does), which is skipped; its load records do not.</summary>
    public static PetInventoryMessage Read(ByteReader r, ProtocolProfile profile) {
        int mode = r.ReadByte();
        PetInventoryMessage m;
        switch (mode) {
            case 6: m = new Reset(); break;
            case 4: {
                int n = (ushort) r.ReadShort();
                var l = new List<EquipItem>(n);
                for (int i = 0; i < n; i++) l.Add(ItemReader.ReadInventory(r, profile, false));
                m = new Load(l); break;
            }
            case 0: {
                m = new Add(ItemReader.ReadInventory(r, profile, true)); break;
            }
            case 1: m = new Remove(r.ReadLong()); break;
            case 2: m = new Update(r.ReadLong(), r.ReadInt()); break;
            case 3: {
                long ua = r.ReadLong(); short sa = r.ReadShort(); long ub = r.ReadLong(); short sb = r.ReadShort();
                m = new Move(ua, sa, ub, sb); break;
            }
            default: return new Other(mode);
        }
        r.ExpectEnd("PetInventory " + mode);
        return m;
    }
}

/// <summary>Outbound RequestPetInventory u8 0 + i64 uid + i16 slot + i32 count: an inventory item into the pet's bag.
/// CPetInventory::SendRequestPetInventoryMode0 @0x140c88200 (petmanager.cpp:497-530); the checks are the caller's.</summary>
public sealed record PetInventoryPutRequest(long ItemUid, short Slot, int Count) : IOutPacket
{
    public const byte Mode = 0;

    public Outbound Op => Outbound.RequestPetInventory;

    public void Write(ByteWriter w)
    {
        w.WriteByte(Mode);
        w.WriteLong(ItemUid);
        w.WriteShort(Slot);
        w.WriteInt(Count);
    }
}

/// <summary>Outbound RequestPetInventory u8 1 + i64 uid + i16 slot + i32 count: a pet bag item back into the inventory slot.
/// CPetInventory::SendRequestPetInventoryMode1 @0x140c88590 (petmanager.cpp:532-544).</summary>
public sealed record PetInventoryTakeRequest(long ItemUid, short Slot, int Count) : IOutPacket
{
    public const byte Mode = 1;

    public Outbound Op => Outbound.RequestPetInventory;

    public void Write(ByteWriter w)
    {
        w.WriteByte(Mode);
        w.WriteLong(ItemUid);
        w.WriteShort(Slot);
        w.WriteInt(Count);
    }
}

/// <summary>Outbound RequestPetInventory u8 3 + i64 uid + i16 slot: a pet bag item to another bag slot.
/// CPetInventory::SendRequestPetInventoryMode3 @0x140c88160 (petmanager.cpp:487-495).</summary>
public sealed record PetInventoryMoveRequest(long ItemUid, short Slot) : IOutPacket
{
    public const byte Mode = 3;

    public Outbound Op => Outbound.RequestPetInventory;

    public void Write(ByteWriter w)
    {
        w.WriteByte(Mode);
        w.WriteLong(ItemUid);
        w.WriteShort(Slot);
    }
}
