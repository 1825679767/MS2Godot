using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>A server's add (SSG_INTERACT_ADD, mode 9) of a gathering row (type 6): the deliberate deviation from the stock
/// client (whose add takes only rows of type 1 or 8, scenestategame.cpp:6330) for a server that spawns its gathering nodes
/// instead of naming them in the field data. The added node is a gathering object like a field one.</summary>
public class InteractGatheringAddTests
{
    const int PaddyRow = 600;

    static InteractObjectRow Gathering() => new()
    {
        Id = PaddyRow, Type = InteractObjectMessage.KindGathering, InteractionDistance = 300, ReactTimeMs = 1000,
        ResetTimeMs = 5000, GatheringRecipeId = 60000011, EffectSuccess = "paddy_success.xml",
    };

    static InteractObjectMessage Add(string name, byte kind, int rowId = PaddyRow, byte state = 1, string model = "MS2InteractMesh") => new()
    {
        Mode = InteractObjectMessage.ModeAdd, Name = name, State = state, Kind = kind, RowId = rowId,
        Position = new System.Numerics.Vector3(100, 200, 300), Rotation = new System.Numerics.Vector3(0, 0, 90),
        Model = model, AssetA = "paddy_a.nif", AssetB = "paddy_b.nif", Scale = 1f,
    };

    /// <summary>The add of an MS2InteractActor model: the kfm and its two sequence names, kept as sent (:6351-6367).</summary>
    static InteractObjectMessage AddActor(string name, byte kind) => new()
    {
        Mode = InteractObjectMessage.ModeAdd, Name = name, State = 1, Kind = kind, RowId = PaddyRow,
        Position = new System.Numerics.Vector3(100, 200, 300), Model = "MS2InteractActor", Anim = "x.kfm",
        AssetA = "Idle_A", AssetB = "Reactable_A", Scale = 1f,
    };

    [TestCase((byte)InteractObjectMessage.KindGathering)]
    [TestCase((byte)InteractObjectMessage.KindMesh)]
    public void AnAddOfAGatheringRowIsAGatheringObjectWhateverItsKind(byte kind)
    {
        var host = new LiveInteractObjectsTests.Host();
        var live = new LiveInteractObjects(host, LiveInteractObjectsTests.MakeTable(Gathering()));
        live.Attach(Array.Empty<FieldEntity>());   // a field that names no gathering entities
        live.Apply(Add("Paddy_1", kind));

        var o = live.ByName("paddy_1");
        Assert.That(o, Is.Not.Null, "the add of a type-6 row makes an object");
        Assert.That((o.Kind, o.State, o.Spawned, o.RowId), Is.EqualTo((InteractObjectMessage.KindGathering, (byte)1, true, PaddyRow)));
        Assert.That(o.HasMasteryMark, Is.True, "a gathering node carries the mastery mark");
        Assert.That((o.AssetType, o.AssetA, o.AssetB),
            Is.EqualTo(((byte)1, "urn:gamebryo-scenegraph:paddy_a.nif", "urn:gamebryo-scenegraph:paddy_b.nif")), "the mesh add's assets");
        Assert.That((o.Position.X, o.Position.Y, o.Position.Z), Is.EqualTo((100f, 200f, 300f)), "the node stands at the sent transform");
        Assert.That(live.All, Does.Contain(o), "the minimap lists every live object, so the node's row icon shows");
        Assert.That(host.StateChanges, Is.EqualTo(new[] { ("Paddy_1", (byte)1) }), "the add draws the node");
        Assert.That(LiveInteractObjects.MeshDraw(o, out bool visible, out string asset, out _), Is.True);
        Assert.That((visible, asset), Is.EqualTo((true, "urn:gamebryo-scenegraph:paddy_b.nif")), "state 1 draws as a field node does");
        Assert.That(live.FindNearbyGatheringRecipe(new Vec3(100, 200, 300), 1, _ => 1, checkEffect: false), Is.EqualTo(60000011),
            "the smart push finds the added node's recipe");
    }

