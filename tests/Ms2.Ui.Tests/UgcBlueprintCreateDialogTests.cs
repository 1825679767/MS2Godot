using Ms2.Avm2.Flash;
using Ms2.Avm2;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The blueprint creation dialog (uiitemblueprintcreatedialog, UIItemBlueprintCreateDialog @0x140c35b30 and friends; needs
/// MS2_DATA): the movie's init, the upload dialog's file hand-over, the ready bits, the terms box and the made item's box; the
/// design table's fee row; the game maker dialog's callbacks.</summary>
[DataFixture]
public class UgcBlueprintCreateDialogTests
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
        public IEnumerable<UgcFileEntry> List(string folder) { yield return new UgcFileEntry("a.png", 20, 20, false); }
        public bool Exists(string path) => true;
        public long? WriteTime(string path) => null;
        public (int Width, int Height)? ImageSize(string path) => (64, 64);
        public int MakeThumbnail(string src, string dst, int size) => 0;
        public void DeleteFiles(string folder) { }
        public bool Copy(string src, string dst) => false;
        public byte[] Read(string path) => null;
        public void Delete(string path) { }
        public void OpenFolder(string folder) { }
        public void OpenInEditor(string path) { }
        public void PickImage(string dir, string filter, Action<string> picked) => picked("");
    }

    sealed class Rig
    {
        public UgcBlueprintCreateDialogController C;
        public UgcManager M;
        public List<MessageBoxData> Boxes = new(), Terms = new();
        public List<IOutPacket> Sent = new();
        public List<int> Common = new(), Toggled = new(), Closed = new();
        public List<string> Saved = new();
        public int Mode, UploadUp; public bool FeatureOn = true;
        public IEnumerable<string> Errs; Action tick;

        public Rig(long itemUid = 0, bool feeRow = true)
        {
            Packs();
            var tables = GameTables.Shared(packs, "en");
            var model = new UiModel(tables) { HasLocalPlayer = true };
            M = new UgcManager(new Files(), tables)
            {
                HasLocalPlayer = () => true, InField = () => true, User = () => new UgcUser(1, 100, 200),
                Mode = () => Mode, CommonNotice = Common.Add,
                BlueprintFeatureOn = () => FeatureOn,
                DialogOpen = id => id == UgcManager.UploadDialogId && UploadUp > 0,
                CloseDialog = id => Closed.Add(id),
                ToggleDialog = id => { Toggled.Add(id); if (id == UgcManager.UploadDialogId) UploadUp++; },
                BlueprintDialog = () => C,
            };
            C = new UgcBlueprintCreateDialogController(M)
            {
                ShowData = Boxes.Add,
                ShowTermsBox = (bit, title, text, cb) =>
                {
                    var b = new MessageBoxData(0x1b) { Title = title, Msg = text, Callback = cb };
                    Terms.Add(b);
                    return b;
                },
                Design = id => feeRow && id == UgcBlueprintCreateDialogController.FeeDesignId ? new UgcDesignInfo(id, 1, 3, 0, true, 3000) : null,
                Send = Sent.Add,
                SaveIconImage = Saved.Add,
            };
            C.OpenForItem(itemUid);
            var (rt, p) = src.Open(C.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            Errs = rt.Errors; tick = () => p.Tick(); var host = new UiHost(p, C, model);
            Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) p.Tick();
        }

        public bool Closed_() { for (int i = 0; i < 120 && !C.IsClosed; i++) tick(); return C.IsClosed; }

        public void Type(string text)
        {
            C.Host.Set(C.Host.Child("m_inputName"), "text", text);
            C.OnNameChanged();
        }

        /// <summary>The upload dialog's file for the kind just opened, as its close hands it back.</summary>
        public void Pick(bool icon)
        {
            if (icon) C.OnAddIconClick(); else C.OnAddImageClick();
            var f = new UgcUploadFile();
            f.Set(icon ? "icon.png" : "pic.png", "n", 1, 1);
            C.Upload.File = f;
            C.FileChosen();
        }
    }

    [GameData]
    [Test] public void TheMovieLoadsAndTheFeeIsTheTableRow() {
        var r = new Rig();
        Assert.That(r.Errs, Is.Empty);
        Assert.That(r.C.Fee, Is.EqualTo((3, 3000L)));
        Assert.That(r.C.Upload, Is.Not.Null);
        Assert.That((r.C.Upload.Kind, r.C.Upload.ItemUid), Is.EqualTo((UgcManager.BlueprintKind, 0L)));
        Assert.That(r.C.Host.Child("m_create"), Is.Not.Null);
    }

    [GameData]
    [Test] public void WithoutTheFeeRowTheDialogCloses() {
        var r = new Rig(feeRow: false);
        Assert.That(r.Closed_(), Is.True);
    }

    [GameData]
    [Test] public void AnEditedItemHasNoFee() {
        var r = new Rig(itemUid: 77);
        Assert.That(r.C.Fee, Is.EqualTo((3, 0L)));
        Assert.That(r.C.Upload.ItemUid, Is.EqualTo(77L));
    }

    /// <summary>FUN_140c37d50 (uiitemblueprintcreatedialog.cpp:5432-5437): an edited item's proxy takes the item's blueprint uid
    /// (CItem::FUN_140528540, the UGC block's blueprint m_n18), its uid and its item id before the item upload.</summary>
    [GameData]
    [Test] public void AnEditedItemsUploadCarriesItsBlueprintUid() {
        var r = new Rig(itemUid: 77);
        var edited = Item.Create(new ItemData(), 1);
        edited.Uid = 77;
        edited.Record = new Ms2.Net.Packets.EquipItem { HasUgc = true, Blueprint = new Ms2.Net.Packets.UgcBlueprint { Uid = 900 } };
        var sent = new List<UgcBlueprintImageViewer>();
        r.C.FindItem = uid => uid == 77 ? edited : null;
        r.C.SendItemUpload = sent.Add;
        r.Type("Plan"); r.Pick(true); r.UploadUp = 0; r.Pick(false);
        r.C.OnCreateClick();
        r.Terms[0].Callback(0, r.Terms[0]);
        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That((sent[0].BlueprintUid, sent[0].ItemUid, sent[0].Name), Is.EqualTo((900L, 77L, "Plan")));
        Assert.That(Item.Create(new ItemData(), 1).BlueprintUid, Is.EqualTo(0L), "no UGC block");
    }

    [GameData]
    [Test] public void TheAddButtonsOpenTheUploadDialogOnTheBlueprintUpload() {
        var r = new Rig();
        r.C.OnAddIconClick();
        Assert.That((r.C.Type, r.M.Current), Is.EqualTo((UgcBlueprintCreateDialogController.IconType, r.C.Upload)));
        Assert.That(r.Toggled, Is.EqualTo(new[] { UgcManager.UploadDialogId }));
        r.UploadUp = 0;
        r.C.OnAddImageClick();
        Assert.That(r.C.Type, Is.EqualTo(UgcBlueprintCreateDialogController.ImageType));
    }

    [GameData]
    [Test] public void TheRestoreWithNothingPickedClearsTheUploadFile() {
        // FUN_140c38240 (uiitemblueprintcreatedialog.cpp:5485-5496): the upload's file is the kind's picked file, even when none was picked
        var r = new Rig();
        r.C.OnAddIconClick();
        var stray = new UgcUploadFile();
        stray.Set("stray.png", "n", 1, 1);
        r.C.Upload.File = stray;
        r.C.RestoreImage();
        Assert.That(r.C.Upload.File, Is.Null);
    }

    [GameData]
    [Test] public void TheUploadDialogRefusesInMode1WithTheNoticeAndWithTheFeatureOff() {
        var r = new Rig();
        r.Mode = 1;
        Assert.That(r.M.ShowUploadInDialog(r.C.Upload), Is.False);
        Assert.That(r.Common, Is.EqualTo(new[] { 0x2e7 }));
        r.Mode = 0; r.FeatureOn = false;
        Assert.That(r.M.ShowUploadInDialog(r.C.Upload), Is.False);
        r.FeatureOn = true;
        Assert.That(r.M.ShowUploadInDialog(null), Is.False);
        r.UploadUp = 1;   // a dialog that does not close refuses
        Assert.That(r.M.ShowUploadInDialog(r.C.Upload), Is.False);
        Assert.That(r.Toggled, Is.Empty);
    }

    [GameData]
    [Test] public void ClosingTheWindowLeavesALockedUploadAloneAndDropsAnUnsentOne() {
        // the client's UnlockUpload and SetCurrentUpload pair (ugcmanager_4.cpp:1236-1267): a locked upload is the server's
        foreach (bool sent in new[] { true, false })
        {
            var r = new Rig();
            var up = r.C.Upload;
            r.M.SetCurrentUpload(up);
            up.File = new UgcUploadFile();
            if (sent) Assert.That(r.M.StartUpload(), Is.EqualTo(0));
            r.C.Close();
            Assert.That((r.M.Locked, r.M.Current == up), Is.EqualTo((sent, sent)), $"sent {sent}");
        }
    }

    [GameData]
    [Test] public void TheTermsAskForNoCubeWhileAnotherUploadIsLocked() {
        // the creation takes its price at once, and its image could not go while the other upload is out
        var r = new Rig();
        var other = new UgcUploadCtrl { Kind = UgcManager.BlueprintKind, Viewer = new UgcBlueprintImageViewer(r.M), File = new UgcUploadFile() };
        r.M.SetCurrentUpload(other);
        Assert.That(r.M.StartUpload(), Is.EqualTo(0));
        r.Type("My");
        r.C.OnCreateClick();
        r.Terms[0].Callback(0, r.Terms[0]);
        Assert.That((r.Sent.Count, r.M.Current == other), Is.EqualTo((0, true)));
    }

    [GameData]
    [Test] public void TheCreateButtonNeedsTheNameTheIconAndTheImage() {
        var r = new Rig();
        object Enabled() { r.C.Tick(); return r.C.Host.Get(r.C.Host.Child("m_create"), "enabled"); }
        r.Type("Plan");
        Assert.That(r.C.Ready, Is.EqualTo(1));
        r.Pick(true);
        Assert.That(r.C.Ready, Is.EqualTo(3));
        Assert.That(Rt.ToBoolean(Enabled()), Is.False);
        r.UploadUp = 0;
        r.Pick(false);
        Assert.That(r.C.Ready, Is.EqualTo(7));
        Assert.That(Rt.ToBoolean(Enabled()), Is.True);
        r.Type("");
        Assert.That(r.C.Ready, Is.EqualTo(6));
        Assert.That(Rt.ToBoolean(Enabled()), Is.False);
    }

    [GameData]
    [Test] public void CreateAsksTheTermsAndYesRequestsTheCube() {
        var r = new Rig();
        r.Type("Plan"); r.Pick(true); r.UploadUp = 0; r.Pick(false);
        Assert.That(r.C.OnCreateClick(), Is.True);
        Assert.That(r.Terms, Has.Count.EqualTo(1));
        // uiitemblueprintcreatedialog.cpp:5409: FUN_1418fec00(fee currency 3, cost, false), the merat icon by the fee
        Assert.That(r.Terms[0].Title, Does.Contain("export_common_icon_merat").And.Contain("3,000"));
        Assert.That(r.Closed, Does.Contain(UgcManager.UploadDialogId));
        r.Terms[0].Callback(1, r.Terms[0]);   // no keeps the form
        Assert.That(r.Sent, Is.Empty);
        r.Terms[0].Callback(0, r.Terms[0]);
        Assert.That(r.Sent, Has.Count.EqualTo(1));
        Assert.That(r.Sent[0], Is.TypeOf<BlueprintUploadRequest>());
        Assert.That(r.C.Viewer.Name, Is.EqualTo("Plan"));
        Assert.That(r.M.Current, Is.EqualTo(r.C.Upload));
    }

    [GameData]
    [Test] public void ABannedNameShowsTheMessageAndAsksNothing() {
        var r = new Rig();
        r.C.BanText = t => "banned";
        r.Type("Plan");
        Assert.That(r.C.OnCreateClick(), Is.False);
        Assert.That(r.Boxes.Select(b => b.Msg), Is.EqualTo(new[] { "banned" }));
        Assert.That(r.Terms, Is.Empty);
    }

    [GameData]
    [Test] public void TheMadeItemShowsTheResultBoxAndItsButtonCloses() {
        var r = new Rig();
        var made = Item.Create(new ItemData(), 1);
        Assert.That(r.C.OnItemEditComplete(made), Is.False, "another upload is current");
        r.Type("Plan"); r.Pick(true); r.UploadUp = 0; r.Pick(false);
        r.C.OnCreateClick();
        r.Terms[0].Callback(0, r.Terms[0]);
        Assert.That(r.C.OnItemEditComplete(made), Is.False, "no chained icon upload yet (GetImage, :5311)");
        r.C.Upload.ChainedImage = new UgcUploadCtrl { Kind = UgcBlueprintCreateDialogController.IconType };
        Assert.That(r.C.OnItemEditComplete(made), Is.True);
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That(r.C.MadeItem, Is.SameAs(made));
        // :5314-5315: the made item draws the captured icon (CItem::GetIconPath's m_strName, item.cpp:2321); FUN_140c37f90 clears it
        Assert.That(r.Boxes[0].ItemEntry.Item.GetIconPath(r.C.Model.Tables), Is.EqualTo(r.M.CaptureFilePath));
        r.Boxes[0].Callback(0, r.Boxes[0]);
        Assert.That(made.IconName, Is.Empty);
        Assert.That(made.GetIconPath(r.C.Model.Tables), Is.EqualTo(made.Data.IconPath), "the data's icon again");
        Assert.That(r.C.MadeItem, Is.Null);
        Assert.That(r.Closed_(), Is.True);
        Assert.That(r.M.Current, Is.Null);
    }

    [GameData]
    [Test] public void ThePreviewTakesTheKindsPathAndTheIconIsSaved() {
        var r = new Rig();
        r.C.OnAddIconClick();
        var f = new UgcUploadFile(); f.Set("x/icon.png", "n", 1, 1);
        r.C.PreviewFile(f);
        Assert.That(r.Saved, Is.EqualTo(new[] { f.ThumbnailPath }));
        r.UploadUp = 0;
        r.C.OnAddImageClick();
        r.C.PreviewFile(f);
        Assert.That(r.Saved, Has.Count.EqualTo(1), "an image is not saved");
    }
}

