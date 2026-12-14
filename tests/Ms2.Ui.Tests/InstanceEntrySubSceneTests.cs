using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>OnRequestFieldEnter's SetSubScene(0x6200086) for instance type 0xd (scenestategame.cpp:2360-2361), and the sub scene's end.</summary>
public sealed class InstanceEntrySubSceneTests
{
    static RequestFieldEnter Entry(byte instanceType) =>
        new(0, 2000001, 0, instanceType, 1, 0, default, default, 0);

    /// <summary>Every instance type the server knows (InstanceType 0 to 15): only 0xd enters the sub scene.</summary>
    [Test]
    public void OnlyInstanceType0xdEntersTheSubScene()
    {
        for (byte t = 0; t <= 15; t++)
            Assert.That(Entry(t).EntersInstanceSubScene, Is.EqualTo(t == 0xd), "instance type " + t);
    }

    [Test]
    public void TheSubSceneIsNotTheFieldsUntilAnotherSceneReplacesIt()
    {
        var layers = new MovieLayers();
        layers.EnterSubScene(SubSceneId.InstanceEntry);
        Assert.That((layers.CurrentSubScene, layers.InFieldSubScene), Is.EqualTo((SubSceneId.InstanceEntry, false)));
        // its layer (0x19, CommonDepth.Dialog) is shown (uiservice.cpp:854-855) and the field's layers stay
        Assert.That(layers.IsVisible(CommonDepth.Dialog), Is.True);
    }

    [Test]
    public void ATalkOrCutSceneReplacesItAndEndsForTheFieldsScene()
    {
        var layers = new MovieLayers();
        layers.EnterSubScene(SubSceneId.InstanceEntry);
        layers.EnterTalk();
        Assert.That(layers.CurrentSubScene, Is.EqualTo(SubSceneId.Talk));
        layers.LeaveTalk();
        Assert.That((layers.CurrentSubScene, layers.InFieldSubScene), Is.EqualTo((SubSceneId.Field, true)), "after the talk");

        layers.EnterSubScene(SubSceneId.InstanceEntry);
        layers.EnterCutScene();
        layers.LeaveCutScene();
        Assert.That((layers.CurrentSubScene, layers.InFieldSubScene), Is.EqualTo((SubSceneId.Field, true)), "after the cut scene");
    }

    [Test]
    public void ABeautyShopReplacesItAndItsLeaveGoesToTheField()
    {
        var layers = new MovieLayers();
        layers.EnterSubScene(SubSceneId.InstanceEntry);
        layers.EnterSubScene(SubSceneId.BeautyShop);
        Assert.That(layers.IsVisible(CommonDepth.HeadUpDisplay), Is.False);
        layers.LeaveSubScene(SubSceneId.BeautyShop);
        Assert.That((layers.CurrentSubScene, layers.IsVisible(CommonDepth.HeadUpDisplay)), Is.EqualTo((SubSceneId.Field, true)));
    }
}
