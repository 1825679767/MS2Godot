using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>
/// ShutdownNotice (RecvOp 0xAF, networkservice.cpp:695): CClientPlatformNexonKorea's handler @0x140c78260
/// (unit_140c77ab0_clientplatformnexonkorea.cpp:243-285), the only platform that reads it: u8 mode, u8 kind, then
/// mode 0 kind 0 an i64 server time, mode 0 kind 1 and mode 1 of any kind a text. The rest reads nothing. No ExpectEnd.
/// </summary>
public abstract record ShutdownNoticePacket
{
    /// <summary>Mode 0 kind 0: when the server closes (server time; 0 or less: no closing).</summary>
    public sealed record ClosingTime(long Time) : ShutdownNoticePacket;
    /// <summary>Kind 1: the client says goodbye and shows the text in a box titled common string <paramref name="TitleId"/>
    /// (0x219 in mode 0, 0x8c6 in mode 1).</summary>
    public sealed record Quit(string Text, int TitleId) : ShutdownNoticePacket;
    /// <summary>Mode 1, another kind: a system notice.</summary>
    public sealed record Notice(string Text) : ShutdownNoticePacket;
    public sealed record Other(byte Mode, byte Kind) : ShutdownNoticePacket;

    public static ShutdownNoticePacket Read(ByteReader r)
    {
        byte mode = r.ReadByte();
        if (mode > 1) return new Other(mode, 0);
        byte kind = r.ReadByte();
        if (mode == 1)
        {
            string text = r.ReadUnicodeString();
            return kind == 1 ? new Quit(text, 0x8c6) : new Notice(text);
        }
        return kind switch
        {
            0 => new ClosingTime(r.ReadLong()),
            1 => new Quit(r.ReadUnicodeString(), 0x219),
            _ => new Other(mode, kind),
        };
    }
}

/// <summary>Outbound 0x0D as the ShutdownNotice handler sends it (@0x140c78260, :255-258): RequestQuit with two bytes, 2 and 2.</summary>
public sealed record ShutdownQuit : IOutPacket
{
    public Outbound Op => Outbound.RequestQuit;
    public void Write(ByteWriter w) { w.WriteByte(2); w.WriteByte(2); }
}
