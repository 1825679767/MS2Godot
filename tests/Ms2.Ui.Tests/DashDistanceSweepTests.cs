using System.Text;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// CMotionController::vfunc_5 (motioncontroller.cpp:111-160) adds the PC's special ability 4 total (dashDistance,
/// CEquipment::FUN_1411e0f50, equipment.cpp:698-700) to a "Dash" animation's motion speed. Nothing in either data set
/// grants that ability: no additional effect, item, item option, set item or table row names it (only the ability string
/// table's own row), so the total is 0 for every PC and the skill motion leaves it out.
/// </summary>
[DataFixture]
public class DashDistanceSweepTests
{
    static readonly string[] Sources = ["additionaleffect/", "table/", "itemdata/", "item/", "pet/", "riding/"];

    [Test, GameData]
    public void NoDataGrantsTheDashDistanceAbility()
    {
        using var packs = new PackSet(RcGap.Data(DataSets.Var));
        var names = packs.List("Xml").Where(n => Sources.Any(s => n.StartsWith(s, StringComparison.Ordinal))).ToList();
        int scanned = 0, abilities = 0;
        var grants = new List<string>();
        foreach (var n in names)
        {
            var bytes = packs.Read("Xml", n);
            using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            string text = reader.ReadToEnd();
            scanned++;
            if (text.Contains("<SpecialAbility", StringComparison.Ordinal)) abilities++;
            if (!text.Contains("dashdistance", StringComparison.OrdinalIgnoreCase)) continue;
            if (n.EndsWith("specialabilitystringtable.xml", StringComparison.Ordinal))
            {
                Assert.That(text, Does.Contain("<key id=\"4\" option=\"dashDistance\""), "ability 4 is dashDistance");
                continue;
            }
            grants.Add(n);
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: {scanned} entries, {abilities} with a special ability block");
        Assert.That(abilities, Is.GreaterThan(0), "the scan reads the ability blocks");
        Assert.That(grants, Is.Empty, "no entry grants dashDistance");
    }
}
