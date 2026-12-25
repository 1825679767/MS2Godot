using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Maple2.PacketLib.Tools;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net;
using Ms2.Net.Wire;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UIUGCHousingPointDialog (uiugchousingpointdialog.cpp, UI 0x4f28): the reward claim (OnRewardItem @0x140faefe0), the
/// leisure button (vfunc_28 @0x140fadfd0), the info, list and place members (RefreshInfo @0x140fae1d0, RefreshList
/// @0x140fae5d0, vfunc_84 @0x140fae9e0), the point sums (FUN_1410d4fa0 / FUN_1410d50c0), the place tests (FUN_1410d27c0),
/// the grade and point tables (masteryinteriortable.cpp) and the movie on the restored data (MS2_DATA) and the GMS2 data
/// (MS2_GMS2_DATA).
/// </summary>
[DataFixture]
public class HousingPointDialogTests
{
    static XDocument X(string s) => XDocument.Parse(s);

    static CubeInteriorTable Interiors() => new(X(
        "<ms2><list categoryIndex='7' housingBonusCount='3' housingBonusPoint='10'/>" +
        "<list categoryIndex='2' housingBonusCount='1' housingBonusPoint='5'/>" +
        "<list categoryIndex='4'/></ms2>"));

    static MasteryInteriorTable Mastery() => new(
        X("<ms2><masteryUGCHousing><v grade='1' value='100'/><v grade='2' value='300'/></masteryUGCHousing></ms2>"),
        X("<ms2><v housingPoint='5' individualDropBoxId='901' icon='a.png' stringKey='s_a'/>" +
          "<v housingPoint='15' individualDropBoxId='902' icon='b.png' stringKey='s_b'/></ms2>"));

    sealed class Rig
    {
        public readonly List<IOutPacket> Sent = new();
        public readonly List<(int, int)> Triggers = new();
        public readonly List<string> Mastery = new();
        public bool Taken, ModeOne, MasteryOpen;
        public readonly Dictionary<int, int> Counts = new();
        public readonly HousingPointDialogController C;
        public Rig()
        {
            C = new HousingPointDialogController
            {
                Grade = () => 1,
                Exp = () => 50,
                TakenToday = () => Taken,
                PlotModeOne = () => ModeOne,
                Mastery = HousingPointDialogTests.Mastery,
                Interiors = HousingPointDialogTests.Interiors,
                CategoryCount = cat => Counts.TryGetValue(cat, out int n) ? n : 0,
                PlaceCount = mode => (mode, mode * 10),
                CategoryName = cat => "cat" + cat,
                Common = id => id switch { 0x6fe => "grade {0}", 0x701 => "npc {0}/{1}", 0x702 => "portal {0}/{1}", _ => "c" + id.ToString("x") },
                CommonByKey = k => k == "s_mainplayinfo_installnpc_count" ? "install {0}/{1}" : k,
                TextByKey = k => "desc:" + k,
                Send = Sent.Add,
                GuideTrigger = (t, a) => Triggers.Add((t, a)),
                MasteryOpen = () => MasteryOpen,
                OpenMastery = (tab, type) => Mastery.Add($"open {tab} {type}"),
                CloseMastery = () => Mastery.Add("close"),
            };
        }
    }

    /// <summary>uiservice.cpp:728 and :759-765: bTab2 is FUN_1410c3600(2) (the plot in mode 2), so the open list takes the
    /// window in modes 0 and 1 only; mode 3 takes the resize window and mode 2 neither.</summary>
    [Test]
    public void OpensOnEntryOnlyOutsidePlotModesTwoAndThree()
    {
        Assert.That(HousingPointDialogController.OpensOnEntry(0), Is.True);
        Assert.That(HousingPointDialogController.OpensOnEntry(1), Is.True);
        Assert.That(HousingPointDialogController.OpensOnEntry(2), Is.False);
        Assert.That(HousingPointDialogController.OpensOnEntry(3), Is.False);
    }

