using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class HudTests
{
    /// <summary>
    /// A release build shows what the retail client shows in the upper HUD's version field: nothing while the watermark feature
    /// (0xc9) is off, the movie's own hidden text stays hidden. Before, the development client's unconditional block
    /// (uiupperhuddialog.cpp:316-322) showed it on every build.
    /// </summary>
    [Test]
    [GameData]
    public void TheReleaseUpperHudKeepsTheVersionFieldHiddenWithoutTheWatermark()
    {
        var m = Model();
        m.Features.Remove(Feature.VersionText);
        var h = Load(new UpperHudController(), m);
        var v = h.FindNamed("m_version") as AsTextField;
        Assert.That(v, Is.Not.Null);
        Assert.That(v.visible, Is.False);
    }

    /// <summary>SetPcBangState (uiupperhuddialog.cpp:972): KR has one PC bang button, the China region one for the grades 1 to 3 and one for
    /// 0 and 4; each opens the bonus window (:267-269).</summary>
    [Test]
    [GameData("kms", "cms2")]
    public void ThePcBangButtonOfTheRegionShowsAndClicks()
    {
        bool cn = DataSets.Name == "cms2";
        var c = new UpperHudController();
        int clicks = 0;
        c.PcBangClick += () => clicks++;
        var h = Load(c, Model());
        string[] names = { "m_pcBangButton", "m_pcBangButtonCn1", "m_pcBangButtonCn2" };
        foreach (var (grade, on) in new[] { (-1, -1), (0, cn ? 2 : 0), (1, cn ? 1 : 0), (3, cn ? 1 : 0), (4, cn ? 2 : 0) })
        {
            c.PcBangGrade = grade;
            c.RefreshPcBang();
            Assert.That(names.Select(n => ((AsDisplayObject)h.Child(n)).visible), Is.EqualTo(names.Select((_, i) => i == on)), $"grade {grade}");
        }
        foreach (string n in names) h.Player.Call(h.Child(n), "dispatchEvent", new object[] { h.RT.GetClass("flash.events.Event").Construct("buttonClick", false, false) });
        Assert.That(clicks, Is.EqualTo(3));
    }

    /// <summary>The watermark feature shows the field with s_upper_hud_version (uiupperhuddialog.cpp:306-315).</summary>
    [Test]
    [GameData]
    public void TheWatermarkFeatureShowsTheVersionText()
    {
        var m = Model();
        m.Features.Add(Feature.VersionText);
        var h = Load(new UpperHudController(), m);
        var v = h.FindNamed("m_version") as AsTextField;
        Assert.That(v.visible, Is.True);
        string common = m.Tables.Common("s_upper_hud_version") ?? "";
        if (common.Length > 0) Assert.That(v.Text, Is.Not.EqualTo(""));
    }

    /// <summary>A non-release build shows its commit there, the field made multiline as the development client does.</summary>
    [Test]
    [GameData]
    public void ANonReleaseBuildShowsItsCommitInTheVersionField()
    {
        var m = Model();
        m.Features.Remove(Feature.VersionText);
        var h = Load(new UpperHudController { BuildCommit = "0123abcde" }, m);
        var v = h.FindNamed("m_version") as AsTextField;
        Assert.That(v.visible, Is.True);
        Assert.That(h.Get(v, "multiline"), Is.EqualTo(true));
        Assert.That(v.Text, Is.EqualTo("0123abcde"));

        m = Model();
        m.Features.Add(Feature.VersionText);
        h = Load(new UpperHudController { BuildCommit = "0123abcde" }, m);
        v = h.FindNamed("m_version") as AsTextField;
        Assert.That(v.visible, Is.True);
        Assert.That(v.Text, Does.EndWith("0123abcde"));
    }

    /// <summary>UIUpperHudDialog::SetVersionText (@0x141357640, uiupperhuddialog.cpp:650-666) and ToggleVersionText
    /// (@0x1413579d0, :669-676): ignores hidden m_version, formats "{date}\t{bonus:+#}" without 0xc9 and prefixes
    /// s_upper_hud_version + "\n" with 0xc9.</summary>
    [Test]
    [GameData]
    public void SetVersionTextUpdatesVisibleFieldWithWatermarkAndToggle()
    {
        long t = new System.DateTimeOffset(2026, 12, 17, 15, 30, 45, System.TimeSpan.Zero).ToUnixTimeSeconds();
        string expectedDate = MailTexts.DateString(t, 0);

        var m = Model();
        m.Features.Remove(Feature.VersionText);
        var ctrl = new UpperHudController();
        var h = Load(ctrl, m);
        var v = h.FindNamed("m_version") as AsTextField;
        Assert.That(v, Is.Not.Null);
        Assert.That(v.visible, Is.False);
        string beforeHidden = v.Text;
        ctrl.SetVersionText(t, 120);
        Assert.That(v.Text, Is.EqualTo(beforeHidden), "hidden m_version is not updated");

        Assert.That(ctrl.ToggleVersionText(), Is.True);
        Assert.That(v.visible, Is.True);
        ctrl.SetVersionText(t, 120);
        Assert.That(v.Text, Is.EqualTo($"{expectedDate}\t+120"));
        ctrl.SetVersionText(t, -30);
        Assert.That(v.Text, Is.EqualTo($"{expectedDate}\t-30"));
        Assert.That(ctrl.ToggleVersionText(), Is.False);
        Assert.That(v.visible, Is.False);

        m = Model();
        m.Features.Add(Feature.VersionText);
        ctrl = new UpperHudController();
        h = Load(ctrl, m);
        v = h.FindNamed("m_version") as AsTextField;
        Assert.That(v.visible, Is.True);
        ctrl.SetVersionText(t, 60);
        string expected = UpperHudController.FormatVersionText(m.Tables.Common("s_upper_hud_version"), t, 60, 0, true);
        // set as htmlText: the LF ends a paragraph (StyledText::AppendString), which the field's text reads as CR
        Assert.That(v.Text, Is.EqualTo(expected.Replace('\n', '\r')));
    }
}
