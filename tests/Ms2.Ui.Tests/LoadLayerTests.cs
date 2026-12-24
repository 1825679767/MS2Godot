using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// m_2c, the CommonDepth layer each entity's movie is loaded into (<see cref="UiController.LoadLayer"/>): the npc talk's scene
/// hides the field's layers (CUIService::FUN_141adb4c0(0), uiservice.cpp:1807) and the movies follow their layer, so an entity
/// in the wrong layer stays on screen through a talk (the HUD bars) or is hidden with it (the talk window itself).
/// </summary>
public class LoadLayerTests
{
    // LoadLayer reads only constants and IsDialog, so the controllers are made without their constructors' services.
    static int LayerOf<T>() where T : UiController => ((UiController)RuntimeHelpers.GetUninitializedObject(typeof(T))).LoadLayer;

    static readonly (Type Type, int Layer)[] Table =
    {
        (typeof(TalkCinematicController), CommonDepth.Cinematic),           // LoadSwf(0x1c), uitalkcinematic.cpp:194
        (typeof(CutSceneCinematicController), CommonDepth.Cinematic),       // uicutscenecinematic.cpp:120
        (typeof(CutSceneMovieController), CommonDepth.Cutscene),            // uicutscenemovie.cpp:69
        (typeof(ExpBarController), CommonDepth.ExpBar),                     // uiexpbar.cpp:83
        (typeof(AdventureLevelExpBarController), CommonDepth.AdventureLevelExpBar),
        (typeof(UpperHudController), CommonDepth.UpperHud),                 // uiupperhuddialog.cpp:228
        (typeof(UpperHpBarController), CommonDepth.UpperHpBar),             // uiupperhpbar.cpp:249
        (typeof(KillCountController), CommonDepth.KillCount),               // uikillcount.cpp:67
        (typeof(ChatBalloonController), CommonDepth.ChatBalloon),           // uiservice.cpp:952
        (typeof(BootyPopupController), CommonDepth.ChatBalloon),            // uibootypopup.cpp:58
        (typeof(PopupProfileImageController), CommonDepth.ChatBalloon),     // uiservice.cpp:953
        (typeof(EmoticonController), CommonDepth.Emoticon),                 // uiservice.cpp:948
        (typeof(BuffBalloonController), CommonDepth.HpBar),                 // uiservice.cpp:950
        (typeof(ActionTooltipController), CommonDepth.ActionGuide),         // uiactiontooltip.cpp:86
        (typeof(QuestNavigationController), CommonDepth.ActionGuide),        // client 0x1f (uiquestnavigation.cpp:502); under the windows, GitHub issue #151
        (typeof(RewardNotifyController), CommonDepth.HeadUpDisplay),        // uirewardnotify.cpp:155
        (typeof(FameContentsNotifyController), CommonDepth.HeadUpDisplay),  // uirewardnotify.cpp:691
        (typeof(SystemTextController), CommonDepth.SystemText),             // uisystemtext.cpp:140
        (typeof(ScreenMaskController), CommonDepth.ScreenMask),             // uiscreenmask.cpp:32
        (typeof(TopLayerNotifyController), CommonDepth.TopLayerNotify),     // uitoplayernotify.cpp:39
        (typeof(GuideEventController), CommonDepth.GuideEvent),             // uiguideeventarrow.cpp:102
        (typeof(MassiveEventController), CommonDepth.MassiveEvent),         // uimassiveevent.cpp:53
        (typeof(PopupMenuController), CommonDepth.PopupMenu),               // uipartydialog.cpp:1804
        (typeof(SidePopupTalkController), CommonDepth.PopupDialog),         // uisidepopuptalk_1.cpp:63
        (typeof(SmartPushStripController), CommonDepth.LowerBuiltinDialog), // uismartpush.cpp:78
        (typeof(MessageBoxController), CommonDepth.Dialog),                 // uimessagebox.cpp:374
        (typeof(CastingBarController), CommonDepth.HeadUpDisplay),          // the UICastingBar ctor sets 0x1f (uicameraeditdialog.cpp:908)
        (typeof(LoadingProgressController), CommonDepth.ClearScreen),       // uiloadingprogress.cpp:63
        (typeof(MicroGameCoupleDanceController), CommonDepth.ActionGuide),  // uimicrogamecoupledance.cpp:880 m_2c = 9
        (typeof(MicroGameRpsController), CommonDepth.ActionGuide),          // uimicrogamerps.cpp:870 m_2c = 9
        (typeof(MicroGameCoupleDanceMessageController), CommonDepth.MassiveEvent), // uimicrogamecoupledancemessage.cpp:31 m_2c = 0x1e
        (typeof(EpProgressController), CommonDepth.HpBar),                  // LoadSwf(3), uiepprogress.cpp:47
        (typeof(MouseCursorController), -1),                                // its own movie (gfxmanager.cpp:1151)
        (typeof(TooltipController), -1),                                    // its own movie (gfxmanager.cpp:1133)
        (typeof(InventoryController), CommonDepth.Dialog),                  // a UIDialog (uidialog.cpp:202)
        (typeof(CommunityPopupController), CommonDepth.Damage),             // a UIHeadUpDisplay (uiheadupdisplay.cpp:33)
        (typeof(ChangeJobEffectController), CommonDepth.Damage),            // a UIHeadUpDisplay (uichangejobeffect.h:14, uiheadupdisplay.cpp:33)
        (typeof(ChapterBookController), CommonDepth.GuideEvent),            // uichapterbook.cpp:56 m_2c = 0x23
        (typeof(RandomCouponController), CommonDepth.GuideEvent),           // uirandomcoupon.cpp:81 m_2c = 0x23, LoadSwf(m_2c) on show
        (typeof(SceneLoginController), CommonDepth.Scene),                  // a UISceneEntity: its ctor sets 0xc (uisceneentity.cpp:31)
        (typeof(CharacterListController), CommonDepth.Dialog),              // UIDialogs (uidialog.cpp:202) the port runs without the dialog frame
        (typeof(CharacterCreateSelectController), CommonDepth.Dialog),
        (typeof(LoginDialogController), CommonDepth.Dialog),
        (typeof(BirdHeadController), CommonDepth.NameTag),                                       // LoadSwf(2), uibirdhead.cpp:34
        (typeof(CubeUgcHeadController), CommonDepth.NameTag),                                    // uicubeugchead.cpp:37
        (typeof(PortalTooltipController), CommonDepth.NameTag),                                  // uidebugtooltip.cpp:32
        (typeof(ShieldBarController), CommonDepth.HpBar),                                        // LoadSwf(3), uiservice.cpp:940
        (typeof(SlimeEventBarController), CommonDepth.HpBar),                                    // LoadSwf(3), uiservice.cpp:957
        (typeof(TamingBarController), CommonDepth.HpBar),                                        // LoadSwf(3), uiservice.cpp:942
        (typeof(BannerController), CommonDepth.ChatBalloon),                                     // LoadSwf(7), uiservice.cpp:955
        (typeof(HouseMarkController), CommonDepth.ChatBalloon),                                  // uihousemark.cpp:590
        (typeof(MasteryObjectMarkController), CommonDepth.ChatBalloon),                          // uimasteryobjectmark.cpp:108
        (typeof(UgcCubeNoticePopupController), CommonDepth.ChatBalloon),                         // LoadSwf(7), uiugccubenoticepopup.cpp:62
        (typeof(BuildBtnGuideController), CommonDepth.Damage),                                   // uiheadupdisplay.cpp:33
        (typeof(GuildFlagTooltipController), CommonDepth.ActionGuide),                           // uiguildflagtooltip.cpp:65
        (typeof(BeautyShopDialogController), CommonDepth.Scene),                                 // uibeautyshopdialog.cpp:508
        (typeof(BeautyStyleDialogController), CommonDepth.Scene),                                // uibeautyshopstyledialog.cpp:782
        (typeof(BlueMarbleGameDialogController), CommonDepth.Scene),                             // uibluemarblegamedialog.cpp:133
        (typeof(CameraEditDialogController), CommonDepth.Scene),                                 // uicameraeditdialog.cpp:222
        (typeof(CardReverseGameDialogController), CommonDepth.Scene),                            // uicardreversegamedialog.cpp:105
        (typeof(GambleDialogController), CommonDepth.Scene),                                     // uigambledialog.cpp:67
        (typeof(IntroMovieController), CommonDepth.Scene),                                       // a UIVideoContents, uiupperhuddialog.cpp:1051
        (typeof(ItemColoringDialogController), CommonDepth.Scene),                               // uiitemcoloringdialog.cpp:253
        (typeof(ItemEditDialogController), CommonDepth.Scene),                                   // uiitemeditdialog.cpp:204
        (typeof(ItemEnchantTransformDialogController), CommonDepth.Scene),                       // uiitemenchanttransformdialog.cpp:101
        (typeof(ItemTreasureMapDialogController), CommonDepth.Scene),                            // uiitemtreasuremapdialog.cpp:89
        (typeof(JobChangeDialogController), CommonDepth.Scene),                                  // uijobchangedialog.cpp:113
        (typeof(MaidDialogController), CommonDepth.Scene),                                       // uimaiddialog.cpp:111
        (typeof(ManufactureDialogController), CommonDepth.Scene),                                // uimanufacturedialog.cpp:234
        (typeof(RouletteDialogController), CommonDepth.Scene),                                   // uirewardnotify.cpp:859
        (typeof(SceneGameBeautyShopController), CommonDepth.Scene),                              // uisceneentity.cpp:31
        (typeof(WeddingHallListDialogController), CommonDepth.Scene),                            // uiweddinghalllistdialog.cpp:48
        (typeof(QuestGuideController), CommonDepth.LowerBuiltinDialog),                          // uiquesteventlistener.cpp:337
        (typeof(SnowmanEventDialogController), CommonDepth.LowerBuiltinDialog),                  // uisnowmaneventdialog.cpp:87
        (typeof(GameMenuController), CommonDepth.BuiltinDialog),                                 // uibuiltindialog.cpp:21
        (typeof(HighlightGameMenuController), CommonDepth.BuiltinDialog),                        // uihighlightgamemenu.cpp:406
        (typeof(MainPlayerInfoController), CommonDepth.BuiltinDialog),                           // uibuiltindialog.cpp:21
        (typeof(RecallScrollNotifyController), CommonDepth.BuiltinDialog),                       // uibuiltindialog.cpp:21
        (typeof(ChaosDpsController), CommonDepth.Party),                                         // uichaosdpsdialog.cpp:95
        (typeof(IndividualDpsController), CommonDepth.Party),                                    // uiindividualdpsdialog.cpp:52
        (typeof(PartyController), CommonDepth.Party),                                            // uipartydialog.cpp:400
        (typeof(PartyDpsController), CommonDepth.Party),                                         // uipartydialog.cpp:1200
        (typeof(LapenshardShieldBarController), CommonDepth.UpperHpBar),                         // uilapenshardsystemdialog.cpp:907
        (typeof(TimerDialogController), CommonDepth.Timer),                                      // uitimerdialog.cpp:33
        (typeof(TimerGaugeDialogController), CommonDepth.Timer),                                 // uitimergaugedialog.cpp:47
        (typeof(TriggerTimerDialogController), CommonDepth.Timer),                               // uitriggertimerdialog.cpp:45
        (typeof(DungeonLobbyController), CommonDepth.FieldName),                                 // uidungeonlobby.cpp:48
        (typeof(AdPushDialogController), CommonDepth.Dialog),                                    // unit_140e3efd0_uiadpushdialog.cpp:206
        (typeof(AdPushLimitedDialogController), CommonDepth.Dialog),                             // uiadpushlimiteddialog.cpp:105
        (typeof(DtAttendPopupController), CommonDepth.Dialog),                                   // uidtattendpopup.cpp:48
        (typeof(DtEventDialogController), CommonDepth.Dialog),                                   // uidteventdialog.cpp:184
        (typeof(EnterEventFieldDialogController), CommonDepth.Dialog),                           // uientereventfielddialog.cpp:66
        (typeof(SmartRecommendNotifyDialogController), CommonDepth.Dialog),                      // uismartrecommendbillingdialog.cpp:268
        (typeof(WeddingAffinityDialogController), CommonDepth.Dialog),                           // uiweddingaffinitydialog.cpp:42
        (typeof(WeddingBillboardDialogController), CommonDepth.Dialog),                          // uiweddingbillboarddialog.cpp:121
        (typeof(WeddingDialogController), CommonDepth.Dialog),                                   // uiweddingdialog.cpp:89
        (typeof(FishingFloatDialogController), CommonDepth.PopupDialog),                         // uifishingfloatdialog.cpp:95
        (typeof(ReconnectTopLayerNotifyController), CommonDepth.PopupDialog),                    // uireconnecttoplayernotify.cpp:20
        (typeof(SmartRecommendBillingDialogController), CommonDepth.PopupDialog),                // uismartrecommendbillingdialog.cpp:104
        (typeof(DungeonRewardDialogController), CommonDepth.CinematicDialog),                    // uidungeonrewarddialog.cpp:294
        (typeof(ItemEnchantDialogController), CommonDepth.CinematicDialog),                      // uiitemenchantdialog.cpp:332
        (typeof(ItemMergeOptionDialogController), CommonDepth.CinematicDialog),                  // uiitemmergeoptiondialog.cpp:317
        (typeof(ItemRemakeOptionDialogController), CommonDepth.CinematicDialog),                 // uiitemenchantdialog.cpp:332
        (typeof(UnlimitedEnchantDialogController), CommonDepth.CinematicDialog),                 // uiunlimitedenchantdialog.cpp:118
        (typeof(WeddingGuestDialogController), CommonDepth.CinematicDialog),                     // uiweddingguestdialog.cpp:108
        (typeof(WeddingHallReservationDialogController), CommonDepth.CinematicDialog),           // uiweddinghallreservationdialog.cpp:99
        (typeof(WeddingInvitationDialogController), CommonDepth.CinematicDialog),                // uiweddinginvitationdialog.cpp:102
        (typeof(RevivalDialogController), CommonDepth.PopupMenu),                                // uirevivaldialog.cpp:156
        (typeof(EventIntroduceController), CommonDepth.MassiveEvent),                            // uieventintroduce.cpp:35
        (typeof(QuizDialogController), CommonDepth.MassiveEvent),                                // uiquizdialog.cpp:73
        (typeof(StanceBarController), CommonDepth.HeadUpDisplay),                                // unit_140ba2180_uistancesbar.cpp:24
        (typeof(BannerAdvertisingDialogController), CommonDepth.PopupModal),                     // uiattendgiftdialog.cpp:632
        (typeof(ChangeJobDialogController), CommonDepth.GuideEvent),                             // unit_140bd7e10_uichangejobdialog.cpp:64
    };

