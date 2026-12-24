using Ms2.Formats.World;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// What a talk hands out: UITalkManager's readers of NpcTalk mode 3, sub modes 5-9 (OnTalkPacket, uitalkcinematic.cpp:1016-1031). Each
/// adds to the manager's reward list (m_reward), which a talk page with openTalkReward shows, and all but the maid's mood
/// and affinity also show the reward notice at once. The list and the notices need no talk window: the client's manager
/// takes the packet with or without one.
/// </summary>
public sealed class TalkRewardIntake
{
    public readonly TalkCinematicController.TalkReward Reward = new();

    /// <summary>IsDialogOpen(0x4e98) (OnRewardItems :1263): the gamble dialog is open.</summary>
    public Func<bool> GambleDialogOpen = () => false;
    /// <summary>The item's reward notice: item id and grade (UIRewardNotify::FUN_141abfa10, uirewardnotify.cpp:358).</summary>
    public Action<int, int> ItemNotice;
    /// <summary>Sub 6's reward notice, the exp text without a bonus (UIRewardNotify::FUN_141abf230(value, 0)).</summary>
    public Action<long> ExpNotice;
    /// <summary>Sub 7's reward notice, the meso text without a bonus (UIRewardNotify::FUN_141abf450(value, 0)).</summary>
    public Action<long> MesoNotice;

    /// <summary>OnRewardItems (:1250): each item with its amount; a meso item (CItem::IsMeso, item.cpp:857) adds to the meso
    /// unless the gamble dialog (0x4e98) is open, which lists every reward as an item.</summary>
    public void OnRewardItems(IEnumerable<(Item Item, bool IsMeso)> items)
    {
        foreach (var (it, meso) in items)
        {
            if (meso && !GambleDialogOpen()) Reward.Meso += it.Count;
            else Reward.Items.Add(it);
        }
    }

    /// <summary>
    /// OnRewardItems (@0x141b1f350, :1250) for the packet's list (item id, rarity, amount): an item the data does not know is passed over
    /// (CItem::FUN_140523c40); each other gets its amount (SetCount) and goes to <see cref="OnRewardItems(IEnumerable{ValueTuple{Item,bool}})"/>,
    /// a meso as meso. Every item that is not a currency (CItem::IsCurrency: a meso, merat or token) also gets the reward notice.
    /// </summary>
    public void OnRewardItems(IReadOnlyList<(int ItemId, int Rarity, int Amount)> list, ItemDataTable items)
    {
        foreach (var (id, rarity, amount) in list)
        {
            var item = Item.CreatePlain(items, id, rarity);
            if (item == null) continue;
            item.Count = (uint)amount;
            OnRewardItems(new[] { (item, DropPickup.IsMesoId(id)) });
            if (!DropPickup.IsCurrencyId(id)) ItemNotice?.Invoke(id, item.Rarity);
        }
    }

    /// <summary>Sub 6 (:1280, "OnRewardMerat" in the decompiled source, yet the page and the notice show it as exp): the talk's exp and its notice.</summary>
    public void OnRewardMerat(long v) { Reward.Merat += v; ExpNotice?.Invoke(v); }
    /// <summary>Sub 7 (:1290): the talk's meso and its notice.</summary>
    public void OnRewardMeso(long v) { Reward.Meso += v; MesoNotice?.Invoke(v); }
    /// <summary>Sub 8 (:1300, "OnRewardExp" in the decompiled source): the talking maid's mood; no notice.</summary>
    public void OnRewardExp(int v) => Reward.Exp += v;
    /// <summary>Sub 9 (:1307): the affinity; no notice.</summary>
    public void OnRewardAffinity(int v, bool jackpot) { Reward.Affinity += v; if (jackpot) Reward.Jackpot = true; }

    /// <summary>One NpcTalk message: true when it was a reward. <paramref name="items"/> is asked for only by an item reward.</summary>
    public bool Take(Ms2.Net.Packets.NpcTalkMessage m, Func<ItemDataTable> items)
    {
        switch (m)
        {
            case Ms2.Net.Packets.NpcTalkMessage.RewardItems x: OnRewardItems(x.Items, items()); return true;
            case Ms2.Net.Packets.NpcTalkMessage.RewardMerat x: OnRewardMerat(x.Amount); return true;
            case Ms2.Net.Packets.NpcTalkMessage.RewardMeso x: OnRewardMeso(x.Amount); return true;
            case Ms2.Net.Packets.NpcTalkMessage.RewardExp x: OnRewardExp(x.Amount); return true;
            case Ms2.Net.Packets.NpcTalkMessage.RewardAffinity x: OnRewardAffinity(x.Amount, x.Jackpot); return true;
            default: return false;
        }
    }
}
