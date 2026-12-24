using System.Runtime.CompilerServices;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The own buff bar drawn by the engine (<see cref="BuffStrip"/>) beside the movie's: two bars get the same buffs at the same
/// times, and every icon's values, its tooltip and what takes the mouse have to be the same.
/// </summary>
public partial class BuffBarGuardTests
{
    /// <summary>The movie's bar and the native one, driven together.</summary>
    sealed class Pair
    {
        public readonly Bar Movie = new(), Native = new();
        public readonly List<(string Call, string What)> MovieTips = new(), NativeTips = new();
        public BuffStrip Strip => Native.C.BuffStrip;

        public Pair()
        {
            Native.C.NativeBuffs = true;
            Record(Movie, MovieTips);
            Record(Native, NativeTips);
        }

        static void Record(Bar b, List<(string, string)> to)
        {
            var next = b.P.External;
            b.P.External = (ev, a) =>
            {
                if (Rt.ToString(ev) == "Tooltip")
                    to.Add((Rt.ToString(a[0]), string.Join(" | ", a.Skip(2).Select(Show))));
                return next(ev, a);
            };
        }

        internal static string Show(object o) => o is AsObject a
            ? string.Join(",", new[] { "x", "y", "width", "height", "tooltip", "text", "onDelay", "offDelay", "tooltipAlign", "maxWidth" }
                .Select(k => k + "=" + Rt.ToString(a.GetDynamic(k))))
            : Rt.ToString(o);

        public void Do(Action<Bar> what) { what(Movie); what(Native); }

        public void Mouse(double x, double y)
        {
            Do(b => { var (gx, gy) = ((AsDisplayObject)b.H.Child("m_effectManager")).LocalToGlobal(x, y); b.P.MouseMove(gx, gy); b.Run(1); });
        }

        static AsBitmap Bitmap(AsDisplayObject o)
        {
            if (o is AsBitmap b) return b;
            if (o is AsContainer c)
                foreach (var k in c.Children)
                    if (Bitmap(k) is { } found) return found;
            return null;
        }

        /// <param name="appear">How far the movie's icon may be on in its appearing: its clip plays by itself until an update finds
        /// it on another frame than the one it wants.</param>
        /// <param name="shown">Only the shown icons, by their place: a switch of the sides makes the icons again in the list's order,
        /// which nobody sees (no two of them overlap), and starts the 100 ms steps of the time left anew.</param>
        public void Same(string when, int appear = 0, bool shown = false)
        {
            Same(when + ", buffs", Movie.Buffs, Strip.Buffs, appear, shown);
            Same(when + ", debuffs", Movie.Debuffs, Strip.Debuffs, appear, shown);
            Assert.That(Native.Buffs.Children, Is.Empty, "the movie makes no icon of its own beside the strip");
            Assert.That(Native.Debuffs.Children, Is.Empty);
        }

        void Same(string when, AsContainer movie, BuffIconRow row, int appear, bool shown)
        {
            var clips = movie.Children.ToList();
            var icons = Enumerable.Range(0, row.Count).Select(i => row[i]).Where(i => i != null).OrderBy(i => i.Order).ToList();
            Assert.That(icons, Has.Count.EqualTo(movie.Children.Count), when);
            Assert.That((row.X, row.Y), Is.EqualTo((movie.x, movie.y)), when);
            if (shown)
            {
                icons = icons.Where(i => i.Visible).OrderBy(i => i.Y).ThenBy(i => i.X).ToList();
                clips = clips.Where(c => c.visible).OrderBy(c => c.y).ThenBy(c => c.x).ToList();
                Assert.That(icons, Has.Count.EqualTo(clips.Count), when + ", shown");
            }
            for (int i = 0; i < icons.Count; i++)
            {
                var (m, n) = (clips[i], icons[i]);
                string at = $"{when}, icon {i}";
                Assert.That(n.Visible, Is.EqualTo(m.visible), at + " visible");
                Assert.That(n.Alpha, Is.EqualTo(m.alpha).Within(0.01), at + " alpha");
                Assert.That(n.Frame, Is.EqualTo((int)Movie.Frame(m)).Within(n.Frame < BuffIcon.RingFirst ? appear : 0), at + " frame");
                if (!shown) Assert.That(n.Text, Is.EqualTo(Movie.Text(m, "m_textField")), at + " time left");
                Assert.That(n.Count, Is.EqualTo(Movie.Text(m, "m_textCountField")), at + " count");
                Assert.That(n.Border.ToString().ToLowerInvariant(), Is.EqualTo(Rt.ToString(Movie.H.Get(Movie.H.Get(m, "m_buffBorder"), "currentLabel"))), at + " border");
                if (n.Picture == null) Assert.That((n.Visible, Bitmap(m)?.bitmapData), Is.EqualTo((false, (AsBitmapData)null)), at + " no picture yet");
                else Assert.That(Bitmap(m)?.bitmapData?.Source, Does.EndWith(n.Picture.Split('/', '\\')[^1]).IgnoreCase, at + " picture");
                if (m.visible) Assert.That((n.X, n.Y), Is.EqualTo(((int)m.x, (int)m.y)), at + " place");
            }
        }
    }

