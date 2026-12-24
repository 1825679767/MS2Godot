using Ms2.Ui.Items;
using Ms2.Ui.Phone;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>An item's tooltip as the lines of a details panel. The texts have the markup of the client's own tables.</summary>
public class ItemSheetTests
{
    static Dictionary<string, object> Item(params (string Key, object Value)[] more)
    {
        var d = new Dictionary<string, object> { ["itemName"] = "Name", ["itemGrade"] = 1 };
        foreach (var (k, v) in more) d[k] = v;
        return d;
    }

    static Dictionary<string, object> Row(params (string Key, object Value)[] members) => members.ToDictionary(m => m.Key, m => m.Value);

    static PhoneSheet Sheet(params (string Key, object Value)[] more)
    {
        var s = new PhoneSheet();
        ItemSheet.Fill(s, Item(more), "Epic", "Only worn");
        return s;
    }

    static string Words(PhoneLine l) => string.Concat(l.Runs.Select(r => r.Text));
    static string[] Lines(PhoneSheet s) => s.Lines.Select(l => $"{l.Kind}: {Words(l)}" + (l.Right == null ? "" : " | " + l.Right)).ToArray();

    const string Basic = "<font color='#ffffff'>Basic\n  \u2022 Attack +10\n  \u2022 Attack Speed +5\n</font>";
    const string Bonus = "<font color='#91a8ff'>Bonus\n  <font color='#d659ff'>\u2022 Piercing +3%</font>\n</font>";
    const string Enchant = "<font color='#ffd200'>Enchanted\n  \u2022 Attack +2\n</font>";

    [Test]
    public void HeadingsRowsAndTheirColours()
    {
        var s = Sheet(("itemStatus", Basic + "<font size='3'>\n</font>" + Bonus));
        Assert.That(Lines(s), Is.EqualTo(new[] { "Head: Basic", "Main: Attack +10", "Main: Attack Speed +5", "Head: Bonus", "Main: Piercing +3%" }));
        Assert.That(s.Lines.Select(l => l.Runs[0].Color), Is.EqualTo(new uint[] { 0xffffff, 0xffffff, 0xffffff, 0x91a8ff, 0xd659ff }));
    }

    [Test]
    public void AChangeStandsOnItsOwnAttributesLine()
    {
        var s = Sheet(("itemStatus", Basic + Bonus + Enchant), ("itemCompare", new List<object>
        {
            Row(("statName", "Attack Speed"), ("statValue", "2"), ("up", false)),
            Row(("statName", "Attack"), ("statValue", "7"), ("up", true)),
            Row(("statName", "Health"), ("statRate", "4%"), ("up", false)),
        }));
        Assert.That(Lines(s), Is.EqualTo(new[]
        {
            "Head: Basic", "Main: Attack +10 | +7", "Main: Attack Speed +5 | -2", "Head: Bonus", "Main: Piercing +3%",
            "Small: Only worn", "Main: Health | -4%", "Head: Enchanted", "Main: Attack +2",
        }));
        Assert.That(s.Lines[1].RightColor, Is.Not.EqualTo(s.Lines[2].RightColor), "better and worse differ");
    }

    [Test]
    public void OnlyWhatGetsLessIsTheWornItemsAlone()
    {
        var s = Sheet(("itemStatus", Basic), ("extraDescription", new List<object> { Row(("text", "Score 28"), ("color", "aaaaaa")) }), ("itemCompare", new List<object>
        {
            Row(("statName", "Score"), ("statRate", "28"), ("up", true)),
            Row(("statName", "Health"), ("statValue", "4"), ("up", true)),
        }));
        var lines = Lines(s).ToList();
        Assert.That(lines, Has.None.Contains("Only worn"));
        Assert.That(lines, Has.One.EndsWith("Score 28 | +28"));
        Assert.That(lines, Has.One.EqualTo("Main: Health | +4"));
    }