    [TestCase((byte)InteractObjectMessage.KindGathering)]
    [TestCase((byte)InteractObjectMessage.KindMesh)]
    public void AnActorAddOfAGatheringRowKeepsItsKfmAndSequences(byte kind)
    {
        var host = new LiveInteractObjectsTests.Host();
        var live = new LiveInteractObjects(host, LiveInteractObjectsTests.MakeTable(Gathering()));
        live.Attach(Array.Empty<FieldEntity>());   // a field that names no gathering entities
        live.Apply(AddActor("paddy-actor", kind));

        var o = live.ByName("paddy-actor");
        Assert.That(o, Is.Not.Null, "the actor add of a type-6 row makes an object");
        Assert.That((o.Kind, o.HasMasteryMark), Is.EqualTo((InteractObjectMessage.KindGathering, true)));
        Assert.That((o.AssetType, o.Anim, o.AssetA, o.AssetB), Is.EqualTo(((byte)2, "x.kfm", "Idle_A", "Reactable_A")),
            "an actor keeps its kfm and the two sequence names with no scenegraph prefix");
        Assert.That(LiveInteractObjects.MeshDraw(o, out _, out string asset, out _), Is.True);
        Assert.That(asset, Is.EqualTo("Reactable_A"), "state 1 plays the reactable sequence");
        o.State = 0;
        Assert.That(LiveInteractObjects.MeshDraw(o, out _, out asset, out _), Is.True);
        Assert.That(asset, Is.EqualTo("Idle_A"), "state 0 plays the idle sequence");
    }

    [Test]
    public void AGatheringRowAddOfAnotherKindOrModelMakesNothing()
    {
        var host = new LiveInteractObjectsTests.Host();
        var live = new LiveInteractObjects(host, LiveInteractObjectsTests.MakeTable(Gathering(),
            new InteractObjectRow { Id = 700, Type = InteractObjectMessage.KindUi }));
        live.Attach(Array.Empty<FieldEntity>());   // a field that names no gathering entities
        live.Apply(Add("p-kind", InteractObjectMessage.KindBillBoard));
        live.Apply(Add("p-model", InteractObjectMessage.KindGathering, model: "MS2InteractObject"));
        live.Apply(Add("ui-row", InteractObjectMessage.KindGathering, rowId: 700));
        Assert.That(live.All, Is.Empty, "only nKind 6 or 1 with a mesh or actor model, and only a gathering row");
        Assert.That(host.StateChanges, Is.Empty);
    }

