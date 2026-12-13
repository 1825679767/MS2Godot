using Ms2.Ui.Hud;

namespace Ms2Godot.Net;

public partial class LiveSession
{
    /// <summary>
    /// The own player of ItemChangeBeauty (unit_140d1ae30_itemfunctiondispatch.cpp:873): GetScale (the body's scale), IsDead, the
    /// battle stance (vfunc_65), cube mode, the craft's lift, a live breakable marker under the player, and the state the call
    /// state check (FUN_141527160) reads.
    /// </summary>
    public ChangeBeautyFacts ChangeBeautyWorld()
    {
        bool has = selfObject >= 0 && player != null && IsInstanceValid(player);
        if (!has) return default;
        return new ChangeBeautyFacts(true, player.Visual is { } v ? v.Scale.X : 1f, Me.Dead, player.InBattle, player.Craft.InCubeMode,
            player.Craft.HoldsLift, player.StandsOnLiveBreakable, InteractPlayerStateId(), OwnCurSubStateNow);
    }
}
