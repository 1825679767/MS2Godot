using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>UIHomeInfoDialog (uihomeinfodialog.cpp) on its movie (needs MS2_DATA): the fill from the server's values, the helper
/// list, the bank / doctor cooldowns, and the refused budget, vote, bank and doctor requests (nothing sent, nothing changed).</summary>
[DataFixture]
public class HomeInfoDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    // the calling fixture's source (others open windows through this class too)
    static MovieSource src => TestData.Movies(packs);
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    const long Own = 42, Other = 77;

    static void Setup()
    {
        var d = DataSets.Dir();
        packs ??= TestData.Packs(d);
        tables ??= GameTables.Shared(packs, "en");
    }

    internal sealed class Env : IHomeInfoHost
    {
        public bool HasLocalPlayer { get; set; } = true;
        public bool InHomeField { get; set; } = true;
        public long OwnAccount { get; set; } = Own;
        public CubeMapInfo CubeMap { get; set; }
        public bool InCubeMode { get; set; }
        public bool InOwnersHouse { get; set; } = true;
        public bool VoteDoneToday { get; set; }
        public readonly HashSet<int> Features = new() { 0x3e };
        public bool Feature(int id) => Features.Contains(id);
        public bool FeatureFlag(int id) => false;
        public bool BlueprintAvailable { get; set; }
        public readonly Dictionary<long, string> InField = new();
        public string FieldCharacterName(long id) => InField.TryGetValue(id, out var n) ? n : null;
        public string AddressText { get; set; } = "Addr";
        public int CurrentChannel { get; set; } = 3;
        public HomeCooldowns Cooldowns { get; } = new();
        public long ServerTime { get; set; } = 10_000;
        public long WalletMeso { get; set; } = 1000;
        public long WalletMerat { get; set; } = 50;
        public long StoreDepositMax { get; set; } = 1_000_000_000;
        public readonly List<IOutPacket> Sent = new();
        public readonly List<int> Notices = new();
        public readonly List<string> Calls = new();
        public void Send(IOutPacket p) => Sent.Add(p);
        public void OpenDialog(int id) => Calls.Add("open " + id.ToString("x"));
        public void ToggleDialog(int id) => Calls.Add("toggle " + id.ToString("x"));
        public void LeaveHome() => Calls.Add("leave");
        public void EnterCraftMode() => Calls.Add("craft on");
        public void SendCraftModeOff() => Calls.Add("craft off");
        public void CallBank() => Calls.Add("bank");
        public void CallDoctor() => Calls.Add("doctor");
        public void Notice(int id) => Notices.Add(id);
    }

    sealed class Dlg(IHomeInfoHost h) : HomeInfoDialogController(h)
    {
        public int Closed;
        public override void Close() => Closed++;
    }

    static CubeMapInfo House(long owner, string message = "Welcome", byte plotMode = 0)
    {
        var info = new CubeMapInfo();
        info.Apply(new LoadUgcMap(2, 1, new UgcMapHome(owner, "Home", message, 0, 4, 12, 0, 0, plotMode, 10, 5, 0, 0, 0,
            Array.Empty<(bool, byte)>(), Array.Empty<UgcMapLayout>(), Array.Empty<UgcMapLayout>())));
        return info;
    }

    static string Common(int id) => id == 0x25 ? "{0}/{1}" : "c" + id.ToString("x");

    static (Dlg c, Env e, List<MessageBoxData> boxes) Open(Env e = null)
    {
        Setup();
        e ??= new Env { CubeMap = House(Own) };
        var boxes = new List<MessageBoxData>();
        var c = new Dlg(e) { Str = k => "<" + k + ">{0}", Common = Common, ShowBox = boxes.Add };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, new UiModel(tables));
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors) + " missing: " + string.Join("; ", rt.Missing.Keys));
        for (int i = 0; i < 5; i++) p.Tick();
        return (c, e, boxes);
    }

    static object Panel(HomeInfoDialogController c) => c.Host.Child("m_homeInfoPanel");
    static object PanelChild(HomeInfoDialogController c, string name) => c.Host.Child(name, Panel(c));
    static object Conv(HomeInfoDialogController c) => PanelChild(c, "m_homeConvenientPanel");
    static string Text(HomeInfoDialogController c, object o, string prop = "text") => Rt.ToString(c.Host.Get(o, prop));
    static double Num(HomeInfoDialogController c, object o, string prop) => Rt.ToNumber(c.Host.Get(o, prop));

    [GameData]
    [Test]
    public void TheFillShowsTheServersValues()
    {
        var e = new Env { CubeMap = House(Own) };
        e.CubeMap.SetBalance(1_234_567, 89);
        var (c, _, _) = Open(e);
        Assert.That(c.Closed, Is.Zero);
        Assert.That(Text(c, PanelChild(c, "m_notice")), Is.EqualTo("Welcome"));
        Assert.That(Text(c, PanelChild(c, "m_address")), Is.EqualTo("Addr"));
        Assert.That(Text(c, PanelChild(c, "m_constructScore")), Is.EqualTo("4/12"));
        var conv = Conv(c);
        Assert.That(Text(c, c.Host.Child("m_balanceMeso", conv), "text"), Is.EqualTo("1,234,567"));
        Assert.That(Text(c, c.Host.Child("m_balanceMerat", conv), "text"), Is.EqualTo("89"));
        Assert.That(Rt.ToBoolean(c.Host.Get(c.Host.Child("m_balance", conv), "visible")), Is.True);     // the owner's budget button
        var channel = c.Host.Child("m_channel");
        Assert.That(Num(c, c.Host.Get(channel, "dataProvider"), "length"), Is.EqualTo(1));
        Assert.That(Rt.ToBoolean(c.Host.Get(channel, "enabled")), Is.False);
    }

    [GameData]
    [Test]
    public void AnEmptyNoticeShowsTheCommonTextAndAVisitorSeesNoBudgetButton()
    {
        var (c, _, _) = Open(new Env { CubeMap = House(Other, "") });
        Assert.That(Text(c, PanelChild(c, "m_notice")), Is.EqualTo("c574"));
        Assert.That(Rt.ToBoolean(c.Host.Get(c.Host.Child("m_balance", Conv(c)), "visible")), Is.False);
    }

    [GameData]
    [Test]
    public void OutsideAHomeFieldTheDialogCloses()
    {
        var (c, _, _) = Open(new Env { CubeMap = House(Own), InHomeField = false });
        Assert.That(c.Closed, Is.EqualTo(1));
    }

    [GameData]
    [Test]
    public void TheHelperListShowsOnlyHelpersInTheField()
    {
        var e = new Env { CubeMap = House(Own) };
        e.CubeMap.AddHelper(30); e.CubeMap.AddHelper(10); e.CubeMap.AddHelper(20);
        e.InField[10] = "Ann"; e.InField[30] = "Cid";                          // 20 is not in the field
        var (c, _, _) = Open(e);
        Assert.That(c.HelperRows(), Is.EqualTo(new[] { "Ann", "Cid" }));
        var list = c.Host.Child("m_scrollingList", Conv(c));
        var dp = c.Host.Get(list, "dataProvider");
        Assert.That(Num(c, dp, "length"), Is.EqualTo(2));
        Assert.That(Rt.ToString(c.Host.Get(c.Host.Invoke(dp, "requestItemAt", 0), "charName")), Is.EqualTo("Ann"));
        e.CubeMap.RemoveHelper(10);
        c.UpdateHelpers();
        Assert.That(Num(c, dp, "length"), Is.EqualTo(1));
    }

    [GameData]
    [Test]
    public void WithNoHelpersThePanelShowsOnlyInAnOwnersHouse()
    {
        var (c, e, _) = Open(new Env { CubeMap = House(Own), InOwnersHouse = false });
        Assert.That(Rt.ToBoolean(c.Host.Get(Conv(c), "visible")), Is.False);
        e.InOwnersHouse = true;
        c.UpdateHelpers();
        Assert.That(Rt.ToBoolean(c.Host.Get(Conv(c), "visible")), Is.True);
    }

    [GameData]
    [Test]
    public void TheCooldownButtonsGetTheServersTimes()
    {
        var e = new Env { CubeMap = House(Own) };
        e.Cooldowns.Seed(e.ServerTime - 12, 0);                                // bank 18 s left, doctor never used
        var (c, _, _) = Open(e);
        var bank = PanelChild(c, "m_bank");
        var doctor = PanelChild(c, "m_doctor");
        // the button's cooldown fields are not public; its remainTime getter counts down from onCooldownStart's first value
        Assert.That(Num(c, bank, "remainTime"), Is.EqualTo(18).Within(1));
        Assert.That(Num(c, doctor, "remainTime"), Is.Zero);
    }

    [GameData]
    [Test]
    public void AVisitorGetsNoCooldown()
    {
        var e = new Env { CubeMap = House(Other) };
        e.Cooldowns.Seed(e.ServerTime - 12, e.ServerTime - 12);
        var (c, _, _) = Open(e);
        Assert.That(Num(c, PanelChild(c, "m_bank"), "remainTime"), Is.Zero);
    }

    /// <summary>OnHomeBank / OnHomeDoctor (scenestategame.cpp:6547-6576): the reply starts only its own button at the whole cooltime,
    /// whoever owns the home and whatever the local estimate of the server time says.</summary>
    [GameData]
    [Test]
    public void TheServersCallReplyStartsItsButtonAtTheWholeCooltime()
    {
        var e = new Env { CubeMap = House(Other) };
        var (c, _, _) = Open(e);
        e.Cooldowns.SetBank(e.ServerTime + 4);                                 // the reply's time is ahead of the local estimate
        c.StartBankCooldown((uint)e.Cooldowns.BankCooltimeMs);
        Assert.That(Num(c, PanelChild(c, "m_bank"), "remainTime"), Is.EqualTo(30).Within(1));
        Assert.That(Num(c, PanelChild(c, "m_doctor"), "remainTime"), Is.Zero);
        c.StartDoctorCooldown((uint)e.Cooldowns.DoctorCooltimeMs);
        Assert.That(Num(c, PanelChild(c, "m_doctor"), "remainTime"), Is.EqualTo(30).Within(1));
        Assert.That(e.Sent, Is.Empty);
    }

    [GameData]
    [Test]
    public void BankAndDoctorWaitForTheCooldown()
    {
        var (c, e, _) = Open();
        e.Cooldowns.SetBank(e.ServerTime - 5);
        e.Cooldowns.SetDoctor(e.ServerTime - 29);
        c.OnCallback("OnBank", []);
        c.OnCallback("ondoctor", []);
        Assert.That(e.Calls, Is.Empty);
        Assert.That(e.Sent, Is.Empty);
        e.ServerTime += 1;                                                     // doctor: elapsed == limit gives 0 left
        c.OnCallback("OnDoctor", []);
        Assert.That(e.Calls, Is.EqualTo(new[] { "doctor" }));
        e.ServerTime += 25;
        c.OnCallback("OnBank", []);
        Assert.That(e.Calls, Is.EqualTo(new[] { "doctor", "bank" }));
        e.HasLocalPlayer = false;
        c.OnCallback("OnBank", []);
        c.OnCallback("OnDoctor", []);
        Assert.That(e.Calls.Count, Is.EqualTo(2));
    }

    static MessageBoxData Answer(string tag) => new MessageBoxData(8) { ClickedTag = tag };

    [GameData]
    [Test]
    public void TheBudgetBoxTakesTheGroupedDepositLength()
    {
        var (c, _, boxes) = Open();
        c.OnCallback("OnBalance", []);
        Assert.That(boxes.Count, Is.EqualTo(1));
        Assert.That((boxes[0].Type, boxes[0].Msg, boxes[0].InputType, boxes[0].InputMaxChars), Is.EqualTo((8, "cbb9", 1, 13)));
    }

    [GameData]
    [TestCase(1000L, 50L)]
    [TestCase(0L, 0L)]
    public void AValidBudgetSendsAndTheBalanceWaitsForTheServer(long meso, long merat)
    {
        var e = new Env { CubeMap = House(Own) };
        e.CubeMap.SetBalance(7, 3);
        var (c, _, _) = Open(e);
        Assert.That(c.OnBudgetAnswer(0, Answer(AchieveTexts.Group(meso) + ":" + merat)), Is.True);
        Assert.That(e.Sent, Is.EqualTo(new IOutPacket[] { new HomeBudgetRequest(meso, merat) }));
        Assert.That((e.CubeMap.BalanceMeso, e.CubeMap.BalanceMerat), Is.EqualTo((7L, 3L)));
        Assert.That(e.Notices, Is.Empty);
    }

    [GameData]
    [TestCase(0, "1001:1", new[] { 0xcb0 })]
    [TestCase(0, "1:51", new[] { 0xcb1 })]
    [TestCase(0, "2,000:99", new[] { 0xcb0, 0xcb1 })]
    [TestCase(0, "100", new int[0])]
    [TestCase(0, "1:2:3", new int[0])]
    [TestCase(0, "", new int[0])]
    [TestCase(1, "10:1", new int[0])]
    public void ARefusedBudgetSendsNothingAndChangesNothing(int button, string input, int[] notices)
    {
        var e = new Env { CubeMap = House(Own) };
        e.CubeMap.SetBalance(7, 3);
        var (c, _, _) = Open(e);
        Assert.That(c.OnBudgetAnswer(button, Answer(input)), Is.True);
        Assert.That(e.Sent, Is.Empty);
        Assert.That(e.Notices, Is.EqualTo(notices));
        Assert.That((e.CubeMap.BalanceMeso, e.CubeMap.BalanceMerat, e.WalletMeso, e.WalletMerat), Is.EqualTo((7L, 3L, 1000L, 50L)));
        Assert.That(Text(c, c.Host.Child("m_balanceMeso", Conv(c)), "text"), Is.EqualTo("7"));
    }

    [GameData]
    [Test]
    public void AVoteAlreadyGivenTodayIsRefused()
    {
        var (c, e, boxes) = Open(new Env { CubeMap = House(Other), VoteDoneToday = true });
        Assert.That(c.OnCallback("OnRecommend", []), Is.False);
        Assert.That(boxes.Select(b => (b.Type, b.Msg, b.Extra)), Is.EqualTo(new[] { (0, "c6df", "") }));
        Assert.That(e.Sent, Is.Empty);
        Assert.That(Rt.ToBoolean(c.Host.Get(PanelChild(c, "m_recommend"), "enabled")), Is.False);
    }

    [GameData]
    [Test]
    public void AVoteOnAnotherHomeAsksFirst()
    {
        var (c, e, boxes) = Open(new Env { CubeMap = House(Other) });
        Assert.That(c.OnCallback("OnRecommend", []), Is.True);
        Assert.That(boxes.Select(b => (b.Type, b.Msg, b.Extra)), Is.EqualTo(new[] { (1, "cb14", MessageBoxController.ConfirmCommendTag) }));
        Assert.That(e.Sent, Is.Empty);                                         // the box's yes sends
    }

    [GameData]
    [Test]
    public void NoVoteOnTheOwnHome()
    {
        var (c, e, boxes) = Open();
        Assert.That(c.OnCallback("OnRecommend", []), Is.False);
        Assert.That(boxes, Is.Empty);
        Assert.That(e.Sent, Is.Empty);
        Assert.That(c.OnCallback("OnReport", []), Is.False);
    }

    [Test]
    public void TheConfirmBoxSendsTheVoteOnlyOnYes()
    {
        int votes = 0;
        var boxes = new MessageBoxController { SendHomeVote = () => votes++ };
        Assert.That(boxes.HandlePlainTag(1, MessageBoxController.ConfirmCommendTag), Is.True);
        Assert.That(votes, Is.Zero);
        Assert.That(boxes.HandlePlainTag(0, MessageBoxController.ConfirmCommendTag), Is.True);
        Assert.That(votes, Is.EqualTo(1));
    }

    [GameData]
    [Test]
    public void RemoveUserNeedsAName()
    {
        var (c, e, _) = Open();
        Assert.That(c.OnCallback("OnRemoveUser", []), Is.True);
        Assert.That(e.Sent, Is.Empty);
        c.OnCallback("OnRemoveUser", ["Ann"]);
        Assert.That(e.Sent, Is.EqualTo(new IOutPacket[] { new HomeHelperRemoveRequest("Ann") }));
    }

    [GameData]
    [Test]
    public void TheButtonsReachTheirDialogs()
    {
        var (c, e, _) = Open();
        c.OnCallback("OnNoticeModify", []);
        c.OnCallback("OnVisitorsBook", []);
        c.OnCallback("OnConstruct", []);
        e.InCubeMode = true;
        c.OnCallback("OnConstruct", []);
        c.OnCallback("OnHomeLeave", []);
        Assert.That(e.Calls, Is.EqualTo(new[] { "open 4f79", "toggle 4ed9", "craft on", "craft off", "leave" }));
        Assert.That(c.OnCallback("OnHomeNameModify", []), Is.False);           // the movie calls it, the client does not handle it
        c.OnCallback("OnTogglePanel", []);
        Assert.That(c.PanelMinimized, Is.True);
        Assert.That(Rt.ToBoolean(c.Host.Get(Panel(c), "visible")), Is.False);
    }

    [TestCase(1_000_000_000L, true, 13)]
    [TestCase(1_000_000_000L, false, 10)]
    [TestCase(999L, true, 3)]
    [TestCase(9_999L, true, 5)]
    public void NumberTextLength(long v, bool grouped, int expected) =>
        Assert.That(HomeInfoDialogController.NumberTextLength(v, grouped), Is.EqualTo(expected));

    /// <summary>CUIService::FUN_141ad9e50 (uiservice.cpp:724-730) waits for the local player before opening 0x4ed8,
    /// and clicking m_homeInfoPanel.m_report in a visited home dispatches OnReport to open uireportdialog.</summary>
    [GameData]
    [Test]
    public void VisitorReportButtonClickOpensReportAndEntryWaitsForLocalPlayer()
    {
        Assert.That(HomeInfoDialogController.ShouldOpenOnEntry(false, true, false, 0), Is.False);
        Assert.That(HomeInfoDialogController.ShouldOpenOnEntry(true, false, false, 0), Is.False);
        Assert.That(HomeInfoDialogController.ShouldOpenOnEntry(true, true, true, 0), Is.False);
        Assert.That(HomeInfoDialogController.ShouldOpenOnEntry(true, true, false, 3), Is.False);
        Assert.That(HomeInfoDialogController.ShouldOpenOnEntry(true, true, false, 0), Is.True);

        var (c, _, _) = Open(new Env { CubeMap = House(Other) });
        (long Owner, string Name)? reported = null;
        c.Report = (owner, name) => reported = (owner, name);
        var reportBtn = PanelChild(c, "m_report") as Ms2.Avm2.Flash.AsDisplayObject;
        Assert.That(reportBtn, Is.Not.Null);
        Assert.That(reportBtn.IsVisible, Is.True);
        var rb = reportBtn.GetBounds(null);
        double cx = rb.X + rb.W * 0.5, cy = rb.Y + rb.H * 0.5;
        Assert.That(c.Host.Player.HitTestShapes(cx, cy), Is.True);
        c.Host.Player.Click(cx, cy);
        for (int i = 0; i < 3; i++) c.Host.Player.Tick();
        Assert.That(reported, Is.EqualTo((Other, "Home")));
        Assert.That(c.Host.Player.RT.Errors, Is.Empty);
        Assert.That(c.Host.Unhandled, Is.Empty);
    }
}
