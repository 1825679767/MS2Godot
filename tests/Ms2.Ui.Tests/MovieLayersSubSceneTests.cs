using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>GFxSceneService::GetSubSceneId (gfxsceneservice.cpp:125-143): the one sub scene current, as the guide's gameScene
/// condition and the HUD's sub scene checks read it.</summary>
public class MovieLayersSubSceneTests
{
    [Test]
    public void TheCurrentSubSceneFollowsTheTalkAndCutSceneEntries()
    {
        var l = new MovieLayers();
        Assert.That(l.CurrentSubScene, Is.EqualTo(SubSceneId.Field));
        l.EnterTalk();
        Assert.That(l.CurrentSubScene, Is.EqualTo(SubSceneId.Talk));
        l.LeaveTalk();
        Assert.That(l.CurrentSubScene, Is.EqualTo(SubSceneId.Field));
        l.EnterSubScene(SubSceneId.BeautyShop);
        Assert.That(l.CurrentSubScene, Is.EqualTo(SubSceneId.BeautyShop));
        l.LeaveSubScene(SubSceneId.BeautyShop);
        l.EnterCutScene();
        Assert.That(l.CurrentSubScene, Is.EqualTo(SubSceneId.CutScene));
        l.LeaveCutScene();
        Assert.That(l.CurrentSubScene, Is.EqualTo(SubSceneId.Field));
    }

    [Test]
    public void ResetToFieldResetsAnyNonFieldSubSceneAndRestoresVisibility()
    {
        var l = new MovieLayers();

        // Already in Field -> no-op, returns false
        Assert.That(l.ResetToField(), Is.False);
        Assert.That(l.CurrentSubScene, Is.EqualTo(SubSceneId.Field));

        // From Talk
        l.EnterTalk();
        Assert.That(l.IsVisible(CommonDepth.HeadUpDisplay), Is.False);
        Assert.That(l.ResetToField(), Is.True);
        Assert.That(l.CurrentSubScene, Is.EqualTo(SubSceneId.Field));
        Assert.That(l.IsVisible(CommonDepth.HeadUpDisplay), Is.True);

        // From CutScene
        l.EnterCutScene();
        Assert.That(l.IsVisible(CommonDepth.HeadUpDisplay), Is.False);
        Assert.That(l.ResetToField(), Is.True);
        Assert.That(l.CurrentSubScene, Is.EqualTo(SubSceneId.Field));
        Assert.That(l.IsVisible(CommonDepth.HeadUpDisplay), Is.True);

        // From BeautyShop
        l.EnterSubScene(SubSceneId.BeautyShop);
        Assert.That(l.IsVisible(CommonDepth.HeadUpDisplay), Is.False);
        Assert.That(l.ResetToField(), Is.True);
        Assert.That(l.CurrentSubScene, Is.EqualTo(SubSceneId.Field));
        Assert.That(l.IsVisible(CommonDepth.HeadUpDisplay), Is.True);

        // From UiHidden restores global movie visibility
        l.EnterUiHidden();
        Assert.That(l.MoviesVisible, Is.False);
        Assert.That(l.ResetToField(), Is.True);
        Assert.That(l.CurrentSubScene, Is.EqualTo(SubSceneId.Field));
        Assert.That(l.MoviesVisible, Is.True);
        Assert.That(l.IsVisible(CommonDepth.HeadUpDisplay), Is.True);
    }
}
