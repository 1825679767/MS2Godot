using Ms2.Ui.Phone;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The menu of a player for fingers: the size and the place of its lines, and what a tap does.</summary>
public class PhoneMenuWindowTests
{
    static readonly PhoneScreen Small = new(1280, 720, 267);
    static readonly PhoneScreen[] Screens = { PhonePartsTests.Phone, new(3120, 1440, 512, Right: 145), Small, new(1280, 720, 267, Left: 60, Bottom: 20) };

    sealed class Menu
    {
        public readonly PhoneMenuWindow W;
        public readonly List<int> Picked = new();
        public readonly List<bool> OpenAtPick = new();
        public double Now;

        public Menu(PhoneScreen s, double text = 1)
        {
            W = new PhoneMenuWindow(new PhoneKit(new PhoneMetrics(s, PhoneMenuWindow.LayoutWidth, text), new PhonePartsTests.Letters())) { Clock = () => Now, Click = () => { } };
            W.Picked = id => { Picked.Add(id); OpenAtPick.Add(W.Open); };
        }

        public void Show(int count, double x, double y, Func<int, bool> danger = null, int off = -1)
        {
            W.Show("FixtureArcher", Enumerable.Range(0, count).Select(i => new PhoneMenuLine(i, "Line of words " + i, danger?.Invoke(i) == true, i == off)), x, y);
            W.Settle();
        }
        public PhoneRect Line(int i) => W.Popup.Find(PhoneMenuWindow.PartOf(i)).Box;
        public void Tap(double x, double y, double after = 1) { Now += after; W.MouseDown(x, y); W.MouseUp(x, y, false); }
        public void Tap(PhoneRect b, double after = 1) => Tap(b.X + b.W / 2.0, b.Y + b.H / 2.0, after);
    }

    [Test]
    public void EveryLineIsSevenMillimetresHighAndInsideTheSafeScreen()
    {
        foreach (var s in Screens)
            foreach (double text in new[] { 1.0, 1.5, 2.0 })
                for (int n = 1; n <= 21; n++)
                    foreach (var (x, y) in new[] { (s.Left + 5.0, 5.0), (s.Width - 5.0, s.Height - 5.0), (s.Width / 2.0, s.Height / 2.0), (s.Left + 200.0, s.Height / 3.0) })
                    {
                        var m = new Menu(s, text);
                        m.Show(n, x, y);
                        string at = $"{s.Width}x{s.Height} text {text} lines {n} from {x},{y}";
                        var box = m.W.Popup.Box;
                        var lines = Enumerable.Range(0, n).Select(m.Line).ToList();
                        Assert.That(box.X >= m.W.M.SafeLeft && box.Right <= m.W.M.SafeRight && box.Y >= m.W.M.SafeTop && box.Bottom <= m.W.M.SafeBottom, Is.True, $"{at}: {box}");
                        Assert.That(lines.Min(l => l.H) * 25.4 / s.Dpi, Is.GreaterThanOrEqualTo(7), at);
                        Assert.That(lines.All(l => l.X > box.X && l.Right < box.Right && l.Y > box.Y && l.Bottom < box.Bottom), Is.True, at + ": a line leaves the panel");
                        for (int i = 0; i < n; i++)
                            for (int j = i + 1; j < n; j++)
                                Assert.That(lines[i].X < lines[j].Right && lines[j].X < lines[i].Right && lines[i].Y < lines[j].Bottom && lines[j].Y < lines[i].Bottom, Is.False, $"{at}: {i} on {j}");
                    }
    }

    /// <summary>The menus there are, by the places of their dangerous lines: the own slot, a member and a friend, a stranger, and the
    /// longest one, of a member who is a friend and stands in the own home.</summary>
    static readonly (int Lines, int[] Danger, double Mm)[] Menus =
    {
        (3, new[] { 1 }, 3.5), (13, new[] { 5, 6, 7, 8, 9 }, 3.5), (12, new[] { 7, 9 }, 3.5), (16, new[] { 10, 11, 13, 14 }, 3.5), (19, new[] { 7, 8, 9, 10, 13, 14, 16, 17 }, 3.5),
    };

