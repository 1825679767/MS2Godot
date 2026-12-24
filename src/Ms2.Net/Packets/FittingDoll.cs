using System.Numerics;
using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>
/// Inbound FittingDoll (RecvOp 0x7B, commonfiles/opcodes.h:131; GMS2 0x7D), CSceneStateGame::OnFittingDoll (@0x14172B350,
/// scenestategame.cpp:12129-12253), the fitting doll a home owner places: a u8 mode, then
/// 0 (a doll appears): i32 kind (the doll's object id), i64 instance id, i32, the position and rotation (ReadVector3 each), u8
///   flag; with the flag set an i32 count and per item i32 item id, i64 item uid, u8 slot, i32 rarity and the item body
///   (CItem::ReadFromStream, <see cref="ItemReader.ReadItem(ByteReader, int, int, ProtocolProfile)"/>);
/// 1 (a doll leaves): i32 id;
/// 6 (an item is put on a doll): i64 the doll's uid, i32 item id, i64 item uid, u8 slot, i32 rarity, the item body;
/// 7 (an item is taken off): i64 the doll's uid, u8 slot;
/// 8 (the pose answer): i64 the doll's uid, i32 result (0x17 and 0x18 show the notices 0x86c and 0x86d and pose; 0x19 does
///   not pose; another result is an assertion and poses); read only while client feature 0xd4 is on;
/// 0xb (a refusal): i32 notice id (FUN_14121b840).
/// GMS2 (@0x140c1e760): the slot is its name, a unicode string ("HR"), in all three places.
/// Modes 4 and 5 and any other return with nothing read, so they are null here. The handler never tests for the packet's end.
/// <para>STILL-OPEN: the client returns from modes 0 and 6 without registering the doll or item when the item id has no data
/// (FUN_140523c40 false); a message here is always built.</para>
/// </summary>
public abstract record FittingDollMessage
{
    /// <summary>An item on a doll: mode 0's list and mode 6.</summary>
    public sealed record DollItem(long Uid, byte Slot, EquipItem Item);

    public sealed record Spawn(int Kind, long InstanceId, int Field28, Vector3 Position, Vector3 Rotation, bool HasItems, IReadOnlyList<DollItem> Items) : FittingDollMessage;
    public sealed record Remove(int Id) : FittingDollMessage;
    public sealed record Equip(long DollUid, DollItem Item) : FittingDollMessage;
    public sealed record Unequip(long DollUid, byte Slot) : FittingDollMessage;
    public sealed record Pose(long DollUid, int Result) : FittingDollMessage;
    public sealed record Notice(int Id) : FittingDollMessage;

    public static FittingDollMessage Read(ByteReader r) => Read(r, ProtocolProfile.Kms2525, true);

    public static FittingDollMessage Read(ByteReader r, ProtocolProfile profile, bool poseFeature)
    {
        switch (r.ReadByte())
        {
            case 0:
            {
                int kind = r.ReadInt();
                long instance = r.ReadLong();
                int field28 = r.ReadInt();
                var position = r.ReadVec3();
                var rotation = r.ReadVec3();
                bool has = r.ReadByte() != 0;
                var items = new List<DollItem>();
                if (has)
                {
                    int count = r.ReadInt();
                    for (int i = 0; i < count; i++) items.Add(ReadDollItem(r, profile));
                }
                return new Spawn(kind, instance, field28, position, rotation, has, items);
            }
            case 1: return new Remove(r.ReadInt());
            case 6:
            {
                long doll = r.ReadLong();
                return new Equip(doll, ReadDollItem(r, profile));
            }
            case 7:
            {
                long doll = r.ReadLong();
                return new Unequip(doll, ReadSlot(r, profile));
            }
            case 8:
            {
                if (!poseFeature) return null;
                long doll = r.ReadLong();
                return new Pose(doll, r.ReadInt());
            }
            case 0xb: return new Notice(r.ReadInt());
        }
        return null;
    }

