using System;
using System.Collections.Generic;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The UGC cube look (CubeLooks): DownloadCubeLook's gate and type 2 load (@0x1418845a0, ugcmanager_4.cpp:1682-1711), one load
/// per key with the asking entities merged (CUgcDownloadCube::AddProxy) and handed back on success (ProcessResult @0x141870220),
/// FindMeshByName's mesh (@0x141423480) and the file's zlib stream of a DDS (CUgcCompress::Decompress).
/// </summary>
[DataFixture]
public class CubeLooksTests
{
    const string Key = "item/ms2/01/50200399/7001.m2u";

    static CubeItemInfo Item(long uid = 7001, string url = Key, int itemId = 50200399) =>
        new() { ItemId = itemId, Look = new UgcLook { Uid = uid, Url = url } };

    [Test]
    public void OnlyAnUploadedLookWithAUrlHasAKey()
    {
        Assert.That(CubeLooks.KeyOf(Item()), Is.EqualTo(Key));
        Assert.That(CubeLooks.KeyOf(Item(uid: 0)), Is.Null, "no uid: no uploaded look (FUN_1408b3860)");
        Assert.That(CubeLooks.KeyOf(Item(url: "")), Is.Null, "an empty url is not loaded (DownloadCubeLook)");
        Assert.That(CubeLooks.KeyOf(Item(itemId: 0)), Is.Null);
        Assert.That(CubeLooks.KeyOf(new CubeItemInfo { ItemId = 50200399 }), Is.Null, "no look");
        Assert.That(CubeLooks.KeyOf((CubeItemInfo)null), Is.Null);
    }

    [Test]
    public void OnlyATypeOneRideWithAnUploadedLookAndUrlHasAKey()
    {
        const string rideKey = "item/ms2/01/50600045/9001.m2u";
        RideOnAction Ride(byte type = 1, int itemId = 50600045, long uid = 9001, string url = rideKey) =>
            new(type, 50600045, 500, false, itemId, 77, 0, 0, new UgcLook { Uid = uid, Url = url });
        Assert.That(CubeLooks.RideeDownloadKind, Is.EqualTo(7));
        Assert.That(CubeLooks.KeyOf(Ride()), Is.EqualTo(rideKey));
        Assert.That(CubeLooks.KeyOf(Ride(type: 0)), Is.Null, "type 0 is not RideOnActionUseItem");
        Assert.That(CubeLooks.KeyOf(Ride(type: 2)), Is.Null, "type 2 is a battle mount");
        Assert.That(CubeLooks.KeyOf(Ride(itemId: 0)), Is.Null, "RideeItemInfo::IsValid requires item id != 0");
        Assert.That(CubeLooks.KeyOf(Ride(uid: 0)), Is.Null, "RideeItemInfo::IsValid requires look uid != 0");
        Assert.That(CubeLooks.KeyOf(Ride(url: "")), Is.Null, "DownloadRideeLook requires non-empty url");
        Assert.That(CubeLooks.KeyOf(new RideOnAction(1, 50600045, 500, false, 50600045, 77, 0, 0, null)), Is.Null);
        Assert.That(CubeLooks.KeyOf((RideOnAction)null), Is.Null);
    }

    [Test]
    public void TheFileIsKeptUnderTheKeysNameAndFetchedFromTheHost()
    {
        var looks = new CubeLooks { Host = "http://web" };
        Assert.That(CubeLooks.FileName(Key), Is.EqualTo("ms201_50200399_7001.m2u"));
        Assert.That(looks.DownloadUrl(Key), Is.EqualTo("http://web/" + Key));
    }

    [Test]
    public void AKeyLoadsOnceWithEveryEntityThatAskedAndOnlyASuccessHandsThemBack()
    {
        var looks = new CubeLooks { Host = "http://web", Exists = n => n == "ms201_50200399_7001.m2u" };
        var asked = new List<(string, string, string, bool)>();
        var ready = new List<(string, long[])>();
        looks.DownloadRequested += (k, u, n, local) => asked.Add((k, u, n, local));
        looks.Ready += (k, ids) => ready.Add((k, new List<long>(ids).ToArray()));
        looks.Download(Key, 12);
        looks.Download(Key, 0);
        looks.Download(Key, 12);
        Assert.That(asked, Is.EqualTo(new[] { (Key, "http://web/" + Key, "ms201_50200399_7001.m2u", true) }), "one load; the file is there");
        Assert.That(looks.Pending(Key), Is.True);
        looks.Downloaded(Key, ok: true);
        Assert.That(ready, Has.Count.EqualTo(1));
        Assert.That(ready[0].Item1, Is.EqualTo(Key));
        Assert.That(ready[0].Item2, Is.EqualTo(new long[] { 12, 0 }), "the cube and the guide (entity 0), once each");
        Assert.That(looks.Pending(Key), Is.False);

        looks.Download(Key, 5);
        looks.Downloaded(Key, ok: false);
        Assert.That(ready, Has.Count.EqualTo(1), "a failed load hands nothing back");
        looks.Download(Key, 5);
        Assert.That(asked, Has.Count.EqualTo(3), "and the key can be asked for again");
        Assert.That(asked[2].Item4, Is.True);

        looks.Download("", 1);
        looks.Download(null, 1);
        Assert.That(asked, Has.Count.EqualTo(3), "no key, no load");
    }

