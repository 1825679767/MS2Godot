using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>What ItemChangeBeauty reads of the own player (unit_140d1ae30_itemfunctiondispatch.cpp:873).</summary>
public readonly record struct ChangeBeautyFacts(bool HasPlayer, float Scale, bool Dead, bool Battle, bool CubeMode, bool HoldsLift,
    bool OnLiveBreakable, int StateId, int SubState);

public sealed partial class InventoryController
{
    public const string ChangeBeautyInvalidStateKey = "s_msg_item_err_change_beauty_invalid_state", ChangeBeautyKey = "s_msg_item_change_beauty";
    /// <summary>MyPC::FUN_141527160's argument of the beauty change: StateTaxiCall's id (0x25).</summary>
    public const int ChangeBeautyCallState = 0x25;

    /// <summary>The own player's facts for ItemChangeBeauty; null host: the item takes the old notice.</summary>
    public Func<ChangeBeautyFacts> ChangeBeautyWorld;

    /// <summary>
    /// ItemChangeBeauty @0x140d1e8d0: no function argument (0): nothing. A scale of 0.9 or less, 1.1 or more; dead, the battle stance
    /// (vfunc_65), cube mode, a craft lift (PC::FUN_141659690); a live breakable marker under the player (CBreakableObject::
    /// FUN_140ae0700, m_nSyncA != 0); a state that may not enter the call state (<see cref="OwnPcState.CanEnterCall"/>): the notice
    /// s_msg_item_err_change_beauty_invalid_state and 0. Else a type 0x11 box (s_msg_item_change_beauty, tag "use_function_item",
    /// the item's uid and entry, Enter not answering it); its yes uses the item.
    /// </summary>
    bool? ChangeBeauty(Item item)
    {
        if (ChangeBeautyWorld == null || !item.Data.HasFunction) return null;
        if (item.Data.FunctionArgInt(0, 0) == 0) return false;
        var w = ChangeBeautyWorld();
        if (!w.HasPlayer) return false;
        if (w.Scale <= 0.9f || w.Scale >= 1.1f || w.Dead || w.Battle || w.CubeMode || w.HoldsLift || w.OnLiveBreakable
            || !OwnPcState.CanEnterCall(ChangeBeautyCallState, w.StateId, w.SubState))
        {
            NoticeText?.Invoke(Model.Tables.Common(ChangeBeautyInvalidStateKey) ?? "");
            return false;
        }
        UseFunctionBox(item, Model.Tables.Common(ChangeBeautyKey) ?? "", noEnter: true);
        return true;
    }
}
