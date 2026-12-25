// Inbound 0xA5 PcBangBonus (GMS2 0xA7): UIPcBangDialog::OnPacket (@0x141323f40, uipcbangdialog.cpp:269).
// Outbound 0x67 PcBangBonus (GMS2 0x68): UIPcBangDialog (uipcbangdialog.cpp:257, 389, 581, 699), UIUpperHudDialog (uiupperhuddialog.cpp:499).
using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

public enum PcBangBonusKind
{
    Unknown,
    Info,
    Played,
    Reward,
    Status,
    Notice,
}

/// <summary>ItemGiftPcBang (uipcbangdialog.cpp:304): ItemEntity (itemId, rank, count, 4 bools) + i32 giftId.</summary>
public sealed record PcBangGiftItem(int ItemId, short Rank, int Count, int GiftId);

/// <summary>PlayBonusItemGift (uipcbangdialog.cpp:297): ItemGiftPcBang + i32 requiredTimeMs + i32 extra.</summary>
public sealed record PcBangPlayBonus(int ItemId, short Rank, int Count, int GiftId, int RequiredTimeMs, int Extra)
{
    /// <summary>PlayBonusItemGift::GetMinutes (uipcbangdialog.cpp:509): requiredTimeMs / 60000.</summary>
    public int Minutes => RequiredTimeMs / 60000;
}

/// <summary>
/// Inbound 0xA5 / GMS2 0xA7 (UIPcBangDialog::OnPacket, uipcbangdialog.cpp:269):
/// 0 = Info (grade, startTick, playTimeMs, claimedBits, buffId, playBonus[], gifts[], bool show);
/// 1 = Played (u8 index, u8 claimedBits);
/// 2 = Reward (i32 giftId);
/// 3 = Status (grade, startTick, playTimeMs, claimedBits);
/// 5 = Notice (u8 code: 1 = not PC bang 0xad3, 4 = tutorial 0xad2).
/// The global client (0x140a46260, 0x140a46410) has an i32 count of the bonuses received in place of the claimedBits; it is kept as
/// that many low bits, the bonuses being received in order.
/// </summary>
public sealed record PcBangBonus(
    PcBangBonusKind Kind,
    byte Mode,
    byte Grade,
    int StartTick,
    int PlayTimeMs,
    byte ReceivedBits,
    int BuffId,
    IReadOnlyList<PcBangPlayBonus> PlayBonuses,
    IReadOnlyList<PcBangGiftItem> Gifts,
    bool Show,
    byte PlayedIndex,
    int RewardGiftId,
    byte NoticeCode)
{
    static readonly IReadOnlyList<PcBangPlayBonus> NoPlay = Array.Empty<PcBangPlayBonus>();
    static readonly IReadOnlyList<PcBangGiftItem> NoGifts = Array.Empty<PcBangGiftItem>();

    static byte ReadReceived(ByteReader r, ProtocolProfile profile)
    {
        if (profile?.IsGms2 != true) return r.ReadByte();
        int count = r.ReadInt();
        return (byte)((1 << Math.Clamp(count, 0, 8)) - 1);
    }

    public static PcBangBonus Read(ByteReader r, ProtocolProfile profile)
    {
        byte mode = r.ReadByte();
        switch (mode)
        {
            case 0:
            {
                byte grade = r.ReadByte();
                int startTick = r.ReadInt();
                int playMs = r.ReadInt();
                byte bits = ReadReceived(r, profile);
                int buffId = r.ReadInt();
                int bonusCount = r.ReadInt();
                if (bonusCount < 0 || bonusCount > r.Available / 26)
                    throw new InvalidDataException($"PcBangBonus playBonus count {bonusCount}");
                var bonuses = new PcBangPlayBonus[bonusCount];
                for (int i = 0; i < bonusCount; i++)
                {
                    var (itemId, rank, count) = ReadItemEntity(r);
                    int giftId = r.ReadInt();
                    int reqMs = r.ReadInt();
                    int extra = r.ReadInt();
                    bonuses[i] = new PcBangPlayBonus(itemId, rank, count, giftId, reqMs, extra);
                }
                int giftCount = r.ReadInt();
                if (giftCount < 0 || giftCount > r.Available / 18)
                    throw new InvalidDataException($"PcBangBonus gifts count {giftCount}");
                var gifts = new PcBangGiftItem[giftCount];
                for (int i = 0; i < giftCount; i++)
                {
                    var (itemId, rank, count) = ReadItemEntity(r);
                    int giftId = r.ReadInt();
                    gifts[i] = new PcBangGiftItem(itemId, rank, count, giftId);
                }
                bool show = r.ReadByte() != 0;
                r.ExpectEnd("PcBangBonus info");
                return new PcBangBonus(PcBangBonusKind.Info, mode, grade, startTick, playMs, bits, buffId, bonuses, gifts, show, 0, 0, 0);
            }
            case 1:
            {
                byte index = r.ReadByte();
                byte bits = ReadReceived(r, profile);
                r.ExpectEnd("PcBangBonus played");
                return new PcBangBonus(PcBangBonusKind.Played, mode, 0, 0, 0, bits, 0, NoPlay, NoGifts, false, index, 0, 0);
            }
            case 2:
            {
                int giftId = r.ReadInt();
                r.ExpectEnd("PcBangBonus reward");
                return new PcBangBonus(PcBangBonusKind.Reward, mode, 0, 0, 0, 0, 0, NoPlay, NoGifts, false, 0, giftId, 0);
            }
            case 3:
            {
                byte grade = r.ReadByte();
                int startTick = r.ReadInt();
                int playMs = r.ReadInt();
                byte bits = ReadReceived(r, profile);
                r.ExpectEnd("PcBangBonus status");
                return new PcBangBonus(PcBangBonusKind.Status, mode, grade, startTick, playMs, bits, 0, NoPlay, NoGifts, false, 0, 0, 0);
            }
            case 5:
            {
                byte code = r.ReadByte();
                r.ExpectEnd("PcBangBonus notice");
                return new PcBangBonus(PcBangBonusKind.Notice, mode, 0, 0, 0, 0, 0, NoPlay, NoGifts, false, 0, 0, code);
            }
            default:
                return new PcBangBonus(PcBangBonusKind.Unknown, mode, 0, 0, 0, 0, 0, NoPlay, NoGifts, false, 0, 0, 0);
        }
    }

    static (int ItemId, short Rank, int Count) ReadItemEntity(ByteReader r)
    {
        int itemId = ItemReader.Name(r.ReadInt());
        short rank = r.ReadShort();
        int count = r.ReadInt();
        r.ReadBool(); r.ReadBool(); r.ReadBool(); r.ReadBool();
        return (itemId, rank, count);
    }
}

