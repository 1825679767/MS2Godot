namespace Ms2.Ui.Hud;

/// <summary>
/// The scene changes that drop the message box queue and close every shown box (FUN_14151f460(1) = <see cref="MessageBoxQueue.Clear"/>).
/// A same-server field change is one too: the old field's unload (WorldService::HandleWorldLoadedMessage result 7,
/// worldservice_1.cpp:3815-3826 -> FUN_141bcf8d0, :5756 -> GFxSceneService::FUN_1422ba210, gfxsceneservice.cpp:187 ->
/// UISceneGame::vfunc_56, uiscenegame.cpp:300 -> UISceneEntity::vfunc_56, uisceneentity.cpp:220 -> UISceneGamePlay::vfunc_56
/// @0x141aca500, uiscenegame.cpp:1150) runs CUIService::FUN_141ada610(0x620001d) and so CloseClosableDialogs (<see cref="FieldUnloaded"/>).
/// The new field's load (FUN_141bbc1d0 -> GFxSceneService::FUN_1422ba150 -> UISceneEntity::vfunc_53, worldservice_1.cpp:3392) closes
/// nothing.
/// STILL-OPEN: UISceneGameCinematicPlay declares a vfunc_53 (uiscenegamecinematicplay.h:33) whose body is not in the decompile.
/// </summary>
public static class SceneChange
{
    /// <summary>CStateService::FUN_1417e25a0 @0x1417e25a0 (statemanager.cpp:1572-1576) on a scene change to another state
    /// (the GameToGame move, networkservice.cpp:953, scene 0x620003b; the state manager's other switches).</summary>
    public static void StateChanged() { MessageBoxQueue.Clear(1); SceneLeft?.Invoke(); }

    /// <summary>
    /// The game scene is left: UISceneGame::vfunc_49 (@0x141ac74f0, uiscenegame.cpp:218) runs CUIService::FUN_141ada610 -> CloseClosableDialogs
    /// (@0x141adc050, uiservice.cpp:1496), which closes every open dialog that did not set flag 2. The scene's vfunc_49 runs only from
    /// GFxSceneService::SetScene (gfxsceneservice.cpp:103-150), i.e. at a scene state change (<see cref="StateChanged"/>, the GameToGame move) and at
    /// CSceneStateGame::OnLeave (<see cref="GameSceneLeft"/>); the scene's other leave work (the party and guild clears) runs there only.
    /// The HUD closes its dialogs on this. A field unload closes the same dialogs without this event (<see cref="FieldUnloaded"/>).
    /// </summary>
    public static event Action SceneLeft;

    /// <summary>CSceneStateGame::OnLeave @0x14170bfd0 (scenestategame.cpp:1318): CUIService::CloseClosableDialogs @0x141adc050
    /// (uiservice.cpp:1496) opens with FUN_14151f460(1); the game scene is left for the character select or the login.</summary>
    public static void GameSceneLeft() { MessageBoxQueue.Clear(1); SceneLeft?.Invoke(); }

    /// <summary>The box half of CloseClosableDialogs (FUN_14151f460(1), uiservice.cpp:1498) at a field unload (UISceneGamePlay::vfunc_56,
    /// uiscenegame.cpp:1150, see the class doc); the HUD closes the dialogs (<see cref="DialogGates.CloseClosable"/>). It fires no
    /// <see cref="SceneLeft"/>: the scene itself is kept.</summary>
    public static void FieldUnloaded() => MessageBoxQueue.Clear(1);
}
