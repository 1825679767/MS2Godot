using System.Xml.Linq;
using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The field's fade-in end (UISceneEntity::vfunc_58 @0x1422e82d0, UISceneGamePlay::vfunc_58 @0x141aca570): its listeners run while the
/// field's own sub scene is up and not while an entry cut scene has the screen. One test per listener, each with the real listener.
/// </summary>
public class FieldFadeInTests
{
    const int Field = 2000062, QuestId = 100;

    /// <summary>A field with every listener, each doing nothing until a test puts its own in.</summary>
    sealed class Rig
    {
        public readonly MovieLayers Layers = new();
        public Action Quests = () => { }, CutScene = () => { }, TalkPopup = () => { }, FameNotify = () => { }, SidePopup = () => { }, SurvivalPass = () => { }, PkZone = () => { };

        public Rig() => Layers.ResetToField();

        public bool FadeIn() => new FieldFadeIn
        {
            InFieldSubScene = () => Layers.InFieldSubScene,
            Quests = () => Quests(), CutScene = () => CutScene(), TalkPopup = () => TalkPopup(),
            FameNotify = () => FameNotify(), SidePopup = () => SidePopup(), SurvivalPass = () => SurvivalPass(), PkZone = () => PkZone(),
        }.Complete();

        /// <summary>The fade ends under an entry cut scene, then (the next field) with the field's own sub scene up.</summary>
        public void Check(Func<object> state, object untouched, object ran)
        {
            Layers.EnterCutScene();
            Assert.That(FadeIn(), Is.False);
            Assert.That(state(), Is.EqualTo(untouched), "an entry cut scene has the screen: the listener does not run");
            Layers.LeaveCutScene();
            Assert.That(state(), Is.EqualTo(untouched), "and nothing runs it when the cut scene ends");
            Layers.ResetToField();
            Assert.That(FadeIn(), Is.True);
            Assert.That(state(), Is.EqualTo(ran), "the next field's fade-in runs it");
        }
    }

    [Test]
    public void TheDungeonClearMarkStaysUnderACutScene()
    {
        var mark = new DungeonClearMark();
        mark.Mark();
        new Rig { Quests = mark.ClearAtFieldFadeIn }.Check(() => mark.Marked, true, false);
    }

    [Test]
    public void TheRemoteAcceptTalkWaitsUnderACutScene()
    {
        var table = new QuestTable("", null);
        table.AddQuests(XDocument.Parse($@"<ms2><quest id=""{QuestId}""><basic questType=""0"" /><start npc=""11000001"" /><require level=""1"" /><remoteAccept useRemote=""cinematic"" requireField=""0"" /></quest></ms2>"));
        table.BuildIndexes();
        var begun = new List<int>();
        var accept = new RemoteAcceptTalks
        {
            Ids = () => table.RemoteAcceptQuestIds, Data = table.Quest, Inputs = () => new QuestButtonInputs { FieldId = Field },
            CanStart = _ => true, HasTalk = (_, _) => true, BeginTalk = (q, _, _) => { begun.Add(q); return true; },
        };
        new Rig { Quests = () => accept.FadeIn(false) }.Check(() => begun.Count, 0, 1);
    }

    [Test]
    public void TheSkipStateStaysUnderACutScene()
    {
        var c = Skipped();
        new Rig { CutScene = c.OnFadeInComplete }.Check(() => c.SkipState, 1, 0);
    }

    [Test]
    public void TheTalkPopupWaitsUnderACutScene()
    {
        var c = new PopupNpcTalkController
        {
            FieldId = () => Field, FieldQuests = _ => new[] { QuestId }, RecordOf = q => new Ms2.Quest.QuestRecord(q, 1, 0, 0, 0, false, false),
        };
        new Rig { TalkPopup = c.OnFadeInComplete }.Check(() => c.Opened.Contains(QuestId), false, true);
    }

    [Test]
    public void TheFameBannerWaitsUnderACutScene()
    {
        int loads = 0;
        var c = FameTests.NotifyWith(() => loads++);
        c.QueueOpening(10);
        loads = 0;                  // the queue asked for the movie once; the field change took it away
        new Rig { FameNotify = c.OnFadeInComplete }.Check(() => loads, 0, 1);
    }

