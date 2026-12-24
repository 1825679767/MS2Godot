using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>The body shared by the item create, compare and repeat requests: CCCreateItemPacket::vfunc_0 @0x1401fac20 writes i32 a, i32 b,
/// u8 c, i32 d, i32 e, i32 f, the optional g (u8 1 + u8 g when g is not negative, else u8 0 + u8 0), i32 h, i32 i, i32 j, then for
/// each of the five option groups a u8 count and (i32 key, i32 value) pairs for the stat options and the same again for the special
/// ability options. BaseOption::Write is one i32. The client walks a CAtlMap, whose order is its hash buckets; the server reads the pairs into a map,
/// so the order carries nothing and the keys go out ascending here.</summary>
public sealed record ItemCreateBody(int ItemId, int Count, byte Rarity, int D, int E, int F, int G = -1, int H = -1, int I = -1, int J = 0)
{
    public const int Groups = 5;

    /// <summary>Per group (0..4) the stat options key to value.</summary>
    public SortedDictionary<int, int>[] StatOptions { get; } = NewGroups();

    /// <summary>Per group (0..4) the special ability options key to value.</summary>
    public SortedDictionary<int, int>[] AbilityOptions { get; } = NewGroups();

    static SortedDictionary<int, int>[] NewGroups()
    {
        var g = new SortedDictionary<int, int>[Groups];
        for (int i = 0; i < Groups; i++) g[i] = new SortedDictionary<int, int>();
        return g;
    }

    public void Write(ByteWriter w) => Write(w, Count);

    /// <summary>Writes the body with <paramref name="count"/> in place of <see cref="Count"/> (the compare and repeat sends force it).</summary>
    internal void Write(ByteWriter w, int count)
    {
        w.WriteInt(ItemId); w.WriteInt(count); w.WriteByte(Rarity);
        w.WriteInt(D); w.WriteInt(E); w.WriteInt(F);
        if (G >= 0) { w.WriteByte(1); w.WriteByte((byte) G); } else { w.WriteByte(0); w.WriteByte(0); }
        w.WriteInt(H); w.WriteInt(I); w.WriteInt(J);
        for (int i = 0; i < Groups; i++)
        {
            WriteMap(w, StatOptions[i]);
            WriteMap(w, AbilityOptions[i]);
        }
    }

    static void WriteMap(ByteWriter w, SortedDictionary<int, int> m)
    {
        w.WriteByte((byte) m.Count);
        foreach (var kv in m) { w.WriteInt(kv.Key); w.WriteInt(kv.Value); }
    }
}

/// <summary>Outbound RequestItemCreate: the item create dialog's request. SendRequestItemCreate @0x1419b5370 writes
/// <see cref="ItemCreateBody"/> (CCCreateItemPacket::vfunc_0 @0x1401fac20); UIItemOptionCreateDialog::FUN_1412d2e50
/// (uiitemoptioncreatedialog.cpp:195-240) fills it.
/// <para>GMS2: not sent. The GMS2 client has another body (@0x1401fb960: no third i32 after the rarity, nine option groups with
/// a value and a rate each) but no window that sends it.</para></summary>
public sealed record ItemCreateRequest(ItemCreateBody Body) : IProfileOutPacket
{
    public bool SentOn(ProtocolProfile profile) => !profile.IsGms2;

    public void Write(ByteWriter w, ProtocolProfile profile) => Write(w);

    public Outbound Op => Outbound.RequestItemCreate;

    public void Write(ByteWriter w) => Body.Write(w);
}

/// <summary>Outbound ItemCompare: SendRequestItemCompare @0x1419b53d0 (returns when the item data for the id is missing) writes the
/// create body (CCCompareItemPacket::vfunc_0 @0x1401fb6b0) and then an i32 compare value. It sets the count (packet.b) to 1 before
/// writing (uiitemcreatedialog.cpp:489).</summary>
public sealed record ItemCompareRequest(ItemCreateBody Body, int CompareValue) : IOutPacket
{
    public Outbound Op => Outbound.ItemCompare;

    public void Write(ByteWriter w) { Body.Write(w, 1); w.WriteInt(CompareValue); }
}

/// <summary>Outbound ItemRepeat: SendRequestItemRepeat @0x1419b54a0 builds the same packet as the compare request and sends it under
/// ItemRepeat, the count set to 1 the same way (uiitemcreatedialog.cpp:500).</summary>
public sealed record ItemRepeatRequest(ItemCreateBody Body, int CompareValue) : IOutPacket
{
    public Outbound Op => Outbound.ItemRepeat;

    public void Write(ByteWriter w) { Body.Write(w, 1); w.WriteInt(CompareValue); }
}

/// <summary>Outbound NameChange: the item rename. UIInventoryDialog::FUN_14199b4e0 (uiinventorydialog.cpp:1396-1436) sends the item uid
/// and the new name once the name passed the length and ban text checks and differs from the old one.</summary>
public sealed record ItemNameChangeRequest(long ItemUid, string Name) : IOutPacket
{
    public Outbound Op => Outbound.NameChange;

    public void Write(ByteWriter w) { w.WriteLong(ItemUid); w.WriteUnicodeString(Name); }
}
