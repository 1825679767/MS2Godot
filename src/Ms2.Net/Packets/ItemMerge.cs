// Layouts from the restored client: CSceneStateGame::OnItemFusion (scenestategame.cpp:5906, RecvOp 0x74), the
// UIItemMergeOptionDialog readers FUN_1419d0ef0 / FUN_1419d11b0 / FUN_1419d12f0 (uiitemmergeoptiondialog.cpp:799-860),
// CItemMergeOptionProxy::Read (itemmergeoptiontable.cpp:245), CIngredientContainer::Read (commonstruct_wa.cpp:255) and the
// Request* writers (uiitemmergeoptiondialog.cpp:972-1022, uiitemmergerevertdialog.cpp:155; SendOp 0x3F).
// GMS2 layouts: GMS2_64 UIItemMergeOptionDialog (@0x140da2d40..@0x140da6cc0), UIItemMergeRevertDialog (@0x14079a800) and the
// upstream Maple2 server (ItemMergeHandler / ItemMergePacket: RecvOp 0x76 modes 0=Stage, 1=Select, 3=Empower/Error, 4=Remove;
// SendOp 0x40 modes 0=Stage, 1=SelectCrystal, 2=Empower; no Info=0 handshake or Choice=4 mode).
using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>CIngredientInfo::FUN_14026b410 (commonstruct_wa.cpp:137): three i32 (m_a, m_b, m_c).</summary>
public readonly record struct MergeIngredient(int A, int B, int C) {
    public static MergeIngredient Read(ByteReader r) => new(r.ReadInt(), r.ReadInt(), r.ReadInt());
}

/// <summary>An option's range: i16 key, i32 min, i32 max (CItemMergeOptionProxy::Read), plus trailing f32 rateMin, f32 rateMax on GMS2.</summary>
public readonly record struct MergeOptionRange(ushort Key, int Min, int Max, float RateMin = 0, float RateMax = 0);

/// <summary>CItemMergeOptionProxy::Read (itemmergeoptiontable.cpp:245): i64 meso, u8 count + ingredients, u32 count + i32
/// values, u32 count + normal ranges, u32 count + special ranges.
/// On GMS2: i64 meso, i32 step, u8 count + ingredients, u32 count + i32 values, u32 count + normal ranges (with 2x f32 rates),
/// u32 count + special ranges (with 2x f32 rates); the packet holds a list of them (<see cref="ReadGms2Steps"/>).</summary>
public sealed record MergeOptionProxy(long Meso, MergeIngredient[] Ingredients, int[] Values,
    MergeOptionRange[] Normal, MergeOptionRange[] Special) {
    /// <summary>GMS2: the merge step the preview is for; 1 on KMS.</summary>
    public int Step { get; init; } = 1;

    public static MergeOptionProxy Read(ByteReader r) => ReadOne(r, false);

    /// <summary>The GMS2 preview: i32 count, then one entry per merge step. The window takes price, ingredients and ranges from
    /// step 1 alone (@0x140da4610 looks the key 1 up); null when the list has none. The upstream Maple2 server writes a
    /// list of one, step 1.</summary>
    public static MergeOptionProxy ReadGms2Steps(ByteReader r) {
        MergeOptionProxy first = null;
        for (uint n = (uint)r.ReadInt(); n > 0; n--) {
            var p = ReadOne(r, true);
            if (p.Step == 1) first = p;
        }
        return first;
    }

    static MergeOptionProxy ReadOne(ByteReader r, bool gms2) {
        long meso = r.ReadLong();
        int step = gms2 ? r.ReadInt() : 1;
        var ing = new MergeIngredient[r.ReadByte()];
        for (int i = 0; i < ing.Length; i++) ing[i] = MergeIngredient.Read(r);
        var values = new int[(int)Math.Min((uint)r.ReadInt(), (uint)(r.Available / 4))];
        for (int i = 0; i < values.Length; i++) values[i] = r.ReadInt();
        return new(meso, ing, values, Ranges(r, gms2), Ranges(r, gms2)) { Step = step };
    }

    static MergeOptionRange[] Ranges(ByteReader r, bool gms2) {
        int stride = gms2 ? 18 : 10;
        var a = new MergeOptionRange[(int)Math.Min((uint)r.ReadInt(), (uint)(r.Available / stride))];
        for (int i = 0; i < a.Length; i++) {
            ushort key = (ushort)r.ReadShort();
            int min = r.ReadInt(), max = r.ReadInt();
            a[i] = gms2 ? new(key, min, max, r.ReadFloat(), r.ReadFloat()) : new(key, min, max);
        }
        return a;
    }
}

