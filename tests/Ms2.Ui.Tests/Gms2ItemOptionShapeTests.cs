using System.Xml.Linq;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>GMS2's item option rows (ItemOptionTables.Gms2Values) and the item file's option codes (ItemData), without data.</summary>
public class Gms2ItemOptionShapeTests
{
    // &lt;name&gt;_value_base for a value stat, &lt;name&gt;_rate_base for a rate stat in thousandths; a row of the other kind says so; a 0 and
    // a name that is neither a stat nor a special are dropped
    [Test]
    public void ARowsValuesAreReadByKind()
    {
        var t = new ItemOptionTables(null, new(), new());
        var e = XElement.Parse(@"<option code=""11200001"" grade=""3"" mar_value_base=""4"" pen_rate_base=""0.054"" abp_rate_base=""0""
            wapmin_rate_base=""0.1"" ndd_value_base=""2"" pen_value_base=""7"" calibration_value_base=""9"" optionNumPick=""2,2"" />");
        Assert.That(t.Gms2Values(e), Is.EqualTo(new[] { (26, 0, 4, false), (31, 0, 54, false), (27, 0, 100, true), (20, 0, 2, false), (31, 0, 7, true) }),
            "mar 4, pen 0.054 -> 54, the least attack's rate 0.1, ndd 2, pen's value 7");
    }

    // the GMS2 item files name the codes "constant" and "random"; the KMS rows' constantID and randomID win where present
    [Test]
    public void TheItemFilesOptionCodesAreReadFromEitherName()
    {
        ItemData Load(string option) => ItemData.Load(1, XElement.Parse($"<environment>{option}</environment>"));
        var gms = Load(@"<option static=""0"" random=""12"" constant=""11200001"" />");
        Assert.That((gms.ConstantId, gms.RandomId), Is.EqualTo((11200001, 12)));
        var kms = Load(@"<option constantID=""5"" randomID=""6"" constant=""7"" random=""8"" />");
        Assert.That((kms.ConstantId, kms.RandomId), Is.EqualTo((5, 6)));
    }

    // CItemOption::CopyGroup2From: the target's own options of that group go, those of its other groups stay
    [Test]
    public void ACopiedGroupReplacesTheTargets([Values] bool gms2)
    {
        Ms2.Net.Packets.ItemOptions Make() => gms2 ? Ms2.Net.Packets.ItemOptions.ForGms2() : new();
        Ms2.Net.Packets.ItemOptions from = Make(), to = Make();
        ItemOptionReader.Set(from, ItemOptionReader.Random, 3, 0, 5, false);
        ItemOptionReader.Set(to, ItemOptionReader.Random, 4, 0, 60, true);
        ItemOptionReader.Set(to, ItemOptionReader.Random, -1, 7, 8, false);
        ItemOptionReader.Set(to, ItemOptionReader.Constant, 1, 0, 9, false);
        ItemOptionReader.CopyGroup(from, to, ItemOptionReader.Random);
        Assert.That(ItemOptionReader.Group(to, ItemOptionReader.Random).Select(o => (o.Stat, o.Special, o.Value.Units)), Is.EqualTo(new[] { (3, 0, 5) }));
        Assert.That(ItemOptionReader.Group(to, ItemOptionReader.Constant).Select(o => (o.Stat, o.Special, o.Value.Units)), Is.EqualTo(new[] { (1, 0, 9) }));
    }
}
