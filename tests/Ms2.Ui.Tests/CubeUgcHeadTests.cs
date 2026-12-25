using System.Numerics;
using System.Xml.Linq;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2Godot.Tests;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Behaviour and 0-byte per-frame allocation tests for Item 2: UICubeUGCHead (0x4e63; uicubeugchead.cpp:34-184)
/// floating over trigger-tool and trigger-controlled UGC cubes while the trigger editor (0x4e6b) is open.
/// </summary>
[DataFixture]
public class CubeUgcHeadTests
{
    static readonly PerDataSet<(PackSet, MovieSource)> dataBySet = new();

    static (PackSet, MovieSource) Data()
    {
        if (dataBySet.Value.Item1 == null)
        {
            var p = TestData.Packs(DataSets.Dir());
            dataBySet.Value = (p, TestData.Movies(p));
        }
        return dataBySet.Value;
    }

    static IEnumerable<TestCaseData> Sets()
    {
        yield return DataSets.Name != "gms2" ? new TestCaseData("restore").SetName("Restore") : new TestCaseData("gms2").SetName("Gms2");
    }

    static ObjectData TriggerToolObj() => ObjectData.Parse(XDocument.Parse(
        """<ms2><FunctionCube ControlType="FunctionUI" UseUiFunction="TriggerTool" /></ms2>"""), 100);

    static ObjectData TriggerControlledObj() => ObjectData.Parse(XDocument.Parse(
        """<ms2><FunctionCube ControlType="Switch" enableTriggerControl="1" /></ms2>"""), 101);

    static ObjectData PlainObj() => ObjectData.Parse(XDocument.Parse(
        """<ms2><FunctionCube ControlType="Switch" /></ms2>"""), 102);

    [Test]
    public void TracksOnlyTriggerEligibleCubesAndGatesVisibilityOnTriggerEditor()
    {
        var map = new CubeCellMap
        {
            InstallObjectOf = id => id switch
            {
                50400010 => (100, TriggerToolObj()),
                50400011 => (101, TriggerControlledObj()),
                50400012 => (102, PlainObj()),
                _ => null,
            },
        };
        using var heads = new CubeUgcHeads(map, id => $"Cube{id}", _ => null);

        map.Apply(new ResponseCubePlace(ResponseCubePlace.ModePlace, 0, 0, Cell: CubeCell.Key(1, 0, 0), Item: new CubeItemInfo { ItemId = 50400010 }), _ => true);
        map.Apply(new ResponseCubePlace(ResponseCubePlace.ModePlace, 0, 0, Cell: CubeCell.Key(2, 0, 0), Item: new CubeItemInfo { ItemId = 50400011 }), _ => true);
        map.Apply(new ResponseCubePlace(ResponseCubePlace.ModePlace, 0, 0, Cell: CubeCell.Key(3, 0, 0), Item: new CubeItemInfo { ItemId = 50400012 }), _ => true);

        Assert.That(heads.Count, Is.EqualTo(2), "plain cube without TriggerTool or EnableTriggerControl gets no head");

        var toolHead = heads.Find(CubeCell.Key(1, 0, 0));
        var ctrlHead = heads.Find(CubeCell.Key(2, 0, 0));
        Assert.That(toolHead, Is.Not.Null);
        Assert.That(ctrlHead, Is.Not.Null);
        Assert.That(toolHead!.FontColor, Is.EqualTo(CubeUgcHead.TriggerToolColor));
        Assert.That(ctrlHead!.FontColor, Is.EqualTo(CubeUgcHead.TriggerControlColor));
        Assert.That(toolHead.IdText, Is.EqualTo($"ID:{CubeCell.Key(1, 0, 0)}"));

        CubeUgcHeadProject project = (Vector3 w, out float sx, out float sy) => { sx = w.X + 10f; sy = w.Y + 20f; return true; };

        // Trigger editor closed -> hidden
        heads.TickAll(triggerEditorOpen: false, debugUi: false, project, 1f);
        Assert.That((toolHead.Visible, ctrlHead.Visible), Is.EqualTo((false, false)));

        // Trigger editor open -> visible and positioned
        heads.TickAll(triggerEditorOpen: true, debugUi: false, project, 1.5f);
        Assert.That((toolHead.Visible, ctrlHead.Visible), Is.EqualTo((true, true)));
        Assert.That(toolHead.ScreenX, Is.EqualTo((150f + 10f) * 1.5f).Within(1e-3f));

        // Allocation guard: 1000 frames of TickAll allocate 0 bytes
        long bytes = Alloc.Least(() =>
        {
            for (int i = 0; i < 1000; i++)
                heads.TickAll(triggerEditorOpen: true, debugUi: false, project, 1.0f);
        });
        Assert.That(bytes, Is.EqualTo(0), "CubeUgcHeads.TickAll must allocate 0 bytes per frame");

        // Removing cube removes head
        map.RemoveCube(CubeCell.Key(1, 0, 0));
        Assert.That(heads.Count, Is.EqualTo(1));
        Assert.That(heads.Find(CubeCell.Key(1, 0, 0)), Is.Null);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void MovieControllerSyncFramePlacesDisplayObjectWithZeroAllocation(string set)
    {
        var (packs, src) = Data();
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var head = new CubeUgcHead(0x010203, new Vector3(150f, 300f, 150f), "TriggerCube", 100, isTriggerTool: true, isTriggerControl: false);
        head.Show(0x010203);
        var ctrl = new CubeUgcHeadController(head);
        var (rt, p) = src.Open(ctrl.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, ctrl, model);
        Assert.That(host.Load(), Is.True, ctrl.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 20; i++) p.Tick();

        float offset = 0f;
        CubeUgcHeadProject project = (Vector3 _, out float sx, out float sy) => { sx = 200f + offset; sy = 150f + offset; return true; };

        // First frame flushes ApplyData (setData/setFontSize/setFontColor) and places
        ctrl.SyncFrame(triggerEditorOpen: true, debugUi: false, project, 1f);
        Assert.That(head.Dirty, Is.False);
        Assert.That(head.Visible, Is.True);
        var disp = host.Entity as Ms2.Avm2.Flash.AsDisplayObject;
        Assert.That(disp, Is.Not.Null);
        Assert.That(disp!.visible, Is.True);
        Assert.That(disp.x, Is.EqualTo(200.0).Within(0.5));
        Assert.That(disp.y, Is.EqualTo(150.0).Within(0.5));

        // Steady-state per-frame placement with changing screen coordinates must allocate 0 bytes
        long bytes = Alloc.Least(() =>
        {
            for (int i = 0; i < 1000; i++)
            {
                offset = i * 0.25f;
                ctrl.SyncFrame(triggerEditorOpen: true, debugUi: false, project, 1f);
            }
        });
        Assert.That(bytes, Is.EqualTo(0), "CubeUgcHeadController.SyncFrame must allocate 0 bytes per frame on " + set);

        // Closing trigger editor hides the movie
        ctrl.SyncFrame(triggerEditorOpen: false, debugUi: false, project, 1f);
        Assert.That(disp.visible, Is.False);
    }
}
