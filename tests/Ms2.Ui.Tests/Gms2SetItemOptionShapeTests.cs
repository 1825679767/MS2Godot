using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>SetItemTable on made-up rows of both layouts: KMS's &lt;set&gt;&lt;part&gt; and GMS2's &lt;set optionID&gt; with the parts
/// in table/setitemoption.xml (set 15123101 of each data cut down).</summary>
public class Gms2SetItemOptionShapeTests
{
    static readonly Dictionary<int, string> Names = new() { [0] = "str", [19] = "car", [23] = "pap", [31] = "pen" };
    static readonly Dictionary<int, string> Specials = new()
    {
        [7] = "finalAdditionalDamage", [9] = "sgi", [10] = "atpToBap", [11] = "sgi_elite", [12] = "sgi_boss", [25] = "lddincrease",
    };

    static SetItemTable Table(string sets, string options) => new(XDocument.Parse(sets), (p, c, k) => p.Elements(c), _ => true,
        k => Names.TryGetValue(k, out var n) ? n : "", k => Specials.TryGetValue(k, out var n) ? n : "", options == null ? null : XDocument.Parse(options));

    static void AssertParts(SetItemTable t)
    {
        var s = t.Get(15123101);
        Assert.That(s, Is.Not.Null);
        Assert.That(s.ItemIds, Is.EqualTo(new[] { 11300451, 11400397 }));
        Assert.That(s.Parts.Keys, Is.EquivalentTo(new[] { 2, 4, 5 }));
        Assert.That(s.Parts[2].Stats[0], Is.EqualTo(9));
        Assert.That(s.Parts[4].Stats[23], Is.EqualTo(6));
        Assert.That(s.Parts[5].Stats[31], Is.EqualTo(20));
        Assert.That(s.Parts[5].Effects, Is.EqualTo(new[] { (0, (ushort)1) }));
        Assert.That(t.SetsOf(11400397), Has.Count.EqualTo(1));
    }

    [Test]
    public void TheKmsSetReadsItsOwnParts() => AssertParts(Table(
        "<ms2><set id=\"15123101\" itemIDs=\"11300451,11400397\" optionID=\"15123101\">"
        + "<part count=\"2\" str=\"9\"/><part count=\"4\" pap=\"6\"/><part count=\"5\" additionalEffectID=\"0\" additionalEffectLevel=\"1\" pen=\"20\"/></set></ms2>", null));

    [Test]
    public void TheGms2SetReadsTheOptionRowsParts() => AssertParts(Table(
        "<ms2><set id=\"15123101\" itemIDs=\"11300451,11400397\" optionID=\"15123101\"/></ms2>",
        "<ms2><option id=\"15123101\">"
        + "<part count=\"2\" additionalEffectID=\"0\" additionalEffectLevel=\"1\" str_value_base=\"9\"/>"
        + "<part count=\"4\" additionalEffectID=\"0\" additionalEffectLevel=\"1\" pap_value_base=\"6\"/>"
        + "<part count=\"5\" additionalEffectID=\"0\" additionalEffectLevel=\"1\" pen_rate_base=\"0.02\"/></option></ms2>"));

    /// <summary>XmlQuery(..., bool&amp;) (setiteminfo.cpp:44-46): the two flags of a set are yes/no texts; the data writes "true".</summary>
    [TestCase("true", true)]
    [TestCase("TRUE", true)]
    [TestCase("yes", true)]
    [TestCase("1", true)]
    [TestCase("false", false)]
    [TestCase("0", false)]
    [TestCase("", false)]
    public void TheSetsFlagsAreYesNoTexts(string text, bool on)
    {
        var s = Table($"<ms2><set id=\"1\" itemIDs=\"5\" isDisableTooltip=\"{text}\" showEffectIfItsSetItemMotion=\"{text}\"/></ms2>", null).Get(1);
        Assert.That((s.DisableTooltip, s.ShowEffect), Is.EqualTo((on, on)));
    }

    [Test]
    public void ASetWithItsOwnPartsKeepsThem()
    {
        var t = Table("<ms2><set id=\"1\" itemIDs=\"5\" optionID=\"7\"><part count=\"2\" str=\"3\"/></set></ms2>",
            "<ms2><option id=\"7\"><part count=\"2\" str_value_base=\"9\"/><part count=\"4\" pap_value_base=\"6\"/></option></ms2>");
        Assert.That(t.Get(1).Parts.Keys, Is.EqualTo(new[] { 2 }));
        Assert.That(t.Get(1).Parts[2].Stats[0], Is.EqualTo(3));
    }

