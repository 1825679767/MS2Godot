using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The per-field rule flags the dungeon and field rules read: &lt;ui fallDamage&gt; (CFieldDataCli::vfunc, fielddatacli.cpp:227;
/// the ctor's value is 1, PCBase::SendFallDamage sends nothing where it is 0, pcbase.cpp:4357).
/// </summary>
[DataFixture]
public class FieldRuleFlagsTests
{
    /// <summary>XmlGetAttr of an int is QueryIntAttribute (sscanf "%d", tinyxmlhelper.cpp:151): a value with a leading number reads
    /// that number ("0x1" is 0), a value without one keeps the default 1.</summary>
    static bool Flag(string s) =>
        s == null || System.Text.RegularExpressions.Regex.Match(s, @"^\s*[+-]?\d+") is not { Success: true } m || long.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture) != 0;

    /// <summary>Every field reads fallDamage as the number of its default environment's &lt;ui&gt; (1 where absent or not a number).</summary>
    [Test, GameData]
    public void EveryFieldReadsItsFallDamage()
    {
        using var packs = new PackSet(RcGap.Data(DataSets.Var));
        int fields = 0, off = 0;
        var wrong = new List<string>();
        foreach (var fd in FieldData.Document(packs).Root.Elements("fieldData"))
        {
            var f = FieldData.FromEntry(packs, fd);
            if (f == null) continue;
            fields++;
            var ui = Ms2.Ui.FeatureElements.SelectEnvironment(packs, fd).Element("ui");
            var s = (string)ui?.Attribute("fallDamage");
            bool want = Flag(s);
            if (!want) off++;
            if (f.FallDamage != want) wrong.Add($"{f.Id} fallDamage=\"{s}\": FallDamage {f.FallDamage}, want {want}");
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: {fields} fields, {off} with fallDamage 0");
        foreach (var w in wrong.Take(20)) TestContext.Out.WriteLine(w);
        Assert.That(fields, Is.GreaterThan(1000));
        Assert.That(off, Is.GreaterThan(0), "some field turns fall damage off");
        Assert.That(wrong, Is.Empty);
    }

    /// <summary>Every field reads homeReturnable as the number of its default environment's &lt;property&gt; (1 where absent or not a number).</summary>
    [Test, GameData]
    public void EveryFieldReadsItsHomeReturnable()
    {
        using var packs = new PackSet(RcGap.Data(DataSets.Var));
        int fields = 0, off = 0;
        var wrong = new List<string>();
        foreach (var fd in FieldData.Document(packs).Root.Elements("fieldData"))
        {
            var f = FieldData.FromEntry(packs, fd);
            if (f == null) continue;
            fields++;
            var env = Ms2.Ui.FeatureElements.SelectEnvironment(packs, fd);
            var s = (string)(env.Element("property") ?? fd.Element("property"))?.Attribute("homeReturnable");
            bool want = Flag(s);
            if (!want) off++;
            if (f.HomeReturnable != want) wrong.Add($"{f.Id} homeReturnable=\"{s}\": HomeReturnable {f.HomeReturnable}, want {want}");
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: {fields} fields, {off} with homeReturnable 0");
        foreach (var w in wrong.Take(20)) TestContext.Out.WriteLine(w);
        Assert.That(fields, Is.GreaterThan(1000));
        Assert.That(off, Is.GreaterThan(0), "some field forbids the home return");
        Assert.That(wrong, Is.Empty);
    }
}