    /// <summary>The added node then takes the gathering message's hide (CInteractGatheringObject::vfunc_2,
    /// interactobject.cpp:1450-1478: state 0 and the row's reset time), its respawn (state 1 once the time passes), the
    /// state and states packets of kind 6, and the server's remove, as a field gathering node does.</summary>
    [TestCase((byte)InteractObjectMessage.KindGathering)]
    [TestCase((byte)InteractObjectMessage.KindMesh)]
    public void AnAddedGatheringNodeHidesRespawnsAndGoesAsAFieldNode(byte kind)
    {
        var host = new LiveInteractObjectsTests.Host { NowMs = 10_000, MasteryInteractionDistance = 300 };
        var live = new LiveInteractObjects(host, LiveInteractObjectsTests.MakeTable(Gathering()));
        live.Attach(Array.Empty<FieldEntity>());   // a field that names no gathering entities
        live.Apply(Add("paddy-1", kind));
        var o = live.ByName("paddy-1");
        Assert.That(o, Is.Not.Null);

        Assert.That(live.Poll(new Vec3(120, 200, 300)), Is.True, "the node is in mastery reach");
        Assert.That(live.Current, Is.SameAs(o));

        // the follow-ups carry the add's own nKind: a server that adds with nKind 1 keeps sending 1
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "paddy-1", Kind = kind, GatherType = 0, GatherCount = 1 });
        Assert.That((o.State, o.RespawnTickMs), Is.EqualTo(((byte)0, 15_000L)), "collecting hides the node until the reset time");
        Assert.That(live.GatherCounts.GetValueOrDefault(60000011), Is.EqualTo(1));

        host.NowMs = 14_999;
        live.Tick(new Vec3(0, 0, 0), playerMoved: false);
        Assert.That(o.State, Is.EqualTo(0));
        host.NowMs = 15_000;
        live.Tick(new Vec3(0, 0, 0), playerMoved: false);
        Assert.That((o.State, o.RespawnTickMs), Is.EqualTo(((byte)1, 0L)), "the node respawns at its reset time");

        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeResult, Name = "paddy-1", Kind = kind, Result = 0 });
        Assert.That(host.SuccessEffects, Is.EqualTo(new[] { ("paddy-1", "paddy_success.xml") }), "the result of the add's kind plays the success effect");

        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = "paddy-1", State = 0, Kind = kind });
        Assert.That(o.State, Is.EqualTo(0), "a state packet of the add's kind reaches the node");
        live.Apply(new InteractObjectMessage
        {
            Mode = InteractObjectMessage.ModeStates,
            Entries = new List<InteractObjectMessage.StateEntry> { new("paddy-1", 1, kind, 0) },
        });
        Assert.That(o.State, Is.EqualTo(1), "a states entry of the add's kind reaches the node");

        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeRemove, Name = "paddy-1", Effect = "" });
        Assert.That(live.ByName("paddy-1"), Is.Null, "the server's remove takes the node");
        Assert.That(host.Removed, Is.EqualTo(new[] { "paddy-1" }));
    }

    /// <summary>The node's kind-6 packets still reach a node added with nKind 1, and a packet of another kind does not.</summary>
    [Test]
    public void AMeshKindGatheringAddTakesKindSixAndNotOtherKinds()
    {
        var host = new LiveInteractObjectsTests.Host();
        var live = new LiveInteractObjects(host, LiveInteractObjectsTests.MakeTable(Gathering()));
        live.Attach(Array.Empty<FieldEntity>());   // a field that names no gathering entities
        live.Apply(Add("paddy-1", InteractObjectMessage.KindMesh));
        var o = live.ByName("paddy-1");
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = "paddy-1", State = 0, Kind = InteractObjectMessage.KindGathering });
        Assert.That(o.State, Is.EqualTo(0), "kind 6, the object's own kind");
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = "paddy-1", State = 1, Kind = InteractObjectMessage.KindBillBoard });
        Assert.That(o.State, Is.EqualTo(0), "a billboard state packet is not for this node");
    }

    /// <summary>A second add of a live name: the first object goes with the remove's teardown (the host's removed call, the
    /// polled and casting target cleared) before the new one takes the name.</summary>
    [Test]
    public void ARepeatedAddOfALiveNameDropsTheFirstObjectAsARemoveDoes()
    {
        var host = new LiveInteractObjectsTests.Host { NowMs = 10_000, MasteryInteractionDistance = 300 };
        var live = new LiveInteractObjects(host, LiveInteractObjectsTests.MakeTable(Gathering()));
        live.Attach(Array.Empty<FieldEntity>());   // a field that names no gathering entities
        live.Apply(Add("paddy-1", InteractObjectMessage.KindGathering));
        var first = live.ByName("paddy-1");
        Assert.That(live.Poll(new Vec3(120, 200, 300)), Is.True);
        Assert.That(live.Current, Is.SameAs(first));

        live.Apply(Add("PADDY-1", InteractObjectMessage.KindGathering));
        var second = live.ByName("paddy-1");
        Assert.That(second, Is.Not.SameAs(first), "the second add makes a new object");
        Assert.That(host.Removed, Is.EqualTo(new[] { "paddy-1" }), "the first object leaves through the host's remove");
        Assert.That(live.All, Is.EqualTo(new[] { second }));
        Assert.That(live.Current, Is.Not.SameAs(first), "the polled target is not the dropped object");
        Assert.That(live.CastingTarget, Is.Not.SameAs(first));
    }
}

