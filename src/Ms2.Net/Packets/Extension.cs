using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>The command byte that starts every extension packet (opcode 0x7E00 both ways, docs/server-extensions.md).</summary>
public enum ExtensionCommand : byte {
    /// <summary>Extension bit ChannelLoad: the client's ask (no body) and the server's per-channel load.</summary>
    ChannelLoad = 1,
    /// <summary>Extension bit WebLogin: the server's https address for the ticket (a unicode string), sent before RequestLogin.</summary>
    WebLogin = 2,
    /// <summary>Extension bit DesignLabScript: the stored script of the own project the room holds (server to client only).</summary>
    DesignLabScript = 3,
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

    /// <summary>
    /// The load an Extension packet carries for a connection that agreed on <paramref name="agreed"/>: null for another command, and
    /// null unread when the connection did not agree on ChannelLoad (a stray 0x7E00 from a server that never offered it is not
    /// taken). Throws when an agreed answer does not read.
    /// </summary>
    public static ChannelLoadAnswer Accept(ExtensionSet agreed, RawPacket p) =>
        agreed.Has(ServerExtension.ChannelLoad) && CommandOf(p) == ExtensionCommand.ChannelLoad ? Read(p.Reader()) : null;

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

/// <summary>
/// Inbound Extension DesignLabScript: i64 project id, i32 project version, u16 byte count, then the script's UTF-8 bytes. The game
/// server sends it to the project's owner in the own room only, before the Ugd Load, Save or List answer it belongs to.
/// </summary>
public sealed record DesignLabScriptMessage(long ProjectId, int Version, string Script) {
    /// <summary>The script an Extension packet carries for a connection that agreed on <paramref name="agreed"/>: null for another
    /// command, and null unread when the connection did not agree on DesignLabScript. Throws when an agreed one does not read.</summary>
    public static DesignLabScriptMessage Accept(ExtensionSet agreed, RawPacket p) =>
        agreed.Has(ServerExtension.DesignLabScript) && ChannelLoadAnswer.CommandOf(p) == ExtensionCommand.DesignLabScript ? Read(p.Reader()) : null;

    /// <summary>Reads an Extension packet body that starts with the DesignLabScript command.</summary>
    public static DesignLabScriptMessage Read(ByteReader r) {
        if (r.ReadByte() != (byte) ExtensionCommand.DesignLabScript) throw new InvalidDataException("not an extension DesignLabScript");
        long id = r.ReadLong();
        if (id <= 0) throw new InvalidDataException($"extension DesignLabScript for project {id}");
        int version = r.ReadInt();
        string script = System.Text.Encoding.UTF8.GetString(r.ReadBytes(r.ReadUShort()));
        r.ExpectEnd("Extension DesignLabScript");
        return new DesignLabScriptMessage(id, version, script);
    }

    public void Write(ByteWriter w) {
        var script = System.Text.Encoding.UTF8.GetBytes(Script);
        if (script.Length > ushort.MaxValue) throw new InvalidOperationException("a Design Lab script is at most 65535 bytes");
        w.WriteByte((byte) ExtensionCommand.DesignLabScript);
        w.WriteLong(ProjectId);
        w.WriteInt(Version);
        w.WriteShort((short) (ushort) script.Length);
        w.WriteBytes(script);
    }
}
