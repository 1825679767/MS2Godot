using Ms2.Formats.Options;
using Ms2.Ui.Phone;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The window of the settings profiles: where its parts stand, and what its buttons do and ask.</summary>
public class ProfilesViewTests
{
    internal sealed class Host : IProfilesHost
    {
        public readonly List<SettingsProfile> Saved = new();
        public readonly List<string> Did = new();
        public bool HasKeys { get; set; } = true;
        public bool Display;
        public string Waits;
        public Exception Fails;

        public List<SettingsProfile> List() => Saved.ToList();
        public string Refusal(string name) => name.Length == 0 ? SettingsProfiles.NoName : Saved.Count >= SettingsProfiles.MaxProfiles && !Saved.Exists(p => p.Name == name) ? SettingsProfiles.Full : null;
        public void Save(string name, bool keys)
        {
            if (Fails != null) throw Fails;
            Did.Add($"save {name} {keys}");
            Saved.RemoveAll(p => p.Name == name);
            Saved.Add(new SettingsProfile(name, keys, name + ".zip"));
        }
        public (string, bool) Load(SettingsProfile p) { Did.Add("load " + p.Name); return (Waits, Display); }
        public void Remove(string name) { Did.Add("remove " + name); Saved.RemoveAll(p => p.Name == name); }
        public void EndDisplay(bool keep) => Did.Add("display " + keep);
    }

    static PhoneKit Kit(double k = 1, double text = 1) =>
        new(new PhoneMetrics(new PhoneScreen(1 << 20, (int)(1440 * k), 96), 1700, text), new PhonePartsTests.Letters());

    static ProfilesView Open(Host host, double k = 1, double text = 1)
    {
        var v = new ProfilesView(host);
        v.Lay(Kit(k, text));
        return v;
    }

    static void Tap(ProfilesView v, string name)
    {
        var p = v.Find(name);
        Assert.That(p, Is.Not.Null, name);
        var hit = v.At(p.Box.X + p.Box.W / 2.0, p.Box.Y + p.Box.H / 2.0);
        Assert.That(hit, Is.SameAs(p), name);
        v.Press(hit);
        if (v.Stale) v.Lay(Kit());
    }

    internal static Host With(int count)
    {
        var h = new Host();
        for (int i = 0; i < count; i++) h.Saved.Add(new SettingsProfile("Set " + i, i % 2 == 0, i + ".zip"));
        return h;
    }

