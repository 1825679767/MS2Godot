using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The chat link "moveToWeddingHall" (UIMessenger::vfunc_45 @0x141a0a900, uimessenger.cpp:4791-4821), its confirm box
/// (OnBlockConfirm @0x141a0f980, :1342) and SendWeddingInvitation (@0x1418fdfd0, uicommon.cpp:650-663) with
/// WeddingManager::CanStartWedding (@0x141b867e0, weddingmanager.cpp:1196-1230), on both data sets.
/// </summary>
[DataFixture]
[NonParallelizable] // MessageBoxData.CommonByKey is process-wide: the KMS and GMS2 instances must not overlap
public class ChatWeddingLinkFeatureTests
{
    static HomeVisitState Facts(bool local = true, bool dead = false, bool home = true, bool plot1 = false, bool returnable = false,
        bool lift = false, int state = 1, int sub = -1) =>
        new(local, 5, dead, home, plot1, returnable, lift, state, sub);

    sealed class Rig
    {
        public readonly List<(string Text, int Type, bool Log)> Notices = new();
        public readonly List<MessageBoxData> Boxes = new();
        public readonly List<ulong> Entered = new();
        public HomeVisitState State = Facts();
        public bool FeatureOn = true;
        public readonly MessengerBrowser Browser;
        public readonly MessengerController Win;
        public readonly WeddingManagerState Manager = new();
        public Rig(GameTables tables)
        {
            Browser = new MessengerBrowser
            {
                Model = new UiModel(tables) { HasLocalPlayer = true },
                FeatureEnabled = id => FeatureOn && id == MessengerBrowser.WeddingFeature,
                ShowSystemNotice = (t, type, log) => Notices.Add((t, type, log)),
                ShowBox = Boxes.Add,
                Wedding = Manager,
                WeddingFacts = () => State,
                EnterWeddingHall = Entered.Add,
            };
            Win = new MessengerController(null, "w", true, Browser);
            _ = new UiHost(new Player(new Runtime(), new System.Text.Json.Nodes.JsonObject { ["movie"] = "test" }), Win, Browser.Model);
        }
        public void Link(string id = "777", string groom = "Groom", string bride = "Bride") =>
            Win.GetUserData("moveToWeddingHall", new object[] { id, "1", "2", groom, bride });
    }

    static (Rig rig, GameTables tables, Func<string, string> restore) Make()
    {
        var tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
        var old = MessageBoxData.CommonByKey;
        MessageBoxData.CommonByKey = k => tables.Common(k);
        return (new Rig(tables), tables, _ => { MessageBoxData.CommonByKey = old; return ""; });
    }

    /// <summary>CFeatureManager 0x104 is the "Wedding" row: on in the KMS and the GMS2 data (the link and the box are reachable).</summary>
    [Test, GameData]
    public void FeatureWeddingIsOnInTheDataSet()
    {
        var packs = TestData.Packs(DataSets.Dir());
        string name = FeatureTable.Names[MessengerBrowser.WeddingFeature - 1];
        Assert.That(name, Is.EqualTo("Wedding"));
        Assert.That(LobbyFeatures.IsEnabledByName(packs, name), Is.True);
    }

    [Test, GameData]
    public void LinkOpensTheBoxWithGroomBrideAndIdThenConfirmEntersTheHall()
    {
        var (r, tables, restore) = Make();
        try
        {
            r.Link("9007199254740993", "Alpha", "Beta");
            var box = r.Boxes.Single();
            Assert.That(box.Type, Is.EqualTo(1));
            Assert.That(box.Msg, Is.EqualTo(Ms2.Quest.ClientFormat.Format(MessageBoxData.Common(0xbfb), "Alpha", "Beta")));
            if (tables.Common(0xbfb).Contains("{0}")) Assert.That(box.Msg, Does.Contain("Alpha").And.Contain("Beta"));   // the GMS2 data has no 0xbfb text: the box text is then empty, as the client formats it
            Assert.That(box.ArgLong(0, 0), Is.EqualTo(9007199254740993L), "the id is _wtoi64 of the first argument");
            Assert.That((box.Btn0, box.Btn1), Is.EqualTo((MessageBoxData.Common(0x477), MessageBoxData.Common(0x478))), "SetButtonPreset(1): yes/no");
            Assert.That(r.Entered, Is.Empty, "nothing before the answer");

            Assert.That(box.Callback(0, box), Is.True);
            Assert.That(r.Entered, Is.EqualTo(new[] { 9007199254740993UL }), "OnBlockConfirm button 0 = SendWeddingInvitation(value)");
            Assert.That(r.Notices, Is.Empty);
        }
        finally { restore(""); }
    }

