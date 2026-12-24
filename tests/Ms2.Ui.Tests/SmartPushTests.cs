using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

[DataFixture]
public class SmartPushTests
{
    const string Xml = "<ms2>" +
        "<push id='1' content='SafeRiding' actionType='additionalEffect' actionValue='70000001' requireMerat='0' imgPath='x.png'/>" +
        "<push id='2' content='AutoMining' actionType='AUTOINTERACTION' actionValue='5' requireMerat='300' requireItem='20300001:tag,1,4'/>" +
        "<push id='3' content='c' actionType='other' requireItem='1,2'/>" +
        "<push id='4' content='d' actionType='additionalEffect' feature='Off'/>" +
        "<push id='5' content='SafeWaterRidingToggle' actionType='additionalEffect' actionValue='70000005'/>" +
        "<push id='6' content='AutoFishing' actionType='additionalEffect' actionValue='70000006'/>" +
        "<push id='7' content='NoSuchClass' actionType='additionalEffect' actionValue='70000007'/>" +
        "<push id='8' content='AutoInteractObject' actionType='AUTOINTERACTION' actionValue='1'/>" +
        "<push id='9' content='AutoFunctionCubeObject' actionType='AUTOINTERACTION' actionValue='1'/>" +
        "<push id='10' content='AutoInteractObjectBuffItem' actionType='AUTOINTERACTION' actionValue='1'/>" +
        "<push id='11' content='AutoFunctionCubeObjectBuffItem' actionType='AUTOINTERACTION' actionValue='1'/>" +
        "<push id='1' content='AutoPlayInstrument' actionType='additionalEffect' actionValue='70000002'/>" +
        "</ms2>";

    static SmartPushTable Table() => new(XDocument.Parse(Xml), e => (string)e.Attribute("feature") == null);

    [Test]
    public void TableParsesRowsLikeCSmartPushTableLoad()
    {
        var t = Table();
        Assert.That(t.Count, Is.EqualTo(9), "id 3 (two item parts) and id 4 (unavailable) are dropped");
        Assert.That(t.Get(1).ActionValue, Is.EqualTo(70000002), "a later row replaces an earlier one (SetAt)");
        var p = t.Get(2);
        Assert.That((p.ActionType, p.ActionValue, p.RequireMerat), Is.EqualTo((2, 5, 300)), "Parse_140219650 is case-insensitive");
        Assert.That((p.RequireItemId, p.RequireItemTag, p.RequireItemCount), Is.EqualTo((20300001u, "tag", 4u)));
        Assert.That(t.Get(99), Is.Null);
    }

    static SmartPushNotices Make(out List<string> notices, out List<MessageBoxData> boxes, out List<(int, int, bool)> sent)
    {
        var n = new List<string>(); var b = new List<MessageBoxData>(); var s = new List<(int, int, bool)>();
        notices = n; boxes = b; sent = s;
        var strings = new Dictionary<string, string> { ["s_smartpush_active"] = "{0} active", ["s_mastery_autointeraction_result"] = "gain {0} {1}", ["s_err_lack_merat_ask"] = "Charge?" };
        return new SmartPushNotices(Table(), k => strings[k], (id, lv) => $"effect{id}L{lv}")
        {
            SystemNotice = n.Add, ShowBox = b.Add, SendAnswer = (i, c, a) => s.Add((i, c, a)),
        };
    }

    [Test]
    public void PositionalPushIsDispatchedOnItsContentClass()
    {
        var p = Make(out var notices, out _, out _);
        p.OnPositional(1, 0);      // AutoPlayInstrument: CSmartPush::vfunc_4 (smartpush.cpp:309), s_smartpush_active with the level 1 name
        p.OnPositional(5, 0);      // SafeWaterRidingToggle::vfunc_4 (:1089) is empty
        p.OnPositional(7, 0);      // content with no class: CreatePushes (smartpushmanager.cpp:79) makes no push
        p.OnPositional(99, 0);     // no such push (FUN_140dd86a0 Lookup fails)
        Assert.That(notices, Is.EqualTo(new[] { "effect70000002L1 active" }));
    }