    [Test]
    public void TheRewardIsClaimedWithRequestCube28OnlyWhileNotTakenToday()
    {
        var r = new Rig { Taken = true };
        Assert.That(r.C.OnCallback("OnRewardItem", []), Is.True, "answered when taken too");
        Assert.That((r.Sent.Count, r.Triggers.Count), Is.EqualTo((0, 0)));
        r.Taken = false;
        Assert.That(r.C.OnCallback("onrewarditem", []), Is.True);
        Assert.That(r.Sent.Single(), Is.EqualTo(new HousingRewardRequest()));
        Assert.That(r.Triggers.Single(), Is.EqualTo((0x1b, 2)));
        var w = new ByteWriter();
        r.Sent[0].Write(w);
        Assert.That((r.Sent[0].Op, w.Buffer.AsSpan(0, w.Length).ToArray()), Is.EqualTo((Outbound.RequestCube, new byte[] { 0x28 })));
    }

    [Test]
    public void TheLeisureButtonTogglesTheMasteryHousingTab()
    {
        var r = new Rig();
        Assert.That(r.C.OnCallback("OnOpenLeisureGroup", []), Is.True);
        r.MasteryOpen = true;
        Assert.That(r.C.OnCallback("onOpenLeisureGroup", []), Is.True);
        Assert.That(r.Mastery, Is.EqualTo(new[] { "open 2 8", "close" }));
        Assert.That(r.C.OnCallback("OnOther", []), Is.False);
    }

    [Test]
    public void TheResizeButtonsOfTheBaseAreStillAnswered()
    {
        var r = new Rig();
        foreach (string cb in new[] { "OnShrinkArea", "OnShrinkHeight", "OnExtensionArea", "OnExtensionHeight" })
            Assert.That(r.C.OnCallback(cb, []), Is.True, cb);
    }

    [Test]
    public void ThePointSumsTheReachedBonusCategoriesAndTheMaxSumsEvery()
    {
        var r = new Rig();
        Assert.That((r.C.Point(), r.C.MaxPoint()), Is.EqualTo((0L, 15L)), "the plain row is no bonus");
        r.Counts[2] = 1;
        Assert.That(r.C.Point(), Is.EqualTo(5L));
        r.Counts[7] = 2;
        Assert.That(r.C.Point(), Is.EqualTo(5L), "2 of 3: not reached");
        r.Counts[7] = 4;
        Assert.That(r.C.Point(), Is.EqualTo(15L));
    }

    [Test]
    public void TheRewardNeedsADropBoxNotTakenAndNotPlotModeOne()
    {
        var r = new Rig();
        Assert.That(r.C.CanReceiveReward(), Is.False, "0 points: no drop box");
        r.Counts[2] = 1;
        Assert.That(r.C.CanReceiveReward(), Is.True);
        r.ModeOne = true;
        Assert.That(r.C.CanReceiveReward(), Is.False, "plot mode 1");
        r.ModeOne = false; r.Taken = true;
        Assert.That(r.C.CanReceiveReward(), Is.False, "taken today");
    }

    [Test]
    public void TheInfoMembersCarryTheGradeTheNextExpAndThePointReward()
    {
        var r = new Rig();
        r.Counts[2] = 1;
        var m = r.C.InfoMembers().ToDictionary(x => x.Key, x => x.Value);
        Assert.That(m["interiorLevel"], Is.EqualTo(1));
        Assert.That(m["interiorTitle"], Is.EqualTo("grade 1"));
        Assert.That(m["interiorExp"], Is.EqualTo(50.0));
        Assert.That((m["interiorPoint"], m["interiorMaxPoint"]), Is.EqualTo((5.0, 15.0)));
        Assert.That((m["interiorMaster"], m["receiveItem"]), Is.EqualTo((false, true)));
        Assert.That(m["interiorMaxExp"], Is.EqualTo(300u), "grade 2's value");
        Assert.That((m["iconPath"], m["itemDesc"]), Is.EqualTo(("a.png", "desc:s_a")));

        var top = new Rig();
        top.C.Grade = () => 2;
        var t = top.C.InfoMembers().ToDictionary(x => x.Key, x => x.Value);
        Assert.That(t["interiorMaster"], Is.EqualTo(true), "MaxGrade 2 < 3");
        Assert.That(t.ContainsKey("interiorMaxExp") || t.ContainsKey("iconPath"), Is.False, "no grade 3 row, 0 points");
    }

