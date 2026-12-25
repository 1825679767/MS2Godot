using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UIUGCCubePaletteDialog (uiugccubepalettedialog.cpp, UI 0x4f16) on the movie's own ActionScript: the load's controls and
/// focus (OnLoadComplete @0x140eea620, FUN_140eeca50, FUN_140eefc50), the list (RefreshCubeList @0x140eed620), the 200 ms
/// preview timer (vfunc_15 @0x140eea7c0, UpdateCubePreview @0x140eeea80), every call vfunc_28 (@0x140eeb860) takes, the
/// tooltip (vfunc_45), the destroy box (OnDestroyCubeItem @0x140eef140) and the hot keys (FUN_140eee630), on the restored
/// data (MS2_DATA) and the GMS2 data (MS2_GMS2_DATA).
/// </summary>
[DataFixture]
public class UgcCubePaletteDialogTests
{
    static IEnumerable<TestCaseData> Sets()
    {
        yield return DataSets.Name != "gms2" ? new TestCaseData("restore").SetName("Restore") : new TestCaseData("gms2").SetName("Gms2");
    }

    static readonly PerDataSet<(PackSet, MovieSource, GameTables)> dataBySet = new();

    static (PackSet, MovieSource, GameTables) Data()
    {
        if (dataBySet.Value.Item1 == null)
        {
            var p = TestData.Packs(DataSets.Dir());
            dataBySet.Value = (p, TestData.Movies(p), GameTables.Shared(p, "en"));
        }
        return dataBySet.Value;
    }

    sealed class Rig
    {
        public UgcCubePaletteDialogController C;
        public UiHost Host;
        public Ms2.Avm2.Flash.Player P;
        public List<IOutPacket> Sent = new();
        public List<MessageBoxData> Boxes = new();
        public List<int> Notices = new();
        public long Now = 1000;
        public int Help;
        public CubeCraftState Craft;
        public CubePaletteContext Ctx;
    }