    [Test]
    public void AnEmptySocketIsAFrameAndAClosedOneItsPicture()
    {
        var s = Sheet(("itemSocket", "<font color='#9d67ff'>Socket\n\u2022 <img src='gem_a' vspace='-6'> Attack +1</img>\n\u2022 <img src='export_socket_empty'> Empty\n\u2022 <img src='export_socket_lock'> Locked\n</font>"));
        Assert.That(s.Lines.Select(l => (l.Kind, l.Icon)), Is.EqualTo(new[]
        {
            (PhoneLineKind.Head, null), (PhoneLineKind.Socket, "gem_a"), (PhoneLineKind.Socket, ""), (PhoneLineKind.Socket, "export_socket_lock"),
        }));
        Assert.That(Words(s.Lines[1]).Trim(), Is.EqualTo("Attack +1"));
    }

    [Test]
    public void ASetIsItsNameItsPiecesAndWhatItGives()
    {
        string html = "<font color='#00d205'>Fire (1/3)\n</font>&nbsp;&nbsp;<font color='#ffffff'>Hat\n</font>&nbsp;&nbsp;<font color='#505050'>Gloves\n</font>"
            + "&nbsp;&nbsp;<font color='#ffffff'>2 Pieces\n</font>&#160;&#160;<font color='#ffffff'>\u2022 Attack +9\n</font>&#160;&#160;<font color='#ffffff'>\u2022 Health +8\n</font>"
            + "&nbsp;&nbsp;<font color='#505050'>3 Pieces\n</font>&#160;&#160;<font color='#505050'>\u2022 Attack +20\n</font>";
        string[] want = { "Head: Fire (1/3)", "Small: Hat, Gloves", "Small: 2 Pieces: Attack +9, Health +8", "Small: 3 Pieces: Attack +20" };
        Assert.That(Lines(Sheet(("itemStatusSet", html))), Is.EqualTo(want));
        Assert.That(Lines(Sheet(("itemStatusSet", new List<object> { html, html }))), Is.EqualTo(want.Concat(want)));
        Assert.That(Sheet(("itemStatusSet", html)).Lines[1].Runs[1].Color, Is.EqualTo(PhoneKit.Quiet), "a dark colour is made readable");
    }

    [Test]
    public void ABarBecomesItsValue()
        => Assert.That(Lines(Sheet(("itemStatus", "<font color='#ffd200'>Experience\n</font>gauge:\n\n"), ("itemEnchantExpString", "12 / 100"))),
            Is.EqualTo(new[] { "Main: Experience | 12 / 100" }).Or.EqualTo(new[] { "Head: Experience | 12 / 100" }));

    [Test]
    public void TheTextsArePartedFromTheAttributes()
    {
        var s = Sheet(("itemStatus", Basic), ("itemDescription", "One.\nTwo."), ("extraDescription", new List<object> { Row(("text", "Level 5"), ("color", "aaaaaa")) }));
        Assert.That(Lines(s).Skip(3), Is.EqualTo(new[] { "Small: One.", "Small: Two.", "Small: Level 5" }));
        Assert.That(s.Lines.Select(l => l.Parted), Is.EqualTo(new[] { false, false, false, true, false, false }));
        Assert.That(Sheet(("itemDescription", "One.")).Lines[0].Parted, Is.False, "nothing is above it");
    }

    [Test]
    public void AnUnmetNeedColoursTheLineUnderTheName()
    {
        uint plain = new PhoneSheet().UnderColor;
        Assert.That(Sheet(("extraDescription", new List<object> { Row(("text", "Level 5"), ("color", "aaaaaa")) })).UnderColor, Is.EqualTo(plain));
        Assert.That(Sheet(("extraDescription", new List<object> { Row(("text", "Level 90"), ("color", "ff4040")) })).UnderColor, Is.Not.EqualTo(plain));
    }

    [Test]
    public void TheFirstLimitIsInTheHeadAndTheOthersInTheList()
    {
        var one = Sheet(("notExchange", "Binds on Equip"));
        Assert.That((one.Limit, one.Lines.Count), Is.EqualTo(("Binds on Equip", 0)));
        var two = Sheet(("notExchange", "Bound\nCannot be sold"));
        Assert.That(two.Limit, Is.EqualTo("Bound"));
        Assert.That(Lines(two), Is.EqualTo(new[] { "Small: Cannot be sold" }));
    }

    [Test]
    public void AnItemWithoutDetailsHasOnlyItsName()
    {
        var s = Sheet();
        Assert.That((s.Name, s.Under, s.Limit, s.Lines.Count), Is.EqualTo(("Name", "Epic", "", 0)));
    }
}
