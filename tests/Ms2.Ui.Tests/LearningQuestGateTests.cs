using System.Xml.Linq;
using Ms2.Formats.World;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The Maple Guide (UILearningQuestDialog) opens by itself, and from the game menu, only where FUN_140ea1e20
/// (uilearningquestdialog.cpp:312-355) lets it: the field scene is the current sub scene, the dialog is closed, and
/// FUN_140930b70 (unit_14092f420_accountsessionstate.cpp:794) is true, which reads the field entry's two bytes
/// (scenestategame.cpp:2341-2342): not field type 2, and instance type 0. No game data: the rows and the quest state are made here.
/// </summary>
public class LearningQuestGateTests
{
    sealed class State : IQuestState
    {
        public IReadOnlyList<QuestRecord> Records => new List<QuestRecord>();
        public QuestRecord Get(int questId) => null;
        public bool CanStart(int questId) => true;
        public int PlayerLevel => 50;
        public long CharacterId => 1;
        public bool NpcFieldOpen(int npcId, int fieldId) => false;
    }

    static LearningQuestController Guide(out List<string> log)
    {
        var table = new QuestTable("", null);
        table.AddQuests(XDocument.Parse(@"<ms2><quest id=""100""><basic questType=""0"" /><require /></quest></ms2>"));
        table.BuildIndexes();
        var l = log = new List<string>();
        var c = new LearningQuestController
        {
            Table = table,
            State = new State(),
            HasLocalPlayer = () => true,
            PlayerLevel = () => 50,
            FieldId = () => 2000001,
        };
        c.Rows[1] = new LearningQuestController.Learning(1, 1, "movie", 1, 100, 0, 2000001, 0, 0);
        c.OpenRequested += () => l.Add("open");
        c.LoadSeen();
        return c;
    }

    /// <summary>
    /// One rule, two readers: for every field type / instance type pair the guide (its open from the game menu) and the quest's
    /// dungeon button (CQuest's FUN_140930b70 check, questmanager_1.cpp:251) agree, and exactly the 255 pairs of instance type
    /// 0 without field type 2 pass (unit_14092f420_accountsessionstate.cpp:797-800).
    /// </summary>
    [Test]
    public void TheGuideAndTheQuestDungeonButtonShareTheEntryRuleForEveryPair()
    {
        var c = Guide(out _);
        var quest = new QuestData { DisableGiveup = true, GotoDungeonState = 1, GotoDungeonRoom = 7 };
        var rec = new QuestRecord(100, 1, 0, 0, 0, false, false);
        var rooms = new DungeonRoomTable(f => f == "DungeonRoom.xml"
            ? XElement.Parse(@"<ms2><dungeonRoom dungeonRoomID=""7"" groupType=""1"" fieldIDs=""50"" /></ms2>") : null, null, null, null);
        var meta = FieldMeta.Parse("<ms2/>");
        var live = new QuestButtonInputs { FieldId = 10, FieldExists = _ => true };
        int ft = 0, it = 0, allowed = 0;
        c.FieldEntry = () => (ft, it);
        for (ft = 0; ft < 256; ft++)
            for (it = 0; it < 256; it++)
            {
                live.ServiceType = ft;
                live.FieldKind = it;
                bool button = QuestCommon.Buttons(quest, rec, live, meta, new NoQuestState(1), rooms).Contains("gotoDungeon");
                bool guide = c.PickFirst(false);
                Assert.That(guide, Is.EqualTo(button), $"field type {ft}, instance type {it}");
                if (!guide) continue;
                allowed++;
                Assert.That(ft != 2 && it == 0, Is.True, $"field type {ft}, instance type {it} opens");
            }
        Assert.That(allowed, Is.EqualTo(255), "every field type but 2, with instance type 0");
    }

    /// <summary>The field entries the client names: the instance types 7 (skillslot.cpp:3324), 8 (FUN_140930b40), 0xd (the
    /// instance entry sub scene, scenestategame.cpp:2360) and 0xf (the wedding progress, itemfunctiondispatch.cpp:1834).</summary>
    [TestCase(0, 0, true)]
    [TestCase(1, 0, true)]
    [TestCase(2, 0, false)]
    [TestCase(0, 7, false)]
    [TestCase(1, 8, false)]
    [TestCase(0, 0xd, false)]
    [TestCase(0, 0xf, false)]
    [TestCase(2, 8, false)]
    public void ARoomOrDungeonEntryKeepsTheGuideShut(int fieldType, int instanceType, bool opens)
    {
        var c = Guide(out var log);
        c.FieldEntry = () => (fieldType, instanceType);
        Assert.That(c.FieldAllows(), Is.EqualTo(opens));
        c.MarkDirty();
        c.Update();
        Assert.That(log, Is.EqualTo(opens ? new[] { "open" } : new string[0]), "the new learning quest opens on its own only where the field allows");
        Assert.That(c.PickFirst(false), Is.EqualTo(opens), "and so does the game menu's entry");
    }

