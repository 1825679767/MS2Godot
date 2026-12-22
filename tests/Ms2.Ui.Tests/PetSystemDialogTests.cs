using System.Xml.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The pet windows (needs MS2_DATA): UIPetSystemDialog (uipetsystemdialog, 0x4f38) with its petInfo tab
/// (TabContentsPetInfo, tabcontentspetinfo.cpp), the rename (PetInfoBasic::OnChangeName @0x140cb9900, FUN_140cb9ba0,
/// SendRequestPet @0x140cba0f0) and the pet slot's unsummon; UIOtherPetSystemDialog (uiotherpetsystemdialog, 0x4f41) and its
/// ShowPet (@0x140e6d4a0, FUN_140e6d5b0, FUN_140e6d6b0).</summary>
[DataFixture]
public class PetSystemDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    const long PetUid = 7;

    static void Packs()
    {
        if (packs != null) return;
        packs = TestData.Packs(DataSets.Dir());
        src = TestData.Movies(packs);
    }

    /// <summary>A battle pet (row type 1) whose pet item names it back, with a passive skill the data has when one does.</summary>
    static PetData BattlePet(GameTables t)
    {
        var pets = t.Pets.Ids.Select(t.Pets.Find)
            .Where(p => p.Type == 1 && t.Items.Get((int)p.GetItemId()) is { IsPetItem: true } d && d.PetId == p.Id).ToList();
        return pets.FirstOrDefault(p => p.PassiveSkill.SkillId != 0 && t.Additional.GetLevel((uint)p.PassiveSkill.SkillId, p.PassiveSkill.Level) != null)
            ?? pets.FirstOrDefault();
    }

    sealed class Rig
    {
        public readonly PetSystemDialogController C;
        public readonly UiModel Model;
        public readonly UiHost Host;
        public readonly PetData Row;
        public readonly List<IOutPacket> Sent = new();
        public readonly List<long> Unsummoned = new(), Summoned = new();
        public readonly List<MessageBoxData> Boxes = new();
        public readonly List<string> Errors = new();
        public readonly List<string> Urls = new();
        public string Input = "";
        public Item PetItem;
        public PetIdentity Info;

        public readonly Dictionary<int, int> Counts = new();

        public Rig(PetSystemDialogController c = null, bool withPet = true, int[] features = null, Action<Rig> before = null)
        {
            Packs();
            Model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
            if (features != null) Model.Features.UnionWith(features);
            Row = BattlePet(Model.Tables);
            if (Row == null) Assert.Ignore("no battle pet item in this data");
            if (withPet) MakePet(3, 40);
            C = c ?? new PetSystemDialogController();
            if (c is not OtherPetSystemDialogController) C.Pet = () => PetItem;
            C.Info = () => Info;
            C.Send = p => { Sent.Add(p); return true; };
            C.Unsummon = Unsummoned.Add;
            C.Summon = Summoned.Add;
            C.ShowBox = Boxes.Add;
            C.InputText = _ => Input;
            C.UpdateBoxError = Errors.Add;
            C.Checker = BanTextChecker.FromPacks(packs, "en");
            C.CollectCount = k => Counts.TryGetValue(k, out var n) ? n : 0;
            before?.Invoke(this);
            var (rt, p) = src.Open(C.Movie, r => r.Budget = 20_000_000, C.Libraries);
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            p.ImageSize = url => { Urls.Add(url); return url.Contains(":avatar/") ? (10, 10) : null; };
            Host = new UiHost(p, C, Model);
            Assert.That(Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors) + " missing: " + string.Join("; ", rt.Missing.Keys.Take(20)));
            for (int i = 0; i < 10; i++) p.Tick();
        }

        public Item MakePet(int level, long exp)
        {
            int id = (int)Row.GetItemId();
            var it = Item.Create(Model.Tables.Items, id, 1);
            it.Uid = PetUid;
            it.Record = new EquipItem { Id = id, Uid = PetUid, PetLevel = level, PetExp = exp, PetName = "pet" };
            PetItem = it;
            Info = new PetIdentity("pet", exp, 0, (short)level, 1, 1);
            return it;
        }

        /// <summary>The page root the movie handed to OnChangeTab, or the tab opened by hand when the movie did not.</summary>
        public PetInfoPage Page()
        {
            if (C.Page?.Root == null) Assert.Fail("the bar's selectedIndex 0 did not call OnChangeTab(petInfo)");
            return C.Page;
        }

        public object Part(string name) => Host.Child(name, Page().Root);
        public string Text(object o) => Host.Get(o, "text") as string ?? Rt.ToString(Host.Get(o, "text"));
    }

    [Test, GameData]
    public void LoadsTheInfoTabAndShowsThePet()
    {
        var r = new Rig();
        Assert.That(r.Host.RT.Errors, Is.Empty);
        var page = r.Page();
        Assert.That(page.Name, Is.EqualTo("petInfo"));
        var basic = r.Part("m_basic");
        Assert.That(basic, Is.Not.Null);
        Assert.That(r.Text(r.Host.Child("m_name", basic)), Is.Not.Empty, "the pet's name");
        Assert.That(r.Host.Get(r.Host.Child("m_changeName", basic), "enabled"), Is.EqualTo(true), "own pet: rename on");
        Assert.That(r.Host.Get(r.Host.Child("m_slot", basic), "binding"), Is.EqualTo("PetInfoBasic.EQUIP0"), "set bagId");
        Assert.That(r.C.GetBinding(r.C.SlotBinding), Is.Not.Null, "the pet on the slot");
        Assert.That(page.SkillRows.Count, Is.GreaterThanOrEqualTo(3), "revive, auto use and auto pick rows");
        Assert.That(page.SkillRows[0]["buffName"], Is.EqualTo("$s_petsetting_auto_revive"));
        // vfunc_24(true) invalidates before validateNow: the renderers take the rows (PetSkillRenderer.setData), the revive row
        // without its button, the auto item use row with it
        var list = r.Host.Child("m_scrollingList", r.Part("m_skill"));
        object Row(int i) => r.Host.Invoke(list, "getRendererAt", i);
        string RowName(int i) => Rt.ToString(r.Host.Get(r.Host.Get(Row(i), "m_name"), "htmlText"));
        Assert.That(RowName(0), Does.Contain("petsetting_auto_revive"), "the revive row drawn");
        Assert.That(RowName(1), Does.Contain("petsetting_auto_itemuse"), "the auto item use row drawn");
        Assert.That((r.Host.Get(r.Host.Get(Row(0), "m_button"), "visible"), r.Host.Get(r.Host.Get(Row(1), "m_button"), "visible")),
            Is.EqualTo((false, true)), "only the auto item rows have the button");
        Assert.That(r.Host.Get(r.Part("m_stat"), "visible"), Is.EqualTo(true));
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    /// <summary>vfunc_65's collect tab (FUN_140e74d00: own window, feature 0x8d PetBattle) behind petInfo and petCompose; its page
    /// (TabContentsPetCollect vfunc_3) fills the group bar from GroupPets in key order behind the total row, every group's
    /// list (pets sorted, collected grade from GetCountByKey) and the total; the collect_pet tooltip; OpenCollectTab.</summary>
    [Test, GameData]
    public void TheCollectTabListsTheGroupsWithTheCollectedGrades()
    {
        var off = new Rig();
        Assert.That(off.C.Tabs.Select(t => t.Name), Is.EqualTo(new[] { "petInfo" }), "feature 0x8d off: no collect tab");

        Rig r = null;
        uint pet = 0; int group = 0;
        r = new Rig(features: new[] { 0x8d }, before: x =>
        {
            var collect = x.Model.Tables.Pets.Collect;
            (group, var pets) = collect.GroupPets.Where(g => collect.Find(g.Key)).OrderBy(g => g.Key).FirstOrDefault();
            if (pets == null) Assert.Ignore("no pet collect group in this data");
            pet = pets.Min();
            x.Counts[(int)pet] = 3;
        });
        Assert.That(r.C.Tabs.Select(t => t.Name), Is.EqualTo(new[] { "petInfo", "petCompose", "petCollect" }));
        var bar = r.Host.Child("m_buttonBar");
        Assert.That(Rt.ToInt32(r.Host.Get(r.Host.Get(bar, "dataProvider"), "length")), Is.EqualTo(3), "one bar row per tab");

        r.Host.Set(bar, "selectedIndex", 2);
        for (int i = 0; i < 5; i++) r.Host.Player.Tick();
        var page = r.C.Collect;
        Assert.That(r.C.Current, Is.SameAs(page), "the bar's change called OnChangeTab(petCollect)");
        Assert.That(page.Root, Is.Not.Null);
        var collectUi = r.Host.Child("m_collectGroupButtonBar", page.Root);
        var groups = r.Model.Tables.Pets.Collect.GroupPets.Keys.Count(r.Model.Tables.Pets.Collect.Find);
        Assert.That(Rt.ToInt32(r.Host.Get(r.Host.Get(collectUi, "dataProvider"), "length")), Is.EqualTo(1 + groups), "total row + each group");
        Assert.That(r.Model.Tables.StringTableText(0x41, group), Is.Not.Empty, "the group's tab name (string table 0x41)");
        var row1 = r.Host.Get(r.Host.Get(collectUi, "dataProvider"), "1");
        Assert.That(r.Host.Get(row1, "label"), Is.EqualTo(r.Model.Tables.StringTableText(0x41, group)), "the first group's bar row");
        Assert.That(page.TotalCount(), Is.EqualTo(1));
        Assert.That(r.Text(r.Host.Child("m_totalCountText", page.Root)), Does.Contain("1"));
        Assert.That(page.Rows(group), Does.Contain((pet, 3)), "the collected pet with its grade");
        Assert.That(page.Rows(group).Select(x => x.Pet), Is.Ordered, "stable_sort ascending");
        Assert.That(page.Rows(0).Count, Is.GreaterThanOrEqualTo(page.Rows(group).Count), "the total list holds every group");

        var tip = r.C.GetUserData("getTooltip", new object[] { "collect_pet", pet });
        Assert.That(tip, Is.Not.Null);
        Assert.That(tip["tooltipAlign"], Is.EqualTo(5));
        Assert.That((string)tip["text"], Does.StartWith("<FONT color='#"));
        Assert.That((string)tip["text"], Does.Not.Contain(r.Model.Tables.Common("s_pet_collect_pet_tooltip_capture_place") ?? "\0"), "no field: no place line");

        // :396-425: the pet's fields the world map shows, by name, joined by ", " (a field the map does not show is left out)
        uint[] fields = Enumerable.Range(2000000, 2000).Select(i => (uint)i).Where(f => !string.IsNullOrEmpty(r.Model.Tables.StringTableText(3, f))).Take(3).ToArray();
        if (fields.Length < 3) Assert.Ignore("no map names in this data");
        r.C.PetFields = p => p == pet ? fields : Array.Empty<uint>();
        r.C.FieldOnWorldMap = f => f != fields[1];
        string places = r.Model.Tables.StringTableText(3, fields[0]) + ", " + r.Model.Tables.StringTableText(3, fields[2]);
        string placeLine = Ms2.Quest.ClientFormat.Format(r.Model.Tables.Common("s_pet_collect_pet_tooltip_capture_place") ?? "", places);
        tip = r.C.GetUserData("getTooltip", new object[] { "collect_pet", pet });
        Assert.That((string)tip["text"], Does.Contain(placeLine));
        Assert.That((string)tip["text"], Does.Not.Contain(r.Model.Tables.StringTableText(3, fields[1]) + ", "));

        Assert.That(r.C.OnCallback("OnCollectAvatar", new object[] { pet }), Is.True);
        r.Host.Set(bar, "selectedIndex", 0);
        for (int i = 0; i < 5; i++) r.Host.Player.Tick();
        Assert.That(page.Root, Is.Null, "OnRemoveTab: vfunc_4 drops the page");
        r.C.OpenCollectTab(group);
        Assert.That(Rt.ToInt32(r.Host.Get(bar, "selectedIndex")), Is.EqualTo(2), "OpenCollectTab selects the collect tab");
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    bool LoadedAvatar(Rig r) => r.Urls.Any(u => System.Text.RegularExpressions.Regex.IsMatch(u, $@"^img://{r.Host.Id}:avatar/[1-9]\d*/[1-9]\d*$"));

    /// <summary>PetInfoPreview (tabcontentspetinfo.cpp:997-1110): vfunc_3 makes the pet's UIAvatarPet and loads the render target
    /// "img://&lt;id&gt;:avatar/&lt;w&gt;/&lt;h&gt;" at the start angle FUN_141b48480(0xb, 0); vfunc_6 hands the OnAvatar* calls to
    /// it (a right drag turns it, the wheel zooms); the page's leave (vfunc_2) unloads the target and drops the avatar.</summary>
    [Test, GameData]
    public void TheInfoPreviewDrawsThePetsAvatarAndItsCallsTurnIt()
    {
        var r = new Rig();
        r.Page();
        var a = r.C.PreviewAvatar;
        Assert.That(a, Is.Not.Null, "the preview's avatar");
        Assert.That(a.Row, Is.SameAs(r.Row), "of the pet's row");
        Assert.That(a.Control.Angle.Z, Is.EqualTo(PetPreviewAvatar.StartAngle));
        Assert.That(PetPreviewAvatar.StartAngle, Is.EqualTo(300f), "the kind 11 preview angle");
        Assert.That(LoadedAvatar(r), Is.True, "loadRenderTarget: " + string.Join(", ", r.Urls));

        int turned = 0; var zooms = new List<bool>();
        a.Control.Turned += () => turned++;
        a.Control.Zoom += zooms.Add;
        Assert.That(r.C.OnCallback("OnAvatarMouseDown", new object[] { 1 }), Is.True);
        Assert.That(r.C.OnCallback("OnAvatarMouseMove", new object[] { 40, 0, 1 }), Is.True);
        Assert.That(turned, Is.EqualTo(1), "the right drag turns the avatar");
        Assert.That(a.Control.Angle.Z, Is.Not.EqualTo(PetPreviewAvatar.StartAngle));
        Assert.That(r.C.OnCallback("OnAvatarMouseWheel", new object[] { 1 }), Is.True);
        Assert.That(zooms, Is.EqualTo(new[] { true }));

        PetPreviewAvatar dropped = null;
        r.C.PreviewDropped += x => dropped = x;
        r.C.OnRemoveTab();
        Assert.That(dropped, Is.SameAs(a), "the leave drops the avatar");
        Assert.That(r.C.PreviewAvatar, Is.Null);
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    /// <summary>TabContentsPetCollect (tabcontentspetcollect.cpp:457-575): OnCollectAvatar makes the clicked pet's avatar and
    /// loads the render target; a second pet goes to the same avatar (SetItemData), which turns back to the start angle
    /// (vfunc_o178_0 @0x140caec50); a pet without pet item data makes none.</summary>
    [Test, GameData]
    public void TheCollectAvatarTakesTheClickedPetAndTurnsBackForTheNext()
    {
        var r = new Rig(features: new[] { 0x8d });
        var t = r.Model.Tables;
        var pets = t.Pets.Ids.Where(id => t.Pets.Find(id) is { } p && t.Items.Get((int)p.GetItemId()) is { IsPetItem: true }).Take(2).ToList();
        if (pets.Count < 2) Assert.Ignore("fewer than two pets with pet items in this data");
        r.Host.Set(r.Host.Child("m_buttonBar"), "selectedIndex", 2);
        for (int i = 0; i < 5; i++) r.Host.Player.Tick();
        Assert.That(r.C.Current, Is.SameAs(r.C.Collect));
        Assert.That(r.C.PreviewAvatar, Is.Null, "nothing clicked yet");
        r.Urls.Clear();

        Assert.That(r.C.OnCallback("OnCollectAvatar", new object[] { pets[0] }), Is.True);
        var a = r.C.PreviewAvatar;
        Assert.That(a?.Row, Is.SameAs(t.Pets.Find(pets[0])));
        for (int i = 0; i < 3; i++) r.Host.Player.Tick();     // the image loader answers on the next frames
        Assert.That(LoadedAvatar(r), Is.True, "loadRenderTarget: " + string.Join(", ", r.Urls));
        r.C.OnCallback("OnAvatarMouseDown", new object[] { 1 });
        r.C.OnCallback("OnAvatarMouseMove", new object[] { 0, 40, 1 });
        r.C.OnCallback("OnAvatarMouseMove", new object[] { 40, 0, 1 });
        Assert.That(a.Control.Angle.Z, Is.Not.EqualTo(PetPreviewAvatar.StartAngle), "turned");

        int changed = 0;
        a.Changed += () => changed++;
        r.C.OnCallback("OnCollectAvatar", new object[] { pets[1] });
        Assert.That(r.C.PreviewAvatar, Is.SameAs(a), "SetItemData on the avatar kept");
        Assert.That(a.Row, Is.SameAs(t.Pets.Find(pets[1])));
        Assert.That(changed, Is.EqualTo(1));
        Assert.That(a.Control.Angle, Is.EqualTo((0f, 0f, PetPreviewAvatar.StartAngle)), "back at the start angle");
        r.C.OnCallback("OnCollectAvatar", new object[] { pets[1] });
        Assert.That(changed, Is.EqualTo(1), "the same pet again: nothing new");
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    /// <summary>ApplyRideeCamera's constants (unit_1402ab440_constantsblocks.cpp:1462-1465): UgcshopRideeCameraLookat / Pos are
    /// efd::Point3 texts, MinDistance / ZoomVelocity floats; the data sets every one.</summary>
    [Test, GameData]
    public void TheRideeCameraConstantsLoad()
    {
        Packs();
        var t = GameTables.Shared(packs, "en");
        TestContext.Out.WriteLine($"lookat {t.RideeCameraLookat} pos {t.RideeCameraPos} min {t.RideeCameraMinDistance} velocity {t.RideeCameraZoomVelocity}");
        Assert.That(t.RideeCameraPos, Is.Not.EqualTo((0f, 0f, 0f)), "the eye offset");
        Assert.That(t.RideeCameraMinDistance, Is.GreaterThan(0f));
        Assert.That(t.RideeCameraZoomVelocity, Is.GreaterThan(0f));
    }

    [Test]
    public void APoint3ConstantIsThreeNumbers()
    {
        var def = (1f, 2f, 3f);
        Assert.That(GameTables.Point3("10,-5,50", def), Is.EqualTo((10f, -5f, 50f)));
        Assert.That(GameTables.Point3(" 0.5, 1 ,2 ", def), Is.EqualTo((0.5f, 1f, 2f)));
        Assert.That(GameTables.Point3("1,2", def), Is.EqualTo(def));
        Assert.That(GameTables.Point3("a,b,c", def), Is.EqualTo(def));
        Assert.That(GameTables.Point3(null, def), Is.EqualTo(def));
    }

    [Test, GameData]
    public void WithoutAPetTheBasicResetsAndTheStatHides()
    {
        var r = new Rig(withPet: false);
        var basic = r.Part("m_basic");
        Assert.That(r.Text(r.Host.Child("m_name", basic)), Is.Empty);
        Assert.That(r.Host.Get(r.Host.Child("m_changeName", basic), "enabled"), Is.EqualTo(false));
        Assert.That(r.Host.Get(r.Part("m_stat"), "visible"), Is.EqualTo(false));
        Assert.That(r.C.GetBinding(r.C.SlotBinding), Is.Null);
        Assert.That(r.Page().SkillRows, Is.Empty);
        r.MakePet(2, 0);
        r.C.NotifyPage(1);
        Assert.That(r.Text(r.Host.Child("m_name", basic)), Is.Not.Empty, "the info event fills it");
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void TheRenameAsksConfirmsAndSendsTheName()
    {
        var r = new Rig();
        r.C.OnCallback("OnChangeName", Array.Empty<object>());
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        var ask = r.Boxes[0];
        Assert.That(ask.Type, Is.EqualTo(10));
        Assert.That(ask.InputMaxChars, Is.EqualTo(r.Model.Tables.PetNameLengthMax));

        r.Input = "pet";
        Assert.That(ask.Callback(0, ask), Is.False, "the same name keeps the box");
        Assert.That(r.Errors, Is.EqualTo(new[] { r.Model.Tables.Common(0xc1b) }));
        r.Input = "";
        Assert.That(ask.Callback(0, ask), Is.False);
        Assert.That(r.Boxes, Has.Count.EqualTo(1));

        r.Input = ",Newname,";
        Assert.That(ask.Callback(0, ask), Is.False);
        Assert.That(r.Boxes, Has.Count.EqualTo(2), "the confirm");
        var confirm = r.Boxes[1];
        Assert.That(confirm.Type, Is.EqualTo(1));
        Assert.That(confirm.ArgString(0, ""), Is.EqualTo("Newname"), "trimmed of ','");
        Assert.That(r.Sent, Is.Empty);
        Assert.That(confirm.Callback(1, confirm), Is.True);
        Assert.That(r.Sent, Is.Empty, "no sends on the no");
        Assert.That(confirm.Callback(0, confirm), Is.True);
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { new PetRenameRequest("Newname") }));
        Assert.That(ask.Callback(1, ask), Is.True, "any other button closes the ask");
    }

    [Test, GameData]
    public void TheRenameClosesTheNameBoxBeforeTheConfirm()
    {
        // FUN_140cb9ba0 calls FUN_14151f200 (the shown box closes, the queue moves on) before it shows the confirm
        var order = new List<string>();
        var r = new Rig(before: x =>
        {
            x.C.NextBox = () => order.Add("next");
            x.C.ShowBox = b => { x.Boxes.Add(b); order.Add("show " + b.Type); };
        });
        r.C.OnChangeName();
        r.Input = "Newname";
        var ask = r.Boxes[0];
        Assert.That(ask.Callback(0, ask), Is.False);
        Assert.That(order, Is.EqualTo(new[] { "show 10", "next", "show 1" }));
    }

    [Test, GameData]
    public void WithTheAutoItemUseDialogOpenTheRenameAndThePickDoNothing()
    {
        // OnChangeName (@0x140cb9900) and the auto pick row (@0x140cbb750) return first while 0x4ef4 is shown
        bool open = true;
        int picks = 0;
        var r = new Rig(before: x =>
        {
            x.C.AutoItemUseOpen = () => open;
            x.C.OpenItemGetOption = () => picks++;
        });
        r.Page();
        r.C.OnCallback("OnChangeName", Array.Empty<object>());
        r.C.OnCallback("OnAutoItemPick", Array.Empty<object>());
        Assert.That((r.Boxes.Count, picks), Is.EqualTo((0, 0)));
        open = false;
        r.C.OnCallback("OnChangeName", Array.Empty<object>());
        r.C.OnCallback("OnAutoItemPick", Array.Empty<object>());
        Assert.That((r.Boxes.Count, picks), Is.EqualTo((1, 1)));
    }

    [Test, GameData]
    public void ANameTheCheckerRefusesGoesOnTheErrorLine()
    {
        var r = new Rig();
        r.C.OnChangeName();
        var ask = r.Boxes[0];
        r.Input = new string('a', Math.Max(1, r.Model.Tables.PetNameLengthMin - 1));
        if (r.Model.Tables.PetNameLengthMin <= 1) Assert.Ignore("no minimum pet name length in this data");
        Assert.That(ask.Callback(0, ask), Is.False);
        Assert.That(r.Errors, Has.Count.EqualTo(1));
        Assert.That(r.Errors[0], Is.Not.Empty);
        Assert.That(r.Boxes, Has.Count.EqualTo(1), "no confirm");
    }

    [Test, GameData]
    public void ThePetSlotsUseUnsummonsAndADropSummons()
    {
        var r = new Rig();
        Assert.That(r.C.OnCallback("notifySlotUse", new object[] { r.C.SlotBinding, 1 }), Is.True);
        Assert.That(r.Unsummoned, Is.EqualTo(new[] { PetUid }));
        r.C.DropOnPetSlot(99);
        Assert.That(r.Summoned, Is.EqualTo(new[] { 99L }));
        r.Model.HasLocalPlayer = false;
        Assert.That(r.C.UsePetSlot(), Is.False);
    }

    [Test, GameData]
    public void TheCloseButtonClosesTheWindow()
    {
        var r = new Rig();
        Assert.That(r.C.IsClosed, Is.False);
        var close = r.Host.Child("m_close");
        Assert.That(close, Is.Not.Null, "the movie has the X");
        r.Host.Player.Call(close, "dispatchEvent", new object[] { r.Host.RT.GetClass("flash.events.MouseEvent").Construct("click", false, false) });
        for (int i = 0; i < 120 && !r.C.IsClosed; i++) r.Host.Player.Tick();
        Assert.That(r.C.IsClosed, Is.True, "m_close -> OnCloseDialog");
        Assert.That(r.C.Page, Is.Null);
        r.C.NotifyPage(1);
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    internal static Item AnotherPet()
    {
        Packs();
        var t = GameTables.Shared(packs, "en");
        var row = BattlePet(t);
        if (row == null) Assert.Ignore("no battle pet item in this data");
        int id = (int)row.GetItemId();
        var pet = Item.Create(t.Items, id, 1);
        pet.Uid = PetUid;
        pet.Record = new EquipItem { Id = id, Uid = PetUid, PetLevel = 2, PetName = "theirs" };
        return pet;
    }

    [Test, GameData]
    public void AnotherPlayersPetShowsWithTheOwnerAndNoRename()
    {
        var other = new OtherPetSystemDialogController();
        var pet = AnotherPet();
        other.ShowPet(pet, "Owner");
        var r = new Rig(other);
        Assert.That(r.C.PetItem, Is.SameAs(pet));
        var basic = r.Part("m_basic");
        Assert.That(r.Host.Get(r.Host.Child("m_changeName", basic), "enabled"), Is.EqualTo(false), "another's pet: no rename");
        Assert.That(r.Host.Get(r.Host.Child("m_slot", basic), "binding"), Is.EqualTo("OtherPetInfoBasic.EQUIP0"), "set bagId");
        var rows = r.Page().SkillRows;
        Assert.That(rows.Select(x => x["buffName"]), Is.SupersetOf(new[] { "$s_petsetting_auto_itemuse", "$s_petsetting_auto_itempick" }),
            "another's pet shows the auto item rows (FillSkillList adds them for both windows)");
        Assert.That(rows.Where(x => x.ContainsKey("button")), Is.Empty, "no auto item buttons on another's pet");
        var title = r.Host.Child("m_title");
        if (title != null)
            Assert.That(r.Text(title), Does.Contain("Owner"));

        var next = Item.Create(GameTables.Shared(packs, "en").Items, pet.Record.Id, 1);
        next.Uid = PetUid + 1;
        next.Record = new EquipItem { Id = pet.Record.Id, Uid = PetUid + 1, PetLevel = 5 };
        other.ShowPet(null, "Nobody");
        Assert.That(r.C.PetItem, Is.SameAs(pet), "a null pet is ignored");
        other.ShowPet(next, null);
        Assert.That(r.C.PetItem, Is.SameAs(next));
        Assert.That(other.Owner, Is.Null);
        if (title != null) Assert.That(r.Text(title), Does.Contain("Owner"), "an owner out of the field leaves the title");
        r.C.Close();
        Assert.That(r.C.PetItem, Is.Null, "the close drops the pet");
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void EveryBattlePetsOptionTextIsBuilt()
    {
        Packs();
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var t = model.Tables;
        int n = 0, withText = 0;
        foreach (var p in t.Pets.Ids.Select(t.Pets.Find))
        {
            if (t.Items.Get((int)p.GetItemId()) is not { IsPetItem: true } d || d.PetId != p.Id) continue;
            var it = Item.Create(t.Items, d.Id, 1);
            it.Record = new EquipItem { Id = d.Id, Uid = 1, PetLevel = 2 };
            string s = new ItemTooltip(model, 0).OptionDescription(it);
            n++;
            if (s.Length > 0) withText++;
        }
        TestContext.Out.WriteLine($"pet items: {n}, with option text: {withText}");
        if (n == 0) Assert.Ignore("no pet item in this data");
        Assert.That(new ItemTooltip(model, 0).OptionDescription(null), Is.Empty);
    }

    /// <summary>ASTooltip::FUN_1409d1d30 (astooltip.cpp:2398) and FUN_1409c9170 (:1394-1431): a taming pet's tooltip says its size-up
    /// level and shows the exp gauge (the max level text and 100 percent at PetMaxLevel); another pet type has neither.</summary>
    [Test, GameData]
    public void ATamingPetsTooltipHasTheSizeUpRowAndTheExpGauge()
    {
        Packs();
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var t = model.Tables;
        var p = t.Pets.Ids.Select(t.Pets.Find).FirstOrDefault(x => x.Type == 1 && t.Items.Get((int)x.GetItemId()) is { IsPetItem: true } d && d.PetId == x.Id);
        if (p == null) Assert.Ignore("no taming pet item in this data");
        var d = t.Items.Get((int)p.GetItemId());
        Item At(ushort level, long exp)
        {
            var it = Item.Create(t.Items, d.Id, 1);
            it.Record = new EquipItem { Id = d.Id, Uid = 1, PetLevel = (short)level, PetExp = exp };
            return it;
        }
        var tip = new ItemTooltip(model, 0);
        var mid = At(2, 0);
        tip.SetStatDescription(mid);
        var row = (Dictionary<string, object>)tip.Data["statDescription"];
        if (Ms2.Quest.ClientFormat.Format(t.Common("s_word_petlevel_sizeup"), 2).Length > 0)
            Assert.That((string)row["text"], Is.EqualTo(Ms2.Quest.ClientFormat.Format(t.Common("s_word_petlevel_sizeup"), 2)));
        long need = t.PetExp.Need(2, mid.Rarity, (ushort)d.LevelLimit);
        tip.Fill(At(2, need / 2));
        Assert.That(tip.Data["itemEnchantExpPercent"], Is.EqualTo(need > 0 ? 50 : 0));
        string expText = (string)tip.Data["itemEnchantExpString"];
        Assert.That(expText, Does.Contain(PetSystemDialogController.Num(need)));
        tip.Fill(At((ushort)t.PetMaxLevel, 5));
        Assert.That(tip.Data["itemEnchantExpPercent"], Is.EqualTo(100));
        Assert.That(tip.Data["itemEnchantExpString"], Is.EqualTo(t.Common("s_mag_skillbook_max_level")));

        // CItem::GetPetLevel (item.cpp:455) returns 0 when no server EquipItem record is attached (previews, shops, rewards)
        var bare = Item.Create(t.Items, d.Id, 1);
        var bareTip = new ItemTooltip(model, 0);
        Assert.DoesNotThrow(() => bareTip.Fill(bare));
        var bareRow = (Dictionary<string, object>)bareTip.Data["statDescription"];
        if (Ms2.Quest.ClientFormat.Format(t.Common("s_word_petlevel_sizeup"), 0).Length > 0)
            Assert.That((string)bareRow["text"], Is.EqualTo(Ms2.Quest.ClientFormat.Format(t.Common("s_word_petlevel_sizeup"), 0)));

        // a type-0 (non-taming) pet has neither the size-up statDescription row nor the exp gauge
        var nonTaming = t.Pets.Ids.Select(t.Pets.Find).FirstOrDefault(x => x.Type == 0
            && t.Items.Get((int)x.GetItemId()) is { IsPetItem: true } nd && nd.PetId == x.Id
            && t.ItemDescription(nd.Id, "mainDescription").Length == 0);
        Assert.That(nonTaming, Is.Not.Null, "expected a type-0 pet item without mainDescription");
        var plain = Item.Create(t.Items, (int)nonTaming.GetItemId(), 1);
        plain.Record = new EquipItem { Id = plain.Data.Id, Uid = 2, PetLevel = 2 };
        var plainTip = new ItemTooltip(model, 0);
        plainTip.Fill(plain);
        Assert.That(plainTip.Data.ContainsKey("statDescription"), Is.False, "a type-0 pet has no size-up row");
        Assert.That(plainTip.Data.ContainsKey("itemEnchantExpPercent"), Is.False, "a type-0 pet has no exp gauge");
    }

    /// <summary>CItemOption::FUN_1405cb900 (itemoptiondata_1.cpp:156): a pet's group 2 names come in GetDisplayOrder order (special
    /// 0x18 = 3, special 0x19 = 4, stat 4 through its special key 0xb4 = 5), not the map order (stats first); the Change Attributes
    /// text counts them.</summary>
    [Test, GameData]
    public void PetGroupTwoNamesAreInDisplayOrder()
    {
        Packs();
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var t = model.Tables;
        var d = t.Pets.Ids.Select(t.Pets.Find).Select(p => t.Items.Get((int)p.GetItemId())).FirstOrDefault(x => x is { IsPetItem: true });
        if (d == null) Assert.Ignore("no pet item in this data");
        var it = Item.Create(t.Items, d.Id, 1);
        it.Record = new EquipItem { Id = d.Id, Uid = 1, PetLevel = 2 };
        var o = it.Record.Options;
        o.Stat[2][4] = 30;
        o.Special[2][0x19] = 20;
        o.Special[2][0x18] = 10;
        var tip = new ItemTooltip(model, 0);
        Assert.That(tip.PetGroupNames(o, 2),
            Is.EqualTo(new[] { t.ItemOptions.SpecialOption(0x18), t.ItemOptions.SpecialOption(0x19), t.StatOption(4) }));
        tip.RemakeOptionText(it, 2, true, out int count);
        Assert.That(count, Is.EqualTo(3), "the old port gave a pet no group 2 rows");
        Assert.That(ItemOptionTables.DisplayOrder(ItemOptionTables.StatSpecialKey(0x17)), Is.EqualTo(1u));
        Assert.That(ItemOptionTables.DisplayOrder(0x42), Is.Zero, "a key outside the table orders 0");
    }

    /// <summary>FUN_1409c9170 (astooltip.cpp:1257-1264): with flag 0x10000 a pet's kind 2 block gets the option count row
    /// s_pet_item_option_count (FUN_14072fd00 answers 1), even without options; another flag set has none.</summary>
    [Test, GameData]
    public void APetsStatusBlockHasTheOptionCountRowWithFlag10000()
    {
        Packs();
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var t = model.Tables;
        var d = t.Pets.Ids.Select(t.Pets.Find).Select(p => t.Items.Get((int)p.GetItemId())).FirstOrDefault(x => x is { IsPetItem: true });
        if (d == null) Assert.Ignore("no pet item in this data");
        var it = Item.Create(t.Items, d.Id, 1);
        it.Record = new EquipItem { Id = d.Id, Uid = 1, PetLevel = 2 };
        string row = Ms2.Quest.ClientFormat.Format(t.Common("s_tooltip_itemoption_stat_row"), Ms2.Quest.ClientFormat.Format(t.Common("s_pet_item_option_count"), 1));
        if (row.Length == 0) Assert.Ignore("no pet option count text in this data");
        var with = new ItemTooltip(model, 0x10000);
        with.Fill(it);
        Assert.That((string)with.Data["itemStatus"], Does.Contain(row));
        var without = new ItemTooltip(model, 0x80);
        without.Fill(it);
        Assert.That(without.Data.TryGetValue("itemStatus", out var plain) ? (string)plain : "", Does.Not.Contain(row));
    }

    /// <summary>FUN_1409cc090 (astooltip.cpp:1549-1559) and CItem::FUN_14052a060 (item.cpp:2127): every pet item at every rank
    /// 1..6 in both data sets resolves its pick count from the data set's random table (KMS: table/itemoptionrandom.xml by
    /// RandomCode(d, rank); GMS2: itemoption/option/random/*.xml by d.RandomId and grade, null when RandomId is 0) and renders
    /// the compact tooltip's option count as s_pet_item_option_count without a socket row.</summary>
    [Test, GameData]
    public void APetsCompactBlockCountsItsOptionsAsPetOptions()
    {
        Packs();
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var t = model.Tables;
        bool kms = packs.Exists("Xml", "table/itemoptionrandom.xml");
        var kmsRandoms = new Dictionary<int, (int Pick, bool RarePickOne)>();
        var gms2Picks = new Dictionary<(int Code, int Grade), int>();
        if (kms)
        {
            foreach (var e in GameStrings.Parse(packs.Read("Xml", "table/itemoptionrandom.xml")).Root.Elements("option"))
            {
                string feature = (string)e.Attribute("feature") ?? "";
                if (feature.Length != 0 && !LobbyFeatures.IsEnabledByName(packs, feature)) continue;
                int code = ItemData.Atoi((string)e.Attribute("code") ?? "0");
                if (code == 0 || kmsRandoms.ContainsKey(code)) continue;
                kmsRandoms[code] = (ItemData.Atoi((string)e.Attribute("pickCount") ?? "0"), ItemData.Atoi((string)e.Attribute("isRarePickOne") ?? "0") != 0);
            }
        }
        else
        {
            foreach (var name in packs.List("Xml").Where(n => n.StartsWith("itemoption/option/random/", StringComparison.Ordinal) && n.EndsWith(".xml", StringComparison.Ordinal))
                         .OrderBy(n => n, StringComparer.Ordinal))
            {
                foreach (var e in GameStrings.Parse(packs.Read("Xml", name)).Root.Elements("option"))
                {
                    string feature = (string)e.Attribute("feature") ?? "";
                    if (feature.Length != 0 && !LobbyFeatures.IsEnabledByName(packs, feature)) continue;
                    int code = ItemData.Atoi((string)e.Attribute("code") ?? "0");
                    if (code == 0) continue;
                    int grade = ItemData.Atoi((string)e.Attribute("grade") ?? "0");
                    var parts = ((string)e.Attribute("optionNumPick") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    gms2Picks.TryAdd((code, grade), parts.Length == 0 ? 0 : ItemData.Atoi(parts[^1]));
                }
            }
        }

        int pets = 0, pairs = 0, withTable = 0, withoutTable = 0;
        foreach (var d in t.Pets.Ids.Select(t.Pets.Find).Select(p => t.Items.Get((int)p.GetItemId())).Where(x => x is { IsPetItem: true }))
        {
            pets++;
            int additional = 0;
            if (d.HasAdditionalEffect)
            {
                for (int j = 0; j < d.AdditionalEffectIds.Count && j < d.AdditionalEffectLevels.Count; j++)
                {
                    uint aid = (uint)ItemData.Atoi(d.AdditionalEffectIds[j]);
                    ushort alv = d.AdditionalEffectLevels[j];
                    var lv = t.Additional.GetLevel(aid, alv);
                    if (lv != null && lv.VisibleItemOption && !string.IsNullOrEmpty(t.AdditionalDescription(aid, alv, "name")))
                        additional++;
                }
            }
            for (int rank = 1; rank <= 6; rank++)
            {
                pairs++;
                var it = Item.Create(t.Items, d.Id, rank);
                int? expectedPick;
                if (kms)
                {
                    int code = ItemOptionTables.RandomCode(d, it.Rarity);
                    if (code != 0 && kmsRandoms.TryGetValue(code, out var row))
                        expectedPick = row.RarePickOne && it.Rarity == 2 ? 1 : row.RarePickOne && it.Rarity == 1 ? 0 : row.Pick;
                    else
                        expectedPick = null;
                }
                else
                {
                    expectedPick = d.RandomId != 0 && gms2Picks.TryGetValue((d.RandomId, it.Rarity), out int n) ? n : null;
                }
                if (expectedPick != null) withTable++; else withoutTable++;
                int? actualPick = t.ItemOptions.PickCount(d, it.Rarity);
                Assert.That(actualPick, Is.EqualTo(expectedPick), $"pet item {d.Id} rank {rank} (randomId {d.RandomId}, constantId {d.ConstantId})");

                it.Record = new EquipItem { Id = d.Id, Uid = 1, PetLevel = 2 };
                var tip = new ItemTooltip(model, 0x800);
                tip.Fill(it);
                int skip = 0;
                foreach (int s in it.Record.Options.Stat[0].Keys) if (d.HasStat(s)) skip = s == 0x1b || s == 0x1c ? 2 : 1;
                int total = it.Record.Options.Stat[0].Count + it.Record.Options.Special[0].Count - skip + (expectedPick ?? 0) + additional;
                string status = tip.Data.TryGetValue("itemStatus", out var v) ? (string)v : "";
                if (total >= 1)
                {
                    string count = Ms2.Quest.ClientFormat.Format(t.Common("s_pet_item_option_count"), total);
                    Assert.That(status, Does.Contain(count), $"pet item {d.Id} rank {rank}");
                    Assert.That(status, Does.Not.Contain(Ms2.Quest.ClientFormat.Format(t.Common("s_itemsocketsystem_socket_maxcount"), 1)));
                }
                else
                {
                    Assert.That(status, Is.Empty, $"pet item {d.Id} rank {rank} has no options");
                }
            }
        }
        TestContext.Out.WriteLine($"pet items: {pets}, (pet, rank) pairs: {pairs}, with table: {withTable}, without table: {withoutTable}");
        Assert.That(pets, Is.GreaterThan(0), "expected pet items in this data");
        Assert.That(withTable, Is.GreaterThan(0), "expected pet ranks with random option tables in this data");
    }

    /// <summary>GMS2 pet pick counts (itemoption/option/random/itemoptionrandom_pet_60.xml): battle pet 61000002 (RandomId 61000019)
    /// resolves grades 1..5 to pick counts 0..4 and formats compact tooltips with s_pet_item_option_count(1..4), while non-battle
    /// pet 60000001 (RandomId 0, ConstantId 1) has no random option table and gets null at every rank. KMS companion:
    /// <see cref="APetsCompactBlockCountsItsOptionsAsPetOptions"/> (runs on both KMS and GMS2).</summary>
    [Test, GameData("gms2")]
    public void Gms2PetPickCountFollowsRandomIdAndSkipsNonBattlePets()
    {
        Packs();
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var t = model.Tables;
        var slime = t.Items.Get(61000002);
        Assert.That(slime, Is.Not.Null);
        Assert.That(slime.IsPetItem, Is.True);
        Assert.That(slime.RandomId, Is.EqualTo(61000019));
        Assert.That(t.ItemOptions.PickCount(slime, 1), Is.EqualTo(0));
        for (int rank = 2; rank <= 5; rank++)
        {
            int expected = rank - 1;
            Assert.That(t.ItemOptions.PickCount(slime, rank), Is.EqualTo(expected), $"Slime rank {rank}");
            var it = Item.Create(t.Items, slime.Id, rank);
            it.Record = new EquipItem { Id = slime.Id, Uid = 1, PetLevel = 2 };
            var tip = new ItemTooltip(model, 0x800);
            tip.Fill(it);
            string expectedCount = Ms2.Quest.ClientFormat.Format(t.Common("s_pet_item_option_count"), expected);
            Assert.That((string)tip.Data["itemStatus"], Does.Contain(expectedCount), $"Slime compact tooltip rank {rank}");
        }
        Assert.That(t.ItemOptions.PickCount(slime, 6), Is.Null);

        var nonBattle = t.Items.Get(60000001);
        Assert.That(nonBattle, Is.Not.Null);
        Assert.That(nonBattle.IsPetItem, Is.True);
        Assert.That(nonBattle.RandomId, Is.Zero);
        for (int rank = 1; rank <= 6; rank++)
            Assert.That(t.ItemOptions.PickCount(nonBattle, rank), Is.Null, $"non-battle pet 60000001 rank {rank}");
        var nbItem = Item.Create(t.Items, nonBattle.Id, 2);
        nbItem.Record = new EquipItem { Id = nonBattle.Id, Uid = 2, PetLevel = 1 };
        var nbTip = new ItemTooltip(model, 0x800);
        nbTip.Fill(nbItem);
        Assert.That(nbTip.Data.TryGetValue("itemStatus", out var nbStatus) ? (string)nbStatus : "", Is.Empty);
    }

    /// <summary>CItemOptionTable::GetRandomOptionRange / GetRandomSpecialOptionRange / IsHighRollValue / IsHighRollSpecialValue
    /// (itemoptiondata_3.cpp:582, :597, :614, :639) and FormatRandomOptionValue / FormatRandomSpecialOptionValue (astooltip.cpp:704,
    /// :711, :742, :749): KMS pets have RandomId == 0 and resolve random option ranges and high-roll highlights through
    /// CItemData::FUN_14053eff0(rarity) (0x3a2c941..0x3a2c944). Verifies pet 61000002 at rank 4 (stat hp and special ability, across
    /// ItemTooltip.Fill, RemakeOptionText and RemakeHighRollText) and sweeps every KMS pet item across ranks 2..6. GMS2 companion:
    /// <see cref="Gms2ItemFileTests.EveryGms2RandomOptionValueHasARange"/> (GMS2 variation tables have no highStat, so IsHighRoll is
    /// always false there).</summary>
    [Test, GameData("kms")]
    public void KmsPetRandomOptionsHighlightMaxAndHighRolls()
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("GMS2 pets carry a RandomId and GMS2 variation tables have no highStat");
        Packs();
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var t = model.Tables;
        var o = t.ItemOptions;

        var variations = new Dictionary<int, (int High, int First, int Last)>();
        foreach (var e in GameStrings.Parse(packs.Read("Xml", "table/itemoptionvariation.xml")).Root.Elements("option"))
        {
            int id = ItemData.Atoi((string)e.Attribute("id") ?? "0");
            if (variations.ContainsKey(id)) continue;
            var vals = e.Elements("v").Select(v => ItemData.Atoi((string)v.Attribute("stat") ?? "0")).ToList();
            variations[id] = (ItemData.Atoi((string)e.Attribute("highStat") ?? "0"), vals.Count > 0 ? vals[0] : 0, vals.Count > 0 ? vals[^1] : 0);
        }
        var randomEntries = new Dictionary<int, List<(int Stat, int Special, int StatId)>>();
        foreach (var e in GameStrings.Parse(packs.Read("Xml", "table/itemoptionrandom.xml")).Root.Elements("option"))
        {
            string feature = (string)e.Attribute("feature") ?? "";
            if (feature.Length != 0 && !LobbyFeatures.IsEnabledByName(packs, feature)) continue;
            int code = ItemData.Atoi((string)e.Attribute("code") ?? "0");
            if (code == 0 || randomEntries.ContainsKey(code)) continue;
            var list = new List<(int, int, int)>();
            foreach (var v in e.Elements("v"))
            {
                string vf = (string)v.Attribute("feature") ?? "";
                if (vf.Length != 0 && !LobbyFeatures.IsEnabledByName(packs, vf)) continue;
                string name = (string)v.Attribute("name") ?? "";
                if (name.Length == 0) continue;
                int sid = ItemData.Atoi((string)v.Attribute("statID") ?? "0");
                int st = o.FindStatByName(name);
                if (st != -1) { list.Add((st, 0, sid)); continue; }
                int sp = o.FindSpecialByName(name);
                if (sp != 0) list.Add((-1, sp, sid));
            }
            randomEntries[code] = list;
        }

        // Pet 61000002 (Slime, LevelLimit 50, ConstantId 61000019, RandomId 0) at rank 4 (0x3a2c943): hp stat 4 has range (17, 170), highStat 119.
        var slime = t.Items.Get(61000002);
        Assert.That(slime, Is.Not.Null);
        Assert.That(slime.IsPetItem, Is.True);
        Assert.That(slime.RandomId, Is.Zero);
        Assert.That(slime.LevelLimit, Is.GreaterThanOrEqualTo(50));
        Assert.That(o.RandomOptionRange(slime, 4, 4, 0), Is.EqualTo((17, 170)));

        string FormatStat(int stat, int val) => o.IsStatRate(stat)
            ? Ms2.Quest.ClientFormat.Format(o.StatValueText(stat), val / 10.0f)
            : Ms2.Quest.ClientFormat.Format(o.StatValueText(stat), val);
        string FormatSpecial(int special, int val) => o.IsSpecialRate(special)
            ? Ms2.Quest.ClientFormat.Format(o.SpecialValueText(special), val / 10.0f)
            : Ms2.Quest.ClientFormat.Format(o.SpecialValueText(special), val);
        string RowBest(string s) => Ms2.Quest.ClientFormat.Format(t.Common("s_tooltip_itemoption_stat_row_best"), s);
        string RowPlain(string s) => Ms2.Quest.ClientFormat.Format(t.Common("s_tooltip_itemoption_stat_row"), s);
        string MaxWrap(string s) => Ms2.Quest.ClientFormat.Format(t.Common("s_word_stat_max"), s);

        Item MakeRank4Pet(int stat, int special, int val)
        {
            var it = Item.Create(t.Items, slime.Id, 4);
            it.Record = new EquipItem { Id = slime.Id, Uid = 1, PetLevel = 2 };
            if (stat != -1) it.Record.Options.Stat[2][stat] = val;
            else it.Record.Options.Special[2][special] = val;
            return it;
        }

        // Stat MAX (170), high (120 >= 119), normal (50 < 119) through ItemTooltip.Fill, RemakeOptionText and RemakeHighRollText
        var tip = new ItemTooltip(model, 0);
        var maxHp = MakeRank4Pet(4, 0, 170);
        tip.Fill(maxHp);
        string maxHpText = FormatStat(4, 170);
        Assert.That((string)tip.Data["itemStatus"], Does.Contain(RowBest(MaxWrap(maxHpText))), "rank-4 pet MAX hp row");
        Assert.That(tip.RemakeOptionText(maxHp, 2, true, out int remakeCount), Does.Contain(RowBest(
            Ms2.Quest.ClientFormat.Format(t.Common("s_itemremake_option_with_range"), MaxWrap(maxHpText), 17, 170))));
        Assert.That(remakeCount, Is.EqualTo(1));
        tip.RemakeHighRollText(maxHp, out bool bestMaxHp);
        Assert.That(bestMaxHp, Is.True);

        var highHp = MakeRank4Pet(4, 0, 120);
        tip.Fill(highHp);
        string highHpText = FormatStat(4, 120);
        Assert.That((string)tip.Data["itemStatus"], Does.Contain(RowBest(highHpText)), "rank-4 pet high-roll hp row");
        Assert.That((string)tip.Data["itemStatus"], Does.Not.Contain(MaxWrap(highHpText)));
        Assert.That(tip.RemakeOptionText(highHp, 2, true, out _), Does.Contain(RowBest(
            Ms2.Quest.ClientFormat.Format(t.Common("s_itemremake_option_with_range"), highHpText, 17, 170))));
        tip.RemakeHighRollText(highHp, out bool bestHighHp);
        Assert.That(bestHighHp, Is.True, "RemakeHighRollText must pass item.Rarity to IsHighRoll for stat");

        var normHp = MakeRank4Pet(4, 0, 50);
        tip.Fill(normHp);
        string normHpText = FormatStat(4, 50);
        Assert.That((string)tip.Data["itemStatus"], Does.Contain(RowPlain(normHpText)), "rank-4 pet normal hp row");
        Assert.That((string)tip.Data["itemStatus"], Does.Not.Contain(RowBest(normHpText)));
        tip.RemakeHighRollText(normHp, out bool bestNormHp);
        Assert.That(bestNormHp, Is.False);

        // Special option on rank 4 (0x3a2c943): pick one with distinct First < High < Last
        var spEntry = randomEntries[0x3a2c943].First(x => x.Stat == -1 && variations.TryGetValue(x.StatId, out var vv) && vv.High > vv.First && vv.Last > vv.High);
        var spVar = variations[spEntry.StatId];
        Assert.That(o.RandomOptionRange(slime, 4, -1, spEntry.Special), Is.EqualTo((spVar.First, spVar.Last)));

        var maxSp = MakeRank4Pet(-1, spEntry.Special, spVar.Last);
        tip.Fill(maxSp);
        Assert.That((string)tip.Data["itemStatus"], Does.Contain(RowBest(MaxWrap(FormatSpecial(spEntry.Special, spVar.Last)))));
        tip.RemakeHighRollText(maxSp, out bool bestMaxSp);
        Assert.That(bestMaxSp, Is.True);

        var highSp = MakeRank4Pet(-1, spEntry.Special, spVar.High);
        tip.Fill(highSp);
        string highSpText = FormatSpecial(spEntry.Special, spVar.High);
        Assert.That((string)tip.Data["itemStatus"], Does.Contain(RowBest(highSpText)));
        Assert.That((string)tip.Data["itemStatus"], Does.Not.Contain(MaxWrap(highSpText)));
        tip.RemakeHighRollText(highSp, out bool bestHighSp);
        Assert.That(bestHighSp, Is.True, "RemakeHighRollText must pass item.Rarity to IsHighRoll for special");

        var normSp = MakeRank4Pet(-1, spEntry.Special, spVar.First);
        tip.Fill(normSp);
        Assert.That((string)tip.Data["itemStatus"], Does.Contain(RowPlain(FormatSpecial(spEntry.Special, spVar.First))));
        tip.RemakeHighRollText(normSp, out bool bestNormSp);
        Assert.That(bestNormSp, Is.False);

        // Whole-list sweep over every KMS pet item across ranks 2..6
        int pets = 0, rangeChecks = 0, highChecks = 0;
        foreach (var d in t.Pets.Ids.Select(t.Pets.Find).Select(p => t.Items.Get((int)p.GetItemId())).Where(x => x is { IsPetItem: true }))
        {
            pets++;
            for (int rank = 2; rank <= 6; rank++)
            {
                int code = ItemOptionTables.RandomCode(d, rank);
                if (code == 0 || !randomEntries.TryGetValue(code, out var entries))
                {
                    Assert.That(o.RandomOptionRange(d, rank, 4, 0), Is.EqualTo((0, 0)), $"pet {d.Id} rank {rank} has no random table");
                    continue;
                }
                bool checkedHigh = false;
                var seen = new HashSet<(int, int)>();
                foreach (var (st, sp, sid) in entries)
                {
                    if (!seen.Add((st, sp))) continue;
                    var expectedRange = variations.TryGetValue(sid, out var vv) ? (vv.First, vv.Last) : (0, 0);
                    Assert.That(o.RandomOptionRange(d, rank, st, sp), Is.EqualTo(expectedRange), $"pet {d.Id} rank {rank} stat {st} special {sp}");
                    rangeChecks++;
                    if (!checkedHigh && vv.High > 0 && vv.Last > vv.First)
                    {
                        var it = Item.Create(t.Items, d.Id, rank);
                        it.Record = new EquipItem { Id = d.Id, Uid = 1, PetLevel = 2 };
                        if (st != -1) it.Record.Options.Stat[2][st] = vv.High;
                        else it.Record.Options.Special[2][sp] = vv.High;
                        tip.RemakeHighRollText(it, out bool best);
                        bool expectBest = (ushort)d.LevelLimit >= 50 && (vv.First == vv.Last || vv.High > vv.First);
                        Assert.That(best, Is.EqualTo(expectBest), $"pet {d.Id} lv {d.LevelLimit} rank {rank} stat {st} special {sp} high {vv.High}");
                        highChecks++;
                        checkedHigh = true;
                    }
                }
            }
        }
        TestContext.Out.WriteLine($"KMS pets swept: {pets}, range checks: {rangeChecks}, high-roll checks: {highChecks}");
        Assert.That(pets, Is.GreaterThan(100));
        Assert.That(rangeChecks, Is.GreaterThan(1000));
        Assert.That(highChecks, Is.GreaterThan(100));
    }

    /// <summary>Whole-list regression check across every non-pet item in both data sets: CItemData::FUN_14053eff0(rank)
    /// (RandomCode(d, rank)) equals d.RandomId for every non-pet item at every rank 1..6, and PickCount, RandomOptionRange and
    /// IsHighRoll resolve through the item's own RandomId identically to the non-rank path.</summary>
    [Test, GameData]
    public void EveryNonPetItemResolvesRandomOptionsIdenticallyToRandomId()
    {
        Packs();
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var t = model.Tables;
        var o = t.ItemOptions;
        bool kms = packs.Exists("Xml", "table/itemoptionrandom.xml");

        // Gather every item id in this data set (KMS: itemdata/<NNN>.xml; GMS2: per-item files).
        var allIds = new List<int>();
        var perItem = ItemDataTable.PerItemIndex(packs.List("Xml"));
        if (perItem.Count > 0)
        {
            allIds.AddRange(perItem.Keys);
        }
        else
        {
            foreach (var entry in packs.List("Xml").Where(n => n.StartsWith("itemdata/", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                         .OrderBy(n => n, StringComparer.Ordinal))
            {
                var root = GameStrings.Parse(packs.Read("Xml", entry))?.Root;
                if (root == null) continue;
                foreach (var e in root.Elements("item"))
                    if (int.TryParse((string)e.Attribute("id"), out int id)) allIds.Add(id);
            }
        }

        var kmsRandoms = new Dictionary<int, (int Pick, bool RarePickOne, List<(int Stat, int Special, int StatId)> Values)>();
        var kmsVariations = new Dictionary<int, (int High, int First, int Last)>();
        var gms2Picks = new Dictionary<(int Code, int Grade), int>();
        if (kms)
        {
            foreach (var e in GameStrings.Parse(packs.Read("Xml", "table/itemoptionvariation.xml")).Root.Elements("option"))
            {
                int id = ItemData.Atoi((string)e.Attribute("id") ?? "0");
                if (kmsVariations.ContainsKey(id)) continue;
                var vals = e.Elements("v").Select(v => ItemData.Atoi((string)v.Attribute("stat") ?? "0")).ToList();
                kmsVariations[id] = (ItemData.Atoi((string)e.Attribute("highStat") ?? "0"), vals.Count > 0 ? vals[0] : 0, vals.Count > 0 ? vals[^1] : 0);
            }
            foreach (var e in GameStrings.Parse(packs.Read("Xml", "table/itemoptionrandom.xml")).Root.Elements("option"))
            {
                string feature = (string)e.Attribute("feature") ?? "";
                if (feature.Length != 0 && !LobbyFeatures.IsEnabledByName(packs, feature)) continue;
                int code = ItemData.Atoi((string)e.Attribute("code") ?? "0");
                if (code == 0 || kmsRandoms.ContainsKey(code)) continue;
                var values = new List<(int, int, int)>();
                foreach (var v in e.Elements("v"))
                {
                    string vf = (string)v.Attribute("feature") ?? "";
                    if (vf.Length != 0 && !LobbyFeatures.IsEnabledByName(packs, vf)) continue;
                    string name = (string)v.Attribute("name") ?? "";
                    if (name.Length == 0) continue;
                    int sid = ItemData.Atoi((string)v.Attribute("statID") ?? "0");
                    int st = o.FindStatByName(name);
                    if (st != -1) { values.Add((st, 0, sid)); continue; }
                    int sp = o.FindSpecialByName(name);
                    if (sp != 0) values.Add((-1, sp, sid));
                }
                kmsRandoms[code] = (ItemData.Atoi((string)e.Attribute("pickCount") ?? "0"), ItemData.Atoi((string)e.Attribute("isRarePickOne") ?? "0") != 0, values);
            }
        }
        else
        {
            foreach (var name in packs.List("Xml").Where(n => n.StartsWith("itemoption/option/random/", StringComparison.Ordinal) && n.EndsWith(".xml", StringComparison.Ordinal))
                         .OrderBy(n => n, StringComparer.Ordinal))
            {
                foreach (var e in GameStrings.Parse(packs.Read("Xml", name)).Root.Elements("option"))
                {
                    string feature = (string)e.Attribute("feature") ?? "";
                    if (feature.Length != 0 && !LobbyFeatures.IsEnabledByName(packs, feature)) continue;
                    int code = ItemData.Atoi((string)e.Attribute("code") ?? "0");
                    if (code == 0) continue;
                    int grade = ItemData.Atoi((string)e.Attribute("grade") ?? "0");
                    var parts = ((string)e.Attribute("optionNumPick") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    gms2Picks.TryAdd((code, grade), parts.Length == 0 ? 0 : ItemData.Atoi(parts[^1]));
                }
            }
        }

        int nonPet = 0, withRandom = 0, withoutRandom = 0, highChecked = 0;
        var tip = new ItemTooltip(model, 0);
        foreach (int id in allIds)
        {
            var d = t.Items.Get(id);
            if (d == null || d.IsPetItem) continue;
            nonPet++;
            for (int rank = 1; rank <= 6; rank++)
                Assert.That(ItemOptionTables.RandomCode(d, rank), Is.EqualTo(d.RandomId), $"non-pet {d.Id} rank {rank}");

            if (kms)
            {
                (int Pick, bool RarePickOne, List<(int Stat, int Special, int StatId)> Values) row = default;
                bool hasRow = d.RandomId != 0 && kmsRandoms.TryGetValue(d.RandomId, out row);
                if (hasRow) withRandom++; else withoutRandom++;
                for (int rank = 1; rank <= 6; rank++)
                {
                    int? expectedPick = !hasRow ? null
                        : row.RarePickOne && rank == 2 ? 1
                        : row.RarePickOne && rank == 1 ? 0
                        : row.Pick;
                    Assert.That(o.PickCount(d, rank), Is.EqualTo(expectedPick), $"KMS non-pet {d.Id} rank {rank}");
                }
                if (!hasRow)
                {
                    Assert.That(o.RandomOptionRange(d, 4, 4, 0), Is.EqualTo((0, 0)));
                    continue;
                }
                bool checkedHigh = false;
                var seen = new HashSet<(int, int)>();
                foreach (var (st, sp, sid) in row.Values)
                {
                    if (!seen.Add((st, sp))) continue;
                    var expectedRange = kmsVariations.TryGetValue(sid, out var vv) ? (vv.First, vv.Last) : (0, 0);
                    Assert.That(o.RandomOptionRange(d, 1, st, sp), Is.EqualTo(expectedRange), $"KMS non-pet {d.Id} rank 1");
                    Assert.That(o.RandomOptionRange(d, 4, st, sp), Is.EqualTo(expectedRange), $"KMS non-pet {d.Id} rank 4");
                    if (!checkedHigh && vv.High > 0)
                    {
                        bool oldHigh = o.IsHighRoll(d, st, sp, vv.High);
                        var it = Item.Create(t.Items, d.Id, 4);
                        it.Record = new EquipItem { Id = d.Id, Uid = 1 };
                        if (st != -1) it.Record.Options.Stat[2][st] = vv.High;
                        else it.Record.Options.Special[2][sp] = vv.High;
                        tip.RemakeHighRollText(it, out bool rankBest);
                        Assert.That(rankBest, Is.EqualTo(oldHigh), $"KMS non-pet {d.Id} high-roll agreement");
                        highChecked++;
                        checkedHigh = true;
                    }
                }
            }
            else
            {
                bool hasAny = false;
                for (int rank = 1; rank <= 6; rank++)
                {
                    int? expectedPick = d.RandomId != 0 && gms2Picks.TryGetValue((d.RandomId, rank), out int n) ? n : null;
                    if (expectedPick != null) hasAny = true;
                    Assert.That(o.PickCount(d, rank), Is.EqualTo(expectedPick), $"GMS2 non-pet {d.Id} rank {rank}");
                }
                if (hasAny) withRandom++; else withoutRandom++;
                if (d.RandomId == 0)
                {
                    Assert.That(o.RandomOptionRange(d, 4, 4, 0), Is.EqualTo((0, 0)));
                    Assert.That(o.IsHighRoll(d, 4, 0, 100), Is.False);
                }
            }
        }
        TestContext.Out.WriteLine($"non-pet items: {nonPet}, with random table: {withRandom}, without: {withoutRandom}, high-roll agreements: {highChecked}");
        Assert.That(nonPet, Is.GreaterThan(10000));
        Assert.That(withRandom, Is.GreaterThan(1000));
    }

    [Test, GameData]
    public void GameExitAndOptionCallbacksRunOnOwnAndOtherPetWindows()
    {
        // UIPetSystemDialog::vfunc_28 (@0x140e74120, uipetsystemdialog.cpp:172): FUN_1418fc760 handles OnGameExit / OnGameOption.
        int exits = 0, options = 0;
        var r = new Rig(before: x =>
        {
            x.C.GameExit = () => exits++;
            x.C.GameOption = () => options++;
        });
        Assert.That(r.C.OnCallback("OnGameExit", Array.Empty<object>()), Is.True);
        Assert.That(r.C.OnCallback("OnGameOption", Array.Empty<object>()), Is.True);
        Assert.That((exits, options), Is.EqualTo((1, 1)));

        int otherExits = 0, otherOptions = 0;
        var other = new OtherPetSystemDialogController
        {
            GameExit = () => otherExits++,
            GameOption = () => otherOptions++,
        };
        var rOther = new Rig(other);
        Assert.That(rOther.C.OnCallback("OnGameExit", Array.Empty<object>()), Is.True);
        Assert.That(rOther.C.OnCallback("OnGameOption", Array.Empty<object>()), Is.True);
        Assert.That((otherExits, otherOptions), Is.EqualTo((1, 1)));
    }

    [Test, GameData]
    public void OpenCollectTabBeforeLoadRequestsOpenAndSelectsCollectTab()
    {
        // UIPetSystemDialog::OpenCollectTab (@0x140e74550, uipetsystemdialog.cpp:226-240):
        // without m_buttonBar stores m_180 and opens the dialog (FUN_141924680); OnLoadComplete selects petCollect.
        int opens = 0;
        var c = new PetSystemDialogController { RequestOpen = () => opens++ };
        c.OpenCollectTab(1);
        Assert.That(opens, Is.EqualTo(1));
        var r = new Rig(c, features: new[] { 0x8d, PetEvolutionPage.Feature, PetRemakeOptionPage.Feature });
        Assert.That(r.C.Collect, Is.Not.Null);
        Assert.That(r.C.GetCollectTabIndex(), Is.GreaterThan(0));
    }

    [Test, GameData]
    public void ContentShutdownHidesComposeTabAndBlocksComposeEvolutionAndRemakeSends()
    {
        // uipetsystemdialog.cpp:337 (0x37 hides compose tab), tabcontentspetcompose.cpp:757 (0x37 -> notice 0x2f7),
        // tabcontentspetevolution.cpp:901 (0x67 -> notice 0x2f7), tabcontentspetremakeoption.cpp:945/1017/1044 (0x4d -> notice 0x2f7).
        int[] allFeatures = { 0x8d, PetEvolutionPage.Feature, PetRemakeOptionPage.Feature };
        var shutdowns = new HashSet<int> { 0x37 };
        var rHidden = new Rig(features: allFeatures, before: x =>
        {
            x.C.IsContentShutdown = id => shutdowns.Contains(id);
        });
        Assert.That(rHidden.C.Compose, Is.Null, "content 0x37 shutdown omits compose tab");

        shutdowns.Clear();
        var notices = new List<string>();
        var sent = new List<Ms2.Net.Wire.IOutPacket>();
        Item maxPet = null;
        var r = new Rig(features: allFeatures, before: x =>
        {
            var remakeRow = x.Model.Tables.Pets.Ids.Select(x.Model.Tables.Pets.Find)
                .FirstOrDefault(p => p.Type == 1 && x.Model.Tables.Items.Get((int)p.GetItemId()) is { IsPetItem: true, Rank: 0 } d && d.PetId == p.Id)
                ?? x.Row;
            int itemId = (int)remakeRow.GetItemId();
            int maxLvl = (int)x.Model.Tables.PetMaxLevel;
            x.PetItem = Item.Create(x.Model.Tables.Items, itemId, 3);
            x.PetItem.Uid = PetUid;
            x.PetItem.Record = new EquipItem { Id = itemId, Uid = PetUid, PetLevel = 3, PetExp = 40, PetName = "pet", RemakeCount = 2 };
            x.PetItem.Record.Options.Special[2][0x18] = 10;
            maxPet = Item.Create(x.Model.Tables.Items, itemId, 3);
            maxPet.Uid = PetUid + 1;
            maxPet.Record = new EquipItem { Id = itemId, Uid = maxPet.Uid, PetLevel = maxLvl, PetName = "maxpet" };
            x.C.IsContentShutdown = id => shutdowns.Contains(id);
            x.C.NoticeText = notices.Add;
            x.C.Send = p => { sent.Add(p); return true; };
            x.C.FindItem = uid => uid == PetUid ? x.PetItem : uid == maxPet.Uid ? maxPet : null;
            x.C.TabItems = tab => tab == 9 ? new[] { x.PetItem, maxPet } : Array.Empty<Item>();
            x.C.GmGrade = () => 0x32;
        });
        Assert.That(r.C.Compose, Is.Not.Null);
        Assert.That(r.C.Evolution, Is.Not.Null);
        Assert.That(r.C.Remake, Is.Not.Null);

        void SelectTab(PetSystemTab page)
        {
            var bar = r.Host.Child("m_buttonBar");
            int idx = r.C.Tabs.ToList().FindIndex(t => ReferenceEquals(t, page));
            r.Host.Set(bar, "selectedIndex", idx);
            for (int i = 0; i < 5; i++) r.Host.Player.Tick();
        }

        // Compose shutdown 0x37
        SelectTab(r.C.Compose);
        r.C.Compose.OnCallback("OnSelectPetCard", new object[] { 0 });
        r.C.Compose.OnCallback("OnSelectPetIngredient", new object[] { 0 });
        shutdowns.Add(0x37);
        r.C.Compose.SendComposeRequest(true);
        Assert.That(notices, Has.Count.EqualTo(1));
        Assert.That(notices[0], Is.EqualTo(r.Model.Tables.Common(0x2f7)));
        Assert.That(sent, Is.Empty);

        // Evolution shutdown 0x67
        notices.Clear();
        SelectTab(r.C.Evolution);
        r.C.Evolution.OnCallback("OnSelectPetCard", new object[] { 0 });
        shutdowns.Add(0x67);
        r.C.Evolution.OnPetEnchant(true);
        Assert.That(notices, Has.Count.EqualTo(1));
        Assert.That(notices[0], Is.EqualTo(r.Model.Tables.Common(0x2f7)));
        Assert.That(sent, Is.Empty);

        // Remake shutdown 0x4d (normal + debug + compare)
        notices.Clear();
        SelectTab(r.C.Remake);
        r.C.Remake.OnPacket(new ChangeAttributesPacket(6) { Result = 0 }, null);
        sent.Clear(); // ignore ChangeAttributes 6 on Show
        r.C.Remake.OnSelectPetCard(0);
        shutdowns.Add(0x4d);
        r.C.Remake.OnPetRemakeOption(true);
        r.C.Remake.SendDebug();
        r.C.Remake.SendCompareEnchant("10");
        Assert.That(notices, Has.Count.EqualTo(3));
        Assert.That(sent, Is.Empty);

        // UIPetSystemDialog::vfunc_3 (@0x140e744e0, uipetsystemdialog.cpp:218) -> TabContentsPetRemakeOption::vfunc_10
        Assert.That(r.C.Remake.UidPet, Is.EqualTo(PetUid));
        r.C.OnItemRemoved(r.PetItem);
        Assert.That(r.C.Remake.UidPet, Is.EqualTo(0), "item removal resets remake selection via vfunc_3 -> vfunc_10");
    }
}
