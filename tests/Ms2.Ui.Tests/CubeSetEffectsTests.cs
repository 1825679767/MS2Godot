using System.Text.RegularExpressions;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The placed cubes' set items and house effect (<see cref="CubeSetEffects"/>, FUN_1410bf610 / FUN_1410bec60 / FUN_1410c06b0,
/// cubemapinformationservice_3.cpp) on made-up sets, and over every set row and every iconCode 0xd install item of MS2_DATA and
/// MS2_GMS2_DATA.
/// </summary>
[DataFixture]
public class CubeSetEffectsTests
{
    const long Acct = 1001, Other = 2002;
    const string Tea = "BG/special/Eff_UGCMapSet_TeaTime.xml", Trophy = "Eff_TrophyBuff.xml";

    /// <summary>What the passes did, kept in reused lists (the allocation test reads a pass's own bytes).</summary>
    sealed class View : CubeSetEffects.IView
    {
        public Func<int, bool> Actor = _ => true;
        public readonly Dictionary<int, string> Playing = new();
        public readonly Dictionary<int, (string Effect, string Node)> Alive = new();
        public readonly List<int> Stopped = new(64);
        public int Spawns, Plays;
        int next;

        public bool IsActor(int key) => Actor(key);
        public void PlayAnimation(int key, string sequence) { Playing[key] = sequence; Plays++; }
        public int Spawn(int key, string effect, string node)
        {
            Spawns++;
            Alive[++next] = (effect, node);
            return next;
        }
        public void Stop(int handle) { Alive.Remove(handle); Stopped.Add(handle); }
        public int AliveOf(string effect) => Alive.Values.Count(a => a.Effect == effect);
    }

    static ItemData Item(int id, int icon = 0, int objCode = 0) => new() { Id = id, IconCode = icon, InstallObjCode = objCode };

    static readonly Dictionary<int, ItemData> items = new()
    {
        [11] = Item(11), [12] = Item(12), [13] = Item(13), [14] = Item(14),
        [21] = Item(21), [22] = Item(22), [23] = Item(23), [24] = Item(24),
        [90] = Item(90, icon: 0xd, objCode: 90), [91] = Item(91, icon: 0xd), [92] = Item(92, icon: 0xc, objCode: 92),
    };

    // set 1: unlimited (itemCount 0), 3 to work; set 2: limited (itemCount 1, 1, 2), 3 to work, effects on 21 and 22
    static readonly UgcMapSetItemTable sets = new(XDocument.Parse("<ms2>"
        + @"<UGCMapSetItem group=""1"" itemID=""11,12,13"" itemCount=""0,0,0"" minCount=""3"" aniIdle=""i1,i2,i3"" aniWork=""w1,w2,w3"" />"
        + $@"<UGCMapSetItem group=""2"" itemID=""21,22,23"" itemCount=""1,1,2"" minCount=""3"" aniIdle=""Idle_A,Idle_A,Idle_A"" aniWork=""Work_A,Work_A,Work_A"" effect=""{Tea},{Tea}"" />"
        + "</ms2>"));
    // 14 and 24 name a set that does not list them (only logged by FUN_1410be6e0)
    static uint SetOf(int id) => id switch { 11 or 12 or 13 or 14 => 1u, 21 or 22 or 23 or 24 => 2u, _ => 0u };

    CubeCellMap map;
    View view;
    CubeSetEffects fx;
    int nextKey;

    void New(int limit = 10, long owner = Acct, string house = Trophy)
    {
        map = new CubeCellMap { ItemDataOf = id => items.TryGetValue(id, out var d) ? d : null };
        map.SetHome(owner, 10, 5, hasInfo: false);
        map.Plots.Apply(new LoadCubesPlots(LoadCubesPlots.ModeOwners, Array.Empty<(int, byte)>(),
            new[] { new LoadCubesPlots.PlotOwner(1, 0, "", Acct), new LoadCubesPlots.PlotOwner(2, 0, "", Other) },
            Array.Empty<LoadCubesPlots.PlotSale>()));
        view = new View();
        fx = new CubeSetEffects(map, sets, SetOf, id => items.TryGetValue(id, out var d) ? d : null, limit, house, view);
        nextKey = 0;
    }

    static CubeSetEffects.HouseFacts Indoor => new(true, true, Acct);

