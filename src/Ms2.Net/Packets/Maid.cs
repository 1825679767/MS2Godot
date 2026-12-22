using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>
/// MaidProfile (commonfiles/maid.cpp): the thirteen wide strings of a maid's profile, read by MaidProfile::Read
/// (@0x14067c8a0) and written by MaidProfile::Write (@0x14067c610) in this order: title, name, birthday, constellation, height,
/// weight, specialty, special detail, like, hate, hobby, owner name, belongs to.
/// </summary>
public sealed record MaidProfile(string Title = "", string Name = "", string BirthDay = "", string Constellation = "",
    string Height = "", string Weight = "", string Specialty = "", string SpecialDetail = "", string Like = "", string Hate = "",
    string Hobby = "", string OwnerName = "", string BelongTo = "")
{
    public static readonly MaidProfile Empty = new();

    public static MaidProfile Read(ByteReader r) => new(r.ReadUnicodeString(), r.ReadUnicodeString(), r.ReadUnicodeString(),
        r.ReadUnicodeString(), r.ReadUnicodeString(), r.ReadUnicodeString(), r.ReadUnicodeString(), r.ReadUnicodeString(),
        r.ReadUnicodeString(), r.ReadUnicodeString(), r.ReadUnicodeString(), r.ReadUnicodeString(), r.ReadUnicodeString());

    public void Write(ByteWriter w)
    {
        foreach (var s in new[] { Title, Name, BirthDay, Constellation, Height, Weight, Specialty, SpecialDetail, Like, Hate, Hobby, OwnerName, BelongTo })
            w.WriteUnicodeString(s ?? "");
    }

    /// <summary>The log text leaves the player-written texts out.</summary>
    public override string ToString() => $"MaidProfile {{ HasName = {!string.IsNullOrEmpty(Name)} }}";
}

/// <summary>
/// CMaid as the packets carry it: the u8 SetMode byte the managers read first, then CMaid::ReadFromPacket (@0x14067d730):
/// i64 (m_n18), i64 the maid's uid (m_nId, the key both managers use), i64 and i64 two times (m_t38, m_t40), i64 (m_n28),
/// i32 the maid item id, i32 the maid id (the MaidProperty row), u8 (m_n4c), i32 mood, i32 the affinity level (m_nOrder),
/// i32 the affinity exp, i64 the expiry time, i32 a count and that many i64 (kept as ints), then the profile.
/// </summary>
public sealed record MaidRecord(byte Mode, long Value18, long Uid, long Time38, long Time40, long Value28, int ItemId, int MaidId,
    byte Value4C, int Mood, int Level, int Exp, long ExpireTime, IReadOnlyList<int> List, MaidProfile Profile)
{
    public static MaidRecord Read(ByteReader r)
    {
        byte mode = r.ReadByte();
        long v18 = r.ReadLong(), uid = r.ReadLong(), t38 = r.ReadLong(), t40 = r.ReadLong(), v28 = r.ReadLong();
        int item = r.ReadInt(), maid = r.ReadInt();
        byte v4c = r.ReadByte();
        int mood = r.ReadInt(), level = r.ReadInt(), exp = r.ReadInt();
        long expire = r.ReadLong();
        int count = r.ReadInt();
        if (count > r.Available / 8) throw new PacketLayoutException($"maid list count {count}");
        var list = new int[Math.Max(0, count)];
        for (int i = 0; i < list.Length; i++) list[i] = (int)r.ReadLong();
        return new MaidRecord(mode, v18, uid, t38, t40, v28, item, maid, v4c, mood, level, exp, expire, list, MaidProfile.Read(r));
    }

    /// <summary>The same layout written (the tests' packets).</summary>
    public void Write(ByteWriter w)
    {
        w.WriteByte(Mode); w.WriteLong(Value18); w.WriteLong(Uid); w.WriteLong(Time38); w.WriteLong(Time40); w.WriteLong(Value28);
        w.WriteInt(ItemId); w.WriteInt(MaidId); w.WriteByte(Value4C); w.WriteInt(Mood); w.WriteInt(Level); w.WriteInt(Exp);
        w.WriteLong(ExpireTime);
        w.WriteInt(List?.Count ?? 0);
        if (List != null) foreach (int v in List) w.WriteLong(v);
        (Profile ?? MaidProfile.Empty).Write(w);
    }

    /// <summary>CMaid::GetMoodGrade (@0x14067dd10): 30 or less 0, 70 or less 1, else 2.</summary>
    public int MoodGrade => Mood <= 30 ? 0 : Mood <= 70 ? 1 : 2;

    /// <summary>CMaid::IsExpired (@0x14067dbc0).</summary>
    public bool IsExpired(long serverTime) => ExpireTime < serverTime;

    public override string ToString() => $"MaidRecord {{ Uid = {Uid}, ItemId = {ItemId}, MaidId = {MaidId}, Mood = {Mood}, Level = {Level}, Exp = {Exp}, ExpireTime = {ExpireTime} }}";
}

