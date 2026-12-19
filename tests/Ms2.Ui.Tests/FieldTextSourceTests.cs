using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// A text field whose htmlText is a Flash-table key (the CLIK tooltips' tooltipData id, TooltipLabel.fillData) is drawn from the
/// translator's html (FontTranslator::Translate @0x1422f9d10, fontconfig.cpp:315-324, SetResultHtml): every key of the table whose
/// value has markup gives the view that value's document, with its colours, sizes and line breaks, never the bare text.
/// </summary>
[DataFixture]
public class FieldTextSourceTests
{
    static (Runtime rt, Player p) Empty(System.Func<string, string> translate)
    {
        var rt = new Runtime();
        var layout = new JsonObject { ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 }, ["symbols"] = new JsonObject(), ["root"] = new JsonObject() };
        var p = new Player(rt, layout) { Translate = translate };
        Runtime.Current = rt;
        return (rt, p);
    }

    static AsTextField Field(Runtime rt, Player p, bool multiline = true)
    {
        var tf = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
        tf.multiline = multiline; tf.wordWrap = multiline; tf.width = 300; tf.height = 400;
        p.Stage.addChild(tf);
        return tf;
    }

    [Test] [GameData] public void EveryMarkedUpFlashKeyDrawsItsDocument()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var flash = GameStrings.FlashTable(packs, "en", LobbyFeatures.LocaleOf(packs));
        var (rt, p) = Empty(k => flash.TryGetValue(k, out var t) ? t : k);
        int checkedKeys = 0;
        var bad = new System.Collections.Generic.List<string>();
        foreach (var (key, value) in flash)
        {
            if (!key.StartsWith('$') || key.Length < 2 || !value.Contains('<')) continue;
            checkedKeys++;
            foreach (bool multiline in new[] { true, false })      // the tooltip label's field is single-line until it wraps
            {
                var tf = Field(rt, p, multiline);
                tf.htmlText = key;
                var html = FieldTextSource.Html(tf);
                if (html == null) { bad.Add(key + ": no html"); break; }
                if (html != value) { bad.Add(key + ": not the table's value"); break; }
                var direct = Field(rt, p, multiline);
                direct.htmlText = html;
                // the key's field holds the value as its html, so its last P's break is the value's, as in a direct set
                if (direct.text != tf.text) { bad.Add(key + ": text differs"); break; }
            }
        }
        Assert.That(checkedKeys, Is.GreaterThan(100), "the Flash table's marked-up keys");
        Assert.That(bad, Is.Empty, $"{bad.Count} of {checkedKeys}: " + string.Join("; ", bad.GetRange(0, System.Math.Min(10, bad.Count))));
        TestContext.Out.WriteLine($"{checkedKeys} marked-up keys");
    }

    /// <summary>The upper HUD's gamepad button tooltip (uiupperhuddialog m_gamePadOff tooltipData id): its title keeps the table's
    /// colour and its description is a line of its own, in the label's single-line field.</summary>
    [Test] [GameData] public void GamepadTooltipKeepsItsTitleColourAndLines()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var flash = GameStrings.FlashTable(packs, "en", LobbyFeatures.LocaleOf(packs));
        Assert.That(flash.ContainsKey("$s_upper_hud_tooltip_gamepad_off"), Is.True, "the data's Flash row");
        var (rt, p) = Empty(k => flash.TryGetValue(k, out var t) ? t : k);
        var tf = Field(rt, p, false);
        tf.htmlText = "$s_upper_hud_tooltip_gamepad_off";
        var html = FieldTextSource.Html(tf);
        Assert.That(html, Is.Not.Null);
        Assert.That(html.ToUpperInvariant(), Does.Contain("#FFD200"));
        Assert.That(tf.text.Split('\r', '\n').Length, Is.GreaterThanOrEqualTo(3));
    }

    /// <summary>A key set as text is drawn from the translated html too (the text setter translates the same way); a plain text
    /// and a field with no html are drawn from the bare text; an html that is not a key is drawn as set.</summary>
    [Test] public void KeyAsTextPlainTextAndOtherHtml()
    {
        const string value = "<font color='#ff0000'>x</font>";
        var (rt, p) = Empty(k => k == "$k" ? value : k);
        var tf = Field(rt, p);
        tf.text = "$k";
        Assert.That(FieldTextSource.Html(tf), Is.EqualTo(value));
        var plain = Field(rt, p);
        plain.text = "plain";
        Assert.That(FieldTextSource.Html(plain), Is.Null);
        Assert.That(FieldTextSource.Html(Field(rt, p)), Is.Null);
        var h = Field(rt, p);
        h.htmlText = "<b>a</b>";
        Assert.That(FieldTextSource.Html(h), Is.EqualTo("<b>a</b>"));
    }
}
