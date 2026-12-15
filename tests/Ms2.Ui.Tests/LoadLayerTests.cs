using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Ms2.Ui;
using Ms2.Ui.Hud;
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
        Assert.That(wrong, Is.Empty);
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
