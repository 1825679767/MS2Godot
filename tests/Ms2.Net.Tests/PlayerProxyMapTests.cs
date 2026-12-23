using System.Linq;
using Ms2.Net;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary><see cref="PlayerProxyMap"/>: WorldService's proxy map with the finds by owner and by name.</summary>
public class PlayerProxyMapTests {
    static ProxyGameObj P(int id, long character, string name = "") => new() { Command = 3, ObjectId = id, CharacterId = character, Name = name };

    [Test]
    public void ACharacterBackUnderANewIdOutlivesItsOldProxy() {
        var m = new PlayerProxyMap();
        m.Add(P(10, 5, "Eve"));
        m.Add(P(11, 5, "Eve"));
        Assert.That(m.Remove(10), Is.Not.Null);
        Assert.That((m.ByCharacter(5)?.ObjectId, m.ByName("Eve")?.ObjectId, m.Count), Is.EqualTo((11, 11, 1)));
        m.Add(P(12, 5, "Eve"));
        Assert.That(m.Remove(12), Is.Not.Null);
        Assert.That(m.ByCharacter(5)?.ObjectId, Is.EqualTo(11), "the newer one goes first");
        Assert.That(m.Remove(11), Is.Not.Null);
        Assert.That(m.ByCharacter(5), Is.Null);
        Assert.That(m.Remove(11), Is.Null);
    }

    [Test]
    public void AnIdTakenByAnotherCharacterDropsTheFirst() {
        var m = new PlayerProxyMap();
        m.Add(P(10, 5, "Eve"));
        m.Add(P(10, 6, "Ann"));
        Assert.That((m.ByCharacter(5), m.ByName("Eve"), m.ByCharacter(6)?.Name, m.All.Count()), Is.EqualTo(((ProxyGameObj)null, (ProxyGameObj)null, "Ann", 1)));
    }

    [Test]
    public void UpdatesReachTheHeldProxyAndUnknownIdsNone() {
        var m = new PlayerProxyMap();
        var eve = P(10, 5, "Eve");
        m.Add(eve);
        Assert.That(m.Update(new ProxyGameObj { Command = 5, ObjectId = 10, UpdateFlags = 4, UpdateLevel = 22 }), Is.SameAs(eve));
        Assert.That(m.ByCharacter(5).Level, Is.EqualTo(22));
        Assert.That(m.Update(new ProxyGameObj { Command = 5, ObjectId = 11, UpdateFlags = 4 }), Is.Null);
        m.Add(P(12, 0));
        Assert.That(m.ByCharacter(0), Is.Null, "no character id finds none");
        m.Clear();
        Assert.That((m.Count, m.ByCharacter(5)), Is.EqualTo((0, (ProxyGameObj)null)));
    }
}