    [Test]
    public void AutoFishingRunsTheBaseNoticeThenItsResult()
    {
        var p = Make(out var notices, out _, out _);
        var ran = new List<int>();
        p.AutoFishingResult = ran.Add;
        p.OnPositional(6, 0);      // :492 CSmartPush::vfunc_4 first, then mode 9 and the option save
        Assert.That(notices, Is.EqualTo(new[] { "effect70000006L1 active" }));
        Assert.That(ran, Is.EqualTo(new[] { 6 }), "the push's id goes to the result");
    }

    const string PackageXml = "<ms2>" +
        "<package content='AutoFishing' id='0' duration='60' merat='100' meso='0'/>" +
        "<package content='AutoFishing' id='1' duration='60' merat='0' meso='5000'/>" +
        "<package content='AutoFishing' id='2' duration='60' merat='0' meso='0'/>" +
        "</ms2>";

    /// <summary>CSmartPushAutoFishing::vfunc_4 (@0x140dd03e0, smartpush.cpp:491-499): after the base notice, mode 9 goes out when fishing is
    /// active and no bite is pending, and the push's package money type (FUN_140dd06b0) is saved to the etc option either way.</summary>
    static (SmartPushManager, SmartPushNotices, List<string>, List<int>) FishingResultSetup(bool fishing, bool biteNone)
    {
        var log = new List<string>(); var saved = new List<int>();
        var n = Make(out _, out _, out _);
        var field = new SmartPushField
        {
            FishingAllowed = () => fishing, FishingBiteNone = () => biteNone,
            SendFishingMode9 = () => log.Add("mode9"), SaveAutoFishingMoneyType = saved.Add,
        };
        var table = new SmartPushTable(XDocument.Parse(Xml), e => (string)e.Attribute("feature") == null, XDocument.Parse(PackageXml));
        var m = new SmartPushManager(table, n, k => k, field);
        return (m, n, log, saved);
    }

    [Test]
    public void AutoFishingResultSendsModeNineWhileFishingWithNoBitePending()
    {
        var (_, n, log, saved) = FishingResultSetup(fishing: true, biteNone: true);
        n.OnPositional(6, 0);
        Assert.That(log, Is.EqualTo(new[] { "mode9" }));
        Assert.That(saved, Has.Count.EqualTo(1));

        (_, n, log, saved) = FishingResultSetup(fishing: false, biteNone: true);
        n.OnPositional(6, 0);
        Assert.That(log, Is.Empty, "FUN_140954150 is 0: nothing is sent");
        Assert.That(saved, Has.Count.EqualTo(1), "the option is saved all the same");

        (_, n, log, saved) = FishingResultSetup(fishing: true, biteNone: false);
        n.OnPositional(6, 0);
        Assert.That(log, Is.Empty, "FUN_140cdbb90 is 0: a bite is pending");
        Assert.That(saved, Has.Count.EqualTo(1));
    }

    [Test]
    public void AutoFishingResultSavesThePackageMoneyTypeOfThePushsPackage()
    {
        var (m, n, _, saved) = FishingResultSetup(fishing: false, biteNone: true);
        m.SelectPackage("AutoFishing", 0); n.OnPositional(6, 0);
        m.SelectPackage("AutoFishing", 1); n.OnPositional(6, 0);
        m.SelectPackage("AutoFishing", 2); n.OnPositional(6, 0);
        m.SelectPackage("AutoFishing", 9); n.OnPositional(6, 0);
        Assert.That(saved, Is.EqualTo(new[] { 2, 0, 2, 2 }), "FUN_140dd06b0: merat 2, meso only 0, neither 2, no such package 2");
    }