    [Test]
    public void TheGuideOpensOnlyInTheFieldSceneOnAFieldThatAllowsIt()
    {
        foreach (bool scene in new[] { true, false })
            foreach (var (ft, it) in new[] { (0, 0), (1, 0), (2, 0), (0, 8) })
            {
                var c = Guide(out var log);
                c.InFieldScene = () => scene;
                c.FieldEntry = () => (ft, it);
                bool want = scene && ft != 2 && it == 0;
                Assert.That(c.PickFirst(true), Is.EqualTo(want), $"scene {scene}, entry {ft}/{it}");
                Assert.That(log.Count, Is.EqualTo(want ? 1 : 0), $"scene {scene}, entry {ft}/{it}");
            }
    }

    [Test]
    public void BeforeAnyEntryTheStaticsAreZeroAndTheGuideMayOpen()
    {
        var c = Guide(out var log);
        Assert.That(c.FieldAllows(), Is.True);
        Assert.That(c.PickFirst(true), Is.True);
        Assert.That(log, Is.EqualTo(new[] { "open" }));
    }

    /// <summary>FUN_140ea1e20's display flag stops only the new open: the game menu's entry (FUN_140930b70 still true) goes on.</summary>
    [Test]
    public void TheAutoOpenFlagStopsOnlyTheNewOpen()
    {
        var c = Guide(out var log);
        c.AutoOpenOff = () => true;
        Assert.That(c.PickFirst(true), Is.False);
        Assert.That(c.PickFirst(false), Is.True);
        Assert.That(log, Is.EqualTo(new[] { "open" }));
    }

    /// <summary>UILearningQuestDialog::vfunc_28 (@0x140ea12a0, uilearningquestdialog.cpp:172) with OwnHome.HasNoHome
    /// (MyPC::HasNoHome, mypc.cpp:2075): gotoField 62000000 opens the model house only while the character has no home.</summary>
    [Test]
    public void HomeLearningQuestChecksOwnHomeBeforeOpeningModelHouse()
    {
        var c = Guide(out _);
        c.Rows.Clear();
        c.Rows[1] = new LearningQuestController.Learning(1, 1, "movie", 1, 100, 0, 62000000, 0, 0);
        var home = new OwnHome();
        c.HasNoHome = () => home.HasNoHome;
        int modelHouse = 0;
        var started = new List<int>();
        c.OpenModelHouse += () => modelHouse++;
        c.SendStart += started.Add;
        Assert.That(c.PickFirst(false), Is.True);

        // No home info -> HasNoHome true -> opens model house, sends no Quest 0x10
        c.OnCallback("onOk", Array.Empty<object>());
        Assert.That((modelHouse, started.Count), Is.EqualTo((1, 0)));

        // Home owned (HomeExpiry != 0) -> HasNoHome false -> sends Quest 0x10, does not open model house
        home.Apply(new Ms2.Net.Packets.ResponseCubeHomeInfo(1, 1, 2000001, 1, "", 12345, 0, 0, 0), 1, out _);
        Assert.That(home.HasNoHome, Is.False);
        c.OnCallback("onOk", Array.Empty<object>());
        Assert.That((modelHouse, started), Is.EqualTo((1, new[] { 1 })));
    }

    /// <summary>The guide's only quest listener slot is the completed quest's (vfunc_o178_2 @0x140ea1da0): a quest that starts,
    /// moves on, is given up or runs out of time never opens it, nor does a completed one of the types with a slot of their own.</summary>
    [Test]
    public void OnlyACompletedQuestOpensTheGuideByItself()
    {
        var types = new Dictionary<int, int> { [1] = 1, [2] = 4, [3] = 3, [4] = 5, [5] = 7, [6] = 10 };
        var none = new List<long>();
        bool Opens(int id, Func<int, Ms2.Net.Packets.QuestMessage> message)
        {
            var book = new Ms2.Net.Packets.QuestBook();
            book.Apply(new Ms2.Net.Packets.QuestMessage.Start(id, 0, false, none));
            var c = Guide(out var log);
            var detach = c.ListenToQuests(book, q => types.GetValueOrDefault(q, -1));
            book.Apply(message(id));
            c.Update();
            detach();
            return log.Count != 0;
        }
        Assert.Multiple(() =>
        {
            Assert.That(Opens(1, id => new Ms2.Net.Packets.QuestMessage.Expired(new[] { id })), Is.False, "a quest out of time");
            Assert.That(Opens(1, id => new Ms2.Net.Packets.QuestMessage.Abandon(id)), Is.False, "a quest given up");
            Assert.That(Opens(1, id => new Ms2.Net.Packets.QuestMessage.Update(id, none)), Is.False, "progress");
            Assert.That(Opens(1, id => new Ms2.Net.Packets.QuestMessage.Tracking(id, true)), Is.False, "tracking");
            Assert.That(Opens(1, _ => new Ms2.Net.Packets.QuestMessage.Start(7, 0, false, none)), Is.False, "another quest started");
            foreach (int id in types.Keys)
                Assert.That(Opens(id, q => new Ms2.Net.Packets.QuestMessage.Complete(q, 1, 0)), Is.EqualTo(id == 1), $"a completed quest of type {types[id]}");
        });
    }
}
