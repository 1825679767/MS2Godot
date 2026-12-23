using Ms2.Ui.Skills;

namespace Ms2.Ui.Hud;

/// <summary>
/// Field-leave HUD overlay unload for CUIService::FUN_141adad20(0x620001d) (uiservice.cpp:872-898), invoked from
/// UISceneGamePlay::vfunc_56 (uiscenegame.cpp:1150-1157, HudScene.WorldUnLoadComplete). Unlike UIDialogs closed by
/// <see cref="DialogGates.CloseClosable"/>, these UIHeadUpDisplay / UIObject overlays are unloaded directly by class id
/// on every field leave so transient state does not carry across warps.
/// </summary>
public static class FieldHudUnload
{
    public readonly struct Overlays
    {
        public KillCountController KillCount { get; init; }                             // 0x4e51 (uiservice.cpp:875)
        public GuideEventController GuideEvent { get; init; }                           // 0x4e53 (uiservice.cpp:877)
        public ActionTooltipController ActionTooltip { get; init; }                     // 0x4e5c (uiservice.cpp:880)
        public GuildFlagTooltipController GuildFlagTooltip { get; init; }               // 0x4ea8 (uiservice.cpp:881)
        public PopupMenuController PopupMenu { get; init; }                             // 0x4e39 (uiservice.cpp:882)
        public RewardNotifyController RewardNotify { get; init; }                       // 0x4e5d (uiservice.cpp:883)
        public CastingBarController CastingBar { get; init; }                           // 0x4e72 (uiservice.cpp:884)
        public SidePopupTalkController SidePopup { get; init; }                         // 0x4f57 (uiservice.cpp:890)
        public FameContentsNotifyController FameNotify { get; init; }                   // 0x4f5a (uiservice.cpp:891)
        public MicroGameRpsController MicroRps { get; init; }                           // 0x4f60 (uiservice.cpp:893)
        public MicroGameCoupleDanceController MicroDance { get; init; }                 // 0x4f70 (uiservice.cpp:894)
        public MicroGameCoupleDanceMessageController MicroDanceMessage { get; init; }   // 0x4f72 (uiservice.cpp:895)
        public ILapenshardShieldBar LapenshardBar { get; init; }                        // 0x4f73 (uiservice.cpp:896)
        public HouseMarkController HouseMark { get; init; }                             // 0x4e88 (uiservice.cpp:897)
        public StanceBarController StanceBar { get; init; }                             // 0x4f9a (uiservice.cpp:898)
    }

    /// <summary>
    /// Tracks CUIService::m_mapOpen2[0x620001d] (uiservice.cpp:793-800, 860-868): once a leave path
    /// (SceneChange.SceneLeft on GameToGame or WorldUnLoadComplete on same-server warp) has unloaded
    /// the field's HUD overlays, a second leave call does nothing until WorldLoadComplete re-arms it
    /// for the next field entry.
    /// </summary>
    public struct Gate
    {
        bool unloaded;

        public bool IsUnloaded => unloaded;

        public bool UnloadOnce(in Overlays o)
        {
            if (unloaded) return false;
            unloaded = true;
            Unload(in o);
            return true;
        }

        public void Rearm() => unloaded = false;
    }

    /// <summary>Runs the field-leave unload/reset (CUIService::FUN_141adad20(0x620001d), uiservice.cpp:872-898) on every
    /// transient HUD overlay that outlives the field scene.</summary>
    public static void Unload(in Overlays o)
    {
        o.KillCount?.Unload();
        o.GuideEvent?.Hide();
        o.ActionTooltip?.HideAction();
        o.GuildFlagTooltip?.Hide();
        o.PopupMenu?.ClosePopup();
        o.RewardNotify?.Hide();
        o.CastingBar?.ResetForFieldUnload();
        o.SidePopup?.Unload();
        o.FameNotify?.Hide();
        o.MicroRps?.Unload();
        o.MicroDance?.Unload();
        o.MicroDanceMessage?.Unload();
        o.LapenshardBar?.Hide();
        o.HouseMark?.Clear();
        o.StanceBar?.ResetForFieldUnload();
    }
}