    static Rig Open(bool indoor = true, MemoryFolder folder = null)
    {
        var (packs, src, tables) = Data();
        var r = new Rig();
        r.Craft = new CubeCraftState();
        r.Craft.NewPc();
        r.Craft.ModelAttached();
        r.Craft.Set(1, 0, new CubeItemInfo(), dead: false);
        r.Ctx = new CubePaletteContext
        {
            Tables = tables, HasPc = () => true, InOwnersHouse = () => false, PcVip = () => 0,
            Field = () => new FieldData { Id = 1, IndoorMask = indoor ? 2 : 1 },
            PlacedById = _ => 0, PlacedByIdAndOwner = (_, _) => 0, PlacedByUid = _ => 0,
        };
        var holder = new CubeHolder(r.Ctx);
        var c = r.C = new UgcCubePaletteDialogController
        {
            Ctx = r.Ctx, Holder = holder, Craft = r.Craft, NowMs = () => r.Now, Send = r.Sent.Add, ShowBox = r.Boxes.Add,
            Notice = r.Notices.Add, ToggleConstructHelp = () => r.Help++,
        };
        holder.SelectRow = c.SelectRow;
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 60_000_000);
        p.StageW = 1280; p.StageH = 720;
        r.P = p;
        r.Host = new UiHost(p, c, model) { Folder = folder };
        Assert.That(r.Host.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors) + " missing: " + string.Join(",", rt.Missing));
        p.Tick();
        Assert.That(rt.Errors, Is.Empty);
        return r;
    }

    static double Num(UiHost h, object o, string m) => Rt.ToNumber(h.Get(o, m));

    [Test]
    [GameData]
    public void EscClosesTheShopThenLeavesTheBuildModeAndNeverClosesThePalette()
    {
        var r = Open();
        bool shop = true;
        int shopCloses = 0, offs = 0;
        r.C.ShopOpen = () => shop;
        r.C.CloseShop = () => { shopCloses++; shop = false; };
        r.C.CraftModeOff = () => offs++;

        // ExitCraftMode: one step a press, the npc shop first
        Assert.That(r.C.EscapeKey(), Is.True, "the palette takes Esc in cube mode 1");
        Assert.That((shopCloses, offs), Is.EqualTo((1, 0)), "the first press closes the shop only");
        Assert.That(r.C.EscapeKey(), Is.True);
        Assert.That((shopCloses, offs), Is.EqualTo((1, 1)), "the second press asks to leave the build mode");
        Assert.That(r.C.IsClosed, Is.False, "the palette's Esc is not UIDialog's close");

        // craft mode 2 (a held lift): only the place keys are read, Esc goes on to the rest of the walk
        r.Craft.Set(1, 2, new CubeItemInfo(), dead: false);
        r.C.Building = () => r.Craft.Current is { HoldsLift: true };
        Assert.That(r.C.EscapeKey(), Is.False, "craft mode 2 leaves Esc to the others");
        // out of the cube mode: nothing
        r.C.Building = () => false;
        r.Craft.Set(0, 0, new CubeItemInfo(), dead: false);
        Assert.That(r.C.EscapeKey(), Is.False, "no cube mode, no Esc");
        Assert.That((shopCloses, offs), Is.EqualTo((1, 1)));
    }

    [Test]
    [GameData]
    public void EnterInTheSearchBoxFiltersTheListAndEnterOutsideFocusesTheBox()
    {
        // vfunc_13's Enter (uiugccubepalettedialog.cpp:892-923), GitHub issue #171
        var r = Open();
        var h = r.Host;
        var edit = h.Child("m_cubeSearch");
        Assert.That(edit, Is.Not.Null);
        Assert.That(h.Model.TopLayer, Is.EqualTo(h.Id), "the open makes the palette the top-most dialog");

        // the box without the focus: the dialog gives the focus to the box and takes the key
        h.Set(edit, "focused", 0);
        Assert.That(r.C.EnterKey(), Is.True, "the palette takes Enter in cube mode 1");
        Assert.That(Rt.ToNumber(h.Get(edit, "focused")), Is.EqualTo(1), "Enter outside the box focuses the box (SetFocused(1))");
        Assert.That(Rt.ToNumber(h.Get(h.Entity, "focused")), Is.EqualTo(0), "and the dialog lets the focus go (SetFocused(0))");
        Assert.That(r.C.Filter.Text ?? "", Is.Empty, "no search before the text is entered");

        // the box with the focus: its text becomes the list's search text
        h.Set(edit, "text", "1");
        Assert.That(r.C.EnterKey(), Is.True);
        Assert.That(r.C.Filter.Text, Is.EqualTo("1"), "Enter in the box runs SetSearchText with the box's text");
        Assert.That(Rt.ToNumber(h.Get(edit, "focused")), Is.EqualTo(0), "the box lets the focus go (SetFocused(0), :917)");
        Assert.That(r.P.Focus, Is.Null, "losing the focus clears the stage focus (asuicomponent.cpp:123-128), so the build keys read again");

        // another dialog on top (FUN_1422d4e20 of m_20 false): Enter goes on
        h.Model.TopLayer = h.Id + "-other";
        h.Set(edit, "text", "2");
        Assert.That(r.C.EnterKey(), Is.False, "not the top-most dialog: not taken");
        Assert.That(r.C.Filter.Text, Is.EqualTo("1"));
        h.Model.TopLayer = h.Id;

        // a held lift (craft mode 2) reads only the place keys; out of the cube mode nothing
        r.Craft.Set(1, 2, new CubeItemInfo(), dead: false);
        r.C.Building = () => r.Craft.Current is { HoldsLift: true };
        Assert.That(r.C.EnterKey(), Is.False, "craft mode 2 leaves Enter to the others");
        r.C.Building = () => false;
        r.Craft.Set(0, 0, new CubeItemInfo(), dead: false);
        Assert.That(r.C.EnterKey(), Is.False, "no cube mode, no Enter");
        Assert.That(r.C.Filter.Text, Is.EqualTo("1"));
    }

    /// <summary>vfunc_13's Backspace (:926-948): in the focused search box its text is the search at once, without Enter or the
    /// movie's button; the key under the same gates as Enter does nothing.</summary>
    [Test]
    [GameData]
    public void BackspaceInTheSearchBoxSearchesForWhatIsLeft()
    {
        var r = Open();
        var h = r.Host;
        var edit = h.Child("m_cubeSearch");
        var live = new List<UiController> { r.C };
        h.Set(edit, "focused", 1);
        h.Set(edit, "text", "12");
        Assert.That(r.C.EnterKey(live, shown: true, chatTyping: false), Is.True);
        Assert.That(r.C.Filter.Text, Is.EqualTo("12"));

        h.Set(edit, "focused", 1);
        r.C.BackspaceKey(live, shown: true, chatTyping: false);
        h.Set(edit, "text", "1");            // the movie's own part of the key
        r.C.Tick();
        Assert.That(r.C.Filter.Text, Is.EqualTo("1"));
        h.Set(edit, "text", "");
        r.C.Tick();
        Assert.That(r.C.Filter.Text, Is.EqualTo("1"), "one key, one search");
        r.C.BackspaceKey(live, shown: true, chatTyping: false);
        r.C.Tick();
        Assert.That(r.C.Filter.Text ?? "", Is.Empty, "the last letter gone shows the whole list");

        // the same text does not fill the list again, which would take the added row away
        var rows = h.Get(h.Child("m_cubeList"), "dataProvider");
        h.Invoke(rows, "push", h.Obj());
        int listed = (int)Rt.ToNumber(h.Get(rows, "length"));
        r.C.BackspaceKey(live, shown: true, chatTyping: false);
        r.C.Tick();
        Assert.That((int)Rt.ToNumber(h.Get(rows, "length")), Is.EqualTo(listed), "nothing left to take away: no new list");

        h.Set(edit, "text", "3");
        r.C.BackspaceKey(live, shown: false, chatTyping: false);
        r.C.BackspaceKey(live, shown: true, chatTyping: true);
        h.Set(edit, "focused", 0);
        r.C.BackspaceKey(live, shown: true, chatTyping: false);
        r.C.Tick();
        Assert.That(r.C.Filter.Text ?? "", Is.Empty, "hidden, a chat input typing, or the box without the focus");
    }

    sealed class MemoryFolder : ICharacterFolder
    {
        public readonly Dictionary<string, string> Files = new();
        public string Read(string file) => Files.TryGetValue(file, out var t) ? t : null;
        public void Write(string file, string text) => Files[file] = text;
    }

    /// <summary>vfunc_53 / vfunc_54 (:754-784): the recent tab's cubes are in the dialog's file, in their order; a file of an
    /// older version (the place only) leaves the tab as it is.</summary>
    [Test]
    [GameData]
    public void TheRecentTabIsKeptOverTheNextStart()
    {
        var folder = new MemoryFolder();
        var r = Open(folder: folder);
        r.C.Tick();   // fills the list
        var ids = r.C.Holder.Cubes.Select(x => x.ItemId).Distinct().Take(3).ToList();
        Assert.That(ids, Has.Count.EqualTo(3));
        r.C.Holder.Palette.LoadRecent(ids);
        r.C.Close();
        string name = folder.Files.Keys.Single();
        var root = System.Xml.Linq.XDocument.Parse(folder.Files[name]).Root!;
        Assert.That(root.Elements("sort").Select(e => (int)e.Attribute("id")), Is.EqualTo(ids));

        var next = Open(folder: folder);
        Assert.That(next.C.Holder.Palette.BoxItems(CubePalette.RecentBox), Is.EqualTo(ids));

        foreach (var e in root.Elements("sort").ToList()) e.Remove();
        folder.Files[name] = root.ToString();
        var old = Open(folder: folder);
        Assert.That(old.C.Holder.Palette.BoxItems(CubePalette.RecentBox), Is.Empty);
    }

    /// <summary>The recent box lives in the session (FUN_140df1e00 returns when it is there): a load keeps the cubes used since and puts the
    /// saved ones behind them.</summary>
    [Test]
    public void ALoadKeepsTheRecentBox()
    {
        var boxes = new CubeBoxes();
        boxes.AddHead(CubePalette.RecentBox, 10);
        boxes.AddHead(CubePalette.RecentBox, 11);
        boxes.LoadRecent(new[] { 10, 12 });
        Assert.That(boxes.Items(CubePalette.RecentBox), Is.EqualTo(new[] { 11, 10, 12 }));
    }

    /// <summary>Another character starts with an empty recent box: its file never gets the cubes of the one before.</summary>
    [Test]
    public void TheRecentBoxIsOfOneCharacter()
    {
        var boxes = new CubeBoxes();
        boxes.RecentOf(1);
        boxes.LoadRecent(new[] { 11, 10, 12 });
        boxes.RecentOf(1);
        Assert.That(boxes.Items(CubePalette.RecentBox), Has.Count.EqualTo(3), "the same character opens the palette again");
        boxes.RecentOf(2);
        Assert.That(boxes.Items(CubePalette.RecentBox), Is.Empty);
        boxes.LoadRecent(new[] { 20 });
        Assert.That(boxes.Items(CubePalette.RecentBox), Is.EqualTo(new[] { 20 }));
    }

    /// <summary>RequestCube's row test (:2467-2469): a list without the row asks for nothing and the cube stays in the hand.</summary>
    [Test]
    [GameData]
    public void ARowThatIsNotThereLeavesTheCubeInTheHand()
    {
        var r = Open();
        for (int i = 0; i < 3; i++) { r.Now += 300; r.C.Tick(); }
        r.Sent.Clear();
        r.C.RequestCubeByIndex(1_000_000);
        Assert.That(r.Sent, Is.Empty);
    }

    sealed class OtherDialog : UiController
    {
        public override string Movie => "uilearningquestdialog";
        protected override string EntityMethod => "setData";
    }

    /// <summary>
    /// The HUD's Enter (GitHub issue #171): the palette reads it only as the tail of layer 4 over every live dialog (GetTopEntity,
    /// a world map or party search opened over it keeps its Enter, whatever UI model it uses), only while shown (a talk hides the
    /// dialog layer) and only while no chat input has the focus (the whisper key focuses it without raising its window).
    /// </summary>
    [Test]
    [GameData]
    public void EnterIsLeftToADialogAboveAFocusedChatInputAndUnderATalk()
    {
        var r = Open();
        var h = r.Host;
        var edit = h.Child("m_cubeSearch");
        h.Set(edit, "focused", 0);
        var other = new OtherDialog();
        var live = new List<UiController> { r.C, other };
        Assert.That(DialogGates.IsTop(live, r.C), Is.True, "the open put the palette at its layer's tail");

        Assert.That(r.C.EnterKey(live, shown: true, chatTyping: true), Is.False, "a focused chat input keeps Enter");
        Assert.That(r.C.EnterKey(live, shown: false, chatTyping: false), Is.False, "a palette hidden under a talk reads no Enter");
        other.AddToLayer();          // a dialog of another UI model opened over the palette (its model's top layer unchanged)
        Assert.That(h.Model.TopLayer, Is.EqualTo(h.Id));
        Assert.That(r.C.EnterKey(live, shown: true, chatTyping: false), Is.False, "the dialog above keeps its Enter");
        Assert.That(Rt.ToNumber(h.Get(edit, "focused")), Is.EqualTo(0), "the box did not take the focus");
        Assert.That(r.C.EnterKeyLeftBy(live, true, false), Is.EqualTo("not the top of its layer"));

        r.C.BringToFront();          // a click on the palette (OnTopMostLayer) makes it the tail again
        Assert.That(r.C.EnterKey(live, shown: true, chatTyping: false), Is.True, "shown, on top, no chat input: taken");
        Assert.That(Rt.ToNumber(h.Get(edit, "focused")), Is.EqualTo(1));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheLoadFillsTheControlsAndTheFirstTickListsSelectsAndAsksForTheFirstCube(string set)
    {
        var r = Open();
        var h = r.Host;
        var types = h.Child("m_cubeTypeList");
        Assert.That(Num(h, h.Get(types, "dataProvider"), "length"), Is.GreaterThan(0), "the cube type menus");
        Assert.That(h.Get(h.Child("m_buyCube"), "visible"), Is.EqualTo(false), "the buy button stays hidden");
        Assert.That(r.C.FocusActive, Is.True, "state 1 focuses row 0");
        Assert.That(r.Sent, Is.Empty);

        r.C.Tick();
        var cubes = r.C.Holder.Cubes;
        Assert.That(cubes, Is.Not.Empty, "the table's install items for an indoor field");
        Assert.That(Num(h, h.Get(h.Child("m_cubeList"), "dataProvider"), "length"), Is.EqualTo(cubes.Count(x => x.Data != null && x.Housing != null)));
        Assert.That(Num(h, h.Child("m_cubeList"), "selectedIndex"), Is.EqualTo(0));
        // the craft holds an empty item in craft mode 0: the first row is asked for with RequestCube 1 only; the list's
        // validateNow dispatches its change event (OnItemChange 0), which asks for the same row again (the craft's
        // m_bPending only gates the buy, FUN_140ef2fb0, so the client asks twice too)
        Assert.That(r.Sent, Is.Not.Empty);
        Assert.That(r.Sent, Is.All.TypeOf<CubeCraftItemRequest>());
        Assert.That(r.Sent.Select(x => ((CubeCraftItemRequest)x).Item.ItemId), Is.All.EqualTo(cubes[0].ItemId));
        Assert.That((r.C.FocusActive, r.C.TimerArmed), Is.EqualTo((false, true)));

        // the preview waits 200 ms after the change
        r.Now += UgcCubePaletteDialogController.PreviewDelayMs - 1;
        r.C.Tick();
        Assert.That(r.C.TimerArmed, Is.True);
        r.Now += 1;
        r.C.Tick();
        Assert.That(r.C.TimerArmed, Is.False);
        r.P.Tick();
        var preview = h.Child("m_cubePreview");
        Assert.That(h.Get(h.Child("m_itemName", preview), "text"), Is.EqualTo(cubes[0].Name));
        Assert.That(h.Get(h.Child("m_cubeDestroy", preview), "visible"), Is.EqualTo(false), "a table cube has no look to destroy");

        // a cube look's file came (CUgcDownloadCube::ProcessResult): the preview is shown again, nothing is asked for
        int asked = r.Sent.Count;
        r.C.OnCubeLookDownloaded();
        Assert.That((r.C.FocusActive, r.C.TimerArmed, r.Sent.Count), Is.EqualTo((false, true, asked)));
        r.Now += UgcCubePaletteDialogController.PreviewDelayMs;
        r.C.Tick();
        Assert.That(r.C.TimerArmed, Is.False);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void EveryCallTheClientTakesIsAnsweredAndTheBuyIsNot(string set)
    {
        var r = Open();
        var c = r.C;
        c.Tick();
        Assume.That(c.Holder.Cubes.Count, Is.GreaterThanOrEqualTo(3));
        r.Sent.Clear();

        Assert.That(c.OnCallback("OnItemChange", new object[] { 2.0 }), Is.True);
        Assert.That(r.Sent.OfType<CubeCraftItemRequest>().Single().Item.ItemId, Is.EqualTo(c.Holder.Cubes[2].ItemId), "row 3 is asked for");
        Assert.That(c.TimerArmed, Is.True);

        Assert.That(c.OnCallback("OnSortCategoryChange", new object[] { 2.0 }), Is.True);
        Assert.That((c.Filter.SortType, c.FocusActive), Is.EqualTo((2, true)));
        Assert.That(c.OnCallback("OnUseableCube", new object[] { true }), Is.True);
        Assert.That(c.Filter.UsableOnly, Is.True);
        Assert.That(c.OnCallback("OnOwnershipCube", new object[] { true }), Is.True);
        Assert.That(c.Filter.OwnedOnly, Is.True);
        c.Tick();
        Assert.That(c.Holder.Cubes, Is.Empty, "owned only with an empty stock lists nothing");
        Assert.That(c.OnCallback("OnOwnershipCube", new object[] { false }), Is.True);
        Assert.That(c.OnCallback("OnUseableCube", new object[] { false }), Is.True);

        Assert.That(c.OnCallback("OnSearchCubeItem", new object[] { "\"no cube is called this\"" }), Is.True);
        c.Tick();
        Assert.That(c.Holder.Cubes, Is.Empty);
        Assert.That(c.OnCallback("OnSearchCubeItem", new object[] { "" }), Is.True);
        c.Tick();
        Assert.That(c.Holder.Cubes, Is.Not.Empty);

        Assert.That(c.OnCallback("OnCubeTypeChange", new object[] { 1.0, 101.0 }), Is.True);
        Assert.That((c.Filter.Category, c.Filter.Box, c.Filter.IsBox, c.Filter.Tag), Is.EqualTo((1, 101, true, 0)), "a box clears the tag");
        Assert.That(r.Host.Get(r.Host.Child("m_sortCategory"), "enabled"), Is.EqualTo(false));
        Assert.That(c.OnCallback("OnCubeTypeChange", new object[] { 1.0, 100.0 }), Is.True);
        Assert.That(r.Host.Get(r.Host.Child("m_sortCategory"), "enabled"), Is.EqualTo(true));
        Assert.That(c.OnCallback("OnMainCategoryChange", new object[] { 0.0 }), Is.True);
        Assert.That(c.OnCallback("OnSubCategoryChange", new object[] { 0.0 }), Is.True);
        Assert.That(c.Filter.Tag, Is.EqualTo(0));

        Assert.That(c.OnCallback("OnDestroyCubeItem", System.Array.Empty<object>()), Is.True);
        Assert.That(r.Boxes, Is.Empty, "no selected stack: no box");
        Assert.That(c.OnCallback("OnClickPreview", new object[] { 0.0 }), Is.True);
        Assert.That(c.OnCallback("OnDoubleClickCube", new object[] { 0.0 }), Is.True);
        Assert.That(c.OnCallback("OnBuyCubeItem", new object[] { 0.0 }), Is.False, "no case of vfunc_28 takes the buy");

        c.Tick();
        var tip = c.GetUserData("getTooltipFromItemID", new object[] { 0.0 });
        Assert.That(tip, Is.Not.Null, "the first row's tooltip");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ABuyBoxForAMaidTheStorageOrStockHoldsAsksTheConfirmText(string set)
    {
        // GetBuyCubeConfirmMessage (uiugccubepalettedialog.cpp:2545-2553): HasMaidId and (storage count or stock amount > 0)
        var r = Open();
        var c = r.C;
        c.Tick();
        var t = r.Ctx.Tables;
        var maidRow = t.Housing.Rows.FirstOrDefault(x => t.Items.Get(x.ItemId)?.HasMaidId == true);
        Assume.That(maidRow, Is.Not.Null, "the housing table lists a maid cube");
        var maid = new UgcCube(r.Ctx, maidRow.ItemId);
        string key = maid.SalePrice < maid.OriginPrice ? "s_home_buycube_sale_and_install" : "s_home_buycube_and_install";
        Assume.That(t.Common(key + "_confirm"), Is.Not.Null.And.Not.Empty, "the data has the confirm text");
        string pay = NumberText.Group(maid.SalePrice.ToString(System.Globalization.CultureInfo.InvariantCulture));
        string origin = NumberText.Group(maid.OriginPrice.ToString(System.Globalization.CultureInfo.InvariantCulture));
        string Expect(string suffix) => maid.SalePrice < maid.OriginPrice
            ? Quest.ClientFormat.Format(t.Common(key + suffix), origin, pay) : Quest.ClientFormat.Format(t.Common(key + suffix), pay);
        Assert.That(c.BuyCubeConfirmText(maid), Is.EqualTo(Expect("")), "nothing held: the plain text");
        r.Ctx.Stock.Apply(new FurnishingStorage(3, 1, maid.ItemId, 0x77, 1, 0, new EquipItem { Id = maid.ItemId, Uid = 0x77, Rarity = 1, Amount = 1 }, 0));
        Assert.That(c.BuyCubeConfirmText(maid), Is.EqualTo(Expect("_confirm")), "a held maid asks the confirm text");
        r.Ctx.Stock.Apply(new FurnishingStorage(4, 1, maid.ItemId, 0x77, 1, 0, null, 0));
        Assert.That(c.BuyCubeConfirmText(maid), Is.EqualTo(Expect("")), "released: the plain text again");
        r.Ctx.Stock.Apply(new FurnishingInventory(1, maid.ItemId, 0x78, 1, false, null, 1));
        Assert.That(c.BuyCubeConfirmText(maid), Is.EqualTo(Expect("_confirm")), "the cube stock counts too (FUN_140dfcb00)");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheDestroyBoxSendsTheSelectedStacksUidOnItsFirstButton(string set)
    {
        var r = Open();
        var c = r.C;
        c.Tick();
        int id = c.Holder.Cubes[0].ItemId;
        r.Ctx.Stock.Apply(new FurnishingStorage(3, 1, id, 0x55, 1, 0, new EquipItem { Id = id, Uid = 0x55, Rarity = 1, Amount = 2 }, 0));
        c.Refresh(7);
        c.Tick();
        Assert.That(c.Holder.FindByInstanceId(0x55), Is.Not.Null, "the stored stack is listed");
        c.Holder.SelectByInstanceId(0x55);
        r.Sent.Clear();
        c.OnDestroyCubeItem();
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That((r.Boxes[0].ItemUid, r.Boxes[0].EnterAllowed), Is.EqualTo((0x55L, false)));
        Assert.That(r.Boxes[0].Callback(1, r.Boxes[0]), Is.True);
        Assert.That(r.Sent, Is.Empty, "the second button sends nothing");
        Assert.That(r.Boxes[0].Callback(0, r.Boxes[0]), Is.True);
        Assert.That(r.Sent.Single(), Is.EqualTo(new FurnishingDestroyRequest(0x55)));
    }

    /// <summary>The box names one stack: a selection that changes under it, or a list that loses the stack, never destroys another.
    /// (The client reads the selection again at the answer, FUN_140eec330; ours deliberately does not.)</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheDestroyBoxDestroysTheStackItNamedAndNoOther(string set)
    {
        var r = Open();
        var c = r.C;
        c.Tick();
        var ids = c.Holder.Cubes.Select(x => x.ItemId).Distinct().Take(2).ToArray();
        foreach (var (id, uid) in new[] { (ids[0], 0x55L), (ids[1], 0x56L) })
            r.Ctx.Stock.Apply(new FurnishingStorage(3, 1, id, uid, 1, 0, new EquipItem { Id = id, Uid = uid, Rarity = 1, Amount = 2 }, 0));
        c.Refresh(7);
        c.Tick();
        Assert.That(c.Holder.FindByInstanceId(0x55), Is.Not.Null);
        Assert.That(c.Holder.FindByInstanceId(0x56), Is.Not.Null);
        c.Holder.SelectByInstanceId(0x55);
        c.OnDestroyCubeItem();
        c.Holder.SelectByInstanceId(0x56);
        Assert.That(c.Holder.SelectedInfo?.InstanceId, Is.EqualTo(0x56L));
        r.Sent.Clear();
        r.Boxes[0].Callback(0, r.Boxes[0]);
        Assert.That(r.Sent.Single(), Is.EqualTo(new FurnishingDestroyRequest(0x55)), "the named stack");

        c.Holder.SelectByInstanceId(0x55);
        c.OnDestroyCubeItem();
        r.Ctx.Stock.Apply(new FurnishingStorage(4, 1, ids[0], 0x55, 1, 0, null, 0));   // the stack went while the box was open
        c.Holder.SelectByInstanceId(0x56);
        r.Sent.Clear();
        r.Boxes[1].Callback(0, r.Boxes[1]);
        Assert.That(r.Sent, Is.Empty, "the named stack is gone");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheHotKeysToggleTheConstructHelpStepTheSelectionAndPickAPageRow(string set)
    {
        var r = Open();
        var c = r.C;
        var h = r.Host;
        c.Tick();
        Assume.That(c.Holder.Cubes.Count, Is.GreaterThanOrEqualTo(4));
        Assert.That(c.HotKey(0x1e), Is.True);
        Assert.That(r.Help, Is.EqualTo(1));
        r.Sent.Clear();
        Assert.That(c.HotKey(0x04), Is.True, "the digit 3");
        r.P.Tick();     // the TileList takes a new selectedIndex at its next validation (CLIK's _newSelectedIndex)
        Assert.That(Num(h, h.Child("m_cubeList"), "selectedIndex"), Is.EqualTo(2));
        Assert.That(r.Sent.OfType<CubeCraftItemRequest>().Select(x => x.Item.ItemId).Distinct(), Is.EqualTo(new[] { c.Holder.Cubes[2].ItemId }),
            "FUN_140eef670 only sets the list's selection; its change event (OnItemChange 2) asks for row 3's cube");
        Assert.That(r.Notices, Is.Empty, "a listed cube suits the field");
        c.Holder.SelectByIndex(1);
        r.Sent.Clear();
        Assert.That(c.HotKey(0x21), Is.True, "F selects the next cube");
        Assert.That(r.Sent.OfType<CubeCraftItemRequest>().Single().Item.ItemId, Is.EqualTo(c.Holder.Cubes[1].ItemId));
        r.P.Tick();
        Assert.That(Num(h, h.Child("m_cubeList"), "selectedIndex"), Is.EqualTo(1));
        Assert.That(r.Sent.OfType<CubeCraftItemRequest>().Select(x => x.Item.ItemId), Is.All.EqualTo(c.Holder.Cubes[1].ItemId),
            "the list's change event (OnItemChange 1) asks for the same row again: the craft has no answer yet");
        Assert.That(c.HotKey(0x30), Is.False, "B is not the palette's");

        // dead, or no craft: nothing is taken
        r.C.Dead = () => true;
        Assert.That(c.HotKey(0x1e), Is.False);
        Assert.That(r.Help, Is.EqualTo(1));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void SpaceAsksWithTheBuyBoxAndPlacesWithoutABalanceCheck(string set)
    {
        // FUN_140ef2fb0 (uiugccubepalettedialog.cpp:2219-2300), its box callback FUN_140eec410 (:1303-1316) and
        // GetBuyCubeConfirmMessage (:2534-2559)
        var r = Open();
        var c = r.C;
        c.Tick();
        var cube = c.Holder.Cubes.FirstOrDefault(x => x.Buyable && !x.IsLocked && x.SalePrice > 0 && x.OwnedCount <= x.StockAndPlacedCount);
        Assume.That(cube, Is.Not.Null, "a buyable cube with a price");
        c.Holder.SelectByIndex(cube.Index);
        int placed = 0;
        long serverNow = 1_765_000_000, dontAsk = 0;
        var saved = new List<long>();
        bool idle = true, jp = false;
        c.ConfirmPlacement = () => placed++;
        c.ServerTime = () => serverNow;
        c.LastDontAskCubeBuy = () => dontAsk;
        c.SaveDontAskCubeBuy = saved.Add;
        c.NoBoxShown = () => idle;
        c.RegionJp = () => jp;
        c.PayText = (kind, amount) => $"pay{kind}:{amount}";

        // the first tick asked for a cube: nothing while the craft's request is pending
        Assert.That(r.Craft.Current.RequestPending, Is.True, "RequestCube set m_bPending (cubecraft_2.cpp:602)");
        Assert.That(c.HotKey(0x39), Is.True, "the key is the palette's");
        Assert.That((r.Boxes.Count, placed, r.Notices.Count), Is.EqualTo((0, 0, 0)));
        r.Craft.SetCraftItem(cube.Info);
        Assert.That(r.Craft.Current.RequestPending, Is.False, "SetCurrentItem clears it (:710)");

        // box 0x1a, yes/no, the cube as its item at the sale price, the "don't ask" check; no balance is read
        Assert.That(c.PlaceOrBuySelected(), Is.True);
        Assert.That(placed, Is.EqualTo(0), "the box asks first");
        var box = r.Boxes.Single();
        Assert.That(box.Type, Is.EqualTo(0x1a));
        Assert.That(box.Check0Enabled, Is.True);
        Assert.That(box.Msg, Is.EqualTo(c.BuyCubeConfirmText(cube)));
        Assert.That(box.Msg, Does.Contain($"pay{cube.PriceCount}:{cube.SalePrice}"));
        Assert.That(box.Strike, cube.SalePrice < cube.OriginPrice ? Is.Not.Null.And.Not.Empty : Is.Null.Or.Empty);
        Assert.That(box.Callback(1, box), Is.True);
        Assert.That((placed, saved.Count), Is.EqualTo((0, 0)), "no: nothing");
        Assert.That(box.Callback(0, box), Is.True);
        Assert.That((placed, saved.Count), Is.EqualTo((1, 0)), "yes without the check: placed, no time kept");
        box.SetCheckbox0(box.Check0, true);
        Assert.That(box.Callback(0, box), Is.True);
        Assert.That((placed, saved.Single()), Is.EqualTo((2, serverNow)), "yes with the check keeps the server time");

        // another box up: nothing
        r.Boxes.Clear();
        idle = false;
        Assert.That(c.PlaceOrBuySelected(), Is.False);
        Assert.That((r.Boxes.Count, placed), Is.EqualTo((0, 2)));
        idle = true;

        // JP: the check box is disabled
        jp = true;
        Assert.That(c.PlaceOrBuySelected(), Is.True);
        Assert.That(r.Boxes.Single().Check0Enabled, Is.False);
        r.Boxes.Clear();
        jp = false;

        // "don't ask" checked less than a day (0x15180 s) ago: placed at once; a day later the box is back
        dontAsk = serverNow - 0x15180 + 1;
        Assert.That(c.PlaceOrBuySelected(), Is.True);
        Assert.That((r.Boxes.Count, placed), Is.EqualTo((0, 3)));
        dontAsk = serverNow - 0x15180;
        Assert.That(c.PlaceOrBuySelected(), Is.True);
        Assert.That((r.Boxes.Count, placed), Is.EqualTo((1, 3)));
        r.Boxes.Clear();
        dontAsk = 0;

        // the construction unlocked or the owner's house places without a box
        r.Craft.ConstructionUnlockOnEnter = () => true;
        r.Craft.Set(0, 0, null, dead: false);
        r.Craft.Set(1, 0, cube.Info, dead: false);
        Assume.That(r.Craft.ConstructionUnlocked, Is.True);
        Assert.That(c.PlaceOrBuySelected(), Is.True);
        Assert.That((r.Boxes.Count, placed), Is.EqualTo((0, 4)));
        Assert.That(r.Notices, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void SpacePlacesAFreeCubeAndRefusesALockedOrUnbuyableOne(string set)
    {
        var r = Open();
        var c = r.C;
        c.Tick();
        int placed = 0;
        c.ConfirmPlacement = () => placed++;
        c.NoBoxShown = () => true;
        c.ServerTime = () => 1_765_000_000;
        var free = c.Holder.Cubes.FirstOrDefault(x => x.Buyable && !x.IsLocked && x.SalePrice == 0 && x.OwnedCount <= x.StockAndPlacedCount);
        var paid = c.Holder.Cubes.First(x => x.Buyable && !x.IsLocked && x.SalePrice > 0);
        r.Craft.SetCraftItem(c.Holder.Cubes[0].Info);

        if (free != null)
        {
            c.Holder.SelectByIndex(free.Index);
            Assert.That(c.PlaceOrBuySelected(), Is.True, "price 0 places without a box");
            Assert.That((r.Boxes.Count, placed), Is.EqualTo((0, 1)));
            placed = 0;
        }
        // a sale price of 0 places too (:2249)
        r.Ctx.SalePrice = _ => 0;
        c.Holder.SelectByIndex(paid.Index);
        Assert.That(c.PlaceOrBuySelected(), Is.True);
        Assert.That((r.Boxes.Count, placed), Is.EqualTo((0, 1)));
        r.Ctx.SalePrice = null;

        // plot mode 1 or 3 places without a box
        r.Ctx.PlotMode = () => 3;
        Assert.That(c.PlaceOrBuySelected(), Is.True);
        Assert.That((r.Boxes.Count, placed), Is.EqualTo((0, 2)));
        r.Ctx.PlotMode = null;

        // locked: notice 0xcac
        r.Ctx.CubeLocked = id => id == paid.ItemId;
        Assert.That(c.PlaceOrBuySelected(), Is.False);
        Assert.That(r.Notices, Is.EqualTo(new[] { 0xcac }));
        r.Ctx.CubeLocked = null;

        // not buyable (a housing row without a price) and nothing owned: notice 0xcad
        var unbuyable = c.Holder.Cubes.FirstOrDefault(x => !x.Buyable && !x.IsLocked && x.OwnedCount <= x.StockAndPlacedCount);
        if (unbuyable != null)
        {
            c.Holder.SelectByIndex(unbuyable.Index);
            Assert.That(c.PlaceOrBuySelected(), Is.False);
            Assert.That(r.Notices, Is.EqualTo(new[] { 0xcac, 0xcad }));
        }
        Assert.That((r.Boxes.Count, placed), Is.EqualTo((0, 2)));

        // no craft: nothing
        r.Craft.Set(0, 0, null, dead: false);
        Assert.That(c.PlaceOrBuySelected(), Is.False);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheCloseDropsTheFocusTheTimerAndTheFilter(string set)
    {
        var r = Open();
        var c = r.C;
        c.OnCallback("OnUseableCube", new object[] { true });
        c.OnCallback("OnItemChange", new object[] { 0.0 });
        Assert.That((c.FocusActive, c.TimerArmed, c.Filter.UsableOnly), Is.EqualTo((true, true, true)));
        c.Close();
        Assert.That((c.FocusActive, c.TimerArmed, c.Filter.UsableOnly), Is.EqualTo((false, false, false)));
    }

    sealed class FakeCraftOwner(bool isLocal) : ICubeCraftOwner
    {
        public bool IsLocal => isLocal;
        public System.Numerics.Vector3 Point => default;
        public float RotZ => 0f;
        public float TargetYaw => 0f;
        public int StateId => 0;
        public ICubeCells Cubes => null;
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void SetCraftItemSelectsCubeInPaletteForLocalPcAndEnablesSpacePlacementAndBuyConfirm(string set)
    {
        // Unk_PCCubeCraft::SetCurrentItem (@0x1410aa5c0, cubecraft_2.cpp:708-723): copying a new item for the local pc
        // selects it in CubeHolderManager so Space (0x39 -> PlaceOrBuySelected) places or opens buy-confirm box 0x1a.
        var r = Open();
        var c = r.C;
        c.Tick();
        int placed = 0;
        c.ConfirmPlacement = () => placed++;
        c.NoBoxShown = () => true;
        c.ServerTime = () => 1_765_000_000;

        var paid = c.Holder.Cubes.First(x => x.Buyable && !x.IsLocked && x.SalePrice > 0 && x.OwnedCount <= x.StockAndPlacedCount);
        Assert.That(c.Holder.Selected, Is.Null, "nothing held yet");

        // Remote owner must not touch the local palette selection (:721 pPC == m_pOwner)
        r.Craft.Owner = new FakeCraftOwner(isLocal: false);
        Assert.That(r.Craft.SetCraftItem(paid.Info), Is.True);
        Assert.That(c.Holder.Selected, Is.Null);
        Assert.That(c.PlaceOrBuySelected(), Is.False);
        Assert.That((r.Boxes.Count, placed), Is.EqualTo((0, 0)));

        // Local owner: ResponseCube 0x1 selects the cube in the holder and Space opens buy-confirm box 0x1a
        r.Craft.SetCraftItem(null);
        r.Craft.Owner = new FakeCraftOwner(isLocal: true);
        Assert.That(r.Craft.SetCraftItem(paid.Info), Is.True);
        Assert.That(c.Holder.Selected, Is.Not.Null);
        Assert.That(c.Holder.Selected.ItemId, Is.EqualTo(paid.ItemId));
        Assert.That(c.HotKey(0x39), Is.True, "Space triggers buy-confirm for the selected buyable cube");
        Assert.That(r.Boxes.Select(b => b.Type), Is.EqualTo(new[] { 0x1a }));
        Assert.That(placed, Is.EqualTo(0));
        r.Boxes.Clear();

        // Plot mode 1 (design mode) places the selected cube directly on Space without a buy box
        r.Ctx.PlotMode = () => 1;
        Assert.That(c.HotKey(0x39), Is.True);
        Assert.That((r.Boxes.Count, placed), Is.EqualTo((0, 1)));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void PaletteOpenSelectsAlreadyHeldCraftItemAfterLoad(string set)
    {
        // When SetCraftMode already populated Craft.Current.Item with the first row before the palette opened,
        // RequestCubeByIndex sends nothing (same item) so no ResponseCube 0x1 follows; RefreshCubeList must select
        // the already-held cube so Space places immediately.
        var (packs, src, tables) = Data();
        var ctx = new CubePaletteContext
        {
            Tables = tables, HasPc = () => true, InOwnersHouse = () => false, PcVip = () => 0,
            PlotMode = () => 1,
            Field = () => new FieldData { Id = 1, IndoorMask = 2 },
            PlacedById = _ => 0, PlacedByIdAndOwner = (_, _) => 0, PlacedByUid = _ => 0,
        };
        var probe = new CubeHolder(ctx);
        probe.LoadCubes(new CubePaletteFilter());
        var held = probe.Cubes[0];

        var craft = new CubeCraftState { Owner = new FakeCraftOwner(isLocal: true) };
        craft.NewPc();
        craft.ModelAttached();
        craft.Set(1, 0, held.Info, dead: false);

        var holder = new CubeHolder(ctx);
        var sent = new List<IOutPacket>();
        int placed = 0;
        var c = new UgcCubePaletteDialogController
        {
            Ctx = ctx, Holder = holder, Craft = craft, NowMs = () => 1000, Send = sent.Add,
            ConfirmPlacement = () => placed++, NoBoxShown = () => true, ServerTime = () => 1_765_000_000,
        };
        holder.SelectRow = c.SelectRow;
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 60_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True);
        p.Tick();
        c.Tick();

        Assert.That(sent, Is.Empty, "row 0 already matches the held item, so no RequestCube 1 went out");
        Assert.That(holder.Selected, Is.Not.Null);
        Assert.That(holder.Selected.ItemId, Is.EqualTo(held.ItemId));
        Assert.That(c.HotKey(0x39), Is.True);
        Assert.That(placed, Is.EqualTo(1), "Space acts on the already-held cube without another ResponseCube 0x1");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The ctor's SetFlag(0, 1) (uiugccubepalettedialog.cpp:728): the open palette is an always-on dialog, so the
    /// guide's open-dialog gate (FUN_141adcbb0), the field Esc's test (FUN_141274df0) and CloseAllDialogs pass it by.</summary>
    [Test]
    [GameData]
    public void TheOpenPaletteIsAlwaysOnForTheDialogGates()
    {
        var r = Open();
        var registry = new UiController[] { r.C };
        Assert.That(r.C.AlwaysOn, Is.True);
        Assert.That(r.C.IsClosed, Is.False);
        Assert.That(DialogGates.AnyDialogShown(registry), Is.False, "the guide's gate");
        Assert.That(DialogGates.AnyClosable(registry), Is.False, "the field Esc's test");
        DialogGates.CloseAll(registry);
        Assert.That(r.C.IsClosed, Is.False, "CloseAllDialogs leaves it open");
    }

    /// <summary>
    /// The client has one CubeHolderManager (ms2.cpp:1918, dropped at :2171), so GetSelectedItemId
    /// (cubemapinformationservice_2.cpp:169-172), which the guide's CubeHolderSelectItem reads, has one answer: a palette's
    /// open does not drop it to 0 before the palette's first selection, and its close keeps the last pick
    /// (uiugccubepalettedialog.cpp:802-810) rather than going back to the build entry's first cube.
    /// </summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void OneSelectionAcrossThePalettesOpenAndClose(string set)
    {
        var r = Open();
        r.Craft.Owner = new FakeCraftOwner(isLocal: true);
        var entry = new CubeHolder(r.Ctx);
        var sel = new CubeSelection(() => entry);
        sel.Track(entry);
        r.Craft.CurrentItemSelected += sel.CraftItemSelected;

        // the build entry: FUN_1410b50d0 selects the first cube the space allows
        var first = entry.SelectFirstAllowed();
        Assert.That(first, Is.Not.Null);
        Assert.That(sel.ItemId, Is.EqualTo(first.ItemId));

        // the palette opens with a new holder that selects nothing: no 0 before its first selection
        sel.Attach(r.C.Holder);
        Assert.That(r.C.Holder.SelectedItemId, Is.EqualTo(0), "the palette's holder starts empty");
        Assert.That(sel.ItemId, Is.EqualTo(first.ItemId), "the open keeps the selection");
        r.C.Tick();
        Assert.That(sel.ItemId, Is.EqualTo(first.ItemId), "and so does its first refresh");

        // ResponseCube 0x1 for another cube: SetCurrentItem selects it in the palette's holder (cubecraft_2.cpp:720-722)
        var other = r.C.Holder.Cubes.First(x => x.ItemId != first.ItemId && x.Info.InstanceId == 0);
        Assert.That(r.Craft.SetCraftItem(other.Info), Is.True);
        Assert.That(sel.ItemId, Is.EqualTo(other.ItemId));
        Assert.That(entry.SelectedItemId, Is.EqualTo(first.ItemId), "the build entry's holder was not told");

        // the palette closes (a lift, the build mode's end): the pick stays
        r.C.Close();
        sel.Detach();
        Assert.That(sel.ItemId, Is.EqualTo(other.ItemId), "the close keeps the manager's selection");

        // without a palette the craft's next item goes to the build entry's holder
        var third = entry.Cubes.First(x => x.ItemId != first.ItemId && x.ItemId != other.ItemId && x.Info.InstanceId == 0);
        Assert.That(r.Craft.SetCraftItem(third.Info), Is.True);
        Assert.That(entry.SelectedItemId, Is.EqualTo(third.ItemId));
        Assert.That(sel.ItemId, Is.EqualTo(third.ItemId));
    }

    /// <summary>The cube list leaves its cell size to its renderer (rowHeight 0, columnWidth 0): a 60 px frame scaled 1.567,
    /// 94.02 px exact and 94 px in Scaleform's whole twips (DisplayObjectBase::GetHeight, sfr_gfx_06.cpp:466-470), so the
    /// 188 px list fits two rows of ten, as the digit keys' page of ten rows a scroll step assumes (FUN_140eef670).</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheCubeListShowsTwoRowsOfTen(string set)
    {
        var r = Open();
        r.C.Tick();
        var h = r.Host;
        var list = h.Child("m_cubeList");
        Assert.That(Num(h, h.Get(list, "dataProvider"), "length"), Is.GreaterThan(20), "more cubes than one page");
        Assert.That((Num(h, list, "rowCount"), Num(h, list, "columnCount"), Num(h, list, "rowHeight")), Is.EqualTo((2.0, 10.0, 94.0)));
        Assert.That(Rt.IsNullish(h.Invoke(list, "getRendererAt", 19)), Is.False, "the second row's last cell is drawn");
    }
    /// <summary>The build mode entry's cube (MyPC::FUN_14152feb0 → CubeHolderManager::FUN_1410b50d0, the first cube of the
    /// default list the space allows) on a new player's trophies: sort type 5 (FUN_140df1090, ugccubepalette.cpp:498-526)
    /// puts the cubes MyPC::FUN_1415302e0 locks (a housing row trophy whose grade is not cleared, mypc.cpp:4484-4494) after
    /// the unlocked ones, so the restored data's first cube is the sleep capsule, not the trophy's brown heart bed.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheBuildModeEntryTakesTheFirstUnlockedCube(string set)
    {
        var (packs, _, tables) = Data();
        bool cleared = false;
        var craft = new CubeCraftState();
        craft.NewPc();
        craft.Locks = new CubeLock
        {
            Housing = new HousingTable(packs), Interiors = new CubeInteriorTable(packs), IsGradeCleared = (_, _) => cleared,
        };
        var ctx = new CubePaletteContext
        {
            Tables = tables, HasPc = () => true, InOwnersHouse = () => false, PcVip = () => 0,
            CubeLocked = craft.IsItemLocked,
            Field = () => new FieldData { Id = 1, IndoorMask = 2 },
            PlacedById = _ => 0, PlacedByIdAndOwner = (_, _) => 0, PlacedByUid = _ => 0,
        };
        var holder = new CubeHolder(ctx);
        holder.LoadCubes(new CubePaletteFilter());
        var cubes = holder.Cubes;
        int locked = cubes.Count(c => c.IsLocked), firstLocked = cubes.ToList().FindIndex(c => c.IsLocked);
        Assert.That(locked, Is.GreaterThan(0), "the default list has trophy cubes");
        Assert.That(cubes.Skip(firstLocked).All(c => c.IsLocked), Is.True, "every locked cube sorts after the unlocked ones");
        var first = holder.SelectFirstAllowed();
        Assert.That(first, Is.Not.Null);
        Assert.That(cubes.First(c => c.ItemId == first.ItemId).IsLocked, Is.False, "the entry's cube is unlocked");
        int newPlayerPick = first.ItemId;
        bool heartBedLocked = cubes.Any(c => c.ItemId == 50200299 && c.IsLocked);

        cleared = true;
        holder.LoadCubes(new CubePaletteFilter());
        // a VIP cube (the Chinese files have one) stays locked for a player without VIP, whatever the trophies
        var still = holder.Cubes.Where(c => c.IsLocked && !(c.Data.VipLevel > 0)).Select(c => c.ItemId).ToList();
        Assert.That(still, Is.Empty, "every trophy grade cleared: nothing locked (no housing grade test)");
        // The data decides, not the set name (MS2_DATA may point at either data set): where the cleared list starts with the
        // brown heart bed (the restored KMS data), a new player's entry takes the sleep capsule.
        if (holder.SelectFirstAllowed().ItemId == 50200299)
        {
            Assert.That(heartBedLocked, Is.True, "the brown heart bed's trophy grade is not cleared");
            Assert.That(newPlayerPick, Is.EqualTo(50200418), "the sleep capsule");
        }
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void AHousingSaleEventPricesEveryCubeOfItsFilterAndTypeInTheListAndTheBuyBox(string set)
    {
        // UGCCube::FUN_140def620 (ugccubepalette.cpp:204-210) through CGameRule::FUN_14047bc50 (gamerule.cpp:1985-2003), shown by
        // RefreshCubeList's "sale" tag (uiugccubepalettedialog.cpp:1495-1503) and the preview's prices (:1763-1770). The session's
        // SaleHousings was never wired into the palette, so every cube kept its full price on the old code.
        var r = Open();
        var c = r.C;
        var h = r.Host;
        var sales = new SaleHousings();
        r.Ctx.SalePrice = row => sales.SalePrice(row.Filter, row.MoneyType, row.Price);
        c.Tick();
        var rows = c.Holder.Cubes.Where(x => x.Data != null && x.Housing != null).ToList();
        var buyable = rows.Where(x => x.Buyable && x.OriginPrice > 0).ToList();
        Assume.That(buyable, Is.Not.Empty, "buyable cubes with a price");
        // the event dresses the filter and price type of the first buyable cube (the Maple2 server's rows use 100/200/93/94 and types 1/3)
        var first = buyable[0];
        int filter = first.Housing.Filter, type = first.Housing.MoneyType;
        sales.Apply(new GameEventMessage(0, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false)
            { EventContexts = new List<object> { new SaleHousingEvent(160113, new[] { new SaleCube(filter, type, 3000) }) } });
        c.RefreshCubeList(false);
        var dp = h.Get(h.Child("m_cubeList"), "dataProvider");
        int dressed = 0, kept = 0;
        for (int i = 0; i < rows.Count; i++)
        {
            var cube = rows[i];
            bool hit = cube.Housing.Filter == filter && cube.Housing.MoneyType == type;
            long want = hit ? (long)((float)cube.OriginPrice * 0.7f + 0.5f) : cube.OriginPrice;
            Assert.That(cube.SalePrice, Is.EqualTo(want), $"cube {cube.ItemId}");
            var item = h.Get(dp, i.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Assert.That(Num(h, item, "itemID"), Is.EqualTo((double)(uint)cube.ItemId), $"row {i}");
            var sale = h.Get(item, "sale");
            if (cube.SalePrice < cube.OriginPrice)
            {
                // :1499-1502 in float: a 30% event shows 20% on a cube of 5 (sold at 4)
                int off = (int)((1.0f - (float)cube.SalePrice / (float)cube.OriginPrice) * 100.0f + 0.5f);
                dressed++;
                Assert.That(Rt.ToString(sale), Does.StartWith(off.ToString(System.Globalization.CultureInfo.InvariantCulture)), $"cube {cube.ItemId}: {off} off");
            }
            else { kept++; Assert.That(Rt.IsNullish(sale) || Rt.ToString(sale) == "", Is.True, $"cube {cube.ItemId}: no sale tag"); }
        }
        TestContext.Progress.WriteLine($"{set}: {rows.Count} cubes listed, {buyable.Count} buyable with a price, {dressed} on sale (filter {filter}, type {type}), {kept} kept");
        Assert.That(dressed, Is.GreaterThan(0));

        // the buy box of a dressed cube names both prices (GetBuyCubeConfirmMessage, :2534-2559)
        var target = rows.First(x => x.SalePrice < x.OriginPrice);
        Assert.That(c.BuyCubeConfirmText(target), Does.Contain(NumberText.Group(target.OriginPrice.ToString(System.Globalization.CultureInfo.InvariantCulture))));

        // the event's end restores every price and drops the tags
        sales.Apply(new GameEventMessage(2, Array.Empty<ShutdownInteractObjectEvent>(), new[] { 160113 }, false));
        c.RefreshCubeList(false);
        Assert.That(rows.All(x => x.SalePrice == x.OriginPrice), Is.True);
        dp = h.Get(h.Child("m_cubeList"), "dataProvider");
        for (int i = 0; i < rows.Count; i++)
        {
            var sale = h.Get(h.Get(dp, i.ToString(System.Globalization.CultureInfo.InvariantCulture)), "sale");
            Assert.That(Rt.IsNullish(sale) || Rt.ToString(sale) == "", Is.True, $"row {i} after the end");
        }
    }
}