    [Test]
    public void TheListRowsFollowTheAtlMapOrder()
    {
        var r = new Rig();
        r.Counts[7] = 3;
        var rows = r.C.ListRows();
        var order = Ms2.Quest.FieldMeta.AtlMapOrder(new[] { 7, 2 });
        Assert.That(rows.Select(x => x.Name), Is.EqualTo(order.Select(c => "cat" + c)));
        Assert.That(rows.Single(x => x.Name == "cat7"), Is.EqualTo(("cat7", "3/3", "+10", true)));
        Assert.That(rows.Single(x => x.Name == "cat2"), Is.EqualTo(("cat2", "0/1", "+5", false)));
    }

    [Test]
    public void ThePlaceTextHasTheNpcPortalAndInstallLines()
    {
        var r = new Rig();
        Assert.That(r.C.PlaceText(), Is.EqualTo("npc 1/10\nportal 2/20\ninstall 4/40\n"));
    }

    [Test]
    public void ThePlaceKindAndLimitFollowTheMode()
    {
        var maid = new ItemData { Type = 6, Subtype = 7, Param2 = 11000001 };
        var plain = new ItemData();
        ObjectData.FunctionCube Fc(int control, int ui = 0, bool on = true) => new() { Enabled = on, ControlType = control, UiFunction = ui };
        Assert.That(HousingPointDialogController.PlaceKind(1, maid, Fc(4)), Is.True);
        Assert.That(HousingPointDialogController.PlaceKind(1, maid, Fc(0xb)), Is.True);
        Assert.That(HousingPointDialogController.PlaceKind(1, plain, Fc(4)), Is.False, "no maid id");
        Assert.That(HousingPointDialogController.PlaceKind(1, maid, Fc(4, on: false)), Is.False, "no function cube");
        Assert.That(HousingPointDialogController.PlaceKind(2, plain, Fc(3, 1)), Is.True);
        Assert.That(HousingPointDialogController.PlaceKind(2, plain, Fc(3, 2)), Is.False);
        Assert.That(HousingPointDialogController.PlaceKind(4, plain, Fc(0xb)), Is.True);
        Assert.That(HousingPointDialogController.PlaceKind(4, plain, Fc(4)), Is.False);
        Assert.That(HousingPointDialogController.PlaceKind(4, plain, null), Is.False);

        var t = new UgcMapTable(new Dictionary<int, XDocument>
        {
            [5] = X("<ugcmap><group no='1' installableBuildingCount='9' maidCount='2' triggerCount='3' installNpcCount='4'/></ugcmap>"),
        });
        var g = t.GroupOf(5, 1);
        Assert.That(new[] { 0, 1, 2, 4, 3 }.Select(m => HousingPointDialogController.PlaceLimit(m, g)), Is.EqualTo(new[] { 9, 2, 3, 4, 0 }));
        Assert.That(HousingPointDialogController.PlaceLimit(1, null), Is.EqualTo(0));
    }

    [Test]
    public void TheTablesKeyTheGradeAndTheLargestPointNotAbove()
    {
        var t = Mastery();
        Assert.That((t.MaxGrade, t.GradeCount, t.RewardCount), Is.EqualTo((2, 2, 2)));
        Assert.That((t.Value(1), t.Value(3)), Is.EqualTo(((uint?)100, (uint?)null)));
        Assert.That(new long[] { 0, 4, 5, 14, 15, 99 }.Select(t.DropBox), Is.EqualTo(new uint[] { 0, 0, 901, 901, 902, 902 }));
        var bad = new MasteryInteriorTable(
            X("<ms2><masteryUGCHousing><v grade='1' value='1'/><v grade='2' value='2' rewardJobItemID='1,2' rewardJobItemRank='1'/>" +
              "<v grade='3' value='3'/></masteryUGCHousing></ms2>"), null);
        Assert.That((bad.GradeCount, bad.MaxGrade), Is.EqualTo((1, 1)), "a list length mismatch ends the load");
        var c = Interiors();
        Assert.That(c.BonusCategories, Is.EqualTo(new[] { 7, 2 }));
        Assert.That((c.Bonus(7), c.Bonus(4)), Is.EqualTo((((uint, uint)?)(3u, 10u), ((uint, uint)?)null)));
    }

