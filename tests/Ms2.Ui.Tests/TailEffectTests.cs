using System.Numerics;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The tails of the additional effects (CTailEffectObject, taileffectobject.cpp; PC::AddAdditionalTailEffect @0x141663ef0
/// and its modify / remove, pc.cpp:2422-2458, from AdditionalCliList::Add / Remove / DecodeModifyPacket,
/// additionalcli_2.cpp:205, :255, :295).</summary>
[DataFixture]
public class TailEffectTests
{
    sealed class Links : ITailLinks
    {
        public readonly List<string> Log = new();
        int next = 1;
        public int Spawn(string effect, int ownerId, bool visible, Vector3 at, float turn, float scale)
        {
            Log.Add($"spawn {effect} {ownerId} {visible} {at.X:0.##} {at.Y:0.##} {at.Z:0.##}");
            return next++;
        }
        public void Place(int link, Vector3 at, float turn, float scale) { }
        public void SetAlpha(int link, float alpha) => Log.Add($"alpha {link} {alpha}");
        public void SetVisible(int link, bool visible) => Log.Add($"visible {link} {visible}");
        public void Stop(int link) => Log.Add($"stop {link}");
        public void InsertAt(string effect, Vector3 at, float scale) => Log.Add($"insert {effect} {at.X:0.##} {at.Y:0.##} {at.Z:0.##} {scale}");
        /// <summary>A link node carried along by its parent: its place now, else the placed one.</summary>
        public readonly Dictionary<int, (Vector3 At, float Turn, float Scale)> Carried = new();
        public (Vector3 At, float Turn, float Scale) Current(int link, Vector3 at, float turn, float scale) =>
            Carried.TryGetValue(link, out var c) ? c : (at, turn, scale);
    }

    static readonly TailEffectData Row = new() { Id = 1001, EffectPath = "link.xml", EndEffectPath = "end.xml", Distance = 30f, Speed = 0.5f };

    static TailOwner At(float x, float y, float turn = 0f, float scale = 1f) => new(9, new Vector3(x, y, 0), turn, scale);

    [Test]
    public void NewLinksStandSpacingBehindTheLastAlongItsForwardAxis()
    {
        var links = new Links();
        var t = new TailEffectChain(links, Row);
        t.SetCount(2);
        t.Update(At(100, 200));
        Assert.That(t.LinkCount, Is.EqualTo(2));
        // turn 0: forward (0, -1, 0), so behind is +y
        Assert.That(t.LinkAt(0).At, Is.EqualTo(new Vector3(100, 230, 0)));
        Assert.That(t.LinkAt(1).At, Is.EqualTo(new Vector3(100, 260, 0)));
        Assert.That(links.Log, Is.EqualTo(new[] { "spawn link.xml 9 True 100 230 0", "alpha 1 1", "spawn link.xml 9 True 100 260 0", "alpha 2 1" }));

        // a quarter turn: forward (1, 0, 0), behind is -x, at the owner's scale
        var u = new TailEffectChain(new Links(), Row);
        u.SetCount(1);
        u.Update(At(0, 0, MathF.PI / 2, 2f));
        Assert.That(u.LinkAt(0).At.X, Is.EqualTo(-60f).Within(1e-4));
        Assert.That(u.LinkAt(0).At.Y, Is.EqualTo(0f).Within(1e-4));
        Assert.That(u.LinkAt(0).Scale, Is.EqualTo(2f));
    }

    [Test]
    public void ALinkFallingBackStepsTowardTheOneBeforeItAndFacesIt()
    {
        var t = new TailEffectChain(new Links(), Row);
        t.SetCount(2);
        t.Update(At(0, 0));
        // within spacing + 1: nothing moves
        t.Update(At(0, -1));
        Assert.That(t.LinkAt(0).At, Is.EqualTo(new Vector3(0, 30, 0)));
        // the owner 100 ahead: the first link's gap is 130, its step (130 - 30) / 30 * 0.5 toward the owner
        t.Update(At(0, -100));
        float step = (130f - 30f) / 30f * 0.5f;
        Assert.That(t.LinkAt(0).At.Y, Is.EqualTo(30f - step).Within(1e-4));
        Assert.That(t.LinkAt(0).Turn, Is.EqualTo(0f).Within(1e-5), "the gap -y: atan2 -90 plus 90");
        // the second measures from the first's new place: its gap 30 + step is past spacing + 1, so it steps too
        float gap2 = 60f - (30f - step);
        Assert.That(t.LinkAt(1).At.Y, Is.EqualTo(60f - (gap2 - 30f) / 30f * 0.5f).Within(1e-4));
        // a gap within spacing + 1 stays: the owner one more unit ahead
        var w = new TailEffectChain(new Links(), Row);
        w.SetCount(2);
        w.Update(At(0, 0));
        w.Update(At(0, -2));
        Assert.That(w.LinkAt(1).At, Is.EqualTo(new Vector3(0, 60, 0)));
        // owner off to +x: the first link turns to face it
        var u = new TailEffectChain(new Links(), Row);
        u.SetCount(1);
        u.Update(At(0, 0));
        u.Update(At(200, 30));
        Assert.That(u.LinkAt(0).Turn, Is.EqualTo(MathF.PI / 2).Within(1e-5));
    }

    /// <summary>CTailEffectObject::FUN_140acf8f0 @0x140acf8f0 (taileffectobject.cpp:289-337): zero distance or zero scale must not divide by zero into NaN/Infinity.</summary>
    [Test]
    public void FollowGuardsZeroDistanceAndZeroScaleAgainstNonFiniteTransforms()
    {
        var zeroDist = new TailEffectData { Id = 6, EffectPath = "link.xml", Distance = 0f, Speed = 0.5f };
        var t = new TailEffectChain(new Links(), zeroDist);
        t.SetCount(1);
        t.Update(At(0, 0));
        t.Update(At(100, 0));
        Assert.That(float.IsFinite(t.LinkAt(0).At.X), Is.True, "zero distance X");
        Assert.That(float.IsFinite(t.LinkAt(0).At.Y), Is.True, "zero distance Y");

        var s = new TailEffectChain(new Links(), Row);
        s.SetCount(1);
        s.Update(At(0, 0, scale: 0f));
        s.Update(At(100, 0, scale: 0f));
        Assert.That(float.IsFinite(s.LinkAt(0).At.X), Is.True, "zero scale X");
        Assert.That(float.IsFinite(s.LinkAt(0).At.Y), Is.True, "zero scale Y");
    }

    [Test]
    public void ARowChangeRemakesTheWantedLinksFromTheNewRowAndNoRowKeepsTheOld()
    {
        // FUN_140ad0120 (taileffectobject.cpp:394-403), what the window avatar's tail preview runs after SetCount
        var links = new Links();
        var t = new TailEffectChain(links, Row);
        t.SetCount(2);
        t.Update(At(0, 0));
        links.Log.Clear();
        Assert.That(t.SetData(null, At(0, 0)), Is.False);
        Assert.That((t.Data, t.LinkCount, links.Log.Count), Is.EqualTo((Row, 2, 0)), "no row: the old row and links stay");
        var other = new TailEffectData { Id = 1002, EffectPath = "other.xml", Distance = 20f, Speed = 0.5f };
        t.SetCount(3);
        Assert.That(t.SetData(other, At(0, 0, 0f, 2f)), Is.True);
        Assert.That(t.Data, Is.SameAs(other));
        Assert.That(t.LinkCount, Is.EqualTo(3), "the wanted count at once, no Update needed");
        Assert.That(links.Log, Is.EqualTo(new[]
        {
            "stop 2", "insert end.xml 0 60 0 1", "stop 1", "insert end.xml 0 30 0 1",
            "spawn other.xml 9 True 0 40 0", "alpha 3 1", "spawn other.xml 9 True 0 80 0", "alpha 4 1",
            "spawn other.xml 9 True 0 120 0", "alpha 5 1",
        }), "the old links end with the old row's end effect, the new ones stand the new row's spacing apart");
    }

    [Test]
    public void TheCountIsClampedAndAShrinkPlaysTheEndEffectWhereTheLinksStood()
    {
        var links = new Links();
        var t = new TailEffectChain(links, Row);
        t.SetCount(31);
        Assert.That(t.Count, Is.EqualTo(30));
        t.SetCount(-1);
        Assert.That(t.Count, Is.EqualTo(0));
        t.SetCount(3);
        t.Update(At(0, 0));
        links.Log.Clear();
        t.SetCount(1);
        t.Update(At(0, 0));
        Assert.That(t.LinkCount, Is.EqualTo(1));
        Assert.That(links.Log, Is.EqualTo(new[] { "stop 3", "insert end.xml 0 90 0 1", "stop 2", "insert end.xml 0 60 0 1" }), "the last first");
        links.Log.Clear();
        t.Clear();
        Assert.That((t.Count, t.LinkCount), Is.EqualTo((0, 0)));
        Assert.That(links.Log, Is.EqualTo(new[] { "stop 1", "insert end.xml 0 30 0 1" }));
        // the destructor's removal plays no end effect
        var d = new TailEffectChain(links, Row);
        d.SetCount(1);
        d.Update(At(0, 0));
        links.Log.Clear();
        d.Destroy();
        Assert.That(links.Log, Is.EqualTo(new[] { "stop 4" }));
    }

    [Test]
    public void AnOwnerRootedChainNeverFollowsAndReadsItsLinksWhereTheyRideNow()
    {
        // AvatarPC (0x6200044): links under the owner's root, no follow step (taileffectobject.cpp:295), the next link's base
        // and the end effect's place from the link node's world translate now (:197-204, :251)
        var links = new Links();
        var t = new TailEffectChain(links, Row, ownerRooted: true);
        t.SetCount(1);
        t.Update(At(100, 200));
        Assert.That(t.LinkAt(0).At, Is.EqualTo(new Vector3(100, 230, 0)));
        for (int i = 0; i < 10; i++) t.Update(At(900, -400, 1f));
        Assert.That(t.LinkAt(0).At, Is.EqualTo(new Vector3(100, 230, 0)), "no follow: the link stays where it was placed");

        links.Carried[1] = (new Vector3(500, 600, 7), 0f, 1f);       // the owner's root moved it
        t.SetCount(2);
        t.Update(At(500, 570));
        Assert.That(t.LinkAt(1).At, Is.EqualTo(new Vector3(500, 630, 7)), "the next link stands behind the first one's place now");
        links.Carried[2] = (new Vector3(-5, -6, 8), 0f, 2f);
        t.SetCount(1);
        t.Update(At(500, 570));
        Assert.That(links.Log[^1], Is.EqualTo("insert end.xml -5 -6 8 2"), "the end effect plays where the removed link rides now");

        var free = new TailEffectChain(new Links(), Row);
        free.SetCount(1);
        free.Update(At(100, 200));
        free.Update(At(900, -400, 1f));
        Assert.That(free.LinkAt(0).At, Is.Not.EqualTo(new Vector3(100, 230, 0)), "a field PC's link follows");
    }

    [Test]
    public void ShowHideAndAlphaReachEachLinkOnlyOnAChange()
    {
        var links = new Links();
        var t = new TailEffectChain(links, Row);
        t.SetCount(2);
        t.Update(At(0, 0));
        links.Log.Clear();
        t.SetVisible(true);
        t.SetAlpha(1f + 1e-7f);
        Assert.That(links.Log, Is.Empty);
        t.SetVisible(false);
        t.SetAlpha(0.5f);
        Assert.That(links.Log, Is.EqualTo(new[] { "visible 1 False", "visible 2 False", "alpha 1 0.5", "alpha 2 0.5" }));
        // a link made while hidden starts hidden at the tail's alpha
        links.Log.Clear();
        t.SetCount(3);
        t.Update(At(0, 0));
        Assert.That(links.Log, Is.EqualTo(new[] { "spawn link.xml 9 False 0 90 0", "alpha 3 0.5" }));
    }

    sealed class Body : IBuffBody
    {
        public bool Pc = true;
        public readonly List<string> Log = new();
        public bool IsPc => Pc;
        public bool IsLocalPlayer => false;
        public bool IsDead => false;
        public bool HiddenFromLocal => false;
        public void SetShadow(bool on) { }
        public void SetListHidden(bool hidden) { }
        public void SetHideReason3(bool on) { }
        public void SetAlpha(float alpha) { }
        public void SetScale(float multiplier, float dt) { }
        public void AddTail(uint additionalId, int tailId, int overlapCount) => Log.Add($"add {additionalId} {tailId} {overlapCount}");
        public void SetTailCount(uint additionalId, int overlapCount) => Log.Add($"count {additionalId} {overlapCount}");
        public void RemoveTail(uint additionalId) => Log.Add($"remove {additionalId}");
        public void ClearTails() => Log.Add("clear");
    }

    static readonly AdditionalLevelData Tailed = new() { Level = 1, TailEffect = 1001, MaxBuffCount = 5 };
    static readonly AdditionalLevelData Plain = new() { Level = 1 };
    static AdditionalLevelData Level(uint id, ushort level) => id switch { 1 => Tailed, 2 => Plain, _ => null };

    static BuffPacket Add(int key, uint id, int count = 1) => new(BuffPacket.Add, 5, key, 7, 0, new BuffState(0, 1000, id, 1, count, 1), 0);

    [Test]
    public void TheListAddsCountsAndRemovesAPcsTailByEffectId()
    {
        var body = new Body();
        var list = new AdditionalBuffList(Level) { Body = body };
        list.Apply(Add(1, 1, 2));
        list.Apply(Add(2, 2));
        list.Apply(new BuffPacket(BuffPacket.Modify, 5, 1, 7, BuffPacket.ModifyState, new BuffState(0, 1000, 1, 1, 4, 1), null));
        list.Apply(new BuffPacket(BuffPacket.Remove, 5, 2, 7, 0, null, null));
        list.Apply(new BuffPacket(BuffPacket.Remove, 5, 1, 7, 0, null, null));
        Assert.That(body.Log, Is.EqualTo(new[] { "add 1 1001 2", "count 1 4", "remove 1" }));

        var npc = new Body { Pc = false };
        var l2 = new AdditionalBuffList(Level) { Body = npc };
        l2.Apply(Add(1, 1, 2));
        l2.ClearAll();
        Assert.That(npc.Log, Is.Empty, "the client's DynamicCast<PC>");
    }

    sealed class WiredBody : IBuffBody
    {
        public readonly BuffTailSet Tails;
        public WiredBody(ITailLinks links) => Tails = new BuffTailSet(links, id => id == 1001 ? Row : null);
        public bool IsPc => true;
        public bool IsLocalPlayer => true;
        public bool IsDead => false;
        public bool HiddenFromLocal => false;
        public void SetShadow(bool on) { }
        public void SetListHidden(bool hidden) { }
        public void SetHideReason3(bool on) { }
        public void SetAlpha(float alpha) { }
        public void SetScale(float multiplier, float dt) { }
        public void AddTail(uint additionalId, int tailId, int overlapCount) => Tails.Add(additionalId, tailId, overlapCount);
        public void SetTailCount(uint additionalId, int overlapCount) => Tails.SetCount(additionalId, overlapCount);
        public void RemoveTail(uint additionalId) => Tails.Remove(additionalId);
        public void ClearTails() => Tails.Clear();
    }

    [Test]
    public void ClearAllClearsTailsSoReAddingSameEffectTakesTheNewOverlapCount()
    {
        var body = new Body();
        var list = new AdditionalBuffList(Level) { Body = body };
        list.Apply(Add(1, 1, 2));
        list.ClearAll();
        Assert.That(body.Log, Is.EqualTo(new[] { "add 1 1001 2", "clear" }));

        var wired = new WiredBody(new Links());
        var l2 = new AdditionalBuffList(Level) { Body = wired };
        l2.Apply(Add(1, 1, 2));
        Assert.That(wired.Tails.Of(1)?.Count, Is.EqualTo(2));
        l2.ClearAll();
        Assert.That(wired.Tails.Count, Is.EqualTo(0));
        l2.Apply(Add(1, 1, 4));
        Assert.That(wired.Tails.Of(1)?.Count, Is.EqualTo(4), "re-added after ClearAll uses the new overlap count");
    }

    [Test]
    public void TheSetKeepsOneTailPerEffectIdAndHandsOnTheBodysHideAndAlpha()
    {
        var links = new Links();
        var set = new BuffTailSet(links, id => id == 1001 ? Row : null);
        set.Add(7, 0, 3);
        set.Add(7, 1002, 3);
        Assert.That(set.Count, Is.EqualTo(0), "no tail id or no row: nothing");
        set.SetVisible(false);
        set.SetAlpha(0.25f);
        set.Add(7, 1001, 3);
        set.Add(7, 1001, 5);
        Assert.That(set.Count, Is.EqualTo(1));
        Assert.That(set.Of(7).Count, Is.EqualTo(3), "an id already held keeps its tail");
        Assert.That((set.Of(7).Visible, set.Of(7).Alpha), Is.EqualTo((false, 0.25f)));
        set.SetCount(7, 1);
        set.Update(At(0, 0));
        Assert.That(set.Of(7).LinkCount, Is.EqualTo(1));
        set.Remove(7);
        Assert.That(set.Count, Is.EqualTo(0));
        Assert.That(links.Log[^2..], Is.EqualTo(new[] { "stop 1", "insert end.xml 0 30 0 1" }), "removed with its end effect (FUN_140ad01d0)");
    }

    [Test]
    public void TheTableReadsRowsAndALaterRowOfAnIdWins()
    {
        var doc = System.Xml.Linq.XDocument.Parse("<ms2><tailEffect id=\"5\" effectPath=\"a.xml\" endEffectPath=\"b.xml\" distance=\"12.5\" speed=\"0.3\"/>"
            + "<tailEffect id=\"6\" effectPath=\"c.xml\"/><tailEffect id=\"5\" effectPath=\"d.xml\"/></ms2>");
        var t = TailEffectTable.Load(doc);
        Assert.That(t.Count, Is.EqualTo(2));
        Assert.That(t.Find(5).EffectPath, Is.EqualTo("d.xml"));
        Assert.That((t.Find(6).Distance, t.Find(6).EndEffectPath), Is.EqualTo((0f, "")));
        Assert.That(t.Find(7), Is.Null);
    }

    /// <summary>The data: buffs 10300262 / 10300264 carry tails 1001 / 1002, and the table has both rows.</summary>
    [Test]
    [GameData]
    public void TheDataSetsTailRowsAreRead()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var add = GameTables.NewAdditionalTable(packs);
        Assert.That(add.GetLevel(10300262, 1)?.TailEffect, Is.EqualTo(1001));
        Assert.That(add.GetLevel(10300264, 1)?.TailEffect, Is.EqualTo(1002));
        var table = TailEffectTable.Load(packs);
        TestContext.Out.WriteLine($"tail rows: {table.Count}");
        foreach (int id in new[] { 1001, 1002 })
        {
            var row = table.Find(id);
            Assert.That(row, Is.Not.Null, $"tail {id}");
            TestContext.Out.WriteLine($"tail {id}: {row.EffectPath} / {row.EndEffectPath} distance {row.Distance} speed {row.Speed}");
            Assert.That(row.EffectPath, Is.Not.Empty, $"tail {id} link effect");
            Assert.That(row.Distance, Is.GreaterThan(0f), $"tail {id} spacing");
        }
    }

    static readonly TailEffectData Skin = new() { Id = 105, EffectPath = "skin.xml", EndEffectPath = "end.xml", Distance = 30f, Speed = 0.5f };
    static readonly TailEffectData DefaultRow = new() { Id = SurvivalSkins.DefaultTail, EffectPath = "plain.xml", EndEffectPath = "end.xml", Distance = 30f, Speed = 0.5f };

    static BuffTailSet OwnTailSet(Links links) => new(links, id => id == 105 ? Skin : id == SurvivalSkins.DefaultTail ? DefaultRow : id == 1001 ? Row : null);
    static SyncValueMessage TailValue(int id) => new(0, 9, [(SurvivalSkins.Tail, $"{id}")]);

    /// <summary>PC::ReadTailCount (@gms 0x140ba8020) and ApplySkin (0x140ba8f50): the player's own tail has the length and the row
    /// the server gives, beside the tails of its buffs; without a row of its own it is the default tail.</summary>
    [Test]
    public void APlayersOwnTailTakesItsLengthAndItsSkin()
    {
        var links = new Links();
        var set = OwnTailSet(links);
        var skins = new SurvivalSkins();
        void Give(int count) { skins.TailCount = count; set.SetOwn(skins); set.Update(At(0, 0)); }
        skins.Apply(TailValue(7));
        Give(0);
        Assert.That(set.Own, Is.Null, "no length, no tail");
        Assert.That(set.Any, Is.False);
        Give(2);
        Assert.That((set.Own.LinkCount, set.Own.Data.EffectPath), Is.EqualTo((2, "plain.xml")), "an id without a row");
        Assert.That((set.Count, set.Any), Is.EqualTo((0, true)), "it is no buff's tail, but one to update");
        skins.Apply(TailValue(105));
        Give(3);
        Assert.That((set.Own.LinkCount, set.Own.Data.EffectPath), Is.EqualTo((3, "skin.xml")));
        Assert.That(links.Log.Count(l => l.StartsWith("spawn skin.xml")), Is.EqualTo(3));
        Give(1);
        Assert.That(set.Own.LinkCount, Is.EqualTo(1));
        set.Clear();
        Assert.That(set.Own, Is.Null);
    }

    /// <summary>ApplySkin gives the row again (FUN_140ad0120 @gms 0x140ad0120 removes and makes every link); a length alone does not, and a
    /// table without a tail leaves the row.</summary>
    [Test]
    public void TheOwnTailIsMadeAgainOnlyWhenARowIsGiven()
    {
        var links = new Links();
        var set = OwnTailSet(links);
        var skins = new SurvivalSkins();
        int Spawned()
        {
            int before = links.Log.Count(l => l.StartsWith("spawn"));
            set.SetOwn(skins);
            set.Update(At(0, 0));
            return links.Log.Count(l => l.StartsWith("spawn")) - before;
        }
        skins.Apply(TailValue(105));
        skins.TailCount = 2;
        Assert.That(Spawned(), Is.EqualTo(2));
        Assert.That(Spawned(), Is.EqualTo(0), "nothing new");
        skins.TailCount = 3;
        Assert.That(Spawned(), Is.EqualTo(1), "one link longer");
        skins.Apply(TailValue(105));
        Assert.That(Spawned(), Is.EqualTo(3), "the same row given again");
        skins.Apply(new SyncValueMessage(1, 9, []));
        Assert.That((Spawned(), set.Own.Data.EffectPath), Is.EqualTo((0, "skin.xml")), "a table without a tail");
    }

    /// <summary>CTailEffectObject::vfunc_1 (@0x140ad0250) is the owner's IsDead: its own tail goes while it is dead, with the end effects;
    /// a buff's tail (false, @0x140ad5eb0) stays.</summary>
    [Test]
    public void ADeadPlayerLosesItsOwnTailUntilItLivesAgain()
    {
        var links = new Links();
        var set = OwnTailSet(links);
        set.SetOwn(new SurvivalSkins { TailCount = 2 });
        set.Add(5, 1001, 1);
        set.Update(At(0, 0));
        Assert.That((set.Own.LinkCount, set.Of(5).LinkCount), Is.EqualTo((2, 1)));
        links.Log.Clear();
        set.Update(At(0, 0) with { Dead = true });
        set.Update(At(0, 0) with { Dead = true });
        Assert.That((set.Own.LinkCount, set.Of(5).LinkCount), Is.EqualTo((0, 1)));
        Assert.That(links.Log.Count(l => l.StartsWith("insert end.xml")), Is.EqualTo(2));
        set.Update(At(0, 0));
        Assert.That((set.Own.LinkCount, set.Of(5).LinkCount), Is.EqualTo((2, 1)), "alive again");
    }
}
