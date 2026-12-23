using System.Runtime.CompilerServices;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The field unload's CloseClosableDialogs (UISceneGamePlay::vfunc_56, uiscenegame.cpp:1150 -> CUIService::FUN_141ada610(0x620001d),
/// uiservice.cpp:1141 -> CloseClosableDialogs, uiservice.cpp:1496): every open dialog without flag 2 is closed at once, the always-on
/// timers too; the ones FUN_141ad9e50 opens again at the next entry (uiservice.cpp:714-790) are kept.
/// </summary>
[TestFixture]
[NonParallelizable]
public class FieldUnloadCloseTests
{
    sealed class Dlg : UiController
    {
        readonly bool alwaysOn, notClosable, reopened, open;
        readonly Func<FieldEnterReopenContext, bool> reopenedWhen;
        public int Closes;
        public bool Throws;
        public Dlg(bool alwaysOn = false, bool notClosable = false, bool reopened = false, bool open = true,
            Func<FieldEnterReopenContext, bool> reopenedWhen = null)
        {
            this.alwaysOn = alwaysOn; this.notClosable = notClosable; this.reopened = reopened; this.open = open;
            this.reopenedWhen = reopenedWhen;
            if (open) MarkOpen();
        }
        public override string Movie => "test";
        protected override string EntityMethod => "test";
        protected override bool TweenEnabled => false;
        public override bool AlwaysOn => alwaysOn;
        public override bool NotClosable => notClosable;
        public override bool ReopenedAtFieldEnter => reopened;
        public override bool IsReopenedAtFieldEnter(in FieldEnterReopenContext ctx) => reopenedWhen != null ? reopenedWhen(ctx) : base.IsReopenedAtFieldEnter(in ctx);
        public override void SaveTransform() { }   // no movie host in this test
        public override void Close() { Closes++; if (Throws) throw new InvalidOperationException("the close throws"); base.Close(); }
    }

    [Test]
    public void TheUnloadClosesTheOpenDialogsTheNextEntryDoesNotReopen()
    {
        var plain = new Dlg();
        var timer = new Dlg(alwaysOn: true);              // the trigger timer 0x4e95: flag 0 only, not in FUN_141ad9e50's list
        var bar = new Dlg(notClosable: true);             // flag 1: CloseAllDialogs passes it, CloseClosableDialogs does not
        var minimap = new Dlg(alwaysOn: true, reopened: true);
        var shut = new Dlg(open: false);
        var list = new List<UiController> { plain, timer, minimap, bar, shut };

        Assert.That(DialogGates.CloseClosable(list), Is.EqualTo(3));
        Assert.That(plain.IsClosed && timer.IsClosed && bar.IsClosed, Is.True);
        Assert.That(minimap.IsClosed, Is.False, "reopened by the next entry: kept");
        Assert.That(shut.Closes, Is.Zero, "a closed dialog is passed by (vfunc_55)");
        Assert.That(DialogGates.CloseClosable(list), Is.Zero, "a second unload finds nothing open");
    }

    /// <summary>The scene leave's close: a dialog whose close throws does not keep the others open, and is told to the caller.</summary>
    [Test]
    public void ADialogWhoseCloseThrowsDoesNotKeepTheOthersOpen()
    {
        var first = new Dlg();
        var bad = new Dlg { Throws = true };
        var last = new Dlg();
        var list = new List<UiController> { first, bad, last };
        var failed = new List<UiController>();

        Assert.That(DialogGates.CloseClosable(list, default, (d, _) => failed.Add(d)), Is.EqualTo(2));
        Assert.That(first.IsClosed && last.IsClosed, Is.True);
        Assert.That(failed, Is.EqualTo(new[] { bad }));
        Assert.That(() => DialogGates.CloseClosable(list, default), Throws.InvalidOperationException, "without a listener the error is the caller's");
    }

