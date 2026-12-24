using Ms2.Formats.Model;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The window of the player's own pins: where its parts stand, and what its buttons do and ask.</summary>
public class PinsViewTests
{
    internal sealed class Host : IPinsHost
    {
        public readonly List<MapPin> Pins = new();
        public readonly List<string> Did = new();
        public string Why;
        public string Refusal { get; set; }
        public bool HasMouse { get; set; } = true;
        public IReadOnlyList<MapPin> List() => Pins.ToList();
        public string AddHere(string name) { Did.Add("add " + name); if (Why == null) Pins.Add(new MapPin(name, new Vec3(Pins.Count, 0, 0))); return Why; }
        public string Rename(MapPin pin, string name) { Did.Add($"rename {pin.Name} {name}"); if (Why == null) Pins[Pins.IndexOf(pin)] = pin with { Name = name }; return Why; }
        public void Remove(MapPin pin) { Did.Add("remove " + pin.Name); if (Why == null) Pins.Remove(pin); }
    }

    static PhoneKit Kit(double k = 1, double text = 1) =>
        new(new PhoneMetrics(new PhoneScreen(1 << 20, (int)(1440 * k), 96), 1700, text), new PhonePartsTests.Letters());

    static Host With(int count)
    {
        var h = new Host();
        for (int i = 1; i <= count; i++) h.Pins.Add(new MapPin("Pin " + i, new Vec3(i, 0, 0)));
        return h;
    }

    static PinsView Open(Host host, MapPin chosen = null, string refused = null, double k = 1, double text = 1)
    {
        var v = new PinsView(host, chosen, refused);
        v.Lay(Kit(k, text));
        return v;
    }

    static void Tap(PinsView v, string name)
    {
        var p = v.Find(name);
        Assert.That(p, Is.Not.Null, name);
        var hit = v.At(p.Box.X + p.Box.W / 2.0, p.Box.Y + p.Box.H / 2.0);
        Assert.That(hit, Is.SameAs(p), name);
        v.Press(hit);
        if (v.Stale) v.Lay(Kit());
    }

    /// <summary>The list, the rows below it and the note.</summary>
    internal static void RowsStandOneGapApart(SmallWindow v, int gap)
    {
        string[] names = { "list", v.Parts.Any(p => p.Name == "question") ? "question" : "name", v.Parts.First(p => p.Row == "buttons").Name, "note" };
        var rows = names.Select(v.Find).Where(p => p != null).ToList();
        for (int i = 1; i < rows.Count; i++) Assert.That(rows[i].Box.Y - rows[i - 1].Box.Bottom, Is.EqualTo(gap), rows[i].Name);
    }

    [Test]
    public void PartsStandInRowsAndInsideTheFrame([Values(0, 1, 5, 12)] int count, [Values(0.22, 0.25, 0.375, 0.42, 0.45, 0.5, 1)] double k, [Values(1, 1.5)] double text, [Values] bool asks)
    {
        var host = With(count);
        var v = Open(host, count > 0 ? host.Pins[0] : null, null, k, text);
        if (asks && count > 0) { v.Press(v.Find("remove")); v.Lay(Kit(k, text)); Assert.That(v.Asking); }
        var m = Kit(k, text).M;
        int side = m.S(8) + m.Gap;
        Assert.Multiple(() =>
        {
            foreach (var p in v.Parts.Where(p => p.Name != "window"))
            {
                Assert.That(p.Box.X, Is.GreaterThanOrEqualTo(side), p.Name + " left");
                Assert.That(p.Box.Right, Is.LessThanOrEqualTo(v.Box.W - side), p.Name + " right");
                Assert.That(p.Box.Bottom, Is.LessThanOrEqualTo(v.Box.H - side + 3), p.Name + " bottom");
            }
            foreach (var row in v.Parts.Where(p => p.Row is "name" or "buttons").GroupBy(p => p.Row))
            {
                Assert.That(row.Select(p => (p.Box.Y, p.Box.H)).Distinct().Count(), Is.EqualTo(1), row.Key);
                Assert.That(row.Min(p => p.Box.X), Is.EqualTo(side), row.Key);
                Assert.That(row.Max(p => p.Box.Right), Is.EqualTo(v.Box.W - side), row.Key);
            }
            var tappable = v.Parts.Where(p => p.Tap != null).ToList();
            for (int i = 0; i < tappable.Count; i++)
                for (int j = 0; j < i; j++) Assert.That(tappable[i].Box.Meets(tappable[j].Box), Is.False, tappable[i].Name + " " + tappable[j].Name);
            var grid = v.Find("list").Box;
            var cells = v.Parts.Where(p => p.Row == "pins").ToList();
            Assert.That(cells, Has.Count.EqualTo(count));
            foreach (var c in cells)
            {
                Assert.That(grid.Has(c.Box), c.Name);
                Assert.That(c.Box.W, Is.EqualTo(cells[0].Box.W), c.Name);
            }
            if (count < 12) return;
            Assert.That(cells[0].Box.X - grid.X, Is.EqualTo(grid.Right - cells[2].Box.Right));
            Assert.That(cells[1].Box.X - cells[0].Box.Right, Is.EqualTo(cells[2].Box.X - cells[1].Box.Right).Within(1));
            Assert.That(cells[0].Box.Y - grid.Y, Is.EqualTo(grid.Bottom - cells[11].Box.Bottom));
            RowsStandOneGapApart(v, m.Gap);
        });
    }

