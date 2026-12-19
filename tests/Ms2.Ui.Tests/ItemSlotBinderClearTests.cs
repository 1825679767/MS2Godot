using System.Text.Json.Nodes;
using System.Xml.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// When the binder's slots are dropped (needs MS2_DATA). FUN_140d43990 -> DestroyItemInfoSlot -> Unk_NotifyContext::UnregisterBinding
/// -> BindData::ClearBinding (notifycontext.cpp:83) calls each bound setter with null while the movie's closure is still alive, so a
/// clear in the unload hook (vfunc_26) still reaches the movie's setters. A clear of another movie's slots, after this movie was
/// unloaded, does not. UILearningQuestDialog::SetQuestData (@0x140ea15d0, byte-matched) binds without a clear; only vfunc_67
/// (@0x140ea1220, the close) clears, so a quest picked after another keeps the first one's slots until the close.
/// </summary>
[DataFixture]
public class ItemSlotBinderClearTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    const int ChatItem = 20800001;     // a SuperWorldChat item in both data sets

    static UiModel Model()
    {
        if (packs == null) { packs = TestData.Packs(DataSets.Dir()); src = TestData.Movies(packs); }
        var model = new UiModel(GameTables.Shared(packs, "en"));
        Assume.That(model.Tables.Items.Get(ChatItem), Is.Not.Null, "item " + ChatItem);
        return model;
    }

    /// <summary>Binds one slot at the load and clears the binder in its unload hook.</summary>
    sealed class UnloadClear : UiController
    {
        public override string Movie => "uiselectsuperworldchatdialog";
        protected override string EntityMethod => "";
        public override AsObject FindEntity() => FindByClass("scaleform.ms2.controls.dialog.SelectSuperWorldChatDialog");
        public override string TypeName => "SelectSuperWorldChatDialog";
        public ItemSlotBinder Binder;
        public string Slot;

        public override void OnLoadComplete()
        {
            base.OnLoadComplete();
            Binder = new ItemSlotBinder(Model, TypeName);
            Slot = Binder.BindNewItem(ChatItem, 1, 3);
        }

        protected internal override void OnUnload() => Binder?.Clear();
    }

    static (UiHost H, UnloadClear C) Load(UiModel model)
    {
        var c = new UnloadClear();
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        Assert.That(c.Slot, Is.Not.Empty);
        return (h, c);
    }

    /// <summary>A setter bound under <paramref name="name"/> through the movie's DataBinding.createBindingImpl; each call's value.</summary>
    static List<object> BindSetter(UiHost h, string name)
    {
        var got = new List<object>();
        var create = (AsFunction)h.RT.GetProperty(h.RT.GetClass("scaleform.clik.data.DataBinding"), Name.Public("createBindingImpl"));
        create.Call(null, new object[] { name, new AsPlainFunction(h.RT, new NativeMethod("setter", (_, a) => { got.Add(a.Length > 0 ? a[0] : "none"); return null; })), null });
        return got;
    }

    [Test]
    [GameData]
    public void AClearInTheUnloadHookStillGivesTheMoviesSetterNull()
    {
        var model = Model();
        var (h, c) = Load(model);
        var got = BindSetter(h, c.Slot);
        Assert.That(got, Has.Count.EqualTo(1), "the bind pushes the slot");
        Assert.That(Rt.IsNullish(got[0]), Is.False, "the bound item");
        h.Unload();
        Assert.That(model.ItemSlots.ContainsKey(c.Slot), Is.False, "the hook's clear unregistered the slot");
        Assert.That(got, Has.Count.EqualTo(2), "the clear reached the setter");
        Assert.That(Rt.IsNullish(got[1]), Is.True, "with null (BindData::ClearBinding)");
    }

    [Test]
    [GameData]
    public void AnUnloadedMovieGetsNoClearOfASlotDroppedLater()
    {
        var model = Model();
        var (h, _) = Load(model);
        var other = new ItemSlotBinder(model, "Other");
        string name = other.BindNewItem(ChatItem, 1, 1);
        var got = BindSetter(h, name);
        h.Unload();
        Assert.That(got, Has.Count.EqualTo(1), "the unload does not touch a slot it did not clear");
        other.Clear();
        Assert.That(model.ItemSlots.ContainsKey(name), Is.False);
        Assert.That(got, Has.Count.EqualTo(1), "the unloaded movie no longer listens");
    }

    sealed class State : IQuestState
    {
        public IReadOnlyList<QuestRecord> Records => new List<QuestRecord>();
        public QuestRecord Get(int questId) => null;
        public bool CanStart(int questId) => true;
        public int PlayerLevel => 50;
        public long CharacterId => 1;
        public bool NpcFieldOpen(int npcId, int fieldId) => false;
    }

    [Test]
    [GameData]
    public void APickedLearningQuestKeepsTheSlotsOfTheOneBeforeUntilTheClose()
    {
        var model = Model();
        var table = new QuestTable("", null);
        table.AddQuests(XDocument.Parse($@"<ms2>
            <quest id=""100""><basic questType=""0"" /><require /><acceptReward><v code=""{ChatItem}"" rank=""1"" count=""1"" /></acceptReward></quest>
            <quest id=""101""><basic questType=""0"" /><require /><acceptReward><v code=""{ChatItem}"" rank=""1"" count=""2"" /></acceptReward></quest>
            </ms2>"));
        table.BuildIndexes();
        Assume.That(table.Quest(100)?.AcceptRewards, Has.Count.EqualTo(1), "the accept reward row");
        var c = new LearningQuestController { Table = table, State = new State(), HasLocalPlayer = () => true, PlayerLevel = () => 50 };
        c.Rows[1] = new LearningQuestController.Learning(1, 1, "movie", 1, 100, 0, 2000001, 0, 0);
        c.Rows[2] = new LearningQuestController.Learning(2, 1, "movie", 1, 101, 0, 2000001, 0, 0);
        var p = new Player(new Runtime(), new JsonObject
        {
            ["movie"] = "test", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new JsonObject(), ["root"] = new JsonObject { ["frames"] = 1 },
        });
        var h = new UiHost(p, c, model);
        h.Entity = h.Obj(("a", 1));
        string[] Slots() => model.ItemSlots.Keys.Where(k => k.StartsWith(c.TypeName + "_", StringComparison.Ordinal)).OrderBy(k => k).ToArray();

        c.OnCallback("onSelectQuest", new object[] { 100u, 1 });
        var first = Slots();
        Assert.That(first, Has.Length.EqualTo(1), "quest 100's accept reward");
        c.OnCallback("onSelectQuest", new object[] { 101u, 2 });
        var both = Slots();
        Assert.That(both, Has.Length.EqualTo(2), "SetQuestData binds without a clear: quest 100's slot stays");
        Assert.That(both, Does.Contain(first[0]));
        c.Close();
        Assert.That(Slots(), Is.Empty, "vfunc_67 clears every slot");
    }
}