    int Put(int itemId, int group = 1, CubeSetEffects.HouseFacts facts = default, int floor = 0)
    {
        int key = ++nextKey;
        Assert.That(map.Place(key, new CubeItemInfo { ItemId = itemId, Count = 1 }, _ => true, 0, group, floor), Is.True);
        fx.Loaded(key, itemId, facts, runSets: true);
        return key;
    }

    void Take(int key)
    {
        Assert.That(map.RemoveCube(key), Is.True);
        fx.Removed(key);
    }

    [Test]
    public void UnlimitedSetWorksAtMinCountPlacedAndIdlesBelowIt()
    {
        New();
        int a = Put(11), b = Put(12);
        Assert.That(view.Playing[a], Is.EqualTo("i1"));
        Assert.That(view.Playing[b], Is.EqualTo("i2"));
        int c = Put(11);   // unlimited: any 3 placed pieces count, the same item twice too
        Assert.That(new[] { view.Playing[a], view.Playing[b], view.Playing[c] }, Is.EqualTo(new[] { "w1", "w2", "w1" }));
        Take(b);
        Assert.That(new[] { view.Playing[a], view.Playing[c] }, Is.EqualTo(new[] { "i1", "i1" }));
        Assert.That(fx.TrySetOf(b, out _, out _), Is.False);
        Assert.That(view.Spawns, Is.Zero);
    }

    [Test]
    public void LimitedSetCountsEachItemUpToItsCountAndStartsItsEffects()
    {
        New();
        int a = Put(21), a2 = Put(21), b = Put(22);
        // 21 counts once (itemCount 1): 1 + 1 = 2 < 3
        Assert.That(view.Playing[a], Is.EqualTo("Idle_A"));
        Assert.That(view.Spawns, Is.Zero);
        int c = Put(23);
        Assert.That(view.Playing[c], Is.EqualTo("Work_A"));
        // the pieces with an effect: both 21s and the 22, at their root; 23 has none
        Assert.That(fx.SetEffectAt(a), Is.Not.Zero);
        Assert.That(fx.SetEffectAt(a2), Is.Not.Zero);
        Assert.That(fx.SetEffectAt(b), Is.Not.Zero);
        Assert.That(fx.SetEffectAt(c), Is.Zero);
        Assert.That(view.AliveOf(Tea), Is.EqualTo(3));
        Assert.That(fx.CountOf(Tea), Is.EqualTo(3));
        Assert.That(view.Alive[fx.SetEffectAt(a)].Node, Is.Empty);
        Assert.That(map.StaticSet(a), Is.False);
        Assert.That(map.StaticSet(c), Is.Null);

        // the 22 leaves: 1 + 1 < 3, every effect stops and the pieces idle
        Take(b);
        Assert.That(view.AliveOf(Tea), Is.Zero);
        Assert.That(fx.CountOf(Tea), Is.Zero);
        Assert.That(view.Playing[a], Is.EqualTo("Idle_A"));
    }

    [Test]
    public void SecondPassReplacesTheEffectsAndKeepsTheCount()
    {
        New();
        int a = Put(21), b = Put(22), c = Put(23);
        int was = fx.SetEffectAt(a);
        fx.RunAll();
        Assert.That(fx.SetEffectAt(a), Is.Not.EqualTo(was));
        Assert.That(view.Stopped, Does.Contain(was));
        Assert.That(view.AliveOf(Tea), Is.EqualTo(2));
        Assert.That(fx.CountOf(Tea), Is.EqualTo(2));
        Assert.That(fx.SetEffectAt(c), Is.Zero);
        Assert.That(fx.SetEffectAt(b), Is.Not.Zero);
    }

    [Test]
    public void EffectCountLimitSkipsThePiecesPastIt()
    {
        New(limit: 2);
        int a = Put(21), a2 = Put(21), b = Put(22), c = Put(23);
        // keys in order: a and a2 start it, the count is at the limit for b
        Assert.That(fx.SetEffectAt(a), Is.Not.Zero);
        Assert.That(fx.SetEffectAt(a2), Is.Not.Zero);
        Assert.That(fx.SetEffectAt(b), Is.Zero);
        Assert.That(fx.CountOf(Tea), Is.EqualTo(2));
        // skipped: it never went non-static either
        Assert.That(map.StaticSet(b), Is.Null);
        Assert.That(view.Playing[b], Is.EqualTo("Work_A"));
        Assert.That(c, Is.Not.Zero);
    }