    [Test]
    public void TheGms2SetReadsSpecialAbilitiesTargetRemapAndAllStats()
    {
        var t = Table(
            "<ms2><set id=\"16082501\" itemIDs=\"11300001,11400001,11500001,11600001\" optionID=\"16082501\"/></ms2>",
            "<ms2><option id=\"16082501\">"
            + "<part count=\"2\" car_value_base=\"15\" finaladditionaldamage_rate_base=\"0.03\" lddincrease_rate_base=\"0.02\"/>"
            + "<part count=\"3\" sgi_rate_base=\"0.04\" sgi_target=\"3\" sgi_boss_rate_base=\"0.05\" sgi_boss_target=\"4\"/>"
            + "<part count=\"4\" sgi_rate_base=\"0.06\" sgi_target=\"4\"/></option></ms2>");
        var s = t.Get(16082501);
        Assert.That(s, Is.Not.Null);
        Assert.That(s.Parts[2].Stats[19], Is.EqualTo(15), "car_value_base (stat 19)");
        Assert.That(s.Parts[2].Specials[7], Is.EqualTo(30), "lowercase finaladditionaldamage_rate_base");
        Assert.That(s.Parts[2].Specials[25], Is.EqualTo(20), "lddincrease_rate_base");
        Assert.That(s.Parts[3].Specials[11], Is.EqualTo(40), "sgi_rate_base with sgi_target=3 -> sgi_elite (11)");
        Assert.That(s.Parts[3].Specials[12], Is.EqualTo(50), "sgi_boss_rate_base with sgi_boss_target=4 -> sgi_boss (12)");
        Assert.That(s.Parts[4].Specials[12], Is.EqualTo(60), "sgi_rate_base with sgi_target=4 -> sgi_boss (12)");
    }
}

[DataFixture]
public class Gms2SetItemTooltipDataTests
{
    static string FormatPrefix(string fmt)
    {
        if (string.IsNullOrEmpty(fmt)) return "";
        int i = fmt.IndexOf('{');
        return (i > 0 ? fmt[..i] : fmt).Trim();
    }

    /// <summary>GMS2 table/setitemoption.xml special ability loading and tooltip rendering (KMS companion:
    /// <see cref="Gms2SetItemOptionShapeTests.TheKmsSetReadsItsOwnParts"/> and <see cref="EquipmentSetNameTests"/>).</summary>
    [Test]
    [GameData("gms2")]
    public void Gms2SetItemsLoadSpecialAbilitiesAndRenderBossAndTotalDamageInTooltip()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var t = GameTables.Shared(packs, "en");
        var parts = t.SetItems.All.SelectMany(s => s.Parts.Values).ToList();
        Assert.That(parts.Count(p => p.Specials.ContainsKey(12)), Is.GreaterThan(0), "sgi_boss set bonuses");
        Assert.That(parts.Count(p => p.Specials.ContainsKey(7)), Is.GreaterThan(0), "finalAdditionalDamage set bonuses");
        Assert.That(parts.Count(p => p.Specials.ContainsKey(11)), Is.GreaterThan(0), "sgi_elite set bonuses");
        Assert.That(parts.Count(p => p.Stats.ContainsKey(19)), Is.GreaterThan(0), "car stat 19 set bonuses");
        Assert.That(t.SpecialAbilityName(12), Is.Not.Empty, "s_item_opt_sa_improve_damage_bossNpc");
        string bossPrefix = FormatPrefix(t.ItemOptions.SpecialValueText(12));
        string totalPrefix = FormatPrefix(t.ItemOptions.SpecialValueText(7));
        Assert.That(bossPrefix, Is.Not.Empty, "s_item_opt_sa_improve_damage_bossNpc_r");
        Assert.That(totalPrefix, Is.Not.Empty, "s_item_opt_sa_improve_damage_final_r");

        var model = new UiModel(t);
        var bossSet = t.SetItems.All.First(s => !s.DisableTooltip && s.Parts.Values.Any(p => p.Specials.ContainsKey(12)) && s.ItemIds.Any(id => t.Items.Get(id) != null));
        var bossItem = Item.Create(t.Items, bossSet.ItemIds.First(id => t.Items.Get(id) != null), 4);
        var bossTip = new ItemTooltip(model, 0x200);
        Assert.That(bossTip.Fill(bossItem), Is.True);
        var bossLines = string.Join("\n", ((IEnumerable<object>)bossTip.Data["itemStatusSet"]).Select(o => o?.ToString() ?? ""));
        Assert.That(bossLines, Does.Contain(bossPrefix), "set tooltip shows boss damage bonus line");

        var finalSet = t.SetItems.All.First(s => !s.DisableTooltip && s.Parts.Values.Any(p => p.Specials.ContainsKey(7)) && s.ItemIds.Any(id => t.Items.Get(id) != null));
        var finalItem = Item.Create(t.Items, finalSet.ItemIds.First(id => t.Items.Get(id) != null), 4);
        var finalTip = new ItemTooltip(model, 0x200);
        Assert.That(finalTip.Fill(finalItem), Is.True);
        var finalLines = string.Join("\n", ((IEnumerable<object>)finalTip.Data["itemStatusSet"]).Select(o => o?.ToString() ?? ""));
        Assert.That(finalLines, Does.Contain(totalPrefix), "set tooltip shows final additional damage bonus line");
    }
}