/// <summary>CUGCDesignTable (<see cref="UgcDesignTable"/>) on the game data and on a made-up table, and the game maker dialog.</summary>
[DataFixture]
public class UgcDesignTableTests
{
    [GameData]
    [Test] public void TheCreationFeeRowIsInTheTable() {
        var tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
        var row = tables.UgcDesigns.Get(UgcBlueprintCreateDialogController.FeeDesignId);
        Assert.That(tables.UgcDesigns.Count, Is.GreaterThan(0));
        Assert.That(row, Is.Not.Null, "the fee row 35200000");
        Assert.That(row.Price, Is.GreaterThanOrEqualTo(0));
    }

    [Test] public void RowsConvertThePriceTypeAndTheLastRowOfAnItemWins() {
        var t = new UgcDesignTable(null, System.Xml.Linq.XDocument.Parse("<ms2>"
            + @"<list itemID=""5"" itemGrade=""2"" visible=""1"" priceType=""1"" price=""10"" salePrice=""8"" />"
            + @"<list itemID=""5"" itemGrade=""3"" visible=""0"" priceType=""2"" price=""20"" />"
            + @"<list itemID=""6"" priceType=""3"" marketMaxPrice=""0"" />"
            + @"<list itemID=""0"" />"
            + "</ms2>"), 99);
        Assert.That(t.Count, Is.EqualTo(2));
        Assert.That(t.Get(5), Is.EqualTo(new UgcDesignTable.Row(5, 3, false, 9, 20, 0, 0, 99, 0, 0, 0)));
        Assert.That(t.Get(6).PriceType, Is.EqualTo(10));
        Assert.That(t.Get(7), Is.Null);
        Assert.That(UgcDesignTable.ConvertPriceType(0), Is.EqualTo(1));
        Assert.That(UgcDesignTable.Empty.Get(5), Is.Null);
    }
}
