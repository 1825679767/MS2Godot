namespace Ms2Godot.Ui;

/// <summary>
/// The session handlers this HUD adds outside its unwatch list, removed as the HUD leaves the tree (a logout to character
/// select, a field change): the live session outlives the HUD, so a handler left on it would run a freed HUD's code on the
/// next login's packets. The box dialogs close, so their answer handlers (ItemScriptBoxResulted, ItemScriptTreasureMapped,
/// ItemBoxResulted) go with them and the gacha machine's rolling sound stops with its unload.
/// </summary>
public partial class HudScene
{
    void UnwatchSessionLeftovers()
    {
        if (Settings.RememberUtilityPanels)
        {
            minimapSide?.SaveTransform();
            questGuideSide?.SaveTransform();
        }
        CloseGachaBoxMovie();
        CloseLulluBoxMovie();
        ClosePetBoxMovie();
        ClosePetTrainingMovie();
        ClosePetSystemMovie();
        CloseOtherPetMovie();
        CloseTreasureMapMovie();
        CloseJobChangeMovie();
        CloseGambleMovie();
        ExitItemPreviewHud();
        FreeItemPreviewView();
        lapenshardBar?.Hide();   // CUIService::FUN_141adad20(0x620001d) -> FUN_141add0b0(0x4f73) (uiservice.cpp:896): UILapenshardShieldBar::vfunc_3
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live != null) live.SetVisibleUiOf -= ApplySetVisibleUi;
        if (live != null && itemBoxAnswer != null) live.ItemBoxResulted -= itemBoxAnswer;
        itemBoxAnswer = null;
        if (live != null) UnbindTalkDialogs(live);
        UnbindPetWindows(live);
        unwatchMastery?.Invoke();
        unwatchMastery = null;
        unwatchLapenshard?.Invoke();
        unwatchLapenshard = null;
        unwatchOwnSkill?.Invoke();
        unwatchOwnSkill = null;
        unwatchStorage?.Invoke();
        unwatchStorage = null;
        unwatchBirthday?.Invoke();
        unwatchBirthday = null;
        unwatchMinigames?.Invoke();
        unwatchMinigames = null;
        unwatchItemBillboard?.Invoke();
        unwatchItemBillboard = null;
        unwatchInstrument?.Invoke();
        unwatchInstrument = null;
        CloseWriteMusic();
        CloseConcert();
        ugc?.CancelAll();
        if (ugc != null)
        {
            Field.Active?.BannerPictures?.Detach();
            if (Ms2Godot.Net.LiveSession.Instance is { } ls && ReferenceEquals(ls.BannerPictures, ugc.BannerPictures)) ls.BannerPictures = null;
            ugc.BannerPictures.Clear();
            ugc.Samples.Delete();        // ~CUgcManager: DeleteMappedFiles
        }
        meratMarket?.CloseAtOnce();
        meratRegister?.CloseAtOnce();
        blueprintMarket?.CloseAtOnce();
        unwatchAllianceQuest?.Invoke();
        unwatchAllianceQuest = null;
        unwatchEnchantScroll?.Invoke();
        unwatchEnchantScroll = null;
        unwatchAttend?.Invoke();
        unwatchAttend = null;
        unwatchMyInfo?.Invoke();
        unwatchMyInfo = null;
        unwatchCloset?.Invoke();
        unwatchCloset = null;
        if (hudModel?.Keys != null) hudModel.Keys.ClosetTabName = null;
        CinematicUnwire();
        if (cooltimesWired != null && playerInfo != null)
        {
            cooltimesWired.Started -= playerInfo.OnCooldownStarted;
            cooltimesWired.Ended -= playerInfo.OnCooldownEnded;
            cooltimesWired.Started -= BagCooldownStarted;
            cooltimesWired.Ended -= BagCooldownEnded;
            cooltimesWired.SlotRefresh -= playerInfo.QueueSlotRefresh;
            if (cooldownFeedbackTracker != null)
            {
                cooltimesWired.Started -= cooldownFeedbackTracker.OnCooldownStarted;
                cooltimesWired.Ended -= cooldownFeedbackTracker.OnCooldownEnded;
            }
        }
        cooldownFeedbackTracker?.Clear();
        cooltimesWired = null;
        bagCooldownWorld = null;
        slotRefreshWorld = null;
        slotRefreshStamp.Clear();
    }
}