    /// <summary>The UIDialogs whose ctor leaves m_2c as the base ctor set it (uidialog.cpp:202).</summary>
    static readonly Type[] PlainDialogs =
    {
        typeof(AchieveController), typeof(AdventureLevelController), typeof(AdventureLevelOldController), typeof(AllianceQuestDialogController),
        typeof(ApartmentDialogController), typeof(ArcadeLifeBarController), typeof(ArcadeMainDialogController),
        typeof(ArcadeTextEffectDialogController), typeof(AttendGiftDialogController), typeof(AutoReviveCountDownController),
        typeof(BeautyListDialogController), typeof(BillDialogController), typeof(BingoEventDialogController), typeof(BirthdayCardDialogController),
        typeof(BlackMarketDialogController), typeof(BlueprintMarketDialogController), typeof(BossRewardPreviewDialogController),
        typeof(BurningEventWidgetController), typeof(CameraModeHelpDialogController), typeof(CashAttendDialogController),
        typeof(CashShopDialogController), typeof(CharacterAbilityController), typeof(ChatEmoticonDialogController),
        typeof(ClosetDialogController), typeof(ClubDialogController), typeof(CollectItemGroupEventDialogController), typeof(CommunityController),
        typeof(CommunityQueryController), typeof(ConstructHelpDialogController), typeof(CoupleActionDialogController),
        typeof(CoupleDanceEventDialogController), typeof(CubeBillDialogController), typeof(DailyMissionController),
        typeof(DarkStreamResultDialogController), typeof(DarkStreamScoreDialogController), typeof(DungeonClosingPhotoDialogController),
        typeof(DungeonControlCenterController), typeof(DungeonPopupRewardController), typeof(DungeonRoomDialogController),
        typeof(DungeonSearchController), typeof(DungeonSearchSelectController), typeof(DungeonSearchSettingController),
        typeof(DynamicActionDialogController), typeof(EnchantScrollDialogController), typeof(EnchantSelectDialogController),
        typeof(FamePointBoardController), typeof(FishingBookController), typeof(FittingDollDialogController),
        typeof(GalleryEventDialogController), typeof(GameDictionaryController), typeof(GameMakerMainDialogController), typeof(GameOptionController),
        typeof(GamePadMenuController), typeof(GameRankingDialogController), typeof(GemSettingDialogController), typeof(GlobalPortalController),
        typeof(GroupMessengerBrowserController), typeof(GroupMessengerController), typeof(GuideMovieDialogController), typeof(GuildDialogController),
        typeof(GuildHouseUpgradeDialogController), typeof(HideAndSeekResultDialogController), typeof(HomeInfoDialogController),
        typeof(HomeInfoEditDialogController), typeof(HomeInsideOptionDialogController), typeof(HomeMenuDialogController),
        typeof(HomeOptionDialogController), typeof(HomePasswordDialogController), typeof(HomeResizeDialogController),
        typeof(HomeSaveSlotDialogController), typeof(HomeSummonDialogController), typeof(HouseDemolishDialogController),
        typeof(HousingPointDialogController), typeof(IndividualPvPDialogController), typeof(InteriorBuildDialogController),
        typeof(InteriorPreviewDialogController), typeof(InviteGroupDialogController), typeof(InviteMentoringDialogController),
        typeof(ItemAutoUseOptionController), typeof(ItemBillboardDialogController), typeof(ItemBreakDialogController),
        typeof(ItemEventOpenBoxController), typeof(ItemExchangeScrollDialogController), typeof(ItemExtractionScrollDialogController),
        typeof(ItemGachaBoxDialogController), typeof(ItemGetOptionDialogController), typeof(ItemLockDialogController),
        typeof(ItemLulluBoxDialogController), typeof(ItemMergeRevertDialogController), typeof(ItemMultiOpenBoxController),
        typeof(ItemOptionCreateDialogController), typeof(ItemPetBoxDialogController), typeof(ItemPetTrainingDialogController),
        typeof(ItemPreviewController), typeof(ItemRemakeScrollDialogController), typeof(ItemRepackingScrollDialogController),
        typeof(ItemSocketScrollDialogController), typeof(ItemSocketSystemDialogController), typeof(KeySettingSelectController),
        typeof(KeyboardGuideDialogController), typeof(LapenshardSystemController), typeof(LearningQuestController), typeof(LevelUpGuideController),
        typeof(LevelUpPackageController), typeof(LevelUpPackageWidgetController), typeof(LoginNoticeController),
        typeof(LongTermAttendDialogController), typeof(MaidRecipeListDialogController), typeof(MailListController), typeof(MailSendDialogController),
        typeof(ManufactureStatusController), typeof(MarketBillDialogController), typeof(MasteryController), typeof(MentoringDialogController),
        typeof(MeratMarketDialogController), typeof(MeratMarketRegisterDialogController), typeof(MessengerController), typeof(MinimapController),
        typeof(MusicConcertDialogController), typeof(MyInfoController), typeof(NametagSymbolSettingController),
        typeof(NoticeDialogController), typeof(NpcDuelHpBarController), typeof(ObjectStoreDialogController), typeof(ObserveDialogController),
        typeof(OtherPetSystemDialogController), typeof(OxQuizDialogController), typeof(PartySearchDialogController),
        typeof(PartySearchRegisterDialogController), typeof(PaybackDialogController), typeof(PcBangDialogController),
        typeof(PerformanceDialogController), typeof(PetExtractionScrollDialogController), typeof(PetSystemDialogController),
        typeof(PhotoStudioMenuDialogController), typeof(PlayInstrumentDialogController), typeof(PopupNpcTalkController),
        typeof(PrizeMoneyDialogController), typeof(PvPGuildTeamDialogController), typeof(PvPGuildTeamResultDialogController),
        typeof(PvPKillLogController), typeof(PvPObserverDialogController), typeof(PvPRankDuelResultDialogController),
        typeof(PvPRankingDialogController), typeof(PvPResultDialogController), typeof(PvPTeamFlagGagueDialogController),
        typeof(PvPTeamResultDialogController), typeof(PvPTeamScoreDialogController), typeof(QuestDialogController),
        typeof(QuestPostBoxDialogController), typeof(QuizHostDialogController), typeof(QuizOxCreateDialogController),
        typeof(QuizOxSelectDialogController), typeof(QuizOxWelcomeDialogController), typeof(RankPvPDialogController),
        typeof(RealEstateDialogController), typeof(RealEstateSellController), typeof(ReportDialogController), typeof(RpsEventDialogController),
        typeof(SelectItemBoxController), typeof(SelectSuperWorldChatController), typeof(ServerListDialogController),
        typeof(ShadowExpeditionBossBarController), typeof(ShopController), typeof(SkillBookAutoDistributeController), typeof(SkillBookTreeController),
        typeof(SkillCompactControlController), typeof(SkillPreviewController), typeof(StampEventDialogController), typeof(StoreDialogController),
        typeof(SurveyDialogController), typeof(SystemMailNotifyDialogController), typeof(SystemMenuController), typeof(SystemShopController),
        typeof(TalkPanelSettingController), typeof(TimeRunEventDialogController), typeof(TokenPocketController), typeof(TradeDialogController),
        typeof(TriggerEditorDialogController), typeof(TypingGameDialogController), typeof(UgcBannerDialogController),
        typeof(UgcBlueprintCreateDialogController), typeof(UgcCameraDialogController), typeof(UgcCubeNoticeDialogController),
        typeof(UgcCubePaletteDialogController), typeof(UgcImageUploadController), typeof(UgcItemEditDialogController),
        typeof(UgcModelHouseDialogController), typeof(UgcPortalDialogController), typeof(UgcPvpControlDialogController), typeof(VipDialogController),
        typeof(VipGoodsShopDialogController), typeof(VisitorsBookDialogController), typeof(WatchAGameDialogController),
        typeof(WebBrowserDialogController), typeof(WebBrowserPopupController), typeof(WhisperNotifyController),
        typeof(WorldChampionRewardDialogController), typeof(WorldMapController), typeof(WriteMusicDialogController),
    };

