using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The switch of the windows drawn without their movies: argument over setting over native.</summary>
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
    public void TheSwitchHasOneArgumentForAllWindowsAndKeepsTheBagsOwn()
    {
        Assert.That(BagUi.Mode(["--window-ui=classic"], "native"), Is.EqualTo(BagUiMode.Classic));
        Assert.That(BagUi.Mode(["--window-ui=classic", "--bag-ui=native"], null), Is.EqualTo(BagUiMode.Native), "the last one");
        Assert.That(BagUi.Value("--window-ui=x"), Is.EqualTo("x"));
        Assert.That(BagUi.Value("--bag-ui=x"), Is.EqualTo("x"));
        Assert.That(BagUi.Value("--windowed"), Is.Null);
    }

    [Test]
    public void AnArgumentThatNamesNoModeLeavesTheSetting()
    {
        Assert.That(BagUi.Mode(["--bag-ui=", "--bag-ui=fast", "--bag-ui"], "classic"), Is.EqualTo(BagUiMode.Classic));
        Assert.That(BagUi.Mode(["--bag-ui=fast"], null), Is.EqualTo(BagUiMode.Native));
    }

    /// <summary>The options row is locked by an argument that names a mode, not by one the choice passes over.</summary>
    [Test]
    public void OnlyAnArgumentThatNamesAModeAsksForOne()
    {
        Assert.That(BagUi.Asked(["--window-ui=fast", "--bag-ui=", "--windowed"]), Is.Null);
        Assert.That(BagUi.Asked(["--window-ui=Classic", "--bag-ui=fast"]), Is.EqualTo(BagUiMode.Classic));
        Assert.That(BagUi.Asked([]), Is.Null);
    }

    [Test]
    public void TheStoredTextReadsBack()
    {
        foreach (var mode in System.Enum.GetValues<BagUiMode>()) Assert.That(BagUi.Parse(BagUi.Text(mode)), Is.EqualTo(mode));
    }
}
