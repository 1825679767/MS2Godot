// Layouts from the restored client: CSceneStateGame::OnLimitBreak (@0x14173f1a0, scenestategame.cpp:6859, RecvOp LimitBreak),
// the unlimited enchant window's readers FUN_140fb6310 / OnEnchantResult (@0x140fb6b00) and its sends SendLimitBreakMode0
// (@0x140fb7450) / SendLimitBreakMode1 (@0x140fb7570) (uiunlimitedenchantdialog.cpp).
using System.Collections.Generic;
using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>
/// Inbound LimitBreak (OnLimitBreak @0x14173f1a0, only while the window 0x4f97 is loaded): u8 mode, then
/// 0 (the preview, FUN_140fb6310): i64 the item's uid, the ingredients (CIngredientContainer::Read), then the item as it would be
/// after the enchant (a new CItem of the target's id and rarity, ReadFromStream);
/// 1 (the result, OnEnchantResult): i64 the item's uid, then its new body (ReadFromStream into the held item);
/// 2: the error as an unsigned i16 (FUN_140fb6c30).
/// The reader is left on the item body of modes 0 and 1 for the window, which knows the item it reads into.
/// </summary>
public sealed record LimitBreakPacket(byte Mode) {
    public const byte Preview = 0, Result = 1, Error = 2;

    public long Uid { get; init; }
    public IReadOnlyList<EnchantIngredient> Ingredients { get; init; } = System.Array.Empty<EnchantIngredient>();
    public ushort Code { get; init; }

    /// <summary>GMS2 only: the preview's meso price; null on KMS2, whose price is the meso ingredient's.</summary>
    public long? Fee { get; init; }

    public static LimitBreakPacket Read(ByteReader r) => Read(r, ProtocolProfile.Kms2525);

    /// <summary>The packet for a profile: the GMS2 preview (@0x14089fce0) has the i64 meso price between the uid and the ingredients.</summary>
    public static LimitBreakPacket Read(ByteReader r, ProtocolProfile profile) {
        byte mode = r.ReadByte();
        var p = new LimitBreakPacket(mode);
        switch (mode) {
            case Preview: return p with { Uid = r.ReadLong(), Fee = profile?.IsGms2 == true ? r.ReadLong() : null, Ingredients = ItemEnchantMessage.ReadIngredients(r) };
            case Result: return p with { Uid = r.ReadLong() };
            case Error: return p with { Code = (ushort)r.ReadShort() };
            default: return p;
        }
    }

    /// <summary>Modes 0 and 1 carry an item body after the head.</summary>
    public bool HasBody => Mode is Preview or Result;
}

/// <summary>Outbound LimitBreak (SendLimitBreakMode0 / SendLimitBreakMode1): u8 the mode (0 the preview, 1 the enchant), i64 the
/// item's uid.</summary>
public sealed record LimitBreakRequest(byte Mode, long Uid) : IOutPacket {
    public Outbound Op => Outbound.LimitBreak;
    public void Write(ByteWriter w) {
        w.WriteByte(Mode);
        w.WriteLong(Uid);
    }
}
