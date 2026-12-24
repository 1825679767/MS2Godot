using Maple2.PacketLib.Tools;

namespace Ms2.Net.Packets;

/// <summary>
/// Inbound 0xEF of the global client, read by its platform class (GMS2 @0x1406a2dc0, ms2clientplatformnexonamerica); the Chinese
/// platform reads the same number as <see cref="SteamCashShop"/>. u8 kind, then 0 = i64 the merat balance, i64 its change (no bool in
/// front); 3 = i64 cash, i64 merat for the checkout window; 4 opens the cash shop and 5 closes it, with no body; 7 = the checkout's
/// address as a narrow string. The checkout is a web shop of the closed service: only kind 0 is acted on, the others are read by kind.
/// </summary>
public sealed record NexonCashMessage(byte Kind, long Balance = 0, long Delta = 0)
{
    public const byte MeratBalance = 0;

    public static NexonCashMessage Read(ByteReader r)
    {
        byte kind = r.ReadByte();
        return kind == MeratBalance ? new NexonCashMessage(kind, r.ReadLong(), r.ReadLong()) : new NexonCashMessage(kind);
    }
}