    static byte ReadSlot(ByteReader r, ProtocolProfile profile) =>
        profile.IsGms2 ? (byte)ItemReader.ParseSlotName(r.ReadUnicodeString()) : r.ReadByte();

    // item id, uid, slot, rarity, body (mode 0's loop, scenestategame.cpp:12148-12161; mode 6 reads the uid and body after its own id)
    static DollItem ReadDollItem(ByteReader r, ProtocolProfile profile)
    {
        int id = r.ReadInt();
        long uid = r.ReadLong();
        byte slot = ReadSlot(r, profile);
        int rarity = r.ReadInt();
        var item = ItemReader.ReadItem(r, id, rarity, profile);
        item.Uid = uid;
        return new DollItem(uid, slot, item);
    }
}

/// <summary>
/// Outbound FittingDoll mode 2 (InvenSlot::FUN_141405a60 @0x141405a60, invenslot.cpp:696-704), an inventory item put on the doll
/// being fitted: u8 2, i64 the doll's id, i64 the item's uid, u8 the slot type (the dropped slot, or the item's own when none;
/// 5 or 8 for the item kinds FUN_14053d460 / FUN_14053d2b0 name). The caller checks the item and the doll first.
/// GMS2 (@0x140ab78a0): the slot goes as its name, a unicode string.
/// </summary>
public sealed record FittingDollEquipRequest(long DollId, long ItemUid, byte SlotType) : IProfileOutPacket
{
    public Outbound Op => Outbound.FittingDoll;
    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);
    public void Write(ByteWriter w, ProtocolProfile profile)
    {
        w.WriteByte(2); w.WriteLong(DollId); w.WriteLong(ItemUid);
        if (profile.IsGms2) w.WriteUnicodeString(((EquipSlot)SlotType).ToString());
        else w.WriteByte(SlotType);
    }
}

/// <summary>
/// Outbound FittingDoll mode 3 (UIFittingDollDialog::SendFittingDoll @0x141933390, uifittingdolldialog.cpp:180-193), the dialog's
/// transform: u8 3, i64 the doll being fitted (the dialog's doll id).
/// </summary>
public sealed record FittingDollTransformRequest(long DollId) : IOutPacket
{
    public Outbound Op => Outbound.FittingDoll;
    public void Write(ByteWriter w) { w.WriteByte(3); w.WriteLong(DollId); }
}

/// <summary>
/// Outbound FittingDoll mode 7 (FittingDollSlot, fittingdollslot_2.cpp:355-372), an item taken off the doll: u8 7,
/// i64 the doll's id, u8 the slot.
/// </summary>
public sealed record FittingDollUnequipRequest(long DollId, byte Slot) : IOutPacket
{
    public Outbound Op => Outbound.FittingDoll;
    public void Write(ByteWriter w) { w.WriteByte(7); w.WriteLong(DollId); w.WriteByte(Slot); }
}

/// <summary>
/// Outbound FittingDoll mode 9 (CNetworkService::SendFittingDoll @0x141538a90, networkservice.cpp:520; sent by the
/// destroy-doll-item box, uimessagebox.cpp:1433, and the plot's item lock, mypc.cpp:4116): u8 9, i64 the first (the slot or the
/// plot owner's id), i64 the item's uid.
/// </summary>
public sealed record FittingDollItemRequest(long First, long ItemUid) : IOutPacket
{
    public Outbound Op => Outbound.FittingDoll;
    public void Write(ByteWriter w) { w.WriteByte(9); w.WriteLong(First); w.WriteLong(ItemUid); }
}

/// <summary>
/// Outbound FittingDoll mode 10 (MyPC::FUN_14152f140 @0x14152f140, mypc.cpp:4118-4121), the end of the plot owner's item sweep:
/// u8 10, i64 the owner's id.
/// </summary>
public sealed record FittingDollPlotRequest(long OwnerId) : IOutPacket
{
    public Outbound Op => Outbound.FittingDoll;
    public void Write(ByteWriter w) { w.WriteByte(10); w.WriteLong(OwnerId); }
}
