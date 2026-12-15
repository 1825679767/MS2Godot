using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>CInstrumentManager::vfunc_buddy_4 / vfunc_buddy_7 (instrumentmanager.cpp:294-320): a block or unblock refreshes the volumes
/// and the instrument effects of that character.</summary>
[TestFixture]
public class InstrumentBuddyHooksTests
{
    static BuddyInfo B(long id, string name, bool blocked = false) => new() { Id = id, CharacterId = id + 100, Name = name, Blocked = blocked, Level = 40, JobGroup = 2 };

    static (BuddyBook, List<string>, Action) Make()
    {
        var calls = new List<string>();
        var book = new BuddyBook { Common = id => $"#{id:x} {{0}}", Send = _ => { } };
        book.Apply(new BuddyMessage(1) { Entries = new[] { B(1, "Ann"), B(4, "Dee", blocked: true), B(8, "Hal") } });
        var detach = InstrumentBuddyHooks.Attach(book, () => calls.Add("volume"), cid => calls.Add($"refresh {cid}"));
        return (book, calls, detach);
    }

    [Test]
    public void ABlockRefreshesTheVolumesAndTheEffectsOfThatCharacter()
    {
        var (book, calls, _) = Make();
        book.Apply(new BuddyMessage(5) { Id = 1 });
        Assert.That(calls, Is.EqualTo(new[] { "volume", "refresh 101" }));
    }

    [Test]
    public void ABlockedEntryInAListPacketRefreshesToo()
    {
        var (book, calls, _) = Make();
        book.Apply(new BuddyMessage(9) { Entries = new[] { B(9, "Ivy", blocked: true) } });
        Assert.That(calls, Is.EqualTo(new[] { "volume", "refresh 109" }));
    }

    [Test]
    public void AnUnblockRefreshesByTheCharacterIdOfTheRemovedEntry()
    {
        var (book, calls, _) = Make();
        book.Apply(new BuddyMessage(6) { Id = 4 });
        Assert.That(calls, Is.EqualTo(new[] { "volume", "refresh 104" }));
    }

    [Test]
    public void OtherBuddyEventsAndFailedBlocksDoNothing()
    {
        var (book, calls, _) = Make();
        book.Apply(new BuddyMessage(7) { Id = 1 });
        book.Apply(new BuddyMessage(5) { Result = 1, Id = 8 });
        book.Apply(new BuddyMessage(9) { Entries = new[] { B(10, "Joe") } });
        Assert.That(calls, Is.Empty);
    }

    [Test]
    public void DetachingStopsTheHooks()
    {
        var (book, calls, detach) = Make();
        detach();
        book.Apply(new BuddyMessage(5) { Id = 8 });
        Assert.That(calls, Is.Empty);
    }
}
