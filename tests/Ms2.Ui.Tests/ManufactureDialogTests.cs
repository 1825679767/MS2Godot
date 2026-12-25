using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>UIManufactureDialog (0x4ec0) and UIManufactureStatus (0x4ec9, uimaidrecipelistdialog.cpp) on their movies with
/// the contract maid's recipes, and the maid book's events that drive them (needs MS2_DATA).</summary>
[DataFixture]
public class ManufactureDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static void Setup()
    {
        var d = DataSets.Dir();
        packs ??= TestData.Packs(d);
        src ??= TestData.Movies(packs);
        tables ??= GameTables.Shared(packs, "en");
    }

    static void Load(UiController c)
    {
        Setup();
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, new UiModel(tables));
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors) + " missing: " + string.Join("; ", rt.Missing.Keys));
        for (int i = 0; i < 5; i++) p.Tick();
    }

    const long Now = 1_800_000_000;
    const long Uid = 77;
    const int NpcObject = 5;
    static int MaidId() { Setup(); return tables.Items.Get(50800001)?.MaidId ?? 0; }
    static MaidRecord Maid(int maid, int level = 2) =>
        new(0, 0, Uid, 0, 0, 0, 50800001, maid, 1, 50, level, 10, Now + 86400 * 3, Array.Empty<int>(), MaidProfile.Empty);

    sealed class Dlg
    {
        public readonly List<IOutPacket> Sent = new();
        public readonly MaidBook Book = new();
        public long Owned = 999;
        public ManufactureDialogController C;

        public Dlg(MaidRecord maid)
        {
            Setup();
            Book.Apply(new UserMaidPacket.List(new[] { maid }));
            C = new ManufactureDialogController
            {
                FindNpc = id => id == NpcObject ? new MaidNpc(new NpcRow { Id = maid.MaidId, Name = "npc name" }, Uid) : null,
                Book = () => Book,
                ServerTime = () => Now,
                Common = id => tables.Common(id) ?? "",
                Send = Sent.Add,
                ShowCommon = (_, _, _, _) => { },
                NextBox = () => { },
                CountById = (_, _) => Owned,
                CountByTag = (_, _) => Owned,
            };
            C.SetNpcAndManufactureId(NpcObject, Uid);
            Load(C);
        }

        /// <summary>The group index of the last recipe the maid's level reaches (the list's first selection).</summary>
        public int FirstRow()
        {
            var group = tables.MaidRecipeGroup(MaidId());
            int row = -1;
            for (int i = 0; i < group.Count; i++) if (group[i].RequireLevel <= 2 && tables.MaidRecipe(group[i].RecipeId) != null) row = i;
            Assert.That(row, Is.GreaterThanOrEqualTo(0), "a recipe at level 2");
            return row;
        }
    }

    /// <summary>UIObject::vfunc_47 (uimanufacturedialog.cpp:265, :273): the load takes the own pc's move and skill channels (the
    /// skill channel, the quick-slot block, is not ported), the close gives them back.</summary>
    [Test]
    [GameData]
    public void TheDialogHoldsTheOwnPcUntilItCloses()
    {
        Assert.That(KeyInput.Shared.MoveHeld, Is.False);
        var d = new Dlg(Maid(MaidId()));
        Assert.That((d.C.KeysHeld, KeyInput.Shared.MoveHeld, KeyInput.WheelHeld), Is.EqualTo((true, true, true)));
        d.C.Close();
        Assert.That((d.C.KeysHeld, KeyInput.Shared.MoveHeld, KeyInput.WheelHeld), Is.EqualTo((false, false, false)));
    }

    /// <summary>OnLoadComplete fills m_scrollList with one row per recipe of the maid's group and selects the last one the
    /// level reaches.</summary>
    [Test]
    [GameData]
    public void TheDialogListsTheMaidsRecipeGroup()
    {
        var d = new Dlg(Maid(MaidId()));
        var list = (AsObject)d.C.Host.Child("m_scrollList");
        var dp = (AsObject)d.C.Host.Get(list, "dataProvider");
        int recipes = tables.MaidRecipeGroup(MaidId()).Count(r => tables.MaidRecipe(r.RecipeId) != null);
        Assert.That((int)Rt.ToNumber(d.C.Host.Get(dp, "length")), Is.EqualTo(recipes));
        Assert.That(d.C.Selected, Is.EqualTo(d.FirstRow()));
    }

    /// <summary>OnCraft (SendRequest4) with every ingredient held sends MaidCraftItem mode 4 (recipe, maid uid), the client's
    /// 0x68 on KMS and 0x69 on GMS2; with an ingredient short nothing is sent.</summary>
    [Test]
    [GameData]
    public void OnCraftSendsModeFourWithTheRowsRecipe()
    {
        var d = new Dlg(Maid(MaidId()));
        int row = d.FirstRow();
        int recipe = tables.MaidRecipeGroup(MaidId())[row].RecipeId;
        Assert.That(d.C.OnCallback("OnCraft", new object[] { (double)row }), Is.True);
        Assert.That(d.Sent, Is.EqualTo(new IOutPacket[] { new MaidCraftRequest(MaidCraftRequest.Craft, recipe, Uid) }));
        Assert.That(ProtocolProfile.Kms2525.Number(d.Sent[0].Op), Is.EqualTo(0x68));
        Assert.That(ProtocolProfile.Gms2.Number(d.Sent[0].Op), Is.EqualTo(0x69));

        d.Sent.Clear();
        d.Owned = 0;
        if (tables.MaidRecipe(recipe).Ingredients.Any(g => tables.Items.Get(g.ItemId) != null))
        {
            d.C.OnCallback("OnCraft", new object[] { (double)row });
            Assert.That(d.Sent, Is.Empty, "an ingredient short: result 8, nothing sent");
        }
    }

    /// <summary>OnRecieve (SendRequest6): no record sends nothing; a record before its ready time sends nothing; a ready one
    /// sends mode 6 with the maid uid.</summary>
    [Test]
    [GameData]
    public void OnRecieveSendsModeSixOnlyForAReadyCraft()
    {
        var d = new Dlg(Maid(MaidId()));
        int recipe = tables.MaidRecipeGroup(MaidId())[d.FirstRow()].RecipeId;
        d.C.OnCallback("onRecieve", Array.Empty<object>());
        Assert.That(d.Sent, Is.Empty, "no record");
        d.Book.Apply(new MaidCraftItemPacket.Set(1, new ManufactureRecord(0, Uid, recipe, Now - 10, 3600, 3600)));
        d.C.OnCallback("onRecieve", Array.Empty<object>());
        Assert.That(d.Sent, Is.Empty, "not ready");
        d.Book.Apply(new MaidCraftItemPacket.Set(1, new ManufactureRecord(0, Uid, recipe, Now - 7200, 3600, 3600)));
        d.C.OnCallback("onRecieve", Array.Empty<object>());
        Assert.That(d.Sent, Is.EqualTo(new IOutPacket[] { new MaidCraftIdRequest(6, Uid) }));
    }

    /// <summary>The price asked for is the one the server takes: with the Chinese files, played on servers for the Korean version, the
    /// Korean price and not the Chinese script's sixfold one.</summary>
    [Test]
    [GameData]
    public void OnRecieveByMeratAsksForTheServersPrice()
    {
        var d = new Dlg(Maid(MaidId()));
        int recipe = tables.MaidRecipeGroup(MaidId())[d.FirstRow()].RecipeId;
        var asked = new List<long>();
        d.C.HasMerat = d.C.HasRedMerat = cost => { asked.Add(cost); return true; };
        d.Book.Apply(new MaidCraftItemPacket.Set(1, new ManufactureRecord(0, Uid, recipe, Now, 3600, 3600)));
        d.C.OnCallback("onRecieveByMerat", Array.Empty<object>());
        Assert.That(asked, Is.EqualTo(new[] { 27L }));
        Assert.That(d.Sent, Is.EqualTo(new IOutPacket[] { new MaidCraftIdRequest(7, Uid) }));
        Assert.That(ManufactureDialogController.MeratCost(3600, "CN"), Is.EqualTo(157), "the Chinese script's");
        Assert.That(tables.ServerLocale, Is.EqualTo(DataSets.Name == "gms2" ? "NA" : "KR"));
    }

    /// <summary>The book's events: a record set or removed and a user maid change refill the status window, the list modes do
    /// not; mode 3 says whether the affinity level rose.</summary>
    [Test]
    public void TheBookRaisesTheManufactureEvents()
    {
        var book = new MaidBook();
        int changed = 0;
        var rises = new List<bool>();
        book.ManufactureChanged += () => changed++;
        book.MaidUpdated += rises.Add;
        book.Apply(new UserMaidPacket.List(new[] { Maid(1, 2) }));
        book.Apply(new MaidCraftItemPacket.List(Array.Empty<ManufactureRecord>()));
        Assert.That(changed, Is.Zero);
        book.Apply(new UserMaidPacket.Update(Maid(1, 3)));
        book.Apply(new UserMaidPacket.Update(Maid(1, 3)));
        Assert.That(rises, Is.EqualTo(new[] { true, false }));
        book.Apply(new MaidCraftItemPacket.Set(1, new ManufactureRecord(0, Uid, 1, Now, 60, 60)));
        Assert.That(book.HasManufacture, Is.True);
        book.Apply(new MaidCraftItemPacket.Remove(Uid));
        Assert.That(book.HasManufacture, Is.False);
        Assert.That(changed, Is.EqualTo(4));
    }

    /// <summary>The status window lists the user maid with its craft: state 2, the product's slot, the percent of the time
    /// gone; OnRecipe with a maid id opens the recipe book there.</summary>
    [Test]
    [GameData]
    public void TheStatusWindowListsTheMaidsCraft()
    {
        Setup();
        int maid = MaidId();
        var book = new MaidBook();
        book.Apply(new UserMaidPacket.List(new[] { Maid(maid) }));
        int recipe = tables.MaidRecipeGroup(maid)[0].RecipeId;
        book.Apply(new MaidCraftItemPacket.Set(1, new ManufactureRecord(0, Uid, recipe, Now - 900, 3600, 3600)));
        (int, double, double)? opened = null;
        var c = new ManufactureStatusController
        {
            Book = () => book,
            ServerTime = () => Now,
            Common = id => tables.Common(id) ?? "",
            NpcName = _ => "npc name",
            OpenRecipeBook = (id, x, y) => opened = (id, x, y),
        };
        Load(c);
        Assert.That(c.Model.ItemSlots.ContainsKey("ManufactureStatusPanel_.1"), Is.True);
        Assert.That(c.Working, Is.True, "a craft before its ready time");
        c.OnCallback("OnRecipe", new object[] { (double)maid, 10.0, 20.0 });
        Assert.That(opened, Is.EqualTo((maid, 10.0, 20.0)));
        c.Close();
        Assert.That(c.Model.ItemSlots.ContainsKey("ManufactureStatusPanel_.1"), Is.False);
    }

    [Test]
    public void ManufactureAndMaidDialogsStayVisibleInTalkScene()
    {
        var layers = new MovieLayers();
        layers.EnterTalk();
        var manu = new ManufactureDialogController();
        var maid = new MaidDialogController();
        Assert.That(manu.LoadLayer, Is.EqualTo(CommonDepth.Scene), "uimanufacturedialog.cpp:234 m_2c = 0xc");
        Assert.That(maid.LoadLayer, Is.EqualTo(CommonDepth.Scene), "uimaiddialog.cpp:111 m_2c = 0xc");
        Assert.That(layers.IsVisible(manu.LoadLayer), Is.True, "must remain visible while UITalkCinematic is open");
        Assert.That(layers.IsVisible(maid.LoadLayer), Is.True, "must remain visible while UITalkCinematic is open");
    }

    [Test]
    [GameData]
    public void UpperHudMaidStatusButtonListensForItsClick()
    {
        // OnLoadComplete (uiupperhuddialog.cpp:262) adds the buttonClick listener of m_maidStatusButton (OnMaidStatusClick :485)
        var c = new UpperHudController();
        Load(c);
        var btn = c.Host.Child("m_maidStatusButton");
        Assert.That(btn, Is.Not.Null);
        Assert.That(Rt.ToBoolean(c.Host.Invoke(btn, "hasEventListener", "buttonClick")), Is.True);
    }

    [Test]
    [GameData]
    public void UpperHudMaidStatusButtonRaisesToggleMaidStatus()
    {
        var c = new UpperHudController();
        int clicks = 0;
        c.ToggleMaidStatus += () => clicks++;
        Load(c);
        var btn = c.Host.Child("m_maidStatusButton");
        Assert.That(btn, Is.Not.Null);
        c.Host.Invoke(btn, "dispatchEvent", c.Host.RT.Construct(c.Host.RT.GetClass("scaleform.clik.events.ButtonEvent"), new object[] { "buttonClick" }));
        Assert.That(clicks, Is.EqualTo(1), "OnMaidStatusClick (uiupperhuddialog.cpp:262,485) toggles 0x4ec9");
    }
}