    [Test]
    public void GroupsAreSeparateSets()
    {
        New();
        Put(21, group: 1); Put(22, group: 1);
        int c = Put(23, group: 2);
        Assert.That(view.Playing[c], Is.EqualTo("Idle_A"));
        Assert.That(view.Spawns, Is.Zero);
        Assert.That(fx.TrySetOf(c, out int g, out uint s) && g == 2 && s == 2, Is.True);
    }

    [Test]
    public void ItemItsSetDoesNotListAndNoSetJoinNothing()
    {
        New();
        int x = Put(14), y = Put(24), z = Put(92);
        Assert.That(fx.TrySetOf(x, out _, out _) || fx.TrySetOf(y, out _, out _) || fx.TrySetOf(z, out _, out _), Is.False);
        Assert.That(view.Plays, Is.Zero);
    }

    [Test]
    public void NotActorsPlayNothingButStartTheirEffects()
    {
        New();
        view.Actor = _ => false;
        int a = Put(21); Put(22); Put(23);
        Assert.That(view.Plays, Is.Zero);
        Assert.That(fx.SetEffectAt(a), Is.Not.Zero);
    }

    [Test]
    public void RemovedCubeOutsideAFullSetStopsItsOwnEffect()
    {
        New();
        int a = Put(21), a2 = Put(21), b = Put(22); Put(23);
        int own = fx.SetEffectAt(a2);
        // 21 stays counted once through the other 21: the set stays complete, the removed cell's effect stops
        Take(a2);
        Assert.That(view.Stopped, Does.Contain(own));
        Assert.That(fx.SetEffectAt(a2), Is.Zero);
        Assert.That(fx.SetEffectAt(a), Is.Not.Zero);
        Assert.That(fx.SetEffectAt(b), Is.Not.Zero);
        Assert.That(fx.CountOf(Tea), Is.EqualTo(2));
    }

    [Test]
    public void FieldLoadRunsTheSetsOnceAllCubesAreIn()
    {
        New();
        int[] keys = new int[3];
        int[] ids = { 21, 22, 23 };
        for (int i = 0; i < 3; i++)
        {
            keys[i] = ++nextKey;
            Assert.That(map.Place(keys[i], new CubeItemInfo { ItemId = ids[i], Count = 1 }, _ => true, 0, 1), Is.True);
            fx.Loaded(keys[i], ids[i], default, runSets: false);
        }
        Assert.That(view.Plays, Is.Zero);
        fx.RunAll();
        Assert.That(view.Playing[keys[0]], Is.EqualTo("Work_A"));
        Assert.That(fx.CountOf(Tea), Is.EqualTo(2));
    }

    /// <summary>
    /// A LoadCubes batch (CubeCellMap.Load, the field entry's cubes): each cube loads as it is placed, but the sets run only
    /// once the batch is in (f248, cubemapinformationservice_3.cpp:5700-5709), not after each of its cubes.
    /// </summary>
    [Test]
    public void LoadCubesBatchRunsTheSetsOnceAfterItsLastCube()
    {
        New();
        map.Changed += c => fx.Changed(c, () => Indoor);
        map.BatchLoaded += fx.RunAll;
        int playsInBatch = 0, spawnsInBatch = 0;
        map.Changed += _ => { if (map.Loading) { playsInBatch += view.Plays; spawnsInBatch += view.Spawns; } };
        var cubes = new List<ResponseCubePlace>();
        void Add(int x, int y, int id) => cubes.Add(new ResponseCubePlace(ResponseCubePlace.ModePlace, 0, 0, CubeCell.Key(x, y, 0),
            Acct, new CubeItemInfo { ItemId = id, Count = 1 }, Group: 1));
        Add(0, 0, 21); Add(1, 0, 22); Add(2, 0, 23);
        // many unrelated cubes after the set is complete: 24 names set 2 without being listed, 92 is in no set
        for (int i = 0; i < 200; i++) Add(i % 20, 1 + i / 20, i % 2 == 0 ? 24 : 92);
        int added = map.Load(new LoadCubes(0, cubes), _ => true);

        Assert.That(added, Is.EqualTo(203));
        Assert.That(map.Loading, Is.False);
        Assert.That(playsInBatch, Is.Zero, "no set pass while the batch places its cubes");
        Assert.That(spawnsInBatch, Is.Zero);
        // one pass: each piece plays aniWork once, each effect piece spawns once
        Assert.That(view.Plays, Is.EqualTo(3));
        Assert.That(view.Spawns, Is.EqualTo(2));
        foreach (int x in new[] { 0, 1, 2 }) Assert.That(view.Playing[CubeCell.Key(x, 0, 0)], Is.EqualTo("Work_A"));
        Assert.That(fx.CountOf(Tea), Is.EqualTo(2));
        Assert.That(view.AliveOf(Tea), Is.EqualTo(2));
        // after the batch a cube's own load runs the sets again, a removal at once (FUN_1410bec60)
        Assert.That(map.RemoveCube(CubeCell.Key(2, 0, 0)), Is.True);
        Assert.That(view.Playing[CubeCell.Key(0, 0, 0)], Is.EqualTo("Idle_A"));
        Assert.That(view.AliveOf(Tea), Is.Zero);
    }