    [Test]
    public void TheMapsSidePopupWaitsUnderACutScene()
    {
        var c = new SidePopupTalkController
        {
            LoadRequested = () => { }, FieldId = () => Field, Quest = _ => new(0, true, Array.Empty<long>()),
            Table = new SidePopupTalkTable(new[]
            {
                new XElement("popup", new XAttribute("eventType", "QuestSatisfied"), new XAttribute("key", QuestId), new XAttribute("map", Field),
                    new XAttribute("illust", "entry"), new XAttribute("duration", "10000")),
            }),
        };
        new Rig { SidePopup = c.OnFadeInComplete }.Check(() => c.PendingPopups.Count(), 0, 1);
    }

    [Test]
    public void ThePkZoneNoticeWaitsUnderACutScene()
    {
        var zone = new PkZoneNotice();
        var notices = new List<int>();
        void Enter() { if (zone.OnFadeInComplete(true, 1, 1) is var (notice, _)) notices.Add(notice); }
        new Rig { PkZone = Enter }.Check(() => (zone.InPkZone, notices.Count), (false, 0), (true, 1));
    }

    [Test]
    public void TheListenersRunInTheClientsOrder()
    {
        var order = new List<string>();
        var r = new Rig
        {
            Quests = () => order.Add("quests"), CutScene = () => order.Add("cut scene"), TalkPopup = () => order.Add("popup"),
            FameNotify = () => order.Add("fame"), SidePopup = () => order.Add("side"), SurvivalPass = () => order.Add("pass"), PkZone = () => order.Add("pk"),
        };
        Assert.That(r.FadeIn(), Is.True);
        Assert.That(order, Is.EqualTo(new[] { "quests", "cut scene", "popup", "fame", "side", "pass", "pk" }));
    }

    /// <summary>The global client's pass window listener: in the mode's lobby field, while the table has a period running.</summary>
    [Test]
    public void TheSurvivalPassWindowOpensInTheGlobalLobbyWhileTheTableIsOpen()
    {
        bool gms2 = true, table = true;
        int field = MapleSurvivalManager.LobbyField, opened = 0;
        var m = new MapleSurvivalManager { Gms2 = () => gms2, TableOpen = () => table };
        Action pass = () => { if (m.OpensPassAt(field)) opened++; };
        new Rig { SurvivalPass = pass }.Check(() => opened, 0, 1);
        field = Field; pass();
        field = MapleSurvivalManager.LobbyField; table = false; pass();
        table = true; gms2 = false; pass();
        Assert.That(opened, Is.EqualTo(1), "another field, no period running, the Korean client");
    }

    /// <summary>vfunc_58 is one call on the sub scene that was up when the fade ended: a story talk its quest part opens is a new sub
    /// scene, and the notify after it still goes out.</summary>
    [Test]
    public void ATalkTheQuestPartOpensDoesNotStopTheOthers()
    {
        bool side = false;
        var r = new Rig { SidePopup = () => side = true };
        r.Quests = () => r.Layers.EnterTalk();
        Assert.That(r.FadeIn(), Is.True);
        Assert.That((r.Layers.InFieldSubScene, side), Is.EqualTo((false, true)));
    }

    /// <summary>Only the field's own sub scene has a vfunc_58 with a body.</summary>
    [Test]
    public void NoOtherSubSceneRunsThem([Values(SubSceneId.BeautyShop, SubSceneId.UiHidden, SubSceneId.MiniGame, SubSceneId.Talk,
        SubSceneId.CutScene, SubSceneId.InstanceEntry)] int scene)
    {
        int runs = 0;
        var r = new Rig { Quests = () => runs++, PkZone = () => runs++ };
        r.Layers.EnterSubScene(scene);
        Assert.That((r.FadeIn(), runs), Is.EqualTo((false, 0)));
    }

    /// <summary>A cut scene the server allows to skip (mode 4) that the field change left behind.</summary>
    static CutSceneCinematic Skipped()
    {
        var c = new CutSceneCinematic();
        var w = new ByteWriter();
        w.WriteByte(4); w.WriteByte(1); w.WriteString("scene");
        c.Apply(CinematicPacket.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray())));
        Assert.That(c.SkipState, Is.EqualTo(1));
        return c;
    }
}
