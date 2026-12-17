using System.Collections.Generic;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The hide-UI key (UISwfEntityManager::SetEnabled, uiswfentitymanager.cpp:787-798, GFxManager::FUN_1422aed30,
/// gfxmanager.cpp:418) and the field unload's sub scene reset (UISceneGame::vfunc_56, uiscenegame.cpp:300-306).</summary>
public class MovieLayersHudHiddenTests
{
    [Test]
    public void TheHideKeyHidesEveryMovieAndTheSecondPressShowsThem()
    {
        var l = new MovieLayers();
        var events = new List<(int, bool)>();
        l.Changed += (i, on) => events.Add((i, on));
        l.ToggleHudHidden();
        Assert.That(l.HudHidden, Is.True);
        Assert.That(l.IsVisible(CommonDepth.HpBar), Is.False);
        Assert.That(l.IsVisible(CommonDepth.Dialog), Is.False);
        Assert.That(events, Does.Contain((CommonDepth.HpBar, false)));
        events.Clear();
        l.ToggleHudHidden();
        Assert.That(l.HudHidden, Is.False);
        Assert.That(l.IsVisible(CommonDepth.HpBar), Is.True);
        Assert.That(events, Does.Contain((CommonDepth.HpBar, true)));
    }

    /// <summary>A dialog loads under GFxMovieMain (gfxmanager.cpp:1114-1196), which the hide keeps hidden: a dialog opened
    /// while hidden stays hidden
    /// until the second press.</summary>
    [Test]
    public void ADialogOpenedWhileHiddenStaysHidden()
    {
        var l = new MovieLayers();
        l.SetHudHidden(true);
        Assert.That(l.IsVisible(CommonDepth.Dialog), Is.False);
        l.SetHudHidden(false);
        Assert.That(l.IsVisible(CommonDepth.Dialog), Is.True);
    }

    [Test]
    public void ATalkShowsTheMoviesAndItsEndHidesThemAgain()
    {
        var l = new MovieLayers();
        l.SetHudHidden(true);
        l.EnterTalk();   // UISceneGamePlay::vfunc_49 (uiscenegame.cpp:1071-1072)
        Assert.That(l.HudHidden, Is.True);
        Assert.That(l.IsVisible(CommonDepth.CinematicDialog), Is.True);
        l.LeaveTalk();   // vfunc_48 (:1048-1050)
        Assert.That(l.HudHidden, Is.True);
        Assert.That(l.IsVisible(CommonDepth.Dialog), Is.False);
        l.SetHudHidden(false);
        Assert.That(l.IsVisible(CommonDepth.Dialog), Is.True);
    }

    [Test]
    public void TheCutSceneAndBeautyShopHoldTheMoviesShownLikeTheTalk()
    {
        var l = new MovieLayers();
        l.SetHudHidden(true);
        l.EnterCutScene();
        Assert.That(l.IsVisible(CommonDepth.Cinematic), Is.True);
        l.LeaveCutScene();
        Assert.That(l.IsVisible(CommonDepth.Dialog), Is.False);
        l.EnterSubScene(SubSceneId.BeautyShop);
        Assert.That(l.IsVisible(CommonDepth.UpperHud), Is.True);
        l.LeaveSubScene(SubSceneId.BeautyShop);
        Assert.That(l.IsVisible(CommonDepth.UpperHud), Is.False);
    }

    [Test]
    public void TheLoaderVisibleDoesNotUndoTheHide()
    {
        var l = new MovieLayers();
        l.SetHudHidden(true);
        l.SetMoviesVisible(false);
        l.SetMoviesVisible(true);
        Assert.That(l.IsVisible(CommonDepth.HpBar), Is.False);
        l.SetHudHidden(false);
        Assert.That(l.IsVisible(CommonDepth.HpBar), Is.True);
    }

    [TestCase(SubSceneId.Talk)]
    [TestCase(SubSceneId.CutScene)]
    [TestCase(SubSceneId.BeautyShop)]
    [TestCase(SubSceneId.MiniGame)]
    [TestCase(SubSceneId.UiHidden)]
    public void TheFieldUnloadSetsTheSubSceneBackToTheField(int id)
    {
        var l = new MovieLayers();
        if (id == SubSceneId.Talk) l.EnterTalk();
        else if (id == SubSceneId.CutScene) l.EnterCutScene();
        else if (id == SubSceneId.UiHidden) l.EnterUiHidden();
        else l.EnterSubScene(id);
        Assert.That(l.CurrentSubScene, Is.EqualTo(id));
        Assert.That(l.ResetToField(), Is.True);
        Assert.That(l.CurrentSubScene, Is.EqualTo(SubSceneId.Field));
        Assert.That(l.IsVisible(CommonDepth.HpBar), Is.True);
        Assert.That(l.IsVisible(CommonDepth.Dialog), Is.True);
        Assert.That(l.ResetToField(), Is.False);
    }

    /// <summary>The tooltip and cursor movies are no layer's: they follow MoviesHiddenChanged, raised once per switch, also
    /// across a talk's show and its end's hide again.</summary>
    [Test]
    public void TheMoviesHiddenSwitchIsRaisedOncePerChange()
    {
        var l = new MovieLayers();
        var seen = new System.Collections.Generic.List<bool>();
        l.MoviesHiddenChanged += seen.Add;
        l.ToggleHudHidden();
        l.SetHudHidden(true);
        l.EnterTalk();
        l.LeaveTalk();
        l.ToggleHudHidden();
        Assert.That(seen, Is.EqualTo(new[] { true, false, true, false }));
        Assert.That(l.MoviesHidden, Is.False);
    }

    /// <summary>A talk entered with the HUD hidden shows the movies (UISceneGamePlay::vfunc_49, uiscenegame.cpp:1071-1072); the field
    /// unload's reset leaves it as the talk's end does, so the play scene takes the hide back (vfunc_48, :1048-1050) and the
    /// tooltip and cursor movies follow it (MoviesHiddenChanged).</summary>
    [Test]
    public void TheFieldUnloadOfATalkWhileHiddenHidesTheMoviesAgain()
    {
        var l = new MovieLayers();
        l.SetHudHidden(true);
        l.EnterTalk();
        Assert.That(l.MoviesHidden, Is.False);
        var seen = new List<bool>();
        l.MoviesHiddenChanged += seen.Add;
        Assert.That(l.ResetToField(), Is.True);
        Assert.That(l.HudHidden, Is.True);
        Assert.That(l.MoviesHidden, Is.True);
        Assert.That(seen, Is.EqualTo(new[] { true }));
        Assert.That(l.IsVisible(CommonDepth.HpBar), Is.False);
    }
}