    [Test]
    public void ADangerousLineIsNeverUnderTheFingerThatOpenedTheMenu()
    {
        Assert.Multiple(() =>
        {
            foreach (var s in Screens)
                foreach (var (n, danger, mm) in Menus)
                {
                    var (least, where) = (double.MaxValue, "");
                    for (double x = s.Left; x <= s.Width; x += s.Width / 26.0)
                        for (double y = 0; y <= s.Height; y += s.Height / 14.0)
                        {
                            var m = new Menu(s);
                            m.Show(n, x, y, i => danger.Contains(i));
                            foreach (int i in danger)
                            {
                                var b = m.Line(i);
                                double dx = Math.Max(0, Math.Max(b.X - x, x - b.Right)), dy = Math.Max(0, Math.Max(b.Y - y, y - b.Bottom)), d = Math.Sqrt(dx * dx + dy * dy) * 25.4 / s.Dpi;
                                if (d < least) (least, where) = (d, $"from {x:0},{y:0}: line {i} at {b}");
                            }
                        }
                    TestContext.WriteLine($"{s.Width}x{s.Height}, {n} lines: {least:0.0} mm, {where}");
                    Assert.That(least, Is.GreaterThan(mm), $"{s.Width}x{s.Height}, {n} lines {where}");
                }
        });
    }

    [Test]
    public void ATapOnALineClosesTheMenuAndPicksItOnce()
    {
        var m = new Menu(PhonePartsTests.Phone);
        for (int i = 0; i < 12; i++)
        {
            m.Now += 5;
            m.Show(12, 400, 300);
            var at = m.Line(i);
            m.Tap(at);
            m.Tap(at, 0.1);
            m.Tap(at, 0.1);
            Assert.That(m.Picked, Is.EqualTo(new[] { i }));
            Assert.That(m.OpenAtPick, Is.EqualTo(new[] { false }), "the menu is gone before the line acts");
            Assert.That(m.W.Open, Is.False);
            m.Picked.Clear(); m.OpenAtPick.Clear();
        }
    }

    [Test]
    public void ATapBesideTheMenuOnlyClosesItAndTheScreenIsTheGamesAgain()
    {
        var m = new Menu(PhonePartsTests.Phone);
        Assert.That(m.W.Touched, Is.EqualTo(default(PhoneRect)), "a closed menu takes no tap");
        m.Show(6, 400, 300);
        Assert.That(m.W.Touched, Is.EqualTo(new PhoneRect(0, 0, 3120, 1440)));
        m.Tap(3000, 1300);
        Assert.That((m.W.Open, m.Picked.Count, m.W.Touched), Is.EqualTo((false, 0, default(PhoneRect))));
    }

    [Test]
    public void TheSecondTapOfADoubleTapDoesNotTouchTheMenu()
    {
        // 21 lines leave no room beside a finger in the middle of the small screen: the menu covers it
        var m = new Menu(Small);
        m.Now = 10;
        m.Show(21, 640, 360);
        m.Tap(640, 360, 0.15);
        Assert.That((m.W.Open, m.Picked.Count), Is.EqualTo((true, 0)));
    }

    [Test]
    public void ASwitchedOffLineLooksOffAndDoesNothing()
    {
        var m = new Menu(PhonePartsTests.Phone);
        m.Show(5, 400, 300, off: 2);
        Assert.That(m.W.Popup.Find(PhoneMenuWindow.PartOf(2)).Look, Is.EqualTo(PhoneLook.Off));
        Assert.That(m.W.Popup.Find(PhoneMenuWindow.PartOf(1)).Look, Is.EqualTo(PhoneLook.Grey));
        m.Tap(m.Line(2));
        Assert.That((m.W.Open, m.Picked.Count, m.W.Note.Hidden), Is.EqualTo((true, 0, true)));
        m.Tap(m.Line(1));
        Assert.That(m.Picked, Is.EqualTo(new[] { 1 }));
    }
}
