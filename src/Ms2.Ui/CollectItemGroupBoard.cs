using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui;

/// <summary>
/// What UICollectItemGroupEventDialog (0x4f81, client/ms2/uicollectitemgroupeventdialog.cpp) reads outside its movie: the held
/// collect item group events (CGameEventValueCollectItemGroup::GetAll), the character's user value 0x898 of an event (attend list 0, under the
/// event id; above 0 once the reward is received), the bag's item counts and the worn equipment. The condition rules are the client's:
/// HasItem (@0x140be86c0) and IsComplete (@0x140be8790) on the event's condition map; OnReceive (@0x140be8ba0) sends EventReward mode 0x13
/// once a second per SendPacketThrottled key 0x13. The bag count skips items the player cannot use
/// (Unk_Inventory::GetItemCountByFilter, PC::CanUseItem); the worn check reads the worn equipment and gems here.
/// </summary>
public sealed class CollectItemGroupBoard
{
    /// <summary>The received-reward user value type, the attend list it lives in and the throttle key and delay of the request.</summary>
    public const int ReceivedType = 0x898, ValueList = 0, ThrottleKey = 0x13, ThrottleMsec = 1000;

    /// <summary>The held events, in the order the client keeps them (GetAll).</summary>
    public Func<IReadOnlyList<CollectItemGroupEvent>> Events = () => Array.Empty<CollectItemGroupEvent>();
    public GameEventUserValues Values;
    /// <summary>Unk_Inventory::GetItemCountByFilter: the bag's count of an item id and rarity (0 = any rarity).</summary>
    public Func<int, int, int> ItemCount = (_, _) => 0;
    /// <summary>CEquipment::FUN_1411e0c30 / PCGemEquip::HasItemId: the item id is worn.</summary>
    public Func<int, bool> Worn = _ => false;
    /// <summary>The session is with a global server: the global client's HasItem (GMS2 @0x140644ae0) and its event window
    /// (GMS2 @0x140645380) count the bag alone.</summary>
    public bool BagOnly;
    public Action<IOutPacket> Send = _ => { };
    public Func<long> NowMsec = () => Environment.TickCount64;
    /// <summary>SendPacketThrottled's table (the HUD gives <see cref="PacketThrottle.Global"/>).</summary>
    public PacketThrottle Throttle = new();

    /// <summary>Refresh (@0x140be7b60): the user value 0x898 of the event, above 0 once the reward is received.</summary>
    public bool Received(CollectItemGroupEvent e) =>
        Values != null && Values.GetInt64(ValueList, ReceivedType, e.EventId) > 0;

    /// <summary>
    /// HasItem (@0x140be86c0): the bag holds the count; short of it, a count of exactly 1 is also satisfied by the item being worn
    /// (equipment or gem), but not in the global client (<see cref="BagOnly"/>).
    /// </summary>
    public bool HasItem(int itemId, int rarity, int count)
    {
        if (ItemCount(itemId, rarity) >= count) return true;
        return !BagOnly && count == 1 && Worn(itemId);
    }

    /// <summary>IsComplete (@0x140be8790): every condition of the event's map (item id and rarity to the amount) is held.</summary>
    public bool IsComplete(CollectItemGroupEvent e)
    {
        if (e == null) return false;
        foreach (var ((id, rarity), amount) in ConditionKeys(e))
            if (!HasItem(id, rarity, amount)) return false;
        return true;
    }

    /// <summary>The condition map the client builds on read (CollectItemGroupContext::AddCondition @0x140405ae0, gameeventcontext.cpp:2202:
    /// m_conditionKeys, a std::map ordered by (id, rarity), filled by insert): the first condition of a key counts, a later one of the
    /// same key does not.</summary>
    public static IEnumerable<KeyValuePair<(int, int), int>> ConditionKeys(CollectItemGroupEvent e)
    {
        var map = new SortedDictionary<(int, int), int>();
        foreach (var c in e.Conditions)
        {
            var key = (c.ItemId, c.Rank);
            map.TryAdd(key, c.Count);
        }
        return map;
    }

    /// <summary>
    /// OnReceive (@0x140be8ba0): an incomplete event sends nothing, else EventReward 0x13 + the event id, throttled (key 0x13, one second).
    /// Returns whether a packet went out.
    /// </summary>
    public bool Receive(CollectItemGroupEvent e)
    {
        if (e == null || !IsComplete(e)) return false;
        return Throttle.Send(new CollectItemGroupRewardRequest(e.EventId), ThrottleKey, ThrottleMsec, NowMsec(), p => Send(p));
    }
}
