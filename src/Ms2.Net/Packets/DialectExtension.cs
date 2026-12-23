using System.Buffers.Binary;

namespace Ms2.Net.Packets;

/// <summary>
/// The packets a server of the extended dialect (<see cref="ServerDialect.Extended"/>) sends beyond the stock opcode table: 0xE000-0xE00E. Only
/// <see cref="RechargeRefund"/> changes game state and <see cref="FieldRewardMessage"/> fills the field rewards window; the others drive that
/// server's own cosmetic or convenience features (channel labels, a fishing effect, a message style, the day cycle light, saved dyes, camera
/// framing, a training dummy, a compass, a fishing bar, a party finder region; 0xE006 and 0xE007 have no handler) and are ignored, as any opcode the profile has no name for.
/// </summary>
public static class DialectExtension
{
    public const ushort First = 0xE000;
    public const ushort Last = 0xE00E;
    /// <summary>The recharge refund (<see cref="RechargeRefund"/>).</summary>
    public const ushort RechargeRefundOp = 0xE009;
    /// <summary>The fields with extra drops (<see cref="FieldRewardMessage"/>).</summary>
    public const ushort FieldRewardsOp = 0xE004;

    /// <summary>True for an opcode of the extended range.</summary>
    public static bool IsExtension(ushort opcode) => opcode is >= First and <= Last;
}

/// <summary>
/// 0xE009 from a server of the extended dialect: give charges back to a recharge skill. Body exactly 12 bytes: i32 skill id (not 0), i32 count
/// (0 or more), i32 floor (0 or more); any other body is malformed and ignored. The used count drops by the count, not below the floor
/// (and never below 0); at 0 used the skill's cooldown ends (SkillCooltimes.Refund applies it).
/// </summary>
public readonly record struct RechargeRefund(int SkillId, int Count, int Floor)
{
    public const int Size = 12;

    /// <summary>The refund of a body, or false when the body is not one (length, a 0 skill or a negative count or floor).</summary>
    public static bool TryRead(ReadOnlySpan<byte> body, out RechargeRefund refund)
    {
        refund = default;
        if (body.Length != Size) return false;
        int skill = BinaryPrimitives.ReadInt32LittleEndian(body);
        int count = BinaryPrimitives.ReadInt32LittleEndian(body[4..]);
        int floor = BinaryPrimitives.ReadInt32LittleEndian(body[8..]);
        if (skill == 0 || count < 0 || floor < 0) return false;
        refund = new RechargeRefund(skill, count, floor);
        return true;
    }

    /// <summary>
    /// Inbound SkillRechargeUses (KMS 0x139, CSceneStateGame::FUN_14173fc40 @0x14173fc40, scenestategame.cpp:8959-8963): i32 skill id, i32
    /// floor, i32 count, so the last two stand the other way round than in 0xE009. The client reads both as unsigned; a negative one is no
    /// count a server means, so it is refused here, as is a body that is too short. Bytes past the three fields are left, as the client leaves them.
    /// </summary>
    public static bool TryReadRechargeUses(ReadOnlySpan<byte> body, out RechargeRefund refund)
    {
        refund = default;
        if (body.Length < Size) return false;
        int skill = BinaryPrimitives.ReadInt32LittleEndian(body);
        int floor = BinaryPrimitives.ReadInt32LittleEndian(body[4..]);
        int count = BinaryPrimitives.ReadInt32LittleEndian(body[8..]);
        if (skill == 0 || count < 0 || floor < 0) return false;
        refund = new RechargeRefund(skill, count, floor);
        return true;
    }

    /// <summary>The used count after the refund: used less the count (at most used), not below the floor.</summary>
    public int UsedAfter(int used) => Math.Max(used - Math.Min(Count, used), Floor);
}
