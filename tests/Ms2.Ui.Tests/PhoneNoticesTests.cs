using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2.Ui.Touch;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The notice movie's lines on a phone (<see cref="PhoneNotices"/>): two lines of readable letters between the edges, the
/// client's sizes again afterwards, nothing made per frame.</summary>
[DataFixture]
public class PhoneNoticesTests
{
    const string Long = "Either your level is too low or you have not finished the quests that belong to it, so you cannot see this yet, traveller.";
    static readonly PhoneScreen Big = new(3120, 1440, 512, 145);

    static NoticeRoom Room(double text = 1, float floor = 608, float left = 773, float right = 2512) =>
        NoticeRoom.Of(Big, text, 1, 0, floor, left, right);

    static (UiHost Host, SystemTextController Lines, AsContainer Movie) Open()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var c = new SystemTextController { TickMs = () => 1000u };
        var (rt, p) = TestData.Movies(packs).Open(c.Movie, r => r.Budget = 20_000_000);
        p.Clock = () => 1000.0;
        (p.StageW, p.StageH) = (3120, 1440);
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, "load uisystemtext: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 3; i++) p.Tick();
        return (host, c, (AsContainer)host.Entity);
    }

    /// <summary>The place of the line after the movie's own movement of it.</summary>
    static FitPlace Settle(UiHost h, PhoneNotices notices, AsContainer movie, NoticeRoom room)
    {
        FitPlace place = default;
        for (int i = 0; i < 40; i++) { h.Player.Tick(); place = notices.Place(movie, room); }
        return place;
    }

    static AsTextField Field(UiHost h, string clip, string step) =>
        (AsTextField)h.Child("textField", h.Child(step, h.Child(clip)));

    [Test]
    public void TheRoomLiesBetweenThePartsOfTheHud()
    {
        var r = Room();
        Assert.That(r.Scale, Is.EqualTo(1.89f).Within(.001f));
        Assert.That(r.Middle, Is.EqualTo(1560));
        Assert.That(r.Middle - r.Half, Is.GreaterThan(773), "right of the quests");
        Assert.That(r.Middle + r.Half, Is.LessThan(2512), "left of the chat");
        Assert.That(r.Middle - r.Widest, Is.GreaterThanOrEqualTo(145 + 20), "inside the safe area");
        Assert.That(r.Bottom, Is.LessThan(608), "above the buttons");
        Assert.That(Room(1.5).Scale, Is.EqualTo(1.89f * 1.5f).Within(.001f), "the text size option");
        Assert.That(NoticeRoom.Of(Big, 1, 1, 300, 608, 773, 2512).Top, Is.GreaterThan(300), "under a boss's bar");
        Assert.That(NoticeRoom.Of(new(960, 540, 200), 1, 1, 0, 300, 0, 960).Scale, Is.EqualTo(1), "never smaller than the client's");
    }

    [Test]
    [GameData]
    public void ALongRefusalIsWholeInTwoLines([Values(1, 1.5, 2)] double text)
    {
        var (h, c, movie) = Open();
        var room = Room(text);
        c.ShowMessage(Long, SystemTextController.Warning, 0);
        var notices = new PhoneNotices();
        var place = Settle(h, notices, movie, room);
        var f = Field(h, "m_gameWarnMessage", "step1");
        Assert.That(notices.Showing, Is.True);
        Assert.That(f.Text, Is.EqualTo(Long));
        Assert.That(f.numLines, Is.LessThanOrEqualTo(2));
        Assert.That(f.textWidth, Is.LessThanOrEqualTo(f.Box.W - 4));
        Assert.That(f.HasChosenSize, Is.True, "the text size option counts once");
        var (left, top) = f.LocalToGlobal(f.Box.X, f.Box.Y);
        var (right, bottom) = f.LocalToGlobal(f.Box.X + f.Box.W, f.Box.Y + f.textHeight);
        Assert.That(place.X + left * place.Scale, Is.GreaterThanOrEqualTo(145));
        Assert.That(place.X + right * place.Scale, Is.LessThanOrEqualTo(3120));
        Assert.That((left + right) / 2 * place.Scale + place.X, Is.EqualTo(1560).Within(4), "in the middle");
        Assert.That(place.Y + top * place.Scale, Is.GreaterThan(0));
        Assert.That(place.Y + bottom * place.Scale, Is.LessThanOrEqualTo(608), "above the buttons");
    }

    [Test]
    [GameData]
    public void ALineMovesUpFromTheKeyboard()
    {
        var (h, c, movie) = Open();
        c.ShowMessage(Long, SystemTextController.Warning, 0);
        var notices = new PhoneNotices();
        var place = Settle(h, notices, movie, Room(floor: 360));
        var f = Field(h, "m_gameWarnMessage", "step1");
        var (_, bottom) = f.LocalToGlobal(0, f.Box.Y + f.textHeight);
        Assert.That(place.Y + bottom * place.Scale, Is.LessThanOrEqualTo(360));
    }

    [Test]
    [GameData]
    public void TheClientsSizesComeBack()
    {
        var (h, c, movie) = Open();
        c.ShowMessage(Long, SystemTextController.Warning, 0);
        for (int i = 0; i < 40; i++) h.Player.Tick();
        var clip = h.Child("m_gameWarnMessage") as AsMovieClip;
        var f = Field(h, "m_gameWarnMessage", "step1");
        var before = (f.Box, f.wordWrap, f.multiline, f.TextAutoSize, f.HasChosenSize, f.scaleX, clip.x, clip.y, clip.scaleX);
        var notices = new PhoneNotices();
        notices.Place(movie, Room(2, floor: 360));
        Assert.That(f.Box, Is.Not.EqualTo(before.Box));
        notices.Restore();
        Assert.That((f.Box, f.wordWrap, f.multiline, f.TextAutoSize, f.HasChosenSize, f.scaleX, clip.x, clip.y, clip.scaleX), Is.EqualTo(before));
        Assert.That(notices.Showing, Is.False);
    }

    static IEnumerable<AsTextField> Texts(AsContainer of)
    {
        foreach (var c in of.Children)
            if (c is AsTextField f) { if (f.Text.Trim().Length > 0 && f.EffectivelyVisible) yield return f; }
            else if (c is AsContainer inner) foreach (var t in Texts(inner)) yield return t;
    }

    /// <summary>The rows of a text on the screen, from its first letters' top to its last letters' foot.</summary>
    static (double Top, double Foot) Rows(AsTextField f, FitPlace place)
    {
        int rows = f.numLines - (f.Text[^1] is '\n' or '\r' ? 1 : 0);
        double high = f.textHeight * rows / f.numLines, y = f.VerticalAlign == "center" ? f.Box.Y + (f.Box.H - high) / 2 : f.Box.Y + 2;
        return (place.Y + f.LocalToGlobal(0, y).Item2 * place.Scale, place.Y + f.LocalToGlobal(0, y + high).Item2 * place.Scale);
    }

    [Test]
    [GameData]
    public void LinesOfDifferentKindsStandApart([Values(1, 1.5)] double text, [Values(608, 420)] float floor)
    {
        var (h, c, movie) = Open();
        var kinds = new[] { (SystemTextController.Gm, "m_gmMessage"), (SystemTextController.GuildMegaphone, "m_guildMegaphoneMessage"), (SystemTextController.Warning, "m_gameWarnMessage") };
        if (floor < 608) kinds = kinds[1..];        // over the keyboard there is room for two
        foreach (var (type, _) in kinds) c.ShowMessage(Long, type, 0);
        var place = Settle(h, new PhoneNotices(), movie, Room(text, floor));
        var rows = kinds.Select(k => (k.Item2, At: Rows(Texts((AsContainer)h.Child(k.Item2)).Single(), place))).OrderBy(r => r.At.Top).ToList();
        for (int i = 1; i < rows.Count; i++)
            Assert.That(rows[i].At.Top, Is.GreaterThanOrEqualTo(rows[i - 1].At.Foot), $"{rows[i].Item2} under {rows[i - 1].Item2}: {string.Join(" ", rows)}");
        Assert.That(rows[^1].At.Foot, Is.LessThanOrEqualTo(floor), "above the buttons");
        Assert.That(rows[0].At.Top, Is.GreaterThanOrEqualTo(0), "on the screen");
    }

    [Test]
    [GameData]
    public void NothingIsAskedWhileNoLineShows()
    {
        var (h, c, movie) = Open();
        var notices = new PhoneNotices();
        Assert.That(notices.Idle(movie), Is.True, "nothing was said yet");
        c.ShowMessage(Long, SystemTextController.Warning, 0);
        h.Player.Tick();
        Assert.That(notices.Idle(movie), Is.False);
        Settle(h, notices, movie, Room());
        Assert.That(notices.Showing, Is.True);
        uint now = 1000;
        (c.TickMs, h.Player.Clock) = (() => now, () => now);
        for (int i = 0; i < 900 && !notices.Idle(movie); i++) { now += 17; h.Player.AdvanceTime(17); c.Process(); h.Player.Tick(); }
        Assert.That(notices.Idle(movie), Is.True, "the line has gone by itself");
        Assert.That(notices.Showing, Is.False);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) notices.Idle(movie);
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
    }

    [Test]
    [GameData]
    public void EveryLineStandsAboveTheButtonsAndEnds([Range(1, 12)] int type)
    {
        var (h, c, movie) = Open();
        var notices = new PhoneNotices();
        uint now = 1000;
        (c.TickMs, h.Player.Clock) = (() => now, () => now);
        void Say(string t) { if (type == SystemTextController.AiWarning) c.ShowTimedMessage(t, type, 4000); else c.ShowMessage(t, type, 0); }
        Say(Long);
        double foot = 0;
        for (int i = 0; i < 1500; i++)
        {
            if (i == 60) Say(Long + "!");
            now += 17;
            h.Player.AdvanceTime(17);
            c.Process();
            h.Player.Tick();
            if (notices.Idle(movie)) continue;
            var place = notices.Place(movie, Room(1.5));
            Assert.That(notices.Showing, Is.True);
            if (i is 30 or 100) foreach (var f in Texts(movie)) foot = Math.Max(foot, Rows(f, place).Foot);
        }
        Assert.That(foot, Is.InRange(1, 608), "above the buttons");
        Assert.That(notices.Idle(movie), Is.True, "nothing is asked of the screen when it has gone");
        Assert.That(notices.Showing, Is.False, "the help may come back");
    }

    /// <summary>The lines do not end together: one that stays keeps its place while the one under it goes.</summary>
    [Test]
    [GameData]
    public void ALineStaysWhereItIsUntilItHasGone()
    {
        var (h, c, movie) = Open();
        var notices = new PhoneNotices();
        uint now = 1000;
        (c.TickMs, h.Player.Clock) = (() => now, () => now);
        foreach (int type in new[] { SystemTextController.Gm, SystemTextController.GuildMegaphone, SystemTextController.Warning }) c.ShowMessage(Long, type, 0);
        var stood = new Dictionary<AsTextField, (double Top, double Foot)>();
        int most = 0;
        for (int i = 0; i < 400; i++)
        {
            now += 17;
            h.Player.AdvanceTime(17);
            c.Process();
            h.Player.Tick();
            var place = notices.Place(movie, Room(1.5));
            // a line that leaves goes over to step2 and rises as it fades, which is the movie's own
            var full = movie.Children.OfType<AsContainer>().SelectMany(m => Texts(m).Where(f => m.alpha * f.Parent.alpha > .99 && f.Parent.InstanceName != "step2")).ToDictionary(f => f, f => Rows(f, place));
            foreach (var (f, at) in full)
            {
                if (stood.TryGetValue(f, out var was)) Assert.That(at.Top, Is.EqualTo(was.Top).Within(1), $"frame {i}: {f.Parent.InstanceName} of {f.Parent.Parent.InstanceName} moved");
                foreach (var (g, other) in full)
                    if (f != g) Assert.That(at.Foot <= other.Top || other.Foot <= at.Top, $"frame {i}: {at} over {other}");
            }
            (stood, most) = (full, Math.Max(most, full.Count));
        }
        Assert.That(most, Is.EqualTo(3));
        Assert.That(notices.Idle(movie), Is.True);
    }

    [Test]
    [GameData]
    public void AStandingLineCostsNothingPerFrame()
    {
        var (_, c, movie) = Open();
        c.ShowMessage(Long, SystemTextController.Warning, 0);
        var notices = new PhoneNotices();
        var room = Room();
        for (int i = 0; i < 50; i++) notices.Place(movie, room);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) notices.Place(movie, room);
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(1000), "bytes in 1000 frames");
    }
}