/// <summary>
/// FieldMaid (RecvOp 0x9D, GMS2 0x9F): CFieldMaidManager::OnPacket @0x14127e250 (maidmanager.cpp), a u8 mode. Mode 0 adds a
/// maid of the field (u8 + CMaid, keyed by its uid); mode 1 removes one (i64 uid). Another mode reads nothing.
/// </summary>
public abstract record FieldMaidPacket
{
    public sealed record Add(MaidRecord Maid) : FieldMaidPacket;
    public sealed record Remove(long Uid) : FieldMaidPacket;
    public sealed record Other(byte Mode) : FieldMaidPacket;

    public static FieldMaidPacket Read(ByteReader r)
    {
        byte mode = r.ReadByte();
        return mode switch
        {
            0 => new Add(MaidRecord.Read(r)),
            1 => new Remove(r.ReadLong()),
            _ => new Other(mode),
        };
    }
}

/// <summary>
/// UserMaid (RecvOp 0x9E, GMS2 0xA0): CUserMaidManager::OnPacket @0x14127e550 (maidmanager.cpp), a u8 mode. Mode 0 replaces
/// the own maids (i32 count, each u8 + CMaid); 1 adds one; 2 removes one (i64 uid); 3 replaces one (the maid dialog's
/// UpdateStatus, the manufacture dialog's title and, after a level up, its recipe list); 4 is i32 an npc's object id whose maid
/// profile changed (the maid dialog's UpdateProperty, the npc's head name). Another mode reads nothing.
/// </summary>
public abstract record UserMaidPacket
{
    public sealed record List(IReadOnlyList<MaidRecord> Maids) : UserMaidPacket
    {
        public override string ToString() => $"List {{ Count = {Maids.Count} }}";
    }
    public sealed record Add(MaidRecord Maid) : UserMaidPacket;
    public sealed record Remove(long Uid) : UserMaidPacket;
    public sealed record Update(MaidRecord Maid) : UserMaidPacket;
    public sealed record Property(int NpcObjectId) : UserMaidPacket;
    public sealed record Other(byte Mode) : UserMaidPacket;

    public static UserMaidPacket Read(ByteReader r)
    {
        byte mode = r.ReadByte();
        switch (mode)
        {
            case 0:
            {
                uint count = (uint)r.ReadInt();
                var maids = new List<MaidRecord>();
                for (uint i = 0; i < count; i++) maids.Add(MaidRecord.Read(r));
                return new List(maids);
            }
            case 1: return new Add(MaidRecord.Read(r));
            case 2: return new Remove(r.ReadLong());
            case 3: return new Update(MaidRecord.Read(r));
            case 4: return new Property(r.ReadInt());
            default: return new Other(mode);
        }
    }
}

/// <summary>
/// UIMaidDialog::OnMessage's yes to the save box (uimaiddialog.cpp, tag "OnSave"): Maid (SendOp 0x62, GMS2 0x63) u8 4, i64 the
/// maid's uid, i32 the maid npc's object id, then MaidProfile::Write of the edited profile.
/// </summary>
public sealed record MaidProfileRequest(long MaidUid, int NpcObjectId, MaidProfile Profile) : IOutPacket
{
    public Outbound Op => Outbound.Maid;
    public void Write(ByteWriter w)
    {
        w.WriteByte(4);
        w.WriteLong(MaidUid);
        w.WriteInt(NpcObjectId);
        (Profile ?? MaidProfile.Empty).Write(w);
    }
}

/// <summary>
/// CUserMaidManager::SendRequest5..9 (@0x14127ecc0..@0x14127eec0), the maid dialog's debug buttons (sent in debug mode only):
/// Maid (0x62) u8 the mode (5 affinity grade, 6 affinity up, 7 affinity reset, 8 mood up, 9 mood down) and i64 the maid's uid.
/// </summary>
public sealed record MaidDebugRequest(byte Mode, long MaidUid) : IOutPacket
{
    public const byte AffinityGrade = 5, AffinityUp = 6, AffinityReset = 7, MoodUp = 8, MoodDown = 9;
    public Outbound Op => Outbound.Maid;
    public void Write(ByteWriter w) { w.WriteByte(Mode); w.WriteLong(MaidUid); }
}

/// <summary>
/// CUserMaidManager::SendRequest10 (@0x14127ef40), the debug expiry buttons: Maid (0x62) u8 10, i64 the maid's uid, u8 the flag
/// (0 brings the expiry nearer, 1 extends it) and i64 the seconds.
/// </summary>
public sealed record MaidExpiryDebugRequest(long MaidUid, long Seconds, byte Flag) : IOutPacket
{
    public Outbound Op => Outbound.Maid;
    public void Write(ByteWriter w) { w.WriteByte(10); w.WriteLong(MaidUid); w.WriteByte(Flag); w.WriteLong(Seconds); }
}

