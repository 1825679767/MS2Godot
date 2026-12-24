using System.Diagnostics;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>What the drawn quest tracker and party frames do when something changes under the player's hand, and what they cost.</summary>
public partial class HudTests
{
    /// <summary>A quest that was recommended, was accepted without the tracker and is put on it by the player is a quest like the
    /// others from then on: neither the next level nor another epic quest turns it back or takes it off.</summary>
    [Test, GameData]
    public void NativeTracker_AnAcceptedQuestIsNoLongerTheRecommendedOne()
    {
        var (c, state, _) = RecommendGuide(null, () => 10);
        var h = InForm(c, NativeQuestGuide.NewHost(c), Model(), new Folder());
        Assert.That(c.Frames.Find(11)?.Progress, Is.EqualTo(0), "recommended");
        state.Set(Running(11, tracking: 0));
        c.OnQuestStarted(11);
        c.Tick();
        state.Set(Running(11));
        c.OnQuestTracking(11);
        c.Tick();
        Assert.That(c.Frames.Find(11)?.Progress, Is.EqualTo(1), "accepted");
        state.Level = 11;
        c.OnChangeMyLevel();
        Assert.That(c.Frames.Find(11)?.Icon, Is.EqualTo("progress"), "a new level");
        c.OnQuestRemoved(12);
        c.Tick();
        Assert.That(c.Frames.Find(11), Is.Not.Null, "another epic quest is gone");
        Assert.That(h.RT.Errors, Is.Empty);
    }
}
