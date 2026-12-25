using Ms2.Avm2.Flash;
using Ms2.Avm2;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The item design dialog (uiugcitemeditdialog, UIUGCItemEditDialog @0x141b3bd60 and friends; needs MS2_DATA): the movie's
/// calls, the design pick, the make chain (boxes, price, upload), the result and the rename box.</summary>
[DataFixture]
public class UgcItemEditDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static void Packs()
    {
        if (packs != null) return;
        var d = DataSets.Dir();
        packs = TestData.Packs(d);
        src = TestData.Movies(packs);
    }

    sealed class Files : IUgcFiles
    {
        public readonly HashSet<string> OnDisk = new();
        public readonly List<string> Edited = new(), Folders = new();
        public IEnumerable<UgcFileEntry> List(string folder)
        {
            yield return new UgcFileEntry("a.png", 20, 20, false);
            yield return new UgcFileEntry("b.jpg", 10, 10, false);
        }
        static string N(string p) => p.Replace('/', '\\');
        public bool Exists(string path) => OnDisk.Contains(N(path)) || path.Contains("Thumbnail") || path.Contains("Equip");
        public long? Written;
        public long? WriteTime(string path) => Written;
        public (int Width, int Height)? ImageSize(string path) => (64, 64);
        public int MakeThumbnail(string src, string dst, int size) { OnDisk.Add(N(dst)); return 0; }
        public void DeleteFiles(string folder) { }
        public bool Copy(string src, string dst) => false;
        public byte[] Read(string path) => null;
        public void Delete(string path) { }
        public void OpenFolder(string folder) => Folders.Add(folder);
        public void OpenInEditor(string path) => Edited.Add(path);
        public void PickImage(string dir, string filter, Action<string> picked) => picked("");
    }

    sealed class Rig
    {
        public UgcItemEditDialogController C;
        public UgcManager M;
        public Files Fs = new();
        public List<MessageBoxData> Boxes = new();
        public List<MessageBoxData> Terms = new();
        public List<int> Common = new(), BoxIds = new();
        public List<string> Notices = new();
        public List<(int Kind, int Count, string Name, long Price, int Meret)> Sent = new();
        public int Sounds; public List<int> Triggers = new(); public IEnumerable<string> Errs; Action tick;
        public List<string> Urls = new();

        public readonly List<string> Pages = new();

        public Rig(bool load = true, string[] guideRows = null, Action<UgcItemEditDialogController> before = null)
        {
            Packs();
            var tables = guideRows == null ? GameTables.Shared(packs, "en") : GuideRows.Over(new GameTables(packs, "en"), guideRows);
            var model = new UiModel(tables) { HasLocalPlayer = true, OpenWebPage = Pages.Add };
            if (guideRows != null) model.Features.Add(UiController.WebGuideFeature);
            model.Player.Mesos = 1_000_000;
            M = new UgcManager(Fs, tables)
            {
                HasLocalPlayer = () => true, InField = () => true, User = () => new UgcUser(1, 100, 200),
                CommonNotice = Common.Add, Box = (id, _, _) => BoxIds.Add(id),
            };
            C = new UgcItemEditDialogController(M)
            {
                ShowData = Boxes.Add,
                ShowTermsBox = (bit, title, text, cb) =>
                {
                    var b = new MessageBoxData(0x1b) { Title = title, Msg = text, Callback = cb };
                    Terms.Add(b);
                    return b;
                },
                ShowVoucherBox = (bit, title, coupon, text, cb) =>
                {
                    var b = new MessageBoxData(0x1c) { Title = title, Msg = text, Callback = cb };
                    b.SetCheckbox1(coupon, true);
                    Terms.Add(b);
                    return b;
                },
                Notice = Notices.Add,
                Design = id => id == 11100001 ? new UgcDesignInfo(id, 1, 1, 100) : null,
                Designs = () => new[] { new UgcDesignInfo(11100001, 1, 1, 100) },
                ContentKind = _ => 1,
                SendItemUpload = (k, c, n, p, m) => { Sent.Add((k, c, n, p, m)); return 1; },
                MadeSound = () => Sounds++,
                AddGuideTrigger = t => Triggers.Add((int)t),
            };
            var (rt, p) = src.Open(C.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            p.ImageSize = url => { Urls.Add(url); return url.Contains(":avatar/") ? (10, 10) : null; };
            Errs = rt.Errors; tick = () => p.Tick(); var host = new UiHost(p, C, model);
            before?.Invoke(C);
            if (load) { Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors)); for (int i = 0; i < 10; i++) p.Tick(); }
            Assert.That(M.OpenEquipUpload(), Is.True);
        }

        public AsObject Row(int id)
        {
            var o = new AsObject();
            C.Host.Set(o, "itemID", id);
            return o;
        }

        /// <summary>A design picked, the image list built and the first image previewed (the upload's file).</summary>
        public void Ready()
        {
            Assert.That(C.OnChangeIndexDesign(Row(11100001)), Is.True);
            C.OnCallback("onChangeIndexImage", new object[] { 0 });
        }

        /// <summary>The upload's picked file and, with <paramref name="prepared"/>, the chained icon upload PrepareUpload attaches when
        /// the capture file is on disk (ShowRenameBox needs it, GetImage uiugcitemeditdialog.cpp:1998).</summary>
        public void PickFile(bool prepared = true)
        {
            var up = M.Current;
            Assert.That(up, Is.Not.Null, "an upload after the image pick");
            Assert.That(up.Kind, Is.AnyOf(1, 2, 7));
            if (prepared) up.ChainedImage ??= new UgcUploadCtrl { Kind = UgcManager.ItemIconKind };
            if (up.File != null) return;
            var f = new UgcUploadFile();
            f.Set("Ugc\\a.png", "a.png", 20, 20);
            up.File = f;
        }

        /// <summary>The first visible design with item data (ugcdesign.xml rows of the loaded set).</summary>
        public int DesignId()
        {
            foreach (var d in C.Model.Tables.UgcDesigns.All)
                if (d.Visible && C.Model.Tables.Items.Get(d.ItemId) != null) return d.ItemId;
            Assert.Fail("no visible design with item data");
            return 0;
        }

        /// <summary>A made item of the first design.</summary>
        public Ms2.Ui.Items.Item MadeItem()
        {
            var it = Ms2.Ui.Items.Item.Create(C.Model.Tables.Items, DesignId(), 1);
            Assert.That(it, Is.Not.Null);
            return it;
        }

        /// <summary>The close tween run out.</summary>
        public bool Closed() { for (int i = 0; i < 120 && !C.IsClosed; i++) tick(); return C.IsClosed; }
        public void Tick(int n = 1) { for (int i = 0; i < n; i++) tick(); }

        public int Count => (int)Rt.ToNumber(C.Host.Invoke(C.Host.Entity, "getMakeCount"));
    }

    [GameData]
    [Test] public void TheMovieLoadsAndInitDataIsAnswered() {
        var r = new Rig();
        Assert.That(r.Errs, Is.Empty);
        Assert.That(r.C.ImagesPerPage, Is.GreaterThan(0));
        Assert.That(r.C.DialogId, Is.EqualTo(0x4e69));
    }

    [GameData]
    [Test] public void EveryCallbackTheMovieMakesIsAnswered() {
        var r = new Rig();
        var calls = new (string, object[])[]
        {
            ("onChangeModel", new object[] { 1 }), ("onClickOpenFolder", new object[0]), ("onChangeIndexDesign", new object[] { new AsObject() }),
            ("onChangeIndexImage", new object[] { -1 }), ("onDoubleClickImage", new object[] { -1 }), ("onClickMake", new object[] { -1 }),
            ("onImageScrollPosition", new object[] { 0 }), ("onClickInitialize", new object[0]), ("onClickNewDraw", new object[0]),
            ("onStartCapture", new object[] { 1, 2, 3, 4 }), ("onClickAddImage", new object[0]), ("onChangeIndexDropDownCategory", new object[] { new AsObject() }),
            ("onChangeIndexDropDownGender", new object[] { 0 }),
        };
        foreach (var (name, args) in calls)
            Assert.That(r.C.OnCallback(name, args), Is.True, name);
        Assert.That(r.C.OnCallback("onNotACall", new object[0]), Is.False);
    }

    [GameData]
    [Test] public void TheAvatarCallsTurnTheShownModel() {
        var r = new Rig();
        var events = new List<string>();
        r.C.OnCallback("onChangeModel", new object[] { 1 });
        var pc = r.C.Avatar;
        Assert.That(pc, Is.Not.Null);
        pc.PoseChanged += pose => events.Add("pose " + pose);
        pc.SkinColorChanged += (a, b) => events.Add($"skin {a} {b}");
        Assert.That(r.C.OnCallback("OnAvatarMouseDown", new object[] { 1 }), Is.True);
        Assert.That(r.C.OnCallback("OnAvatarMouseMove", new object[] { 20, 0, 1 }), Is.True);
        Assert.That(pc.Angle.Z, Is.Not.EqualTo(AvatarControl.PlayerStartZ));
        Assert.That(r.C.OnCallback("OnAvatarMouseWheel", new object[] { 1 }), Is.True);
        Assert.That(r.C.OnCallback("OnAvatarClickPose", new object[] { 2 }), Is.True);
        Assert.That(r.C.OnCallback("OnAvatarSkinColor", new object[] { 1u, 2u }), Is.True);
        Assert.That(events, Is.EqualTo(new[] { "pose 2", "skin 1 2" }));
        // the cube model (3) is no UIAvatarPC: the pose and skin calls are not its
        r.C.OnCallback("onChangeModel", new object[] { 3 });
        Assert.That(r.C.Avatar, Is.Not.SameAs(pc));
        Assert.That(r.C.OnCallback("OnAvatarClickPose", new object[] { 2 }), Is.False);
        // an out-of-range model keeps the shown avatar, and its class decides the pose and skin calls
        r.C.OnCallback("onChangeModel", new object[] { -1 });
        Assert.That(r.C.OnCallback("OnAvatarClickPose", new object[] { 2 }), Is.False, "the cube is still shown");
        r.C.OnCallback("onChangeModel", new object[] { 0 });
        r.C.OnCallback("onChangeModel", new object[] { 7 });
        Assert.That(r.C.OnCallback("OnAvatarSkinColor", new object[] { 1u, 2u }), Is.True, "the player model is still shown");
        // each model keeps its own turn
        r.C.OnCallback("onChangeModel", new object[] { 1 });
        Assert.That(r.C.Avatar, Is.SameAs(pc));
        r.C.Close();
        Assert.That(r.C.Avatar, Is.Null);
        Assert.That(r.C.OnCallback("OnAvatarMouseDown", new object[] { 1 }), Is.False, "no avatar after the close");
    }

    [GameData]
    [Test] public void TheOpenFolderAndTheCaptureAreKept() {
        var r = new Rig();
        r.C.OnCallback("onStartCapture", new object[] { 10, 20, 30, 40 });
        Assert.That((r.C.Capturing, r.C.CaptureRect), Is.EqualTo((true, (10, 40, 20, 60))));
        r.C.OnCallback("onChangeModel", new object[] { 3 });
        Assert.That(r.C.ModelIndex, Is.EqualTo(3));
    }

    [GameData]
    [Test] public void EachModelFacesItsPreviewAngleAndTheTargetLoadsOnce() {
        var r = new Rig();
        // SetAvatarAngle without a design: FUN_141b48480(GetPreviewKind(kind), 0): PC 270, cube 135, mount 270
        foreach (var (model, angle) in new[] { (0, 270f), (3, 135f), (4, 270f), (2, 270f) })
        {
            r.C.OnCallback("onChangeModel", new object[] { model });
            Assert.That(r.C.Avatar.Angle, Is.EqualTo((0f, 0f, angle)), "model " + model);
            Assert.That(r.C.ModelAvatar(model), Is.SameAs(r.C.Avatar));
        }
        r.Tick(3);     // the image loader answers on the next frames
        Assert.That(r.C.ViewLoaded, Is.True);
        Assert.That(r.Urls.Count(u => System.Text.RegularExpressions.Regex.IsMatch(u, $@"^img://{r.C.Host.Id}:avatar/[1-9]\d*/[1-9]\d*$")), Is.EqualTo(1),
            "LoadRenderTarget once, while there is no view: " + string.Join(", ", r.Urls));
        // a turned model turns back to its start angle
        r.C.OnCallback("onChangeModel", new object[] { 3 });
        r.C.OnCallback("OnAvatarMouseDown", new object[] { 1 });
        r.C.OnCallback("OnAvatarMouseMove", new object[] { 30, 0, 1 });
        Assert.That(r.C.Avatar.Angle.Z, Is.Not.EqualTo(135f));
        r.C.Avatar.ResetAngle();
        Assert.That(r.C.Avatar.Angle.Z, Is.EqualTo(135f));
        r.C.Close();
        Assert.That((r.C.ViewLoaded, r.C.ModelAvatar(3)), Is.EqualTo((false, (AvatarControl)null)));
    }

    [GameData]
    [Test] public void InitializeTurnsTheModelAndTheCameraBack() {
        var r = new Rig();
        foreach (var (model, angle) in new[] { (0, 270f), (3, 135f), (4, 270f) })
        {
            r.C.OnCallback("onChangeModel", new object[] { model });
            int cameras = 0;
            r.C.Avatar.CameraReset += () => cameras++;
            r.C.OnCallback("OnAvatarMouseDown", new object[] { 1 });
            r.C.OnCallback("OnAvatarMouseMove", new object[] { 30, 0, 1 });
            Assert.That(r.C.Avatar.Angle.Z, Is.Not.EqualTo(angle), "model " + model + " turned");
            r.C.OnCallback("onClickInitialize", new object[0]);
            Assert.That((r.C.Avatar.Angle, cameras), Is.EqualTo(((0f, 0f, angle), 1)), "model " + model);
        }
        r.C.Close();
    }

    [GameData]
    [Test] public void EveryDesignFacesTheModelBySlotOrKind() {
        var r = new Rig();
        var t = r.C.Model.Tables;
        r.C.Design = id => t.UgcDesigns.Get(id)?.Info;
        r.C.OnCallback("onChangeModel", new object[] { 1 });
        int equips = 0, rows = 0;
        foreach (var row in t.UgcDesigns.All)
        {
            var d = t.Items.Get(row.ItemId);
            if (d == null) continue;
            Assert.That(r.C.OnChangeIndexDesign(r.Row(row.ItemId)), Is.True, "design " + row.ItemId);
            int slot = t.ItemModels.Get(d.ItemPreset)?.FirstSlotType ?? 0;
            // SetAvatarAngle with the design (uiugcitemeditdialog.cpp): an equip's first group 7 faces 90, 10 faces 334, any other 270;
            // an install item 135; a ride item 270; anything else 0
            float want = slot != 0 && d.Type == 1 ? (slot == 7 ? 90f : slot == 10 ? 334f : 270f)
                : d.Type == 6 ? 135f : d.Type == 9 ? 270f : 0f;
            if (slot != 0 && d.Type == 1) equips++;
            Assert.That(r.C.Avatar.Angle.Z, Is.EqualTo(want), $"design {row.ItemId} type {d.Type} slot {slot}");
            rows++;
        }
        Assert.That((rows > 0, equips > 0), Is.EqualTo((true, true)), "design rows with item data");
    }

    /// <summary>The picture frame's place in the movie (m_camera), and the place setCameraPosition gives for x and y: each clamped
    /// so that the frame stays in the view (m_mouseArea).</summary>
    static (double X, double Y) FrameAt(Rig r)
    {
        var cam = r.C.Host.Child("m_camera");
        return (Rt.ToNumber(r.C.Host.Get(cam, "x")), Rt.ToNumber(r.C.Host.Get(cam, "y")));
    }

    static (double X, double Y) FramePlace(Rig r, (int X, int Y)? at)
    {
        AsObject cam = (AsObject)r.C.Host.Child("m_camera"), area = (AsObject)r.C.Host.Child("m_mouseArea");
        double N(AsObject o, string k) => Rt.ToNumber(r.C.Host.Get(o, k));
        double w = N(area, "width") - N(cam, "actualWidth"), h = N(area, "height") - N(cam, "actualHeight");
        double left = N(area, "x"), top = N(area, "y");
        return at is { } p ? (Math.Clamp(p.X, left, left + w), Math.Clamp(p.Y, top, top + h)) : (left + w / 2, top + h / 2);
    }

    /// <summary>GetCameraFrame's table (@0x141b3ea70, uiugcitemeditdialog.cpp:826-910), written out: x for a male and a female body,
    /// y for both; <paramref name="slot"/> is the slot the design is worn on.</summary>
    static (int X, int Y) FrameOf(int slot, bool twoHanded, bool male, bool defaultBody) => slot switch
    {
        8 => (male ? 140 : 150, 300),
        6 or 12 => male ? (137, 165) : (142, 180),
        9 => (male ? 145 : 155, 375),
        11 => (male ? 145 : 160, 440),
        4 or 5 or 10 when twoHanded => (male ? 140 : 150, 300),
        4 or 5 or 10 => (male && defaultBody ? 95 : 115, 380),
        7 => (male && defaultBody ? 115 : 140, 335),
        _ => (150, 230),
    };

    /// <summary>Every design of the table, for a male and a female player, on the model the pick switches to: the picture frame is at
    /// the design's place, and a cleared design puts it back in the middle of the view.</summary>
    [GameData]
    [TestCase(0)]
    [TestCase(1)]
    public void EveryDesignPutsThePictureFrameAtItsPlace(int gender) {
        var r = new Rig();
        var t = r.C.Model.Tables;
        r.C.Gender = () => gender;
        r.C.Design = id => t.UgcDesigns.Get(id)?.Info;
        r.C.ContentKind = id => t.Items.Get(id) is not { } d ? 0 : d.IsEquip ? 1 : d.IsInstallItem ? 2 : d.IsRideItem ? 7 : 0;
        r.C.OnCallback("onChangeModel", new object[] { 1 });
        var middle = FramePlace(r, null);
        var wrong = new List<string>();
        var places = new HashSet<(double, double)>();
        var models = new HashSet<int>();
        int rows = 0;
        foreach (var row in t.UgcDesigns.All)
        {
            if (t.Items.Get(row.ItemId) is not { } d) continue;
            Assert.That(r.C.OnChangeIndexDesign(r.Row(row.ItemId)), Is.True, "design " + row.ItemId);
            int m = r.C.ModelIndex, slot = t.ItemModels.Get(d.ItemPreset)?.FirstSlotType ?? 0;
            bool male = r.C.ModelGender(m) == 0;
            var want = FramePlace(r, m >= 3 ? (145, 270)
                : FrameOf(slot == 0x13 ? 5 : slot, Ms2.Ui.Items.WornEquipment.IsTwoHanded(d, t.ItemModels), male, m is 0 or 2));
            var got = FrameAt(r);
            if (Math.Abs(got.X - want.X) > 1e-6 || Math.Abs(got.Y - want.Y) > 1e-6) wrong.Add($"design {row.ItemId} model {m} slot {slot}: {got}, not {want}");
            places.Add(got); models.Add(m); rows++;
        }
        Assert.That(wrong, Is.Empty, wrong.Count + " of " + rows);
        Assert.That((rows > 100, places.Count >= 4, models.Contains(3)), Is.EqualTo((true, true, true)), $"{rows} rows, {places.Count} places, models {string.Join(",", models)}");
        r.C.OnCallback("onChangeIndexDropDownGender", new object[] { 0 });
        var back = FrameAt(r);
        Assert.That((back.X, back.Y), Is.EqualTo(middle).Within(1.0), "no design: the middle of the view");
        TestContext.Out.WriteLine($"{rows} designs, {places.Count} places, models {string.Join(",", models.Order())}");
    }

    /// <summary>A design cleared on the player's own model (no model change) centres the frame, as does the restart after a make; the
    /// CN region leaves the frame of a design with a place alone.</summary>
    [GameData]
    [Test] public void AClearedDesignCentresThePictureFrame() {
        var r = new Rig();
        r.C.Gender = () => 0;
        r.C.OnCallback("onChangeModel", new object[] { 1 });
        var t = r.C.Model.Tables;
        r.C.Design = x => t.UgcDesigns.Get(x)?.Info;
        int id = t.UgcDesigns.All.First(x => t.Items.Get(x.ItemId) is { IsEquip: true } d && d.IsGenderAllowed(0)).ItemId;
        var middle = FramePlace(r, null);
        Assert.That(r.C.OnChangeIndexDesign(r.Row(id)), Is.True);
        Assert.That((r.C.ModelIndex, r.C.CameraFrame() != null), Is.EqualTo((1, true)));
        var (placed, place) = (FrameAt(r), FramePlace(r, r.C.CameraFrame()));
        Assert.That((placed.X, placed.Y), Is.EqualTo((place.X, place.Y)).Within(1e-6));
        r.C.OnCallback("onChangeIndexDropDownGender", new object[] { 0 });
        Assert.That(r.C.CameraFrame(), Is.Null);
        var at = FrameAt(r);
        Assert.That((at.X, at.Y), Is.EqualTo(middle).Within(1.0));
        Assert.That(r.C.OnChangeIndexDesign(r.Row(id)), Is.True);
        Assert.That(FrameAt(r), Is.Not.EqualTo(at), "the design's place");
        r.C.OnCallback("onChangeIndexImage", new object[] { 0 });
        r.PickFile();
        r.C.ShowRenameBox(r.MadeItem());
        r.Boxes[^1].InvokeCallback(0, null);
        Assert.That((r.C.ItemId, FrameAt(r)), Is.EqualTo((0, at)), "the restart after a make");
        r.C.RegionCn = () => true;
        Assert.That(r.C.OnChangeIndexDesign(r.Row(id)), Is.True);
        Assert.That(FrameAt(r), Is.EqualTo(at), "the CN region moves no frame");
    }

    /// <summary>The model's load answer (@0x141b3d7e0) previews the picked image again on the viewer of the new design; without an image
    /// the viewer's own look comes back (RefreshUploadPreview @0x141b417e0).</summary>
    [GameData]
    [Test] public void TheNextDesignOfAKindShowsThePickedImage() {
        var r = new Rig();
        var shown = new List<string>();
        int restored = 0;
        r.C.Gender = () => 0;
        r.C.PreviewTexture = f => { shown.Add(f.Path); return true; };
        r.C.RestoreTexture = () => restored++;
        r.C.OnCallback("onChangeModel", new object[] { 1 });
        Assert.That(r.C.OnChangeIndexDesign(r.Row(11100001)), Is.True);
        Assert.That((shown.Count, restored > 0), Is.EqualTo((0, true)), "no image yet: the own look");
        r.C.OnCallback("onChangeIndexImage", new object[] { 0 });
        Assert.That(shown, Has.Count.EqualTo(1));
        restored = 0;
        var first = r.M.Current.Viewer;
        Assert.That(r.C.OnChangeIndexDesign(r.Row(11100001)), Is.True);
        Assert.That(shown, Has.Count.EqualTo(2), "the image again on the new design");
        Assert.That(shown[1], Is.EqualTo(shown[0]));
        Assert.That(r.M.Current.Viewer, Is.Not.SameAs(first), "on the new design's viewer");
        Assert.That(restored, Is.EqualTo(0));
    }

    /// <summary>FUN_141420b30 (@0x141420b30, unit_141420a70.cpp:53-76): an either-hand design goes in the hand that holds a
    /// weapon when only one does; with both, in the left one only when the right alone has a skin on (0 none, 1 a weapon, 2 its skin).</summary>
    [TestCase(0, 0, 5)]
    [TestCase(0, 1, 5)]
    [TestCase(1, 0, 4)]
    [TestCase(2, 0, 4)]
    [TestCase(1, 1, 5)]
    [TestCase(2, 1, 5)]
    [TestCase(2, 2, 5)]
    [TestCase(1, 2, 4)]
    [GameData]
    public void AnEitherHandDesignTakesTheHandInUse(int left, int right, int hand) {
        var r = new Rig();
        var t = r.C.Model.Tables;
        r.C.Design = id => t.UgcDesigns.Get(id)?.Info;
        var designs = t.UgcDesigns.All.Select(w => t.Items.Get(w.ItemId))
            .Where(d => d is { Type: 1 } && t.ItemModels.ForItem(d)?.SlotTypes is { Count: > 0 } st && st[0] == 0x13).ToList();
        Assert.That(designs, Is.Not.Empty);
        Assert.That(designs.All(d => d.HasSkinType && (d.EquipSubtype is 0x1f or 0x22)), Is.True, "all take the skin branch");
        r.C.OnCallback("onChangeModel", new object[] { 1 });
        Assert.That(r.C.OnChangeIndexDesign(r.Row(designs[0].Id)), Is.True);
        int plain = Enumerable.Range(13100001, 400).Select(i => t.Items.Get(i)).First(d => d is { Type: 1, HasSkinType: false }).Id;
        var own = new List<Ms2.Net.Packets.EquipItem>();
        if (left > 0) own.Add(new() { Id = left == 2 ? designs[^1].Id : plain, Uid = 101, Slot = (Ms2.Net.Packets.EquipSlot)4 });
        if (right > 0) own.Add(new() { Id = right == 2 ? designs[^1].Id : plain, Uid = 102, Slot = (Ms2.Net.Packets.EquipSlot)5 });
        var kept = own.Where(e => (int)e.Slot != hand).Select(e => e.Uid).ToArray();
        Assert.That(r.C.DressPc(own, 1).Select(e => (e.Id, (int)e.Slot)).Last(), Is.EqualTo((designs[0].Id, hand)));
        Assert.That(r.C.DressPc(own, 1).SkipLast(1).Select(e => e.Uid), Is.EqualTo(kept));
    }

    [GameData]
    [Test] public void ThePlayersModelWearsTheDesignOverItsOwnSlot() {
        var r = new Rig();
        var t = r.C.Model.Tables;
        r.C.Design = id => t.UgcDesigns.Get(id)?.Info;
        int id = 0; IReadOnlyList<int> slots = null; Ms2.Ui.Items.ItemData data = null;
        foreach (var row in t.UgcDesigns.All)
            if (t.Items.Get(row.ItemId) is { Type: 1 } d && t.ItemModels.ForItem(d).SlotTypes is { Count: > 0 } st && st[0] != 0x13)
            { id = row.ItemId; slots = st; data = d; break; }
        Assert.That(id, Is.Not.EqualTo(0), "an equip design");
        int gender = data.GenderLimit == 2 ? 0 : data.GenderLimit;
        r.C.Gender = () => gender;
        var covered = (Ms2.Net.Packets.EquipSlot)slots[0];
        var other = covered == Ms2.Net.Packets.EquipSlot.SH ? Ms2.Net.Packets.EquipSlot.GL : Ms2.Net.Packets.EquipSlot.SH;
        var own = new List<Ms2.Net.Packets.EquipItem>
        {
            new() { Id = 1, Uid = 101, Slot = covered }, new() { Id = 2, Uid = 102, Slot = other },
        };
        r.C.OnCallback("onChangeModel", new object[] { 1 });
        Assert.That(r.C.DressPc(own), Is.SameAs(own), "no design yet");
        Assert.That(r.C.OnChangeIndexDesign(r.Row(id)), Is.True);
        var worn = r.C.DressPc(own);
        Assert.That(worn.Select(e => (e.Id, e.Uid, e.Slot)), Is.EqualTo(new[] { (2, 102L, other), (id, r.C.ItemUid, covered) }));
        r.C.OnCallback("onChangeModel", new object[] { 4 });
        Assert.That(r.C.DressPc(own), Is.SameAs(own), "the mount model wears nothing");
        if (data.GenderLimit != 2)
        {
            r.C.OnCallback("onChangeModel", new object[] { 1 });
            r.C.Gender = () => 1 - gender;
            Assert.That(r.C.DressPc(own), Is.SameAs(own), "IsGenderAllowed refuses the other gender");
        }
    }

    [GameData]
    [Test] public void PickingADesignTakesTheKindAndTheViewer() {
        var r = new Rig();
        int worn = 0;
        r.C.ItemWorn = id => worn = id;
        Assert.That(r.C.OnChangeIndexDesign(r.Row(5)), Is.False, "an unknown design");
        Assert.That(r.C.ItemId, Is.EqualTo(0));
        Assert.That(r.C.OnChangeIndexDesign(r.Row(11100001)), Is.True);
        Assert.That((r.C.ItemId, r.C.Kind, worn), Is.EqualTo((11100001, 1, 11100001)));
        Assert.That(r.C.ItemUid, Is.Not.EqualTo(0));
        Assert.That(r.M.Current.Kind, Is.EqualTo(1));
        Assert.That(r.M.Current.Viewer, Is.TypeOf<UgcItemViewer>());
        Assert.That(r.M.FileCount, Is.EqualTo(2), "the kind's folder was read");
        var list = r.C.Host.Child("m_imageList");
        Assert.That(list, Is.Not.Null);
        var dp = r.C.Host.Get(list, "dataProvider");
        Assert.That(dp, Is.Not.Null, "buildImageFiles passes a DataProvider, not a raw Array");
        Assert.That(Rt.ToNumber(r.C.Host.Get(dp, "length")), Is.EqualTo(2));
    }

    [GameData]
    [Test] public void MakeWithoutAnImageOrADesignAsksToPick() {
        var r = new Rig();
        Assert.That(r.C.OnClickMake(0), Is.False, "no design");
        r.Ready();
        Assert.That(r.C.OnClickMake(-1), Is.False, "no image");
        Assert.That(r.BoxIds, Is.EqualTo(new[] { 0x2e0, 0x2e0 }));
        Assert.That(r.Terms, Is.Empty);
    }

    [GameData]
    [Test] public void MakeAsksTheMesoPriceAndYesSendsTheUpload() {
        var r = new Rig();
        r.Ready();
        int count = r.Count;
        if (count == 0) Assert.Ignore("the movie's count starts at 0");
        Assert.That(r.C.OnClickMake(0), Is.True);
        Assert.That(r.Terms, Has.Count.EqualTo(1));
        var box = r.Terms[0];
        Assert.That(box.ArgLong(0, -1), Is.EqualTo(100L * count));
        // uiugcitemeditdialog.cpp:1809: FUN_1418fec00(design price type 1, price, false) puts the meso icon by the number
        Assert.That(box.Title, Does.Contain("export_common_icon_meso_h21").And.Contain((100L * count).ToString("N0", System.Globalization.CultureInfo.InvariantCulture)));
        Assert.That(r.Sent, Is.Empty, "nothing before the answer");
        box.InvokeCallback(0, null);
        Assert.That(r.Sent, Is.EqualTo(new[] { (1, count, "", 100L * count, 0) }));
        Assert.That(r.Sounds, Is.EqualTo(1));
        Assert.That(r.Triggers, Is.EqualTo(new[] { 11 }), "the guide's item design trigger");
    }

    /// <summary>The design sale event (GameEventSaleUGCDesign, CGameRule::GetSaleUgcDesignRate): every visible design row of the
    /// table (SetDesignPrice, uiugcitemeditdialog.cpp:1000-1016) prices its sale price under the rate, FUN_14088df20(rate, 10000,
    /// sale price), shows the list price once that differs and carries eventSale; the make (GetDesignPrice :1628) charges the
    /// same number. At the KMS server table's last rate (8000): 130 KMS rows, 126 GMS2 rows (127 on the later GMS2 build).</summary>
    [GameData]
    [Test] public void ADesignSaleEventPricesEveryDesignRowAndTheMake() {
        var r = new Rig();
        uint rate = 8000;
        r.C.SaleRate = () => rate;
        int rows = 0;
        foreach (var t in r.C.Model.Tables.UgcDesigns.All)
        {
            if (t.ItemId == 0 || !t.Visible) continue;
            var d = t.Info;
            var row = r.C.FillDesignEntry(d);
            if (row == null) continue;
            rows++;
            long sale = d.SalePrice * (10000 - rate) / 10000;
            Assert.That(r.C.UnitPrice(d), Is.EqualTo(sale), "design " + d.ItemId);
            Assert.That((string)row["salePrice"], Does.Contain(sale.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)), "design " + d.ItemId);
            Assert.That(row["price"], Is.EqualTo(d.Price != sale ? AchieveTexts.Group(d.Price) : ""), "design " + d.ItemId);
        }
        Assert.That(rows, Is.EqualTo(DataSets.Name == "cms2" ? 127 : DataSets.HoldsKmsData ? 130 : DataSets.IsLaterGms2Build(packs) ? 127 : 126), "visible designs with a row: the data changed");

        r.Ready();
        int count = r.Count;
        if (count == 0) Assert.Ignore("the movie's count starts at 0");
        Assert.That(r.C.OnClickMake(0), Is.True);
        Assert.That(r.Terms[0].ArgLong(0, -1), Is.EqualTo(20L * count), "the rig's design (100) at 8000");
        r.Terms[0].InvokeCallback(0, null);
        Assert.That(r.Sent, Is.EqualTo(new[] { (1, count, "", 20L * count, 0) }));

        rate = 10000;
        Assert.That(r.C.UnitPrice(new UgcDesignInfo(11100001, 1, 1, 100)), Is.EqualTo(0), "the whole rate is free");
    }

    /// <summary>m_bEventSale (BuildDesignItems :1224, OnGameEventChanged @0x141b44d50 :1918-1932): taken when the list is built; a
    /// "SaleUgcDesign" change with the movie loaded takes it again and a sale that came or went flags updateDesignData. Another
    /// name (the compare is by case) and an edited item change nothing.</summary>
    [GameData]
    [Test] public void ADesignSaleThatComesOrGoesRedrawsTheList() {
        uint rate = 0;
        var r = new Rig();
        r.C.SaleRate = () => rate;
        r.Tick(2);
        r.C.Tick();
        Assert.That((r.C.EventSale, r.C.Dirty & 2), Is.EqualTo((false, 0)), "no sale at the build");
        rate = 5000;
        r.C.OnGameEventChanged("SaleUGCDesign");
        r.C.OnGameEventChanged("SaleRemake");
        Assert.That((r.C.EventSale, r.C.Dirty & 2), Is.EqualTo((false, 0)), "another name");
        r.C.OnGameEventChanged("SaleUgcDesign");
        Assert.That((r.C.EventSale, r.C.Dirty & 2), Is.EqualTo((true, 2)), "the sale came");
        r.C.Tick();
        Assert.That(r.C.Dirty & 2, Is.EqualTo(0), "updateDesignData ran");
        r.C.OnGameEventChanged("SaleUgcDesign");
        Assert.That(r.C.Dirty & 2, Is.EqualTo(0), "no change, no redraw");
        rate = 0;
        r.C.EditItem = Own(5);
        r.C.OnGameEventChanged("SaleUgcDesign");
        Assert.That(r.C.EventSale, Is.True, "an edited item keeps it");
        r.C.EditItem = null;
        r.C.OnGameEventChanged("SaleUgcDesign");
        Assert.That((r.C.EventSale, r.C.Dirty & 2), Is.EqualTo((false, 2)), "the sale went");
    }

    /// <summary>SetDesignDataImpl (@0x141b44e80): the rows on screen carry the sale's price after it came, and the list price after
    /// it went, without a new list.</summary>
    [GameData]
    [Test] public void AShownRowTakesTheSalePriceWhenTheSaleComes() {
        Packs();
        var tabs = DesignTabs(GameTables.Shared(packs, "en"));
        uint rate = 0;
        int id = 0;
        var r = new Rig(before: c =>
        {
            c.Categories = () => tabs;
            c.SaleRate = () => rate;
            c.Design = i => c.Model.Tables.UgcDesigns.Get(i)?.Info;
            c.Designs = () => c.Model.Tables.UgcDesigns.All.Where(d => d.Visible && d.Price > 1 && c.Model.Tables.Items.Get(d.ItemId) != null).Take(1).Select(d => d.Info);
            id = c.Designs().Single().ItemId;
        });
        var d = r.C.Design(id);
        string Sale(AsObject row) => Rt.ToString(r.C.Host.Get(row, "salePrice"));
        string At(uint x) => (string)new Func<string>(() => { rate = x; return (string)r.C.FillDesignEntry(d)["salePrice"]; })();
        string full = At(0), half = At(5000);
        Assert.That(half, Is.Not.EqualTo(full));
        rate = 0;
        var row = Shown(r).Rows.Single();
        Assert.That(Sale(row), Is.EqualTo(full));
        foreach (var (x, text) in new[] { (5000u, half), (0u, full) })
        {
            rate = x;
            r.C.OnGameEventChanged("SaleUgcDesign");
            r.C.Tick();
            r.Tick(3);
            row = Shown(r).Rows.Single();
            Assert.That((Sale(row), Rt.ToBoolean(r.C.Host.Get(row, "eventSale"))), Is.EqualTo((text, x > 0)), "rate " + x);
        }
        Assert.That(r.Errs, Is.Empty);
    }

    /// <summary>BuildDesignItems (:1222): a table without a design builds nothing; one whose designs are all refused builds an
    /// empty list.</summary>
    [GameData]
    [Test] public void ARefusedDesignListIsBuiltEmpty() {
        bool Built(params UgcDesignInfo[] designs)
        {
            var r = new Rig(before: c => c.Designs = () => designs);
            Assert.That(Shown(r).Rows, Is.Empty);
            Assert.That(r.Errs, Is.Empty);
            var slot = r.C.Host.Entity.Class.InstanceTraits.All.First(x => x.Local == "m_dpDesignItemsAll" && x.Kind == BindingKind.Slot);
            return r.C.Host.Entity.Slots[slot.Slot] is AsObject;   // not a public member
        }
        Assert.That(Built(new UgcDesignInfo(int.MaxValue, 1, 1, 100)), Is.True);
        Assert.That(Built(), Is.False);
    }

    /// <summary>vfunc_73 (@0x141b3bca0): the upload carries the edited item's uid in m_itemUid, the first number of its request, and
    /// keeps it through the design and image pick; a new item's is 0.</summary>
    [TestCase(77L)]
    [TestCase(0L)]
    [GameData]
    public void TheUploadNamesTheEditedItem(long uid) {
        var r = new Rig();
        r.C.EditItem = uid == 0 ? null : Own(uid);
        Assert.That(r.C.Open(), Is.True);
        Assert.That(r.M.Current.ItemUid, Is.EqualTo(uid));
        r.Ready();
        Assert.That(r.M.Current.ItemUid, Is.EqualTo(uid), "after the picks");
    }

    /// <summary>RefreshPreview (@0x1418a38a0) -> vfunc_ugc_4 (@0x141b3d770): the picked picture saved again in the paint program
    /// gives a new capture; the same write time or another dialog's file does nothing.</summary>
    [GameData]
    [Test] public void APictureSavedAgainIsCapturedAgain() {
        var r = new Rig();
        r.C.CaptureRenderTarget = (_, _, _, _, _) => true;
        r.Ready();
        r.M.DialogOpen = id => id == r.C.DialogId;
        r.M.ItemEditDialog = () => r.C;
        r.Tick(5);
        for (int i = 0; i < 3; i++) r.C.Tick();
        Assert.That(r.C.Capturing, Is.False);
        Assert.That(r.M.Current.File, Is.Not.Null);
        r.M.Update();
        Assert.That(r.C.Capturing, Is.False, "nothing changed");
        r.Fs.Written = 5;
        r.C.ThumbnailChanged(1);
        Assert.That(r.C.Capturing, Is.False, "another dialog");
        r.M.Update();
        Assert.That(r.C.Capturing, Is.True, "the new picture");
        for (int i = 0; i < 3; i++) r.C.Tick();
        r.M.Update();
        Assert.That(r.C.Capturing, Is.False, "once");
        Assert.That(r.Errs, Is.Empty);
    }

    /// <summary>FUN_141b3fb60 -> ChangeModel (uiugcitemeditdialog.cpp:1020, :1076): the first design picked before any model was shown
    /// brings its model, and a cleared one model 1.</summary>
    [GameData]
    [Test] public void TheFirstDesignBringsItsModel() {
        var r = new Rig();
        int model = r.C.GetModelIndexForItem(11100001);
        Assert.That(model, Is.Not.EqualTo(r.C.ModelIndex), "the movie opens on another model");
        r.C.OnCallback("onChangeModel", new object[] { -1 });
        Assert.That(r.C.OnChangeIndexDesign(r.Row(11100001)), Is.True);
        Assert.That(r.C.ModelIndex, Is.EqualTo(model));
        r.C.OnCallback("onChangeModel", new object[] { -1 });
        r.C.OnCallback("onChangeIndexDropDownGender", Array.Empty<object>());
        Assert.That(r.C.ModelIndex, Is.EqualTo(1));
    }

    /// <summary>CreateAvatar's SetLocked(1): the left button moves the model of every kind, the initialize button and another design put
    /// it back (ApplyPosition @0x1418ba280).</summary>
    [GameData]
    [Test] public void TheLeftButtonMovesTheModel() {
        var r = new Rig();
        void Drag()
        {
            r.C.Avatar.PivotHeight = 50;
            r.C.OnCallback("OnAvatarMouseDown", new object[] { 0 });
            r.C.OnCallback("OnAvatarMouseMove", new object[] { 100, 50, 0 });
            r.C.OnCallback("OnAvatarMouseUp", new object[0]);
            Assert.That(r.C.Avatar.Offset, Is.EqualTo((0f, 20f, -10f)), "model " + r.C.ModelIndex);
        }
        foreach (int model in new[] { 0, 1, 2, 3, 4 })
        {
            r.C.OnCallback("onChangeModel", new object[] { model });
            Drag();
            r.C.OnCallback("onClickInitialize", new object[0]);
            Assert.That(r.C.Avatar.Offset, Is.EqualTo((0f, 0f, 0f)), "initialize, model " + model);
        }
        Assert.That(r.C.OnChangeIndexDesign(r.Row(11100001)), Is.True);
        Drag();
        Assert.That(r.C.OnChangeIndexDesign(r.Row(11100001)), Is.True);
        Assert.That(r.C.Avatar.Offset, Is.EqualTo((0f, 0f, 0f)), "another design");
    }

    /// <summary>FUN_1418fec00(type, price, false) (uicommon.cpp:926, FUN_1418fec90 :912-922), the price text of the item edit,
    /// blueprint and merat market register fees (GitHub issue #140): the number with the currency's icon, meso 1, merat 3, and
    /// pay type 10 the red merat icon only with feature 0x43.</summary>
    [GameData]
    [Test] public void ThePriceTextCarriesTheCurrencyIcon() {
        Packs();
        var model = new UiModel(GameTables.Shared(packs, "en"));
        Assert.That(model.Tables.Common("s_common_payment"), Does.Contain("<img").IgnoreCase, "s_common_payment is the img markup");
        string merat = UgcItemEditDialogController.FormatPrice(model, 3, 1500);
        Assert.That(merat, Does.Contain("export_common_icon_merat").And.Contain("1,500"));
        Assert.That(UgcItemEditDialogController.FormatPrice(model, 1, 20000), Does.Contain("export_common_icon_meso_h21").And.Contain("20,000"));
        Assert.That(UgcItemEditDialogController.FormatPrice(model, 10, 5), Does.Contain("export_common_icon_merat"));
        model.Features.Add(Feature.RedMerat);
        Assert.That(UgcItemEditDialogController.FormatPrice(model, 10, 5), Does.Contain("export_common_icon_rbmerat"));
    }

    /// <summary>SetDesignPrice (uiugcitemeditdialog.cpp:1000-1016), a design row of the list: the list price only when it is not
    /// the sale price, the sale price with its currency's icon; nothing of the price while an item is edited.</summary>
    [GameData]
    [Test] public void ADesignRowCarriesItsPriceAndSalePrice() {
        var r = new Rig();
        int id = r.DesignId();
        var merat = r.C.FillDesignEntry(new UgcDesignInfo(id, 1, 3, 500, Price: 1000));
        Assert.That(merat, Is.Not.Null);
        Assert.That(merat["price"], Is.EqualTo("1,000"));
        Assert.That((string)merat["salePrice"], Does.Contain("export_common_icon_merat").And.Contain("500"));
        var meso = r.C.FillDesignEntry(new UgcDesignInfo(id, 1, 1, 20000, Price: 20000));
        Assert.That(meso["price"], Is.EqualTo(""));
        Assert.That((string)meso["salePrice"], Does.Contain("export_common_icon_meso_h21").And.Contain("20,000"));
        r.C.EditItem = Own(5);
        var edit = r.C.FillDesignEntry(new UgcDesignInfo(id, 1, 3, 500, Price: 1000));
        Assert.That(edit.ContainsKey("price") || edit.ContainsKey("salePrice") || edit.ContainsKey("eventSale"), Is.False);
    }

    /// <summary>SetSaleTag (unit_141347b10.cpp:640-653) from SetDesignPrice (uiugcitemeditdialog.cpp:1015): every design row carries
    /// its saleTag; a discount tag (4) below the list price adds s_common_saletag_sale with the whole percent off; no "n% off" for
    /// another tag, a sale price not below the list price or a percent that rounds to 0; nothing while an item is edited. The
    /// table's saleTag reaches the row through the design info.</summary>
    [GameData]
    [Test] public void ADesignRowCarriesItsSaleTag() {
        var r = new Rig();
        int id = r.DesignId();
        string fmt = r.C.Model.Tables.Common("s_common_saletag_sale");
        Assert.That(fmt, Is.Not.Null.And.Not.Empty, "s_common_saletag_sale in the string table");
        var off = r.C.FillDesignEntry(new UgcDesignInfo(id, 1, 3, 750, Price: 1000, SaleTag: 4));
        Assert.That(off["saleTag"], Is.EqualTo(4));
        Assert.That(off["saleTagText"], Is.EqualTo(Ms2.Quest.ClientFormat.Format(fmt, 25)));
        var tag1 = r.C.FillDesignEntry(new UgcDesignInfo(id, 1, 3, 750, Price: 1000, SaleTag: 1));
        Assert.That(tag1["saleTag"], Is.EqualTo(1));
        Assert.That(tag1.ContainsKey("saleTagText"), Is.False);
        var full = r.C.FillDesignEntry(new UgcDesignInfo(id, 1, 3, 1000, Price: 1000, SaleTag: 4));
        Assert.That(full["saleTag"], Is.EqualTo(4));
        Assert.That(full.ContainsKey("saleTagText"), Is.False, "no discount");
        var tiny = r.C.FillDesignEntry(new UgcDesignInfo(id, 1, 3, 999, Price: 1000, SaleTag: 4));
        Assert.That(tiny.ContainsKey("saleTagText"), Is.False, "0% off");
        var none = r.C.FillDesignEntry(new UgcDesignInfo(id, 1, 3, 750, Price: 1000));
        Assert.That(none["saleTag"], Is.EqualTo(0));
        var t = r.C.Model.Tables.UgcDesigns.Get(id);
        Assert.That(t.Info.SaleTag, Is.EqualTo(t.SaleTag));
        r.C.EditItem = Own(5);
        var edit = r.C.FillDesignEntry(new UgcDesignInfo(id, 1, 3, 750, Price: 1000, SaleTag: 4));
        Assert.That(edit.ContainsKey("saleTag") || edit.ContainsKey("saleTagText"), Is.False);
    }

    [GameData]
    [Test] public void ANoAnswerSendsNothing() {
        var r = new Rig();
        r.Ready();
        if (r.Count == 0) Assert.Ignore("the movie's count starts at 0");
        r.C.OnClickMake(0);
        r.Terms[0].InvokeCallback(1, null);
        Assert.That(r.Sent, Is.Empty);
    }

    [GameData]
    [Test] public void AChangedPriceIsRefused() {
        var r = new Rig();
        r.Ready();
        Assert.That(r.C.Send(1, 0), Is.False);
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That(r.Sent, Is.Empty);
    }

    [GameData]
    [Test] public void NoMoneyOrNoVoucherSendsNothing() {
        var r = new Rig();
        r.Ready();
        int count = r.Count;
        long total = 100L * count;
        r.C.HasFunds = (_, _) => false;
        Assert.That(r.C.Send(total, 0), Is.False, "no money");
        Assert.That(r.C.Send(total, 1), Is.False, "the meret flag without a voucher");
        Assert.That((r.Sounds, r.Triggers.Count), Is.EqualTo((0, 0)), "no sound and no guide trigger for a refused make");
        r.C.VoucherCount = () => 1;
        r.C.HasFunds = (_, _) => true;
        Assert.That(r.C.Send(total, 1), Is.True);
        Assert.That(r.Sent, Has.Count.EqualTo(1));
        Assert.That(r.Sent[0].Meret, Is.EqualTo(1));
    }

    [GameData]
    [Test] public void APlayerWithoutTheMoneyIsNotSentAMake() {
        var r = new Rig();
        r.Ready();
        int count = r.Count;
        if (count == 0) Assert.Ignore("the movie's count starts at 0");
        r.C.Design = id => new UgcDesignInfo(id, 1, 3, 100);   // merat
        r.C.Model.Player.Mesos = 1_000_000; r.C.Model.Player.Merats = 0;
        Assert.That(r.C.Send(100L * count, 0), Is.False, "no merat");
        Assert.That(r.Sent, Is.Empty);
        r.C.Model.Player.Merats = 100L * count;
        Assert.That(r.C.Send(100L * count, 0), Is.True);
        Assert.That(r.Sent, Has.Count.EqualTo(1));
    }

    [GameData]
    [Test] public void AShortfallShowsItsCurrencysNotice() {
        var r = new Rig();
        r.Ready();
        int count = r.Count;
        if (count == 0) Assert.Ignore("the movie's count starts at 0");
        var lack = new List<int>();
        r.C.LackCurrency = lack.Add;
        r.C.Model.Player.Mesos = 0;
        Assert.That(r.C.Send(100L * count, 0), Is.False);
        r.C.VoucherCount = () => 0;
        Assert.That(r.C.Send(100L * count, 1), Is.False, "the meret flag without a voucher asks nothing");
        Assert.That(lack, Is.EqualTo(new[] { 1 }));
        Assert.That(r.Sent, Is.Empty);
    }

    [GameData]
    [Test] public void AVoucherAsksTheMeretBox() {
        var r = new Rig();
        r.Ready();
        if (r.Count == 0) Assert.Ignore("the movie's count starts at 0");
        r.C.Voucher = () => "Voucher";
        r.C.VoucherCount = () => 99;
        Assert.That(r.C.OnClickMake(0), Is.True);
        var box = r.Terms[0];
        var t = r.C.Model.Tables;
        Assert.That(box.Type, Is.EqualTo(0x1c), "the terms box with two check boxes");
        Assert.That(box.Check1, Does.Contain("Voucher"));
        Assert.That(box.Check1, Is.EqualTo(t.ReplaceObjectAndValueWords(
            Ms2.Quest.ClientFormat.Format(t.Common("s_ugc_edit_terms_coupon_agree"), "Voucher"), r.C.Model.ShownSelfName)));
        box.InvokeCallback(0, null);
        Assert.That(r.Sent, Has.Count.EqualTo(1));
        Assert.That(r.Sent[0].Meret, Is.EqualTo(1));
        Assert.That(r.Triggers, Is.EqualTo(new[] { 11 }));
    }

    [GameData]
    [Test] public void TheScreenshotModeAsksFirst() {
        var r = new Rig();
        r.Ready();
        if (r.Count == 0) Assert.Ignore("the movie's count starts at 0");
        r.C.ScreenshotMode = () => true;
        int saved = -1;
        r.C.SaveScreenshot = k => saved = k;
        r.C.OnClickMake(0);
        r.Terms[0].InvokeCallback(0, null);
        Assert.That(r.Sent, Is.Empty, "the screenshot box comes first");
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That(r.Boxes[0].EnterAllowed, Is.False, "Enter does not answer it");
        r.Boxes[0].InvokeCallback(0, null);
        Assert.That(r.Sent, Has.Count.EqualTo(1));
        Assert.That(saved, Is.EqualTo(1));
    }

    [GameData]
    [Test] public void ABannedNameIsRefused() {
        var r = new Rig();
        r.Ready();
        if (r.Count == 0) Assert.Ignore("the movie's count starts at 0");
        r.C.BanText = n => "banned";
        Assert.That(r.C.OnClickMake(0), Is.False);
        Assert.That(r.Boxes.Select(b => b.Msg), Is.EqualTo(new[] { "banned" }));
        Assert.That(r.Terms, Is.Empty);
    }

    [GameData]
    [Test] public void AnImageThatIsNotThePreviewedOneAsksAgain() {
        var r = new Rig();
        r.Ready();
        if (r.Count == 0) Assert.Ignore("the movie's count starts at 0");
        Assert.That(r.C.OnClickMake(1), Is.False, "image 1 was never previewed");
        Assert.That(r.BoxIds, Does.Contain(0x2e2));
        Assert.That(r.Terms, Is.Empty);
    }

    [GameData]
    [Test] public void TheMakeResultNoticesAndCloses() {
        var r = new Rig();
        r.C.OnMakeResult(0);
        Assert.That(r.Common, Is.EqualTo(new[] { 0x464 }));
        Assert.That(r.C.IsClosed, Is.False);
        r.C.OnMakeResult(7);
        Assert.That(r.Closed(), Is.True);
    }

    [GameData]
    [Test] public void ADesignRowCarriesTheSlotNameGenderCategoryAndOrder() {
        var r = new Rig();
        int id = r.DesignId();
        var row = r.C.FillDesignEntry(new UgcDesignInfo(id, 1, 0, 100, true, 0, 60004, 7));
        Assert.That(row, Is.Not.Null);
        var data = r.C.Model.Tables.Items.Get(id);
        int gender = data.GenderLimit switch { 2 => 3, 0 => 1, 1 => 2, _ => 0 };
        Assert.That((row["itemID"], row["itemName"], row["slotMax"], row["gender"], row["category"], row["displayOrder"]),
            Is.EqualTo(((object)(uint)id, (object)r.C.Model.Tables.ItemName(id), (object)1, (object)gender, (object)60004, (object)7)));
        Assert.That(row["iconData"], Is.Not.Null);
        Assert.That(r.C.Model.Tables.Items.Get(1999999999), Is.Null);
        Assert.That(r.C.FillDesignEntry(new UgcDesignInfo(1999999999, 1, 0, 100)), Is.Null, "an id without item data");
    }

    [GameData]
    [Test] public void TheRenameBoxStartsTheNextUpload() {
        var r = new Rig();
        r.Ready();
        r.PickFile();
        r.C.ShowRenameBox(r.MadeItem());
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That(r.Boxes[0].Type, Is.EqualTo(0x11));
        var before = r.M.Current;
        r.Boxes[0].InvokeCallback(0, null);
        Assert.That(r.M.Current, Is.Not.SameAs(before), "a new upload");
        Assert.That(r.C.ItemId, Is.EqualTo(0), "the item cleared");
        Assert.That(r.C.IsClosed, Is.False);
    }

    /// <summary>ShowRenameBox (uiugcitemeditdialog.cpp:1998-2002): no box before the chained icon upload is attached; then the made
    /// item's slot draws the captured icon (SetName of UGC_ICON_CAPTURE_FILE_FULL_PATH, CItem::GetIconPath item.cpp:2321) until the
    /// box's button clears it (:2117).</summary>
    [GameData]
    [Test] public void TheRenameBoxItemShowsTheCapturedIconUntilItsButton() {
        var r = new Rig();
        r.Ready();
        r.PickFile(prepared: false);
        var made = r.MadeItem();
        string designIcon = made.GetIconPath(r.C.Model.Tables);
        r.C.ShowRenameBox(made);
        Assert.That(r.Boxes, Is.Empty, "no chained icon upload yet");
        r.PickFile();
        r.C.ShowRenameBox(made);
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That(r.M.CaptureFilePath, Is.Not.Empty.And.Not.EqualTo(designIcon));
        Assert.That(r.Boxes[0].ItemEntry.Item.GetIconPath(r.C.Model.Tables), Is.EqualTo(r.M.CaptureFilePath));
        r.Boxes[0].InvokeCallback(0, null);
        Assert.That(made.IconName, Is.Empty);
        Assert.That(made.GetIconPath(r.C.Model.Tables), Is.EqualTo(designIcon));
    }

    /// <summary>SetName goes on the bag's CItem (FindItemByUid, uiugcitemeditdialog.cpp:1999-2002): while the box is up every view of
    /// that bag item (another slot copy, the quick slot path of the record) draws the capture and the bag redraws the item; the
    /// button clears it for all of them (:2117). CItem::Clone (item.cpp:2709) leaves m_strName out.</summary>
    [GameData]
    [Test] public void TheCapturedIconIsOnTheBagItemForEveryViewUntilTheButton() {
        var r = new Rig();
        r.Ready();
        r.PickFile();
        var changed = new List<long>();
        r.M.ItemIconChanged = changed.Add;
        var tables = r.C.Model.Tables;
        var record = new Ms2.Net.Packets.EquipItem { Id = r.DesignId(), Uid = 0x99, Rarity = 1, Amount = 1 };
        var shown = InventoryController.ToItem(record, tables.Items);
        var slot = InventoryController.ToItem(record, tables.Items);
        string designIcon = slot.GetIconPath(tables);
        r.C.ShowRenameBox(shown);
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That(record.IconName, Is.EqualTo(r.M.CaptureFilePath), "on the bag record");
        Assert.That(slot.GetIconPath(tables), Is.EqualTo(r.M.CaptureFilePath), "another view of the bag item");
        Assert.That(Ms2.Ui.Items.Item.GetIconPath(record, tables.Items.Get(record.Id), tables), Is.EqualTo(r.M.CaptureFilePath), "the record's path");
        Assert.That(changed, Is.EqualTo(new[] { 0x99L }), "the bag redraws the item");
        Assert.That(slot.Clone().IconName, Is.Empty, "CItem::Clone leaves m_strName out");
        Assert.That(slot.Clone().GetIconPath(tables), Is.EqualTo(designIcon));
        Assert.That(record.Clone().IconName, Is.Empty);
        r.Boxes[0].InvokeCallback(0, null);
        Assert.That(record.IconName, Is.Empty);
        Assert.That(slot.GetIconPath(tables), Is.EqualTo(designIcon));
        Assert.That(changed, Is.EqualTo(new[] { 0x99L, 0x99L }));
    }

    [GameData]
    [Test] public void AnEditClosesAfterTheRenameBox() {
        var r = new Rig();
        r.C.EditItem = Own(77);
        r.Ready();
        r.PickFile();
        r.C.ShowRenameBox(r.MadeItem());
        r.Boxes[0].InvokeCallback(0, null);
        Assert.That(r.Closed(), Is.True);
    }

    /// <summary>OnRenameBox (uiugcitemeditdialog.cpp:2112-2127) after a failed start (BeginUpload's 0x2e7 notice): the dialog
    /// closes, which zeroes the edit item (vfunc_67), so Restart then runs on the movie still playing its close tween (the item
    /// cleared, the movie's restart); once the movie is gone (m_30 = 0) the same button restarts nothing.</summary>
    [GameData]
    [Test] public void AFailedStartClosesThenRestartsTheClosingMovie() {
        var r = new Rig();
        r.Ready();
        r.PickFile();
        var calls = new List<string>();
        r.C.ItemWorn = id => calls.Add("worn " + id);
        r.C.ShowRenameBox(r.MadeItem());
        var box = r.Boxes[0];
        r.M.Mode = () => 1;
        box.InvokeCallback(0, null);
        Assert.That(r.Common, Does.Contain(0x2e7), "BeginUpload's notice");
        Assert.That(calls, Is.EqualTo(new[] { "worn 0" }), "Restart ran after the close");
        Assert.That(r.Closed(), Is.True);
        r.C.Host.Unload();   // the closed dialog's swf unloads (OnEndClose, uidialog.cpp:893): m_30 = 0
        calls.Clear();
        box.InvokeCallback(0, null);
        Assert.That(calls, Is.Empty, "no restart without the movie");
        Assert.That(r.Errs, Is.Empty);
    }

    [GameData]
    [Test] public void TheCategoryClearsTheDesign() {
        var r = new Rig();
        r.Ready();
        var tab = new AsObject();
        r.C.Host.Set(tab, "sortGender", true);
        r.C.OnCallback("onChangeIndexDropDownCategory", new object[] { tab });
        Assert.That(r.C.ItemId, Is.EqualTo(0));
    }

    /// <summary>The picked image previews on the design item's meshes only; after the make's restart or a category change (no
    /// design item) it goes on no mesh, so the player's own items are not painted over.</summary>
    [GameData]
    [Test] public void AClearedDesignPreviewsTheImageOnNoMesh() {
        var r = new Rig();
        r.Ready();
        Assert.That(r.C.PreviewMesh(), Is.EqualTo(r.C.Model.Tables.Items.Get(11100001)?.UccMesh ?? ""), "the design item's mesh");
        r.PickFile();
        r.C.ShowRenameBox(r.MadeItem());
        r.Boxes[0].InvokeCallback(0, null);
        Assert.That(r.C.ItemId, Is.EqualTo(0));
        Assert.That(r.C.PreviewMesh(), Is.Null, "after the make's restart");
        r.Ready();
        Assert.That(r.C.PreviewMesh(), Is.Not.Null);
        r.C.OnCallback("onChangeIndexDropDownCategory", new object[] { new AsObject() });
        Assert.That(r.C.PreviewMesh(), Is.Null, "after a category change");
    }

    [GameData]
    [Test] public void TheImageTooltipIsTheRowText() {
        var r = new Rig();
        var renderer = new AsObject();
        var data = new AsObject();
        r.C.Host.Set(data, "tooltip", "a.png");
        r.C.Host.Set(renderer, "data", data);
        Assert.That(r.C.GetTooltip(new object[] { "image", renderer }), Is.Not.Null);
        Assert.That(r.C.GetTooltip(new object[] { "other", renderer }), Is.Null);

        // uiugcitemeditdialog.cpp:586-592: a design row shows its item, one that is no design shows nothing
        var known = r.C.Model.Tables.UgcDesigns.All.First(d => r.C.Model.Tables.Items.Get(d.ItemId) != null);
        r.C.Design = id => id == known.ItemId ? new UgcDesignInfo(id, 1, 1, 100) : null;
        r.C.Host.Set(renderer, "data", r.Row(known.ItemId));
        Assert.That(r.C.GetTooltip(new object[] { "design", renderer })?["itemName"], Is.EqualTo(r.C.Model.Tables.ItemName(known.ItemId)));
        r.C.Host.Set(renderer, "data", r.Row(1));
        Assert.That(r.C.GetTooltip(new object[] { "design", renderer }), Is.Null);
    }

    [GameData]
    [Test] public void TheNameLimitsComeFromTheConstants() {
        Packs();
        var t = GameTables.Shared(packs, "en");
        var k = FeatureElements.Constants(packs);
        Assert.That(t.UgcNameLengthMin, Is.EqualTo(k.Int("UgcNameLengthMin", 3)));
        Assert.That(t.UgcNameLengthMax, Is.EqualTo(k.Int("UgcNameLengthMax", 14)));
        Assert.That(t.UgcShopSellMinPrice, Is.GreaterThanOrEqualTo(0));
        Assert.That(t.UgcShopSellMaxPrice, Is.GreaterThanOrEqualTo(t.UgcShopSellMinPrice));
    }

    [GameData]
    [Test] public void AFullBagStopsAWearableDesignButNotAnInstallOne() {
        var r = new Rig();
        r.C.ItemTab = _ => 1;
        r.C.EmptySlotCount = _ => 0;
        r.Ready();
        if (r.Count == 0) Assert.Ignore("the movie's count starts at 0");
        Assert.That(r.C.OnClickMake(0), Is.False, "a wearable item needs a free bag slot");
        Assert.That(r.Terms, Is.Empty);
        r.C.ContentKind = _ => 2;
        Assert.That(r.C.OnClickMake(0), Is.True, "an install item skips the bag check");
        Assert.That(r.Terms, Has.Count.EqualTo(1));
    }

    /// <summary>BuildDesignItems with an edited item (uiugcitemeditdialog.cpp:1203-1216): the list holds that item alone, the category
    /// and gender lists are off, no price; every design of the table as the edited item, a few of them through the movie.</summary>
    [GameData]
    [Test] public void AnEditedItemIsTheOnlyRow() {
        Packs();
        var t = GameTables.Shared(packs, "en");
        var tabs = DesignTabs(t);
        var ids = t.UgcDesigns.All.Where(d => t.Items.Get(d.ItemId) != null).Select(d => d.ItemId).ToList();
        foreach (int id in new[] { ids[0], ids[ids.Count / 2], ids[^1] })
        {
            var item = Ms2.Ui.Items.Item.Create(t.Items, id, 4);
            item.Uid = 77; item.Count = 3;
            var r = new Rig(before: c => { c.Categories = () => tabs; c.EditItem = item; });
            var (rows, on) = Shown(r);
            Assert.That((rows.Count, on), Is.EqualTo((1, (false, false))), "item " + id);
            object Of(string k) => r.C.Host.Get(rows[0], k);
            Assert.That(((int)Rt.ToNumber(Of("itemID")), Rt.ToString(Of("itemName")), (int)Rt.ToNumber(Of("slotMax")), (int)Rt.ToNumber(Of("category")),
                (int)Rt.ToNumber(Of("displayOrder")), Rt.ToString(Of("salePrice"))), Is.EqualTo((id, t.ItemName(id), 3, 0, 1, "")));
            Assert.That(Of("iconData"), Is.InstanceOf<AsObject>());
            Assert.That(Of("price") is null or Undefined, Is.True, "no list price");
        }
        var all = new Rig(before: c => { c.Categories = () => tabs; c.Designs = () => t.UgcDesigns.All.Select(d => d.Info); });
        Assert.That(ids.Where(id => all.C.FillEditItemEntry(Ms2.Ui.Items.Item.Create(t.Items, id, 1)) == null), Is.Empty);
        TestContext.Out.WriteLine($"{ids.Count} designs as the edited item");
        var (designs, keep) = Shown(all);
        Assert.That((designs.Count > 100, keep), Is.EqualTo((true, (true, true))), "a new design keeps the lists");
        var (none, off) = Shown(new Rig(before: c => { c.Categories = () => tabs; c.EditItem = Own(77); }));
        Assert.That((none.Count, off), Is.EqualTo((0, (false, false))), "an edited item without a slot: an empty list, not the designs");
    }

    /// <summary>The movie shows only the rows of the picked category, so the real category list (the first one's id is 0, all).</summary>
    static List<UgcCategory> DesignTabs(GameTables t) => Ms2.Ui.Shop.ShopCategoryTable.Of(packs).StaticTabs(99999).Where(x => x.IsSort)
        .Select(x => new UgcCategory(t.CategoryName(x.NameId), x.Id, x.SortGender)).ToList();

    /// <summary>An edited item of that uid without data in the item table.</summary>
    static Ms2.Ui.Items.Item Own(long uid) { var it = Ms2.Ui.Items.Item.Create(new Ms2.Ui.Items.ItemData(), 1); it.Uid = uid; return it; }

    /// <summary>The movie's shown design rows, and whether its category and gender lists are on.</summary>
    static (List<AsObject> Rows, (bool Category, bool Gender) On) Shown(Rig r)
    {
        var h = r.C.Host;
        var panel = (AsObject)h.Child("m_designItem");
        AsObject Of(string n) => (AsObject)h.Get(panel, n);
        var dp = (AsObject)h.Get(Of("m_list"), "dataProvider");
        var rows = Enumerable.Range(0, (int)Rt.ToNumber(h.Get(dp, "length"))).Select(i => (AsObject)h.Invoke(dp, "requestItemAt", i)).ToList();
        bool On(string n) => Rt.ToBoolean(h.Get(Of(n), "enabled"));
        return (rows, (On("m_dropDownCategory"), On("m_dropDownGender")));
    }

    [GameData]
    [Test] public void ClosingForgetsTheEditedItem() {
        var r = new Rig();
        r.C.EditItem = Own(77);
        r.C.Close();
        Assert.That(r.C.EditItem, Is.Null, "the next design is a new item, not the old one's edit");
    }

    [GameData]
    [Test] public void AModeOfOneRefusesTheOpen() {
        var r = new Rig();
        r.C.Close();
        r.M.Mode = () => 1;
        Assert.That(r.C.Open(), Is.False);
        Assert.That(r.Common, Does.Contain(0x2e7));
    }

    /// <summary>FUN_141b3fb60 (uiugcitemeditdialog.cpp:1020-1083) dresses a PC only through the design's model; an equip item without
    /// one (itemPreset 0 or no model row) leaves the own items as they are, never a throw.</summary>
    [GameData]
    [Test] public void ADesignWithoutAModelLeavesThePcsOwnItems() {
        var r = new Rig();
        var t = r.C.Model.Tables;
        int badId = 0; Ms2.Ui.Items.ItemData badData = null;
        foreach (var id in ItemFunctionSweepTests.ItemIds(packs))
            if (t.Items.Get(id) is { IsEquip: true } d && t.ItemModels.ForItem(d) == null) { badId = id; badData = d; break; }
        if (badId == 0) Assert.Ignore("every equip item has a model in this data set");
        r.C.Design = id => id == badId ? new UgcDesignInfo(badId, 1, 0, 100) : null;
        r.C.Gender = () => badData.GenderLimit == 2 ? 0 : badData.GenderLimit;
        r.C.OnCallback("onChangeModel", new object[] { 1 });
        Assert.That(r.C.OnChangeIndexDesign(r.Row(badId)), Is.True);
        var own = new List<Ms2.Net.Packets.EquipItem> { new() { Id = 1, Uid = 1, Slot = Ms2.Net.Packets.EquipSlot.SH } };
        Assert.That(r.C.DressPc(own), Is.SameAs(own));
    }

    /// <summary>OnChangeModel (@0x141b434c0, uiugcitemeditdialog.cpp:1665-1678): back on a model made before, SetItem(m_spItem)
    /// dresses it and faces it again; ClearDesign (@0x141b40220) is SetItem(0), the PC back to its own items.</summary>
    [GameData]
    [Test] public void AModelShownAgainWearsThePickedDesignAndAClearTakesItOff() {
        var r = new Rig();
        var t = r.C.Model.Tables;
        r.C.Design = id => t.UgcDesigns.Get(id)?.Info;
        int id = 0; Ms2.Ui.Items.ItemData data = null;
        foreach (var row in t.UgcDesigns.All)
            if (t.Items.Get(row.ItemId) is { IsEquip: true } d && t.ItemModels.Get(d.ItemPreset)?.FirstSlotType == 7)
            { id = row.ItemId; data = d; break; }
        Assert.That(id, Is.Not.EqualTo(0), "a slot-7 equip design");
        r.C.Gender = () => data.GenderLimit == 2 ? 0 : data.GenderLimit;
        var worn = new List<int>();
        r.C.ItemWorn = worn.Add;
        r.C.OnCallback("onChangeModel", new object[] { 1 });
        Assert.That(r.C.Avatar.Angle.Z, Is.EqualTo(270f));
        r.C.OnCallback("onChangeModel", new object[] { 3 });
        Assert.That(r.C.OnChangeIndexDesign(r.Row(id)), Is.True);
        worn.Clear();
        r.C.OnCallback("onChangeModel", new object[] { 1 });
        Assert.That(worn, Is.EqualTo(new[] { id }), "model 1 shown again wears the picked design");
        Assert.That(r.C.Avatar.Angle.Z, Is.EqualTo(90f), "and faces the design's start angle (slot 7)");
        worn.Clear();
        r.C.OnCallback("onChangeIndexDropDownGender", Array.Empty<object>());
        Assert.That(worn, Is.EqualTo(new[] { 0 }), "ClearDesign takes the design off");
    }

    /// <summary>Only UIAvatarPC::vfunc_1 (@0x1418ba9f0) installs CLimitCharRotate; the cube (@0x1418bd9a0) and the mount
    /// (@0x1418be280) keep m_spRotLimit empty, so UIAvatarBase::vfunc_12 (uiavatarbase.cpp:280-286) pitches them freely.</summary>
    [GameData]
    [Test] public void OnlyThePcModelsTakeTheCharTurnLimit() {
        foreach (int model in new[] { 3, 4 })
        {
            var r = new Rig();
            r.C.RotateLimit = new AvatarRotateLimit(340f, 20f);
            r.C.OnCallback("onChangeModel", new object[] { model });
            r.C.OnCallback("OnAvatarMouseDown", new object[] { 1 });
            r.C.OnCallback("OnAvatarMouseMove", new object[] { 0, -200, 1 });
            Assert.That(r.C.Avatar.Angle.Y, Is.EqualTo(70f).Within(0.01f), $"model {model} has no char turn limit");
        }
        var pc = new Rig();
        pc.C.RotateLimit = new AvatarRotateLimit(340f, 20f);
        pc.C.OnCallback("onChangeModel", new object[] { 0 });   // model 1 is made by the open, before the limit is set
        pc.C.OnCallback("OnAvatarMouseDown", new object[] { 1 });
        pc.C.OnCallback("OnAvatarMouseMove", new object[] { 0, -200, 1 });
        Assert.That(pc.C.Avatar.Angle.Y, Is.Not.EqualTo(70f).Within(0.01f), "the PC model keeps the limit");
    }

    /// <summary>GetModelIndexForItem (@0x141b42b20, uiugcitemeditdialog.cpp:1557) picks 0/1/2 for equips by gender and
    /// job, 3 for install items (cubes), and 4 for ride items (mounts); FUN_141b3fb60 calls ChangeModel when needed.</summary>
    [GameData]
    [Test] public void GetModelIndexForItemAndDefaultBodyDressMatchClient() {
        var r = new Rig();
        var t = r.C.Model.Tables;
        r.C.Design = id => t.UgcDesigns.Get(id)?.Info;
        r.C.Gender = () => 0;   // male local player
        r.C.JobGroup = () => 10;

        int maleEquip = 0, femaleEquip = 0, cubeId = 0, rideId = 0;
        foreach (var row in t.UgcDesigns.All)
        {
            var d = t.Items.Get(row.ItemId);
            if (d == null) continue;
            if (maleEquip == 0 && d.IsEquip && d.GenderLimit == 0 && d.JobLimit.Count == 0 && t.ItemModels.ForItem(d)?.SlotTypes.Count > 0) maleEquip = row.ItemId;
            if (femaleEquip == 0 && d.IsEquip && d.GenderLimit == 1 && t.ItemModels.ForItem(d)?.SlotTypes.Count > 0) femaleEquip = row.ItemId;
            if (cubeId == 0 && d.IsInstallItem) cubeId = row.ItemId;
            if (rideId == 0 && d.IsRideItem) rideId = row.ItemId;
        }
        Assert.That(r.C.ModelGender(0), Is.EqualTo(0), "model 0 = own gender default body");
        Assert.That(r.C.ModelGender(1), Is.EqualTo(0), "model 1 = local player");
        Assert.That(r.C.ModelGender(2), Is.EqualTo(1), "model 2 = opposite gender default body");
        Assert.That(r.C.ModelGender(3), Is.EqualTo(-1), "model 3 = cube");
        Assert.That(r.C.ModelGender(4), Is.EqualTo(-1), "model 4 = mount");

        r.C.OnCallback("onChangeModel", new object[] { 1 });
        if (maleEquip != 0) Assert.That(r.C.GetModelIndexForItem(maleEquip), Is.EqualTo(1));
        if (femaleEquip != 0) Assert.That(r.C.GetModelIndexForItem(femaleEquip), Is.EqualTo(2));
        if (cubeId != 0) Assert.That(r.C.GetModelIndexForItem(cubeId), Is.EqualTo(3));
        if (rideId != 0) Assert.That(r.C.GetModelIndexForItem(rideId), Is.EqualTo(4));

        // On model 0 (default own-gender body), own-gender equip stays on model 0 and wears ONLY the design (no own items)
        r.C.OnCallback("onChangeModel", new object[] { 0 });
        if (maleEquip != 0)
        {
            Assert.That(r.C.GetModelIndexForItem(maleEquip), Is.EqualTo(0));
            Assert.That(r.C.OnChangeIndexDesign(r.Row(maleEquip)), Is.True);
            var own = new List<Ms2.Net.Packets.EquipItem> { new() { Id = 1, Uid = 101, Slot = Ms2.Net.Packets.EquipSlot.SH } };
            var body0 = r.C.DressPc(own, 0);
            Assert.That(body0.Select(e => e.Id), Is.EqualTo(new[] { maleEquip }), "default body 0 omits own items");
        }
        // Opposite-gender default body 2 wears an opposite-gender equip (omitting own items)
        if (femaleEquip != 0)
        {
            Assert.That(r.C.OnChangeIndexDesign(r.Row(femaleEquip)), Is.True);
            var own = new List<Ms2.Net.Packets.EquipItem> { new() { Id = 1, Uid = 101, Slot = Ms2.Net.Packets.EquipSlot.SH } };
            var body2 = r.C.DressPc(own, 2);
            Assert.That(body2.Select(e => e.Id), Is.EqualTo(new[] { femaleEquip }), "default body 2 wears opposite-gender design only");
        }
    }

    /// <summary>UpdateCapture (@0x141b41cd0) waits one frame (m_nCapture 1 -> 2), then calls SaveCapture (@0x141b41a80)
    /// and clears Capturing.</summary>
    [GameData]
    [Test] public void ThumbnailCaptureWaitsOneFrameThenSavesAndClears() {
        var r = new Rig();
        var captures = new List<(int L, int T, int R, int B, string Path)>();
        r.C.CaptureRenderTarget = (l, t, ri, b, path) => { captures.Add((l, t, ri, b, path)); return true; };
        r.C.OnCallback("onChangeModel", new object[] { 1 });
        r.C.OnCallback("onStartCapture", new object[] { 10, 20, 100, 120 });
        Assert.That(r.C.Capturing, Is.True);

        // Frame 1: advances m_nCapture 1 -> 2 without capturing yet
        r.C.Tick();
        Assert.That(captures, Is.Empty);
        Assert.That(r.C.Capturing, Is.True);

        // Frame 2: runs SaveCapture and resets m_nCapture = 0
        r.C.Tick();
        Assert.That(captures, Has.Count.EqualTo(1));
        Assert.That((captures[0].L, captures[0].T, captures[0].R, captures[0].B), Is.EqualTo((10, 20, 110, 140)));
        Assert.That(r.C.Capturing, Is.False);
    }

    /// <summary>UpdateCapture (@0x141b41cd0) from the frame tick: a capture started by onStartCapture ends on the second frame.</summary>
    [GameData]
    [Test] public void TwoTicksAfterStartCaptureEndTheCapture() {
        var r = new Rig();
        r.C.OnCallback("onChangeModel", new object[] { 1 });
        r.C.OnCallback("onStartCapture", new object[] { 10, 20, 100, 120 });
        Assert.That(r.C.Capturing, Is.True);
        r.C.Tick();
        Assert.That(r.C.Capturing, Is.True, "the first frame only advances");
        r.C.Tick();
        Assert.That(r.C.Capturing, Is.False, "the second frame saves and ends the capture");
    }

    /// <summary>FUN_141b3fb60: a picked cube design (an install item) changes the preview to model 3.</summary>
    [GameData]
    [Test] public void ACubeDesignShowsTheCubeModel() {
        var r = new Rig();
        var t = r.C.Model.Tables;
        r.C.Design = id => t.UgcDesigns.Get(id)?.Info;
        r.C.Gender = () => 0;
        int cube = t.UgcDesigns.All.Select(row => row.ItemId).FirstOrDefault(id => t.Items.Get(id) is { IsInstallItem: true });
        if (cube == 0) Assert.Ignore("no cube design in this data set");
        r.C.OnCallback("onChangeModel", new object[] { 1 });
        Assert.That(r.C.OnChangeIndexDesign(r.Row(cube)), Is.True);
        Assert.That(r.C.ModelIndex, Is.EqualTo(3));
    }

    /// <summary>UIAvatarPC models 0 and 2 are default bodies: an own-gender design on model 0 is worn without the player's items.</summary>
    [GameData]
    [Test] public void TheDefaultBodyWearsOnlyTheDesign() {
        var r = new Rig();
        var t = r.C.Model.Tables;
        r.C.Design = id => t.UgcDesigns.Get(id)?.Info;
        r.C.Gender = () => 0;
        int equip = t.UgcDesigns.All.Select(row => row.ItemId).FirstOrDefault(id => t.Items.Get(id) is { IsEquip: true, GenderLimit: 0, JobLimit.Count: 0 } d
            && t.ItemModels.ForItem(d)?.SlotTypes.Count > 0 && !Ms2.Ui.Items.WornEquipment.IsWeapon(d, t.ItemModels));
        if (equip == 0) Assert.Ignore("no male equip design in this data set");
        r.C.OnCallback("onChangeModel", new object[] { 0 });
        Assert.That(r.C.OnChangeIndexDesign(r.Row(equip)), Is.True);
        Assert.That(r.C.ModelIndex, Is.EqualTo(0), "an own-gender design stays on the default body");
        var own = new List<Ms2.Net.Packets.EquipItem> { new() { Id = 1, Uid = 101, Slot = Ms2.Net.Packets.EquipSlot.SH } };
        Assert.That(r.C.DressPc(own).Select(e => e.Id), Is.EqualTo(new[] { equip }), "the default body omits the player's items");
    }

    /// <summary>OnChangeModel (@0x141b434c0): ShowAvatar comes before SetItem, so the design goes on the model just shown.</summary>
    [GameData]
    [Test] public void AModelSwitchShowsTheNewModelBeforeTheDesignIsWorn() {
        var r = new Rig();
        r.Ready();
        r.C.OnCallback("onChangeModel", new object[] { 1 });
        var calls = new List<string>();
        r.C.ModelChanged = m => calls.Add("show " + m);
        r.C.ItemWorn = id => calls.Add("worn " + id);
        r.C.OnCallback("onChangeModel", new object[] { 3 });
        r.C.OnCallback("onChangeModel", new object[] { 1 });
        Assert.That(calls, Is.EqualTo(new[] { "show 3", "worn 11100001", "show 1", "worn 11100001" }));
    }

    /// <summary>GetModelIndexForItem (uiugcitemeditdialog.cpp:1566-1568): only a weapon (FUN_14053d2f0) asks IsJobRecommended;
    /// a job-limited armour of the player's gender stays on the player's model.</summary>
    [GameData]
    [Test] public void OnlyAWeaponAsksForTheRecommendedJob() {
        var r = new Rig();
        var t = r.C.Model.Tables;
        r.C.Gender = () => 0;
        const int job = 10;
        r.C.JobGroup = () => job;
        int armour = 0, weapon = 0;
        foreach (var row in t.UgcDesigns.All)
        {
            var d = t.Items.Get(row.ItemId);
            if (d == null || !d.IsEquip || !d.IsGenderAllowed(0) || d.IsJobRecommended(job)) continue;
            bool isWeapon = Ms2.Ui.Items.WornEquipment.IsWeapon(d, t.ItemModels);
            if (armour == 0 && !isWeapon && d.JobLimit.Count > 0) armour = d.Id;
            if (weapon == 0 && isWeapon && d.JobLimit.Count == 0) weapon = d.Id;
            if (armour != 0 && weapon != 0) break;
        }
        if (armour == 0 && weapon == 0) Assert.Ignore("no job-limited armour or unrecommended weapon in this data set");
        r.C.OnCallback("onChangeModel", new object[] { 1 });
        if (armour != 0) Assert.That(r.C.GetModelIndexForItem(armour), Is.EqualTo(1), "armour " + armour);
        if (weapon != 0) Assert.That(r.C.GetModelIndexForItem(weapon), Is.EqualTo(2), "weapon " + weapon);
    }

    /// <summary>ResetCamera (@0x141b3f180, uiugcitemeditdialog.cpp:913-944): each model radio gets its avatar kind's camera,
    /// the eye offset moved by the kind's fixed step and placed from the target. The three data sets carry the same
    /// UgcshopChar/Cube/RideeCamera constants: char (0,0,70) / (220,0,0) / 150, cube (0,0,80) / (420,0,350) / 450, ridee
    /// (10,-5,50) / (275,0,150) / 250, all at speed 700.</summary>
    [GameData]
    [Test] public void EachModelKindGetsItsOwnResetCamera() {
        var t = new Rig().C.Model.Tables;
        for (int m = 0; m < 3; m++)
            Assert.That(UgcItemEditDialogController.ResetCamera(t, m),
                Is.EqualTo(((0f, 0f, 70f), (210f, 0f, 70f), 150f, 700f)), "the character camera, model " + m);
        Assert.That(UgcItemEditDialogController.ResetCamera(t, 3),
            Is.EqualTo(((0f, 0f, 80f), (730f, 0f, 510f), 450f, 700f)), "the cube camera");
        Assert.That(UgcItemEditDialogController.ResetCamera(t, 4),
            Is.EqualTo(((10f, -5f, 50f), (510f, -5f, 280f), 250f, 700f)), "the ridee camera");
    }

    /// <summary>Alloc guard (Release too): the dialog's frame tick (vfunc_72 @0x141b3d1b0) idle, on a capture's first frame
    /// (UpdateCapture 1 -> 2) and after a sent make, and the preview's zoom frame (UpdateZoomAnimation) from each model's
    /// ResetCamera, allocate 0 B per frame.</summary>
    [GameData]
    [Test] public void TheFrameTickAndThePreviewZoomAllocateNothingPerFrame() {
        var r = new Rig();
        r.Ready();
        r.C.OnCallback("onChangeModel", new object[] { 1 });
        r.C.Tick();   // the design list's updateDesignData frame
        r.C.Tick();   // warm the plain frame (first call only)
        // every window is the least of 5 (Alloc.Least): a compile on the test thread shows in one, a per-frame allocation in all
        long idle = Alloc.Least(() => { for (int i = 0; i < 120; i++) r.C.Tick(); });

        r.C.CaptureRenderTarget = (_, _, _, _, _) => true;
        long captureFirst = Alloc.Least(() =>
        {
            r.C.OnCallback("onStartCapture", new object[] { 10, 20, 100, 120 });   // each window starts its own capture, outside the count
            long a = GC.GetAllocatedBytesForCurrentThread();
            r.C.Tick();
            long first = GC.GetAllocatedBytesForCurrentThread() - a;
            r.C.Tick();
            return first;
        });

        int count = r.Count;
        r.C.Model.Player.Mesos = 1_000_000_000;
        Assert.That(r.C.Send(100L * count, 0), Is.True);
        r.C.Tick();
        long afterMake = Alloc.Least(() => { for (int i = 0; i < 120; i++) r.C.Tick(); });

        var t = r.C.Model.Tables;
        var zooms = new AvatarZoom[5];
        for (int m = 0; m < 5; m++)
        {
            var (target, eye, closest, speed) = UgcItemEditDialogController.ResetCamera(t, m);
            float dx = eye.X - target.X, dy = eye.Y - target.Y, dz = eye.Z - target.Z;
            zooms[m] = new AvatarZoom(MathF.Sqrt(dx * dx + dy * dy + dz * dz), 300f, closest, speed, 5);
            zooms[m].Start(true);
            zooms[m].Update(1f / 60f);
        }
        long zoom = Alloc.Least(() =>
        {
            for (int m = 0; m < 5; m++)
                for (int i = 0; i < 120; i++) { if (!zooms[m].Update(1f / 60f)) zooms[m].Start(i % 2 == 0); }
        });
        Assert.That((idle, captureFirst, afterMake, zoom), Is.EqualTo((0L, 0L, 0L, 0L)), "idle, capture frame 1, after a make, zoom");
    }

    /// <summary>OnLoadComplete binds both guide buttons (uiugcitemeditdialog.cpp:284-285): m_webGuideButton by the dialog's name and
    /// m_webGuideButton2 by the name with index 2; each shows with its own row and opens that row's page; a row for one leaves the other hidden.</summary>
    [Test]
    [GameData]
    public void BothWebGuideButtonsBindToTheirRows()
    {
        var r = new Rig(guideRows: new[] { "UGCItemEditDialog", "UGCItemEditDialog2" });
        var h = r.C.Host;
        foreach (var (name, row) in new[] { ("m_webGuideButton", "UGCItemEditDialog"), ("m_webGuideButton2", "UGCItemEditDialog2") })
        {
            var b = h.Child(name);
            Assert.That(b, Is.Not.Null, name);
            Assert.That(Rt.ToBoolean(h.Get(b, "visible")), Is.True, name);
            h.Invoke(b, "dispatchEvent", h.RT.Construct(h.RT.GetClass("scaleform.clik.events.ButtonEvent"), new object[] { "buttonClick" }));
            Assert.That(r.Pages.Last(), Is.EqualTo(GuideRows.Url(row)), name);
        }
        var one = new Rig(guideRows: new[] { "UGCItemEditDialog" });
        Assert.That(Rt.ToBoolean(one.C.Host.Get(one.C.Host.Child("m_webGuideButton"), "visible")), Is.True);
        Assert.That(Rt.ToBoolean(one.C.Host.Get(one.C.Host.Child("m_webGuideButton2"), "visible")), Is.False);
    }
}
