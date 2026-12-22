using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The bag window switch: argument over setting over the native window.</summary>
public class BagUiModeTests
{
    [TestCase(null, BagUiMode.Native)]
    [TestCase("", BagUiMode.Native)]
    [TestCase(" Classic ", BagUiMode.Classic)]
    [TestCase("native", BagUiMode.Native)]
    [TestCase("1", BagUiMode.Native)]
    [TestCase("fast", BagUiMode.Native)]
    public void TheSettingNamesTheMode(string setting, BagUiMode want) =>
        Assert.That(BagUi.Mode([], setting), Is.EqualTo(want));

    [Test]
    public void TheArgumentWinsOverTheSetting()
    {
        Assert.That(BagUi.Mode(["--path", ".", "--bag-ui=native"], "classic"), Is.EqualTo(BagUiMode.Native));
        Assert.That(BagUi.Mode(["--bag-ui=CLASSIC"], "native"), Is.EqualTo(BagUiMode.Classic));
        Assert.That(BagUi.Mode(["--bag-ui=classic", "--bag-ui=native"], "classic"), Is.EqualTo(BagUiMode.Native), "the last one");
    }

    [Test]
    public void AnArgumentThatNamesNoModeLeavesTheSetting()
    {
        Assert.That(BagUi.Mode(["--bag-ui=", "--bag-ui=fast", "--bag-ui"], "classic"), Is.EqualTo(BagUiMode.Classic));
        Assert.That(BagUi.Mode(["--bag-ui=fast"], null), Is.EqualTo(BagUiMode.Native));
    }

    [Test]
    public void TheStoredTextReadsBack()
    {
        foreach (var mode in System.Enum.GetValues<BagUiMode>()) Assert.That(BagUi.Parse(BagUi.Text(mode)), Is.EqualTo(mode));
    }
}
