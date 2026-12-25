using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The item billboard dialog (uiitembillboarddialog, UIItemBillBoardDialog @0x140c308c0), run by its own ActionScript on the restored data
/// (MS2_DATA) and the GMS2 data (MS2_GMS2_DATA): the install form checks its texts and asks for the confirm box, a yes uses the item with
/// the "title'description'home" argument; the card of the server's mode 6 fills the customer movie; mode 7 gives the result banner; the
/// remove button sends mode 8 only from GM level 50.
/// </summary>
[DataFixture]
public class ItemBillboardDialogTests
{
    static readonly PerDataSet<(PackSet, MovieSource)> dataBySet = new();

    static (PackSet, MovieSource) Data(string set)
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

    sealed class Rig
    {
        public UiHost Host;
        public ItemBillboardDialogController C;
        public readonly List<IOutPacket> Sent = new();
        public readonly List<string> Banners = new(), Notices = new();
        public readonly List<MessageBoxData> Boxes = new();
        public object Child(string n, object parent = null) => Host.Child(n, parent);
        public string Text(object o) => Rt.ToString(Host.Get(o, "text"));
        public void Click(object button) => Host.Invoke(button, "dispatchEvent", Host.RT.Construct(Host.RT.GetClass("scaleform.clik.events.ButtonEvent"), new object[] { "buttonClick" }));
    }

