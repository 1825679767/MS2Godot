using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2Godot.Tests;

/// <summary>A window or book asks the game through a hook that has a default answer, so a hook nobody sets fails nowhere else. Godot-bound
/// code cannot run in the test host: these read the game sources and fail when one of the hooks below is not set any more.</summary>
public class HookWiringGuardTests
{
    static string Source(string rel)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, rel);
            if (File.Exists(p)) return Regex.Replace(File.ReadAllText(p), @"\s+", " ");
        }
        Assert.Fail("source not found above the test directory: " + rel);
        return null;
    }

    [TestCase("game/ui/HudScene.Vip.cs", "ItemUsableState = PremiumItemUsableState,", TestName = "VipBenefitsAskTheItemsUsableState")]
    [TestCase("game/ui/HudScene.Vip.cs", "itemUse.UsableState(item)", TestName = "PremiumItemsUseThePlayersItemRules")]
    [TestCase("game/ui/HudScene.Vip.cs", "WornFor = item => inventory?.WornCompare(item),", TestName = "VipBenefitTooltipComparesWithTheWornItem")]
    [TestCase("game/ui/HudScene.PcBang.cs", "ItemUsableState = PremiumItemUsableState,", TestName = "PcBangGiftsAskTheItemsUsableState")]
    [TestCase("game/ui/HudScene.PcBang.cs", "PlaySound = key => FieldAudio.Instance?.PlayUi(key),", TestName = "PcBangWindowPlaysItsSounds")]
    [TestCase("game/ui/HudScene.VipGoodsShop.cs", "FormatPrice = (payType, amount, large) => large", TestName = "VipGoodsListShowsTheLargeCurrencyIcon")]
    [TestCase("game/ui/HudScene.cs", "SaveAutoFishingPackage = i => { GameOptions.Etc.AutoFishingLastPackageIndex = i; GameOptions.SaveCharacterSettings(); }", TestName = "AutoFishingPackageIsSaved")]
    [TestCase("game/ui/HudScene.cs", "SaveAutoInstrumentPackage = i => { GameOptions.Etc.AutoPlayInstrumentLastPackageIndex = i; GameOptions.SaveCharacterSettings(); }", TestName = "AutoPerformancePackageIsSaved")]
    [TestCase("game/ui/HudScene.cs", "PlayInstrumentAutoPlay = () => instrumentDialog?.AutoPlay == true,", TestName = "SmartPushReadsTheInstrumentWindowsAutoPlay")]
    [TestCase("game/ui/HudScene.SystemShopDialog.cs", "AutoInstrumentBuffId = () => SmartPushBuffId(\"AutoPlayInstrument\"),", TestName = "AutoPerformancePaneShowsItsBuff")]
    [TestCase("game/ui/HudScene.TypingGame.cs", "Input.IsPhysicalKeyPressed(Key.Key0 + i), pad = Input.IsPhysicalKeyPressed(Key.Kp0 + i)", TestName = "TypingGameReadsKeysByPosition")]
    [TestCase("game/ui/HudScene.Guild.cs", "book.ItemSlotMax = id =>", TestName = "GuildStorageSendKnowsTheStackLimit")]
    [TestCase("game/ui/HudScene.Guild.cs", "book.ItemHasStringTag0xd7 = id =>", TestName = "GuildStorageSendKnowsTheOnlyToMeTag")]
    [TestCase("game/net/LiveSession.cs", "AutoReject = () => GameOptions.AccountCommunity.DisableBuddyRequest,", TestName = "FriendRequestsFollowTheRefuseOption")]
    [TestCase("game/ui/HudScene.cs", "book.RefuseInvite = () => GameOptions.AccountCommunity.DisableGroupRequest;", TestName = "GroupChatInvitesFollowTheRefuseOption")]
    [TestCase("game/ui/HudScene.cs", "c.PlayerInCubeMode = () => Ms2Godot.Net.LiveSession.Instance?.CubeCraft.InCubeMode == true;", TestName = "AirTaxiIsRefusedInBuildMode")]
    [TestCase("game/ui/HudScene.DungeonRoom.cs", "c.DungeonOpenToday = id =>", TestName = "WorldMapHidesDungeonsClosedToday")]
    [TestCase("game/ui/HudScene.cs", "BlockingDialogOpen = () => PvpObserver != null || GuildTeamDialog != null,", TestName = "TargetBarStaysAwayFromTheMatchWindows")]
    [TestCase("game/ui/HudScene.Trade.cs", "book.CanOpenDialog = () => !GuideRefusesOpen(\"TradeDialogEx\");", TestName = "TradeRequestAsksTheDialogLimit")]
    [TestCase("game/ui/HudScene.cs", "MadeSound = () => FieldAudio.Instance?.PlayUi(\"PC_make_ugcItem\"),", TestName = "MakingADesignItemPlaysItsSound")]
    [TestCase("game/ui/HudScene.cs", "DesignTooltip = (id, grade) => Ms2.Ui.Items.ItemTooltip.ById(hudModel, 0x20, id, grade),", TestName = "DesignRowsHaveATooltip")]
    [TestCase("game/ui/HudScene.cs", "OpenWebUrl = WebBrowser.OpenExternal,", TestName = "BannerAddressOpensTheBrowser")]
    [TestCase("game/ui/HudScene.Beauty.cs", "new BeautyShopDialogController { CapSlotHidden = () =>", TestName = "BeautyShopKnowsTheHiddenCap")]
    [TestCase("game/ui/HudScene.Beauty.cs", "new BeautyStyleDialogController { CapSlotHidden = () =>", TestName = "StyleWindowKnowsTheHiddenCap")]
    [TestCase("game/ui/HudScene.Beauty.cs", "ItemNoticeText = id =>", TestName = "BeautyShopNamesTheUsedItem")]
    [TestCase("game/ui/HudScene.QuestNotices.cs", "TicketItemName = () =>", TestName = "AllianceTicketNoticeNamesTheItem")]
    [TestCase("game/ui/HudScene.Attend.cs", "ShowDetail = WebBrowser.Navigate,", TestName = "AttendanceDetailOpensTheBrowser")]
    [TestCase("game/ui/HudScene.Party.cs", "OwnTrophy = () => (int)(Ms2Godot.Net.LiveSession.Instance?.AchieveSum ?? 0),", TestName = "OwnMenuShowsTheTrophyCount")]
    [TestCase("game/ui/HudScene.BlackMarket.cs", "IsDead = () => live.Me.Dead,", TestName = "BlackMarketIsRefusedWhileDead")]
    [TestCase("game/ui/HudScene.BlackMarket.cs", "if (BlackMarketOpen) blackMarket.CheckDead();", TestName = "BlackMarketClosesOnDeath")]
    [TestCase("game/ui/HudScene.BlackMarket.cs", "book.PropertyProtectionTime = () => t.PropertyProtectionTime;", TestName = "BlackMarketNamesTheProtectionTime")]
    [TestCase("game/ui/HudScene.SmartRecommend.cs", "PlaySound = key => FieldAudio.Instance?.PlayUi(key),", TestName = "RecommendationPopupPlaysItsSound")]
    [TestCase("game/ui/HudScene.Mail.cs", "book.HasTutorial = FieldHasTutorial;", TestName = "MailIsQuietInTheTutorial")]
    [TestCase("game/ui/HudScene.SystemMail.cs", "live.Ontime.Flush();", TestName = "AnOnTimeEventBeforeTheHudIsShown")]
    [TestCase("game/ui/HudScene.cs", "live.StringUpdates.Attach(hudModel.Tables);", TestName = "StringUpdatesReachTheHudsTables")]
    [TestCase("game/net/LiveSession.cs", "if (first) DataCache.SetQuestRates(Factors.QuestRates);", TestName = "QuestRatesReachTheQuestTables")]
    [TestCase("game/scripts/Field.cs", "TriggerCamera.LookCenterBlocked = NearPlaneBlocked;", TestName = "LookCenterCameraTestsTheNearPlane")]
    [TestCase("game/scripts/Field.cs", "TriggerCamera.LookCenterInput = new Ms2.Ui.TargetLookCenterCamera.Input(", TestName = "LookCenterCameraGetsTheZoomAndTheKeys")]
    public void TheGameSetsTheHook(string file, string text) => Assert.That(Source(file), Does.Contain(text));
}