    static AdditionalLevelData NoRing() =>
        Levels().First(l => l.ShowIcon(true) && l.IsBuff && l.DurationTick > 0 && l.IsHideBuffIcon);

    /// <summary>A row in another place and shape: the icons run from the first corner to the left and up, larger, the mouse finds them
    /// there and nowhere else, the "+N" takes the last place, and without the place all is as in the movie again.</summary>
    [Test]
    [GameData]
    public void ARowOfNativeIconsTakesAnotherPlaceAndShape()
    {
        var p = new Pair();
        var buff = Ring();
        p.Do(b => { for (int k = 1; k <= 5; k++) b.Add(k, buff, 1000, 61000); b.Run(3); });
        var e = p.Native.C.Effects;
        BuffIcon[] Shown() => Enumerable.Range(0, p.Strip.Buffs.Count).Select(i => p.Strip.Buffs[i]).Where(i => i is { Visible: true }).OrderByDescending(i => i.Y).ThenByDescending(i => i.X).ToArray();
        e.PlaceStrip(debuffs: false, new BuffRowPlace(-100, 20, 1.5, 0, 3, 2, Leftward: true));
        p.Do(b => b.Run(1));
        Assert.That(Shown().Select(i => (i.X, i.Y)), Is.EqualTo(new[] { (0, 0), (-42, 0), (-84, 0), (0, -42), (-42, -42) }));
        Assert.That(p.Strip.PlaceOf(Shown()[1]), Is.EqualTo(new RectD(-163, 20, 60, 60)));
        Assert.That(p.Strip.At(-162, 21), Is.SameAs(Shown()[1]));
        Assert.That(p.Strip.At(-101.5, 21), Is.Null, "between two icons");
        Assert.That(e.BuffOverflow, Is.Zero);

        e.PlaceStrip(debuffs: false, new BuffRowPlace(-100, 20, 1.5, 0, 2, 2, Leftward: true));
        p.Do(b => b.Run(1));
        Assert.That((Shown().Length, e.BuffOverflow), Is.EqualTo((3, 2)), "one place is the count's");
        var badge = (AsDisplayObject)e.BuffOverflowBadge.Parent;
        Assert.That((badge.x, badge.y, badge.Parent.x, badge.Parent.scaleX), Is.EqualTo((-40.0, -33.0, -100.0, 1.5)));

        e.PlaceStrip(debuffs: false, null);
        p.Do(b => b.Run(1));
        p.Same("back in the movie's place");
    }