    static Rig Open(string set, Action<ItemBillboardDialogController> prepare, int gm = 0, int ticks = 30)
    {
        var (packs, src) = Data(set);
        var r = new Rig();
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        r.C = new ItemBillboardDialogController
        {
            Send = r.Sent.Add,
            Banner = r.Banners.Add,
            Notice = r.Notices.Add,
            ShowBox = r.Boxes.Add,
            GmLevel = () => gm,
            JobName = v => "job" + v,
            LocalTime = t => new DateTime(2023, 11, 15, 12, 30, 0),
            ProfilePath = (id, name) => "profile/" + id,
        };
        prepare(r.C);
        var (rt, p) = src.Open(r.C.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1600; p.StageH = 1200;
        // the movie translator of korFlash (GFxManager::Localize), as the HUD's movies have it
        var flash = Ms2.Formats.World.GameStrings.FlashTable(packs, "en", Ms2.Ui.LobbyFeatures.LocaleOf(packs));
        p.Translate = k => flash.TryGetValue(k, out var t) ? t : k;
        r.Host = new UiHost(p, r.C, model);
        Assert.That(r.Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < ticks; i++) p.Tick();
        return r;
    }

    static BillboardInfo Card(bool home = true) =>
        new(11, 22, "Owner", "Visitor", 3, 10, "Bright title", "A long description", home, 1_700_000_000, 1_700_000_000 + 7200, 4455);

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void Card_fills_the_customer_movie(string set)
    {
        var r = Open(set, c => Assert.That(c.OnPacket(new ItemBillboardMessage.Info(Card())), Is.True));
        var customer = r.Child("customerMovie", r.Child("m_content"));
        Assert.That(r.Text(r.Child("m_title", customer)), Is.EqualTo("Bright title"));
        Assert.That(r.Text(r.Child("m_desc", customer)), Is.EqualTo("A long description"));
        Assert.That(r.Text(r.Child("m_name", customer)), Is.EqualTo("Visitor"));
        Assert.That(Rt.ToBoolean(r.Host.Get(r.Child("m_homeButton", customer), "enabled")), Is.True);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void Card_without_home_disables_the_home_button(string set)
    {
        var r = Open(set, c => c.OnPacket(new ItemBillboardMessage.Info(Card(home: false))));
        var customer = r.Child("customerMovie", r.Child("m_content"));
        Assert.That(Rt.ToBoolean(r.Host.Get(r.Child("m_homeButton", customer), "enabled")), Is.False);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void Remove_sends_mode_8_only_from_gm_level_50(string set)
    {
        var low = Open(set, c => c.OnPacket(new ItemBillboardMessage.Info(Card())), gm: 49);
        low.C.SendRemove();
        Assert.That(low.Sent, Is.Empty);
        var high = Open(set, c => c.OnPacket(new ItemBillboardMessage.Info(Card())), gm: 50);
        high.C.SendRemove();
        Assert.That(high.Sent, Is.EqualTo(new IOutPacket[] { ItemBillboardRequest.GmRemove(4455) }));
        var w = new Maple2.PacketLib.Tools.ByteWriter();
        high.Sent[0].Write(w);
        Assert.That(w.ToArray()[0], Is.EqualTo(8));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void Install_form_checks_its_texts_and_a_yes_uses_the_item(string set)
    {
        // FUN_140c34050 (uiitembillboarddialog.cpp:583-595): the yes finds the item and uses it through the inventory (FUN_140a63880)
        var item = Ms2.Ui.Items.Item.Create(new Ms2.Ui.Items.ItemData { Id = 1 }, 1);
        item.Uid = 777;
        var uses = new List<(long, string)>();
        var r = Open(set, c =>
        {
            c.FindItem = uid => uid == 777 ? item : null;
            c.RequestUse = (it, arg) => { uses.Add((it.Uid, arg)); return true; };
            Assert.That(c.OpenInstall(777), Is.True);
        });
        Assert.That(r.C.Installing, Is.True);
        Assert.That(r.C.TryInstall("", "text", true), Is.False);
        Assert.That(r.Notices, Has.Count.EqualTo(1));
        Assert.That(r.C.TryInstall(new string('a', 16), "text", true), Is.False, "a title past 15 does nothing");
        Assert.That(r.C.TryInstall("title", new string('b', 101), true), Is.False, "a description past 100 does nothing");
        Assert.That(r.Boxes, Is.Empty);
        Assert.That(r.C.TryInstall("title", "desc", true), Is.True);
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That(r.Boxes[0].Callback(1, r.Boxes[0]), Is.True);
        Assert.That(uses, Is.Empty, "no is not a use");
        Assert.That(r.Boxes[0].Callback(0, r.Boxes[0]), Is.True);
        Assert.That(uses, Has.Count.EqualTo(1));
        Assert.That(uses[0].Item1, Is.EqualTo(777));
        Assert.That(uses[0].Item2.Split('\'').Length, Is.EqualTo(3), "title, description and the home check");
        Assert.That(r.Sent, Is.Empty, "the use goes through the inventory, not straight to the wire");
        Assert.That(r.C.Installing, Is.False, "the form closes after the use");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void Install_yes_for_an_item_no_longer_in_the_bag_does_nothing(string set)
    {
        // FUN_140c34050 (uiitembillboarddialog.cpp:586-588): FindItemByUid fails, the callback returns with the form still open
        int uses = 0;
        var r = Open(set, c =>
        {
            c.RequestUse = (_, _) => { uses++; return true; };
            Assert.That(c.OpenInstall(777), Is.True);
        });
        Assert.That(r.C.TryInstall("title", "desc", true), Is.True);
        Assert.That(r.Boxes[0].Callback(0, r.Boxes[0]), Is.True);
        Assert.That((uses, r.Sent.Count, r.C.Installing), Is.EqualTo((0, 0, true)));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void Install_form_opens_with_the_count_formatted(string set)
    {
        // The movie's onInputContent formats "$s_special_item_billboard_advertiser_desc_length" with the input's length and maxChars
        // (100); the open dispatches one CHANGE on the input, before any frame draws it, so the raw "{0} / {1}" never shows (a deliberate fix, see OnLoadComplete).
        var r = Open(set, c => c.OpenInstall(9), ticks: 0);
        var form = r.Child("advertiserMovie", r.Child("m_content"));
        string count = r.Text(r.Child("m_textLengthText", form));
        Assert.That(count, Does.Not.Contain("{"), count);
        Assert.That(count, Does.Contain("0 / 100"), count);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void Install_button_with_empty_title_gives_the_notice_and_a_filled_form_asks(string set)
    {
        var r = Open(set, c => c.OpenInstall(9));
        var form = r.Child("advertiserMovie", r.Child("m_content"));
        r.Click(r.Child("m_installButton", form));
        Assert.That(r.Notices, Has.Count.EqualTo(1), "empty title");
        Assert.That(r.Boxes, Is.Empty);
        r.Host.Set(r.Child("m_titleInput", form), "text", "Hello");
        r.Host.Set(r.Child("m_descInput", form), "text", "World");
        r.Click(r.Child("m_installButton", form));
        Assert.That(r.Boxes, Has.Count.EqualTo(1), "the confirm box");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void Install_result_notices_by_mode_7(string set)
    {
        var r = Open(set, c => c.OpenInstall(1));
        foreach (int result in new[] { 0, 2, 3, 1, 9 }) Assert.That(r.C.OnPacket(new ItemBillboardMessage.InstallResult(result)), Is.False);
        Assert.That(r.Banners, Has.Count.EqualTo(5));
        Assert.That(ItemBillboardDialogController.ResultKey(0), Does.EndWith("install_sucess"));
        Assert.That(ItemBillboardDialogController.ResultKey(2), Does.EndWith("max_account"));
        Assert.That(ItemBillboardDialogController.ResultKey(3), Does.EndWith("max_field"));
        Assert.That(ItemBillboardDialogController.ResultKey(1), Does.EndWith("install_fail"));
    }

    /// <summary>
    /// The install closes the form before the server answers, so the HUD hands mode 7 to a dialog that never loaded (the client's dialog
    /// object outlives its movie and OnBillboardPacket @0x140c32020 reads the global string table). Before, the result threw on the missing
    /// movie model and the player saw nothing.
    /// </summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void The_install_result_shows_without_a_loaded_form(string set)
    {
        var (packs, _) = Data(set);
        var banners = new List<string>();
        var c = new ItemBillboardDialogController { Tables = GameTables.Shared(packs, "en"), Banner = banners.Add };
        Assert.That(c.OnPacket(new ItemBillboardMessage.InstallResult(0)), Is.False);
        Assert.That(banners, Has.Count.EqualTo(1));
        Assert.That(banners[0], Is.Not.Empty.And.Not.Contains("s_special_item_billboard"), "the result text from the string table");
    }

    /// uiitembillboarddialog.cpp:265: the card's value is the owner's job group; the shown name is its first sub job's
    /// (JobTable::GetSubJob1, then string table 6), so every job group names its own job.
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void Card_names_the_first_sub_job_of_the_job_group(string set)
    {
        var (packs, _) = Data(set);
        var t = GameTables.Shared(packs, "en");
        var r = Open(set, c => { c.JobName = null; c.Tables = t; c.OnPacket(new ItemBillboardMessage.Info(Card())); });
        var customer = r.Child("customerMovie", r.Child("m_content"));
        int sub = t.Skills.Jobs.GetSubJob1(10);
        Assert.That(sub, Is.Not.Zero, "Knight group has a first sub job");
        string name = t.JobNameOrEmpty(sub);
        Assert.That(name, Is.Not.Empty);
        Assert.That(r.Text(r.Child("m_charInfo", customer)), Does.Contain(name).And.Contain("3"));
        TestContext.Out.WriteLine($"{set}: group 10 -> sub {sub} '{name}', group key '{t.JobNameOrEmpty(10)}'");
    }

    [Test]
    public void Opening_the_form_for_the_same_item_again_stays()
    {
        var c = new ItemBillboardDialogController();
        Assert.That(c.OpenInstall(5), Is.True);
        Assert.That(c.OpenInstall(5), Is.True, "before the load the form is only prepared again");
    }

    static BillboardInstallEnv ClearEnv() => new()
    {
        HasLocalPlayer = true,
        HasFieldData = true,
        PlayerStateId = BillboardInstallEnv.IdleStateId,
        SubSceneId = BillboardInstallEnv.FieldSubSceneId,
        PlayerPos = new System.Numerics.Vector3(300, 300, 150),
        CubeAtCell = c => c == (2, 2, 0) ? (true, true, 0) : (false, false, 0),
    };

    [Test]
    public void TheAntiSpamGateTakesTheHighestListedLevelAndTheAdventureLevel()
    {
        // RefreshSelection (uicharacterlistdialog.cpp:1270-1279): the highest listed level, at least 1
        Assert.That(CharacterListController.HighestLevel(new[] { 12, 70, 3 }), Is.EqualTo(70));
        Assert.That(CharacterListController.HighestLevel(System.Array.Empty<int>()), Is.EqualTo(1));
        Assert.That(CharacterListController.HighestLevel(null), Is.EqualTo(1));

        // FUN_1409313b0 (unit_14092f420_accountsessionstate.cpp:989-1000): max(highest, level) < min level -> 1
        Assert.That(BillboardInstallEnv.SpammerBlock(1, 10, 30, 50, 20), Is.EqualTo(1));
        // a level 10 character of an account with a level 60 one passes the level part: the highest comes from the list
        Assert.That(BillboardInstallEnv.SpammerBlock(60, 10, 30, 50, 20), Is.EqualTo(0));
        Assert.That(BillboardInstallEnv.SpammerBlock(1, 50, 30, 50, 20), Is.EqualTo(0), "the minimum itself passes");
        // adventure level under its minimum -> 2
        Assert.That(BillboardInstallEnv.SpammerBlock(60, 10, 19, 50, 20), Is.EqualTo(2));
        // no kind 34 yet: both minimums 0, nothing blocks
        Assert.That(BillboardInstallEnv.SpammerBlock(1, 1, 0, 0, 0), Is.EqualTo(0));

        // CanInstallBillboard (uiitembillboarddialog.cpp:374-380): error 1 and 2 raise their notices and stop the install
        var notices = new List<string>();
        var e = ClearEnv();
        e.SpammerBlockError = BillboardInstallEnv.SpammerBlock(1, 10, 30, 50, 20); e.MinSpammerLevel = 50; e.MinSpammerAdventureLevel = 20;
        Assert.That(ItemBillboardDialogController.CanInstallBillboard(e, null, notices.Add), Is.False);
        Assert.That(notices[^1], Is.EqualTo("s_common_block_for_spamer_not_enough_max_level"));
        e = ClearEnv();
        e.SpammerBlockError = BillboardInstallEnv.SpammerBlock(60, 10, 19, 50, 20); e.MinSpammerLevel = 50; e.MinSpammerAdventureLevel = 20;
        Assert.That(ItemBillboardDialogController.CanInstallBillboard(e, null, notices.Add), Is.False);
        Assert.That(notices[^1], Is.EqualTo("s_common_block_for_spamer_not_enough_adventure_level"));
        e = ClearEnv();
        e.SpammerBlockError = BillboardInstallEnv.SpammerBlock(60, 10, 30, 50, 20); e.MinSpammerLevel = 50; e.MinSpammerAdventureLevel = 20;
        notices.Clear();
        Assert.That(ItemBillboardDialogController.CanInstallBillboard(e, null, notices.Add), Is.True);
        Assert.That(notices, Is.Empty);
    }

    [Test]
    public void CanInstallBillboardChecksAllSpatialAndStateGates()
    {
        // UIItemBillBoardDialog::CanInstallBillboard (@0x140c323f0, uiitembillboarddialog.cpp:367-513)
        var notices = new List<string>();
        Assert.That(ItemBillboardDialogController.CanInstallBillboard(ClearEnv(), null, notices.Add), Is.True);
        Assert.That(notices, Is.Empty);

        // Non-idle state -> invalid_state
        var e = ClearEnv(); e.PlayerStateId = 2;
        Assert.That(ItemBillboardDialogController.CanInstallBillboard(e, null, notices.Add), Is.False);
        Assert.That(notices[^1], Is.EqualTo("s_msg_item_install_bill_board_invalid_state"));

        // Non-field sub-scene -> invalid_state
        e = ClearEnv(); e.SubSceneId = 0x620001f;
        Assert.That(ItemBillboardDialogController.CanInstallBillboard(e, null, notices.Add), Is.False);
        Assert.That(notices[^1], Is.EqualTo("s_msg_item_install_bill_board_invalid_state"));

        // Indoor / restricted field -> cant_install
        e = ClearEnv(); e.FieldDisallowsBillboard = true;
        Assert.That(ItemBillboardDialogController.CanInstallBillboard(e, null, notices.Add), Is.False);
        Assert.That(notices[^1], Is.EqualTo("s_msg_item_install_bill_board_cant_install"));

        // Shutdown event -> shutdown notice
        e = ClearEnv(); e.BillboardShutdown = true;
        Assert.That(ItemBillboardDialogController.CanInstallBillboard(e, null, notices.Add), Is.False);
        Assert.That(notices[^1], Is.EqualTo("s_banner_billboard_shutdown"));

        // Interact object within 230 units -> cant_install; at 250 units -> allowed
        e = ClearEnv(); e.InteractPositions = new[] { new System.Numerics.Vector3(500, 300, 150) };
        Assert.That(ItemBillboardDialogController.CanInstallBillboard(e, null, notices.Add), Is.False);
        e = ClearEnv(); e.InteractPositions = new[] { new System.Numerics.Vector3(600, 300, 150) };
        Assert.That(ItemBillboardDialogController.CanInstallBillboard(e, null, notices.Add), Is.True);

        // Portal at cell center -> cant_install
        e = ClearEnv(); e.HasPortalAt = _ => true;
        Assert.That(ItemBillboardDialogController.CanInstallBillboard(e, null, notices.Add), Is.False);

        // Friendly NPC cell center within 230 units -> cant_install
        e = ClearEnv(); e.FriendlyNpcPositions = new[] { new System.Numerics.Vector3(450, 300, 150) };
        Assert.That(ItemBillboardDialogController.CanInstallBillboard(e, null, notices.Add), Is.False);

        // Missing ground cube or non-solid below -> cant_install
        e = ClearEnv(); e.CubeAtCell = _ => (false, false, 0);
        Assert.That(ItemBillboardDialogController.CanInstallBillboard(e, null, notices.Add), Is.False);
        e = ClearEnv(); e.CubeAtCell = c => c == (2, 2, 0) ? (true, false, 0) : (false, false, 0);
        Assert.That(ItemBillboardDialogController.CanInstallBillboard(e, null, notices.Add), Is.False);

        // Salable plot neighbour (m_nCount = CubeSalableGroup) in 3x3 at z-1 -> cant_install
        e = ClearEnv(); e.CubeAtCell = c => c == (2, 2, 0) ? (true, true, 0) : c == (3, 2, 0) ? (true, true, 1) : (false, false, 0);
        Assert.That(ItemBillboardDialogController.CanInstallBillboard(e, null, notices.Add), Is.False);

        // Restricted entity tag within 230 units -> cant_install
        e = ClearEnv(); e.RestrictedEntityPositions = new[] { new System.Numerics.Vector3(350, 300, 150) };
        Assert.That(ItemBillboardDialogController.CanInstallBillboard(e, null, notices.Add), Is.False);
    }

    static FieldEntity Entity(string model, double x, string mixin = null)
    {
        var raw = new XEntity { ModelName = model };
        raw.Props["Position"] = $"{x}, 300, 150";
        var flat = new FlatModel { Name = model };
        if (mixin != null) flat.Mixins.Add(mixin);
        return new FieldEntity { Raw = raw, Flat = flat };
    }

    [Test]
    public void ASalablePlotCubeBesideTheCellRefusesTheBillboardAndPlainGroundUnderAWallDoesNot()
    {
        // UIItemBillBoardDialog::CanInstallBillboard 3x3 at z-1 (uiitembillboarddialog.cpp:465-489): m_nCount is the cube's
        // CubeSalableGroup, so a plot cube refuses and plain ground with a wall standing on it is allowed.
        var notices = new List<string>();
        var cells = new CubeCellMap();
        cells.AddMapCube(CubeCell.Key(2, 2, 0), new CubeTraits { Kind = 1 });
        cells.AddMapCube(CubeCell.Key(3, 2, 0), new CubeTraits { Kind = 1 });
        cells.AddMapCube(CubeCell.Key(3, 2, 1), new CubeTraits { Kind = 2, Wall = 1 });
        var e = ClearEnv(); e.CubeAtCell = BillboardInstallEnv.CubeLookup(cells);
        Assert.That(ItemBillboardDialogController.CanInstallBillboard(e, null, notices.Add), Is.True, "plain ground under a wall");
        Assert.That(notices, Is.Empty);

        cells.AddMapCube(CubeCell.Key(1, 2, 0), new CubeTraits { Kind = 1, Group = 7 });
        Assert.That(ItemBillboardDialogController.CanInstallBillboard(e, null, notices.Add), Is.False, "salable plot neighbour");
        Assert.That(notices, Is.EqualTo(new[] { "s_msg_item_install_bill_board_cant_install" }));
    }

    [Test]
    public void TheRestrictedEntityModelsWithin230RefuseTheBillboard()
    {
        // FUN_141bcfd30 over DAT_142e03614/694/46c/5dc/72c (uiitembillboarddialog.cpp:491-509): taxi station, ugc banner, portal,
        // liftable and breakable entities near the cell centre refuse; any other model does not.
        Assert.That(BillboardInstallEnv.RestrictedEntityModels.Select(m => m.Tag),
            Is.EqualTo(new[] { 0x85359406u, 0xc7f9dd65u, 0x012cd8b5u, 0x032767ddu, 0xd3b04f05u }));
        var entities = new[]
        {
            Entity("MS2TaxiStation", 350), Entity("ugcbanner_01", 360, MouseInteract.UgcBannerMixin), Entity("Portal", 370),
            Entity("ms2liftable", 380), Entity("crate_01", 390, "MS2Breakable"), Entity("MS2MapProperties", 330), Entity("tree_01", 340, "MS2Placeable"),
        };
        var pos = BillboardInstallEnv.RestrictedPositionsOf(entities);
        Assert.That(pos.Select(p => p.X), Is.EqualTo(new[] { 350f, 360f, 370f, 380f, 390f }));

        var notices = new List<string>();
        var e = ClearEnv(); e.RestrictedEntityPositions = BillboardInstallEnv.RestrictedPositionsOf(new[] { Entity("crate_01", 400, "MS2Breakable") });
        Assert.That(ItemBillboardDialogController.CanInstallBillboard(e, null, notices.Add), Is.False);
        e = ClearEnv(); e.RestrictedEntityPositions = BillboardInstallEnv.RestrictedPositionsOf(new[] { Entity("tree_01", 400, "MS2Placeable") });
        Assert.That(ItemBillboardDialogController.CanInstallBillboard(e, null, notices.Add), Is.True);
        Assert.That(notices, Is.EqualTo(new[] { "s_msg_item_install_bill_board_cant_install" }));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ActiveBillboardOwnerSuppressesInteractOnSameOwnerBillboard(string set)
    {
        // CInteractBillBoardObject::vfunc_4 (@0x141403390, interactobject.cpp:1670)
        var r = Open(set, c => Assert.That(c.OnPacket(new ItemBillboardMessage.Info(Card())), Is.True));
        Assert.That(r.C.ActiveBillboardOwner, Is.EqualTo(Card().Owner));
        var host = new LiveInteractObjectsTests.Host();
        var tbl = new InteractObjectTable(new Dictionary<int, InteractObjectRow>
        {
            [8] = new InteractObjectRow { Id = 8, Type = InteractObjectMessage.KindBillBoard, InteractionDistance = 200 },
        });
        var interacts = new LiveInteractObjects(host, tbl)
        {
            OpenBillboardOwner = () => r.C.ActiveBillboardOwner,
        };
        interacts.Attach(Array.Empty<FieldEntity>());
        interacts.Apply(new InteractObjectMessage
        {
            Mode = InteractObjectMessage.ModeAdd,
            Name = "bb1",
            State = 1,
            Kind = InteractObjectMessage.KindBillBoard,
            RowId = 8,
            Model = "MS2InteractMesh",
            AssetA = "test_balloon_a",
            AssetB = "test_balloon_b",
            BoardOwner = Card().Owner,
        });
        interacts.Apply(new InteractObjectMessage
        {
            Mode = InteractObjectMessage.ModeAdd,
            Name = "bb2",
            State = 1,
            Kind = InteractObjectMessage.KindBillBoard,
            RowId = 8,
            Model = "MS2InteractMesh",
            AssetA = "test_balloon_a",
            AssetB = "test_balloon_b",
            BoardOwner = Card().Owner + 1,
        });
        var bb1 = interacts.ByName("bb1");
        var bb2 = interacts.ByName("bb2");
        Assert.That(bb1, Is.Not.Null);
        Assert.That(bb2, Is.Not.Null);
        Assert.That((bb1.Spawned, bb1.AssetType, bb1.AssetA, bb1.AssetB),
            Is.EqualTo((true, (byte)1, "urn:gamebryo-scenegraph:test_balloon_a", "urn:gamebryo-scenegraph:test_balloon_b")));
        Assert.That(interacts.CanUse(bb1), Is.False, "same owner billboard suppressed while dialog open");
        Assert.That(interacts.CanUse(bb2), Is.True, "different owner billboard stays usable");
        r.C.Close();
        Assert.That(r.C.ActiveBillboardOwner, Is.EqualTo(0L));
        Assert.That(interacts.CanUse(bb1), Is.True, "usable again once dialog closed");
    }

    /// <summary>FUN_1407d1d00 (uiitembillboarddialog.cpp:398): the billboard shutdown holds while a ShutdownBillboard event is held
    /// (OnStart gameevent.cpp:5777 inserts, vfunc_6 :5781 erases); a relog clears the held events.</summary>
    [Test]
    public void AHeldShutdownBillboardEventStopsTheInstall()
    {
        static GameEventMessage M(byte kind, (int, string)[] names, params int[] removed) =>
            new(kind, System.Array.Empty<ShutdownInteractObjectEvent>(), removed, false) { Names = names };
        var events = new Ms2.Ui.GameEventStates();
        Assert.That(BillboardInstallEnv.ShutdownFrom(events), Is.False);
        events.Apply(M(0, new[] { (501, "ShutdownBillboard"), (502, "ShutdownUGCBanner") }));
        Assert.That(BillboardInstallEnv.ShutdownFrom(events), Is.True);
        var e = ClearEnv(); e.BillboardShutdown = BillboardInstallEnv.ShutdownFrom(events);
        var notices = new List<string>();
        Assert.That(ItemBillboardDialogController.CanInstallBillboard(e, null, notices.Add), Is.False);
        Assert.That(notices[^1], Is.EqualTo("s_banner_billboard_shutdown"));
        events.Apply(M(2, System.Array.Empty<(int, string)>(), 501));
        Assert.That(BillboardInstallEnv.ShutdownFrom(events), Is.False, "the event's end erases it");
        events.Apply(M(0, new[] { (501, "ShutdownBillboard") }));
        events.Clear();
        Assert.That(BillboardInstallEnv.ShutdownFrom(events), Is.False, "a session reset clears it");
        Assert.That(BillboardInstallEnv.ShutdownFrom(null), Is.False);
    }
}
