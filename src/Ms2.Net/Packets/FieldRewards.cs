using System.Buffers.Binary;

namespace Ms2.Net.Packets;

/// <summary>One item of a rewarded field: the id, its rarity, the amount left to drop and its trade count (0: the item data's own).</summary>
public readonly record struct FieldRewardItem(int ItemId, int Rarity, int Amount, int TradeCount);

/// <summary>One field of the reward rotation: the map, the drops left in it and its items.</summary>
public sealed class FieldRewardField
{
    /// <summary>The window's slot count; a field keeps no more items.</summary>
    public const int MaxItems = 18;
    public int MapId, DropsLeft;
    public readonly List<FieldRewardItem> Items = new();
}

/// <summary>
/// 0xE004 from a server of the extended dialect: the fields that give extra drops now. Body, little endian: u8 kind, then
/// kind 0 (<see cref="Snapshot"/>) i32 rotation, i32 seconds left, i32 seconds to the next refill (0 or more), u8 refills (not 0),
/// u8 refilled (1 to refills), i16 field count, and per field i32 map, i32 drops left, u8 item count, and per item i32 id, i32 rarity,
/// i32 amount, i32 trade count (0 or more); kind 1 (<see cref="Update"/>) i32 rotation, i32 map, i32 item, i32 the item's new amount, i32
/// the field's new drops left; kind 2 (<see cref="Clear"/>) nothing. A map listed twice, an item listed twice in a field, a
/// short body or one with bytes left over is malformed and ignored whole.
/// </summary>
public sealed class FieldRewardMessage
{
    public const byte Snapshot = 0, Update = 1, Clear = 2;

    public byte Kind;
    public int Rotation;
    public int SecondsLeft, NextRefillSeconds, Refills = 1, Refilled = 1;
    public readonly List<FieldRewardField> Fields = new();
    /// <summary>The update's map, item, the item's amount and the field's drops left.</summary>
    public int MapId, ItemId, Amount, DropsLeft;

    /// <summary>The message of a body, or false for a malformed one.</summary>
    public static bool TryRead(ReadOnlySpan<byte> body, out FieldRewardMessage message)
    {
        message = null;
        if (body.Length < 1) return false;
        var m = new FieldRewardMessage { Kind = body[0] };
        var r = new Cursor(body[1..]);
        switch (m.Kind)
        {
            case Clear: break;
            case Update:
                if (!(r.Int(out m.Rotation) && r.Int(out m.MapId) && r.Int(out m.ItemId) && r.Int(out m.Amount) && r.Int(out m.DropsLeft))) return false;
                break;
            case Snapshot:
                if (!ReadSnapshot(ref r, m)) return false;
                break;
            default: return false;
        }
        if (!r.AtEnd) return false;
        message = m;
        return true;
    }

    static bool ReadSnapshot(ref Cursor r, FieldRewardMessage m)
    {
        if (!(r.Int(out m.Rotation) && r.Int(out m.SecondsLeft) && r.Int(out m.NextRefillSeconds)
            && r.Byte(out byte refills) && r.Byte(out byte refilled) && r.Short(out short fields))) return false;
        if (m.NextRefillSeconds < 0 || refills == 0 || refilled == 0 || refilled > refills || fields < 0) return false;
        m.Refills = refills;
        m.Refilled = refilled;
        for (int i = 0; i < fields; i++)
        {
            var f = new FieldRewardField();
            if (!(r.Int(out f.MapId) && r.Int(out f.DropsLeft) && r.Byte(out byte items))) return false;
            for (int j = 0; j < items; j++)
            {
                if (!(r.Int(out int id) && r.Int(out int rarity) && r.Int(out int amount) && r.Int(out int trade)) || trade < 0) return false;
                foreach (var e in f.Items) if (e.ItemId == id) return false;
                f.Items.Add(new FieldRewardItem(id, rarity, amount, trade));
            }
            foreach (var e in m.Fields) if (e.MapId == f.MapId) return false;
            if (f.Items.Count > FieldRewardField.MaxItems) f.Items.RemoveRange(FieldRewardField.MaxItems, f.Items.Count - FieldRewardField.MaxItems);
            m.Fields.Add(f);
        }
        return true;
    }

    /// <summary>A bounds-checked reader: a read past the end answers false.</summary>
    ref struct Cursor
    {
        ReadOnlySpan<byte> rest;
        public Cursor(ReadOnlySpan<byte> body) { rest = body; }
        public readonly bool AtEnd => rest.IsEmpty;
        public bool Int(out int v)
        {
            if (!BinaryPrimitives.TryReadInt32LittleEndian(rest, out v)) return false;
            rest = rest[4..];
            return true;
        }
        public bool Short(out short v)
        {
            if (!BinaryPrimitives.TryReadInt16LittleEndian(rest, out v)) return false;
            rest = rest[2..];
            return true;
        }
        public bool Byte(out byte v)
        {
            v = 0;
            if (rest.IsEmpty) return false;
            v = rest[0];
            rest = rest[1..];
            return true;
        }
    }
}