    [Test]
    [GameData]
    public void NativeIconsHoldWhatTheMoviesIconsHold()
    {
        var p = new Pair();
        var (buff, debuff, still) = (Ring(), Ring(debuff: true), NoRing());
        p.Do(b =>
        {
            b.Add(1, buff, 1000, 11000);
            b.Add(2, debuff, 1000, 3500);
            b.Add(3, debuff, 1000, 91000, caster: 2);
            b.Add(4, still, 1000, 61000);
            b.Add(5, buff, 1000, 1000);          // no span: no ring
        });
        p.Do(b => b.Run(2));
        p.Same("appearing");
        for (int i = 0; i < 40; i++)
        {
            p.Do(b => { b.Server += 66; b.Run(2); });
            p.Same($"step {i}");
        }
        p.Do(b => b.Modify(1, buff, 4000, 200000, 7, 1));
        p.Do(b => b.Run(2));
        p.Same("changed");
        p.Do(b => { b.Remove(1); b.Remove(3); b.Run(1); b.Add(6, buff, b.Server, b.Server + 4000); b.Add(1, debuff, b.Server, b.Server + 9000); b.Run(2); });
        p.Same("removed and added");
        p.Do(b => { b.C.SetExpiringPulse(true); b.Server += 2000; b.Run(3); });
        p.Same("pulse");
        p.Do(b => { b.C.SetGamePadMode(true); b.Run(1); });
        p.Same("pad");
        p.Do(b => { for (int k = 20; k < 45; k++) b.Add(k, buff, b.Server, b.Server + 60000); b.Run(3); });
        p.Same("more than fit");
        Assert.That(p.Native.C.Effects.BuffOverflow, Is.GreaterThan(0));
        Assert.That(p.Native.C.Effects.BuffOverflow, Is.EqualTo(p.Movie.C.Effects.BuffOverflow));
        var (n, m) = (p.Native.C.Effects.BuffOverflowBadge, p.Movie.C.Effects.BuffOverflowBadge);
        Assert.That((n.text, n.Parent.x, n.Parent.y, n.visible), Is.EqualTo((m.text, m.Parent.x, m.Parent.y, m.visible)));
        Assert.That(n.Format.font?.ToString(), Is.EqualTo(m.Format.font?.ToString()), "the badge has the icon text's look on both sides");
    }

    [Test]
    [GameData]
    public void NativeTooltipsAreTheMovies()
    {
        var p = new Pair();
        p.Do(b => { b.Add(1, Ring(), 1000, 100000); b.Add(2, Ring(), 1000, 50000); b.Add(3, Ring(debuff: true), 1000, 100000); b.Run(30); });
        string[] Made(List<(string Call, string What)> l) => l.Where(c => c.Call == "createTooltip").Select(c => c.What).ToArray();
        void Check(string when, int made, bool shown)
        {
            Assert.That(Made(p.MovieTips), Has.Length.EqualTo(made), when);
            Assert.That(Made(p.NativeTips), Is.EqualTo(Made(p.MovieTips)), when);
            foreach (var l in new[] { p.MovieTips, p.NativeTips })
                if (l.Count > 0) Assert.That(l[^1].Call, Is.EqualTo(shown ? "createTooltip" : "destroyTooltip"), when);
        }
        p.Mouse(-375, 8);
        Check("over the first", 1, true);
        p.Mouse(-370, 11);
        Check("within it", 1, true);
        p.Mouse(-333, 8);
        Check("over the second", 2, true);
        p.Mouse(92, 8);
        Check("over the debuff", 3, true);
        p.Mouse(92, -200);
        Check("off", 3, false);
        p.Mouse(-375, 8);
        Check("on again", 4, true);
        // the second icon moves under the mouse that stands still
        p.Do(b => { b.Remove(1); b.Run(1); b.P.MouseRetest(false); b.Run(1); });
        Check("the hovered one ended", 5, true);
        p.Do(b => { b.Remove(2); b.Run(1); b.P.MouseRetest(false); b.Run(1); });
        Check("none left there", 5, false);
    }

    [Test]
    [GameData]
    public void NativeIconsTakeTheMouseOnlyWhereTheyAre()
    {
        var p = new Pair();
        p.Do(b => { b.Add(1, Ring(), 1000, 100000); b.Add(2, Ring(), 1000, 100000); b.Add(3, Ring(debuff: true), 1000, 100000); b.Run(30); });
        AsInteractiveObject At(Bar b, double x, double y)
        {
            var (gx, gy) = ((AsDisplayObject)b.H.Child("m_effectManager")).LocalToGlobal(x, y);
            return b.P.MouseTarget(gx, gy);
        }
        bool Icon(Bar b, double x, double y)
        {
            for (AsDisplayObject o = At(b, x, y); o != null; o = o.Parent)
                if (o == b.H.Child("m_effectManager")) return true;
            return false;
        }
        foreach (var (x, y, on) in new[] { (-375, 8, true), (-333, 8, true), (-291, 8, false), (-375, -40, false), (92, 8, true), (134, 8, false) })
        {
            Assert.That(Icon(p.Movie, x, y), Is.EqualTo(on), $"movie at {x},{y}");
            Assert.That(Icon(p.Native, x, y), Is.EqualTo(on), $"native at {x},{y}");
        }
    }

