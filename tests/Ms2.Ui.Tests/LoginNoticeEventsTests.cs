using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The lobby's login notice flag (CGameRule::IsLoginNoticeOn) and the character list's IsBurningLevelupEventRunning
/// (uicharacterlistdialog.cpp:880-888).</summary>
public class LoginNoticeEventsTests
{
    static GameEventMessage Msg(byte kind, (int Id, string Name)[] names = null, int[] removed = null) =>
        new(kind, Array.Empty<ShutdownInteractObjectEvent>(), removed ?? Array.Empty<int>(), false) { Names = names ?? Array.Empty<(int, string)>() };

    [Test]
    public void TheNoticeIsOnWhileTheEventIsHeld()
    {
        var e = new LoginNoticeEvents();
        Assert.That(e.On, Is.False);
        e.Apply(Msg(0, new[] { (7, "LobbyMap"), (9, "LoginNotice") }));
        Assert.That(e.On, Is.True);
        e.Apply(Msg(2, removed: new[] { 7 }));            // another event's removal leaves it on
        Assert.That(e.On, Is.True);
        e.Apply(Msg(2, removed: new[] { 9 }));            // GameEventLoginNotice::vfunc_6 (SetLoginNotice false)
        Assert.That(e.On, Is.False);
    }

    [Test]
    public void OnlyTheLoginNoticeNameCounts()
    {
        var e = new LoginNoticeEvents();
        e.Apply(Msg(1, new[] { (1, "LobbyMap"), (2, "OnlinePatch") }));
        Assert.That(e.On, Is.False);
        e.Apply(Msg(3, new[] { (3, "LoginNotice") }));    // kind 3 (an update) holds it too
        Assert.That(e.On, Is.True);
        e.Clear();
        Assert.That(e.On, Is.False);
    }

    [Test]
    public void TheBurningLevelupTestNeedsTheNoticeAndNoTrueKind900()
    {
        var e = new LoginNoticeEvents();
        Assert.That(e.IsBurningLevelupEventRunning(() => false), Is.False);
        e.Apply(Msg(0, new[] { (9, "LoginNotice") }));
        Assert.That(e.IsBurningLevelupEventRunning(() => false), Is.True);
        Assert.That(e.IsBurningLevelupEventRunning(() => true), Is.False);
        // the kind-900 lookup is not made while the notice is off
        e.Clear();
        bool asked = false;
        Assert.That(e.IsBurningLevelupEventRunning(() => asked = true), Is.False);
        Assert.That(asked, Is.False);
    }
}