/// <summary>
/// Outbound 0x67 / GMS2 0x68 (SendOp::PcBangBonus):
/// mode 0 (bool show) = request info (UIUpperHudDialog::SendPcBangBonus show=true, OnResetBonus show=false);
/// mode 1 (u8 index) = claim play-time bonus row (OnClickItemGet, uipcbangdialog.cpp:581);
/// mode 2 (i32 giftId) = receive daily gift (onClickReceive, uipcbangdialog.cpp:257);
/// mode 3 = request info on dialog load (RequestInfo, uipcbangdialog.cpp:699).
/// </summary>
public sealed record PcBangBonusRequest(byte Mode, bool Show = false, byte RowIndex = 0, int GiftId = 0) : IOutPacket
{
    public Outbound Op => Outbound.PcBangBonus;

    public static PcBangBonusRequest Request(bool show) => new(0, Show: show);
    public static PcBangBonusRequest ClaimPlayBonus(byte rowIndex) => new(1, RowIndex: rowIndex);
    public static PcBangBonusRequest ReceiveGift(int giftId) => new(2, GiftId: giftId);
    public static PcBangBonusRequest Load() => new(3);

    public void Write(ByteWriter w)
    {
        w.WriteByte(Mode);
        switch (Mode)
        {
            case 0: w.WriteBool(Show); break;
            case 1: w.WriteByte(RowIndex); break;
            case 2: w.WriteInt(GiftId); break;
        }
    }
}
