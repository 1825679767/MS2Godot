using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>
/// One board cell of the Load message (FUN_140f227a0). KMS: i16 kind, i32 arg, i32 count; a reward cell is kind 10 with the item id
/// in arg. GMS2 (@0x140836760): i16 kind, i32 arg, then the reward of its own, i32 item id, u8 rarity, i32 count; kind 0 is the
/// plain reward cell and kind 10 is not used.
/// </summary>
public sealed record MapleopolyCell(short Kind, int Arg, int Count, int ItemId = 0, byte Rarity = 0)
{
    /// <summary>The KMS kind of a cell that holds an item.</summary>
    public const short ItemKind = 10;
}

/// <summary>
/// Inbound Mapleopoly (RecvOp 0xE5; GMS2 0xE7), UIBlueMarbleGameDialog::vfunc_79 (uibluemarblegamedialog.cpp): u8 kind, then
/// 0 load: i32 position, i32 free dice, i32 consume item id, i32 consume item count, i32 cell count, cells (<see cref="MapleopolyCell"/>);
/// 2 roll: u8 action, i32 position, i32 dice 1, i32 dice 2, i32 free dice;
/// 4 result: i16 action, i32 position, i32 free dice, i32 arg, i32 arg 2;
/// 6 error: u8 result (1 consume fail, 4 dice complete, 5 not complete).
/// Other kinds read nothing. GMS2 (vfunc_79 @0x140835b90) has the reward apart in the cells and in the result, which ends in
/// i32 arg, i32 item id, u8 rarity, i32 count; the other kinds are the same.
/// </summary>
public sealed record MapleopolyMessage(
    byte Kind, int Position, int FreeDice, int ConsumeItemId, int ConsumeItemCount, IReadOnlyList<MapleopolyCell> Cells,
    int Action, int Dice1, int Dice2, int Arg, int Arg2, byte Result, int ItemId = 0, byte Rarity = 0, int ItemCount = 0)
{
    public const byte Load = 0, Roll = 2, ResultKind = 4, Error = 6;

    public static MapleopolyMessage Read(ByteReader r) => Read(r, ProtocolProfile.Kms2525);

    public static MapleopolyMessage Read(ByteReader r, ProtocolProfile profile)
    {
        byte kind = r.ReadByte();
        var m = new MapleopolyMessage(kind, 0, 0, 0, 0, null, 0, 0, 0, 0, 0, 0);
        switch (kind)
        {
            case Load:
            {
                int pos = r.ReadInt(), free = r.ReadInt(), item = r.ReadInt(), itemCount = r.ReadInt();
                int n = r.ReadInt();
                var cells = new List<MapleopolyCell>(Math.Max(0, Math.Min(n, 256)));
                for (int i = 0; i < n; i++)
                {
                    short cell = r.ReadShort();
                    int arg = r.ReadInt();
                    if (!profile.IsGms2) { cells.Add(new MapleopolyCell(cell, arg, r.ReadInt())); continue; }
                    int itemId = r.ReadInt();
                    byte rarity = r.ReadByte();
                    cells.Add(new MapleopolyCell(cell, arg, r.ReadInt(), itemId, rarity));
                }
                return m with { Position = pos, FreeDice = free, ConsumeItemId = item, ConsumeItemCount = itemCount, Cells = cells };
            }
            case Roll:
            {
                int action = r.ReadByte();
                int pos = r.ReadInt(), d1 = r.ReadInt(), d2 = r.ReadInt(), free = r.ReadInt();
                return m with { Action = action, Position = pos, Dice1 = d1, Dice2 = d2, FreeDice = free };
            }
            case ResultKind:
            {
                int action = r.ReadShort();
                int pos = r.ReadInt(), free = r.ReadInt(), a = r.ReadInt();
                m = m with { Action = action, Position = pos, FreeDice = free, Arg = a };
                if (!profile.IsGms2) return m with { Arg2 = r.ReadInt() };
                int itemId = r.ReadInt();
                byte rarity = r.ReadByte();
                return m with { ItemId = itemId, Rarity = rarity, ItemCount = r.ReadInt() };
            }
            case Error: return m with { Result = r.ReadByte() };
            default: return m;
        }
    }
}

/// <summary>
/// Outbound Mapleopoly (SendOp 0x8D; GMS2 0x8E), the board window's requests: u8 0 load (OnLoadInit), u8 1 roll (onDice),
/// u8 3 the move is shown (after onDice's queue), u8 5 + i32 dice 1 + i32 dice 2 the debug roll (onClickDebugDice).
/// </summary>
public sealed record MapleopolyRequest(byte Command, int Dice1 = 0, int Dice2 = 0) : IOutPacket
{
    public const byte LoadCommand = 0, RollCommand = 1, ShownCommand = 3, DebugRollCommand = 5;
    public Outbound Op => Outbound.Mapleopoly;
    public void Write(ByteWriter w)
    {
        w.WriteByte(Command);
        if (Command != DebugRollCommand) return;
        w.WriteInt(Dice1);
        w.WriteInt(Dice2);
    }
}
