using System.Numerics;
using System.Xml.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>CameraMgr's local camera variants: LoadMapLocalTargetCamera (@0x140aec0e0, camera.cpp:1768-1810) builds them
/// from the field's local cameras and the camera/map file's localTargetCamera rows, FUN_140aeb950 (camera.cpp:1728-1764)
/// steps the concert camera button through them and FUN_140aeb920 starts them over.</summary>
public class LocalCameraCycleTests
{
    static LocalCameraSetup Cam(int id, float fov) => new()
    {
        Setting = new LocalCameraSetting(fov, 0, 0, new Vector3(fov, 0, 0), Vector3.Zero), LocalCameraId = id, TargetDistance = 500,
    };

    static LocalTargetCameraFile.Entry Row(int id, float? fov, float? dist = null) => new(id, fov, null, dist, null);

    [Test]
    public void The_first_camera_of_the_id_leads_and_each_row_adds_the_last_one_with_its_values()
    {
        var c = new LocalCameraCycle();
        c.Load(new[] { Cam(5, 30), Cam(6, 31), Cam(5, 32) }, new[] { Row(5, 50), Row(5, null, 900), Row(7, 70) });
        var list = c.Of(5);
        Assert.That(list.Select(s => s.Setting.Fov), Is.EqualTo(new[] { 30f, 50f, 32f }));
        Assert.That(list.Select(s => s.Setting.Position.X), Is.EqualTo(new[] { 30f, 32f, 32f }), "a row copies the last camera of its id");
        Assert.That(list.Select(s => s.TargetDistance), Is.EqualTo(new[] { 500f, 500f, 900f }), "a missing attribute keeps the copy's value");
        Assert.That(c.Of(6), Is.Empty, "no row names it");
        Assert.That(c.Of(7), Is.Empty, "a row whose id names no camera adds nothing");
    }

    [Test]
    public void Next_starts_at_the_second_variant_wraps_to_the_first_and_reset_starts_over()
    {
        var c = new LocalCameraCycle();
        c.Load(new[] { Cam(5, 30) }, new[] { Row(5, 50), Row(5, 60) });
        Assert.That(c.Next(5)?.Setting.Fov, Is.EqualTo(50f));
        Assert.That(c.Next(5)?.Setting.Fov, Is.EqualTo(60f));
        Assert.That(c.Next(5)?.Setting.Fov, Is.EqualTo(30f));
        Assert.That(c.IndexOf(5), Is.EqualTo(0));
        Assert.That(c.Next(5)?.Setting.Fov, Is.EqualTo(50f));
        c.Reset();
        Assert.That(c.IndexOf(5), Is.EqualTo(0));
        Assert.That(c.Next(5)?.Setting.Fov, Is.EqualTo(50f));
        Assert.That(c.Next(9), Is.Null, "an id without variants");
    }

    [Test]
    public void Without_a_row_an_id_has_no_variants()
    {
        var c = new LocalCameraCycle();
        c.Load(new[] { Cam(5, 30) }, Array.Empty<LocalTargetCameraFile.Entry>());
        Assert.That(c.Next(5), Is.Null, "no row: no list");
    }

    [Test]
    public void The_file_reader_skips_a_zero_or_missing_id_and_short_points()
    {
        var rows = LocalTargetCameraFile.Parse(XDocument.Parse(
            "<ms2><localTargetCamera id=\"0\" fov=\"1\"/><localTargetCamera fov=\"2\"/>"
            + "<localTargetCamera id=\"101\" fov=\"50\" rotation=\"10, 20, 30\" targetDistance=\"700\" offsetPosition=\"1,2\"/></ms2>"));
        Assert.That(rows, Has.Count.EqualTo(1));
        Assert.That(rows[0], Is.EqualTo(new LocalTargetCameraFile.Entry(101, 50, new Vector3(10, 20, 30), 700, null)));
        Assert.That(LocalTargetCameraFile.Parse(XDocument.Parse("<root><localTargetCamera id=\"1\"/></root>")), Is.Empty, "not an ms2 root");
    }
}

/// <summary>The concert field (2000064): the restored data's row sets useFileSetting, so the field reads its camera file and its
/// local cameras 101 and 102 get their variants; the GMS2 row leaves it empty (false), so there the file is not read and the
/// camera button finds no variant.</summary>
[DataFixture]
public class LocalCameraCycleDataTests
{
    [Test, GameData]
    public void The_concert_field_has_variants_for_its_two_local_cameras()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var fd = FieldData.FindById(packs, 2000064);
        Assert.That(fd, Is.Not.Null);
        bool kms = packs.Exists("Xml", FieldData.Entry);   // the restored data has the table, GMS2 one row file per map
        Assert.That(fd.Camera.UseFileSetting, Is.EqualTo(kms));
        if (DataSets.Name == "cms2")   // its row asks for the file, which the CMS2 data does not hold: no variants, no error
        {
            Assert.That(packs.Exists("Xml", BossTargetCameraData.EntryOf(2000064)), Is.False);
            Assert.That(LocalTargetCameraFile.Load(packs, fd), Is.Empty);
            return;
        }
        // the file itself is there on both sets
        var file = LocalTargetCameraFile.Parse(Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", BossTargetCameraData.EntryOf(2000064))));
        Assert.That(file.Count(r => r.Id == 101), Is.EqualTo(4));
        Assert.That(file.Count(r => r.Id == 102), Is.EqualTo(4));
        var rows = LocalTargetCameraFile.Load(packs, fd);
        Assert.That(rows, kms ? Is.EqualTo(file) : Is.Empty);
        var map = FieldMap.Load(packs, new FlatLibrary(packs), fd.XBlock);
        var setups = LocalCameraSetup.All(map.Entities);
        var c = new LocalCameraCycle();
        c.Load(setups, rows);
        foreach (int id in new[] { 101, 102 })
        {
            var list = c.Of(id);
            TestContext.Progress.WriteLine($"{(kms ? "restore" : "gms2")} 2000064 camera {id}: {setups.Count(s => s.LocalCameraId == id)} setups, {list.Count} variants");
            Assert.That(setups.Count(s => s.LocalCameraId == id), Is.EqualTo(1), $"camera {id}");
            if (!kms) { Assert.That(list, Is.Empty); Assert.That(c.Next(id), Is.Null); continue; }
            Assert.That(list, Has.Count.EqualTo(5), $"camera {id}: the field's camera then one per row");
            var idRows = rows.Where(r => r.Id == id).ToList();
            for (int i = 0; i < 4; i++)
                if (idRows[i].Fov is { } fov) Assert.That(list[i + 1].Setting.Fov, Is.EqualTo(fov), $"camera {id} row {i}");
        }
    }
}
