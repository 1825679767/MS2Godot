using System.Collections.Generic;
using System.Linq;
using Ms2.Ui.Hud;
using NUnit.Framework;
using static Ms2.Ui.Tests.StreamerRig;

namespace Ms2.Ui.Tests;

/// <summary>The own name a text word ($MyPCName$) puts into a line: the label with the mode on, the name with it off.</summary>
[DataFixture]
[NonParallelizable]
public class StreamerModeOwnNameTests
{
    [Test, GameData]
    public void TheOwnNameWordOfAWarningIsTheLabel() => OffAndOnPassing("system text", on =>
    {
        var c = new SystemTextController();
        var h = Load(c, Model(on));
        c.ShowMessage("Well done, $MyPCName$!", SystemTextController.Warning, 0);
        Tick(h);
        var drawn = Texts(h.Entity).Where(t => t.StartsWith("Well done")).ToList();
        Assert.That(drawn, Is.Not.Empty);
        return (drawn, new List<string>());
    }, Own);

    /// <summary>The name for text words: none without a local player (the word stays empty as before), the label only with the mode on.</summary>
    [Test, GameData]
    public void TheNameForTextWords()
    {
        var m = Model(true);
        Assert.That(m.ShownSelfName, Is.Not.Null.And.Not.EqualTo(Own));
        m.HasLocalPlayer = false;
        Assert.That(m.ShownSelfName, Is.Null);
        m = Model(false);
        Assert.That(m.ShownSelfName, Is.SameAs(m.Player.Name));
    }
}