/// <summary>The mastery marks of the live gathering nodes (LiveMasteryMarks' bookkeeping): an object that takes the name of
/// one still marked replaces that one's entry and mark.</summary>
public class MasteryNodeMarksTests
{
    static LiveInteractObject Node(string name) => new()
    {
        Name = name, Kind = InteractObjectMessage.KindGathering, Spawned = true, State = 1,
        Row = new InteractObjectRow { Id = 600, Type = InteractObjectMessage.KindGathering, GatheringRecipeId = 60000011 },
    };

    [TestCase("paddy-1")]
    [TestCase("PADDY-1")]
    public void AnObjectTakingAMarkedNameReplacesTheOldEntry(string secondName)
    {
        var controller = new Ms2.Ui.Hud.MasteryObjectMarkController();   // no movie: AddNodeMark keeps an empty entry
        var marks = new Ms2.Ui.Hud.MasteryNodeMarks();
        var first = Node("paddy-1");
        Assert.That(first.HasMasteryMark, Is.True);
        marks.Sync(new[] { first }, controller, (o, n) => n);
        Assert.That((marks.Count, controller.Nodes.Count), Is.EqualTo((1, 1)));

        var second = Node(secondName);
        marks.Sync(new[] { second }, controller, (o, n) => n);
        Assert.That(marks.Count, Is.EqualTo(1), "the old object's entry goes");
        Assert.That(marks.TryGetNode(first, out _), Is.False);
        Assert.That(marks.TryGetNode(second, out var node), Is.True);
        Assert.That(marks.TryGetObject(secondName, out var held) ? held : null, Is.SameAs(second));
        Assert.That(controller.Nodes[secondName].Node, Is.SameAs(node), "the mark of the name is the new object's");
        if (secondName != "paddy-1")
            Assert.That(marks.TryGetObject("paddy-1", out _), Is.False,
                "a mark left under the old case finds no object, so the controller's Process removes it");
        else
            Assert.That(controller.Nodes.Count, Is.EqualTo(1));

        marks.Prune(controller);
        Assert.That(marks.Count, Is.EqualTo(1), "the new entry keeps its mark through a prune");
    }
}

/// <summary>Every gathering row of the data, added by a server: each becomes a gathering object with its mastery mark, and the
/// minimap gives it the row's own icon and type (MinimapIcons.InteractRowOf, the table both the live minimap and the field's
/// read).</summary>
[DataFixture]
public class InteractGatheringAddDataTests
{
    [Test]
    [GameData]
    public void EveryGatheringRowAddedByTheServerIsAGatheringNodeWithItsMinimapIcon()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var table = InteractObjectTable.Shared(packs);
        var rows = table.Rows.Where(r => r.Type == InteractObjectMessage.KindGathering).OrderBy(r => r.Id).ToList();
        Assert.That(rows, Is.Not.Empty);
        var host = new LiveInteractObjectsTests.Host();
        var live = new LiveInteractObjects(host, table);
        live.Attach(Array.Empty<FieldEntity>());   // a field that names no gathering entities
        var bad = new List<string>();
        int withIcon = 0;
        foreach (var r in rows)
        {
            string name = "add-" + r.Id;
            live.Apply(new InteractObjectMessage
            {
                Mode = InteractObjectMessage.ModeAdd, Name = name, State = 1, Kind = InteractObjectMessage.KindGathering, RowId = r.Id,
                Model = "MS2InteractMesh", AssetA = "a.nif", AssetB = "b.nif", Scale = 1f,
            });
            var o = live.ByName(name);
            var (icon, type) = MinimapIcons.InteractRowOf(packs, r.Id);
            if (o == null || o.Kind != InteractObjectMessage.KindGathering || !o.HasMasteryMark || type != InteractObjectMessage.KindGathering)
                bad.Add($"{r.Id}: object {(o == null ? "none" : $"kind {o.Kind}")} minimap type {type}");
            if (!string.IsNullOrEmpty(icon)) withIcon++;
        }
        TestContext.WriteLine($"{rows.Count} gathering rows, {withIcon} with a minimap icon");
        Assert.That(bad, Is.Empty);
        Assert.That(live.All.Count, Is.EqualTo(rows.Count));
        Assert.That(withIcon, Is.GreaterThan(0), "the gathering rows name their minimap icons");
    }
}
