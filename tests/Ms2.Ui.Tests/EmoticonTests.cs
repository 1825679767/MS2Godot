using System.Xml.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The overhead emoticon (uiemoticon) run by its own ActionScript and fed by EmoticonController (needs MS2_DATA).</summary>
[DataFixture]
public class EmoticonTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static UiModel Model()
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
        }
        return new UiModel(tables);
    }

    static UiHost Load(EmoticonController c)
    {
        var m = Model();
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, m);
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
        return h;
    }

    /// <summary>The movie instance open placed in the clip's dynamic container (Emoticon.loadMovieClip), null for none.</summary>
    static object Shown(UiHost h, EmoticonController.Entity e)
    {
        var icon = h.Get(e.Clip, "m_icon");
        var dyn = h.Get(icon, "dynamicContainer");
        return Rt.ToNumber(h.Get(dyn, "numChildren")) > 0 ? h.Invoke(dyn, "getChildAt", 0) : null;
    }

    static (float, float, float)? At(EmoticonController.Actor _) => (500f, 400f, 0f);

    [Test]
    [GameData]
    public void AnEquipNpcShowsItsKindsMovieOverItsAnchor()
    {
        long now = 10_000;
        var c = new EmoticonController { TickMs = () => now };
        var h = Load(c);
        // iconName empty, kind 0xb: held, kind 0, the kind's movie (GetNpcMovieName)
        var npc = new EmoticonController.Actor { ObjectId = 1, IsNpc = true, ActorAdded = true, NpcKind = 0xb, NpcId = 11000004, Friendly = 2, Distance = 100 };
        var e = c.SpawnNpc(npc, () => NpcQuestMarks.Mark.None);
        Assert.That(e, Is.Not.Null);
        Assert.That(e.Kind, Is.EqualTo(0));
        Assert.That(e.Held, Is.True);
        c.Process(At);
        Assert.That(h.RT.Errors, Is.Empty);
        Assert.That(e.Opened, Is.EqualTo("emoticon_movie_npc_equip"));
        Assert.That(Shown(h, e), Is.Not.Null);
        Assert.That(Rt.ToBoolean(h.Get(e.Clip, "visible")), Is.True);
        // vfunc_6: the npc offset on the stage point
        Assert.That(Rt.ToNumber(h.Get(e.Clip, "x")), Is.EqualTo(500));
        Assert.That(Rt.ToNumber(h.Get(e.Clip, "y")), Is.EqualTo(400 + c.NpcOffset));
        // beyond EmoticonVisibleDistance, or not projected: hidden; back in range: opened again
        npc.Distance = c.VisibleDistance + 1;
        c.Process(At);
        Assert.That(Rt.ToBoolean(h.Get(e.Clip, "visible")), Is.False);
        npc.Distance = 100;
        c.Process(At);
        Assert.That(Rt.ToBoolean(h.Get(e.Clip, "visible")), Is.True);
        c.Process(_ => null);
        Assert.That(Rt.ToBoolean(h.Get(e.Clip, "visible")), Is.False);
    }

    [Test]
    [GameData]
    public void TheIconNameWinsOverTheKindAndEmptyHidesNothingItSet()
    {
        var c = new EmoticonController();
        var h = Load(c);
        var a = new EmoticonController.Actor { ObjectId = 1, IsNpc = true, ActorAdded = true, NpcKind = 0xb, Friendly = 1, Icon = "emoticon_movie_npc_mail" };
        var e = c.SpawnNpc(a, () => NpcQuestMarks.Mark.None);
        c.Process(At);
        Assert.That(e.Opened, Is.EqualTo("emoticon_movie_npc_mail"));
        // no icon and kind 0: nothing to show, stopped
        var b = new EmoticonController.Actor { ObjectId = 2, IsNpc = true, ActorAdded = true, NpcKind = 0, Friendly = 1 };
        var f = c.SpawnNpc(b, () => NpcQuestMarks.Mark.None);
        Assert.That(f.Kind, Is.EqualTo(4));
        Assert.That(f.Active, Is.False);
        // not friendly: no emoticon (vfunc_83)
        Assert.That(c.SpawnNpc(new EmoticonController.Actor { ObjectId = 3, IsNpc = true, ActorAdded = true, NpcKind = 0xb }, () => NpcQuestMarks.Mark.None), Is.Null);
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheQuestMarkReplacesTheNpcMovieAndEachStateResolves()
    {
        long now = 10_000;
        var quest = new QuestData { Id = 100, Type = 0 };
        var c = new EmoticonController { TickMs = () => now, QuestOf = id => id == 100 ? quest : null };
        var h = Load(c);
        var mark = new NpcQuestMarks.Mark(0, 100, 0);
        var npc = new EmoticonController.Actor { ObjectId = 1, IsNpc = true, ActorAdded = true, NpcKind = 0xb, Friendly = 1, HasQuests = true, Distance = 10 };
        var e = c.SpawnNpc(npc, () => mark);
        Assert.That(e.Kind, Is.EqualTo(1));
        c.Process(At);
        Assert.That(e.Opened, Is.EqualTo("emoticon_movie_quest_start_epic"));
        Assert.That(Shown(h, e), Is.Not.Null, "the quest start class resolves");
        // m_nE14 starts at 0, so the first tick refreshes and stamps the time; a change is then picked up after 1000 ms
        c.NpcTick(npc, () => mark);
        mark = new NpcQuestMarks.Mark(1, 100, 0);
        now += 500;
        c.NpcTick(npc, () => mark);
        Assert.That(npc.Quest.State, Is.EqualTo(0));
        now += 600;
        c.NpcTick(npc, () => mark);
        Assert.That(npc.Quest.State, Is.EqualTo(1));
        c.Process(At);
        Assert.That(e.Opened, Is.EqualTo("emoticon_movie_quest_progress"));
        Assert.That(Shown(h, e), Is.Not.Null);
        mark = new NpcQuestMarks.Mark(2, 100, 0);
        npc.QuestDirty = true;
        c.NpcTick(npc, () => mark);
        c.Process(At);
        Assert.That(e.Opened, Is.EqualTo("emoticon_movie_quest_complete_epic"));
        Assert.That(Shown(h, e), Is.Not.Null);
        // no mark left: back to the kind's movie
        mark = NpcQuestMarks.Mark.None;
        npc.QuestDirty = true;
        c.NpcTick(npc, () => mark);
        c.Process(At);
        Assert.That(e.Kind, Is.EqualTo(0));
        Assert.That(e.Opened, Is.EqualTo("emoticon_movie_npc_equip"));
        foreach (var kind in new[] { "", "_repeat", "_event" })
            foreach (var s in new[] { "start", "complete" })
            {
                var name = "emoticon_movie_quest_" + s + kind;
                h.Invoke(e.Clip, "open", name);
                Assert.That(Shown(h, e), Is.Not.Null, name);
            }
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>
    /// A quest accepted or completed changes the npc's mark on the next update, not at its next 1000 ms tick: the client's
    /// emoticon entity is a quest event listener and each event sets every npc's refresh flag (FUN_14192fbd0 -> FUN_141093e90).
    /// </summary>
    [Test]
    [GameData]
    public void AQuestEventRefreshesEveryNpcMarkOnTheNextUpdate()
    {
        long now = 10_000;
        var quest = new QuestData { Id = 100, Type = 0 };
        var c = new EmoticonController { TickMs = () => now, QuestOf = id => id == 100 ? quest : null };
        var h = Load(c);
        var mark = new NpcQuestMarks.Mark(0, 100, 0);
        var npc = new EmoticonController.Actor { ObjectId = 1, IsNpc = true, ActorAdded = true, NpcKind = 0xb, Friendly = 1, HasQuests = true, Distance = 10 };
        var other = new EmoticonController.Actor { ObjectId = 2, IsNpc = true, ActorAdded = true, NpcKind = 0xb, Friendly = 1, HasQuests = true, Distance = 10 };
        var e = c.SpawnNpc(npc, () => mark);
        c.SpawnNpc(other, () => mark);
        c.NpcTick(npc, () => mark);
        c.NpcTick(other, () => mark);
        c.Process(At);
        Assert.That(e.Opened, Is.EqualTo("emoticon_movie_quest_start_epic"));
        // the accept packet arrives: no tick time has passed, yet the very next update shows the new mark
        mark = new NpcQuestMarks.Mark(1, 100, 0);
        now += 5;
        c.NpcTick(npc, () => mark);
        Assert.That(npc.Quest.State, Is.EqualTo(0), "no event: only the 1000 ms poll asks");
        c.MarkQuestChanged();
        c.NpcTick(npc, () => mark);
        c.NpcTick(other, () => mark);
        Assert.That(npc.Quest.State, Is.EqualTo(1));
        Assert.That(other.Quest.State, Is.EqualTo(1), "every npc is asked, not one");
        c.Process(At);
        Assert.That(e.Opened, Is.EqualTo("emoticon_movie_quest_progress"));
        Assert.That(Shown(h, e), Is.Not.Null);
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>The quest packets that call the listeners the entity has (questmanager_2.cpp:1017-1073); modes 3, 4, 6 and 7 only for a quest the book had.</summary>
    [Test]
    public void OnlyTheQuestPacketsTheEntityListensToMarkTheNpcs()
    {
        var none = Array.Empty<long>();
        Assert.That(EmoticonController.QuestEventReachesEntities(new Ms2.Net.Packets.QuestMessage.Start(1, 0, false, none), false), Is.True);
        Assert.That(EmoticonController.QuestEventReachesEntities(new Ms2.Net.Packets.QuestMessage.Update(1, none), true), Is.True);
        Assert.That(EmoticonController.QuestEventReachesEntities(new Ms2.Net.Packets.QuestMessage.Update(1, none), false), Is.False, "an unknown quest");
        Assert.That(EmoticonController.QuestEventReachesEntities(new Ms2.Net.Packets.QuestMessage.Complete(1, 1, 0), true), Is.True);
        Assert.That(EmoticonController.QuestEventReachesEntities(new Ms2.Net.Packets.QuestMessage.Complete(1, 1, 0), false), Is.False, "a quest the book did not have");
        Assert.That(EmoticonController.QuestEventReachesEntities(new Ms2.Net.Packets.QuestMessage.Result(1, 0), false), Is.True);
        Assert.That(EmoticonController.QuestEventReachesEntities(new Ms2.Net.Packets.QuestMessage.Abandon(1), true), Is.True);
        Assert.That(EmoticonController.QuestEventReachesEntities(new Ms2.Net.Packets.QuestMessage.Abandon(1), false), Is.False, "an unknown quest");
        Assert.That(EmoticonController.QuestEventReachesEntities(new Ms2.Net.Packets.QuestMessage.Expired(new[] { 1 }), true), Is.True);
        Assert.That(EmoticonController.QuestEventReachesEntities(new Ms2.Net.Packets.QuestMessage.Expired(new[] { 1 }), false), Is.False, "an unknown quest");
        Assert.That(EmoticonController.QuestEventReachesEntities(new Ms2.Net.Packets.QuestMessage.Tracking(1, true), true), Is.False);
        Assert.That(EmoticonController.QuestEventReachesEntities(new Ms2.Net.Packets.QuestMessage.Pinned(new[] { 1 }), true), Is.False);
    }

    /// <summary>
    /// The quest event dispatcher sends a start, a count change and a completion of quest types 4, 3, 5, 7 and 10 to listener
    /// slots 9, 8, 10, 11 and 12 (UIQuestEventDispatcher vfunc_1 / vfunc_2 / vfunc_3, @0x141aa88e0 / @0x141aa8a30 / @0x141aa8b70),
    /// and the emoticon entity overrides only slots 1, 2, 3, 5 and 7 (uiemoticon.cpp:287-313): such a quest marks no npc
    /// before the 1000 ms poll. A result, a removal and an expiry go to slots 7 and 5 for every type; a removal or an expiry
    /// of a quest without data reaches no slot, a result does.
    /// </summary>
    [TestCase(0, true)]
    [TestCase(1, true)]
    [TestCase(3, false)]
    [TestCase(4, false)]
    [TestCase(5, false)]
    [TestCase(7, false)]
    [TestCase(10, false)]
    [GameData]
    public void AMissionTypeQuestStartCountOrCompletionMarksNoNpc(int questType, bool marks)
    {
        long now = 10_000;
        var (c, npc, _, _, tick) = MarkedNpc(() => now, d => now += d, questType);
        var none = Array.Empty<long>();
        var book = new Ms2.Net.Packets.QuestBook();
        c.WatchQuestBook(book);
        void Check(string what, bool expected, Action raise)
        {
            now += 5;
            tick();
            Assert.That(npc.QuestDirty, Is.False, what + ": the poll is not due");
            raise();
            Assert.That(npc.QuestDirty, Is.EqualTo(expected), what);
        }
        Check("start", marks, () => c.OnQuestPacket(new Ms2.Net.Packets.QuestMessage.Start(100, 0, false, none), false));
        Check("progress", marks, () => c.OnQuestPacket(new Ms2.Net.Packets.QuestMessage.Update(100, none), true));
        Check("count", marks, () => c.OnQuestProgress(100));
        Check("complete", marks, () => c.OnQuestPacket(new Ms2.Net.Packets.QuestMessage.Complete(100, 1, 0), true));
        Check("result", true, () => c.OnQuestPacket(new Ms2.Net.Packets.QuestMessage.Result(100, 0), false));
        Check("abandon", true, () => c.OnQuestPacket(new Ms2.Net.Packets.QuestMessage.Abandon(100), true));
        Check("expired", true, () => c.OnQuestPacket(new Ms2.Net.Packets.QuestMessage.Expired(new[] { 100 }), true));
        Check("no data", false, () => c.OnQuestPacket(new Ms2.Net.Packets.QuestMessage.Start(999, 0, false, none), false));
        // the client keeps no quest without data (questmanager_2.cpp:1010), so its give-up or expiry reaches no slot 5;
        // a result reaches slot 7 with the id alone (questmanager_2.cpp:1054)
        Check("no-data abandon", false, () => c.OnQuestPacket(new Ms2.Net.Packets.QuestMessage.Abandon(999), true));
        Check("no-data expired", false, () => c.OnQuestPacket(new Ms2.Net.Packets.QuestMessage.Expired(new[] { 999 }), true));
        Check("expired with one known", true, () => c.OnQuestPacket(new Ms2.Net.Packets.QuestMessage.Expired(new[] { 999, 100 }), true));
        Check("no-data result", true, () => c.OnQuestPacket(new Ms2.Net.Packets.QuestMessage.Result(999, 0), false));
        c.UnwatchQuestBook(book);
    }

    /// <summary>One quest npc with a mark that changes at the player's level or job; returns the controller, the npc and how to move the mark.</summary>
    static (EmoticonController c, EmoticonController.Actor npc, Func<NpcQuestMarks.Mark> mark, Action<NpcQuestMarks.Mark> set, Action tick) MarkedNpc(Func<long> clock, Action<long> advance, int questType = 0)
    {
        var quest = new QuestData { Id = 100, Type = questType };
        var c = new EmoticonController { TickMs = clock, QuestOf = id => id == 100 ? quest : null };
        Load(c);
        var current = new NpcQuestMarks.Mark(0, 100, 0);
        var npc = new EmoticonController.Actor { ObjectId = 1, IsNpc = true, ActorAdded = true, NpcKind = 0xb, Friendly = 1, HasQuests = true, Distance = 10 };
        c.SpawnNpc(npc, () => current);
        c.NpcTick(npc, () => current);
        return (c, npc, () => current, m => { current = m; advance(5); }, () => c.NpcTick(npc, () => current));
    }

    /// <summary>
    /// The entity's status listener (oa0_9 level, oa0_7 job, uiemoticon.cpp:275-284) asks the npc for its quest mark at once: a quest
    /// that becomes available at the new level shows its "!" on the next update, not at the next 1000 ms poll.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    [GameData]
    public void AnOwnLevelOrJobChangeRefreshesTheNpcMarkOnTheNextUpdate(bool job)
    {
        long now = 10_000;
        var (c, npc, _, set, tick) = MarkedNpc(() => now, d => now += d);
        set(new NpcQuestMarks.Mark(1, 100, 0));
        tick();
        Assert.That(npc.Quest.State, Is.EqualTo(0), "no event: only the 1000 ms poll asks");
        if (job) c.OnOwnJobChanged(); else c.OnOwnLevelChanged(9, 10);
        tick();
        Assert.That(npc.Quest.State, Is.EqualTo(1));
    }

    /// <summary>
    /// UpdateQuestProgress calls the quest listeners' vfunc_3 on every count change (questmanager_2.cpp:1416): a count that falls, or a
    /// silent recount, marks the npcs too (a collect quest ready to hand in loses its "?" when an item is dropped).
    /// </summary>
    [TestCase(false, 0L)]   // a fall: the held count 2 drops to 0
    [TestCase(true, 3L)]    // a silent rise
    [GameData]
    public void AnyQuestCountChangeOfTheBookRefreshesTheNpcMark(bool silent, long have)
    {
        long now = 10_000;
        var (c, npc, _, set, tick) = MarkedNpc(() => now, d => now += d);
        var book = new Ms2.Net.Packets.QuestBook
        {
            ConditionsOf = _ => new[] { new Ms2.Net.Packets.QuestBook.ConditionRow(3, 3, 50001625, new long[] { 50001625 }) }   // a held item (type 3), goal 3,
        };
        book.Apply(new Ms2.Net.Packets.QuestMessage.Start(100, 0, false, new long[] { 2 }));
        c.WatchQuestBook(book);
        set(new NpcQuestMarks.Mark(1, 100, 0));
        tick();
        Assert.That(npc.Quest.State, Is.EqualTo(0), "no event: only the 1000 ms poll asks");
        Assert.That(book.Recount(_ => have, silent), Is.True);
        tick();
        Assert.That(npc.Quest.State, Is.EqualTo(1));
        c.UnwatchQuestBook(book);
    }

    /// <summary>
    /// vfunc_83 with ProgressiveLoading: an ask before the actor is added gets none (the client's spawn asks after the add;
    /// before it only when the model never loaded). Nothing of the npc's asks again but a quest mark change; the spawn after
    /// the add holds the kind at once.
    /// </summary>
    [Test]
    [GameData]
    public void BeforeTheActorIsAddedNoAskMakesAnEntity()
    {
        long now = 10_000;
        var quest = new QuestData { Id = 100, Type = 0 };
        var c = new EmoticonController { TickMs = () => now, QuestOf = id => id == 100 ? quest : null };
        var h = Load(c);
        Assert.That(c.ProgressiveLoading, Is.True, "on without Optimization.xml");
        var equip = new EmoticonController.Actor { ObjectId = 1, IsNpc = true, NpcKind = 0xb, Friendly = 1, Distance = 10 };
        Assert.That(c.SpawnNpc(equip, () => NpcQuestMarks.Mark.None), Is.Null);
        var mark = NpcQuestMarks.Mark.None;
        var giver = new EmoticonController.Actor { ObjectId = 2, IsNpc = true, NpcKind = 0xb, Friendly = 1, HasQuests = true, Distance = 10 };
        Assert.That(c.SpawnNpc(giver, () => mark), Is.Null);
        // the actor is added later; nothing asks for the equip npc's emoticon again
        EmoticonController.OnActorAdded(equip);
        EmoticonController.OnActorAdded(giver);
        for (int i = 0; i < 3; i++)
        {
            now += 1100;
            c.NpcTick(equip, () => NpcQuestMarks.Mark.None);
            c.NpcTick(giver, () => mark);
        }
        c.Process(At);
        Assert.That(c.Entities, Is.Empty, "the reset quest state is no change");
        // the quest state moves off the reset value: the next 1000 ms tick makes the entity, kind 1
        mark = new NpcQuestMarks.Mark(0, 100, 0);
        now += 1100;
        c.NpcTick(giver, () => mark);
        Assert.That(c.Entities.ContainsKey(1), Is.False);
        Assert.That(c.Entities.TryGetValue(2, out var e), Is.True);
        Assert.That(e.Kind, Is.EqualTo(1));
        c.Process(At);
        Assert.That(e.Opened, Is.EqualTo("emoticon_movie_quest_start_epic"));
        Assert.That(Shown(h, e), Is.Not.Null);
        // the spawn after the actor's add: the kind is held and started
        var added = new EmoticonController.Actor { ObjectId = 4, IsNpc = true, NpcKind = 0xd, Friendly = 1, Distance = 10 };
        EmoticonController.OnActorAdded(added);
        var g = c.SpawnNpc(added, () => NpcQuestMarks.Mark.None);
        Assert.That(g, Is.Not.Null);
        Assert.That((g.Held, g.Kind), Is.EqualTo((true, 0)));
        // ProgressiveLoading off (Optimization.xml value 0): the spawn gets its entity at once
        var d = new EmoticonController { ProgressiveLoading = false };
        Load(d);
        Assert.That(d.SpawnNpc(new EmoticonController.Actor { ObjectId = 3, IsNpc = true, NpcKind = 0xb, Friendly = 1 }, () => NpcQuestMarks.Mark.None), Is.Not.Null);
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>
    /// The talk's name tag (SetNpcNameTag): the status kind with the packet's movie name, the only kind the talk scene shows;
    /// a page shown keeps it after that name tag (m_nSubMode 1) and drops it otherwise (FUN_14192f9f0), and leaving the
    /// scene drops the kind too but keeps a name not yet opened (Entity::vfunc_8).
    /// </summary>
    [Test]
    [GameData]
    public void TheTalksNameTagIsTheStatusKindUntilAnotherPageIsShown()
    {
        bool inTalk = true;
        var c = new EmoticonController { SceneHidesEmoticons = () => inTalk };
        var h = Load(c);
        var npc = new EmoticonController.Actor { ObjectId = 1, IsNpc = true, ActorAdded = true, NpcKind = 0xb, Friendly = 1, Distance = 10 };
        var e = c.SpawnNpc(npc, () => NpcQuestMarks.Mark.None);
        c.Process(At);
        Assert.That(Rt.ToBoolean(h.Get(e.Clip, "visible")), Is.False, "the talk scene hides the npc kind");
        Assert.That(c.SetNpcNameTag(npc, "emoticon_movie_quest_progress"), Is.SameAs(e));
        Assert.That(e.Kind, Is.EqualTo(2));
        c.Process(At);
        Assert.That(e.Opened, Is.EqualTo("emoticon_movie_quest_progress"));
        Assert.That(Shown(h, e), Is.Not.Null);
        Assert.That(Rt.ToNumber(h.Get(e.Clip, "y")), Is.EqualTo(400 + c.NpcOffset + 30), "vfunc_6: the status kind is 30 lower");
        Assert.That(e.Icon, Is.Empty, "the status kind's name is used once");
        c.TalkPageShown(npc, 1);
        Assert.That(e.Kind, Is.EqualTo(2));
        c.TalkPageShown(npc, 0);
        Assert.That(e.Kind, Is.EqualTo(0), "dropped, then the npc's refresh");
        Assert.That(e.Active, Is.True);
        // set again, then the scene is left before it opens: the frame drops the kind (vfunc_8: FUN_14192f8b0(4) and the
        // refresh) but not the name, so the npc kind opens with the name tag's movie name
        c.SetNpcNameTag(npc, "emoticon_movie_npc_mail");
        inTalk = false;
        c.Process(At);
        Assert.That(e.Kind, Is.EqualTo(0));
        c.Process(At);
        Assert.That(e.Opened, Is.EqualTo("emoticon_movie_npc_mail"));
        Assert.That(e.Icon, Is.EqualTo("emoticon_movie_npc_mail"), "only the status kind's open uses the name once");
        // before the actor is added (ProgressiveLoading) vfunc_83 gives none: nothing is set
        var late = new EmoticonController.Actor { ObjectId = 2, IsNpc = true, NpcKind = 0xb, Friendly = 1 };
        Assert.That(c.SetNpcNameTag(late, "emoticon_movie_npc_mail"), Is.Null);
        c.TalkPageShown(late, 0);
        Assert.That(c.Entities.ContainsKey(2), Is.False);
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void AReleasedEntityIsPooledForTheNextActor()
    {
        var c = new EmoticonController();
        var h = Load(c);
        var a = new EmoticonController.Actor { ObjectId = 1, IsNpc = true, ActorAdded = true, NpcKind = 2, Friendly = 1 };
        var e = c.SpawnNpc(a, () => NpcQuestMarks.Mark.None);
        c.Process(At);
        c.Release(1);
        Assert.That(Rt.ToBoolean(h.Get(e.Clip, "visible")), Is.False);
        var b = new EmoticonController.Actor { ObjectId = 2, IsNpc = true, ActorAdded = true, NpcKind = 3, Friendly = 1 };
        var f = c.SpawnNpc(b, () => NpcQuestMarks.Mark.None);
        Assert.That(f, Is.SameAs(e));
        Assert.That(c.ClipsMade, Is.EqualTo(1));
        c.Process(At);
        Assert.That(f.Opened, Is.EqualTo("emoticon_movie_npc_mail"));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test]
    public void TheMovieNamesFollowTheClientsTables()
    {
        var c = new EmoticonController { OfficerSymbol = k => k == 0x60 ? "green" : null };
        Assert.That(c.NpcMovieName(0xc), Is.EqualTo("emoticon_movie_npc_equip"));
        Assert.That(c.NpcMovieName(0x50), Is.EqualTo("emoticon_movie_npc_headhunter"));
        Assert.That(c.NpcMovieName(500), Is.EqualTo(""));
        Assert.That(c.NpcMovieName(0x60), Is.EqualTo("emoticon_movie_npc_green"));
        Assert.That(c.NpcMovieName(1), Is.EqualTo(""));
        Assert.That(c.QuestMovieName(1, 1), Is.EqualTo("emoticon_movie_quest_progress"));
        Assert.That(c.QuestMovieName(1, 4), Is.EqualTo(""));
        Assert.That(c.QuestMovieName(1, 0), Is.EqualTo("emoticon_movie_quest_start"));
    }

    /// <summary>
    /// The officer npcs of fameDef.xml (CFameTable): each def's officer kind is an officer npc and shows the first def's
    /// symbol (by alliance) of that kind, lower case, as "emoticon_movie_npc_{symbol}" over the npc.
    /// </summary>
    [Test]
    [GameData]
    public void AnOfficerNpcShowsItsAlliancesSymbol()
    {
        Model();
        var fame = tables.Fame;
        Assert.That(fame.Defs, Is.Not.Empty);
        foreach (var d in fame.Defs)
        {
            Assert.That(fame.IsOfficerNpc(d.OfficerNpcKind), Is.True, $"alliance {d.Alliance}");
            var first = fame.Defs.First(x => x.OfficerNpcKind == d.OfficerNpcKind);
            Assert.That(fame.GetSymbolByOfficerNpc(d.OfficerNpcKind), Is.EqualTo(first.Symbol));
            Assert.That(first.Symbol, Is.EqualTo(first.Symbol.ToLowerInvariant()).And.Not.Empty);
        }
        Assert.That(fame.IsOfficerNpc(0xb), Is.False);
        Assert.That(fame.GetSymbolByOfficerNpc(0xb), Is.EqualTo(""));

        var c = new EmoticonController { OfficerSymbol = k => fame.IsOfficerNpc(k) ? fame.GetSymbolByOfficerNpc(k) : null };
        var h = Load(c);
        var def = fame.Defs.First();
        var npc = new EmoticonController.Actor { ObjectId = 1, IsNpc = true, ActorAdded = true, NpcKind = def.OfficerNpcKind, Friendly = 2, Distance = 100 };
        var e = c.SpawnNpc(npc, () => NpcQuestMarks.Mark.None);
        Assert.That(e, Is.Not.Null);
        c.Process(At);
        Assert.That(h.RT.Errors, Is.Empty);
        Assert.That(e.Opened, Is.EqualTo("emoticon_movie_npc_" + def.Symbol));
        Assert.That(Shown(h, e), Is.Not.Null);
    }

    /// <summary>LoadFameDef's rules on a made table: an unavailable season is skipped, a later def of an alliance replaces
    /// it (its old kind stays an officer npc with no symbol), the symbol is lowered and a missing attribute is 0 / "".</summary>
    [Test]
    public void TheFameDefsFollowLoadFameDef()
    {
        var doc = XDocument.Parse("""
            <ms2>
              <season name="SkyFotress"><fame alliance="DarkWind" officerNpcKind="100" symbol="DarkWind" /></season>
              <season name="Georg" skip="1"><fame alliance="Georg" officerNpcKind="108" symbol="Georg" /></season>
              <season name="KritiasExped">
                <fame alliance="darkwind" officerNpcKind="105" symbol="MapleUnion" isExped="1" />
                <fame alliance="GreenHood" />
              </season>
            </ms2>
            """);
        var fame = new FameTable(doc, s => s.Attribute("skip") == null);
        Assert.That(fame.Defs.Select(d => d.Alliance), Is.EqualTo(new[] { 1, 5 }));
        var dark = fame.Defs.Single(d => d.Alliance == FameTable.Alliance("DarkWind"));
        Assert.That(dark, Is.EqualTo(new FameTable.Def(1, 105, "mapleunion", 1, 2)));
        Assert.That(fame.IsOfficerNpc(100), Is.True);
        Assert.That(fame.GetSymbolByOfficerNpc(100), Is.EqualTo(""));
        Assert.That(fame.GetSymbolByOfficerNpc(105), Is.EqualTo("mapleunion"));
        Assert.That(fame.IsOfficerNpc(108), Is.False);
        Assert.That(fame.Defs.Single(d => d.Alliance == 5), Is.EqualTo(new FameTable.Def(5, 0, "", 0, 2)));
        Assert.That(FameTable.Empty.Defs, Is.Empty);
    }

    /// <summary>vfunc_6: a PC's emoticon moves by its FUN_141670500 (OffsetPcChatballoon), another actor's by nothing.</summary>
    [Test]
    [GameData]
    public void APcsEmoticonMovesByItsChatBalloonOffset()
    {
        var c = new EmoticonController { NpcOffset = -30, PcOffset = -45 };
        var h = Load(c);
        EmoticonController.Entity Shows(EmoticonController.Actor a)
        {
            // what the PC's on-demand emoticon does (FUN_14192f8b0, FUN_14192f8d0, vfunc_2), here by hand
            var e = c.GetOrCreate(a);
            e.Kind = 0; e.Icon = "emoticon_movie_npc_mail"; e.Held = true; e.Active = e.Reopen = true;
            return e;
        }
        var pc = Shows(new EmoticonController.Actor { ObjectId = 1, IsPc = true, ActorAdded = true, Distance = 100 });
        var other = Shows(new EmoticonController.Actor { ObjectId = 2, ActorAdded = true, Distance = 100 });
        c.Process(At);
        Assert.That(h.RT.Errors, Is.Empty);
        Assert.That(pc.Opened, Is.EqualTo("emoticon_movie_npc_mail"));
        Assert.That(Rt.ToNumber(h.Get(pc.Clip, "y")), Is.EqualTo(400 + c.PcOffset));
        Assert.That(Rt.ToNumber(h.Get(other.Clip, "y")), Is.EqualTo(400));
    }

    /// <summary>
    /// The rock paper scissors cards (FUN_140b87ad0): a PC's entity (PC::vfunc_83, made on demand) takes kind 3 and the card's
    /// movie, started; it sits 90 above the PC's point (vfunc_6), stays over a chat balloon (vfunc_8's kind 3 exemption) and is
    /// stopped by the state's exit (FUN_140b87cc0's vfunc_3).
    /// </summary>
    [Test]
    [GameData]
    public void ARpsCardShowsAsKindThreeOverThePc()
    {
        long now = 10_000;
        var c = new EmoticonController { TickMs = () => now, PcOffset = -45 };
        var h = Load(c);
        var balloon = new ChatBalloonController.Entity { Active = true };
        var a = new EmoticonController.Actor { ObjectId = 7, IsPc = true, ActorAdded = true, Distance = 100, Balloon = () => balloon };
        Assert.That(c.PcEntity(a), Is.SameAs(c.PcEntity(a)), "made once, then kept");
        var e = c.ShowKind(a, MicroGameRpsState.EmoticonKind, MicroGameRpsState.MovieOf(1));
        Assert.That((e.Kind, e.Icon, e.Active), Is.EqualTo((3, "Emo_rpsgame_paper.swf", true)));
        c.Process(At);
        Assert.That(h.RT.Errors, Is.Empty);
        Assert.That(e.Opened, Is.EqualTo("Emo_rpsgame_paper.swf"));
        // Emoticon.open: a ".swf" name goes to loadSwf, a Loader in the static container (shown on its load's complete)
        for (int i = 0; i < 3; i++) h.Player.Tick();
        Assert.That(h.RT.Missing.Keys.Where(k => k.Contains("rpsgame")), Is.Empty);
        var holder = h.Get(h.Get(e.Clip, "m_icon"), "staticContainer");
        Assert.That(Rt.ToNumber(h.Get(holder, "numChildren")), Is.EqualTo(1));
        var loader = h.Invoke(holder, "getChildAt", 0);
        Assert.That(h.Get(h.Get(loader, "contentLoaderInfo"), "content"), Is.Not.Null, "the card's movie loads");
        Assert.That(Rt.ToBoolean(h.Get(loader, "visible")), Is.True);
        Assert.That(Rt.ToBoolean(h.Get(e.Clip, "visible")), Is.True, "kind 3 is shown over an active chat balloon");
        Assert.That(Rt.ToNumber(h.Get(e.Clip, "y")), Is.EqualTo(400 + c.PcOffset - 90));
        c.StopActor(a);
        Assert.That((e.Active, Rt.ToBoolean(h.Get(e.Clip, "visible"))), Is.EqualTo((false, false)));
        // another actor's stop leaves it
        e = c.ShowKind(a, MicroGameRpsState.EmoticonKind, MicroGameRpsState.MovieOf(0));
        c.StopActor(new EmoticonController.Actor { ObjectId = 7, IsPc = true });
        Assert.That(e.Active, Is.True);
        // the next open's removeAll takes the last card off (unloadAndStop + removeChild) before its own loadSwf: one movie shown at a time
        c.Process(At);
        for (int i = 0; i < 3; i++) h.Player.Tick();
        Assert.That(e.Opened, Is.EqualTo("Emo_rpsgame_rock.swf"));
        Assert.That(Rt.ToNumber(h.Get(holder, "numChildren")), Is.EqualTo(1));
        Assert.That(h.Invoke(holder, "getChildAt", 0), Is.Not.SameAs(loader));
    }
}