    /// <summary>
    /// Another player's home: a set works and breaks for the visitor as for the owner (the set pass reads no owner), but an
    /// icon 0xd cube takes no house effect (FUN_1410c06b0 indoors: the house owner is not the own account, :5107-5117).
    /// </summary>
    [Test]
    public void InAnotherPlayersHomeTheSetWorksButNoHouseEffect()
    {
        New(owner: Other);
        int a = Put(21, facts: Indoor), b = Put(22, facts: Indoor), c = Put(23, facts: Indoor);
        int t = Put(90, facts: Indoor);
        foreach (int k in new[] { a, b, c }) Assert.That(view.Playing[k], Is.EqualTo("Work_A"));
        Assert.That(fx.SetEffectAt(a), Is.Not.Zero);
        Assert.That(fx.SetEffectAt(b), Is.Not.Zero);
        Assert.That(view.AliveOf(Tea), Is.EqualTo(2));
        Assert.That(fx.HouseEffectAt(t), Is.Zero);
        Assert.That(view.AliveOf(Trophy), Is.Zero);
        // breaking it there idles every piece and stops its effects
        Take(c);
        foreach (int k in new[] { a, b }) Assert.That(view.Playing[k], Is.EqualTo("Idle_A"));
        Assert.That(view.AliveOf(Tea), Is.Zero);
        Assert.That(fx.CountOf(Tea), Is.Zero);
    }

    [Test]
    public void ClearStopsEveryEffectAndTheCounts()
    {
        New();
        Put(21); Put(22); Put(23);
        int h = Put(90, facts: Indoor);
        Assert.That(fx.HouseEffectAt(h), Is.Not.Zero);
        fx.Clear();
        Assert.That(view.Alive, Is.Empty);
        Assert.That(fx.CountOf(Tea), Is.Zero);
        Assert.That(fx.HouseEffectAt(h), Is.Zero);
    }

    [Test]
    public void HouseEffectIndoorsOnTheOwnersIconDCubeWithAnObjCode()
    {
        New();
        int h = Put(90, facts: Indoor);
        Assert.That(view.Alive[fx.HouseEffectAt(h)], Is.EqualTo((Trophy, (string)null)));
        Assert.That(map.StaticSet(h), Is.False);
        // no objCode, another icon, no UGC map, another account: none
        Assert.That(fx.HouseEffectAt(Put(91, facts: Indoor)), Is.Zero);
        Assert.That(fx.HouseEffectAt(Put(92, facts: Indoor)), Is.Zero);
        Assert.That(fx.HouseEffectAt(Put(90, facts: Indoor with { UgcMap = false })), Is.Zero);
        Assert.That(fx.HouseEffectAt(Put(90, facts: Indoor with { AccountId = Other })), Is.Zero);
        // it stops with the cube
        int handle = fx.HouseEffectAt(h);
        Take(h);
        Assert.That(view.Stopped, Does.Contain(handle));
        Assert.That(fx.HouseEffectAt(h), Is.Zero);
    }

    [Test]
    public void HouseEffectOutdoorsOnTheOwnPlotOnly()
    {
        New(owner: 0);
        var outdoor = new CubeSetEffects.HouseFacts(true, false, Acct);
        Assert.That(fx.HouseEffectAt(Put(90, group: 1, facts: outdoor)), Is.Not.Zero);
        Assert.That(fx.HouseEffectAt(Put(90, group: 2, facts: outdoor)), Is.Zero);
        Assert.That(fx.HouseEffectAt(Put(90, group: 3, facts: outdoor)), Is.Zero);
        // indoors the house owner decides, not the plot
        Assert.That(fx.HouseEffectAt(Put(90, group: 1, facts: outdoor with { Indoor = true })), Is.Zero);
    }