    [Test]
    public void OtherPushClassesDoNotRunTheAutoFishingResult()
    {
        var (m, n, log, saved) = FishingResultSetup(fishing: true, biteNone: true);
        n.OnPositional(1, 0);
        n.OnPositional(5, 0);
        m.OnAutoFishingResult(1);      // called directly: the class guard itself keeps another class's push out
        m.OnAutoFishingResult(5);
        m.OnAutoFishingResult(99);     // no such push
        Assert.That(log, Is.Empty);
        Assert.That(saved, Is.Empty);
    }

    [Test]
    public void AutoInteractionSaysTheResultAndAddsToTheGatherCount()
    {
        var p = Make(out var notices, out _, out _);
        var mastery = new List<string>();
        p.OnPositional(2, 3);                                  // no recipe source: silent
        Assert.That(p.GatherCounts, Is.Empty);
        p.RecipeOf = actionValue => actionValue == 5 ? 11 : 0;   // row 2 AutoMining carries actionValue 5
        p.RecipeName = r => "recipe" + r;
        p.MasteryNotice = mastery.Add;
        p.OnPositional(2, 3);                                  // :1096: s_mastery_autointeraction_result(value, name), count += value
        p.OnPositional(2, 4);
        Assert.That(mastery, Is.EqualTo(new[] { "gain 3 recipe11", "gain 4 recipe11" }));
        Assert.That(p.GatherCounts[11], Is.EqualTo(7));
        Assert.That(notices, Is.Empty, "not the system notice kind 1");
    }

    [Test]
    public void TheFourUnregisteredAutoInteractionBasesShowNothing()
    {
        var p = Make(out var notices, out _, out _);
        var mastery = new List<string>();
        p.RecipeOf = _ => 21;
        p.RecipeName = r => "recipe" + r;
        p.MasteryNotice = mastery.Add;
        foreach (var id in new[] { 8, 9, 10, 11 })
            p.OnPositional(id, 2);                          // smartpush.cpp:251-263: no registrar, so no push
        Assert.That(mastery, Is.Empty);
        Assert.That(notices, Is.Empty);
        Assert.That(p.GatherCounts, Is.Empty);
    }

    [Test]
    public void LackMeratAskIsATypeOneBoxAndYesRequestsTheChargePage()
    {
        var p = Make(out _, out var boxes, out _);
        var asked = new List<bool>();
        p.ChargeRequested = asked.Add;
        var box = p.ShowLackMeratAsk();
        Assert.That(boxes, Is.EqualTo(new[] { box }));
        Assert.That((box.Type, box.Msg), Is.EqualTo((1, "Charge?")));
        Assert.That(box.Callback(1, box), Is.True, "no: the box closes");
        Assert.That(asked, Is.Empty);
        Assert.That(box.Callback(0, box), Is.False, "yes with feature 0xc2 off (FUN_141add940): returns false");
        p.ChargeFeature = () => true;
        Assert.That(box.Callback(0, box), Is.True);
        Assert.That(asked, Is.EqualTo(new[] { false, true }));
    }

    [Test]
    public void AnswerWritesIdN1cZeroAccept()
    {
        var p = Make(out _, out _, out var sent);
        p.Answer(7, 3, true);
        Assert.That(sent, Is.EqualTo(new[] { (7, 3, true) }));
        var w = new Maple2.PacketLib.Tools.ByteWriter();
        new Ms2.Net.Packets.SmartPushAnswer(7, 3, true).Write(w);
        Assert.That(w.ToArray(), Is.EqualTo(new byte[] { 7, 0, 0, 0, 3, 0, 0, 0, 0, 0, 0, 0, 1 }));
        Assert.That(new Ms2.Net.Packets.SmartPushAnswer(7, 3, true).Op, Is.EqualTo(Ms2.Net.Outbound.SmartPush));
    }

    // ---- the manager (smartpushmanager.cpp) ----

    internal sealed class Fake
    {
        public bool Player = true, Riding, Reached, Fishing, Hide;
        public int Ridee, Instrument;
        public HashSet<int> Buffs = new();
        public List<string> Log = new();
    }