/// <summary>
/// CManufacture as ReadManufacture reads it (commonfiles/manufacture.cpp:54): i64 (m_18), i64 the record's key (m_20, the
/// maid's uid), i32 the recipe id, i64 the start time, i32 the lead time in seconds, i32 (m_3c). GetReadyTime is start + lead.
/// </summary>
public sealed record ManufactureRecord(long Value18, long Id, int RecipeId, long StartTime, int Duration, int Value3C)
{
    public long ReadyTime => StartTime + Duration;

    public static ManufactureRecord Read(ByteReader r)
    {
        long v18 = r.ReadLong(), id = r.ReadLong();
        int recipe = r.ReadInt();
        long start = r.ReadLong();
        int duration = r.ReadInt();
        return new ManufactureRecord(v18, id, recipe, start, duration, r.ReadInt());
    }

    public void Write(ByteWriter w)
    {
        w.WriteLong(Value18); w.WriteLong(Id); w.WriteInt(RecipeId); w.WriteLong(StartTime); w.WriteInt(Duration); w.WriteInt(Value3C);
    }
}

/// <summary>
/// MaidCraftItem (RecvOp 0xA9, GMS2 0xAB): CManufactureManager::OnPacket @0x140d500b0 (manufacturemanager.cpp:173), a u8 mode.
/// Mode 0 replaces the crafts (i32 count, each a manufacture); 1 and 2 set one; 3 removes one (i64 key); 4 is the craft's
/// result (i32, the manufacture dialog's OnCraftResult); 6 to 9 a receive's result (i32, OnReceiveResult); 10 a cancel's
/// result (i32, OnCancelResult); 11 the reward page (FUN_1412e6c30: i32 the product item, i32 its count, u8 its rarity, i32 the
/// maid exp gained, i32 the bonus, u8 the jackpot flag, u8 the merat flag). Another mode
/// (5 too) reads nothing.
/// </summary>
public abstract record MaidCraftItemPacket
{
    public sealed record List(IReadOnlyList<ManufactureRecord> Crafts) : MaidCraftItemPacket
    {
        public override string ToString() => $"List {{ Count = {Crafts.Count} }}";
    }
    /// <summary>Mode 1 or 2.</summary>
    public sealed record Set(byte Mode, ManufactureRecord Craft) : MaidCraftItemPacket;
    public sealed record Remove(long Id) : MaidCraftItemPacket;
    /// <summary>Mode 4 (craft), 6 to 9 (receive) or 10 (cancel).</summary>
    public sealed record Result(byte Mode, int Code) : MaidCraftItemPacket;
    public sealed record Reward(int ItemId, int Amount, byte Rarity, int Exp, int Bonus, byte Jackpot, byte Merat) : MaidCraftItemPacket;
    public sealed record Other(byte Mode) : MaidCraftItemPacket;

    public static MaidCraftItemPacket Read(ByteReader r)
    {
        byte mode = r.ReadByte();
        switch (mode)
        {
            case 0:
            {
                uint count = (uint)r.ReadInt();
                var crafts = new List<ManufactureRecord>();
                for (uint i = 0; i < count; i++) crafts.Add(ManufactureRecord.Read(r));
                return new List(crafts);
            }
            case 1:
            case 2: return new Set(mode, ManufactureRecord.Read(r));
            case 3: return new Remove(r.ReadLong());
            case 4:
            case 6:
            case 7:
            case 8:
            case 9:
            case 10: return new Result(mode, r.ReadInt());
            case 11:
            {
                int item = r.ReadInt(), amount = r.ReadInt();
                byte rarity = r.ReadByte();
                int exp = r.ReadInt(), bonus = r.ReadInt();
                byte jackpot = r.ReadByte();
                return new Reward(item, amount, rarity, exp, bonus, jackpot, r.ReadByte());
            }
            default: return new Other(mode);
        }
    }
}

/// <summary>
/// CManufactureManager::SendRequest4 (@0x140d509b0, craft) and SendRequest5 (@0x140d50dd0): MaidCraftItem (SendOp 0x68, GMS2
/// 0x69) u8 the mode, i32 the recipe id, i64 the maid's uid.
/// </summary>
public sealed record MaidCraftRequest(byte Mode, int RecipeId, long MaidUid) : IOutPacket
{
    public const byte Craft = 4, CraftAdmin = 5;
    public Outbound Op => Outbound.MaidCraftItem;
    public void Write(ByteWriter w) { w.WriteByte(Mode); w.WriteInt(RecipeId); w.WriteLong(MaidUid); }
}

/// <summary>
/// CManufactureManager::SendRequest6..10 (@0x140d50e70..@0x140d51280), the receive and cancel requests: MaidCraftItem (0x68)
/// u8 the mode (6 receive, 7 receive or cancel, 8 receive by merat, 9 jackpot, 10 cancel) and i64 the craft's key.
/// </summary>
public sealed record MaidCraftIdRequest(byte Mode, long Id) : IOutPacket
{
    public Outbound Op => Outbound.MaidCraftItem;
    public void Write(ByteWriter w) { w.WriteByte(Mode); w.WriteLong(Id); }
}
