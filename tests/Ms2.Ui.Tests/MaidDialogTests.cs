using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>UIMaidDialog (uimaiddialog.cpp) and UIMaidRecipeListDialog (uimaidrecipelistdialog.cpp) on their movies, and the
/// maid tables they read (needs MS2_DATA).</summary>
[DataFixture]
public class MaidDialogTests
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

    static (Runtime, Player) Load(UiController c)
    {
        Setup();
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, new UiModel(tables));
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors) + " missing: " + string.Join("; ", rt.Missing.Keys));
        for (int i = 0; i < 5; i++) p.Tick();
        return (rt, p);
    }

    const long Now = 1_800_000_000;
    const long Uid = 77;
    const int NpcObject = 5;
    static int MaidId() { Setup(); return tables.Items.Get(50800001)?.MaidId ?? 0; }
    static MaidRecord Maid(int maid, int mood = 50, int level = 2, int exp = 10, long expire = Now + 86400 * 3, MaidProfile profile = null) =>
        new(0, 0, Uid, 0, 0, 0, 50800001, maid, 0, mood, level, exp, expire, Array.Empty<int>(), profile ?? MaidProfile.Empty);
    static string Text(UiController c, string name) => Rt.ToString(c.Host.Get(c.Host.FindNamed(name), "text"));

    sealed class Dlg
    {
        public readonly List<IOutPacket> Sent = new();
        public readonly List<(int Id, int Type, string Tag)> Commons = new();
        public readonly List<(string Text, int Type)> Boxes = new();
        public readonly MaidBook Book = new();
        public int Nexts;
        public (int, int)? Talk;
        public MaidDialogController C;
        public Runtime Rt;
        public Player P;

        public Dlg(MaidRecord maid)
        {
            Setup();
            Book.Apply(new UserMaidPacket.List(new[] { maid }));
            C = new MaidDialogController
            {
                FindNpc = id => id == NpcObject ? new MaidNpc(new NpcRow { Id = maid.MaidId, Name = "npc name" }, Uid) : null,
                Book = () => Book,
                ServerTime = () => Now,
                Common = id => tables.Common(id) ?? "",
                Checker = () => Ms2.Formats.Text.BanTextChecker.FromPacks(packs, "en"),
                Send = Sent.Add,
                ShowCommon = (id, type, _, tag) => Commons.Add((id, type, tag)),
                ShowMessage = (t, type, _, _) => Boxes.Add((t, type)),
                NextBox = () => Nexts++,
                TalkWindow = () => Talk,
            };
            C.SetMaid(NpcObject, Uid);
            (Rt, P) = Load(C);
        }
    }

    /// <summary>The maid tables of the contract item's maid: its desc (MaidPropertyString), its info row and salary, the exp
    /// table, and its recipe group sorted by level then id, each recipe with its product.</summary>
    [Test]
    [GameData]
    public void TheContractMaidHasItsDescInfoExpAndRecipes()
    {
        int maid = MaidId();
        Assert.That(maid, Is.EqualTo(11000512));
        var desc = tables.MaidDesc(maid);
        Assert.That(desc, Is.Not.Null);
        Assert.That(desc.Specialty, Is.EqualTo(tables.MaidSpecialty(maid)));
        Assert.That(desc.Background, Does.Not.Contain("\\n"));
        Assert.That(tables.MaidInfo(maid), Is.Not.Null);
        Assert.That(tables.MaidMaxLevel, Is.GreaterThan(1));
        Assert.That(tables.MaidExp(1), Is.GreaterThan(0));
        Assert.That(tables.MaidAffinityAtMax(Math.Min(tables.MaidAffinityMax, tables.MaidMaxLevel)), Is.True);
        Assert.That(tables.MaidAffinityAtMax(1), Is.False);
        var group = tables.MaidRecipeGroup(maid);
        Assert.That(group, Is.Not.Null.And.Not.Empty);
        for (int i = 1; i < group.Count; i++)
            Assert.That(group[i - 1].RequireLevel < group[i].RequireLevel
                || (group[i - 1].RequireLevel == group[i].RequireLevel && group[i - 1].RecipeId < group[i].RecipeId), Is.True, $"order at {i}");
        foreach (var r in group)
        {
            Assert.That(r.RequireLevel, Is.LessThanOrEqualTo(tables.MaidAffinityMax));
            var recipe = tables.MaidRecipe(r.RecipeId);
            Assert.That(recipe, Is.Not.Null, $"recipe {r.RecipeId}");
            Assert.That(tables.Items.Get(recipe.ProductItemId), Is.Not.Null, $"product {recipe.ProductItemId}");
            Assert.That(recipe.ProductRank, Is.InRange(1, 6));
            Assert.That(recipe.Ingredients.All(g => tables.MaidIngredientItem(g) > 0), Is.True);
        }
        Assert.That(tables.MaidDesc(0), Is.Null);
        Assert.That(tables.MaidRecipeGroup(0), Is.Null);
    }

    /// <summary>SetData: a maid without a profile name shows the npc's name and the desc's texts, the specialty, the salary,
    /// the end date (0x795), the affinity level (0x79a) and the mood; editable, with the length limits.</summary>
    [Test]
    [GameData]
    public void TheDialogShowsTheTalkedToMaidFromItsDesc()
    {
        int maid = MaidId();
        var d = new Dlg(Maid(maid));
        var desc = tables.MaidDesc(maid);
        Assert.That(Text(d.C, "txtName"), Is.EqualTo("npc name"));
        Assert.That(Text(d.C, "txtTitle"), Is.EqualTo(desc.Title));
        Assert.That(Text(d.C, "m_txtSpecialty"), Is.EqualTo(desc.Specialty));
        Assert.That(Text(d.C, "m_txtBirth"), Is.EqualTo(desc.BirthDay));
        Assert.That(Text(d.C, "m_txtBelongto"), Is.EqualTo(desc.BelongTo));
        Assert.That(Text(d.C, "m_txtSalary"), Does.EndWith(AchieveTexts.Group(tables.MaidInfo(maid)!.Value.Salary)));
        Assert.That(Text(d.C, "m_txtEndDate"), Is.EqualTo(d.C.EndDate()).And.Not.Empty);
        Assert.That(d.C.EndDate(), Is.Not.EqualTo(tables.Common(0x794)));
        Assert.That(Text(d.C, "m_txtLevel"), Does.Contain("2"));
        Assert.That(Rt.ToString(d.C.Host.Get(d.C.Host.Get(d.C.Host.FindNamed("m_heart"), "textField"), "text")), Is.EqualTo("50"));
        Assert.That(d.C.SpecialTitle, Is.EqualTo(desc.SpecialTitle));
        Assert.That(d.Rt.Errors, Is.Empty);
    }

    /// <summary>A maid with a profile name shows the profile's name, title and fields over the desc's.</summary>
    [Test]
    [GameData]
    public void AProfileNameReplacesTheDescTexts()
    {
        var profile = new MaidProfile(Title: "Head Maid", Name: "Rin", BirthDay: "May 1", Constellation: "Taurus", Height: "1", Weight: "2",
            SpecialDetail: "3", Like: "4", Hate: "5", Hobby: "6", OwnerName: "Boss", BelongTo: "Home");
        var d = new Dlg(Maid(MaidId(), profile: profile));
        Assert.That(Text(d.C, "txtName"), Is.EqualTo("Rin"));
        Assert.That(Text(d.C, "txtTitle"), Is.EqualTo("Head Maid"));
        Assert.That(Text(d.C, "m_txtBirth"), Is.EqualTo("May 1"));
        Assert.That(Text(d.C, "m_txtOwnername"), Is.EqualTo("Boss"));
    }

    /// <summary>An expired maid's end date is 0x794; without the npc it is empty.</summary>
    [Test]
    [GameData]
    public void AnExpiredMaidShowsTheExpiredText()
    {
        var d = new Dlg(Maid(MaidId(), expire: Now - 1));
        Assert.That(d.C.EndDate(), Is.EqualTo(tables.Common(0x794)).And.Not.Empty);
        d.C.SetMaid(99, Uid);
        Assert.That(d.C.EndDate(), Is.Empty);
    }

    /// <summary>UserMaid mode 3 (UpdateStatus) and mode 4 (UpdateProperty) refresh the open dialog from the book.</summary>
    [Test]
    [GameData]
    public void TheBookUpdatesRefreshStatusAndProfile()
    {
        int maid = MaidId();
        var d = new Dlg(Maid(maid));
        int status = 0, property = 0;
        d.Book.StatusChanged += () => { status++; d.C.UpdateStatus(); };
        d.Book.PropertyChanged += _ => { property++; d.C.UpdateProperty(); };
        d.Book.Apply(new UserMaidPacket.Update(Maid(maid, mood: 80)));
        d.P.Tick();
        Assert.That(status, Is.EqualTo(1));
        Assert.That(Rt.ToString(d.C.Host.Get(d.C.Host.Get(d.C.Host.FindNamed("m_heart"), "textField"), "text")), Is.EqualTo("80"));
        d.Book.Apply(new UserMaidPacket.Add(Maid(maid, profile: new MaidProfile(Name: "Rin", Title: "T"))));
        d.Book.Apply(new UserMaidPacket.Property(NpcObject));
        d.P.Tick();
        Assert.That(property, Is.EqualTo(1));
        Assert.That(Text(d.C, "txtName"), Is.EqualTo("Rin"));
    }

    static object[] Fields(string name = "Rin") => new object[] { name, "Title", "May 1", "Taurus", "150", "40", "Hair", "Tea", "Rain", "Songs", "Boss", "Home" };

    /// <summary>UIObject::vfunc_47 (uimaiddialog.cpp:199, :140): the load takes the own pc's move and skill channels, the close gives
    /// them back.</summary>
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

    /// <summary>OnSave: every field passes, so box 0x79e (type 1) asks; yes sends Maid 4 with the uid, the npc and the profile.</summary>
    [Test]
    [GameData]
    public void SaveAsksThenSendsTheProfile()
    {
        var d = new Dlg(Maid(MaidId()));
        Assert.That(d.C.OnCallback("OnSave", Fields()), Is.True);
        Assert.That(d.Commons, Is.EqualTo(new[] { (0x79e, 1, "OnSave") }));
        Assert.That(d.Boxes, Is.Empty);
        Assert.That(d.C.OnMessageBox(null, 1, "OnSave"), Is.True);
        Assert.That(d.Sent, Is.Empty, "no sends on no");
        Assert.That(d.C.OnMessageBox(null, 0, "OnSave"), Is.True);
        Assert.That(d.Nexts, Is.EqualTo(2));
        var sent = (MaidProfileRequest)d.Sent.Single();
        Assert.That((sent.MaidUid, sent.NpcObjectId, sent.Profile.Name, sent.Profile.Title, sent.Profile.OwnerName, sent.Profile.BelongTo),
            Is.EqualTo((Uid, NpcObject, "Rin", "Title", "Boss", "Home")));
    }

    /// <summary>OnSave with a name over MaidNameLengthMax or an empty field: "[ label ] reason" (type 0), no box, unhandled.</summary>
    [Test]
    [GameData]
    public void SaveRefusesABadFieldWithItsLabel()
    {
        var d = new Dlg(Maid(MaidId()));
        Assert.That(d.C.OnCallback("OnSave", Fields(new string('a', tables.MaidNameLengthMax + 1))), Is.False);
        Assert.That(d.Commons, Is.Empty);
        Assert.That(d.Boxes.Single().Text, Does.StartWith($"[ {tables.Common(0x791)} ] "));
        Assert.That(d.Boxes.Single().Type, Is.EqualTo(0));
        var f = Fields(); f[6] = "";
        Assert.That(d.C.OnCallback("OnSave", f), Is.False);
        Assert.That(d.Boxes[1].Text, Does.StartWith($"[ {d.C.SpecialTitle} ] "));
        d.C.Checker = () => null;
        Assert.That(d.C.OnCallback("OnSave", Fields()), Is.False, "no checker fails every field");
    }

    /// <summary>The debug buttons send Maid 5-9 and Maid 10 only in debug mode; Tab invokes onTabKey; OnClose closes and
    /// clears the ids.</summary>
    [Test]
    [GameData]
    public void DebugButtonsTabAndClose()
    {
        var d = new Dlg(Maid(MaidId()));
        Assert.That(d.C.OnCallback("OnDebugMoodUp", Array.Empty<object>()), Is.True);
        Assert.That(d.C.OnCallback("OnDebugExtendHour", Array.Empty<object>()), Is.True);
        Assert.That(d.Sent, Is.Empty, "no debug sends outside debug mode");
        d.C.DebugMode = () => true;
        Assert.That(d.C.OnCallback("OnDebugMoodUp", Array.Empty<object>()), Is.True);
        Assert.That(d.C.OnCallback("OnDebugExtendHour", Array.Empty<object>()), Is.True);
        Assert.That(d.Sent[0], Is.EqualTo(new MaidDebugRequest(MaidDebugRequest.MoodUp, Uid)));
        Assert.That(d.Sent[1], Is.EqualTo(new MaidExpiryDebugRequest(Uid, 3600, 1)));
        Assert.That(d.C.TabKey(), Is.True);
        Assert.That(d.C.OnCallback("OnClose", Array.Empty<object>()), Is.True);
        for (int i = 0; i < 120 && !d.C.IsClosed; i++) d.P.Tick();
        Assert.That((d.C.IsClosed, d.C.NpcObjectId, d.C.MaidUid), Is.EqualTo((true, 0, 0L)));
        Assert.That(d.C.TabKey(), Is.False);
    }

    /// <summary>vfunc_43: with the talk window the dialog sits above its lower cut at the illust's x - 0x14; without, top centre.</summary>
    [Test]
    [GameData]
    public void TheDialogSitsAboveTheTalkWindow()
    {
        var d = new Dlg(Maid(MaidId()));
        var e = d.C.Host.Entity;
        int h = (int)Math.Ceiling(Rt.ToNumber(d.C.Host.Get(e, "height")));
        d.Talk = (900, 400);
        d.C.Layout(1920, 1080);
        Assert.That((Rt.ToNumber(d.C.Host.Get(e, "x")), Rt.ToNumber(d.C.Host.Get(e, "y"))), Is.EqualTo((400.0 - 0x14, 900.0 - h - 2)));
        d.Talk = (-1, 400);
        d.C.Layout(1920, 1080);
        Assert.That(Rt.ToNumber(d.C.Host.Get(e, "y")), Is.EqualTo(0));
    }

    /// <summary>The recipe list: the title (0x7c7 with the specialty), one row per recipe with its product's name and the level
    /// text, the product slots; Refresh moves it; Close drops the slots.</summary>
    [Test]
    [GameData]
    public void TheRecipeListShowsTheMaidRecipes()
    {
        int maid = MaidId();
        var c = new MaidRecipeListDialogController { Common = id => tables.Common(id) ?? "" };
        c.SetBook(maid, 100, 200);
        var (rt, p) = Load(c);
        var group = tables.MaidRecipeGroup(maid);
        Assert.That(Rt.ToString(c.Host.Get(c.Host.Get(c.Host.Entity, "m_txtTitle"), "text")), Does.Contain(tables.MaidDesc(maid).Specialty));
        var dp = c.Host.Get(c.Host.FindNamed("m_scrollList"), "dataProvider");
        Assert.That((int)Rt.ToNumber(c.Host.Get(dp, "length")), Is.EqualTo(group.Count));
        var first = c.Host.Invoke(dp, "requestItemAt", 0);
        var recipe = tables.MaidRecipe(group[0].RecipeId);
        Assert.That(Rt.ToString(c.Host.Get(first, "itemName")), Is.EqualTo(tables.ItemName(recipe.ProductItemId)));
        Assert.That((int)Rt.ToNumber(c.Host.Get(first, "recipeID")), Is.EqualTo(group[0].RecipeId));
        var keys = c.Model.ItemSlots.Keys.Where(k => k.StartsWith("MaidRecipeListDialog.")).ToList();
        Assert.That(keys, Has.Count.EqualTo(group.Count));
        Assert.That(c.Model.ItemSlots["MaidRecipeListDialog.1"].Item.ItemId, Is.EqualTo(recipe.ProductItemId));
        var e = c.Host.Entity;
        for (int i = 0; i < 60; i++) p.Tick();     // the open tween ends at the laid-out position
        Assert.That((Rt.ToNumber(c.Host.Get(e, "x")), Rt.ToNumber(c.Host.Get(e, "y"))), Is.EqualTo((100.0, 200.0)));
        c.SetBook(maid, 300, 50);
        c.Refresh();
        Assert.That((Rt.ToNumber(c.Host.Get(e, "x")), Rt.ToNumber(c.Host.Get(e, "y"))), Is.EqualTo((300.0, 50.0)));
        Assert.That(c.OnCallback("OnSelectedList", new object[] { 1 }), Is.False, "the client leaves it unanswered");
        Assert.That(c.OnCallback("OnClose", Array.Empty<object>()), Is.True);
        Assert.That(c.Model.ItemSlots.Keys.Any(k => k.StartsWith("MaidRecipeListDialog.")), Is.False);
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The maid book: field maids first, then the user's (CNpc::GetMaid); a field clear keeps the user's.</summary>
    [Test]
    public void TheBookFindsFieldMaidsBeforeTheUsers()
    {
        var b = new MaidBook();
        var user = Maid(1, mood: 1);
        var field = Maid(1, mood: 2);
        b.Apply(new UserMaidPacket.List(new[] { user }));
        Assert.That(b.Find(Uid), Is.SameAs(user));
        b.Apply(new FieldMaidPacket.Add(field));
        Assert.That(b.Find(Uid), Is.SameAs(field));
        b.ClearField();
        Assert.That(b.Find(Uid), Is.SameAs(user));
        b.Apply(new UserMaidPacket.Remove(Uid));
        Assert.That(b.Find(Uid), Is.Null);
        Assert.That(b.Find(0), Is.Null);
    }
}
