using Ms2.Ui.Launch;
using Ms2.Ui.Phone;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The notes after an update: the file they come from, which of them a start shows, and their window.</summary>
public class WhatsNewTests
{
    static readonly WhatsNew.Version[] Three = new[] { "2026-03-02.2", "2026-03-02", "2026-02-11" }
        .Select(id => new WhatsNew.Version(id, new[] { new WhatsNew.Note("Note of " + id, "K") })).ToArray();

    static string[] Due(string seen, bool had = true) => WhatsNew.Due(Three, had, seen).Select(v => v.Id).ToArray();

    [Test]
    public void AStartShowsTheVersionsSinceTheLastOne()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Due("2026-02-11"), Is.EqualTo(new[] { "2026-03-02.2", "2026-03-02" }));
            Assert.That(Due("2026-03-02"), Is.EqualTo(new[] { "2026-03-02.2" }), "the second of a day");
            Assert.That(Due("2026-02-28"), Is.EqualTo(new[] { "2026-03-02.2", "2026-03-02" }), "a version whose notes are gone");
            Assert.That(Due("2026-03-02.2"), Is.Empty, "the same build again");
            Assert.That(Due("2027-01-01"), Is.Empty, "an older build again");
        });
    }

    [Test]
    public void ANewInstallShowsNothingAndOneFromBeforeTheWindowTheNewestOnly()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Due("", had: false), Is.Empty);
            Assert.That(Due(""), Is.EqualTo(new[] { "2026-03-02.2" }));
            Assert.That(Due(null), Is.EqualTo(new[] { "2026-03-02.2" }));
            Assert.That(WhatsNew.Due(Array.Empty<WhatsNew.Version>(), true, ""), Is.Empty);
        });
    }

    [Test]
    public void OnlyAPlayersOwnStartOpensIt()
    {
        Assert.Multiple(() =>
        {
            Assert.That(WhatsNew.MayOpen(LaunchRoute.FlowScene, false, false), Is.True);
            Assert.That(WhatsNew.MayOpen(LaunchRoute.FlowScene, true, false), Is.False, "no display");
            Assert.That(WhatsNew.MayOpen(LaunchRoute.FlowScene, false, true), Is.False, "a scripted run");
            Assert.That(WhatsNew.MayOpen("res://tests/other.tscn", false, false), Is.False, "a test scene");
            Assert.That(WhatsNew.MayOpen(null, false, false), Is.False);
        });
    }

    [TestCase(LaunchMode.Launcher, WhatsNew.Place.LauncherPage)]
    [TestCase(LaunchMode.Live, WhatsNew.Place.CharacterSelect)]
    [TestCase(LaunchMode.Offline, WhatsNew.Place.CharacterSelect)]
    public void ItNeverOpensOverTheLogin(LaunchMode mode, WhatsNew.Place place)
    {
        Assert.Multiple(() =>
        {
            Assert.That(WhatsNew.OpensAt(LaunchRoute.FlowScene, false, false, mode), Is.EqualTo(place));
            Assert.That(WhatsNew.OpensAt(LaunchRoute.FlowScene, true, false, mode), Is.EqualTo(WhatsNew.Place.None));
            Assert.That(WhatsNew.OpensAt(LaunchRoute.FlowScene, false, true, mode), Is.EqualTo(WhatsNew.Place.None));
        });
    }

    [Test]
    public void TheBuildsNotesAreWholeAndNewestFirst()
    {
        var all = WhatsNew.All;
        Assert.That(all, Is.Not.Empty);
        Assert.That(all.Select(v => v.Id), Is.Ordered.Descending.Using((IComparer<string>)StringComparer.Ordinal));
        Assert.That(all.Select(v => v.Id), Is.Unique);
        Assert.That(WhatsNew.Newest, Is.EqualTo(all[0].Id));
        Assert.Multiple(() =>
        {
            foreach (var v in all)
            {
                Assert.That(v.Notes, Is.Not.Empty, v.Id);
                foreach (var n in v.Notes)
                {
                    Assert.That(n.English, Does.Match("^[ -~]{10,160}$").And.EndsWith("."), v.Id);
                    Assert.That(n.Korean.Any(c => c is >= '\uAC00' and <= '\uD7A3'), Is.True, "no Korean: " + n.English);
                    Assert.That(n.Korean, Does.EndWith(".").And.Not.Contain("\\"), n.English);
                }
            }
        });
        Assert.That(WhatsNew.Text().All(c => c is '\n' or >= ' ' and <= '~'), Is.True, "the file is plain ASCII");
    }

    [Test]
    public void TheFileIsRead()
    {
        var v = WhatsNew.Parse("# how\n\n[2026-03-02.2]\nen: One, two.\nko: \\uAC00 1.\n\n[2026-03-02]\r\nen: Three.\r\nko: \\uB098.\r\n");
        Assert.That(v.Select(x => x.Id), Is.EqualTo(new[] { "2026-03-02.2", "2026-03-02" }));
        Assert.That(v[0].Date, Is.EqualTo("2026-03-02"));
        Assert.That(v[0].Notes, Is.EqualTo(new[] { new WhatsNew.Note("One, two.", "\uAC00 1.") }));
        Assert.That(v[1].Notes, Is.EqualTo(new[] { new WhatsNew.Note("Three.", "\uB098.") }));
    }

    [TestCase("en: One.\nko: 1.", TestName = "A note before any version")]
    [TestCase("[2026-13-02]\n", TestName = "No such month")]
    [TestCase("[2026-03-02.1]\n", TestName = "The first of a day has no number")]
    [TestCase("[2026-03-02]\nen: One.\nen: Two.", TestName = "No Korean line")]
    [TestCase("[2026-03-02]\nen: One.\n", TestName = "No Korean line at the end")]
    [TestCase("[2026-03-02]\nko: 1.", TestName = "No English line")]
    [TestCase("[2026-03-02]\nen: One.\nko: \\uAC0", TestName = "Half a letter")]
    [TestCase("[2026-03-02]\nOne.", TestName = "Neither")]
    public void ASlipInTheFileThrows(string text) => Assert.Throws<FormatException>(() => WhatsNew.Parse(text));

    // ---- the window

    static PhoneKit Kit(double k = 1, double text = 1) =>
        new(new PhoneMetrics(new PhoneScreen(1 << 20, (int)(1440 * k), 96), 1700, text), new PhonePartsTests.Letters());

    static NewsView Open(double k = 1, double text = 1, bool korean = false, IReadOnlyList<WhatsNew.Version> versions = null)
    {
        var v = new NewsView(versions ?? WhatsNew.All, korean);
        v.Lay(Kit(k, text));
        return v;
    }

    [Test]
    public void EveryNoteStandsInsideTheListUnderItsDate([Values(0.25, 0.5, 1)] double k, [Values(1, 1.5)] double text, [Values] bool korean)
    {
        var v = Open(k, text, korean);
        var parts = v.List.Parts;
        Assert.Multiple(() =>
        {
            Assert.That(parts.Count(p => p.Name.StartsWith("version ")), Is.EqualTo(WhatsNew.All.Count));
            Assert.That(parts.Count(p => p.Name.StartsWith("mark ")), Is.EqualTo(WhatsNew.All.Sum(x => x.Notes.Count)));
            int last = 0;
            foreach (var p in parts.Where(p => !p.Name.StartsWith("mark ")))
            {
                Assert.That(p.Box.X, Is.GreaterThanOrEqualTo(0), p.Name);
                Assert.That(p.Box.Right, Is.LessThanOrEqualTo(v.List.View.W), p.Name);
                Assert.That(p.Box.Y, Is.GreaterThanOrEqualTo(last), p.Name);
                last = p.Box.Bottom;
            }
            Assert.That(last, Is.LessThanOrEqualTo(v.List.Content));
            Assert.That(v.List.Bar.Empty, Is.EqualTo(v.List.Content <= v.List.View.H));
        });
    }

    [Test]
    public void AllWordsOfANoteAreShown()
    {
        var v = Open();
        var words = v.List.Parts.Where(p => p.Name.StartsWith("note ")).Select(p => p.Texts.Single().Text.Trim());
        Assert.That(string.Join(" ", words), Is.EqualTo(string.Join(" ", WhatsNew.All.SelectMany(x => x.Notes).Select(n => n.English))));
    }

    [Test]
    public void OkStandsInTheMiddleAndClosesAsEnterDoes()
    {
        var v = Open();
        var ok = v.Find("ok");
        Assert.That(2 * ok.Box.X + ok.Box.W, Is.EqualTo(v.Find("window").Box.W).Within(1));
        Assert.That(v.Default, Is.SameAs(ok));
        int closed = 0;
        v.Closed = () => closed++;
        v.Press(v.Default);
        Assert.That(closed, Is.EqualTo(1));
    }
}
