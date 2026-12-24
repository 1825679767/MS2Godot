using Ms2.Net.Packets;

namespace Ms2.Ui.Items;

/// <summary>
/// The icon of a dropped item: CDropItem::SetIconTexture (@0x14118d720, dropitem.cpp:386-414) asks the dropped record,
/// CItem::GetIconPath, not its item data, so a design's icon, a pet skin's and a set icon name show on the drop; the pickup
/// text gets the same path (dropitem.cpp:693). In the client only a cube design whose file is
/// not on disk goes back to the data's icon (:402-407); here a record without an icon of its own does too.
/// </summary>
public static class DropIcon
{
    /// <summary>Whether the record can answer another icon than its item data's.</summary>
    public static bool HasOwn(EquipItem r) =>
        r != null && (r.IconName is { Length: > 0 } || r is { HasUgc: true, Ugc.Flag30: not 0 } || r.GemType == 11);

    /// <summary>The drop's icon path; <paramref name="byId"/> is the item data's, and <paramref name="tables"/> is only asked
    /// for a record of its own icon.</summary>
    public static string PathOf(FieldAddItem d, Func<GameTables> tables, Func<int, string> byId)
    {
        if (HasOwn(d.Item) && tables?.Invoke() is { } t && Item.GetIconPath(d.Item, t.Items.Get(d.ItemId), t) is { Length: > 0 } own) return own;
        return byId(d.ItemId);
    }
}
