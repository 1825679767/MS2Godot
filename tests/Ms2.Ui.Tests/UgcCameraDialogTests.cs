using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UIUGCCameraDialog (uiugcbannerdialog.cpp:813-960, UI 0x4e5b): the open sizes (OnLoadInit @0x141b38320), the shutter rect
/// divided by the UI scale and the save two frames later (vfunc_28 @0x141b384b0, vfunc_72 @0x141b381d0, SaveSnapshot
/// @0x141b386b0), the profile button and the movie on the restored data (MS2_DATA) and the GMS2 data (MS2_GMS2_DATA).
/// </summary>
[DataFixture]
public class UgcCameraDialogTests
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

    sealed class Run
    {
        public UgcCameraDialogController C;
        public UiHost H;
        public Action Frame;
        public Func<IEnumerable<string>> Errors;
        public readonly List<string> Sounds = new();
        public readonly List<(int, int, int, int)> Saved = new();
        public int Refreshed, Profiles;
        public string Name = "cmr_7.png";
    }

    static Run Open()
    {
        var (packs, src) = Data();
        var r = new Run();
        r.C = new UgcCameraDialogController
        {
            UiScale = () => 2f,
            SaveThumbnail = (l, t, rt, b) => { r.Saved.Add((l, t, rt, b)); return r.Name; },
            PlaySound = r.Sounds.Add,
            RefreshUpload = () => r.Refreshed++,
            OpenProfileUpload = () => r.Profiles++,
        };
        var k = FeatureElements.Constants(packs);
        r.C.DefaultSize = k.Int("UGCCameraDefaultSize", 320);
        r.C.MinSize = k.Int("UGCCameraMinSize", 160);
        r.C.MaxSize = k.Int("UGCCameraMaxSize", 640);
        r.C.PreviewTime = k.Int("UGCCameraSnapshotPreviewTime", 3000);
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var (rt, p) = src.Open(r.C.Movie, x => x.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        r.Frame = () => p.Tick();
        r.Errors = () => rt.Errors;
        r.H = new UiHost(p, r.C, model);
        Assert.That(r.H.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
        return r;
    }

    void Click(Run r, string button) =>
        r.H.Invoke(r.H.Child(button), "dispatchEvent", r.H.RT.Construct(r.H.RT.GetClass("flash.events.MouseEvent"), new object[] { "click" }));

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheLoadGivesTheSizesAndTheShutterSavesTheRectTwoFramesLater(string set)
    {
        var r = Open();
        var e = r.H.Entity;
        // open(default, min, max, preview) sets the frame to setWindowSize(default, default): the panel is 94 taller
        Assert.That((Rt.ToNumber(r.H.Get(e, "width")), Rt.ToNumber(r.H.Get(e, "height"))),
            Is.EqualTo(((double)r.C.DefaultSize, r.C.DefaultSize + 94.0)), "open's default size");
        Assert.That((r.C.DefaultSize, r.C.MinSize, r.C.MaxSize, r.C.PreviewTime), Is.EqualTo((320, 160, 640, 3000)), "the client constants");
        var effect = r.H.Child("m_effect");
        double x = Rt.ToNumber(r.H.Get(e, "x")) + Rt.ToNumber(r.H.Get(effect, "x"));
        double y = Rt.ToNumber(r.H.Get(e, "y")) + Rt.ToNumber(r.H.Get(effect, "y"));
        double w = Rt.ToNumber(r.H.Get(effect, "width")), hgt = Rt.ToNumber(r.H.Get(effect, "height"));
        Click(r, "m_shutter");
        Assert.That(r.C.State, Is.EqualTo(1));
        Assert.That(r.C.Rect, Is.EqualTo(((int)(x / 2), (int)(y / 2), (int)(w / 2), (int)(hgt / 2))), "the stage rect over the UI scale");
        r.C.Tick();
        Assert.That((r.C.State, r.Saved.Count), Is.EqualTo((2, 0)), "a frame later: not yet");
        r.C.Tick();
        Assert.That(r.C.State, Is.Zero);
        var (rx, ry, rw, rh) = r.C.Rect;
        Assert.That(r.Saved, Is.EqualTo(new[] { (rx, ry, rx + rw, ry + rh) }), "left, top, right, bottom");
        Assert.That(r.Sounds, Is.EqualTo(new[] { "profile_take_photo", "PC_take_photo" }));
        Assert.That(r.Refreshed, Is.EqualTo(1), "the upload dialog's rebuild");
        Assert.That((r.C.SavedUrl, r.C.SavedPath), Is.EqualTo(("./Custom/Profile/cmr_7.png", @".\Custom\Image\cmr_7.png")));
        Assert.That(Rt.ToNumber(r.H.Get(effect, "currentFrame")), Is.EqualTo(1), "savedSnapShot plays the flash from frame 1");
        r.C.Tick();
        Assert.That(r.Saved.Count, Is.EqualTo(1), "one save per shutter");
        for (int i = 0; i < 3; i++) r.Frame();
        Assert.That(r.Errors(), Is.Empty, string.Join("; ", r.Errors()));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void AFailedSaveCallsFailedSnapShopAndTheProfileButtonOpensTheUpload(string set)
    {
        var r = Open();
        r.Name = null;
        var effect = r.H.Child("m_effect");
        for (int i = 0; i < 40; i++) r.Frame();
        double before = Rt.ToNumber(r.H.Get(effect, "currentFrame"));
        Click(r, "m_shutter");
        r.C.Tick();
        r.C.Tick();
        Assert.That(r.Saved.Count, Is.EqualTo(1));
        Assert.That(r.C.SavedUrl, Is.Empty, "failedSnapShop, no url");
        Assert.That(Rt.ToNumber(r.H.Get(effect, "currentFrame")), Is.EqualTo(before), "no flash on a failed save");
        Assert.That(r.Refreshed, Is.EqualTo(1), "the upload dialog is rebuilt either way");
        Click(r, "m_profile");
        Assert.That(r.Profiles, Is.EqualTo(1), "onProfile: OpenProfileUpload");
        Assert.That(r.Errors(), Is.Empty, string.Join("; ", r.Errors()));
    }

    [Test]
    public void TheShutterWaitsWhileClosedAndTheNameIsTheTime()
    {
        Assert.That(UgcCameraDialogController.SnapshotName(1733480000), Is.EqualTo("cmr_1733480000.png"));
        var c = new UgcCameraDialogController();
        c.Tick();
        Assert.That(c.State, Is.Zero);
        Assert.That(c.OnCallback("onProfile", Array.Empty<object>()), Is.False, "onProfile returns 0");
    }
}
