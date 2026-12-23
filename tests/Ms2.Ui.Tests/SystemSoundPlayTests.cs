using System.Reflection;
using System.Xml.Linq;
using Ms2.Audio;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;
using QuestRecord = Ms2.Quest.QuestRecord;

namespace Ms2.Ui.Tests;

/// <summary>System sounds the client plays from its code at one place each: the windows' own open and close sounds, the quest chapter,
/// the made design, the arcade dance pick and a hider's jump.</summary>
[NonParallelizable]   // sets UiSound.Requested
[DataFixture]
public class SystemSoundPlayTests
{
    readonly List<string> played = new();

    [SetUp]
    public void Listen() { played.Clear(); UiSound.Requested = (name, _) => played.Add(name); }

    [TearDown]
    public void Leave() => UiSound.Requested = null;

    static string Sound(Type controller, string name)
    {
        var c = Activator.CreateInstance(controller, BindingFlags.CreateInstance | BindingFlags.Public | BindingFlags.Instance | BindingFlags.OptionalParamBinding, null, Array.Empty<object>(), null);
        return (string)typeof(UiController).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c);
    }

    // m_c8 / m_d0 of the dialogs' constructors; UIObjectStoreDialog leaves UIDialog's own
    [TestCase(typeof(StoreDialogController), "store_dialog_open", "store_dialog_close")]
    [TestCase(typeof(ReportDialogController), "System_ReportOpen", "System_ReportClose")]
    [TestCase(typeof(ObjectStoreDialogController), "dialog_open", "dialog_close")]
    public void TheWindowHasItsOwnOpenAndCloseSound(Type controller, string open, string close)
    {
        Assert.That(Sound(controller, "DialogOpenSound"), Is.EqualTo(open));
        Assert.That(Sound(controller, "DialogCloseSound"), Is.EqualTo(close));
    }

    sealed class State : IQuestState
    {
        readonly List<QuestRecord> records = new() { new QuestRecord(50001, 1, 0, 0, 0, false, false) };
        public IReadOnlyList<QuestRecord> Records => records;
        public QuestRecord Get(int questId) => questId == 50001 ? records[0] : null;
        public bool CanStart(int questId) => false;
        public int PlayerLevel => 10;
        public long CharacterId => 7;
        public bool NpcFieldOpen(int npcId, int fieldId) => false;
    }

    [Test, GameData]
    public void AClickedChapterPlaysOpenOrClose()
    {
        var t = new QuestTable("KR", _ => true);
        t.AddQuests(XDocument.Parse(@"<ms2><quest id=""50001""><basic chapterID=""99999"" questType=""0"" standardLevel=""1"" /><require quest="""" /><start npc=""0"" /></quest></ms2>"));
        t.BuildIndexes();
        var log = new QuestLog(t, new State());
        var c = new QuestDialogController { Log = log, OpenSubTab = 1 };
        var packs = TestData.Packs(DataSets.Dir());
        var (rt, p) = TestData.Movies(packs).Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, new UiModel(GameTables.Shared(packs, "en"))) { ClientStageW = 1920, ClientStageH = 1080 };
        Assert.That(h.Load(), Is.True, string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        played.Clear();
        bool open = log.IsChapterOpen(99999);
        c.OnCallback("onSelectChapter", new object[] { 99999 });
        c.OnCallback("onSelectChapter", new object[] { 99999 });
        string[] expected = open ? new[] { "QuestChapter_Close", "QuestChapter_Open" } : new[] { "QuestChapter_Open", "QuestChapter_Close" };
        Assert.That(played.Where(s => s.StartsWith("QuestChapter", StringComparison.Ordinal)), Is.EqualTo(expected));
    }

    [Test]
    public void AMadeDesignPlaysItsVoice()
    {
        new UgcItemEditDialogController(null).MadeSound();
        Assert.That(played, Is.EqualTo(new[] { "PC_make_ugcItem" }));
    }

    [Test, GameData]
    public void TheArcadeDancePickClicks()
    {
        var codes = new List<int>();
        var c = new MicroGameCoupleDanceController { Send = _ => { }, PlayArcade = codes.Add };
        var packs = TestData.Packs(DataSets.Dir());
        var (rt, p) = TestData.Movies(packs).Open(c.Movie, r => r.Budget = 20_000_000);
        var h = new UiHost(p, c, new UiModel(GameTables.Shared(packs, "en")));
        Assert.That(h.Load(), Is.True, string.Join("; ", rt.Errors));
        c.Show(1, 9);
        played.Clear(); codes.Clear();
        c.OnCallback("onSelectDance", new object[] { 0 });      // not among the three shown
        Assert.That(played, Has.None.EqualTo("System_PinkBeans_Arcade_Click_01"));
        c.OnCallback("onSelectDance", new object[] { 2 });
        Assert.That(codes, Has.Count.EqualTo(1));
        Assert.That(played.Count(s => s == "System_PinkBeans_Arcade_Click_01"), Is.EqualTo(1));
    }

    [Test]
    public void AHidersJumpSounds() =>
        Assert.That(HudSource.File("../net/LiveSession.cs"),
            Does.Contain("if (mode == 0 && arg == 6 && OwnHideAndSeek is { Team: 1 }) Ms2.Ui.UiSound.Play(\"System_HideNSeek_Jump_01\");"));

    sealed class Builder : ICubeCraftOwner, ICubeCells
    {
        public bool IsLocal => true;
        public System.Numerics.Vector3 Point => default;
        public float RotZ { get; set; }
        public float TargetYaw => 0f;
        public int StateId => 1;
        public ICubeCells Cubes => this;
        public bool HasCubeAtKey(int key) => false;
    }

    (Builder, CubeCraftState) Craft(int craftMode)
    {
        var o = new Builder();
        var c = new CubeCraftState { Owner = o };
        c.NewPc();
        c.ModelAttached();
        c.Set(2, craftMode, new CubeItemInfo { ItemId = 50100001 }, dead: false);
        played.Clear();
        return (o, c);
    }

    /// <summary>cubecraft_2.cpp:1574-1589: every step to another cell but the craft's first.</summary>
    [Test]
    public void TheBuildGuideSoundsOnEachCellAfterTheFirst()
    {
        var (o, c) = Craft(0);
        c.Update();
        Assert.That(played, Is.Empty, "the start's own cell");
        o.RotZ = 90f; c.Update();
        Assert.That(played, Is.Empty, "the first step");
        o.RotZ = 180f; c.Update(); c.Update();
        Assert.That(played, Is.EqualTo(new[] { "ugc_moveblock" }), "once for the next cell");
        o.RotZ = 270f; c.Update();
        Assert.That(played, Has.Count.EqualTo(2));
        c.Set(2, 0, new CubeItemInfo { ItemId = 50100002 }, dead: false);
        played.Clear();
        o.RotZ = 0f; c.Update();
        Assert.That(played, Is.Empty, "a new craft starts silent again");
    }

    [Test]
    public void AHeldLiftStepsSilently()
    {
        var (o, c) = Craft(2);
        for (int i = 1; i < 9; i++) { o.RotZ = i % 4 * 90f; c.Update(); }
        Assert.That(played, Is.Empty);
    }

    static MaidRecord Maid(long uid, byte value4C = 1) =>
        new(0, 0, uid, 0, 0, 0, 50800001, 1, value4C, 50, 2, 10, 90_000, Array.Empty<int>(), MaidProfile.Empty);

    /// <summary>uiupperhuddialog.cpp:710-731: only an own maid with m_n4c, a craft of a known recipe and its time gone.</summary>
    [Test]
    public void AReadyCraftCountsForItsOwnMaid()
    {
        var book = new MaidBook();
        book.Apply(new UserMaidPacket.List(new[] { Maid(1), Maid(2), Maid(3, 0), Maid(4), Maid(5) }));
        book.Apply(new MaidCraftItemPacket.List(new[]
        {
            new ManufactureRecord(0, 1, 7, 1000, 60, 60), new ManufactureRecord(0, 2, 7, 1001, 60, 60), new ManufactureRecord(0, 3, 7, 1000, 60, 60),
            new ManufactureRecord(0, 4, 8, 1000, 60, 60), new ManufactureRecord(0, 9, 7, 1000, 60, 60),
        }));
        Assert.That(book.CountReady(id => id == 7, 1059), Is.Zero);
        Assert.That(book.CountReady(id => id == 7, 1060), Is.EqualTo(1));
        Assert.That(book.CountReady(id => id == 7, 1061), Is.EqualTo(2));
        Assert.That(book.CountReady(_ => true, 1061), Is.EqualTo(3));
    }

    [Test, GameData]
    public void AFinishedMaidCraftSoundsOnceAndSetsTheBadge()
    {
        var model = HudTests.Model();
        int recipe = Enumerable.Range(1, 200000).FirstOrDefault(id => model.Tables.MaidRecipe(id) != null);
        if (recipe == 0) Assert.Ignore("no maid recipe in this data");
        long now = 1000;
        var book = new MaidBook();
        book.Apply(new UserMaidPacket.List(new[] { Maid(1), Maid(2) }));
        book.Apply(new MaidCraftItemPacket.List(new[] { new ManufactureRecord(0, 1, recipe, 900, 60, 60), new ManufactureRecord(0, 2, recipe, 1000, 60, 60) }));
        var c = new UpperHudController { Maids = () => book, ServerTime = () => now };
        var h = HudTests.Load(c, model);
        var button = (AsDisplayObject)h.Child("m_maidStatusButton");
        bool Badge() => ((AsDisplayObject)h.Child("badge", button)).visible;
        Assert.That((c.MaidReady, Badge()), Is.EqualTo((1, true)), "ready at the load");
        Assert.That(played, Has.None.EqualTo("maid_Finish"), "the load is silent");
        now = 1060;
        c.Process(10_000); c.Process(11_000); c.Process(12_000);
        Assert.That(c.MaidReady, Is.EqualTo(2));
        Assert.That(played.Count(s => s == "maid_Finish"), Is.EqualTo(1));
        book.Apply(new MaidCraftItemPacket.List(Array.Empty<ManufactureRecord>()));
        c.Process(13_000);
        Assert.That((c.MaidReady, Badge()), Is.EqualTo((0, false)));
        Assert.That(played.Count(s => s == "maid_Finish"), Is.EqualTo(1), "taken: no sound");
        Assert.That(HudSource.File("HudScene.cs"), Does.Contain("Maids = () => Ms2Godot.Net.LiveSession.Instance?.Maids"));
    }

    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void EveryPlayedKeyHasARow(string variable)
    {
        using var packs = new PackSet(DataSets.Dir());
        var table = SystemSoundTable.Parse(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", "table/systemsound.xml")));
        foreach (string key in new[] { "store_dialog_open", "store_dialog_close", "System_ReportOpen", "System_ReportClose", "QuestChapter_Open", "QuestChapter_Close",
                                       "PC_make_ugcItem", "System_PinkBeans_Arcade_Click_01", "System_HideNSeek_Jump_01", "Telescope_Find",
                                       CubeCraftState.MoveSound, InventoryController.ChangeDaggerSound, UpperHudController.MaidFinishSound })
            Assert.That(table.Find(key), Is.Not.Null, key);
    }
}
