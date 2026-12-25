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