/// <summary>
/// Inbound ItemMerge (KMS RecvOp 0x74 OnItemFusion; GMS2 RecvOp 0x76): u8 mode, then
/// KMS:
/// 0: u8 sub (0 = phase 1; else u32 id, sub 2 = missing item, otherwise i64 uid, i32 normal, i32 special, i32 value);
/// 1: u32 count + i64 material uids; 2: <see cref="MergeOptionProxy"/>; 4: i32 normal, i32 special, i32 value;
/// 5: i16 error, when 0 an i64 uid and the item body (CItem::ReadFromStream, left to the caller);
/// 6: i64 uid and the item body (left to the caller).
/// GMS2:
/// 0 (Stage): u32 count + i64 material uids; 1 (Select): <see cref="MergeOptionProxy"/> (GMS2 layout);
/// 3 (Empower/Error): i16 error, when 0 an i64 uid and the item body (left to the caller);
/// 4 (Remove): i64 uid and the item body (left to the caller).
/// After result/revert modes the reader sits after the uid.
/// </summary>
public sealed record ItemMergePacket(byte Mode) {
    /// <summary>True when read under the GMS2 profile layout.</summary>
    public bool IsGms2 { get; init; }
    public byte Sub { get; init; }
    public int ItemId { get; init; }
    public long Uid { get; init; }
    public int Normal { get; init; }
    public int Special { get; init; }
    public int Value { get; init; }
    public long[] Materials { get; init; }
    public MergeOptionProxy Proxy { get; init; }
    public ushort Error { get; init; }

    /// <summary>Material list response (KMS mode 1, GMS2 mode 0).</summary>
    public bool IsMaterials => IsGms2 ? Mode == 0 : Mode == 1;
    /// <summary>Option/cost preview response (KMS mode 2, GMS2 mode 1).</summary>
    public bool IsPreview => IsGms2 ? Mode == 1 : Mode == 2;
    /// <summary>Merge result or error response (KMS mode 5, GMS2 mode 3).</summary>
    public bool IsResult => IsGms2 ? Mode == 3 : Mode == 5;
    /// <summary>Revert/remove result response (KMS mode 6, GMS2 mode 4).</summary>
    public bool IsRevert => IsGms2 ? Mode == 4 : Mode == 6;

    public static ItemMergePacket Read(ByteReader r) => Read(r, ProtocolProfile.Kms2525);

    public static ItemMergePacket Read(ByteReader r, ProtocolProfile profile) {
        byte mode = r.ReadByte();
        bool gms2 = profile?.IsGms2 == true;
        var p = new ItemMergePacket(mode) { IsGms2 = gms2 };
        if (gms2) {
            switch (mode) {
                case 0: {
                    var m = new long[(int)Math.Min((uint)r.ReadInt(), (uint)(r.Available / 8))];
                    for (int i = 0; i < m.Length; i++) m[i] = r.ReadLong();
                    return p with { Materials = m };
                }
                case 1: return p with { Proxy = MergeOptionProxy.ReadGms2Steps(r) };
                case 3: {
                    ushort err = (ushort)r.ReadShort();
                    return err == 0 ? p with { Error = err, Uid = r.ReadLong() } : p with { Error = err };
                }
                case 4: return p with { Uid = r.ReadLong() };
                default: return p;
            }
        }
        switch (mode) {
            case 0:
                byte sub = r.ReadByte();
                if (sub == 0) return p with { Sub = sub };
                int id = r.ReadInt();
                if (sub == 2) return p with { Sub = sub, ItemId = id };
                return p with { Sub = sub, ItemId = id, Uid = r.ReadLong(), Normal = r.ReadInt(), Special = r.ReadInt(), Value = r.ReadInt() };
            case 1:
                var m = new long[(int)Math.Min((uint)r.ReadInt(), (uint)(r.Available / 8))];
                for (int i = 0; i < m.Length; i++) m[i] = r.ReadLong();
                return p with { Materials = m };
            case 2: return p with { Proxy = MergeOptionProxy.Read(r) };
            case 4: return p with { Normal = r.ReadInt(), Special = r.ReadInt(), Value = r.ReadInt() };
            case 5:
                ushort err = (ushort)r.ReadShort();
                return err == 0 ? p with { Error = err, Uid = r.ReadLong() } : p with { Error = err };
            case 6: return p with { Uid = r.ReadLong() };
            default: return p;
        }
    }
}

