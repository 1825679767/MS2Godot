using Ms2.Formats.Model;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The player's own marks: one file per character, kept by map.</summary>
public class MapPinsTests
{
    sealed class Folder : ICharacterFolder
    {
        public readonly Dictionary<string, string> Files = new();
        public bool Refuses;
        public string Read(string file) => Files.GetValueOrDefault(file);
        public void Write(string file, string text) { if (!Refuses) Files[file] = text; }
    }

    static readonly Vec3 Here = new(100.25, -2000.5, 300);

    [Test]
    public void PinsAreKeptByMapAndCharacter()
    {
        Folder one = new(), two = new();
        var pins = new MapPins(one);
        Assert.That(pins.Add(2000001, " Chest ", Here), Is.Null);
        Assert.That(pins.Add(2000001, "Boss", new Vec3(1, 2, 3)), Is.Null);
        Assert.That(pins.Add(2000023, "Shop", Here), Is.Null);
        // read again as the next start does
        var next = new MapPins(one);
        Assert.That(next.Of(2000001).Select(p => p.Name), Is.EqualTo(new[] { "Chest", "Boss" }));
        Assert.That(next.Of(2000001)[1].At, Is.EqualTo(new Vec3(1, 2, 3)));
        Assert.That(next.Of(2000001)[0].At.Y, Is.EqualTo(Here.Y));
        Assert.That(next.Of(2000023).Single().Name, Is.EqualTo("Shop"));
        Assert.That(next.Of(1), Is.Empty);
        Assert.That(new MapPins(two).Of(2000001), Is.Empty);
        Assert.That(one.Files.Keys, Is.EqualTo(new[] { MapPins.FileName }));
    }

    [Test]
    public void RenamedAndRemovedOneByOne()
    {
        var pins = new MapPins(new Folder());
        var told = new List<int>();
        pins.Changed += told.Add;
        foreach (string n in new[] { "A", "B", "C" }) pins.Add(7, n, Here);
        var b = pins.Of(7)[1];
        Assert.That(pins.Rename(7, b, "Bee"), Is.Null);
        Assert.That(pins.Of(7).Select(p => p.Name), Is.EqualTo(new[] { "A", "Bee", "C" }));
        Assert.That(pins.Rename(7, b, "Again"), Is.EqualTo(MapPins.Gone));
        Assert.That(pins.Rename(7, pins.Of(7)[0], "  "), Is.EqualTo(MapPins.NoName));
        pins.Remove(7, pins.Of(7)[1]);
        pins.Remove(7, b);
        Assert.That(pins.Of(7).Select(p => p.Name), Is.EqualTo(new[] { "A", "C" }));
        Assert.That(told, Is.EqualTo(new[] { 7, 7, 7, 7, 7 }));
    }

    [Test]
    public void AMapTakesTwelve()
    {
        var pins = new MapPins(new Folder());
        for (int i = 0; i < MapPins.MaxPerMap; i++) Assert.That(pins.Add(7, MapPins.FreeName(pins.Of(7)), Here), Is.Null);
        Assert.That(pins.Add(7, "One more", Here), Is.EqualTo(MapPins.Full));
        Assert.That(pins.Add(8, "Elsewhere", Here), Is.Null);
        Assert.That(MapPins.Full, Does.Contain(MapPins.MaxPerMap.ToString()));
        pins.Remove(7, pins.Of(7)[3]);
        Assert.That(MapPins.FreeName(pins.Of(7)), Is.EqualTo("Pin 4"));
    }

    [Test]
    public void SaysWhenItIsNotKept()
    {
        Assert.That(new MapPins(null).Add(7, "A", Here), Is.EqualTo(MapPins.NoPlace));
        Assert.That(new MapPins(null).Of(7), Is.Empty);
        var folder = new Folder { Refuses = true };
        Assert.That(new MapPins(folder).Add(7, "A", Here), Is.EqualTo(MapPins.NotSaved));
        Assert.That(new MapPins(new Folder()).Add(7, "A", new Vec3(double.NaN, 0, 0)), Is.EqualTo(MapPins.NotSaved));
    }

    [TestCase("")]
    [TestCase("no xml")]
    [TestCase("<Other/>")]
    [TestCase("<MapPins><map id=\"7\"><pin/><pin name=\"A\" x=\"1\" y=\"b\" z=\"3\"/></map></MapPins>")]
    public void ABrokenFileIsNoPins(string text)
    {
        var folder = new Folder { Files = { [MapPins.FileName] = text } };
        var pins = new MapPins(folder);
        Assert.That(pins.Of(7), Is.Empty);
        Assert.That(pins.Add(7, "A", Here), Is.Null);
        Assert.That(pins.Of(7).Single().Name, Is.EqualTo("A"));
    }

    [Test]
    public void AFileThatCannotBeReadIsPutAside()
    {
        const string cut = "<MapPins version=\"1\"><map id=\"7\"><pin name=\"Chest\" x=\"1\" y=\"2\" z=\"3\"/><pin na";
        var folder = new Folder { Files = { [MapPins.FileName] = cut } };
        var pins = new MapPins(folder);
        Assert.That(pins.Of(7), Is.Empty);
        Assert.That(folder.Files.Keys, Is.EqualTo(new[] { MapPins.FileName }), "looking writes nothing");
        Assert.That(pins.Add(7, "A", Here), Is.Null);
        Assert.That(pins.Add(7, "B", Here), Is.Null);
        Assert.That(folder.Files[MapPins.UnreadName], Is.EqualTo(cut));
    }

    [Test]
    public void ANewerFileKeepsWhatIsNotKnown()
    {
        var folder = new Folder { Files = { [MapPins.FileName] = "<MapPins version=\"2\"><group id=\"3\"/><map id=\"7\"><pin name=\"A\" x=\"1\" y=\"2\" z=\"3\" color=\"5\"/></map></MapPins>" } };
        var pins = new MapPins(folder);
        Assert.That(pins.Rename(7, pins.Of(7).Single(), "B"), Is.Null);
        Assert.That(pins.Add(7, "C", Here), Is.Null);
        Assert.That(folder.Files[MapPins.FileName], Does.Contain("version=\"2\"").And.Contain("<group id=\"3\" />").And.Contain("color=\"5\""));
        Assert.That(folder.Files.Keys, Is.EqualTo(new[] { MapPins.FileName }));
    }

    [TestCase("  Chest\n ", ExpectedResult = "Chest")]
    [TestCase("<b>Bold</b>", ExpectedResult = "bBold/b")]
    [TestCase("A name that is far too long", ExpectedResult = "A name that is f")]
    [TestCase("123456789012345\U0001F600", ExpectedResult = "123456789012345")]
    [TestCase("\uD800", ExpectedResult = "")]
    [TestCase(null, ExpectedResult = "")]
    public string NamesAreCleaned(string text) => MapPins.CleanName(text);
}
