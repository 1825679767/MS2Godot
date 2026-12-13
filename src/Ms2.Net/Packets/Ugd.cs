using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>
/// Outbound Ugd (SendOp 0xAE; GMS2 0xB0) from the game maker console, UIGameMakerMainDialog OnPlay/OnExecute: i16 0x1e, then the
/// Lua text as the narrow string the client writes (COutPacket::WriteString, packet.h:68, @0x14020b090): a u16 BYTE length and the
/// bytes. The client reads a file's raw bytes (UTF-8 text stays UTF-8) and sends them unchanged. The Maple2 string writer is not
/// used: it writes a character count and one byte per character, which breaks every non-ASCII script (the Maple2 reader takes
/// a byte length and decodes UTF-8). A script longer than 65535 bytes does not fit the length: the console refuses it before.
/// </summary>
public sealed record UgdScriptRequest(byte[] Script) : IOutPacket
{
    public const short ScriptCommand = 0x1e;

    /// <summary>A typed line: its UTF-8 bytes.</summary>
    public UgdScriptRequest(string text) : this(System.Text.Encoding.UTF8.GetBytes(text ?? "")) { }

    public Outbound Op => Outbound.Ugd;

    public void Write(ByteWriter w)
    {
        var script = Script ?? Array.Empty<byte>();
        if (script.Length > ushort.MaxValue) throw new InvalidOperationException("an Ugd script is at most 65535 bytes");
        w.WriteShort(ScriptCommand);
        w.WriteShort((short)(ushort)script.Length);
        w.WriteBytes(script);
    }
}

/// <summary>
/// Outbound HomeAction sub command 0xE, UIUgcPvpControlDialog::OnStart (uiugcpvpcontroldialog.cpp:109): u8 0xe, u8 1, six u8
/// the dialog's flags (in the order the movie's setData got them), sent before the dialog closes.
/// </summary>
public sealed record HomeActionPvpControlRequest(byte Flag0, byte Flag1, byte Flag2, byte Flag3, byte Flag4, byte Flag5) : IOutPacket
{
    public const byte Mode = 0xe;
    public Outbound Op => Outbound.HomeAction;
    public void Write(ByteWriter w)
    {
        w.WriteByte(Mode); w.WriteByte(1);
        w.WriteByte(Flag0); w.WriteByte(Flag1); w.WriteByte(Flag2); w.WriteByte(Flag3); w.WriteByte(Flag4); w.WriteByte(Flag5);
    }
}