    static byte[] Dds(int w, int h)
    {
        int blocks = Math.Max(1, w / 4) * Math.Max(1, h / 4);
        return UgcUploadFormat.BuildDds(w, h, 1, dxt5: true, new byte[blocks * 16]);
    }

    [Test]
    public void ALookFileIsAZlibStreamOfADds()
    {
        var dds = Dds(UgcUploadFormat.ItemTextureSize, UgcUploadFormat.ItemTextureSize);
        var file = UgcUploadFormat.CompressZlib(dds);
        Assert.That(CubeLooks.LookDds(file), Is.EqualTo(dds));
        Assert.That(CubeLooks.LookDds(dds), Is.Null, "a bare DDS is not the download's file");
        Assert.That(CubeLooks.LookDds(UgcUploadFormat.CompressZlib(new byte[200])), Is.Null, "not a DDS");
        Assert.That(CubeLooks.LookDds(UgcUploadFormat.CompressZlib(Dds(64, 64)), maxSide: 32), Is.Null, "too large a side");
        Assert.That(CubeLooks.Inflate(UgcUploadFormat.CompressZlib(new byte[5000]), cap: 4096), Is.Null, "inflates past the cap");
        var bad = (byte[])file.Clone();
        bad[^1] ^= 0xff;
        Assert.That(CubeLooks.LookDds(bad), Is.Null, "a wrong adler32 (uncompress: Z_DATA_ERROR)");
        Assert.That(CubeLooks.LookDds(file[..(file.Length / 2)]), Is.Null, "a cut stream (Z_BUF_ERROR)");
        Assert.That(CubeLooks.LookDds(null), Is.Null);
    }

    static ModelData Model()
    {
        var md = new ModelData();
        md.Bones.Add(new ModelBone { Name = "Scene Root", FileName = "Scene Root", Block = 1 });
        md.Bones.Add(new ModelBone { Name = "Sofa", FileName = "Sofa", Parent = 0, Block = 2 });
        md.Bones.Add(new ModelBone { Name = "UGC", FileName = "UGC", Parent = 0, Block = 3 });
        md.Meshes.Add(new ModelMesh { Name = "Frame", FileName = "Frame", ParentBone = 0, NodeParent = 1 });
        md.Meshes.Add(new ModelMesh { Name = "Sofa:0", FileName = "Sofa:0", ParentBone = 1, NodeParent = 2 });
        md.Meshes.Add(new ModelMesh { Name = "Sofa:1", FileName = "Sofa:1", ParentBone = 1, NodeParent = 2 });
        md.Meshes.Add(new ModelMesh { Name = "Cushion", FileName = "Cushion", ParentBone = 0, NodeParent = 1 });
        md.Meshes.Add(new ModelMesh { Name = "Body", FileName = "Editable Mesh", Skinned = true, NodeParent = 3 });
        return md;
    }

    [Test]
    public void TheLookMeshIsTheNamedMeshOrTheNamedNodesFirstMesh()
    {
        var md = Model();
        Assert.That(CubeLooks.MeshOf(md, "Cushion"), Is.SameAs(md.Meshes[3]), "a mesh of the name");
        Assert.That(CubeLooks.MeshOf(md, "Sofa"), Is.SameAs(md.Meshes[1]), "a node: its child 0");
        Assert.That(CubeLooks.MeshOf(md, "Scene Root"), Is.SameAs(md.Meshes[0]));
        Assert.That(CubeLooks.MeshOf(md, "UGC"), Is.SameAs(md.Meshes[4]), "a skinned mesh under the node (no bone parent)");
        Assert.That(CubeLooks.MeshOf(md, "Lamp"), Is.Null);
        Assert.That(CubeLooks.MeshOf(md, ""), Is.Null);
        Assert.That(CubeLooks.MeshOf(null, "Sofa"), Is.Null);
    }