    [Test]
    [GameData]
    public void TheIconsChangeSidesWhileBuffsRun()
    {
        var p = new Pair();
        var seen = new List<bool>();
        p.Native.C.BuffStripChanged = (_, on) => seen.Add(on);
        p.Do(b => { b.Add(1, Ring(), 1000, 11000); b.Add(2, Ring(debuff: true), 1000, 21000); b.Run(20); b.Server += 3000; b.Run(5); });
        p.Same("native");
        int children = ((AsContainer)p.Native.H.Child("m_effectManager")).Children.Count;
        p.Native.C.NativeBuffs = false;
        p.Do(b => { b.Server += 500; b.Run(4); });
        Assert.That(p.Strip, Is.Null);
        Assert.That(((AsContainer)p.Native.H.Child("m_effectManager")).Children, Has.Count.EqualTo(children - 1), "the strip's object is off the stage");
        Assert.That(p.Native.Buffs.Children, Has.Count.EqualTo(1));
        Assert.That(p.Native.Debuffs.Children, Has.Count.EqualTo(1));
        Assert.That(p.Native.Frame(p.Native.Buffs.Children[0]), Is.EqualTo(p.Movie.Frame(p.Movie.Buffs.Children[0])));
        Assert.That(p.Native.Text(p.Native.Buffs.Children[0], "m_textField"), Is.EqualTo(p.Movie.Text(p.Movie.Buffs.Children[0], "m_textField")));
        p.Native.C.NativeBuffs = true;
        p.Do(b => { b.Server += 500; b.Run(4); });
        p.Same("native again");
        Assert.That(seen, Is.EqualTo(new[] { false, true }));
    }

    /// <summary>The effects' map gives a new effect the place of a removed one, so its order is not the shown one.</summary>
    [Test]
    [GameData]
    public void TheIconsKeepTheirPlacesWhenTheyChangeSides()
    {
        var p = new Pair();
        p.Do(b =>
        {
            for (int k = 1; k <= 4; k++) b.Add(k, Ring(), 1000, 11000u * (uint)k);
            for (int k = 11; k <= 13; k++) b.Add(k, Ring(debuff: true), 1000, 11000u * (uint)k);
            b.Run(4);
            b.C.RemoveBuffEffect(2); b.C.RemoveBuffEffect(11);
            b.Run(2);
            b.Add(5, Ring(), 1000, 55000); b.Add(14, Ring(debuff: true), 1000, 154000);
            b.Run(4);
        });
        p.Same("before");
        p.Native.C.NativeBuffs = false;
        p.Do(b => b.Run(4));
        Assert.That(Places(p.Native, p.Native.Buffs), Is.EqualTo(Places(p.Movie, p.Movie.Buffs)), "buffs in the movie");
        Assert.That(Places(p.Native, p.Native.Debuffs), Is.EqualTo(Places(p.Movie, p.Movie.Debuffs)), "debuffs in the movie");
        p.Native.C.NativeBuffs = true;
        p.Do(b => b.Run(4));
        p.Same("after");
    }

    static List<string> Places(Bar b, AsContainer row) =>
        row.Children.Select(c => $"{c.x},{c.y} {b.Text(c, "m_textField")}").ToList();

    [Test]
    [GameData]
    public void NativeDebuffThePlayerCastOnAnotherHasTheYellowBorder()
    {
        var p = new Pair();
        var l = Ring(debuff: true);
        p.Do(b =>
        {
            b.List.Apply(new BuffPacket(BuffPacket.Add, 2, 1, 1, 0, new BuffState(1000, 100000, l.Parent.Id, l.Level, 1, 1), 0));
            b.Add(2, l, 1000, 100000);
            b.Run(20);
        });
        p.Same("another's and the own");
        Assert.That(new[] { p.Strip.Debuffs[0].Border, p.Strip.Debuffs[1].Border }, Is.EqualTo(new[] { BuffBorder.Yellow, BuffBorder.Red }));
    }