    // ---- the data and the movie -------------------------------------------------------------------------------------------------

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

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheRealTablesOpenAndTheMovieTakesEveryBuildCall(string set)
    {
        var (packs, src) = Data();
        var tables = new GameTables(packs, "en");
        var mastery = new MasteryInteriorTable(packs);
        Assert.That((mastery.MaxGrade, mastery.RewardCount), Is.Not.EqualTo((0, 0)), "masteryugchousing / ugchousingpointreward");
        Assert.That(mastery.Value(1), Is.Not.Null, "grade 1");
        var interiors = tables.CubeInteriors;
        Assert.That(interiors?.BonusCategories, Is.Not.Empty, "bonus categories");
        int top = interiors.BonusCategories[0];
        var sent = new List<IOutPacket>();
        var triggers = new List<(int, int)>();
        var c = new HousingPointDialogController
        {
            Grade = () => 1, Exp = () => 10, TakenToday = () => false, Mastery = () => mastery, Interiors = () => interiors,
            CategoryCount = cat => cat == top ? 999 : 0, PlaceCount = m => (m, 10), OwnsHouse = () => true,
            CategoryName = tables.UgcCubeCategoryName, Send = sent.Add, Area = () => 1, Height = () => 1,
            GuideTrigger = (t, a) => triggers.Add((t, a)),
        };
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        foreach (string f in new[] { "buildInteriorInfo", "buildInteriorList", "buildInteriorExtension" })
            Assert.That(host.Has(host.Entity, f), Is.True, f);
        Assert.That(c.Point(), Is.GreaterThan(0));
        // UIHomeResizeDialog::vfunc_43 @0x140c2bdb0, which this window does not override
        Assert.That(Convert.ToDouble(host.Get(host.Entity, "y")), Is.EqualTo(34), "the resize window's place");
        c.OnCubesChanged();
        for (int i = 0; i < 10; i++) p.Tick();
        Assert.That(rt.Errors, Is.Empty, "the three builds run without an error");
        // RefreshInfo's AddTrigger(0x1b, 1) with a reward to take (uiugchousingpointdialog.cpp:275-276)
        Assert.That(triggers, Is.Not.Empty.And.All.EqualTo((HousingPointDialogController.GuideTriggerType, 1)));
        triggers.Clear();
        Assert.That(c.OnCallback("OnRewardItem", []), Is.True);
        Assert.That(sent.Single(), Is.EqualTo(new HousingRewardRequest()));
        Assert.That(triggers, Is.EqualTo(new[] { (HousingPointDialogController.GuideTriggerType, 2) }), "OnRewardItem's (:361)");
        Assert.That(c.OnCallback("OnOpenLeisureGroup", []), Is.True);
    }

    /// <summary>The place tab's shrink button is off while making the home smaller is shut down (uiugchousingpointdialog.cpp:350).</summary>
    [Test]
    [GameData]
    public void ShrinkingIsOffWhileItsContentIsShutDown()
    {
        var (packs, src) = Data();
        var c = new HousingPointDialogController { FeatureEnabled = id => id == HomeResizeDialogController.ShrinkFeature };
        bool shut = false;
        var model = new UiModel(new GameTables(packs, "en")) { HasLocalPlayer = true, ContentShutdown = id => shut && id == 99 };
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        Assert.That(c.ShrinkEnabled, Is.True);
        shut = true;
        c.Refresh();
        Assert.That(c.ShrinkEnabled, Is.False);
    }

    // ---- the mastery dialog's housing tab (main tab 2) ----------------------------------------------------------------------