/// <summary>Outbound ItemMerge (KMS SendOp 0x3F, GMS2 SendOp 0x40): u8 mode then the mode's fields.
/// KMS: 0 info (RequestInfo); 1 selection (i64 item); 2 preview, 3 merge, 6 revert, 7 material (i64 item, i64 material); 4 choice (u8).
/// GMS2: no info (0) or choice (4); selection -> 0 (@0x140da2e2e), preview -> 1 (@0x140da2f4e), merge -> 2 (@0x140da322b),
/// revert -> 4 (@0x14079a8ff), material -> 5 (@0x140da3578).</summary>
public sealed record ItemMergeRequest(byte Mode, long ItemUid = 0, long OtherUid = 0, byte Choice = 0) : IProfileOutPacket {
    public Outbound Op => Outbound.ItemMerge;
    public static ItemMergeRequest Info() => new(0);
    public static ItemMergeRequest Selection(long item) => new(1, item);
    public static ItemMergeRequest Preview(long item, long material) => new(2, item, material);
    public static ItemMergeRequest Merge(long item, long material) => new(3, item, material);
    public static ItemMergeRequest ChoiceOf(byte choice) => new(4, Choice: choice);
    public static ItemMergeRequest Revert(long item, long uid) => new(6, item, uid);
    public static ItemMergeRequest Material(long item, long material) => new(7, item, material);

    public bool SentOn(ProtocolProfile profile) => !profile.IsGms2 || Mode is 1 or 2 or 3 or 6 or 7;

    public void Write(ByteWriter w) => WriteMode(w, Mode);

    public void Write(ByteWriter w, ProtocolProfile profile) {
        if (profile?.IsGms2 != true) { WriteMode(w, Mode); return; }
        byte wireMode = Mode switch { 1 => 0, 2 => 1, 3 => 2, 6 => 4, 7 => 5, _ => Mode };
        WriteMode(w, wireMode);
    }

    void WriteMode(ByteWriter w, byte wireMode) {
        w.WriteByte(wireMode);
        switch (Mode) {
            case 1: w.WriteLong(ItemUid); break;
            case 2: case 3: case 6: case 7: w.WriteLong(ItemUid); w.WriteLong(OtherUid); break;
            case 4: w.WriteByte(Choice); break;
        }
    }
}

/// <summary>Outbound 0x22 (SendOp::NpcTalk) as UIItemMergeOptionDialog::RequestResultTalk (uiitemmergeoptiondialog.cpp:1028) sends it:
/// with a talk open u8 6, i32 the talk npc id, i32 the client constant (m_talk), i16 0xca, i16 the talk id; without one u8 4,
/// i16 0xca, i16 the talk id.</summary>
public sealed record ItemMergeResultTalkRequest(bool InTalk, int TalkNpcId, int TalkConstant, short TalkId) : IOutPacket {
    public Outbound Op => Outbound.NpcTalk;
    public void Write(ByteWriter w) {
        if (InTalk) { w.WriteByte(6); w.WriteInt(TalkNpcId); w.WriteInt(TalkConstant); }
        else w.WriteByte(4);
        w.WriteShort(0xca);
        w.WriteShort(TalkId);
    }
}
