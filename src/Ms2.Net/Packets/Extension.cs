using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>The command byte that starts every extension packet (opcode 0x7E00 both ways, docs/server-extensions.md).</summary>
public enum ExtensionCommand : byte {
    /// <summary>Extension bit ChannelLoad: the client's ask (no body) and the server's per-channel load.</summary>
    ChannelLoad = 1,
}

/// <summary>
/// Outbound Extension ChannelLoad: the ask for the channels' load, sent when a channel list opens, and only on a connection that
/// agreed on <see cref="ServerExtension.ChannelLoad"/> (ClientSession.Extensions). The server answers at most once a second.
/// </summary>
public sealed record ChannelLoadRequest : IOutPacket {
    public Outbound Op => Outbound.Extension;
    public void Write(ByteWriter w) => w.WriteByte((byte) ExtensionCommand.ChannelLoad);
}

/// <summary>
/// Inbound Extension ChannelLoad: u16 count, then per channel i16 channel and u8 load percent (the characters on the channel over its
/// capacity, 0 to 100). The login server sends it after the server list; game servers answer <see cref="ChannelLoadRequest"/>.
/// </summary>
public sealed record ChannelLoadAnswer(IReadOnlyDictionary<int, int> Percent) {
    /// <summary>The command of an Extension packet body; null for an empty body.</summary>
    public static ExtensionCommand? CommandOf(RawPacket p) => p.Body.Length > 0 ? (ExtensionCommand) p.Body[0] : null;

    /// <summary>Reads an Extension packet body that starts with the ChannelLoad command.</summary>
    public static ChannelLoadAnswer Read(ByteReader r) {
        if (r.ReadByte() != (byte) ExtensionCommand.ChannelLoad) throw new InvalidDataException("not an extension ChannelLoad");
        int n = r.ReadUShort();
        var percent = new Dictionary<int, int>(n);
        for (int i = 0; i < n; i++) {
            int channel = r.ReadShort();
            percent[channel] = Math.Min((int) r.ReadByte(), 100);
        }
        r.ExpectEnd("Extension ChannelLoad");
        return new ChannelLoadAnswer(percent);
    }

    public void Write(ByteWriter w) {
        w.WriteByte((byte) ExtensionCommand.ChannelLoad);
        w.WriteShort((short) Percent.Count);
        foreach (var (channel, percent) in Percent) { w.WriteShort((short) channel); w.WriteByte((byte) percent); }
    }
}
