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
    /// <summary>Extension bit RemoteMotion: the early copy of a movement record, from its player and on to the others.</summary>
    RemoteMotion = 4,
    /// <summary>Extension bit SessionResume: each side's public key for a later resume, and the client's word that it leaves (no body).</summary>
    SessionResume = 5,
    /// <summary>Extension bit BalanceTables: the hash of the server's set of numbers, the client's ask for it (no body) and the set.</summary>
    BalanceTables = 6,
    /// <summary>Extension bit SeamlessChannel: the client's ask to keep its field over a channel change, and the word of each server that it stays.</summary>
    SeamlessChannel = 7,
    /// <summary>Extension bit PacketCompression: one or more whole packets, compressed (server to client only, <see cref="PacketInflater"/>).</summary>
    Compressed = 9,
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
        var percent = new Dictionary<int, int>(r.Room(n, 3));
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

/// <summary>
/// Outbound Extension RemoteMotion: one own movement record as it was made, up to 100 ms before the UserSync or RideSync that carries
/// it. Sent only on a connection that agreed on <see cref="ServerExtension.RemoteMotion"/>, beside the original packets, which stay as
/// they are. bool ride, u8 sync number, the record in the connection's layout, i32 server tick.
/// </summary>
public sealed record RemoteMotionOut(StateSync Record, int Tick, byte SyncNumber, bool Ride) : IProfileOutPacket {
    public Outbound Op => Outbound.Extension;
    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);
    public void Write(ByteWriter w, ProtocolProfile profile) {
        w.WriteByte((byte) ExtensionCommand.RemoteMotion);
        w.WriteBool(Ride);
        w.WriteByte(SyncNumber);
        if (profile.IsGms2) Record.WriteGms2(w); else Record.Write(w);
        w.WriteInt(Tick);
    }

    public static RemoteMotionOut Read(ByteReader r, ProtocolProfile profile) {
        if (r.ReadByte() != (byte) ExtensionCommand.RemoteMotion) throw new InvalidDataException("not an extension RemoteMotion");
        bool ride = r.ReadBool();
        byte number = r.ReadByte();
        var rec = profile.IsGms2 ? StateSync.ReadGms2(r) : StateSync.Read(r);
        int tick = r.ReadInt();
        r.ExpectEnd("Extension RemoteMotion (out)");
        return new RemoteMotionOut(rec, tick, number, ride);
    }
}

/// <summary>Inbound Extension RemoteMotion: another player's record as it was made. bool ride, i32 object id, the record.</summary>
public sealed record RemoteMotionIn(int ObjectId, StateSync Record, bool Ride) {
    /// <summary>The record an Extension packet carries: null for another command, and null unread when the connection did not agree
    /// on RemoteMotion. Throws when an agreed one does not read.</summary>
    public static RemoteMotionIn Accept(ExtensionSet agreed, RawPacket p, ProtocolProfile profile) =>
        agreed.Has(ServerExtension.RemoteMotion) && ChannelLoadAnswer.CommandOf(p) == ExtensionCommand.RemoteMotion ? Read(p.Reader(), profile) : null;

    public static RemoteMotionIn Read(ByteReader r, ProtocolProfile profile) {
        if (r.ReadByte() != (byte) ExtensionCommand.RemoteMotion) throw new InvalidDataException("not an extension RemoteMotion");
        bool ride = r.ReadBool();
        int id = r.ReadInt();
        var rec = profile.IsGms2 ? StateSync.ReadGms2(r) : StateSync.Read(r);
        r.ExpectEnd("Extension RemoteMotion");
        return new RemoteMotionIn(id, rec, ride);
    }
}

/// <summary>
/// Extension SessionResume, both ways: a public key of 64 bytes (<see cref="ResumeSecret"/>). The server sends its own at the end of the entry
/// and the client answers with this packet; from then on a lost connection can be taken back.
/// </summary>
public sealed record SessionResumeKey(byte[] Key) : IOutPacket {
    public Outbound Op => Outbound.Extension;
    public void Write(ByteWriter w) { w.WriteByte((byte) ExtensionCommand.SessionResume); w.WriteBytes(Key); }

    /// <summary>True for the SessionResume command on a connection that agreed on it.</summary>
    public static bool Is(ExtensionSet agreed, RawPacket p) =>
        agreed.Has(ServerExtension.SessionResume) && ChannelLoadAnswer.CommandOf(p) == ExtensionCommand.SessionResume;

    /// <summary>Reads an Extension packet body that starts with the SessionResume command.</summary>
    public static byte[] Read(ByteReader r) {
        if (r.ReadByte() != (byte) ExtensionCommand.SessionResume) throw new InvalidDataException("not an extension SessionResume");
        if (r.Available != ResumeSecret.KeySize) throw new InvalidDataException($"a resume key of {r.Available} bytes");
        return r.ReadBytes(ResumeSecret.KeySize);
    }
}

/// <summary>
/// Outbound Extension SessionResume: the player leaves on purpose (the window closes, the game goes back to the login), so the server
/// does not hold the character when the connection ends. Only on a connection that agreed on <see cref="ServerExtension.SessionResume"/>.
/// </summary>
public sealed record SessionLeave : IOutPacket {
    public Outbound Op => Outbound.Extension;
    public void Write(ByteWriter w) => w.WriteByte((byte) ExtensionCommand.SessionResume);
}

/// <summary>
/// Outbound Extension SeamlessChannel: i16 channel, i32 the map this client has loaded. Sent right before the Channel request it
/// belongs to, only on a connection that agreed on <see cref="ServerExtension.SeamlessChannel"/>; the next Channel request uses it up.
/// </summary>
public sealed record SeamlessChannelAsk(short Channel, int MapId) : IOutPacket {
    public Outbound Op => Outbound.Extension;
    public void Write(ByteWriter w) { w.WriteByte((byte) ExtensionCommand.SeamlessChannel); w.WriteShort(Channel); w.WriteInt(MapId); }
}

/// <summary>
/// Inbound Extension SeamlessChannel: i32 the map that stays. The server the player leaves sends it right before GameToGame, the one
/// the player comes to right before RequestFieldEnter; the field is kept only with both (<see cref="SeamlessChannelMove"/>).
/// </summary>
public sealed record SeamlessChannelKept(int MapId) {
    /// <summary>The word an Extension packet carries for a connection that agreed on <paramref name="agreed"/>: null for another
    /// command, and null unread when the connection did not agree on it. Throws when an agreed one does not read.</summary>
    public static SeamlessChannelKept Accept(ExtensionSet agreed, RawPacket p) =>
        agreed.Has(ServerExtension.SeamlessChannel) && ChannelLoadAnswer.CommandOf(p) == ExtensionCommand.SeamlessChannel ? Read(p.Reader()) : null;

    /// <summary>Reads an Extension packet body that starts with the SeamlessChannel command.</summary>
    public static SeamlessChannelKept Read(ByteReader r) {
        if (r.ReadByte() != (byte) ExtensionCommand.SeamlessChannel) throw new InvalidDataException("not an extension SeamlessChannel");
        var kept = new SeamlessChannelKept(r.ReadInt());
        r.ExpectEnd("Extension SeamlessChannel");
        return kept;
    }
}