    static UiController Opened(Type t)
    {
        var d = (UiController)RuntimeHelpers.GetUninitializedObject(t);
        typeof(UiController).GetMethod("MarkOpen", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(d, null);
        return d;
    }

    /// <summary>A channel change that keeps the field: a window of the own character stays open over it, one tied to the old
    /// channel's field sends the change the client's way; closed and always-on ones and those the entry reopens do not count.</summary>
    [Test]
    public void OnlyTheOwnCharactersWindowsStayOverAChannelChange()
    {
        static bool Stay(params UiController[] open) => DialogGates.LeavesForChannel(open, default) == null;
        Assert.That(Stay(), Is.True);
        Assert.That(Stay(Opened(typeof(InventoryController)), Opened(typeof(MyInfoController)), Opened(typeof(WorldMapController))), Is.True);
        Assert.That(Stay(Opened(typeof(InventoryController)), new Dlg()), Is.False, "a window nobody named");
        Assert.That(Stay(new Dlg(notClosable: true)), Is.False);
        Assert.That(Stay(new Dlg(open: false), new Dlg(alwaysOn: true), new Dlg(reopened: true)), Is.True);
    }

    /// <summary>The whole list by name: a window added to it is a decision, not a side effect.</summary>
    [Test]
    public void TheWindowsThatStayOverAChannelChange()
    {
        var stay = typeof(UiController).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(UiController)) && !t.IsAbstract && !Reopened(t))
            .Where(t => { var d = Opened(t); return d.IsDialogEntity && !d.AlwaysOn && !d.KeptAtSceneLeave && !d.IsClosed && DialogGates.LeavesForChannel([d], default) == null; })
            .Select(t => t.Name).ToArray();
        Assert.That(stay, Is.EquivalentTo(new[]
        {
            "InventoryController", "MyInfoController", "SkillBookTreeController", "QuestDialogController", "WorldMapController",
            "GameOptionController", "SystemMenuController", "CommunityController", "GuildDialogController", "AchieveController",
            "KeySettingSelectController", "MasteryController", "FishingBookController", "GameDictionaryController",
        }));
    }

    [Test]
    public void CloseAllStillPassesTheAlwaysOnAndNotClosableOnes()
    {
        var timer = new Dlg(alwaysOn: true);
        var bar = new Dlg(notClosable: true);
        DialogGates.CloseAll(new List<UiController> { timer, bar });
        Assert.That(timer.IsClosed || bar.IsClosed, Is.False);
    }

    [Test]
    public void TheUnloadDropsTheBoxesWithoutASceneLeave()
    {
        int left = 0;
        Action count = () => left++;
        SceneChange.SceneLeft += count;
        try { SceneChange.FieldUnloaded(); }
        finally { SceneChange.SceneLeft -= count; }
        Assert.That(left, Is.Zero, "the scene stays: the party and guild clears of the scene leave do not run");
    }

    static bool Reopened(Type t) => ((UiController)RuntimeHelpers.GetUninitializedObject(t)).ReopenedAtFieldEnter;

    /// <summary>
    /// The whole list: the controllers kept over a move are exactly the ones FUN_141ad9e50 reopens (uiservice.cpp:714-790) and the
    /// messenger browsers' windows; every other dialog, the field timers, the revival and the shops among them, is closed.
    /// </summary>
    [Test]
    public void OnlyTheReopenedDialogsAreKept()
    {
        var kept = typeof(UiController).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(UiController)) && !t.IsAbstract && Reopened(t))
            .Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.That(kept, Is.EqualTo(new[]
        {
            nameof(BurningEventWidgetController), nameof(ChaosDpsController), nameof(LevelUpPackageWidgetController), nameof(GameMenuController), nameof(GroupMessengerBrowserController),
            nameof(GroupMessengerController), nameof(IndividualDpsController), nameof(MainPlayerInfoController), nameof(MessengerController),
            nameof(MinimapController), nameof(NoticeDialogController), nameof(PartyController), nameof(PerformanceDialogController),
            nameof(QuestGuideController), nameof(RecallScrollNotifyController),
            nameof(HighlightGameMenuController),   // 0x4f75 on feature 0xdd, uiservice.cpp:778
            nameof(WhisperNotifyController),       // 0x4e5e, uiservice.cpp:733
        }.OrderBy(n => n, StringComparer.Ordinal).ToArray()));
        foreach (var t in new[] { typeof(TriggerTimerDialogController), typeof(TimerDialogController), typeof(RevivalDialogController),
                     typeof(NpcDuelHpBarController), typeof(GlobalPortalController), typeof(SystemShopController), typeof(HomeMenuDialogController),
                     typeof(PartyDpsController), typeof(ShadowExpeditionBossBarController), typeof(DarkStreamScoreDialogController) })
            Assert.That(Reopened(t), Is.False, t.Name + " is closed by the move");
    }

    /// <summary>CUIService::FUN_141ad9e50 (@0x141ad9e50, uiservice.cpp:714-790): conditional reopen rules for GameMenu (0x4e28),
    /// MainPlayerInfo (0x4e5f), HighlightGameMenu (0x4f75), NoticeDialog (0x4ee9), PerformanceDialog (0x4e7d), Party (0x4e45),
    /// IndividualDps (0x4edf), and ChaosDps (0x4f23), and CloseClosable closing dialogs whose condition is false.</summary>
    [Test]
    public void ConditionalReopenDialogsFollowFieldEnterContext()
    {
        static bool ReopensWhen(Type t, in FieldEnterReopenContext ctx) =>
            ((UiController)RuntimeHelpers.GetUninitializedObject(t)).IsReopenedAtFieldEnter(in ctx);

        var allOff = new FieldEnterReopenContext(Tab2: true, InParty: false, ShowFps: false,
            IndividualDamageMeterOn: false, ChaosDamageMeterOn: false, HasNoticeDialogUrl: false, HighlightGameMenuFeature: false);
        var allOn = new FieldEnterReopenContext(Tab2: false, InParty: true, ShowFps: true,
            IndividualDamageMeterOn: true, ChaosDamageMeterOn: true, HasNoticeDialogUrl: true, HighlightGameMenuFeature: true);

        Assert.That(ReopensWhen(typeof(GameMenuController), in allOff), Is.False, "0x4e28 closed in Tab2");
        Assert.That(ReopensWhen(typeof(GameMenuController), in allOn), Is.True, "0x4e28 kept outside Tab2");
        Assert.That(ReopensWhen(typeof(MainPlayerInfoController), in allOff), Is.False, "0x4e5f closed in Tab2");
        Assert.That(ReopensWhen(typeof(MainPlayerInfoController), in allOn), Is.True, "0x4e5f kept outside Tab2");
        Assert.That(ReopensWhen(typeof(HighlightGameMenuController), in allOff), Is.False, "0x4f75 closed in Tab2 / no feature 0xdd");
        Assert.That(ReopensWhen(typeof(HighlightGameMenuController), new FieldEnterReopenContext(Tab2: false, HighlightGameMenuFeature: false)), Is.False);
        Assert.That(ReopensWhen(typeof(HighlightGameMenuController), new FieldEnterReopenContext(Tab2: true, HighlightGameMenuFeature: true)), Is.False);
        Assert.That(ReopensWhen(typeof(HighlightGameMenuController), in allOn), Is.True, "0x4f75 kept with feature 0xdd and !Tab2");
        Assert.That(ReopensWhen(typeof(NoticeDialogController), in allOff), Is.False, "0x4ee9 closed without NoticeDialogUrl");
        Assert.That(ReopensWhen(typeof(NoticeDialogController), in allOn), Is.True);
        Assert.That(ReopensWhen(typeof(PerformanceDialogController), in allOff), Is.False, "0x4e7d closed when ShowFps off");
        Assert.That(ReopensWhen(typeof(PerformanceDialogController), in allOn), Is.True);
        Assert.That(ReopensWhen(typeof(PartyController), in allOff), Is.False, "0x4e45 closed outside party");
        Assert.That(ReopensWhen(typeof(PartyController), in allOn), Is.True);
        Assert.That(ReopensWhen(typeof(IndividualDpsController), in allOff), Is.False, "0x4edf closed when individual meter off");
        Assert.That(ReopensWhen(typeof(IndividualDpsController), in allOn), Is.True);
        Assert.That(ReopensWhen(typeof(ChaosDpsController), in allOff), Is.False, "0x4f23 closed without chaos meter & party");
        Assert.That(ReopensWhen(typeof(ChaosDpsController), new FieldEnterReopenContext(InParty: true, ChaosDamageMeterOn: false)), Is.False);
        Assert.That(ReopensWhen(typeof(ChaosDpsController), new FieldEnterReopenContext(InParty: false, ChaosDamageMeterOn: true)), Is.False);
        Assert.That(ReopensWhen(typeof(ChaosDpsController), in allOn), Is.True);
        Assert.That(ReopensWhen(typeof(MinimapController), in allOff), Is.True, "unconditional dialog stays kept");

        // CloseClosable(dialogs, ctx) closes an open conditional dialog when its condition is false, and keeps it when true
        var condDlg = new Dlg(alwaysOn: true, reopened: true, reopenedWhen: c => c.ShowFps);
        Assert.That(DialogGates.CloseClosable(new UiController[] { condDlg }, in allOn), Is.EqualTo(0));
        Assert.That(condDlg.IsClosed, Is.False);
        Assert.That(DialogGates.CloseClosable(new UiController[] { condDlg }, in allOff), Is.EqualTo(1));
        Assert.That(condDlg.IsClosed, Is.True);
    }
}

