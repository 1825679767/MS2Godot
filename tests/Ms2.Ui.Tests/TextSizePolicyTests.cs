using Ms2.Ui.Accessibility;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Unit tests for the readable-font / global UI text size scaling policy (<see cref="TextSizePolicy"/>).</summary>
public class TextSizePolicyTests
{
    [Test]
    public void Default100PercentNeverScalesAnyField()
    {
        Assert.That(TextSizePolicy.DefaultPercent, Is.EqualTo(100));
        Assert.That(TextSizePolicy.ParsePercent(""), Is.EqualTo(100));
        Assert.That(TextSizePolicy.ParsePercent("bad"), Is.EqualTo(100));
        Assert.That(TextSizePolicy.ComputeScale(100, 14f, 400f, 120f, 1.2f, true, true, false, false, "m_script"), Is.EqualTo(1f));
        Assert.That(TextSizePolicy.ShouldAutoShrink(1f, false, false, false, false), Is.False);
    }

    [Test]
    public void ParsesAndSnapsStepsInRange100To150()
    {
        Assert.That(TextSizePolicy.ParsePercent("150%"), Is.EqualTo(150));
        Assert.That(TextSizePolicy.ParsePercent("125"), Is.EqualTo(125));
        Assert.That(TextSizePolicy.ParsePercent("50"), Is.EqualTo(100));
        Assert.That(TextSizePolicy.ParsePercent("250"), Is.EqualTo(150));
        Assert.That(TextSizePolicy.NormalizePercent(138), Is.EqualTo(140));
        Assert.That(TextSizePolicy.NormalizeChoice("150"), Is.EqualTo("150"));
    }

    [Test]
    public void MultilineWrappedAndAutoSizeFieldsScaleTo150Percent()
    {
        // Talk dialog body, chat log, quest log description, tooltip text
        Assert.That(TextSizePolicy.ComputeScale(150, 14f, 500f, 120f, 1.2f, multiline: true, wordWrap: true, autoSize: false, isInput: false, "m_script"), Is.EqualTo(1.5f));
        // uitalkcinematic typingText.textField sizes a 1-line talk page tightly to unscaled textHeight (980x35 at 30px)
        Assert.That(TextSizePolicy.ComputeScale(150, 30f, 980f, 35f, 1.2f, multiline: true, wordWrap: true, autoSize: false, isInput: false, "textField"), Is.EqualTo(1.5f));
        // Compact 2-line button labels (e.g. Close\nESC, Next\nSpace in 1080p uitalkcinematic) stay at 1.0x so line 2 never clips
        Assert.That(TextSizePolicy.ComputeScale(150, 22f, 220f, 70f, 1.2f, multiline: true, wordWrap: true, autoSize: false, isInput: false, "textField", "uitalkcinematic", lineCount: 2), Is.EqualTo(1f));
        // Movies whose AS3 layouts depend tightly on 1x text measurements are excluded from enlargement (keep font swap)
        foreach (var movie in new[] { "uimainplayerinfo", "uiexpbar", "uiadventurelevelexpbar", "uiminimapdialog", "uiquestguidedialog", "commontooltip" })
            Assert.That(TextSizePolicy.ComputeScale(150, 14f, 260f, 100f, 1.2f, true, true, false, false, "m_desc", movie), Is.EqualTo(1f), movie);
        // Title bars and tiny 18px chat tabs stay at 1.0x
        Assert.That(TextSizePolicy.ComputeScale(150, 16f, 200f, 26f, 1.2f, false, false, false, false, "m_title", "uiinventorydialog"), Is.EqualTo(1f));
        Assert.That(TextSizePolicy.ComputeScale(150, 12f, 60f, 18f, 1.2f, false, false, false, false, "m_tab", "uimessengerdialog"), Is.EqualTo(1f));
        // Multi-line fields never trigger policy auto-shrink
        Assert.That(TextSizePolicy.ShouldAutoShrink(1.5f, false, false, false, false, lineCount: 2), Is.False);
        Assert.That(TextSizePolicy.ComputeScale(150, 15f, 360f, 200f, 1.2f, multiline: true, wordWrap: true, autoSize: false, isInput: false, "m_chatText"), Is.EqualTo(1.5f));
        Assert.That(TextSizePolicy.ComputeScale(150, 13f, 240f, 18f, 1.2f, multiline: false, wordWrap: false, autoSize: true, isInput: false, "m_subtitle"), Is.EqualTo(1.5f));
    }