    [Test]
    public void TheGradeItemsAndTheClaimableGradesFollowTheJobAndTheTakenList()
    {
        var t = new MasteryInteriorTable(
            X("<ms2><masteryUGCHousing><v grade='1' value='1' rewardJobItemID='100,0' rewardJobItemRank='1,1' rewardJobItemCount='2,3'/>" +
              "<v grade='2' value='2' rewardJobItemID='200' rewardJobItemRank='3' rewardJobItemCount='1'/>" +
              "<v grade='3' value='3'/></masteryUGCHousing></ms2>"), null);
        Assert.That(t.Items(1), Is.EqualTo(new[] { new MasteryInteriorTable.GradeItem(100, 1, 2), new MasteryInteriorTable.GradeItem(0, 1, 3) }));
        Assert.That((t.Items(3).Count, t.Items(4).Count), Is.EqualTo((0, 0)));
        var forAll = new ItemData();
        var knight = new ItemData();
        knight.RecommendJobs.Add(10);
        var items = new Dictionary<int, ItemData> { [100] = forAll, [200] = knight };
        var h = new HousingState();
        h.Apply(new ResponseCubeHousingGrade(true, 0, 3, 0, []));
        Assert.That(h.ClaimableGrades(t, id => items.GetValueOrDefault(id), 1), Is.EqualTo(2), "job 1 counts as 10");
        Assert.That(h.ClaimableGrades(t, id => items.GetValueOrDefault(id), 20), Is.EqualTo(1), "grade 2 recommends job 10 only");
        h.Apply(new ResponseCubeHousingGrade(true, 0, 3, 0, [1]));
        Assert.That(h.ClaimableGrades(t, id => items.GetValueOrDefault(id), 10), Is.EqualTo(1), "grade 1 taken");
        h.Apply(new ResponseCubeHousingGrade(true, 0, 1, 0, []));
        Assert.That(h.ClaimableGrades(t, id => items.GetValueOrDefault(id), 10), Is.EqualTo(1), "only up to the own grade");
        Assert.That(h.ClaimableGrades(null, id => null, 10), Is.EqualTo(0));
    }

    [Test]
    public void TheHousingGradeRewardIsRequestCube29WithTheGradeByte()
    {
        var w = new ByteWriter();
        var m = new HousingGradeRewardRequest(7);
        m.Write(w);
        Assert.That((m.Op, w.Buffer.AsSpan(0, w.Length).ToArray()), Is.EqualTo((Outbound.RequestCube, new byte[] { 0x29, 7 })));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheMasteryHousingTabListsTheHousingLabelAndItsReceiveSendsTheGrade(string set)
    {
        var (packs, src) = Data();
        var tables = new GameTables(packs, "en");
        var model = new UiModel(tables) { HasLocalPlayer = true };
        int claim = 2;
        var c = new MasteryController { Table = tables.MasteryRecipes, Data = new MasteryData(), HousingClaimable = () => claim };
        var housing = new List<byte>();
        var other = new List<int>();
        c.SendHousingReward += housing.Add;
        c.SendReward += other.Add;
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        var tab = h.Child("m_mainTab");
        var sub = h.Child("m_subTab");
        h.Invoke(tab, "setSelectedButtonByIndex", 2);
        Assert.That(c.MainTabIndex(), Is.EqualTo(2));
        c.UpdateSubTabs();
        var dp = h.Get(sub, "dataProvider");
        bool taming = model.IsFeatureEnabled(0x8d);
        Assert.That(Rt.ToInt32(h.Get(dp, "length")), Is.EqualTo(taming ? 2 : 1), "the housing label, then type 0xb with feature 0x8d");
        string label = Rt.ToString(h.Get(h.Invoke(dp, "requestItemAt", 0), "label"));
        Assert.That(label, Does.Contain(tables.Common("s_mastery_housing")));
        Assert.That(label, Does.Contain("2"), "the claimable housing grade count");

        h.Set(sub, "selectedIndex", 0);
        Assert.That(c.OnCallback("onReceiveItem", new object[] { 5 }), Is.True);
        Assert.That((housing.Single(), other.Count), Is.EqualTo(((byte)5, 0)), "the housing sub-tab sends RequestCube 0x29");
        if (taming)
        {
            h.Set(sub, "selectedIndex", 1);
            c.OnCallback("onReceiveItem", new object[] { 77 });
            Assert.That((housing.Count, other.Single()), Is.EqualTo((1, 77)), "type 0xb's sub-tab sends Mastery mode 1");
        }
        h.Invoke(tab, "setSelectedButtonByIndex", 0);
        c.OnCallback("onReceiveItem", new object[] { 9 });
        Assert.That(housing, Has.Count.EqualTo(1), "tab 0 never sends the housing claim");
        claim = 0;
        h.Invoke(tab, "setSelectedButtonByIndex", 2);
        c.UpdateSubTabs();
        dp = h.Get(sub, "dataProvider");
        Assert.That(Rt.ToString(h.Get(h.Invoke(dp, "requestItemAt", 0), "label")), Is.EqualTo(tables.Common("s_mastery_housing")));
        foreach (var e in rt.Errors) TestContext.WriteLine("  error: " + e);
    }
}
