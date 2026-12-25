using Ms2.Avm2.Flash;
using System.Numerics;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The notice cube: its text on the placed cube (CreateCube's spNotice, OnHomeAction 12/0), the sign over it
/// (UIUGCCubeNoticePopup shown by CubeMapInformationService::FUN_1410c8e40) and its edit box (UIUGCCubeNoticeDialog, 12/1),
/// the movies run by their own ActionScript on the restored data (MS2_DATA) and the GMS2 data (MS2_GMS2_DATA).
/// </summary>
[DataFixture]
public class UgcCubeNoticeTests
{
    static ObjectData Obj(string attrs, string inner = "") =>
        ObjectData.Parse(XDocument.Parse($"<ms2><FunctionCube {attrs}>{inner}</FunctionCube></ms2>"), 1);

    static readonly ObjectData NoticeObj = Obj("ControlType=\"Notice\" DefaultState=\"1\"", "<noticePopup type=\"Board\"/>");
    static readonly ObjectData NoticeOff = Obj("ControlType=\"Notice\" DefaultState=\"0\"");
    const int NoticeItem = 50400001, OffItem = 50400002;

    static int K(int x) => CubeCell.Key(x, 0, 0);

    sealed class Rig
    {
        public readonly CubeCellMap Map = new()
        {
            InstallObjectOf = id => id == NoticeItem ? (5, NoticeObj) : id == OffItem ? (5, NoticeOff) : null,
        };
        public readonly CubeNotices Notices;
        public readonly List<string> Calls = new();
        public Rig()
        {
            Notices = new CubeNotices(Map);
            Notices.Opened = (key, p) =>
            {
                p.SetTextCall = (t, s) => Calls.Add($"{key} setText {t}|{s}");
                p.SetShowCall = on => Calls.Add($"{key} setShow {on}");
                p.OnLoaded();   // the movie loads at once here
            };
        }
        public bool Place(int x, int item, string text, byte type) =>
            Map.Apply(new ResponseCubePlace(ResponseCubePlace.ModePlace, 0, 0, Cell: x & 0xff, Item: new CubeItemInfo { ItemId = item },
                NoticeText: text, NoticeType: type), _ => true);
    }

    [Test]
    public void ThePlacedCubeKeepsItsNoticeUntilItLeavesAndSetNoticeNeedsACube()
    {
        var r = new Rig();
        Assert.That(r.Place(0, NoticeItem, "hello", 2), Is.True);
        Assert.That(r.Map.NoticeOf(K(0)), Is.EqualTo(new CubeNotice("hello", 2)));
        Assert.That(r.Map.Functions.All.Single().CellKey, Is.EqualTo(K(0)));
        var set = new List<int>();
        r.Map.NoticeSet += set.Add;
        Assert.That(r.Map.SetNotice(K(0), "bye", 3), Is.True);
        Assert.That((r.Map.NoticeOf(K(0)), set.Single()), Is.EqualTo((new CubeNotice("bye", 3), K(0))));
        Assert.That(r.Map.SetNotice(K(5), "none", 1), Is.False, "no cube at the key (the client would read a null cube)");
        Assert.That(r.Map.RemoveCube(K(0)), Is.True);
        Assert.That(r.Map.NoticeOf(K(0)), Is.Null, "the removed cube's notice goes with it");
        Assert.That(r.Place(1, NoticeItem, null, 0), Is.True);
        Assert.That(r.Map.NoticeOf(K(1)), Is.Null, "an answer without the notice flag places a cube without one");
    }

    [Test]
    public void TheSignShowsWithinItsTypeRadiusAndHidesOutsideIt()
    {
        var r = new Rig();
        r.Place(0, NoticeItem, "hello", 2);   // radius 150 × 1.5 = 225
        var cube = r.Map.Functions.All.Single();
        r.Notices.Tick(cube.Position + new Vector3(230, 0, 0));
        Assert.That((r.Notices.Count, r.Calls.Count), Is.EqualTo((0, 0)), "outside 225: nothing made");
        r.Notices.Tick(cube.Position + new Vector3(220, 0, 0));
        Assert.That(r.Calls, Is.EqualTo(new[] { $"{K(0)} setText Board|hello", $"{K(0)} setShow True" }));
        var p = r.Notices.Of(K(0));
        Assert.That((p.Point, p.Shown, p.HidePending, p.On), Is.EqualTo((cube.Position + new Vector3(0, 0, 150), true, true, true)));
        r.Notices.Tick(cube.Position + new Vector3(220, 0, 0));
        Assert.That(r.Calls.Count, Is.EqualTo(2), "still in range: no new show");
        r.Notices.Tick(cube.Position + new Vector3(400, 0, 0));
        Assert.That(r.Calls[2], Is.EqualTo($"{K(0)} setShow False"));
        r.Notices.Tick(null);
        Assert.That(r.Calls.Count, Is.EqualTo(3), "no local player: nothing runs");
        r.Notices.Tick(cube.Position);
        Assert.That(r.Calls.Skip(3), Is.EqualTo(new[] { $"{K(0)} setText Board|hello", $"{K(0)} setShow True" }), "the same popup shows again");
        Assert.That(r.Notices.Count, Is.EqualTo(1));
        r.Map.RemoveCube(K(0));
        Assert.That((r.Notices.Count, p.Closed), Is.EqualTo((0, true)), "the cube's removal closes its sign");
    }

    [Test]
    public void ANewTextHidesTheSignAndTheNextFrameShowsIt()
    {
        var r = new Rig();
        r.Place(0, NoticeItem, "hello", 2);
        var at = r.Map.Functions.All.Single().Position;
        r.Notices.Tick(at);
        r.Calls.Clear();
        r.Map.SetNotice(K(0), "news", 2);
        Assert.That(r.Calls, Is.EqualTo(new[] { $"{K(0)} setShow False" }), "RemoveFunctionCubeObject hides it");
        Assert.That(r.Notices.IsShown(K(0)), Is.False);
        r.Notices.Tick(at);
        Assert.That(r.Calls.Skip(1), Is.EqualTo(new[] { $"{K(0)} setText Board|news", $"{K(0)} setShow True" }));
    }

    /// <summary>A home's texts come before the own FieldAddUser: the cubes are in, no viewer is, and the sign shows at the viewer's
    /// first frame.</summary>
    [Test]
    public void ATextSetBeforeTheLocalPlayerComesShowsWithTheFirstViewer()
    {
        var r = new Rig();
        r.Place(0, NoticeItem, null, 0);
        r.Notices.Tick(null);
        Assert.That(r.Map.SetNotice(K(0), "hello", 2), Is.True);
        r.Notices.Tick(null);
        Assert.That(r.Calls, Is.Empty, "no local player yet");
        r.Notices.Tick(r.Map.Functions.All.Single().Position);
        Assert.That(r.Calls, Is.EqualTo(new[] { $"{K(0)} setText Board|hello", $"{K(0)} setShow True" }));
    }

    [Test]
    public void OnlyStateOneCubesWithANonEmptyTextShow()
    {
        var r = new Rig();
        r.Place(0, OffItem, "off", 5);
        r.Place(1, NoticeItem, "", 5);
        r.Place(2, NoticeItem, "far", 0);   // type 0: a negative radius, never
        r.Notices.Tick(new Vector3(0, 0, 0));
        Assert.That((r.Notices.Count, r.Calls.Count), Is.EqualTo((0, 0)));
    }

    [Test]
    public void TheSignPlacesItselfCentredAboveItsPoint()
    {
        var p = new CubeNoticePopup { Point = new Vector3(1, 2, 3) };
        p.SetText("t", "x");
        p.StartShowing();
        p.Frame(true, _ => new Vector2(100, 200), 1f, 41, 30);
        Assert.That(p.Visible, Is.False, "the pending hide first; not visible until SetVisible");
        p.OnLoaded();
        p.Frame(true, _ => new Vector2(100, 200), 2f, 41, 30);
        Assert.That((p.Visible, p.Position), Is.EqualTo((true, new Vector2(200 - 20, 400 - 30 - 15))));
        p.Frame(true, _ => null, 1f, 41, 30);
        Assert.That(p.Visible, Is.False, "off the screen");
    }

    // ---- the movies ------------------------------------------------------------------------------------------------------------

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

    static byte[] Bytes(IOutPacket p) { var w = new Maple2.PacketLib.Tools.ByteWriter(); p.Write(w); return w.ToArray(); }

    static UiHost Load(UiController c) => Load(c, out _);

    static UiHost Load(UiController c, out Action tick)
    {
        var (packs, src) = Data();
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        tick = () => { for (int i = 0; i < 60; i++) p.Tick(); };
        return host;
    }

    /// <summary>OnApply keeps m_strMessage and m_nDistance when the box's children are missing, and keeps a refused text.</summary>
    [Test]
    public void ApplyWithoutTheBoxChildrenSendsTheKeptMessage()
    {
        var sent = new List<byte[]>();
        var checkedTexts = new List<string>();
        var c = new UgcCubeNoticeDialogController
        {
            Send = p => { sent.Add(Bytes(p)); return true; },
            Check = t => { checkedTexts.Add(t); return t.Contains("bad") ? (false, "refused") : (true, ""); },
        };
        c.Open(new HomeActionPacket.CubeNoticeEdit(0x010203, "hi", 3));
        Assert.That(c.OnCallback("OnApply", Array.Empty<object>()), Is.True);
        Assert.That(checkedTexts.Single(), Is.EqualTo("hi"), "no m_textMessage: the kept message, not an empty one");
        Assert.That(sent.Single(), Is.EqualTo(new byte[] { 0x0c, 0x01, 0x03, 0x02, 0x01, 0x00, 0x02, 0x00, (byte)'h', 0, (byte)'i', 0, 0x03 }));

        var d = new UgcCubeNoticeDialogController { Check = t => t.Contains("bad") ? (false, "refused") : (true, "") };
        d.Open(new HomeActionPacket.CubeNoticeEdit(1, "old", 2));
        d.Apply("bad word", 5);
        Assert.That((d.Message, d.Distance), Is.EqualTo(("bad word", (byte)5)), "a refused text stays the kept one");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheEditBoxShowsTheTextAndApplySendsItOrRefusesABannedWord(string set)
    {
        var sent = new List<byte[]>();
        var notices = new List<string>();
        var c = new UgcCubeNoticeDialogController
        {
            Send = p => { sent.Add(Bytes(p)); return true; },
            Notice = notices.Add,
            Check = t => t.Contains("bad") ? (false, "refused") : (true, ""),
        };
        int opened = 0;
        c.OpenRequested = () => opened++;
        c.Open(new HomeActionPacket.CubeNoticeEdit(0x010203, "hello", 3));
        Assert.That((opened, c.CubeKey, c.Message, c.Distance), Is.EqualTo((1, 0x010203, "hello", (byte)3)));
        var host = Load(c, out var tick);
        var text = host.Child("m_textMessage");
        var slider = host.Child("m_sliderDistance");
        Assert.That(text, Is.Not.Null, "m_textMessage");
        Assert.That(slider, Is.Not.Null, "m_sliderDistance");
        Assert.That(Ms2.Avm2.Rt.ToString(host.Get(text, "text")), Is.EqualTo("hello"), "setData puts the message in the box");
        Assert.That((int)Ms2.Avm2.Rt.ToNumber(host.Get(slider, "value")), Is.EqualTo(3), "setData puts the distance on the slider");

        host.Set(text, "text", "bad word");
        Assert.That(c.OnCallback("onApply", Array.Empty<object>()), Is.True);
        Assert.That((sent.Count, notices.Single(), c.IsClosed), Is.EqualTo((0, "refused", false)), "a refused word keeps the box");

        host.Set(text, "text", "hi");
        c.OnCallback("OnApply", Array.Empty<object>());
        Assert.That(sent.Single(), Is.EqualTo(new byte[] { 0x0c, 0x01, 0x03, 0x02, 0x01, 0x00, 0x02, 0x00, (byte)'h', 0, (byte)'i', 0, 0x03 }));
        tick();   // the close tween
        Assert.That(c.IsClosed, Is.True);
        Assert.That(c.OnCallback("OnOther", Array.Empty<object>()), Is.False);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheSignMovieTakesItsTextAndShowsAtLoad(string set)
    {
        var p = new CubeNoticePopup { Point = Vector3.Zero };
        p.SetText("Board", "hello");
        var c = new UgcCubeNoticePopupController(p);
        p.StartShowing();
        var host = Load(c);
        Assert.That((p.Loaded, p.On), Is.EqualTo((true, true)), "OnLoadComplete is SetVisible(1)");
        Assert.That(host.Entity, Is.Not.Null);
        bool Drawn() => Ms2.Avm2.Rt.ToBoolean(host.Get(host.Entity, "visible"));
        Assert.That(Drawn(), Is.False, "the root is hidden at load (m_58 = 0)");
        p.Frame(true, _ => new Vector2(100, 200), 1f, 41, 30);
        Assert.That(Drawn(), Is.True, "UpdateScreenPosition shows the root on the screen");
        p.Frame(true, _ => null, 1f, 41, 30);
        Assert.That(Drawn(), Is.False, "and hides it off the screen");
        p.Frame(true, _ => new Vector2(100, 200), 1f, 41, 30);
        Assert.That(Drawn(), Is.True);
        p.SetVisible(false);
        Assert.That(p.On, Is.False, "HideNotice");
    }
}