    [Test]
    public void AllNamesHaveTheSizeOfTheLongest()
    {
        var host = With(3);
        int Size(PinsView v)
        {
            var sizes = v.Parts.Where(p => p.Row == "pins").Select(p => p.LabelSize).Distinct().ToList();
            Assert.That(sizes, Has.Count.EqualTo(1));
            return sizes[0];
        }
        int normal = Size(Open(host, host.Pins[0], text: 1.5));
        host.Pins.Add(new MapPin(new string('W', MapPins.MaxNameLength), new Vec3(9, 0, 0)));
        Assert.That(Size(Open(host, host.Pins[0], text: 1.5)), Is.LessThan(normal));
    }

    [Test]
    public void SetsNamesAndRemoves()
    {
        var h = new Host();
        var v = Open(h);
        Assert.That(v.Parts.Exists(p => p.Name == "empty"));
        Assert.That(v.FieldText, Is.EqualTo("Pin 1"), "a pad can set one without letters");
        Tap(v, "add");
        Assert.That((v.Note, v.Chosen), Is.EqualTo((PinsView.Added, h.Pins[0])));
        // the chosen one's name is no name for the next
        Tap(v, "add");
        Tap(v, "pin 0");
        Assert.That(v.FieldText, Is.EqualTo("Pin 1"));
        v.FieldText = "Chest";
        Tap(v, "rename");
        Assert.That((v.Note, v.Chosen.Name), Is.EqualTo((PinsView.Renamed, "Chest")));
        v.FieldText = "Chest 2";
        v.FieldEntered();
        v.Lay(Kit());
        Tap(v, "remove");
        Assert.That(h.Did, Has.Count.EqualTo(4), "removed without asking");
        Tap(v, "no");
        Tap(v, "remove");
        Tap(v, "yes");
        Assert.That((v.Note, v.Chosen), Is.EqualTo((PinsView.Removed, (MapPin)null)));
        Assert.That(h.Did, Is.EqualTo(new[] { "add Pin 1", "add Pin 2", "rename Pin 1 Chest", "rename Chest Chest 2", "remove Chest 2" }));
    }

    [Test]
    public void SaysWhyNot()
    {
        var h = With(2);
        var v = Open(h);
        Tap(v, "rename");
        Assert.That(v.Note, Is.EqualTo(PinsView.NoChoice));
        Tap(v, "remove");
        Assert.That((v.Note, v.Asking), Is.EqualTo((PinsView.NoChoice, false)));
        h.Why = MapPins.Full;
        Tap(v, "add");
        Assert.That((v.Note, h.Pins.Count), Is.EqualTo((MapPins.Full, 2)));
        h.Why = null;
        h.Refusal = "No minimap.";
        v.Lay(Kit());
        Tap(v, "add");
        Assert.That((v.Note, h.Pins.Count), Is.EqualTo(("No minimap.", 2)));
        Assert.That(Open(With(12), null, MapPins.Full).Note, Is.EqualTo(MapPins.Full), "the window a refused click opens");
    }

    [Test]
    public void APinThatWentMeanwhileIsNotChosen()
    {
        var h = With(2);
        Assert.That(Open(h, new MapPin("Other", default)).Chosen, Is.Null);
        var v = Open(h, h.Pins[1]);
        Assert.That((v.Chosen, v.FieldText), Is.EqualTo((h.Pins[1], "Pin 2")));
        h.Pins.RemoveAt(1);
        h.Why = MapPins.Gone;
        Tap(v, "rename");
        Assert.That((v.Note, v.Chosen), Is.EqualTo((MapPins.Gone, (MapPin)null)));
    }

    [Test]
    public void TheHintFitsWhatThePlayerHolds()
    {
        static string Hint(Host h) => Open(h).Find("note").Texts[0].Text;
        Assert.That(Hint(With(1)), Is.EqualTo(PinsView.HintMouse));
        // without a mouse: how a pin is set, while there is none to choose or one is chosen
        const string place = "\"Pin my place\" sets a pin where you stand.";
        Assert.That(Hint(new Host { HasMouse = false }), Is.EqualTo(place));
        var some = With(2);
        some.HasMouse = false;
        Assert.That(Hint(some), Is.EqualTo(PinsView.HintTouch));
        Assert.That(Open(some, some.Pins[0]).Find("note").Texts[0].Text, Is.EqualTo(place));
    }
}