    internal sealed class FakeStrip : ISmartPushStrip
    {
        public bool Ready { get; set; } = true;
        public bool CanAdd = true;
        public List<string> Log = new();
        public bool AddPush(SmartPushView v) { Log.Add($"add {v.Id} '{v.Text}' toggle={v.IsToggle} active={v.Active} movie={v.ActiveMovie}"); return CanAdd; }
        public bool RemovePush(int id) { Log.Add("remove " + id); return true; }
    }

    internal static (SmartPushManager, FakeStrip, Fake, List<(int, int, bool)>, List<MessageBoxData>) Mgr()
    {
        var f = new Fake();
        var strings = new Dictionary<string, string>
        {
            ["s_smartpush_saferiding"] = "ride", ["s_smartpush_saferiding_active"] = "ride on",
            ["s_smartpush_saferiding_desc"] = "ride {0}", ["s_smartpush_saferiding_rbmerat_desc"] = "red ride {0}",
            ["s_smartpush_autofishing"] = "fish", ["s_smartpush_autofishing_active"] = "fish on",
            ["s_smartpush_saferiding_water"] = "water", ["s_smartpush_saferiding_water_active"] = "water on",
            ["s_mastery_automining_button"] = "mine",
        };
        var n = Make(out _, out var boxes, out var sent);
        var field = new SmartPushField
        {
            HasPlayer = () => f.Player, IsRiding = () => f.Riding, RideeType = () => f.Ridee,
            EventBuff = t => f.Buffs.Contains(t), AdventureReached = () => f.Reached, FishingAllowed = () => f.Fishing,
            Instrument = () => f.Instrument,
        };
        var m = new SmartPushManager(Table(), n, k => strings.TryGetValue(k, out var v) ? v : "", field) { Suppressed = () => f.Hide, Strip = new FakeStrip() };
        return (m, m.Strip as FakeStrip, f, sent, boxes);
    }

    [Test]
    public void ManagerMakesOnlyThePushesThatHaveAClass()
    {
        var (m, _, _, _, _) = Mgr();
        // CreatePushes (smartpushmanager.cpp:79): rows 1 PlayInstrument, 2 AutoMining, 5 Toggle, 6 AutoFishing; 7-11 have no class
        Assert.That(m.Count, Is.EqualTo(4));
        Assert.That(m.Get(7), Is.Null);
        Assert.That(m.Get(8), Is.Null);
    }

    /// <summary>The three riding pushes' vfunc_6 of the global client (smartpush.cpp:916, 994, 1081): none on a survival field.</summary>
    [Test]
    public void ASurvivalFieldOffersNoRidingPush([Values("SafeRiding", "SafeWaterRiding", "SafeWaterRidingToggle")] string content)
    {
        bool survival = false;
        var table = new SmartPushTable(XDocument.Parse($"<ms2><push id='1' content='{content}' actionType='additionalEffect' actionValue='1'/></ms2>"), _ => true);
        var m = new SmartPushManager(table, Make(out _, out _, out _), k => k, new SmartPushField
        {
            HasPlayer = () => true, IsRiding = () => true, RideeType = () => 3, SurvivalField = () => survival,
            AdventureReached = () => content == "SafeWaterRidingToggle",
        });
        Assert.That(m.Wanted(m.Get(1)), Is.Not.Zero, "another field");
        survival = true;
        Assert.That(m.Wanted(m.Get(1)), Is.Zero, "a survival field");
    }

    sealed class ViewStrip : ISmartPushStrip
    {
        public readonly Dictionary<int, string> Popup = new();
        public int Adds;
        public bool Ready => true;
        public bool AddPush(SmartPushView v) { Adds++; Popup[v.Id] = v.EventPopup; return true; }
        public bool RemovePush(int id) => Popup.Remove(id);
    }

