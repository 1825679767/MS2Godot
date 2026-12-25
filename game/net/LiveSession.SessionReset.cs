using System;
using System.Collections.Generic;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Guide;
using Ms2Godot.Flow;

namespace Ms2Godot.Net;

/// <summary>
/// Central session reset registry for <see cref="LiveSession"/>: every per-character and per-account timer, socket,
/// cache, book, event store, and UI input lock is registered here once so returning to the Login screen leaves zero
/// leftovers across relogs or account/character switches. User settings (<see cref="Settings"/>,
/// <see cref="GameOptions"/>, keybind files), <see cref="Session.ServerId"/> / <see cref="Session.Channel"/>, and the
/// daily chat log file handle (<see cref="Ui.HudScene.ChatLog"/>'s <c>FileLogger</c>) stay intact.
/// </summary>
public partial class LiveSession
{
    readonly SessionResetRegistry sessionResets = new();
    bool sessionResetsBuilt;

    SessionResetRegistry EnsureSessionResets()
    {
        if (sessionResetsBuilt) return sessionResets;
        sessionResetsBuilt = true;
        var r = sessionResets;
        r.Failed = (name, e) => Godot.GD.PushError($"live: session reset '{name}' failed: {e}");

        // 1. In-flight moves, reconnect state, sockets, and timers
        r.Register("pendingMove", () => { CancelPendingMove(); Migrating = false; });
        r.Register(nameof(seamless), () => { seamless.Clear(); keptMap = 0; });   // a channel change on a kept field
        r.Register(nameof(channelBody), () => channelBody = null);
        r.Register(nameof(entryHold), () => entryHold.Clear());
        r.Register(nameof(entryNotices), () => entryNotices.Clear());
        r.Register(nameof(oldLayers), () => FreeOldLayers(all: true));
        r.Register(nameof(attachedField), () => attachedField = default);
        r.Register(nameof(channelLayers), () => channelLayers.Clear());
        r.Register("reconnect", ResetReconnect);
        r.Register("musicReadAhead", FieldAudio.ResetSession);   // a read ahead of the left session's next cue is not kept
        r.Register(nameof(autoFind), () => AutoFindFieldLeave());
        r.Register(nameof(idleTimer), () => idleTimer?.Clear());
        r.Register(nameof(FieldTimer), () => FieldTimer.Clear());
        r.Register(nameof(game), () =>
        {
            var oldGame = game;
            game = null;
            gameGeneration++;   // a late give-up or session end of the dropped transport does not run a second leave
            oldGame?.Dispose();
        });
        r.Register(nameof(login), () =>
        {
            var oldLogin = login;
            login = null;
            leavingLogin = false;
            oldLogin?.Dispose();
        });
        r.Register(nameof(savedAddress), () =>
        {
            savedAddress.Clear();
            activeGameEndpoint = default;
            serverChannel = 1;
            fallbackChannel = 1;
            channelTabs = Array.Empty<ushort>();
            classTable = new ushort[8];
            pickedServer = null;
        });
        r.Register(nameof(delayed), () => { delayed?.Clear(); held = default; heldFrom = null; });

        // 2. Front-end login state & account metadata
        r.Register(nameof(keptList), () => { keptList = null; keptUser = null; keptPassword = null; });
        // the login server's dialect: the next login sets it again (FetchServerListAsync), so a single player game started from
        // the launcher after a session on an extended server files items by the stock tab rule
        r.Register("serverDialect", () => Ms2.Net.ServerDialects.Current = Ms2.Net.ServerDialect.Stock);
        // the server's balance numbers: a single player game started after the session has the data files' ones
        r.Register(nameof(balance), () => { ResetBalance(); balancePacks = null; });
        r.Register(nameof(ChannelLoads), () => { ChannelLoads.Clear(); lastChannelLoadAsk = long.MinValue / 2; });
        r.Register(nameof(LastLoginRefusal), () =>
        {
            LastLoginRefusal = null;
            LastRefusal = null;
            LastConnectError = 0;
            LastServerListEmpty = false;
            LastFieldEntranceRefusal = null;
            Busy = false;
        });
        r.Register("accountMetadata", () =>
        {
            accountId = 0;
            AccountState = 0;
            CharacterLimit = 0;
            CharacterRows = 0;
            CheckNames = false;
            BlueprintPreviewCooldownSeconds = 0;
            WorldShareInfoNotice = null;
        });

        // 3. Profile, banner, and ranking services
        r.Register(nameof(AdBanners), () =>
        {
            ProfileImageService.CancelUploads();
            ProfileImageService.CancelRankings();
            ProfileImageService.ReleaseProductIcons();
            ProfileImageService.ReleaseFieldBanners();
            ProfileImageService.ReleaseLooks();
            BannerImageService.ReleaseAll();
            AdBanners.Clear();
            BannerRegistry.Clear();
            BannerPictures = null;
            UgcBanners.Clear();
        });
        r.Register(nameof(gameRanking), () => gameRanking?.Clear());

        // 4. Social, community, trade, market, and wedding caches
        r.Register(nameof(Party), () => Party.ClearPartyAndRecruitment());
        r.Register(nameof(guilds), () => guilds?.LeaveGame());
        r.Register(nameof(groupChats), () => groupChats?.Clear());
        r.Register(nameof(clubs), () => clubs?.Clear());
        r.Register(nameof(mails), () => mails?.Clear());
        r.Register(nameof(buddies), () => buddies?.Clear());
        r.Register(nameof(blocks), () => blocks = null);
        r.Register(nameof(homeBlocks), () => homeBlocks = null);
        r.Register(nameof(shutdownNotices), () => shutdownNotices?.LeaveGame());
        r.Register(nameof(mentoring), () => mentoring = null);
        r.Register(nameof(trades), () => trades = null);
        r.Register(nameof(blackMarket), () => blackMarket = null);
        r.Register(nameof(mesoMarket), () => mesoMarket = null);
        r.Register(nameof(maids), () => maids = null);
        r.Register(nameof(Wedding), () => Wedding.Reset());

        // 5. Inventory, items, key table, skills, quests, progression, housing, pets, and dungeons
        r.Register(nameof(OwnSkins), OwnSkins.Clear);
        r.Register(nameof(Items), () => Items.Clear());
        r.Register(nameof(CubeNotices), CubeNotices.DropOwnPc);   // a held bulk build's notices go with the left session's MyPC
        r.Register(nameof(Storage), () => Storage.ResetAll());
        r.Register(nameof(LockBook), () => LockBook.Clear());
        r.Register(nameof(BreakManager), () => BreakManager.Clear());
        r.Register(nameof(EnchantBook), () => EnchantBook.Clear());
        r.Register(nameof(ScrollBook), () => ScrollBook.Clear());
        r.Register(nameof(Inventory), () => Inventory = null);
        r.Register(nameof(AutoEquip), () => AutoEquip.ResetAutoEquip());
        r.Register(nameof(Quests), () => Quests.Clear());
        r.Register(nameof(questUserFind), () => ClearQuestUserFind(clearSession: true));
        r.Register(nameof(questExpiryState), () =>   // also after "report off": the next session asks again
        {
            questExpiryWait = 0;
            questExpiryState = null;
            questExpiryKey = default;
        });
        r.Register(nameof(BattleRecords), () => BattleRecords.ClearAll());
        r.Register(nameof(OwnSkillSets), () => OwnSkillSets.Drop(null, KeyTable));
        r.Register(nameof(ownBuffSkillSets), () => ownBuffSkillSets?.Forget());
        r.Register(nameof(rideOffButton), () => rideOffButton.Clear());
        r.Register(nameof(KeyTable), () => KeyTable.Reset());
        r.Register(nameof(SkillPoints), () => SkillPoints.Clear());
        r.Register(nameof(SkillBook), () => SkillBook = null);
        r.Register(nameof(CompactConfigs), () => CompactConfigs = Array.Empty<SkillMacroTab>());
        r.Register(nameof(Emotions), () => Emotions.Clear());
        r.Register(nameof(chatEmoticons), () => chatEmoticons = null);
        r.Register(nameof(achieves), () => achieves = null);
        r.Register(nameof(Fame), () => Fame.Clear());
        r.Register(nameof(CollectionGrades), () => CollectionGrades = new Dictionary<uint, byte>());
        r.Register(nameof(Adventure), () => Adventure.Clear());
        r.Register(nameof(Lapenshards), () => Lapenshards.Clear());
        r.Register(nameof(CharacterAbility), () => CharacterAbility.Clear());
        r.Register(nameof(Mastery), () => Mastery.Clear());
        r.Register(nameof(FishingBook), () => FishingBook.Clear());
        r.Register(nameof(FieldRewards), () => FieldRewards.Clear());
        r.Register(nameof(Fishing), FishingFieldLeft);
        r.Register(nameof(FishingPlayerStates), () => FishingPlayerStates.Clear());
        r.Register(nameof(ClosetTabs), () => { ClosetTabs.Clear(); SkinItems.Clear(); WardrobeSent = 0; });
        r.Register(nameof(StoredFurnishing), () => StoredFurnishing.Clear());
        r.Register(nameof(Furnishing), () => Furnishing.Clear());
        r.Register(nameof(Housing), () => { Housing.ResetAll(); NurturingRecords = null; });
        r.Register(nameof(Home), () => Home.Clear());
        r.Register(nameof(HomeRows), () => HomeRows.Reset());
        r.Register(nameof(HomeCooldowns), () => HomeCooldowns.Clear());
        r.Register(nameof(Pets), () => Pets.Reset());
        r.Register(nameof(FittingDolls), () => FittingDolls.Clear());
        r.Register(nameof(MeretMarketLast), () => MeretMarketLast.Clear());
        r.Register(nameof(MeratHeld), () => MeratHeld.Clear());
        r.Register(nameof(DungeonRecords), () => DungeonRecords.Clear());
        r.Register(nameof(DungeonEnterTable), () => DungeonEnterTable.Clear());
        r.Register(nameof(Stage), () => SetStage(null));
        r.Register(nameof(Factors), () => { Factors.Reset(); DataCache.SetQuestRates(null); });
        r.Register(nameof(BanWords), () => BanWords.Clear());
        r.Register(nameof(OwnMoveSpeed), () => OwnMoveSpeed.Reset());
        r.Register(nameof(SpawnGuarantees), () => SpawnGuarantees.Clear());
        r.Register(nameof(TaxiAction), () => { TaxiAction.Clear(); Ui.StubHudData.Instance.FoundTaxis.Clear(); });
        r.Register(nameof(ownGemHidden), () => ownGemHidden.Clear());
        r.Register(nameof(ownCostume), () => ownCostume.Clear());
        r.Register(nameof(ownSetName), () => ownSetName.Reset());
        r.Register(nameof(CubeSelection), () => CubeSelection.Reset());
        r.Register(nameof(HeldItem), () => HeldItem.Release());
        r.Register(nameof(pvpManager), () =>
        {
            pvpManager?.Clear();
            pvpRanking?.Clear();
            hideAndSeekRecords.Clear();
            if (guilds != null) (guilds.TargetGuildId, guilds.TargetGuildName) = (0, "");
            RankList0 = null;
            RankList1 = null;
            OwnHideAndSeek = null;
        });
        r.Register(nameof(mapleSurvival), () => mapleSurvival = null);
        r.Register(nameof(rpsGame), () => { rpsGame = null; microGameMaxDistance = null; bannerAction.Reset(); bannerCaptionType = -1; bannerCaption = null; });

        // 6. Events, attendance boards, and premium/shop state
        r.Register(nameof(ContentShutdown), () => ContentShutdown.Clear());
        r.Register(nameof(LoginNotice), () => LoginNotice.Clear());
        r.Register(nameof(LobbyMap), () => LobbyMap.Clear());
        r.Register(nameof(CharacterCount), () => CharacterCount.Clear());
        r.Register(nameof(TrafficOptimizer), () => TrafficOptimizer.Clear());
        r.Register(nameof(ConstructShowItems), () => ConstructShowItems.Clear());
        r.Register(nameof(Vip), () => Vip.Reset());
        r.Register(nameof(PcBang), () => PcBang.ResetSession());
        r.Register(nameof(CashMarket), () => CashMarket.Reset());
        r.Register(nameof(Snowmen), () => { Snowmen.Clear(); snowmanBoard = null; });
        r.Register(nameof(ItemBuffs), () => ItemBuffs.Clear());
        r.Register(nameof(Bingos), () => { Bingos.Clear(); bingoBoard = null; });
        r.Register(nameof(roulette), () => roulette = null);
        r.Register(nameof(FinishPaybacks), () => FinishPaybacks.Clear());
        r.Register(nameof(eventStates), () => eventStates = null);
        r.Register(nameof(Festivals), () => Festivals.Clear());
        r.Register(nameof(UgcCommendations), () => UgcCommendations.Clear());
        r.Register(nameof(BattlePetSpawns), () => BattlePetSpawns.Clear());
        r.Register(nameof(TimeRuns), () => TimeRuns.Clear());
        r.Register(nameof(CashAttends), () => CashAttends.Clear());
        r.Register(nameof(BurningLevelups), () => BurningLevelups.Clear());
        r.Register(nameof(FieldEffectEvents), () => FieldEffectEvents.Clear());
        r.Register(nameof(GameMenuPopups), () => GameMenuPopups.Clear());
        r.Register(nameof(SaleHousings), () => SaleHousings.Clear());
        r.Register(nameof(WorldmapEventIcons), () => WorldmapEventIcons.Clear());
        r.Register(nameof(CustomTriggerStrings), () => CustomTriggerStrings.Clear());
        r.Register(nameof(StringUpdates), () => StringUpdates.Clear());
        r.Register(nameof(ontime), () => ontime?.Clear());
        r.Register(nameof(LongTermAttends), () => LongTermAttends.Clear());
        r.Register(nameof(DtRewards), () => { DtRewards.Clear(); dtEventBoard = null; });
        r.Register(nameof(Rps), () => { Rps.Clear(); rpsBoard = null; });
        r.Register(nameof(Galleries), () => Galleries.Clear());
        r.Register(nameof(EpicRestarts), () => EpicRestarts.Clear());
        r.Register(nameof(ArcadeOpens), () => ArcadeOpens.Clear());
        r.Register(nameof(CollectItemGroups), () => { CollectItemGroups.Clear(); collectItemGroupBoard = null; });
        r.Register(nameof(payback), () => payback = null);
        r.Register(nameof(WaterGunInfos), () => WaterGunInfos.Clear());
        r.Register(nameof(Attend), () =>
        {
            Attend.Clear();
            Attend.ClearTimes();
            attendDialog = null;
            dtAttendPopup = null;
            cashAttendDialog = null;
            pendingDtTimeSync = false;
        });
        r.Register(nameof(userValues), () => userValues = null);
        r.Register(nameof(InteractShutdowns), () => InteractShutdowns.Clear());
        r.Register(nameof(Construction), () => Construction.Clear());
        r.Register(nameof(SaleEvents), () => SaleEvents.Clear());
        r.Register(nameof(NpcShopEvents), () => NpcShopEvents.Clear());
        r.Register(nameof(BeautySales), () => BeautySales.Clear());
        r.Register(nameof(EnchantEvents), () => EnchantEvents.Clear());
        r.Register(nameof(GuildEvents), () => GuildEvents.GameEventManagerClear());
        r.Register(nameof(MesoRevivals), () => MesoRevivals.Clear());
        r.Register(nameof(MasteryReduce), () => MasteryReduce.Clear());
        r.Register(nameof(LapenshardUpgradeSales), () => LapenshardUpgradeSales.Clear());
        r.Register(nameof(GameRuleSales), () => GameRuleSales.Clear());
        r.Register(nameof(UgcMapSales), () => UgcMapSales.Clear());
        r.Register(nameof(TransferItemBound), () => TransferItemBound.Clear());
        r.Register(nameof(ExchangeScrollSales), () => ExchangeScrollSales.Clear());
        r.Register(nameof(EventFieldPopups), () => EventFieldPopups.Clear());
        r.Register(nameof(ShutdownItems), () => ShutdownItems.Clear());
        r.Register(nameof(SaleItemsRestricted), () => SaleItemsRestricted.Clear());
        r.Register(nameof(QuestRewards), () => QuestRewards.Clear());
        r.Register(nameof(LevelUpPackage), () => LevelUpPackage.Clear());
        r.Register(nameof(BlueMarble), () => BlueMarble.Clear());
        r.Register(nameof(StampEvents), () => StampEvents.Clear());
        r.Register(nameof(MentoringValue), () => MentoringValue.Clear());
        r.Register(nameof(CoupleDanceValue), () => CoupleDanceValue.Clear());
        r.Register(nameof(UserConditions), () => UserConditions.Clear());
        r.Register(nameof(ItemBoxes), () => ItemBoxes.Clear());
        r.Register(nameof(HotTimes), () => HotTimes.Clear());
        r.Register(nameof(notices), () => notices?.Clear());
        r.Register(nameof(DungeonExtraRewards), () => DungeonExtraRewards.Clear());
        r.Register(nameof(DungeonRoomEvents), () => DungeonRoomEvents.Clear());
        r.Register(nameof(TreeWaterings), () => TreeWaterings.Clear());
        r.Register(nameof(ReactorRules), () => ReactorRules.Clear());
        r.Register(nameof(MapleSurvivalPassBundle), () => MapleSurvivalPassBundle.Clear());
        r.Register(nameof(StarShop), () => StarShop.Clear());
        r.Register("termTags", () => TermTagStore.Instance.Clear());

        // 7. Field/character transient caches, dialogs, and global UI state
        r.Register(nameof(playerProxies), () => playerProxies.Clear());
        r.Register(nameof(petProxies), () => petProxies.Clear());
        r.Register(nameof(pendingTriggers), () => pendingTriggers.Clear());
        r.Register(nameof(MeshFlags), () => MeshFlags.Clear());
        r.Register(nameof(pendingBuffs), () => pendingBuffs.Clear());
        r.Register(nameof(OneTimeEffectLog), () => OneTimeEffectLog.Clear());
        r.Register(nameof(OwnPassengers), () => OwnPassengers.Clear());
        r.Register(nameof(OwnRideAction), () => OwnRideAction = null);   // PCBase m_spB00 goes with the own pc
        r.Register("ownRideLook", ClearOwnRideLook);   // PCBase m_spB18 (RideeItemInfo) goes with the own pc
        r.Register(nameof(rideReturn), () => rideReturn.Clear());        // MyPC m_sp1608 goes with the own pc
        r.Register(nameof(pendingOwnRide), () => pendingOwnRide = null);
        r.Register(nameof(OwnNoBoarding), () => OwnNoBoarding = false);  // PC m_b1224 starts false (pc.cpp:646)
        r.Register(nameof(ReleasePc), () => ReleasePc.Clear());          // ReleasePCAction m_n18 goes with MyPC
        r.Register(nameof(OwnRideeBuffs), () => helperBuffs = null);   // the helpers go with the field
        r.Register(nameof(OwnBuffList), () => { OwnBuffList = null; LastOwnBuff = null; LastOwnStateCast = null; lastRemovedItem = null; });
        r.Register(nameof(PcHud), () => PcHud.Clear());
        r.Register(nameof(EffectNifs), () => { EffectNifs.Clear(); FieldEffects = null; });
        r.Register(nameof(Breakables), () =>
        {
            Breakables.ClearMarkers();
            Breakables.ClearCubeStates();
            Liftables.Clear();
            LiftTargets.Clear();
            Vibrates.Clear();
            InteractObjects?.CancelCast();
            InteractObjects?.Release();
            InteractObjects = null;
            InteractNpcs?.Clear();
            InteractNpcs = null;
            Portals = null;
            NpcQuestMasks = null;
        });
        r.Register(nameof(guide), () =>
        {
            if (GuideManager.Current == guide) GuideManager.Current = null;
            guideWorld?.ClearCamera();
            guideWorld = null;
            guide = null;
            GuidePane = null;
            GuideHud = null;
            guideFieldId = int.MinValue;
            guideField = null;
            guideItemHud = null;
            guideItemType = null;
            guideItemIconCode = null;
            guideItemMesh = null;
            guideStatusShown = null;
            guideStatusAt = 0;
            portalSummon.Clear();
            portalSummonTime = null;
        });
        r.Register(nameof(displayRanking), () => { displayRanking = null; guildPosters = null; });
        r.Register(nameof(cashCall), () => { cashCall = null; homeCall = null; recall = null; recallCast = null; summonCast = null; autoInteraction?.Cancel(); autoInteraction = null; autoGatherRecipeType = null; ResetHomemadeOnLeave(); homemadeCubeAction.Clear(null); nurturingCubeAction.Clear(null); homemadePlayer = null; homemadeLoopAllowed = null; homemadeCanUseNoWatchFn = null; homemadeCanUseWatchFn = null; homemadeLimitStateFn = null; inInteractionStateFn = null; taxiCall = null; treeWatering = null; registUgcAction = null; functionCubeAction = default; billState = null; pendingHomeSetting = null; });
        r.Register(nameof(talkUi), () => { talkUi = null; talkDialogs = null; TalkNpcId = 0; });
        r.Register(nameof(talkRewards), () => talkRewards = null);   // another character does not get what this one's talk left unshown
        r.Register("hudControllers", () => { TargetBar = null; StanceBar = null; KillCount = null; DuelBar = null; SystemMailNotify.Clear(); });
        r.Register("playerFlags", () =>
        {
            dungeonRoomId = 0;
            gameStartPending = false;
            selfObject = -1;
            SelfInBattle = false;
            PickupKeyHeld = false;
        });
        r.Register("globalUiAndSession", () =>
        {
            Session.Reset();
            Ui.HudScene.ChatLog.Clear();
            Ui.TooltipLayer.Instance?.Controller?.DestroyTooltips();
            Ms2.Ui.KeyInput.ReleaseAll();
            Ms2.Ui.Hud.MessageBoxQueue.Clear(1);
        });

        return r;
    }

    /// <summary>
    /// Clears transient QuestUserFindAction (key 7) target, candidate, and caption state (field leave/change,
    /// same-field teleport, own death, poll failure, and session reset). Passing <paramref name="clearSession"/>
    /// also drops the cached interaction range across relogs.
    /// </summary>
    void ClearQuestUserFind(bool clearSession = false)
    {
        userFindPolled = false;
        questUserFind.Clear();
        userFindCandidates.Clear();
        userFindCaptionQuest = 0;
        userFindCaptionChar = 0;
        userFindCaptionName = null;
        userFindCaption = null;
        if (clearSession) userFindRange = null;
    }

    /// <summary>
    /// Drops all pending server moves, session sockets, timers, caches, and global UI input locks via the central
    /// <see cref="SessionResetRegistry"/> so returning to Login leaves zero leftovers from the previous session.
    /// </summary>
    public void ResetSessionCaches()
    {
        CancelPendingMove();
        Migrating = false;
        EnsureSessionResets().ResetAll();
    }
}