/// <summary>
/// CUIService::FUN_141ad9e50 bTab2 (CubeMapInformationService::FUN_1410c3600(2) == 1, uiservice.cpp:728,737-740,778-779):
/// entering a PlotMode == 2 field hides GameMenu (0x4e28), MainPlayerInfo (0x4e5f), and HighlightGameMenu (0x4f75), and
/// returning to PlotMode != 2 restores them without CloseClosable permanently destroying those persistent HUD controllers.
/// </summary>
[DataFixture]
public class FieldTab2VisibilityTests
{
    [Test, GameData]
    public void EnteringAndLeavingPlotMode2HidesAndRestoresBaseHudDialogs()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var src = TestData.Movies(packs);
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables) { HasLocalPlayer = true };
        model.Features.Add(HighlightGameMenuController.Feature);

        var menu = new GameMenuController { Table = GameMenuTable.Load(packs, model.IsFeatureEnabled) };
        var info = new MainPlayerInfoController();
        var highlight = new HighlightGameMenuController { Level = () => 50, StatPointsLeft = () => 1 };

        UiHost Open(UiController c)
        {
            var (rt, player) = src.Open(c.Movie, x => x.Budget = 40_000_000);
            player.StageW = 1280; player.StageH = 720;
            var h = new UiHost(player, c, model);
            Assert.That(h.Load(), Is.True, $"{c.Movie}: " + string.Join("; ", rt.Errors));
            return h;
        }

        var hMenu = Open(menu);
        var hInfo = Open(info);
        var hHigh = Open(highlight);
        try
        {
            Assert.That(menu.EntityShown, Is.True);
            Assert.That(info.EntityShown, Is.True);
            Assert.That(highlight.EntityShown, Is.True);

            // Field unload keeps persistent HUD controllers alive (Tab2 is applied on the new field, not destructively at unload)
            var unloadCtx = new FieldEnterReopenContext(Tab2: false, HighlightGameMenuFeature: true);
            Assert.That(DialogGates.CloseClosable(new UiController[] { menu, info, highlight }, in unloadCtx), Is.EqualTo(0));
            Assert.That(menu.IsClosed || info.IsClosed || highlight.IsClosed, Is.False);

            // Entering PlotMode == 2 (OnLoadUgcMap): hides all three; riding updates must not un-hide GameMenu
            DialogGates.ApplyTab2(true, menu, info, highlight);
            Assert.That(menu.EntityShown, Is.False, "GameMenu hidden in PlotMode == 2");
            Assert.That(info.EntityShown, Is.False, "MainPlayerInfo hidden in PlotMode == 2");
            Assert.That(info.HideMask & MainPlayerInfoController.Tab2HideReason, Is.Not.Zero);
            Assert.That(highlight.EntityShown, Is.False, "HighlightGameMenu hidden in PlotMode == 2");
            Assert.That(highlight.IsActive, Is.False, "hidden HighlightGameMenu reports inactive for alignment");
            menu.OnStatus(StatusEvent.Riding);
            Assert.That(menu.EntityShown, Is.False, "RideVisibility must keep GameMenu hidden during PlotMode == 2");

            // Returning from PlotMode == 2 to PlotMode == 0: restores all three while preserving independent hide reasons
            info.SetHideReason(MainPlayerInfoController.ArcadeHideReason, false);
            DialogGates.ApplyTab2(false, menu, info, highlight);
            Assert.That(menu.EntityShown, Is.True, "GameMenu restored when leaving PlotMode == 2");
            Assert.That(highlight.EntityShown, Is.True, "HighlightGameMenu restored when leaving PlotMode == 2");
            Assert.That(info.HideMask & MainPlayerInfoController.Tab2HideReason, Is.Zero, "Tab2HideReason cleared");
            Assert.That(info.EntityShown, Is.False, "independent ArcadeHideReason still holds");
            info.SetHideReason(MainPlayerInfoController.ArcadeHideReason, true);
            Assert.That(info.EntityShown, Is.True, "MainPlayerInfo restored once no hide reasons remain");
        }
        finally
        {
            hHigh.Unload();
            hInfo.Unload();
            hMenu.Unload();
        }
    }
}
