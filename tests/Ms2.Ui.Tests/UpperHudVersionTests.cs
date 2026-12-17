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
        var saved = Ms2.Net.MsTime.Save();
        try
        {
            Ms2.Net.MsTime.SetTimeZone(0, 0);
            long t = new System.DateTimeOffset(2026, 12, 17, 15, 30, 45, System.TimeSpan.Zero).ToUnixTimeSeconds();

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
            Assert.That(v.Text, Is.EqualTo("2026/12/17 15:30:45\t+120"));
            ctrl.SetVersionText(t, -30);
            Assert.That(v.Text, Is.EqualTo("2026/12/17 15:30:45\t-30"));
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
            Assert.That(v.Text, Is.EqualTo(expected));
        }
        finally
        {
            Ms2.Net.MsTime.Restore(saved);
        }
    }
}
