using Maple2.PacketLib.Tools;

namespace Ms2.Net.Packets;

/// <summary>
/// AccountBlockInfo::Read (@0x140268750, unit_140268010_sharedstatemap.cpp:162): i64 id (m_nId), i32 kind (m_nKind),
/// i64 m_n18, the reason (m_strReason), i64 start (m_nStart) and i64 expiry (m_nExpiry), both server times.
/// </summary>
public sealed record AccountBlock(long Id, int Kind, long Unknown18, string Reason, long Start, long Expiry)
{
    public static AccountBlock Read(ByteReader r)
    {
        long id = r.ReadLong();
        int kind = r.ReadInt();
        long n18 = r.ReadLong();
        string reason = r.ReadUnicodeString();
        long start = r.ReadLong();
        return new AccountBlock(id, kind, n18, reason, start, r.ReadLong());
    }

    /// <summary>The log text leaves the reason out.</summary>
    public override string ToString() => $"AccountBlock {{ Id = {Id}, Kind = {Kind}, Start = {Start}, Expiry = {Expiry} }}";
}

/// <summary>
/// AdminBlock (RecvOp 0x62, GMS2 0x64): CSceneStateGame::OnAdminBlock @0x141721c90 runs CBlockManager::OnBlockPacket
/// (@0x140a2f730, blockmanager.cpp:85), a u8 op: 0 the blocks (i32 count, the AccountBlockInfo records), 1 one removed
/// (i64 id), 2 a new expiry (an i64 id the client keeps as an i32, i32 type, i64 expiry, i32 delta). Another op reads nothing.
/// </summary>
public abstract record AdminBlockPacket
{
    public sealed record Blocks(AccountBlock[] Records) : AdminBlockPacket
    {
        public override string ToString() => $"Blocks {{ Count = {Records.Length} }}";
    }
    public sealed record Removed(long Id) : AdminBlockPacket;
    /// <summary>Op 2: <see cref="Id"/> is (int)ReadLong (blockmanager.cpp:127), widened again for SetExpiry.</summary>
    public sealed record Expiry(long Id, int Type, long NewExpiry, int Delta) : AdminBlockPacket;
    public sealed record Other(byte Op) : AdminBlockPacket;

    public static AdminBlockPacket Read(ByteReader r)
    {
        byte op = r.ReadByte();
        switch (op)
        {
            case 0:
            {
                int n = r.ReadInt();
                var list = new System.Collections.Generic.List<AccountBlock>();
                for (int i = 0; i < n; i++) list.Add(AccountBlock.Read(r));    // a count below 1 reads none (the signed loop)
                return new Blocks(list.ToArray());
            }
            case 1: return new Removed(r.ReadLong());
            case 2:
            {
                long id = (int) r.ReadLong();
                int type = r.ReadInt();
                long expiry = r.ReadLong();
                return new Expiry(id, type, expiry, r.ReadInt());
            }
            default: return new Other(op);
        }
    }
}
