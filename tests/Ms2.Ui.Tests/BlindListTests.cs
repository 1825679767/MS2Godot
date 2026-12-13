using System.Xml.Linq;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>BlindManager (blindmanager.cpp): the account's BlindList.xml lists, their load, save, block and test.</summary>
public class BlindListTests
{
    string dir;

    [SetUp]
    public void MakeDir()
    {
        dir = Path.Combine(Path.GetTempPath(), "ms2-blind-list-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
    }

    [TearDown]
    public void RemoveDir()
    {
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
    }

    string FilePath => Path.Combine(dir, BlindList.FileName);

    [Test]
    public void LoadKeepsEveryValidTypeAndDropsBadTypesAndPassedTimes()
    {
        File.WriteAllText(FilePath, """
            <?xml version="1.0" encoding="utf-8"?>
            <ms2>
              <blind type="0" target="Ann" time="200"/>
              <blind type="1" target="b" time="200"/>
              <blind type="2" target="12345678901234" time="200"/>
              <blind type="3" target="7" time="100"/>
              <blind type="4" target="Page" time="9223372036854775807"/>
              <blind type="5" target="sign" time="200"/>
              <blind type="6" target="six" time="200"/>
              <blind type="-1" target="neg" time="200"/>
              <blind type="0" target="Old" time="99"/>
            </ms2>
            """);
        var l = new BlindList { LocalNow = () => 100, ServerNow = () => 100 };
        l.Load(FilePath);
        Assert.That(Enumerable.Range(0, BlindList.Types).Select(l.Count), Is.EqualTo(new[] { 1, 1, 1, 1, 1, 1 }),
            "types 0..5 load; 6 and -1 are skipped; a time before the local clock is dropped, the same second is kept");
        Assert.That(l.IsBlocked(0, "Ann"), Is.True);
        Assert.That(l.IsBlocked(0, "ann"), Is.False, "keys are exact");
        Assert.That(l.IsBlocked(0, "Old"), Is.False);
        Assert.That(l.IsBlockedId(2, 12345678901234UL), Is.True);
        Assert.That(l.IsBlocked(3, "7"), Is.False, "loaded, but not after the server clock");
        Assert.That(l.IsBlocked(4, "Page") && l.IsBlocked(5, "sign"), Is.True);
        Assert.That(l.IsBlocked(6, "six") || l.IsBlocked(-1, "neg"), Is.False);
        l.ServerNow = () => 200;
        Assert.That(l.IsBlocked(0, "Ann"), Is.False, "IsBlocked compares with the server clock");
    }

    [Test]
    public void MissingOrBrokenFilesAreEmpty()
    {
        var l = new BlindList();
        l.Load(FilePath);
        Assert.That(l.Count(0), Is.Zero);
        File.WriteAllText(FilePath, "<ms2><blind");
        l.Load(FilePath);
        Assert.That(l.Count(0), Is.Zero);
        File.WriteAllText(FilePath, "<other><blind type=\"0\" target=\"a\" time=\"9\"/></other>");
        l.Load(FilePath);
        Assert.That(l.Count(0), Is.Zero, "the root must be ms2");
    }

    [Test]
    public void BlockLastsADayInKoreaElseForEverAndSaves()
    {
        var kr = new BlindList { RegionKr = true, LocalNow = () => 1000, ServerNow = () => 1000 };
        kr.Load(FilePath);
        Assert.That(kr.Block(0, "Ann"), Is.True);
        Assert.That(kr.BlockId(3, 42), Is.True);
        Assert.That(kr.Block(6, "x") || kr.Block(-1, "x"), Is.False);
        var doc = XDocument.Load(FilePath);
        Assert.That(doc.Declaration?.Encoding, Is.EqualTo("utf-8"));
        // " data the game reads in; do not edit it by hand "
        Assert.That(doc.Nodes().OfType<XComment>().Single().Value, Is.EqualTo(" \ud30c\uc2f1\ud574\uc11c \uc0ac\uc6a9\ud558\ub294 \ub370\uc774\ud130\uc774\ub2c8 \uc9c1\uc811 \uc218\uc815\ud558\uc9c0 \ub9c8\uc138\uc694 "));
        Assert.That(doc.Root!.Elements("blind").Select(e => $"{e.Attribute("type")?.Value} {e.Attribute("target")?.Value} {e.Attribute("time")?.Value}"),
            Is.EqualTo(new[] { "0 Ann 87400", "3 42 87400" }), "now + 0x15180, by type");

        var back = new BlindList { LocalNow = () => 1000, ServerNow = () => 87399 };
        back.Load(FilePath);
        Assert.That(back.IsBlocked(0, "Ann") && back.IsBlockedId(3, 42), Is.True);
        back.ServerNow = () => 87400;
        Assert.That(back.IsBlocked(0, "Ann"), Is.False, "a day later");

        var na = new BlindList { LocalNow = () => 1000, ServerNow = () => long.MaxValue - 1 };
        na.Load(Path.Combine(dir, "na", BlindList.FileName));
        na.Block(4, "Page");
        Assert.That(na.IsBlocked(4, "Page"), Is.True, "INT64_MAX outside Korea");
        Assert.That(File.Exists(Path.Combine(dir, "na", BlindList.FileName)), Is.True, "the account folder is made");
    }

    [Test]
    public void WithoutAFileBlocksStayInMemory()
    {
        var l = new BlindList { ServerNow = () => 0 };
        Assert.That(l.Block(0, "Ann") && l.IsBlocked(0, "Ann"), Is.True);
        Assert.That(Directory.GetFiles(dir), Is.Empty);
    }
}
