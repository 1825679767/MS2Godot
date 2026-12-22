using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The bag window switch: argument over setting over classic.</summary>
public class BagUiModeTests
{
    [TestCase(null, BagUiMode.Classic)]
    [TestCase("", BagUiMode.Classic)]
    [TestCase("classic", BagUiMode.Classic)]
    [TestCase("direct", BagUiMode.Direct)]
    [TestCase(" Native ", BagUiMode.Native)]
    [TestCase("1", BagUiMode.Classic)]
    [TestCase("fast", BagUiMode.Classic)]
    public void TheSettingNamesTheMode(string setting, BagUiMode want) =>
        Assert.That(BagUi.Mode([], setting), Is.EqualTo(want));

    [Test]
    public void TheArgumentWinsOverTheSetting()
    {
        Assert.That(BagUi.Mode(["--path", ".", "--bag-ui=direct"], "native"), Is.EqualTo(BagUiMode.Direct));
        Assert.That(BagUi.Mode(["--bag-ui=CLASSIC"], "direct"), Is.EqualTo(BagUiMode.Classic));
        Assert.That(BagUi.Mode(["--bag-ui=direct", "--bag-ui=native"], null), Is.EqualTo(BagUiMode.Native), "the last one");
    }

    [Test]
    public void AnArgumentThatNamesNoModeLeavesTheSetting()
    {
        Assert.That(BagUi.Mode(["--bag-ui=", "--bag-ui=fast", "--bag-ui"], "direct"), Is.EqualTo(BagUiMode.Direct));
        Assert.That(BagUi.Mode(["--bag-ui=fast"], null), Is.EqualTo(BagUiMode.Classic));
    }
}