    [Test, GameData]
    public void AnswerOtherThanTheFirstButtonSendsNothing()
    {
        var (r, _, restore) = Make();
        try
        {
            r.Link();
            var box = r.Boxes.Single();
            Assert.That(box.Callback(1, box), Is.True);
            Assert.That(r.Entered, Is.Empty);
        }
        finally { restore(""); }
    }

    [Test, GameData]
    public void FeatureOffOrNoWeddingManagerOpensNothing()
    {
        var (r, _, restore) = Make();
        try
        {
            r.FeatureOn = false;
            r.Link();
            Assert.That(r.Boxes, Is.Empty, "uimessenger.cpp:4793: IsFeatureEnabled(0x104) first");
            r.FeatureOn = true;
            r.Browser.Wedding = null;
            r.Link();
            Assert.That(r.Boxes, Is.Empty, "no WeddingManager instance (:4809)");
        }
        finally { restore(""); }
    }

    [Test, GameData]
    public void CanStartWeddingRefusalsShowTheirNoticeAndOpenNoBox()
    {
        var (r, tables, restore) = Make();
        try
        {
            string N(int id) => tables.Common(id);
            void Expect(string what, int notice)
            {
                r.Notices.Clear();
                r.Link();
                Assert.That(r.Boxes, Is.Empty, what);
                Assert.That(r.Notices, notice == 0 || N(notice).Length == 0 ? Is.Empty : Is.EqualTo(new[] { (N(notice), 1, false) }), what);   // an empty common string shows no notice
            }
            r.State = Facts(local: false);
            Expect("no local player: false without a notice", 0);
            r.State = Facts(dead: true);
            Expect("dead", 0xbfd);
            r.State = Facts(home: false, returnable: false);
            Expect("a field that is neither home nor returnable", 0xc01);
            r.State = Facts(home: true, plot1: true, returnable: false);
            Expect("home in plot mode 1 does not count", 0xc01);
            r.State = Facts(lift: true);
            Expect("holding a lift", 0xbfc);
            r.State = Facts(state: 0x10);
            Expect("a state that refuses the wedding state (skill)", 0xbfc);
            // the own wedding id (the proxy's first field) is refused before the dead check
            r.Manager.OnPacket(new WeddingPacket(0) { Proxy = new WeddingProxyState(777, 2, 0, 0, default, default, 0, "", "", "", "", Array.Empty<WeddingLogEntry>()) });
            r.State = Facts(dead: true);
            Expect("the own wedding id", 0xc00);
        }
        finally { restore(""); }
    }

    [Test, GameData]
    public void ReturnableFieldAndHomeFieldBothAllow()
    {
        var (r, _, restore) = Make();
        try
        {
            r.State = Facts(home: false, returnable: true);
            r.Link();
            Assert.That(r.Boxes, Has.Count.EqualTo(1), "field data m_5c allows it");
            r.Boxes.Clear();
            r.State = Facts(home: true, plot1: false, returnable: false);
            r.Link();
            Assert.That(r.Boxes, Has.Count.EqualTo(1), "a home field outside plot mode 1 allows it");
        }
        finally { restore(""); }
    }

    /// <summary>SendWeddingInvitation checks the feature, the local pc and CanStartWedding again at the answer.</summary>
    [Test, GameData]
    public void SendWeddingInvitationRechecksAtTheAnswer()
    {
        var (r, _, restore) = Make();
        try
        {
            r.Link();
            var box = r.Boxes.Single();
            r.State = Facts(dead: true);
            box.Callback(0, box);
            Assert.That(r.Entered, Is.Empty, "dead by the time of the answer");
            r.State = Facts();
            r.FeatureOn = false;
            box.Callback(0, box);
            Assert.That(r.Entered, Is.Empty, "feature off by the time of the answer");
        }
        finally { restore(""); }
    }
}
