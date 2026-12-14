using System.Numerics;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The model of a portal the server spawns (WorldService::RegisterPortal, worldservice_1.cpp:9024-9112) on the data: a sent
/// model name finds its NIF by base name, an unsent one keeps the template's NifAsset (Portal_Type_A's for type 4,
/// MS2RoomEnterPortal's empty for the others), and the registry tells its draw when the portal moves.
/// </summary>
[DataFixture]
public class SpawnedPortalModelTests
{
    /// <summary>A field's registry with its xblock entities attached (none), as the field load does before the packets apply.</summary>
    static LivePortals Registry()
    {
        var portals = new LivePortals(1000, null, null, null);
        portals.Attach(Array.Empty<FieldEntity>());
        return portals;
    }

    static LivePortal Spawned(LivePortals portals, int id, byte type, string model, out FieldPortalMessage msg)
    {
        msg = new FieldPortalMessage
        {
            Mode = 0, Id = id, Type = type, TargetMap = 2000, Visible = true, Enabled = true, Model = model,
            Position = new Vector3(100, 200, 300), Rotation = new Vector3(0, 0, 90), Dimension = new Vector3(200, 200, 250),
        };
        portals.Apply(msg);
        return portals.All.Single(p => p.Id == id);
    }

    [Test, GameData]
    public void ASentModelNameFindsItsEffectNif()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var p = Spawned(Registry(), 7, 3, "Eff_Com_Portal_E", out _);
        Assert.That(SpawnedPortalModel.Draws(p), Is.True);
        var (archive, entry) = SpawnedPortalModel.Resolve(packs, null, null, p);
        Assert.That(archive, Is.EqualTo("Resource/Model/Effect"));
        Assert.That(entry, Does.EndWith("/Eff_Com_Portal_E.nif").IgnoreCase);
    }

    [Test, GameData]
    public void AnUnsentModelKeepsTheTemplateNifAsset()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var flats = new FlatLibrary(packs);
        var assets = AssetIndex.For(packs);
        var portals = Registry();
        var typeA = Spawned(portals, 8, 4, "", out _);
        var (archive, entry) = SpawnedPortalModel.Resolve(packs, flats, assets, typeA);
        Assert.That(archive, Does.StartWith("Resource/Model/"));
        Assert.That(entry, Does.EndWith(".nif").IgnoreCase);
        var room = Spawned(portals, 9, 3, "", out _);
        Assert.That(SpawnedPortalModel.Resolve(packs, flats, assets, room), Is.EqualTo(((string)null, (string)null)));
        Assert.That(SpawnedPortalModel.Resolve(packs, flats, assets, Spawned(portals, 10, 3, "NoSuchPortalModel", out _)),
            Is.EqualTo(((string)null, (string)null)));
    }

    [Test]
    public void AMoveTellsTheDraw()
    {
        var portals = Registry();
        var p = Spawned(portals, 11, 3, "Eff_Com_Portal_E", out _);
        var moved = new List<LivePortal>();
        portals.Moved += moved.Add;
        portals.Apply(new FieldPortalMessage { Mode = 3, Id = 11, Position = new Vector3(5, 6, 7), Rotation = new Vector3(0, 0, 45) });
        Assert.That(moved, Is.EqualTo(new[] { p }));
        Assert.That((p.Position.X, p.Position.Y, p.Position.Z, p.Rotation.Z), Is.EqualTo((5.0, 6.0, 7.0, 45.0)));
    }
}