    /// <summary>Windows with no class in the client this port follows: our own Design Lab windows over the client's list and mail
    /// windows, the survival windows, which follow a later client's data, and the field rewards of a server with extensions.
    /// They keep the dialogs' layer.</summary>
    static readonly Type[] WithoutAClientClass =
    {
        typeof(DesignLabBrowseController), typeof(DesignLabEditorController), typeof(MapleSurvivalBuyBundleDialogController),
        typeof(MapleSurvivalDialogController), typeof(MapleSurvivalPassDialogController), typeof(MapleSurvivalSkinDialogController),
        typeof(RewardDashboardDialogController), typeof(StormBarController), typeof(SurvivalGameResultDialogController), typeof(SurvivalKillLogDialogController),
        typeof(SurvivalObserverDialogController),
    };

    [Test]
    public void EachEntityLoadsIntoItsClientLayer()
    {
        var wrong = new List<string>();
        foreach (var (type, layer) in Table)
        {
            var c = (UiController)RuntimeHelpers.GetUninitializedObject(type);
            if (c.LoadLayer != layer) wrong.Add($"{type.Name}: {c.LoadLayer}, want {layer}");
        }
        foreach (var type in PlainDialogs.Concat(WithoutAClientClass))
        {
            int layer = ((UiController)RuntimeHelpers.GetUninitializedObject(type)).LoadLayer;
            if (layer != CommonDepth.Dialog) wrong.Add($"{type.Name}: {layer}, want {CommonDepth.Dialog}");
        }
        Assert.That(new CartoonBook(() => null).Layer, Is.EqualTo(CommonDepth.Dialog), "the story book, whose layer its opener may change");
        Assert.That(wrong, Is.Empty);
    }