    [Test]
    public void ExcludedSlotCountersAndTinyMicroBoxesStayAt100Percent()
    {
        // Item stack count, quickslot hotkey, cooldown, HUD HP/SP/level badges
        Assert.That(TextSizePolicy.IsExcludedField("m_count"), Is.True);
        Assert.That(TextSizePolicy.IsExcludedField("m_hotKey"), Is.True);
        Assert.That(TextSizePolicy.IsExcludedField("m_coolTime"), Is.True);
        Assert.That(TextSizePolicy.IsExcludedField("m_level"), Is.True);
        Assert.That(TextSizePolicy.IsExcludedField("m_salePrice"), Is.True);
        Assert.That(TextSizePolicy.IsExcludedField("m_originalPrice"), Is.True);
        Assert.That(TextSizePolicy.ComputeScale(150, 12f, 40f, 16f, 1.2f, false, false, false, false, "m_count"), Is.EqualTo(1f));
        Assert.That(TextSizePolicy.ComputeScale(150, 12f, 36f, 20f, 1.2f, false, false, false, false, "customSlotNum"), Is.EqualTo(1f));
        Assert.That(TextSizePolicy.ComputeScale(150, 12f, 120f, 16f, 1.2f, false, false, false, false, "tinyBar"), Is.EqualTo(1f));
    }

    /// <summary>The bill's sum is one auto-sized field of several lines with the total last; its box is the one of the text at 100%.</summary>
    [TestCase("m_totalFee")]
    [TestCase("m_totalFeeText")]
    [TestCase("m_totalPayback")]
    [TestCase("m_totalPaybackText")]
    public void TheSumsOfABillStayAt100PercentSoTheTotalIsNotCutOff(string field) =>
        Assert.That(TextSizePolicy.ComputeScale(150, 14f, 210f, 58f, 1.2f, true, false, true, false, field, "uimarketbilldialog", lineCount: 3), Is.EqualTo(1f));

    [Test]
    public void AMarketBannersPeriodStaysOnItsLineAndTheTallRowTextGrows()
    {
        float Scale(float h, string field, string movie) => TextSizePolicy.ComputeScale(150, 12f, 320f, h, 1.2f, true, true, false, false, field, movie);
        Assert.That(Scale(24f, "m_desc", "uimeratmarketdialog"), Is.EqualTo(1f), "one line on a banner");
        Assert.That(Scale(120f, "m_desc", "uimeratmarketdialog"), Is.EqualTo(1.5f), "the special tab's lines");
        Assert.That(Scale(24f, "m_desc", "uitalkcinematic"), Is.EqualTo(1.5f), "another movie's text");
    }

    [Test]
    public void SingleLineFixedBoxLabelsClampVerticallyAndEnableHorizontalShrink()
    {
        // 12pt font (lineH = 14.4) inside a 28px tall button box: vertical room = 22px -> maxV = 22 / 14.4 = 1.52 -> full 1.5x, with auto-shrink on
        float sTall = TextSizePolicy.ComputeScale(150, 12f, 140f, 28f, 1.2f, false, false, false, false, "m_label");
        Assert.That(sTall, Is.EqualTo(1.5f));
        Assert.That(TextSizePolicy.ShouldAutoShrink(sTall, false, false, false, false), Is.True);

        // 12pt font (lineH = 14.4) inside a 24px tall box: vertical room = 18px -> maxV = 1.25x (clamped below 1.5x so it does not clip vertically)
        float sMid = TextSizePolicy.ComputeScale(150, 12f, 140f, 24f, 1.2f, false, false, false, false, "m_label");
        Assert.That(sMid, Is.EqualTo(1.25f).Within(0.01f));
        Assert.That(TextSizePolicy.ShouldAutoShrink(sMid, false, false, false, false), Is.True);

        // Input fields do not auto-shrink horizontally (typing must stay readable) and clamp vertically
        float sInput = TextSizePolicy.ComputeScale(150, 12f, 220f, 24f, 1.2f, false, false, false, isInput: true, "m_input");
        Assert.That(sInput, Is.EqualTo(1.25f).Within(0.01f));
        Assert.That(TextSizePolicy.ShouldAutoShrink(sInput, false, false, false, isInput: true), Is.False);
    }

    [Test]
    public void ProportionalScrollMappingReachesFinalLinesAt150Percent()
    {
        // At 1.0x a 60-line chat log has maxScroll = 50; at 1.5x it wraps to lastPosition = 90.
        Assert.That(TextSizePolicy.MapScrollLine(0, 50, 90), Is.EqualTo(0));
        Assert.That(TextSizePolicy.MapScrollLine(25, 50, 90), Is.EqualTo(45));
        // Near-bottom manual scroll (49/50) reaches line 88/90 instead of stalling 40 lines short
        Assert.That(TextSizePolicy.MapScrollLine(49, 50, 90), Is.EqualTo(88));
        Assert.That(TextSizePolicy.MapScrollLine(50, 50, 90), Is.EqualTo(90));
        // Clamps safely on degenerate ranges
        Assert.That(TextSizePolicy.MapScrollLine(-1, 50, 90), Is.EqualTo(0));
        Assert.That(TextSizePolicy.MapScrollLine(10, 0, 90), Is.EqualTo(90));
        Assert.That(TextSizePolicy.MapScrollLine(10, 50, 0), Is.EqualTo(0));
    }
}
