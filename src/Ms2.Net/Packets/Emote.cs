using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>
/// One learned emotion (dynamic action) as CSkillSystem::AddEmotion (skillslot.cpp:2790) stores it
/// (CSkillSystem::stEmotion, skillsystem.h:55): the emotion skill id and level, the expiry (0: never;
/// stEmotion::FUN_1417643d0, skillslot.cpp:1778, keeps it while expiry >= the server time), the sort time
/// (+0x30, the key of Unk_SsEmotionLess/Greater, skillslot.cpp:1787-1816), permanent and favorite.
/// </summary>
public readonly record struct EmoteEntry(int Id, ushort Level, bool Permanent, long Expire, long SortTime, bool Favorite);

/// <summary>
/// Inbound Emote (RecvOp 0x1F, commonfiles/opcodes.h:39), CSceneStateGame::OnEmote (@0x141712a90,
/// scenestategame.cpp:2533): a u8 mode, then
/// 0 (the whole list, which replaces the player's): i32 count; each: i32 id, i32 level (kept as u16), bool permanent,
///   i64 expiry, i64 sort time, bool favorite;
/// 1 (one learned): i32 id, i32 level, i64 expiry, i64 sort time; added as new, not permanent, not favorite, and
///   NotifyLearnEmotion(id) is posted;
/// 3 (a learn result): u8; 1 shows common string 0x858, 0 shows 0x857.
/// Other modes are read as null (OnEmote does nothing with them).
/// GMS2 (the recordings, all 1180 lists; upstream EmotePacket): the entries are 16 bytes, i32 id, i32 level, i64 expiry, with no permanent
/// flag, sort time or favorite flag, and a learned one is the same 16 bytes. STILL-OPEN: the GMS2 client's handler was not read, so the
/// entry's permanent and favorite flags stay false and the sort time 0, and no recording carries mode 1 or 3.
/// </summary>
public abstract record EmoteMessage
{
    public sealed record List(IReadOnlyList<EmoteEntry> Entries) : EmoteMessage;
    public sealed record Learn(EmoteEntry Entry) : EmoteMessage;
    public sealed record Result(byte Code) : EmoteMessage;

    public static EmoteMessage Read(ByteReader r) => Read(r, ProtocolProfile.Kms2525);

    public static EmoteMessage Read(ByteReader r, ProtocolProfile profile)
    {
        byte mode = r.ReadByte();
        if (profile.IsGms2) return ReadGms2(r, mode, profile.ExtendedValues);
        switch (mode)
        {
            case 0:
            {
                uint n = (uint)r.ReadInt();
                var list = new List<EmoteEntry>();
                for (uint i = 0; i < n; i++)
                {
                    int id = r.ReadInt();
                    ushort level = (ushort)r.ReadInt();
                    bool permanent = r.ReadByte() != 0;
                    long expire = r.ReadLong();
                    long sort = r.ReadLong();
                    bool favorite = r.ReadByte() != 0;
                    list.Add(new EmoteEntry(id, level, permanent, expire, sort, favorite));
                }
                return new List(list);
            }
            case 1:
            {
                int id = r.ReadInt();
                ushort level = (ushort)r.ReadInt();
                long expire = r.ReadLong();
                long sort = r.ReadLong();
                return new Learn(new EmoteEntry(id, level, false, expire, sort, false));
            }
            case 3:
                return new Result(r.ReadByte());
        }
        return null;
    }

    /// <summary>
    /// GMS2: 16-byte entries (i32 id, i32 level, i64 expiry) in both the list and the learn. A server of the extended dialect sends the KMS2 form
    /// instead (list entries of 26 bytes: i32 id, i32 level, u8 permanent, i64 expiry, i64 sort, u8 favorite; the learn with an i64 sort after the
    /// expiry), which its client build turns back into the 16-byte form, keeping id, level and expiry; that form is taken only when the packet's
    /// length is exactly it (count * 26 after the count; 24 bytes after the learn's mode), else the stock form is read.
    /// </summary>
    static EmoteMessage ReadGms2(ByteReader r, byte mode, bool extended)
    {
        switch (mode)
        {
            case 0:
            {
                uint n = (uint)r.ReadInt();
                bool kmsForm = extended && n > 0 && r.Available == (long)n * 26;
                var list = new List<EmoteEntry>();
                for (uint i = 0; i < n; i++) list.Add(kmsForm ? ReadKmsFormEntry(r) : ReadGms2Entry(r));
                return new List(list);
            }
            case 1:
            {
                if (!extended || r.Available != 24) return new Learn(ReadGms2Entry(r));
                var e = ReadGms2Entry(r);
                r.ReadLong();   // the sort tick, dropped
                return new Learn(e);
            }
            case 3: return new Result(r.ReadByte());
        }
        return null;
    }

    static EmoteEntry ReadGms2Entry(ByteReader r)
    {
        int id = r.ReadInt();
        ushort level = (ushort)r.ReadInt();
        return new EmoteEntry(id, level, false, r.ReadLong(), 0, false);
    }

    static EmoteEntry ReadKmsFormEntry(ByteReader r)
    {
        int id = r.ReadInt();
        ushort level = (ushort)r.ReadInt();
        r.ReadByte();                  // permanent, dropped
        long expire = r.ReadLong();
        r.ReadLong(); r.ReadByte();    // sort tick, favorite, dropped
        return new EmoteEntry(id, level, false, expire, 0, false);
    }
}

/// <summary>
/// Outbound Emote (SendOp 0x13, commonfiles/opcodes.h:325) mode 1, Unk_Inventory::SendEmotion (@0x140a65bb0,
/// inventory.cpp:1615): learn the emotion of an item (item type 24). Wire: u8 1, i64 item uid.
/// </summary>
public sealed record EmoteLearnRequest(long ItemUid) : IOutPacket
{
    public Outbound Op => Outbound.Emote;
    public void Write(ByteWriter w) { w.WriteByte(1); w.WriteLong(ItemUid); }
}

/// <summary>
/// Outbound Emote mode 2, StateSkill (stateskill.cpp:1906): use an emotion skill. Wire: u8 2, i32 skill id, the
/// skill's parameter string (WriteUnicodeStringA: widened, then a unicode string).
/// </summary>
public sealed record EmoteUseRequest(int SkillId, string Param) : IOutPacket
{
    public Outbound Op => Outbound.Emote;
    public void Write(ByteWriter w) { w.WriteByte(2); w.WriteInt(SkillId); w.WriteUnicodeString(Param ?? ""); }
}

/// <summary>
/// Outbound Emote mode 4, the dynamic action and couple action dialogs' onFavorite (uidynamicactiondialog.cpp:369,
/// uicoupleactiondialog.cpp:333). Wire: u8 4, i32 emotion id, i32 level, bool favorite. The global client has no
/// such send (its windows' onFavorite: @0x140d3f040, @0x140647750), so nothing goes out there.
/// </summary>
public sealed record EmoteFavoriteRequest(int Id, int Level, bool Favorite) : IProfileOutPacket
{
    public Outbound Op => Outbound.Emote;
    public bool SentOn(ProtocolProfile profile) => !profile.IsGms2;
    public void Write(ByteWriter w, ProtocolProfile profile) => Write(w);
    public void Write(ByteWriter w) { w.WriteByte(4); w.WriteInt(Id); w.WriteInt(Level); w.WriteBool(Favorite); }
}