    /// <summary>A controller that is not in the lists above has not been compared with the client's class. The story book's layer is
    /// its opener's, and the drawn message box's own controller takes the layer of the message box's.</summary>
    [Test]
    public void EveryControllerIsInTheTable()
    {
        var listed = Table.Select(r => r.Type).Concat(PlainDialogs).Concat(WithoutAClientClass)
            .Append(typeof(CartoonDialogController)).Append(typeof(MessageBoxWindowHost.Side)).ToList();
        Assert.That(listed, Is.Unique);
        Assert.That(listed.Where(t => t.IsAbstract), Is.Empty, "a base class has no movie of its own");
        var all = typeof(UiController).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(UiController)) && !t.IsAbstract);
        Assert.That(all.Except(listed).Select(t => t.Name), Is.Empty, "no row for these controllers");
    }

    /// <summary>The windows an npc's talk opens (the open-dialog actions the npc scripts of the data name, and the guest list the
    /// invitation opens) are in a layer the talk keeps, else the talk that opens them hides them.</summary>
    [Test]
    public void TheWindowsATalkOpensStayVisibleInTheTalk()
    {
        var layers = new MovieLayers();
        layers.EnterTalk();
        foreach (var (name, layer) in new (string, int)[]
                 {
                     ("WeddingHallReservationDialog", LayerOf<WeddingHallReservationDialogController>()),
                     ("WeddingInvitationDialog", LayerOf<WeddingInvitationDialogController>()),
                     ("WeddingGuestDialog", LayerOf<WeddingGuestDialogController>()),
                     ("ItemEnchantDialog", LayerOf<ItemEnchantDialogController>()),
                     ("ItemEnchantTransformDialog", LayerOf<ItemEnchantTransformDialogController>()),
                     ("ItemMergeOptionDialog", LayerOf<ItemMergeOptionDialogController>()),
                     ("ItemRemakeOptionDialog", LayerOf<ItemRemakeOptionDialogController>()),
                     ("UnlimitedEnchantDialog", LayerOf<UnlimitedEnchantDialogController>()),
                     ("ItemTreasureMapDialog", LayerOf<ItemTreasureMapDialogController>()),
                     ("JobChangeDialog", LayerOf<JobChangeDialogController>()),
                     ("MaidDialog", LayerOf<MaidDialogController>()),
                     ("ManufactureDialog", LayerOf<ManufactureDialogController>()),
                     ("RouletteDialog", LayerOf<RouletteDialogController>()),
                     ("GambleDialog", LayerOf<GambleDialogController>()),
                     ("BeautyShopDialog", LayerOf<BeautyShopDialogController>()),
                     ("BeautyStyleDialog", LayerOf<BeautyStyleDialogController>()),
                 })
        {
            Assert.That(layers.IsVisible(layer), Is.True, $"{name}: layer {layer} is hidden in the talk");
            Assert.That(layer, Is.LessThan(CommonDepth.Cinematic), $"{name} is drawn under the talk window");
        }
    }

    /// <summary>The quest navigation is under the windows (GitHub issue #151) in a layer the client's 0x1f layer's switches also drive:
    /// the beauty shop and the mini games show layer 0xb again (uiservice.cpp:831,848) but keep 0x1f hidden.</summary>
    [Test]
    public void QuestNavigationMatchesHeadUpDisplayHideSwitches()
    {
        int nav = LayerOf<QuestNavigationController>();
        Assert.That(nav, Is.LessThan(CommonDepth.Dialog));
        void Check(string what, Action<MovieLayers> step)
        {
            var layers = new MovieLayers();
            step(layers);
            Assert.That(layers.IsVisible(nav), Is.EqualTo(layers.IsVisible(CommonDepth.HeadUpDisplay)), what);
        }
        Check("beauty shop", l => l.EnterSubScene(SubSceneId.BeautyShop));
        Check("mini game", l => l.EnterSubScene(SubSceneId.MiniGame));
        Check("talk", l => l.EnterTalk());
        Check("cut scene", l => l.EnterCutScene());
        Check("ui hidden", l => l.EnterUiHidden());
        for (int s = 0; s <= 3; s++) { int step = s; Check($"step {step}", l => l.SetVisibleStep(step)); }
    }

    [Test]
    public void TheTalkHidesTheHudBarsAndKeepsTheTalkWindow()
    {
        var layers = new MovieLayers();
        layers.EnterTalk();
        foreach (var hidden in new[] { LayerOf<ExpBarController>(), LayerOf<UpperHudController>(), LayerOf<UpperHpBarController>(),
                     LayerOf<ChatBalloonController>(), LayerOf<QuestNavigationController>(), LayerOf<InventoryController>(),
                     LayerOf<CastingBarController>(), LayerOf<ActionTooltipController>(), LayerOf<SmartPushStripController>() })
            Assert.That(layers.IsVisible(hidden), Is.False, $"layer {hidden}");
        foreach (var kept in new[] { LayerOf<TalkCinematicController>(), LayerOf<SystemTextController>(), LayerOf<ScreenMaskController>(),
                     LayerOf<EmoticonController>(), LayerOf<CutSceneMovieController>(), LayerOf<TopLayerNotifyController>() })
            Assert.That(layers.IsVisible(kept), Is.True, $"layer {kept}");
        layers.LeaveTalk();
        foreach (var back in new[] { LayerOf<ExpBarController>(), LayerOf<UpperHudController>(), LayerOf<InventoryController>() })
            Assert.That(layers.IsVisible(back), Is.True, $"layer {back} after the talk");
    }
}