    /// <summary>CSmartPushManager::FUN_140dd87d0 (smartpushmanager.cpp:151), which the sale events' OnStart and vfunc_6 call: every push
    /// the field wants is added to the strip again, so the fishing button's sale popup (vfunc_10, the sale in percent) follows the rule.</summary>
    [Test]
    public void RefreshStripAddsEveryWantedPushAgainWithTheCurrentSale()
    {
        var sales = new GameRuleSales();
        var strings = new Dictionary<string, string> { ["s_smartpush_autoaction_sale_popup"] = "{0}% off" };
        var strip = new ViewStrip();
        var n = Make(out _, out _, out _);
        var field = new SmartPushField
        {
            HasPlayer = () => true, FishingAllowed = () => true,
            Sale = c => c == "AutoFishing" ? sales.AutoFishingSale : sales.AutoPlayInstrumentSale,
        };
        var m = new SmartPushManager(Table(), n, k => strings.TryGetValue(k, out var v) ? v : "", field) { Strip = strip };
        sales.AutoActionChanged += m.RefreshStrip;
        m.Update(1000);
        Assert.That(strip.Popup[6], Is.EqualTo(""), "no sale, no popup");
        int adds = strip.Adds;
        sales.Apply(new GameEventMessage(0, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false)
        {
            GameRuleSaleEvents = new[] { new GameRuleSaleEvent(GameRuleSaleKind.AutoFishing, 5, 2500, Name: "") },
        });
        Assert.That(strip.Adds, Is.GreaterThan(adds), "the start added the wanted push again");
        Assert.That(strip.Popup[6], Is.EqualTo("25% off"), "the popup shows the rule's sale");
        sales.Apply(new GameEventMessage(2, Array.Empty<ShutdownInteractObjectEvent>(), new[] { 5 }, false));
        Assert.That(strip.Popup[6], Is.EqualTo(""), "the stop refreshed it again");
    }

    [Test]
    public void WantedFollowsEachClassesVfunc6()
    {
        var (m, _, f, _, _) = Mgr();
        Assert.That(m.Wanted(m.Get(6)), Is.EqualTo(0), "AutoFishing: FUN_140954150 is 0");
        f.Fishing = true;
        Assert.That(m.Wanted(m.Get(6)), Is.EqualTo(1));
        f.Buffs.Add(1);
        Assert.That(m.Wanted(m.Get(6)), Is.EqualTo(2), "an enabled event buff of type 1");
        f.Player = false;
        Assert.That(m.Wanted(m.Get(6)), Is.EqualTo(0), "no local player");
        f.Player = true;
        Assert.That(m.Wanted(m.Get(5)), Is.EqualTo(0), "Toggle: not riding");
        f.Riding = true; f.Ridee = 1;
        Assert.That(m.Wanted(m.Get(5)), Is.EqualTo(0), "ridee type 1 and 2 are not wanted");
        f.Ridee = 3;
        Assert.That(m.Wanted(m.Get(5)), Is.EqualTo(0), "the toggle needs the adventure level reached");
        f.Reached = true;
        Assert.That(m.Wanted(m.Get(5)), Is.EqualTo(1));
        f.Buffs.Add(3);
        Assert.That(m.Wanted(m.Get(5)), Is.EqualTo(2));
        f.Instrument = 2;
        Assert.That(m.Wanted(m.Get(1)), Is.EqualTo(2), "PlayInstrument takes the instrument manager's answer");
        Assert.That(m.Wanted(m.Get(2)), Is.EqualTo(0), "AutoInteraction: STILL-OPEN, nothing nearby is asked");
    }