    [Test]
    public void PartsStandInRowsAndInsideTheFrame([Values(0, 1, 5, 8)] int count, [Values(0.22, 0.25, 0.375, 0.42, 0.45, 0.5, 1)] double k, [Values(1, 1.5)] double text, [Values] bool asks)
    {
        var v = Open(With(count), k, text);
        if (asks && count > 0) { v.Press(v.Find("profile 0")); v.Lay(Kit(k, text)); v.Press(v.Find("remove")); v.Lay(Kit(k, text)); }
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
            // side by side parts have one top and height, and every row starts and ends at the same edges
            foreach (var row in v.Parts.Where(p => p.Row is "name" or "buttons").GroupBy(p => p.Row))
            {
                Assert.That(row.Select(p => (p.Box.Y, p.Box.H)).Distinct().Count(), Is.EqualTo(1), row.Key);
                Assert.That(row.Min(p => p.Box.X), Is.EqualTo(side), row.Key);
                Assert.That(row.Max(p => p.Box.Right), Is.EqualTo(v.Box.W - side), row.Key);
            }
            var tappable = v.Parts.Where(p => p.Tap != null).ToList();
            for (int i = 0; i < tappable.Count; i++)
                for (int j = 0; j < i; j++) Assert.That(tappable[i].Box.Meets(tappable[j].Box), Is.False, tappable[i].Name + " " + tappable[j].Name);
            Assert.That(v.Parts.Count(p => p.Row == "profiles"), Is.EqualTo(count));
            var grid = v.Find("list").Box;
            var cells = v.Parts.Where(p => p.Row == "profiles").ToList();
            foreach (var c in cells)
            {
                Assert.That(grid.Has(c.Box), c.Name);
                Assert.That(c.Box.W, Is.EqualTo(cells[0].Box.W), c.Name);
            }
            if (count == 8)
            {
                Assert.That(cells[0].Box.X - grid.X, Is.EqualTo(grid.Right - cells[1].Box.Right));
                Assert.That(cells[0].Box.Y - grid.Y, Is.EqualTo(grid.Bottom - cells[7].Box.Bottom));
                PinsViewTests.RowsStandOneGapApart(v, m.Gap);
            }
        });
    }

    [Test]
    public void SavesUnderTheNameWithKeysOnlyWhenTicked()
    {
        var h = new Host();
        var v = Open(h);
        Assert.That(v.FieldText, Is.EqualTo("Profile 1"), "a pad can save without letters");
        Tap(v, "save");
        v.FieldText = "Raid";
        Tap(v, "keys");
        Tap(v, "save");
        Assert.That(h.Did, Is.EqualTo(new[] { "save Profile 1 False", "save Raid True" }));
        Assert.That(v.Note, Is.EqualTo("Saved."));
    }

    [Test]
    public void KeysCannotBeTickedWithoutACharacter()
    {
        var h = new Host { HasKeys = false };
        var v = Open(h);
        Tap(v, "keys");
        Assert.That(v.Note, Is.EqualTo(ProfilesView.NoKeys));
        v.FieldEntered();
        Assert.That(h.Did, Is.EqualTo(new[] { "save Profile 1 False" }));
    }

    [Test]
    public void AsksBeforeItWritesOverOne()
    {
        var h = With(1);
        var v = Open(h);
        v.FieldText = "set 0";
        Tap(v, "save");
        Assert.That((v.Asking, h.Did.Count, v.Field.Empty), Is.EqualTo((true, 0, true)));
        Tap(v, "no");
        Assert.That((v.Asking, h.Did.Count), Is.EqualTo((false, 0)));
        Tap(v, "save");
        Tap(v, "yes");
        Assert.That(h.Did, Is.EqualTo(new[] { "save set 0 False" }));
    }

    [Test]
    public void RemovesTheChosenOneAfterAQuestion()
    {
        var h = With(2);
        var v = Open(h);
        Tap(v, "remove");
        Assert.That((v.Note, v.Asking), Is.EqualTo((ProfilesView.NoChoice, false)));
        Tap(v, "profile 1");
        Tap(v, "remove");
        v.Back();
        Assert.That(h.Did, Is.Empty, "Esc is a no");
        v.Lay(Kit());
        Tap(v, "remove");
        Tap(v, "yes");
        Assert.That(h.Did, Is.EqualTo(new[] { "remove Set 1" }));
        Assert.That(v.Find("load").Off, "nothing is chosen any more");
    }

    [Test]
    public void ALoadThatChangesTheDisplayAsksToKeepIt([Values("yes", "no", "time", "closing", "esc")] string how)
    {
        var h = With(1);
        (h.Display, h.Waits) = (true, "Some settings apply\nafter a restart.");
        var v = Open(h);
        Tap(v, "profile 0");
        Tap(v, "load");
        Assert.That((v.Asking, v.Ticks), Is.EqualTo((true, true)));
        Assert.That(v.Find("question").Label, Does.Contain("Back in 15 s."));
        v.Tick(1.5);
        v.Lay(Kit());
        Assert.That(v.Find("question").Label, Does.Contain("Back in 14 s."));
        switch (how)
        {
            case "time": v.Tick(14); break;
            case "closing": v.Leaving(); break;
            case "esc": v.Back(); break;
            default: Tap(v, how); break;
        }
        Assert.That(h.Did, Is.EqualTo(new[] { "load Set 0", "display " + (how == "yes") }));
        Assert.That((v.Asking, v.Ticks), Is.EqualTo((false, false)));
        Assert.That(v.Note, Is.EqualTo("Loaded. Some settings apply after a restart." + (how == "yes" ? "" : " " + ProfilesView.PutBack)));
        v.Tick(30);
        Assert.That(h.Did.Count, Is.EqualTo(2), "the time that ran out does nothing later");
    }

    [Test]
    public void AFailedSaveSaysWhy()
    {
        var h = new Host { Fails = new IOException("the disk is full") };
        var v = Open(h);
        Tap(v, "save");
        Assert.That(v.Note, Is.EqualTo("Not saved: the disk is full"));
    }

    [Test]
    public void KeysReachEveryPart([Values(0, 3, 8)] int count)
    {
        var v = Open(With(count));
        v.MoveFocus(0, 1);
        var seen = new HashSet<string> { v.Focus.Name };
        var open = new Queue<string>(seen);
        while (open.Count > 0)
        {
            string from = open.Dequeue();
            foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                Stand(v, from);
                v.MoveFocus(dx, dy);
                if (seen.Add(v.Focus.Name)) open.Enqueue(v.Focus.Name);
            }
        }
        Assert.That(seen, Is.EquivalentTo(v.Parts.Where(p => p.Tap != null).Select(p => p.Name)));
    }

    static void Stand(SmallWindow v, string name)
    {
        typeof(SmallWindow).GetProperty(nameof(SmallWindow.Focus))!.SetValue(v, v.Find(name));
    }
}
