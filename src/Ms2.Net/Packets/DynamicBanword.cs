using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>Outbound 0x0E (SendOp::DynamicBanword): CSceneStateGame::OnServerEnter (scenestategame.cpp:2147-2153), after its
/// ServerEnter: i64 the version of the ban word list the client holds, 0 without one. The server answers with
/// <see cref="DynamicBanwordMessage"/> when its own list is another one.</summary>
public sealed record DynamicBanwordRequest(long Version) : IOutPacket {
    public Outbound Op => Outbound.DynamicBanword;
    public void Write(ByteWriter w) => w.WriteLong(Version);
}

/// <summary>
/// Inbound 0x124 (GMS2 0x126), CDynamicBanWordManager::Read (@0x14034a2c0, commonfiles/dynamicbanwordmanager.cpp): u8 mode, i64
/// version; mode 0 no list, mode 1 a whole list (u16 count of words), mode 2 changes to the list held (u16 count of a word and its
/// u16 change). Another mode does nothing.
/// </summary>
public sealed record DynamicBanwordMessage(int Mode, long Version, IReadOnlyList<DynamicBanwordMessage.Entry> Entries) {
    public const int Clear = 0, Load = 1, Change = 2;
    /// <summary>The entry's change in mode 2.</summary>
    public const int Set = 1, Remove = 2;
    /// <summary>The entry type that shows its replacement; every other type hides the line.</summary>
    public const int Mask = 1;

    /// <summary>One word (BannedWordData): its id, what it does, the word and its replacement; <paramref name="Change"/> is
    /// <see cref="Set"/> for a whole list.</summary>
    public readonly record struct Entry(int Id, int Type, string Word, string Replacement, int Change = Set);

    public static DynamicBanwordMessage Read(ByteReader r) {
        int mode = r.ReadByte();
        long version = r.ReadLong();
        var entries = new List<Entry>();
        if (mode is Load or Change)
            for (int i = (ushort) r.ReadShort(); i > 0; i--) {
                int id = r.ReadInt(), type = r.ReadInt();
                string word = r.ReadUnicodeString(), replacement = r.ReadUnicodeString();
                entries.Add(new Entry(id, type, word, replacement, mode == Change ? (ushort) r.ReadShort() : Set));
            }
        return new DynamicBanwordMessage(mode, version, entries);
    }
}