    /// <summary>Every furnishing or vehicle item (50xxxxxx) with a &lt;ucc mesh&gt; and an install model: the model has the look's mesh,
    /// and that mesh has a base map for the look's decal to go over.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void EveryDesignableFurnishingItemHasItsLookMesh(string env)
    {
        var nx = CoupleEmotionTableTests.NifXmlPath();
        if (nx == null) Assert.Ignore("MS2_NIFXML is not set and external/nifxml is not checked out");
        var spec = new NifSpec(nx);
        using var packs = new PackSet(DataSets.Dir());
        var items = new ItemDataTable(packs);
        int found = 0;
        var bad = new List<string>();
        for (int id = 50000000; id < 51000000; id++)
        {
            if (items.Get(id) is not { HasCubeTextureMesh: true } d || string.IsNullOrEmpty(d.InstallAsset)) continue;
            if (ItemData.ModelPackEntry(d.InstallAsset) is not var (pack, file)) continue;
            string entry = packs.Exists(pack, file.ToLowerInvariant()) ? file.ToLowerInvariant() : packs.FindByFileName(pack, System.IO.Path.GetFileName(file));
            if (entry == null) continue;
            found++;
            var md = ModelData.Load(NifFile.Load(spec, packs.Read(pack, entry)));
            var mesh = CubeLooks.MeshOf(md, d.UccMesh);
            if (mesh == null) bad.Add($"{id} {d.UccMesh}: no mesh");
            else if (!mesh.Textures.ContainsKey("base")) bad.Add($"{id} {d.UccMesh}: {mesh.Name} has no base map");
        }
        TestContext.Out.WriteLine($"{env}: {found} designable furnishing items with a model");
        Assert.That(found, Is.GreaterThan(0));
        Assert.That(bad, Is.Empty);
    }

    /// <summary>Every designable ride item (Type 9 with &lt;ucc mesh&gt;) across the whole data set: its riding row exists,
    /// its mount KFM/NIF loads, CubeLooks.MeshOf resolves the &lt;ucc mesh&gt; (CUgcManager::FUN_141887810 -> FindMeshByName),
    /// and that mesh has a base map for the UGC look's decal stage.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void EveryDesignableRideItemHasItsLookMesh(string env)
    {
        var nx = CoupleEmotionTableTests.NifXmlPath();
        if (nx == null) Assert.Ignore("MS2_NIFXML is not set and external/nifxml is not checked out");
        var spec = new NifSpec(nx);
        var packs = TestData.Packs(DataSets.Dir());
        var items = new ItemDataTable(packs);
        var archives = new[] { "Resource/Model/Npc", "Resource/Model/Map", "Resource/Model/Item", "Resource/Model/Effect" };
        var ids = new HashSet<int>();
        foreach (var e in packs.List("Xml"))
        {
            if (e.StartsWith("itemdata/", StringComparison.Ordinal) && e.EndsWith(".xml", StringComparison.Ordinal))
            {
                foreach (var it in Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", e)).Root.Elements("item"))
                    if (int.TryParse((string)it.Attribute("id"), out int id)) ids.Add(id);
            }
            else if (e.StartsWith("item/", StringComparison.Ordinal) && e.EndsWith(".xml", StringComparison.Ordinal))
            {
                if (int.TryParse(e[(e.LastIndexOf('/') + 1)..^4], out int id)) ids.Add(id);
            }
        }
        int found = 0;
        var bad = new List<string>();
        foreach (int id in ids)
        {
            if (items.Get(id) is not { Type: 9, HasCubeTextureMesh: true } d) continue;
            found++;
            string rpath = $"riding/{d.RideeId:D8}.xml";
            if (d.RideeId == 0 || !packs.Exists("Xml", rpath)) { bad.Add($"{id}: missing riding row {d.RideeId}"); continue; }
            var basic = Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", rpath)).Root.Element("riding")?.Element("basic");
            var kfms = new[] { (string)basic?.Attribute("kfm") ?? "", (string)basic?.Attribute("kfm2") ?? "" }
                .Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (kfms.Count == 0) { bad.Add($"{id}: riding {d.RideeId} has no kfm"); continue; }
            foreach (var kname in kfms)
            {
                string arc = null, kfmEntry = null;
                foreach (var a in archives)
                    if (packs.FindByFileName(a, kname.ToLowerInvariant() + ".kfm") is { } hit) { arc = a; kfmEntry = hit; break; }
                if (kfmEntry == null) { bad.Add($"{id}: kfm {kname} not found"); continue; }
                var kfm = KfmFile.Load(packs, arc, kfmEntry);
                string nif = KfmFile.Resolve(kfmEntry, kfm.Nif);
                if (!nif.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)) nif += ".nif";
                var md = ModelData.Load(NifFile.Load(spec, packs.Read(arc, nif)));
                var mesh = CubeLooks.MeshOf(md, d.UccMesh);
                if (mesh == null) bad.Add($"{id} {kname} {d.UccMesh}: no look mesh");
                else if (!mesh.Textures.ContainsKey("base")) bad.Add($"{id} {kname} {d.UccMesh}: {mesh.Name} has no base map");
            }
        }
        TestContext.Out.WriteLine($"{env}: {found} designable ride items checked");
        Assert.That(found, Is.GreaterThanOrEqualTo(10));
        Assert.That(bad, Is.Empty);
    }
}