    [Test]
    [GameData]
    public void AMarkNamesOnlyWhatChanged()
    {
        var b = new Bar();
        b.C.NativeBuffs = true;
        var row = b.C.BuffStrip.Buffs;
        BuffIconMark[] Take() => Enumerable.Range(0, row.Count).Select(row.Take).ToArray();
        b.Add(1, Ring(), 1000, 101000);
        b.Add(2, Ring(), 1000, 101000);
        b.Run(60);
        Assert.That(row[0].Frame, Is.GreaterThanOrEqualTo(BuffIcon.RingFirst));
        Take();
        b.Add(3, Ring(), 1000, 101000);
        b.Run(1);
        Assert.That(Take(), Is.EqualTo(new[] { BuffIconMark.None, BuffIconMark.None, BuffIconMark.All }), "a new icon beside two that stay");
        b.Run(60);
        Take();
        b.Server += 20000;
        b.Run(60);
        Assert.That(Take(), Is.All.EqualTo(BuffIconMark.Ring | BuffIconMark.Texts), "time passed");
    }

    [Test]
    [GameData]
    public void ARunningNativeBarAllocatesNothingAndAStillOneMarksNothing()
    {
        var b = new Bar();
        b.C.NativeBuffs = true;
        var strip = b.C.BuffStrip;
        for (int k = 1; k <= 12; k++) b.Add(k, Ring(debuff: k > 8), 1000, (uint)(1000 + 4000 * k));
        b.Add(20, NoRing(), 1000, 1000000);
        b.Run(30);
        int marked = 0;
        void Take()
        {
            foreach (var row in new[] { strip.Buffs, strip.Debuffs })
                for (int i = 0; i < row.Count; i++) if (row.Take(i) != BuffIconMark.None) marked++;
            strip.Drawn();
        }
        long bytes = 0;
        for (int i = 0; i < 200; i++)
        {
            b.Tick += 16;
            b.Server += 16;
            long before = GC.GetAllocatedBytesForCurrentThread();
            b.C.UpdateEffects();
            bytes += GC.GetAllocatedBytesForCurrentThread() - before;
            Take();
        }
        Assert.That(marked, Is.GreaterThan(0));
        Assert.That(bytes, Is.LessThan(200), "bytes over 200 frames");
        // the clock stands: nothing changes, so nothing is asked to be drawn
        for (int i = 0; i < 10; i++) { b.Tick += 200; b.C.UpdateEffects(); }
        Take();
        marked = 0;
        for (int i = 0; i < 100; i++) { b.Tick += 16; b.C.UpdateEffects(); }
        Take();
        Assert.That(marked, Is.Zero);
        Assert.That(strip.Dirty, Is.False);
    }

    [Test]
    [GameData]
    public void AStripTellsItsTooltipsWithoutTheMouse()
    {
        var p = new Pair();
        p.Do(b => { b.Add(1, Ring(), 1000, 100000); b.Add(2, Ring(debuff: true), 1000, 50000); b.Run(30); });
        var strip = p.Native.C.BuffStrip;
        foreach (var (row, x) in new[] { (strip.Buffs, -375), (strip.Debuffs, 92) })
        {
            var hit = strip.At(x, 8);
            Assert.That(hit, Is.SameAs(row[0]));
            p.NativeTips.Clear();
            string told = Pair.Show(p.Native.H.ToAs(strip.TooltipOf(hit)));
            Assert.That(p.NativeTips, Is.Empty, "asking shows nothing");
            p.Mouse(x, 8);
            Assert.That(p.NativeTips[^1].What, Does.StartWith(told + " | "), "what the mouse shows there");
        }
        Assert.That(strip.At(-375, -200), Is.Null);
    }

    /// <summary>A part with one button of 20 x 10 at (100, -250), over the bar.</summary>
    sealed class ButtonPart : NativeHudPart
    {
        public readonly List<object> Pressed = new();
        protected override int TooltipId => -99;
        public ButtonPart(UiHost host, object clip) : base(host, clip) => HitsChanged();
        protected override void AddHits(AsGraphics g) => g.drawRect(100, -250, 20, 10);
        public override object At(double x, double y) => x >= 100 && x < 120 && y >= -250 && y < -240 ? "button" : null;
        public override void Press(object hit) => Pressed.Add(hit);
        public override AsTooltip TooltipOf(object hit) => null;
        public override RectD PlaceOf(object hit) => new(100, -250, 20, 10);
        public override void MarkAll() => Mark();
    }

