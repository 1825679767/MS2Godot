using System.Collections.Generic;
using Maple2.PacketLib.Tools;

namespace Ms2.Net.Packets;

/// <summary>One reward of a <see cref="TaskEventMessage"/>: i32 item id, u16 amount.</summary>
public readonly record struct TaskEventItem(int ItemId, int Amount);

/// <summary>
/// Inbound TaskEvent (RecvOp 0xF9, GMS2 0xFB): CSceneStateGame::OnTaskEvent (FUN_141736240 @0x141736240, scenestategame.cpp:9280), the
/// promotion event rewards of Goldus, Pesca, Stefan and the snowman. u8 type (0 = plain item rewards, 1 Goldus, 2 Pesca, 3 Stefan,
/// 4 the running snowman event), i32 id, u16 rank, i32 count, u8 notice, then count x (i32 item id, u16 amount). The client reads the
/// items only with a reward notify on screen and leaves the rest of the packet unread without one; the reader always takes them.
/// </summary>
public sealed record TaskEventMessage(byte Type, int Id, int Rank, int Count, bool Notice, IReadOnlyList<TaskEventItem> Items)
{
    /// <summary>Promotion type 1.</summary>
    public const byte Goldus = 1;
    /// <summary>Promotion type 2.</summary>
    public const byte Pesca = 2;
    /// <summary>Promotion type 3.</summary>
    public const byte Stefan = 3;
    /// <summary>Promotion type 4: the snowman event's (SnowmanContext title).</summary>
    public const byte Snowman = 4;

    public static TaskEventMessage Read(ByteReader r)
    {
        byte type = r.ReadByte();
        int id = r.ReadInt();
        int rank = (ushort)r.ReadShort();
        int count = r.ReadInt();
        bool notice = r.ReadByte() == 1;
        var items = new List<TaskEventItem>((int)System.Math.Min((uint)count, 4096u));
        for (uint i = 0; i < (uint)count; i++) items.Add(new TaskEventItem(ItemReader.Name(r.ReadInt()), (ushort)r.ReadShort()));
        return new TaskEventMessage(type, id, rank, count, notice, items);
    }
}