    [Test]
    public void HouseEffectWithoutThePathStillGoesNonStatic()
    {
        New(house: "");
        int h = Put(90, facts: Indoor);
        Assert.That(fx.HouseEffectAt(h), Is.Zero);
        Assert.That(map.StaticSet(h), Is.False);
        Assert.That(view.Spawns, Is.Zero);
    }

    [Test]
    public void APassOverAWorkingSetAllocatesNothing()
    {
        New();
        for (int i = 0; i < 4; i++) { Put(11); Put(12); Put(13); }
        view.Actor = _ => true;
        fx.RunAll();
        fx.RunAll();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) fx.RunAll();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(bytes, Is.Zero);
    }

    // ---- the data sets ----

    static SortedSet<int> ItemIds(PackSet packs)
    {
        var ids = new SortedSet<int>();
        var names = packs.List("Xml").ToList();
        var idAttr = new Regex("<item id=\"(\\d+)\"", RegexOptions.Compiled);
        foreach (var n in names.Where(n => n.StartsWith("itemdata/", StringComparison.Ordinal)))
            foreach (Match m in idAttr.Matches(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", n))))
                ids.Add(int.Parse(m.Groups[1].Value));
        foreach (var n in names.Where(n => n.StartsWith("item/", StringComparison.Ordinal)))
            if (Regex.Match(n, @"/(\d+)\.xml$") is { Success: true } m) ids.Add(int.Parse(m.Groups[1].Value));
        return ids;
    }

    static IEnumerable<uint> SetGroups(PackSet packs)
    {
        var entry = Ms2.Formats.Pack.TablePath.Resolve(packs, "ugcmapsetitem.xml");
        Assert.That(entry, Is.Not.Null, "table/ugcmapsetitem.xml");
        var doc = XDocument.Load(new MemoryStream(packs.Read("Xml", entry)));
        return doc.Root.Elements("UGCMapSetItem").Select(e => (uint)int.Parse((string)e.Attribute("group"))).Distinct().ToList();
    }

    /// <summary>
    /// Every set row: each piece's housing row names the set (else it never joins), no row names an effectNode (the effect starts
    /// at the entity root), and the set placed in a home works: every actor piece plays its aniWork and every piece with an effect
    /// starts it (up to UGCMapSetItemEffectCountLimit); one piece fewer than the set needs idles them all and stops every effect.
    /// </summary>
    [Test, GameData]
    public void EverySetRowWorksWhenCompleteAndIdlesWhenNot()
    {
        using var packs = new PackSet(RcGap.Data(DataSets.Var));
        var t = new GameTables(packs, "en");
        var bad = new List<string>();
        int checkedSets = 0, effects = 0;
        foreach (uint group in SetGroups(packs))
        {
            var set = t.UgcMapSetItems.Get(group);
            if (set == null) { bad.Add($"set {group}: not read"); continue; }
            foreach (var (id, p) in set.Pieces)
            {
                if (t.Items.Get((int)id) == null) bad.Add($"set {group}: item {id} has no item data");
                uint named = t.Housing?.Get((int)id)?.SetItemId ?? 0;
                if (named != group) bad.Add($"set {group}: item {id} housing setItemID {named}");
                if (!string.IsNullOrEmpty(p.EffectNode)) bad.Add($"set {group}: item {id} effectNode {p.EffectNode}");
            }

            map = new CubeCellMap { ItemDataOf = t.Items.Get };
            view = new View();
            fx = new CubeSetEffects(map, t.UgcMapSetItems, id => t.Housing?.Get(id)?.SetItemId ?? 0, t.Items.Get,
                t.UgcMapSetItemEffectCountLimit, "", view);
            // each piece as many times as it counts (once when unlimited), until the set works
            var keys = new List<(int Key, uint Id)>();
            int key = 0;
            bool limited = set.Pieces.Values.Any(p => p.Count != 0);
            foreach (var (id, p) in set.Pieces)
                for (uint n = 0; n < Math.Max(1u, limited ? p.Count : 1); n++)
                {
                    key++;
                    Assert.That(map.Place(key, new CubeItemInfo { ItemId = (int)id, Count = 1 }, _ => true, 0, 1), Is.True);
                    fx.Loaded(key, (int)id, default, runSets: false);
                    keys.Add((key, id));
                }
            fx.RunAll();
            int wantEffects = Math.Min(keys.Count(k => set.Pieces[k.Id].Effect.Length > 0), t.UgcMapSetItemEffectCountLimit);
            if (keys.Count < set.MinCount) bad.Add($"set {group}: {keys.Count} pieces can never reach minCount {set.MinCount}");
            foreach (var (k, id) in keys)
                if (!view.Playing.TryGetValue(k, out var seq) || seq != set.Pieces[id].AniWork)
                    bad.Add($"set {group}: item {id} plays {seq ?? "nothing"} complete, not {set.Pieces[id].AniWork}");
            if (view.Alive.Count != wantEffects) bad.Add($"set {group}: {view.Alive.Count} effects complete, not {wantEffects}");
            effects += view.Alive.Count;

            // pieces away from the end until the set no longer works (FUN_1410bf610's count, :2895-2930)
            bool Works(List<(int Key, uint Id)> left) => limited
                ? left.GroupBy(k => k.Id).Sum(g => (long)Math.Min((uint)g.Count(), set.Pieces[g.Key].Count)) >= set.MinCount
                : left.Count >= set.MinCount;
            while (keys.Count > 0 && Works(keys))
            {
                var gone = keys[^1];
                keys.RemoveAt(keys.Count - 1);
                Assert.That(map.RemoveCube(gone.Key), Is.True);
                fx.Removed(gone.Key);
            }
            foreach (var (k, id) in keys)
                if (view.Playing[k] != set.Pieces[id].AniIdle)
                    bad.Add($"set {group}: item {id} plays {view.Playing[k]} incomplete, not {set.Pieces[id].AniIdle}");
            if (view.Alive.Count != 0) bad.Add($"set {group}: {view.Alive.Count} effects left incomplete");
            checkedSets++;
        }
        TestContext.WriteLine($"{DataSets.Name}: {checkedSets} sets, {effects} effects complete, limit {t.UgcMapSetItemEffectCountLimit}");
        Assert.That(checkedSets, Is.GreaterThan(0));
        Assert.That(bad, Is.Empty, string.Join("\n", bad));
    }

    /// <summary>
    /// Every iconCode 0xd item of the data placed indoors in its owner's home: with an install objCode it gets the common
    /// resource's TROPHY_BUFF at its root and goes non-static; in another account's home, or without an objCode, none.
    /// </summary>
    [Test, GameData]
    public void EveryIconDCubeGetsTheHouseEffectInItsOwnersHome()
    {
        using var packs = new PackSet(RcGap.Data(DataSets.Var));
        var t = new GameTables(packs, "en");
        string trophy = t.CommonResource(CubeSetEffects.HouseEffectKey);
        Assert.That(trophy, Is.Not.Empty, "commonresource TROPHY_BUFF");
        var bad = new List<string>();
        int withEffect = 0, without = 0, key = 0;
        foreach (int id in ItemIds(packs))
        {
            var d = t.Items.Get(id);
            if (d == null || d.IconCode != CubeSetEffects.HouseIconCode) continue;
            foreach (long owner in new[] { Acct, Other })
            {
                map = new CubeCellMap { ItemDataOf = t.Items.Get };
                map.SetHome(owner, 10, 5, hasInfo: false);
                view = new View();
                fx = new CubeSetEffects(map, t.UgcMapSetItems, _ => 0, t.Items.Get, t.UgcMapSetItemEffectCountLimit, trophy, view);
                key++;
                Assert.That(map.Place(key, new CubeItemInfo { ItemId = id, Count = 1 }, _ => true), Is.True);
                fx.Loaded(key, id, Indoor, runSets: true);
                bool want = owner == Acct && d.InstallObjCode != 0;
                int h = fx.HouseEffectAt(key);
                if (want != (h != 0)) bad.Add($"{id} (objCode {d.InstallObjCode}) owner {owner}: effect {h}");
                if (want && h != 0 && (view.Alive[h] != (trophy, null) || map.StaticSet(key) != false)) bad.Add($"{id}: {view.Alive[h]}, static {map.StaticSet(key)}");
                if (owner == Acct) { if (want) withEffect++; else without++; }
            }
        }
        TestContext.WriteLine($"{DataSets.Name}: {withEffect} icon 0xd cubes with the house effect ({trophy}), {without} without an objCode");
        Assert.That(withEffect, Is.GreaterThan(0));
        Assert.That(bad, Is.Empty, string.Join("\n", bad));
    }
}
