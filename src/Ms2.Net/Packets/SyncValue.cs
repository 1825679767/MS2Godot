using Maple2.PacketLib.Tools;

namespace Ms2.Net.Packets;

/// <summary>
/// Inbound SyncValue (RecvOp 0x120, GMS2 0x122; the Korean client reads nothing, @0x14173ddf0): the survival skins a player shows
/// (@gms 0x140c2bd20). u8 mode, i32 object id, then mode 0: i32 kind, string value (one skin); mode 1: i32 count, count x (i32 kind,
/// string value), the whole table. Any other mode reads nothing after its byte.
/// </summary>
public sealed record SyncValueMessage(byte Mode, int ObjectId, (int Kind, string Value)[] Values)
{
    public static SyncValueMessage Read(ByteReader r)
    {
        byte mode = r.ReadByte();
        if (mode > 1) return new SyncValueMessage(mode, 0, []);
        int id = r.ReadInt();
        var values = new List<(int, string)>();
        for (int n = mode == 0 ? 1 : r.ReadInt(); n > 0; n--) values.Add((r.ReadInt(), r.ReadString()));
        r.ExpectEnd("SyncValue");
        return new SyncValueMessage(mode, id, values.ToArray());
    }
}
