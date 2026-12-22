using Maple2.PacketLib.Tools;

namespace Ms2.Net.Packets;

/// <summary>
/// Inbound FieldBanner (RecvOp 0x113 KMS / 0x115 GMS2): CSceneStateGame::OnPacket case 0x113 (scenestategame.cpp:1912)
/// -> WorldService::FUN_141bd9c20 (@0x141bd9c20, worldservice_1.cpp:8595-8635).
/// Mode 0 (FUN_141bd9ca0 @0x141bd9ca0): u32 count, then count x (u32 bannerId, bool visible).
/// Mode 1 (FUN_141bd9da0 @0x141bd9da0): u32 bannerId, bool visible.
/// </summary>
public sealed record FieldBannerPacket(byte Mode, IReadOnlyList<(uint BannerId, bool Visible)> Entries)
{
    public static FieldBannerPacket Read(ByteReader r)
    {
        byte mode = r.ReadByte();
        switch (mode)
        {
            case 0:
            {
                int count = r.ReadInt();
                var list = new List<(uint, bool)>(Math.Clamp(count, 0, r.Available / 5));
                for (int i = 0; i < count; i++)
                    list.Add(((uint)r.ReadInt(), r.ReadBool()));
                r.ExpectEnd("FieldBanner mode 0");
                return new FieldBannerPacket(mode, list);
            }
            case 1:
            {
                uint id = (uint)r.ReadInt();
                bool visible = r.ReadBool();
                r.ExpectEnd("FieldBanner mode 1");
                return new FieldBannerPacket(mode, new[] { (id, visible) });
            }
            default:
                // FUN_141bd9c20 only handles 0 and 1; unknown modes leave the body unread
                return new FieldBannerPacket(mode, Array.Empty<(uint, bool)>());
        }
    }
}