    [Test]
    [GameData]
    public void AClickOnAPartPressesWhatIsThere()
    {
        var b = new Bar();
        var part = new ButtonPart(b.H, b.H.Child("m_effectManager"));
        void Click(double x, double y)
        {
            var (gx, gy) = part.Root.LocalToGlobal(x, y);
            b.P.MouseMove(gx, gy);
            b.P.MouseButton(true);
            b.P.MouseButton(false);
        }
        Click(110, -245);
        Assert.That(part.Pressed, Is.EqualTo(new object[] { "button" }));
        Click(130, -245);
        Assert.That(part.Pressed, Has.Count.EqualTo(1), "beside it");
        part.Remove();
        Click(110, -245);
        Assert.That(part.Pressed, Has.Count.EqualTo(1), "taken off");
    }

    sealed class ThrowingPart : NativeHudPart
    {
        public bool Hit, Tip;
        public object On = new();
        protected override int TooltipId => -98;
        public ThrowingPart(UiHost host, object clip) : base(host, clip) { }
        public void Moved() => HitsChanged();
        protected override void AddHits(AsGraphics g) { if (Hit) throw new InvalidOperationException("hit area"); g.drawRect(100, -250, 20, 10); }
        public override object At(double x, double y) => On;
        public override AsTooltip TooltipOf(object hit) => Tip ? throw new InvalidOperationException("tooltip") : null;
        public override RectD PlaceOf(object hit) => new(100, -250, 20, 10);
        public override void MarkAll() => Mark();
    }

    // the display's own code moves a part: what the part throws is recorded and goes no further
    [TestCase(true)]
    [TestCase(false)]
    [GameData]
    public void APartThatThrowsLeavesTheDisplayRunning(bool hitArea)
    {
        var b = new Bar();
        var part = new ThrowingPart(b.H, b.H.Child("m_effectManager"));
        part.Moved();
        var (gx, gy) = part.Root.LocalToGlobal(110, -245);
        b.P.MouseMove(gx, gy);
        long before = b.H.RT.ErrorCount;
        (part.Hit, part.Tip) = (hitArea, !hitArea);
        part.On = new object();     // another one under the still mouse
        Assert.DoesNotThrow(part.Moved);
        Assert.That(b.H.RT.ErrorCount, Is.EqualTo(before + 1));
        part.Hit = part.Tip = false;
        part.Remove();
    }

