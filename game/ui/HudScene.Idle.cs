using Godot;
using Ms2.Formats.Options;

namespace Ms2Godot.Ui;

public partial class HudScene
{
    /// <summary>For the idle frame cap (<see cref="IdleFrameCapHost"/>, once a second): whether something goes on in the field
    /// that needs the full rate although nobody touches anything. A fight, a dungeon, PvP, a minigame, a scene, a trade, fishing,
    /// building, a queue, and an own player who moves or plays an instrument.</summary>
    internal bool SomethingGoesOn(IdleFrameCap cap)
    {
        var c = BuildPhotoModeContext();
        if (c.InCombat || c.IsPvp || c.IsSurvival || c.IsMinigameOrEvent || c.InCutScene || c.TriggerCameraRunning || c.InFishing || c.InCubeMode) return true;
        if (Net.LiveSession.Instance is { } live && (live.SelfInBattle || live.InDungeonField || Ms2.Ui.Hud.WaitingQueues.Any(live.PvpManager, live.Party))) return true;
        if (TradeOpen) return true;
        if (player == null || !IsInstanceValid(player)) return false;
        var place = player.GlobalPosition;
        return cap.Moved(place.X, place.Y, place.Z) || !AtRest(player.State);
    }

    /// <summary>The states a player can be left in for long with nothing to watch: standing, sitting on furniture, a pose, a
    /// climb with no key held, dead. Every other one (an instrument, a dance, a fall) is something going on.</summary>
    static bool AtRest(Player.MoveState s) => s is Player.MoveState.Idle or Player.MoveState.Ladder or Player.MoveState.Rope
        or Player.MoveState.Climb or Player.MoveState.EmotionIdle or Player.MoveState.UseFurniture or Player.MoveState.Dead or Player.MoveState.Swim;
}
