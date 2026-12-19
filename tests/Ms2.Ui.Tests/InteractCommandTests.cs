using System.Text.Json.Nodes;
using Ms2.Devtools;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using NUnit.Framework;
using static Ms2.Ui.Tests.LiveInteractObjectsTests;

namespace Ms2.Ui.Tests;

/// <summary>The debug endpoint's "interact" command (src/Ms2.Devtools/InteractCommand.cs): reply shape, refusals, error paths.</summary>
[TestFixture]
public class InteractCommandTests
{
    static Request Req(string json) => Request.Parse(json);

    static (LiveInteractObjects Live, Host Host) Field()
    {
        var host = new Host();
        var tbl = MakeTable(
            new InteractObjectRow { Id = 200, Type = InteractObjectMessage.KindMesh, InteractionDistance = 250, ReactTimeMs = 0 },
            new InteractObjectRow { Id = 300, Type = InteractObjectMessage.KindMesh, InteractionDistance = 200, ReactTimeMs = 1500 });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[]
        {
            XblockEntity("chest-near", 200, new Vec3(100, 0, 0)), XblockEntity("chest-far", 200, new Vec3(3000, 0, 0)),
            XblockEntity("lever-1", 300, new Vec3(0, 400, 0)),
        });
        foreach (var n in new[] { "chest-near", "chest-far", "lever-1" })
            live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = n, State = 1, Kind = 1 });
        return (live, host);
    }

    static JsonObject Run(string json, LiveInteractObjects live, Host host, Vec3 me)
    {
        int sends = 0;
        // the session counts a send when the packet leaves; the host's list is the same count here
        return (JsonObject)InteractCommand.Run(Req(json), live, true, me, 2000331, () => sends = host.Sent.Count);
    }

    [Test]
    public void NoFieldOrNoPlayerAnswersWithAnError()
    {
        var r = (JsonObject)InteractCommand.Run(Req("{\"cmd\":\"interact\"}"), null, false, default, 0, () => 0);
        Assert.That((string)r["error"], Does.Contain("no live field"));
    }

    [Test]
    public void ListIsNearestFirstWithTheReplyShape()
    {
        var (live, host) = Field();
        var r = Run("{\"cmd\":\"interact\"}", live, host, new Vec3(0, 0, 0));
        Assert.That((int)r["field"], Is.EqualTo(2000331));
        Assert.That((int)r["total"], Is.EqualTo(3));
        Assert.That((int)r["sends"], Is.Zero);
        var objs = (JsonArray)r["objects"];
        Assert.That(objs.Select(o => (string)o["name"]), Is.EqualTo(new[] { "chest-near", "lever-1", "chest-far" }));
        var first = (JsonObject)objs[0];
        Assert.That((int)first["row"], Is.EqualTo(200));
        Assert.That((int)first["state"], Is.EqualTo(1));
        Assert.That((double)first["distance"], Is.EqualTo(100));
        Assert.That((float)first["reach"], Is.EqualTo(250));
        Assert.That((uint)first["reactTimeMs"], Is.Zero);
        Assert.That((bool)first["usable"], Is.True);
        Assert.That(((JsonArray)first["position"]).Select(v => (double)v), Is.EqualTo(new[] { 100.0, 0, 0 }));
        Assert.That(((JsonArray)Run("{\"cmd\":\"interact\",\"max\":2}", live, host, new Vec3(0, 0, 0))["objects"]).Count, Is.EqualTo(2));
    }

    [Test]
    public void UseSendsForTheNamedObjectInReachAndReportsIt()
    {
        var (live, host) = Field();
        var r = Run("{\"cmd\":\"interact\",\"action\":\"use\",\"object\":\"CHEST-NEAR\"}", live, host, new Vec3(0, 0, 0));
        Assert.That((bool)r["used"], Is.True);
        Assert.That((int)r["sent"], Is.EqualTo(1));
        Assert.That((bool)r["forced"], Is.False);
        Assert.That(r["why"], Is.Null);
        Assert.That(((InteractObjectCompleteRequest)host.Sent.Single()).Names, Is.EqualTo(new[] { "chest-near" }));
    }

    [Test]
    public void UseOfAnObjectOutOfReachIsRefusedWithAReasonAndNothingIsSent()
    {
        var (live, host) = Field();
        var r = Run("{\"cmd\":\"interact\",\"action\":\"use\",\"object\":\"chest-far\"}", live, host, new Vec3(0, 0, 0));
        Assert.That((bool)r["used"], Is.False);
        Assert.That((int)r["sent"], Is.Zero);
        Assert.That((string)r["why"], Does.StartWith("out of reach"));
        Assert.That(host.Sent, Is.Empty);

        var timed = Run("{\"cmd\":\"interact\",\"action\":\"use\",\"object\":\"lever-1\"}", live, host, new Vec3(0, 0, 0));
        Assert.That((bool)timed["used"], Is.False);
        Assert.That((string)timed["why"], Does.StartWith("out of reach"));
        Assert.That(host.Sent, Is.Empty);
        Assert.That((bool)timed["casting"], Is.False);
    }

    [Test]
    public void ForceIsOffByDefaultEchoedAndTheOnlyWayToSendFromFar()
    {
        var (live, host) = Field();
        var r = Run("{\"cmd\":\"interact\",\"action\":\"use\",\"object\":\"chest-far\",\"force\":true}", live, host, new Vec3(0, 0, 0));
        Assert.That((bool)r["forced"], Is.True);
        Assert.That((bool)r["used"], Is.True);
        Assert.That((string)r["note"], Does.Contain("forced"));
        Assert.That(((InteractObjectCompleteRequest)host.Sent.Single()).Names, Is.EqualTo(new[] { "chest-far" }));
    }

    [Test]
    public void UseByRowPicksTheNearestObjectOfThatRow()
    {
        var (live, host) = Field();
        // player next to chest-far: row 200 has two objects, the nearer one to the player is chest-far
        var r = Run("{\"cmd\":\"interact\",\"action\":\"use\",\"row\":200}", live, host, new Vec3(2950, 0, 0));
        Assert.That((bool)r["used"], Is.True);
        Assert.That((string)r["object"]["name"], Is.EqualTo("chest-far"));
        Assert.That(((InteractObjectCompleteRequest)host.Sent.Single()).Names, Is.EqualTo(new[] { "chest-far" }));
    }

    [Test]
    public void UseErrorPaths()
    {
        var (live, host) = Field();
        Assert.Throws<ArgumentException>(() => Run("{\"cmd\":\"interact\",\"action\":\"use\"}", live, host, default), "needs object or row");
        Assert.Throws<ArgumentException>(() => Run("{\"cmd\":\"interact\",\"action\":\"dance\"}", live, host, default));
        var none = Run("{\"cmd\":\"interact\",\"action\":\"use\",\"object\":\"nobody\"}", live, host, default);
        Assert.That((bool)none["used"], Is.False);
        Assert.That((string)none["why"], Does.Contain("no such"));
        var noRow = Run("{\"cmd\":\"interact\",\"action\":\"use\",\"row\":999}", live, host, default);
        Assert.That((bool)noRow["used"], Is.False);
        Assert.That(host.Sent, Is.Empty);
    }
}