    static void Collect()
    {
        for (int i = 0; i < 3; i++) { GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true); GC.WaitForPendingFinalizers(); }
    }

    // two buffs run, and the mouse has opened the tooltip of one; the objects stay in this frame
    [MethodImpl(MethodImplOptions.NoInlining)]
    static Bar Hovered(bool native)
    {
        var b = new Bar();
        b.C.NativeBuffs = native;
        b.Add(1, Ring(), 1000, 100000);
        b.Add(2, Ring(debuff: true), 1000, 100000);
        b.Run(30);
        var (x, y) = ((AsDisplayObject)b.H.Child("m_effectManager")).LocalToGlobal(-375, 8);
        b.P.MouseMove(x, y);
        b.Run(1);
        return b;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (WeakReference Strip, WeakReference Root) Replaced(Bar b)
    {
        var strip = b.C.BuffStrip;
        var gone = (new WeakReference(strip), new WeakReference(strip.Root));
        b.C.NativeBuffs = false;
        b.P.MouseMove(3, 3);
        b.Run(2);
        return gone;
    }

    [Test]
    [GameData]
    public void AReplacedStripIsCollectedWhileTheBarRuns()
    {
        var b = Hovered(native: true);
        var (strip, root) = Replaced(b);
        Collect();
        Assert.That((strip.IsAlive, root.IsAlive), Is.EqualTo((false, false)), "the strip, its object on the stage");
        b.Run(1);
        Assert.That(b.Buffs.Children, Has.Count.EqualTo(1), "the movie's icons are there");
        GC.KeepAlive(b);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (MainPlayerInfoController C, AdditionalBuffList List, WeakReference Player, WeakReference Runtime, WeakReference Strip) Closed(bool native)
    {
        var b = Hovered(native);
        var kept = (b.C, b.List, new WeakReference(b.P), new WeakReference(b.Rt0), new WeakReference(b.C.BuffStrip));
        b.H.Unload();
        b.H.Release();
        // the test's own clocks hold the bar
        b.C.TickMs = static () => 0;
        b.List.ServerTick = static () => 0;
        return kept;
    }

    [Test]
    [GameData]
    public void AClosedBarLetsGoOfItsPlayerWhileItsControllerIsKept([Values] bool native)
    {
        var (c, list, player, runtime, strip) = Closed(native);
        Collect();
        Assert.That((player.IsAlive, runtime.IsAlive, strip.IsAlive), Is.EqualTo((false, false, false)), "player, runtime, strip");
        Assert.That(() => { list.ClearAll(); c.NativeBuffs = !native; c.UpdateEffects(); }, Throws.Nothing, "what still comes for the closed bar");
        GC.KeepAlive(c);
        GC.KeepAlive(list);
    }

    /// <summary>One shape for both rows: at most five, the debuffs above and each kind by the time it has left, the "+N" after them;
    /// with room for all, all; and without the shape as in the movie again.</summary>
    [Test]
    [GameData]
    public void BuffsAndDebuffsInOneShapeShowTheOnesThatEndFirst()
    {
        var p = new Pair();
        var (buff, debuff) = (Ring(), Ring(debuff: true));
        p.Do(b =>
        {
            foreach (int k in new[] { 4, 1, 6, 3, 7, 2, 5 }) b.Add(k, buff, 1000, (uint)(1000 + 20000 * k));
            b.Add(12, debuff, 1000, 91000);
            b.Add(11, debuff, 1000, 31000);
            b.Run(3);
        });
        var e = p.Native.C.Effects;
        (int, int)[] Places(IEnumerable<BuffIcon> row) => row.Where(i => i is { Visible: true }).Select(i => (i.X, i.Y)).OrderByDescending(i => i.Item2).ThenByDescending(i => i.Item1).ToArray();
        IEnumerable<BuffIcon> Row(bool debuffs) => debuffs ? Enumerable.Range(0, p.Strip.Debuffs.Count).Select(i => p.Strip.Debuffs[i]) : Enumerable.Range(0, p.Strip.Buffs.Count).Select(i => p.Strip.Buffs[i]);
        Assert.That(e.Active, Is.EqualTo(9));
        e.PlaceTogether(new BuffRowPlace(-100, 20, 1.5, 0, 3, 2, Leftward: true), 5);
        p.Do(b => b.Run(1));
        Assert.That(Places(Row(true)), Is.EqualTo(new[] { (0, -42), (-42, -42) }));
        Assert.That(Places(Row(false)), Is.EqualTo(new[] { (0, 0), (-42, 0), (-84, 0) }));
        Assert.That(e.BuffOverflow, Is.EqualTo(4));
        var badge = (AsDisplayObject)e.BuffOverflowBadge.Parent;
        Assert.That((badge.x, badge.y), Is.EqualTo((-82.0, -33.0)), "after the debuffs");
        // of the seven in the list's order 4 1 6 3 7 2 5 the ones that end first, the first one at the shape's corner
        Assert.That(new[] { 1, 5, 3 }.Select(i => (p.Strip.Buffs[i].Visible, p.Strip.Buffs[i].X)), Is.EqualTo(new[] { (true, 0), (true, -42), (true, -84) }));
        Assert.That(new[] { 1, 0 }.Select(i => p.Strip.Debuffs[i].X), Is.EqualTo(new[] { 0, -42 }));

        e.PlaceTogether(new BuffRowPlace(-100, 20, 1.5, 0, 12, 5, Leftward: true), 60);
        p.Do(b => b.Run(1));
        Assert.That((Places(Row(true)).Length, Places(Row(false)).Length, e.BuffOverflow), Is.EqualTo((2, 7, 0)));
        Assert.That(Places(Row(true)).Concat(Places(Row(false))).Distinct().Count(), Is.EqualTo(9), "none on another");

        e.PlaceTogether(null);
        p.Do(b => b.Run(1));
        p.Same("back in the movie's place");
    }
}
