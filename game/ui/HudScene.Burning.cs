using System;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The burning level-up event's client side (GameEventBurningLevelupCli, gameeventcli.cpp:1141-1330) on the HUD: the reward widget's
/// feed and claim (<see cref="BurningEventWidgetController"/>), the EventReward replies each running event handles (FUN_140ce7250
/// @0x140ce7250: 0x0f updates the widget, 0x11 shows the jumping item notice) and the level-up notices (vfunc_10 @0x140ce65f0).
/// </summary>
public partial class HudScene
{
    BurningEventWidgetController burningWidget;
    Action unwatchBurning;

    /// <summary>The burning widget controller fed from the session (vfunc_84/85/86 read the held contexts, the event values and the
    /// character id; the reward button sends EventReward 0x0f).</summary>
    BurningEventWidgetController NewBurningWidget(Ms2Godot.Net.LiveSession live)
    {
        burningWidget = new BurningEventWidgetController(hudModel)
        {
            Events = live?.BurningLevelups,
            Values = () => live?.UserValues,
            CharacterId = () => live?.Me.User?.CharacterId ?? 0,
            SendClaim = id => live?.SendBurningLevelupReward(id),
        };
        return burningWidget;
    }

    /// <summary>Once per scene: the EventReward replies and the own level changes the running burning events listen to.</summary>
    void WatchBurning(Ms2Godot.Net.LiveSession live)
    {
        unwatchBurning?.Invoke();
        unwatchBurning = null;
        if (live == null) return;
        Action<BurningLevelupReply> onReply = r =>
        {
            if (r.Type == BurningLevelupReply.RewardTaken)
            {
                // Each running event's handler calls the widget's FUN_140c5a100 (UpdateData; the reply is raised only while one runs).
                burningWidget?.UpdateData();
            }
            else foreach (var box in live.BurningLevelups.JumpingItemBoxes(r.EventId)) ShowBurningBox(box);
        };
        Action<int, int> onLevel = (was, now) =>
        {
            foreach (var box in live.BurningLevelups.LevelBoxes(was, now, live.UserValues, live.Me.User?.CharacterId ?? 0)) ShowBurningBox(box);
        };
        live.BurningLevelupReplied += onReply;
        live.OwnLevelChanged += onLevel;
        unwatchBurning = () => { live.BurningLevelupReplied -= onReply; live.OwnLevelChanged -= onLevel; };
    }

    /// <summary>
    /// The burning message box (vfunc_10 and FUN_140ce7250): CreateMessageBox(0x2a, StringFormat(GetStringCommonByKey(key))), button preset 3,
    /// and with an item a CMsgBoxDataItem: a new CItem of the item's id and rarity (FUN_140523c40), its count clamped to the slot (SetCountClamped),
    /// its name coloured by rarity, the count and icon type 0x411 (SetItem: flag 1); then shown (FUN_140d73c60).
    /// </summary>
    void ShowBurningBox(BurningLevelupEvents.Box b)
    {
        var tables = hudModel.Tables;
        var box = MessageBoxQueue.Create(BurningLevelupEvents.BoxType, Ms2.Quest.ClientFormat.Format(tables.Common(b.TextKey) ?? ""), null, "");
        if (box == null) return;
        box.SetButtonPreset(3);
        if (b.Item is { } it && Ms2.Ui.Items.Item.Create(tables.Items, it.ItemId, it.Rank) is { } item)
        {
            item.SetCountClamped(it.Count);
            var e = new MessageBoxItem { Item = item, Count = (int)item.Count, IconType = 0x411 };
            e.SetName(tables.ItemName(it.ItemId) ?? "", true, item.Rarity, tables.Items.TextColor);
            box.Flags |= 1;
            box.ItemEntry = e;
        }
        MessageBoxQueue.Show(box);
    }
}
