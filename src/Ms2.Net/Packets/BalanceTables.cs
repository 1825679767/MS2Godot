using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>
/// Inbound Extension BalanceTables: the numbers the server uses where this client shows its own data files' (docs/server-extensions.md).
/// Kind 0, once per entry: the 32 bytes SHA-256 of the server's set (<see cref="Hash"/>). Kind 1, the answer to
/// <see cref="BalanceTablesAsk"/>: i32 size of the set, i32 size deflated, the deflated bytes (<see cref="Deflated"/>).
/// </summary>
public sealed record BalanceTablesMessage(byte[] Hash, int RawSize, byte[] Deflated) {
    public const int HashSize = 32;

    /// <summary>The message an Extension packet carries for a connection that agreed on <paramref name="agreed"/>: null for another
    /// command, and null unread when the connection did not agree on BalanceTables. Throws when an agreed one does not read.</summary>
    public static BalanceTablesMessage Accept(ExtensionSet agreed, RawPacket p) =>
        agreed.Has(ServerExtension.BalanceTables) && ChannelLoadAnswer.CommandOf(p) == ExtensionCommand.BalanceTables ? Read(p.Reader()) : null;

    /// <summary>Reads an Extension packet body that starts with the BalanceTables command.</summary>
    public static BalanceTablesMessage Read(ByteReader r) {
        if (r.ReadByte() != (byte) ExtensionCommand.BalanceTables) throw new InvalidDataException("not an extension BalanceTables");
        byte kind = r.ReadByte();
        BalanceTablesMessage message;
        switch (kind) {
            case 0:
                message = new BalanceTablesMessage(r.ReadBytes(HashSize), 0, null);
                break;
            case 1:
                int raw = r.ReadInt(), size = r.ReadInt();
                if (raw < 0 || size < 0 || size > r.Available) throw new InvalidDataException($"extension BalanceTables of {size} bytes for {raw}");
                message = new BalanceTablesMessage(null, raw, r.ReadBytes(size));
                break;
            default:
                throw new InvalidDataException($"extension BalanceTables kind {kind}");
        }
        r.ExpectEnd("Extension BalanceTables");
        return message;
    }
}

/// <summary>Outbound Extension BalanceTables: this client has no copy of the set whose hash it got. No body; a server answers once per connection.</summary>
public sealed record BalanceTablesAsk : IOutPacket {
    public Outbound Op => Outbound.Extension;
    public void Write(ByteWriter w) => w.WriteByte((byte) ExtensionCommand.BalanceTables);
}