    [Test]
    public void ClickAnswersAFreePushAndAsksForAPricedOne()
    {
        // Base CSmartPush::vfunc_3 (SafeRiding free, SafeWaterRiding priced) and Toggle (SafeWaterRidingToggle)
        var t = new SmartPushTable(XDocument.Parse("<ms2>" +
            "<push id='1' content='SafeRiding' actionType='additionalEffect' actionValue='70000001' requireMerat='0' imgPath='x.png'/>" +
            "<push id='2' content='SafeWaterRiding' actionType='additionalEffect' actionValue='70000002' requireMerat='300' imgPath='w.png'/>" +
            "<push id='5' content='SafeWaterRidingToggle' actionType='additionalEffect' actionValue='70000005'/>" +
            "</ms2>"), _ => true);
        var sent = new List<(int, int, bool)>();
        var boxes = new List<MessageBoxData>();
        var n = new SmartPushNotices(t, k => k, (_, _) => "") { SendAnswer = (i, c, a) => sent.Add((i, c, a)), ShowBox = boxes.Add };
        var m = new SmartPushManager(t, n, k => k, new SmartPushField());

        m.Get(1).N1c = 4;
        m.OnPushClicked(1);                      // RequireMerat 0: vfunc_5(false) (smartpush.cpp:290)
        Assert.That(sent, Is.EqualTo(new[] { (1, 4, false) }));
        m.OnPushClicked(5);                      // the toggle (:2a80) answers whatever it costs
        Assert.That(sent.Count, Is.EqualTo(2));
        m.OnPushClicked(2);                      // SafeWaterRiding costs 300 merat: type 0x20 confirm box
        Assert.That(sent.Count, Is.EqualTo(2));
        Assert.That(boxes.Count, Is.EqualTo(1));
        Assert.That(boxes[0].Type, Is.EqualTo(0x20));
        Assert.That((boxes[0].Btn0, boxes[0].Btn1), Is.EqualTo((MessageBoxData.CommonByKey("s_word_yes"), MessageBoxData.CommonByKey("s_word_no"))), "SetButtonPreset(1): yes / no (:296)");
        Assert.That(boxes[0].EnterAllowed, Is.False, "FUN_141a024a0(0) (:301)");
        boxes[0].Callback(1, boxes[0]);          // no
        Assert.That(sent.Count, Is.EqualTo(2));
        boxes[0].Callback(0, boxes[0]);          // yes: FUN_140dcf800
        Assert.That(sent[2], Is.EqualTo((2, 0, false)));
        m.OnPushClicked(99);                     // no such push
        Assert.That(sent.Count, Is.EqualTo(3));
    }

    [Test]
    public void UpdateAddsRemovesAndRetriesLikeUpdatePushes()
    {
        var (m, strip, f, _, _) = Mgr();
        f.Fishing = true;
        m.Update(1000);                       // smartpushmanager.cpp:92-121
        Assert.That(strip.Log, Is.EqualTo(new[] { "add 6 'fish' toggle=False active=False movie=UISmartPush_autofish" }));
        m.Update(1050);                       // under 100 ms since the last poll: nothing
        f.Buffs.Add(1);
        m.Update(1099);
        Assert.That(strip.Log.Count, Is.EqualTo(1));
        m.Update(1100);                       // state 1 -> 2: added again with the active text
        Assert.That(strip.Log[1], Is.EqualTo("add 6 'fish on' toggle=False active=True movie=UISmartPush_autofish"));
        f.Fishing = false;
        m.Update(1200);
        Assert.That(strip.Log[2], Is.EqualTo("remove 6"));
        m.Update(1300);
        Assert.That(strip.Log.Count, Is.EqualTo(3), "state 0 and wanted 0: nothing");
        strip.CanAdd = false;
        f.Fishing = true;
        m.Update(1400);                       // AddPush fails: the old state (0) is kept ...
        m.Update(1500);                       // ... so it is tried again
        Assert.That(strip.Log.Count, Is.EqualTo(5));
        Assert.That(m.Get(6).State, Is.EqualTo(0));
    }

    [Test]
    public void SuppressionRemovesEveryPushAndResetReAddsThem()
    {
        var (m, strip, f, _, _) = Mgr();
        f.Fishing = true; f.Player = true; f.Riding = true; f.Ridee = 3; f.Reached = true;
        m.Update(1000);
        Assert.That(strip.Log, Is.EqualTo(new[]
        {
            "add 5 'water' toggle=True active=False movie=",
            "add 6 'fish' toggle=False active=False movie=UISmartPush_autofish",
        }));
        f.Hide = true;                        // DisplayHideSmartPush: nWanted = 0 (:103)
        m.Update(1100);
        Assert.That(strip.Log.GetRange(2, 2), Is.EqualTo(new[] { "remove 5", "remove 6" }));
        f.Hide = false;
        m.Update(1200);
        Assert.That(strip.Log.Count, Is.EqualTo(6));
        m.ResetPushStates();                  // UISmartPush::vfunc_3: every state forgotten, the next poll adds them again
        m.Update(1300);
        Assert.That(strip.Log.Count, Is.EqualTo(8));
        strip.Ready = false;
        m.ResetPushStates();
        m.Update(1400);                       // FindStripUI is null: return
        Assert.That(strip.Log.Count, Is.EqualTo(8));
    }

