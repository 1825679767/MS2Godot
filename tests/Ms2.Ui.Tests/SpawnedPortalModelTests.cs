using System.Numerics;
using System.Text;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The model of a portal the server spawns (WorldService::RegisterPortal, worldservice_1.cpp:9024-9112) on the data: a sent
/// model name finds its NIF by base name, an unsent one keeps the template's NifAsset (Portal_Type_A's for type 4,
/// MS2RoomEnterPortal's empty for the others), the registry tells its draw when the portal moves, and CPortal::FUN_14169c280 /
/// ApplyMinimapTexture (@0x14169c280 / @0x14169ba90, portal.cpp:198-240, 301-319; GMS2 @0x140bc6140 / @0x140bc5b60) resolves
/// the target field's minimap image to replace Theme_Image_Plane's base map.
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

    static LivePortal Spawned(LivePortals portals, int id, byte type, string model, out FieldPortalMessage msg,
        int targetMap = 2000, string ownerName = "")
    {
        msg = new FieldPortalMessage
        {
            Mode = 0, Id = id, Type = type, TargetMap = targetMap, Visible = true, Enabled = true, Model = model,
            OwnerName = ownerName,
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

    [Test]
    public void AppliesMinimapTextureMatchesClientTypeAndTipRule()
    {
        Assert.That(SpawnedPortalModel.AppliesMinimapTexture((LivePortal)null), Is.False);
        for (byte type = 0; type <= 20; type++)
        {
            bool expectEmpty = type == 6;
            bool expectNamed = type is 6 or 3 or 0x10;
            Assert.That(SpawnedPortalModel.AppliesMinimapTexture(type, ""), Is.EqualTo(expectEmpty), $"type {type} empty tip");
            Assert.That(SpawnedPortalModel.AppliesMinimapTexture(type, null), Is.EqualTo(expectEmpty), $"type {type} null tip");
            Assert.That(SpawnedPortalModel.AppliesMinimapTexture(type, "Host"), Is.EqualTo(expectNamed), $"type {type} named tip");
        }
    }

    [Test]
    public void ScaleMatchesClientTypeRule()
    {
        Assert.That(SpawnedPortalModel.Scale((LivePortal)null), Is.EqualTo(1f));
        for (byte type = 0; type <= 20; type++)
            Assert.That(SpawnedPortalModel.Scale(type), Is.EqualTo(type == 0x10 ? 1.5f : 1f), $"type {type}");
        var portals = Registry();
        Assert.That(SpawnedPortalModel.Scale(Spawned(portals, 30, 0x10, "Eff_Com_Portal_E", out _)), Is.EqualTo(1.5f));
        Assert.That(SpawnedPortalModel.Scale(Spawned(portals, 31, 6, "Eff_Com_Portal_E_Quest", out _)), Is.EqualTo(1f));
        Assert.That(SpawnedPortalModel.Scale(Spawned(portals, 32, 3, "Eff_Com_Portal_E", out _)), Is.EqualTo(1f));
    }

    [Test, GameData]
    public void QuestAndNamedEventPortalsResolveTargetMinimapImage()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var portals = Registry();

        // Centura Cave quest portal -> Picchu Picchu Gardens (2000095)
        var questPortal = Spawned(portals, 20, 6, "Eff_Com_Portal_E_Quest", out _, targetMap: 2000095);
        var qEntry = SpawnedPortalModel.ResolveMinimapImage(packs, questPortal);
        Assert.That(qEntry, Is.EqualTo("map/minimap/02000095.dds"));
        Assert.That(packs.Exists(SpawnedPortalModel.ImageArchive, qEntry), Is.True);
        var dds = packs.Read(SpawnedPortalModel.ImageArchive, qEntry);
        Assert.That(dds.Length, Is.GreaterThanOrEqualTo(128));
        Assert.That(Encoding.ASCII.GetString(dds, 0, 4), Is.EqualTo("DDS "));

        // Event portal (type 3) and home OX portal (type 0x10): swap only when m_strTip (OwnerName) is non-empty
        var unnamedEvent = Spawned(portals, 21, 3, "Eff_Com_Portal_E", out _, targetMap: 2000095, ownerName: "");
        Assert.That(SpawnedPortalModel.ResolveMinimapImage(packs, unnamedEvent), Is.Null);
        var namedEvent = Spawned(portals, 22, 3, "Eff_Com_Portal_E", out _, targetMap: 2000095, ownerName: "Host");
        Assert.That(SpawnedPortalModel.ResolveMinimapImage(packs, namedEvent), Is.EqualTo("map/minimap/02000095.dds"));
        var unnamedOx = Spawned(portals, 23, 0x10, "Eff_Com_Portal_E", out _, targetMap: 2000001, ownerName: "");
        Assert.That(SpawnedPortalModel.ResolveMinimapImage(packs, unnamedOx), Is.Null);
        var namedOx = Spawned(portals, 24, 0x10, "Eff_Com_Portal_E", out _, targetMap: 2000001, ownerName: "Host");
        // Tria's minimap image is the one its map block names: 02000001.dds on the KMS data, a holiday variant on the later GMS2 build
        var triaImage = MinimapInfo.Parse(MapXBlock.Load(packs, FieldData.XBlockOf(packs, 2000001))).ImageEntry;
        Assert.That(triaImage, Does.StartWith("map/minimap/02000001"));
        Assert.That(packs.Exists(SpawnedPortalModel.ImageArchive, triaImage), Is.True);
        Assert.That(SpawnedPortalModel.ResolveMinimapImage(packs, namedOx), Is.EqualTo(triaImage));

        // Unknown target map or target 0 leaves the texture unchanged (null)
        var noTarget = Spawned(portals, 25, 6, "Eff_Com_Portal_E_Quest", out _, targetMap: 0);
        Assert.That(SpawnedPortalModel.ResolveMinimapImage(packs, noTarget), Is.Null);
        var missingMap = Spawned(portals, 26, 6, "Eff_Com_Portal_E_Quest", out _, targetMap: 99999999);
        Assert.That(SpawnedPortalModel.ResolveMinimapImage(packs, missingMap), Is.Null);
    }

    [Test, GameData]
    public void EveryQuestSummonPortalWithFieldDataResolvesMinimapImage()
    {
        var packs = TestData.Packs(DataSets.Dir());
        int total = 0, withFieldData = 0, resolved = 0;
        var unresolved = new List<string>();

        foreach (var entry in packs.List("Xml").Where(x => x.StartsWith("quest/", StringComparison.OrdinalIgnoreCase) && x.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
        {
            var xml = Encoding.UTF8.GetString(packs.Read("Xml", entry));
            if (!xml.Contains("summonPortal", StringComparison.OrdinalIgnoreCase)) continue;
            var doc = XDocument.Parse(xml);
            foreach (var sp in doc.Descendants("summonPortal"))
            {
                int mapId = (int?)sp.Attribute("fieldID") ?? (int?)sp.Attribute("mapID") ?? 0;
                if (mapId == 0) continue;
                total++;
                string xblock = FieldData.XBlockOf(packs, mapId);
                Assert.That(xblock, Is.EqualTo(FieldData.FindById(packs, mapId)?.XBlock), $"{entry} -> {mapId}: XBlockOf mismatch");
                if (string.IsNullOrEmpty(xblock)) continue;
                withFieldData++;
                var mm = SpawnedPortalModel.ResolveMinimapImage(packs, mapId);
                if (mm == null || mm.Contains("item_box_test", StringComparison.OrdinalIgnoreCase))
                    unresolved.Add($"{entry} -> {mapId}");
                else
                    resolved++;
            }
        }

        Assert.That(total, Is.GreaterThan(100));
        Assert.That(withFieldData, Is.GreaterThan(100));
        Assert.That(unresolved, Is.Empty, $"Quest summonPortal targets missing minimap image ({resolved}/{withFieldData})");
    }
}
