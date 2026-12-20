namespace Ms2.Ui.Hud;

/// <summary>
/// UIAdventureLevelOldDialog (UI id 0x4f87, ms2/client/ms2/uiadventurelevelolddialog.cpp): the adventure level dialog the
/// exp bar's click (@0x140ba7660) and the game menu's entry 51 open while feature 0xfb is off (CSceneStateGame::OnPrestige
/// kind 4 refreshes it instead of 0x4f67, scenestategame.cpp:8871-8897). It is the same dialog without the mission list:
/// FillLevelGuide (@0x140ba5ab0), the level and exp (FUN_140ba5c30), FillAbilityList (@0x140ba5d20), the ability tooltip
/// (vfunc_49 @0x140ba5790), the bound reward slots (FUN_140ba63d0, FUN_140ba66a0) and onReceiveItem, which sends
/// SendPrestige (@0x140ba6a10, mode 3) for a reward that is not stat points. Its status listener refreshes on events
/// 0x11 and 0x12 as the new dialog's does (vfunc_oa0_30 @0x140ba5950, vfunc_oa0_31 @0x140ba59f0).
/// </summary>
public sealed class AdventureLevelOldController : AdventureLevelController
{
    public override string TypeName => "AdventureLevelOldDialog";      // GetTypeName (@0x140ba54f0)
    public override string Movie => "uiadventurelevelolddialog";
    protected override bool TweenEnabled => true;   // UIAdventureLevelOldDialog ctor: SetTweenEnabled(1) (uiadventurelevelolddialog.cpp:197)
    protected override bool HasMissions => false;
}