    [Test]
    public void UpdateAllocatesNothingWhenNoPushIsWanted()
    {
        var (m, strip, f, _, _) = Mgr();
        uint t = 1000;
        for (int i = 0; i < 300; i++) m.Update(t += 40);      // warm up: the first polls run every probe and the JIT settles
        f.Hide = true; for (int i = 0; i < 300; i++) m.Update(t += 40); f.Hide = false;
        long Measure(int n, bool hide)
        {
            f.Hide = hide;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < n; i++) m.Update(t += 40);      // every third call passes the 100 ms throttle
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        // A Release run reads a constant 24 B however many ticks run (one-off, not per tick: JIT or tiering), so the claim is
        // that ten times the ticks cost no more bytes than the short run; each is the least of up to 5 runs (Alloc.Least), as
        // a one-time compile under load can read kilobytes in any one of them.
        long shortRun = Alloc.Least(() => Measure(500, false)), longRun = Alloc.Least(() => Measure(5000, false));
        Assert.That(longRun, Is.LessThanOrEqualTo(shortRun), "per tick: 0 B");
        long shortHidden = Alloc.Least(() => Measure(500, true)), longHidden = Alloc.Least(() => Measure(5000, true));
        Assert.That(longHidden, Is.LessThanOrEqualTo(shortHidden), "the suppressed path: 0 B per tick");
        f.Hide = false;
        Assert.That(strip.Log, Is.Empty);
    }

    [Test]
    public void AutoInteractionPushSharesMasteryGatheringCounts()
    {
        var mastery = new MasteryData();
        mastery.AddGathering(30000001, 2);
        var masteryNotices = new List<string>();
        var strings = new Dictionary<string, string> { ["s_mastery_autointeraction_result"] = "gain {0} {1}" };
        var p = new SmartPushNotices(Table(), k => strings[k], (_, _) => "", sharedGatherCounts: mastery.Gathering)
        {
            RecipeOf = _ => 30000001,
            RecipeName = _ => "Copper Vein",
            MasteryNotice = masteryNotices.Add,
        };
        p.OnPositional(2, 3); // AutoMining +3
        Assert.That(ReferenceEquals(p.GatherCounts, mastery.Gathering), Is.True, "SmartPushNotices shares MasteryData.Gathering");
        Assert.That(mastery.Gathering[30000001], Is.EqualTo(5));
        Assert.That(masteryNotices, Is.EqualTo(new[] { "gain 3 Copper Vein" }));
    }

    [Test]
    [GameData]
    public void TheClientsOwnTableMakesPushes()
    {
        // smartpushtable.cpp:105 reads Table/smartPush.xml (locale folder first, e.g. table/kr/ or table/na/)
        var d = DataSets.Dir();
        var packs = new PackSet(d);
        Assert.That(TablePath.Resolve(packs, "smartpush.xml"), Is.Not.Null, "no smartpush.xml in this data");
        var tables = GameTables.Shared(packs, "en");
        Assert.That(tables.SmartPush.Count, Is.GreaterThan(0));
    }

    [Test]
    public void ARowsActionValueIsFoundByItsPush()
    {
        var t = new SmartPushTable(XDocument.Parse(Xml), _ => true, XDocument.Parse(PackageXml));
        Assert.That(t.ActionValueOf("AutoFishing"), Is.EqualTo(70000006));
        Assert.That(t.ActionValueOf("Nothing"), Is.Zero);
    }
}
