using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The remake scroll row (CItemRemakeScrollTable::Load) and its item check FUN_140616170 (itemremakescrolldata.cpp:283),
/// one case per code, in the client's order.</summary>
[DataFixture]
public class ItemRemakeScrollCheckTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static GameTables Tables()
    {
        if (tables != null) return tables;
        var d = DataSets.Dir();
        packs = TestData.Packs(d);
        return tables = new GameTables(packs, "en");
    }

    /// <summary>A level 50 armour item (equip subtype 0xd) in the KMS data, as the remake option tests use.</summary>
    const int ArmourId = 11300073;

    static ItemData Armour(int level = 50) => new() { Id = 11300001, Type = 1, Subtype = 0xd, LevelLimit = level, RandomId = 1 };

    static Item With(ItemData d, int rarity, params (int Stat, int Value)[] stats)
    {
        var it = Item.Create(d, rarity);
        it.Rarity = rarity;
        var e = new EquipItem { Id = d.Id };
        foreach (var (s, v) in stats) e.Options.Stat[2][s] = v;
        it.Record = e;
        return it;
    }

    static ItemRemakeScrollData Row(uint[] items = null, int pet = 0, uint[] slots = null, uint[] ranks = null,
        int min = 1, int max = 99, int value = 1) =>
        new(min, max, ranks ?? new uint[] { 4 }, slots ?? new uint[] { 0xd }, pet, items ?? Array.Empty<uint>(), 0, 1, value);

    [Test]
    [GameData]
    public void TheRowReadsEveryAttribute()
    {
        var t = Tables();
        var path = TablePath.Resolve(packs, "itemremakescroll.xml");
        Assert.That(path, Is.Not.Null);
        var root = GameStrings.Parse(packs.Read("Xml", path)).Root!;
        var e = root.Elements("remakeScroll").First(x => ItemData.Atoi((string)x.Attribute("id") ?? "") != 0
            && FeatureElements.IsAvailable(packs, x));
        int id = ItemData.Atoi((string)e.Attribute("id"));
        var last = root.Elements("remakeScroll").Last(x => ItemData.Atoi((string)x.Attribute("id") ?? "") == id
            && FeatureElements.IsAvailable(packs, x));
        var r = t.RemakeScroll(id);
        Assert.That(r, Is.Not.Null);
        int Num(string n) => ItemData.Atoi((string)last.Attribute(n) ?? "");
        Assert.That((r.LevelMin, r.LevelMax, r.PetKind, r.LockOption, r.OptionKind, r.OptionValue),
            Is.EqualTo((Num("minLv"), Num("maxLv"), Num("onlyPet"), Num("representOpValue"), Num("addOpKind"), Num("addOpValue"))));
        Assert.That(r.Ranks.Length, Is.EqualTo(((string)last.Attribute("rank") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Length));
        Assert.That(r.Slots.Length, Is.EqualTo(((string)last.Attribute("slot") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Length));
        Assert.That(r.OptionValue, Is.Not.Zero, "every shipped row has an option value");
        Assert.That(t.RemakeScroll(0), Is.Null);
        TestContext.Out.WriteLine($"row {id}: lv {r.LevelMin}-{r.LevelMax}, {r.Ranks.Length} ranks, {r.Slots.Length} slots, lock {r.LockOption}, kind {r.OptionKind}, value {r.OptionValue}");
    }

    /// <summary>
    /// Every &lt;remakeScroll&gt; row of MS2_DATA and MS2_GMS2_DATA, each id's last row whose feature is on: the table gives
    /// the row's level range, its rank, slot and item lists in order, its pet kind and its three option fields. Every row has
    /// a level range, a rank in 1..6, something to match (the check's order: the item list, else pets, else the slot list) and
    /// an option value. Prints the counts.
    /// </summary>
    [Test, GameData]
    public void EveryRowReadsAsTheTableHasIt()
    {
        using var p = new PackSet(RcGap.Data(DataSets.Var));
        var t = new GameTables(p, "en");
        var path = TablePath.Resolve(p, "itemremakescroll.xml");
        Assert.That(path, Is.Not.Null);
        var rows = new Dictionary<int, System.Xml.Linq.XElement>();
        foreach (var x in GameStrings.Parse(p.Read("Xml", path)).Root!.Elements("remakeScroll"))
        {
            int key = ItemData.Atoi((string)x.Attribute("id") ?? "");
            if (key != 0 && FeatureElements.IsAvailable(p, x)) rows[key] = x;
        }
        Assert.That(rows, Is.Not.Empty);
        static uint[] List(System.Xml.Linq.XElement e, string n) => ((string)e.Attribute(n) ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(v => (uint)ItemData.Atoi(v)).ToArray();
        var bad = new List<string>();
        int withItems = 0, pet = 0, locked = 0;
        foreach (var (id, e) in rows)
        {
            int Num(string n) => ItemData.Atoi((string)e.Attribute(n) ?? "");
            var r = t.RemakeScroll(id);
            if (r == null) { bad.Add($"{id}: no row"); continue; }
            if ((r.LevelMin, r.LevelMax, r.PetKind, r.LockOption, r.OptionKind, r.OptionValue)
                != ((ushort)Num("minLv"), (ushort)Num("maxLv"), Num("onlyPet"), Num("representOpValue"), Num("addOpKind"), Num("addOpValue")))
                bad.Add($"{id}: fields");
            if (!r.Ranks.SequenceEqual(List(e, "rank"))) bad.Add($"{id}: ranks");
            if (!r.Slots.SequenceEqual(List(e, "slot"))) bad.Add($"{id}: slots");
            if (!r.Items.SequenceEqual(List(e, "item"))) bad.Add($"{id}: items");
            if (r.LevelMin > r.LevelMax) bad.Add($"{id}: level {r.LevelMin}-{r.LevelMax}");
            if (r.Ranks.Length == 0 || r.Ranks.Any(k => k is < 1 or > 6)) bad.Add($"{id}: rank list");
            if (r.Slots.Length == 0 && r.Items.Length == 0 && r.PetKind == 0) bad.Add($"{id}: nothing to match");
            if (r.OptionValue == 0) bad.Add($"{id}: no option value");
            if (r.Items.Length != 0) withItems++;
            if (r.PetKind != 0) pet++;
            if (r.LockOption != 0) locked++;
        }
        Assert.That(t.RemakeScroll(rows.Keys.Max() + 1), Is.Null, "an id past the table");
        Assert.That(bad, Is.Empty, string.Join("; ", bad.Take(20)));
        TestContext.Out.WriteLine($"{DataSets.Var}: {rows.Count} rows, {withItems} with items, {pet} pet, {locked} with the option lock");
    }

    [Test]
    public void TheChecksBeforeTheOptionsGoInTheClientOrder()
    {
        var o = ItemOptionTables.Empty;
        var good = With(Armour(), 4, (1, 10));
        Assert.That(ItemRemakeScroll.Check(null, null, o), Is.EqualTo(1), "no item");
        Assert.That(ItemRemakeScroll.Check(good, null, o), Is.EqualTo(10), "no scroll");
        var off = Armour(); off.RemakeDisable = true;
        Assert.That(ItemRemakeScroll.Check(With(off, 4, (1, 10)), Row(), o), Is.EqualTo(7), "remakeDisable");
        var bare = Item.Create(Armour(), 4);
        Assert.That(ItemRemakeScroll.Check(bare, Row(), o), Is.EqualTo(3), "no option record");
        // an item list decides alone: the slot list is not read
        Assert.That(ItemRemakeScroll.Check(good, Row(items: new uint[] { 1 }), o), Is.EqualTo(8));
        Assert.That(ItemRemakeScroll.Check(good, Row(items: new uint[] { 11300001 }, slots: new uint[] { 0x12 }, ranks: Array.Empty<uint>()), o),
            Is.EqualTo(5), "the item list passes, the rank is next");
        // a pet scroll takes a pet of any slot, a non-pet is 1
        Assert.That(ItemRemakeScroll.Check(good, Row(pet: 1), o), Is.EqualTo(1));
        var pet = With(new ItemData { Id = 60000001, Type = 0xb, LevelLimit = 50 }, 4, (1, 10));
        Assert.That(ItemRemakeScroll.Check(pet, Row(pet: 1, slots: Array.Empty<uint>(), ranks: Array.Empty<uint>()), o), Is.EqualTo(5));
        Assert.That(ItemRemakeScroll.Check(good, Row(slots: new uint[] { 0x12 }), o), Is.EqualTo(4), "slot");
        Assert.That(ItemRemakeScroll.Check(good, Row(ranks: new uint[] { 3, 5 }), o), Is.EqualTo(5), "rank");
        Assert.That(ItemRemakeScroll.Check(good, Row(min: 51), o), Is.EqualTo(6), "level below");
        Assert.That(ItemRemakeScroll.Check(good, Row(max: 49), o), Is.EqualTo(6), "level above");
        Assert.That(ItemRemakeScroll.Check(With(Armour(), 4, (1, 10)), Row(min: 50, max: 50, value: 0), o), Is.EqualTo(0xb), "no option value");
        Assert.That(ItemRemakeScroll.Check(With(Armour(), 4), Row(), o), Is.EqualTo(3), "no group 2 option");
        Assert.That(ItemRemakeScroll.Check(good, Row(), o), Is.EqualTo(3), "no random option");
    }

    [Test]
    public void APetRandomCodeFollowsTheRank()
    {
        var pet = new ItemData { Type = 0xb, ConstantId = 5, RandomId = 77 };
        Assert.That(Enumerable.Range(0, 8).Select(r => ItemOptionTables.RandomCode(pet, r)),
            Is.EqualTo(new[] { 0, 0, 0x3a2c941, 0x3a2c942, 0x3a2c943, 0x3a2c944, 0x3a2c944, 0 }));
        Assert.That(ItemOptionTables.RandomCode(new ItemData { Type = 0xb, RandomId = 77 }, 2), Is.Zero, "no constantID");
        Assert.That(ItemOptionTables.RandomCode(new ItemData { Type = 1, RandomId = 77 }, 2), Is.EqualTo(77));
    }

    [Test]
    [GameData]
    public void EachGroupTwoOptionMustBeInTheRandomAndOneExclusiveOnArmour()
    {
        var t = Tables();
        var o = t.ItemOptions;
        var d = t.Items.Get(ArmourId);
        if (d == null) Assert.Ignore("the data has no item " + ArmourId);
        Assert.That(ItemRemakeScroll.IsArmor(d), Is.True);
        int code = ItemOptionTables.RandomCode(d, 4);
        var inRandom = Enumerable.Range(0, 0x23).Where(s => o.RandomHas(code, s, 0) == true).ToList();
        int outside = Enumerable.Range(0, 0x23).First(s => o.RandomHas(code, s, 0) == false);
        var exclusive = inRandom.Where(s => o.IsExclusiveOptionName(o.StatOptionName(s))).ToList();
        var plain = inRandom.Where(s => !o.IsExclusiveOptionName(o.StatOptionName(s))).ToList();
        TestContext.Out.WriteLine($"random {code}: in {string.Join(",", inRandom)}, exclusive {string.Join(",", exclusive)}, outside {outside}");
        Assert.That(exclusive.Count, Is.GreaterThanOrEqualTo(2));
        Assert.That(plain, Is.Not.Empty);
        var row = new ItemRemakeScrollData(1, 99, new uint[] { 4 }, new uint[] { (uint)d.EquipSubtype }, 0, Array.Empty<uint>(), 0, 1, 1);
        Assert.That(ItemRemakeScroll.Check(With(d, 4, (plain[0], 1)), row, o), Is.EqualTo(0));
        Assert.That(ItemRemakeScroll.Check(With(d, 4, (plain[0], 1), (outside, 1)), row, o), Is.EqualTo(3), "a stat outside the random");
        Assert.That(ItemRemakeScroll.Check(With(d, 4, (exclusive[0], 1), (plain[0], 1)), row, o), Is.EqualTo(0), "one exclusive");
        Assert.That(ItemRemakeScroll.Check(With(d, 4, (exclusive[0], 1), (exclusive[1], 1)), row, o), Is.EqualTo(3), "two exclusive on armour");
        // not armour: the exclusive count is not kept (the same random, another subtype)
        var ring = new ItemData { Id = d.Id, Type = 1, Subtype = 0x14, LevelLimit = d.LevelLimit, RandomId = d.RandomId };
        var ringRow = row with { Slots = new uint[] { 0x14 } };
        Assert.That(ItemRemakeScroll.Check(With(ring, 4, (exclusive[0], 1), (exclusive[1], 1)), ringRow, o), Is.EqualTo(0));
        // a special in the group goes through HasSpecialStat
        var it = With(d, 4, (plain[0], 1));
        int special = Enumerable.Range(1, 0xce).First(x => o.RandomHas(code, -1, x) == false);
        it.Record.Options.Special[2][special] = 1;
        Assert.That(ItemRemakeScroll.Check(it, row, o), Is.EqualTo(3), "a special outside the random");
    }

    /// <summary>Independently parses a GMS2 random-option &lt;option&gt; XML element (both single-float and "min,max" manual
    /// range attributes) without calling <see cref="ItemOptionTables.Gms2Values"/>, avoiding circular validation.</summary>
    static (Dictionary<int, (bool HasRange, int Min, int Max)> Stats, Dictionary<int, (bool HasRange, int Min, int Max)> Specials)
        ParseGms2RandomRowFromXml(System.Xml.Linq.XElement e, ItemOptionTables o)
    {
        var stats = new Dictionary<int, (bool, int, int)>();
        var specials = new Dictionary<int, (bool, int, int)>();
        static bool ParseScaled(string s, bool rate, out int v)
        {
            v = 0;
            if (!double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double d))
                return false;
            double scaled = rate ? Math.Round(d * 1000) : d;
            if (scaled > int.MaxValue || scaled < int.MinValue) return false;
            v = (int)scaled;
            return true;
        }
        foreach (var a in e.Attributes())
        {
            string n = a.Name.LocalName;
            bool rate = n.EndsWith("_rate_base", StringComparison.Ordinal);
            if (!rate && !n.EndsWith("_value_base", StringComparison.Ordinal)) continue;
            string name = n[..^(rate ? "_rate_base".Length : "_value_base".Length)];
            bool hasRange;
            int lo, hi;
            if (a.Value.Contains(','))
            {
                var parts = a.Value.Split(',');
                if (parts.Length != 2 || !ParseScaled(parts[0], rate, out lo) || !ParseScaled(parts[1], rate, out hi)) continue;
                if (lo == 0 && hi == 0) continue;
                if (lo > hi) (lo, hi) = (hi, lo);
                hasRange = true;
            }
            else
            {
                if (!ParseScaled(a.Value, rate, out int v) || v == 0) continue;
                hasRange = false;
                lo = hi = v;
            }
            int st = o.FindStatByName(name);
            if (st != -1)
            {
                if (o.IsStatRate(st) == rate) stats.TryAdd(st, (hasRange, lo, hi));
                continue;
            }
            int sp = o.FindSpecialByName(name);
            if (sp != 0 && o.IsSpecialRate(sp) == rate) specials.TryAdd(sp, (hasRange, lo, hi));
        }
        return (stats, specials);
    }

    static (Dictionary<int, (HashSet<int> Stats, HashSet<int> Specials)> Kms,
        Dictionary<(int Code, int Grade), (Dictionary<int, (bool HasRange, int Min, int Max)> Stats, Dictionary<int, (bool HasRange, int Min, int Max)> Specials)> Gms2)
        LoadRandomPools(PackSet p, ItemOptionTables o)
    {
        var kms = new Dictionary<int, (HashSet<int>, HashSet<int>)>();
        var gms2 = new Dictionary<(int, int), (Dictionary<int, (bool, int, int)>, Dictionary<int, (bool, int, int)>)>();
        if (p.Exists("Xml", "table/itemoptionrandom.xml"))
        {
            foreach (var e in GameStrings.Parse(p.Read("Xml", "table/itemoptionrandom.xml")).Root.Elements("option"))
            {
                string feature = (string)e.Attribute("feature") ?? "";
                if (feature.Length != 0 && !LobbyFeatures.IsEnabledByName(p, feature)) continue;
                int code = ItemData.Atoi((string)e.Attribute("code") ?? "0");
                if (code == 0 || kms.ContainsKey(code)) continue;
                var stats = new HashSet<int>();
                var specials = new HashSet<int>();
                foreach (var v in e.Elements("v"))
                {
                    string vf = (string)v.Attribute("feature") ?? "";
                    if (vf.Length != 0 && !LobbyFeatures.IsEnabledByName(p, vf)) continue;
                    string name = (string)v.Attribute("name") ?? "";
                    if (name.Length == 0) continue;
                    int st = o.FindStatByName(name);
                    if (st != -1) { stats.Add(st); continue; }
                    int sp = o.FindSpecialByName(name);
                    if (sp != 0) specials.Add(sp);
                }
                kms[code] = (stats, specials);
            }
        }
        else
        {
            foreach (var name in p.List("Xml").Where(n => n.StartsWith("itemoption/option/random/", StringComparison.Ordinal) && n.EndsWith(".xml", StringComparison.Ordinal))
                         .OrderBy(n => n, StringComparer.Ordinal))
            {
                foreach (var e in GameStrings.Parse(p.Read("Xml", name)).Root.Elements("option"))
                {
                    string feature = (string)e.Attribute("feature") ?? "";
                    if (feature.Length != 0 && !LobbyFeatures.IsEnabledByName(p, feature)) continue;
                    int code = ItemData.Atoi((string)e.Attribute("code") ?? "0");
                    if (code == 0) continue;
                    int grade = ItemData.Atoi((string)e.Attribute("grade") ?? "0");
                    if (gms2.ContainsKey((code, grade))) continue;
                    gms2[(code, grade)] = ParseGms2RandomRowFromXml(e, o);
                }
            }
        }
        return (kms, gms2);
    }

    /// <summary>FUN_140616170 (@0x140616170, itemremakescrolldata.cpp:283, :324, :333, :346): every pet item at every rank 1..6
    /// in both data sets resolves its random option table through ItemOptionTables.TryGetRandom (KMS: RandomCode(d, rank),
    /// 0x3a2c941..0x3a2c944; GMS2: d.RandomId per-grade table 61000019 grades 1..5, rejecting non-battle pets with RandomId 0
    /// and ranks with no grade row).</summary>
    [Test, GameData]
    public void EveryPetAtEveryRankResolvesRemakeScrollOptionsByDataSet()
    {
        var t = Tables();
        var o = t.ItemOptions;
        bool kms = packs.Exists("Xml", "table/itemoptionrandom.xml");
        var (kmsPools, gms2Pools) = LoadRandomPools(packs, o);

        // On GMS2 pick a stat that exists in 61000001 (0x3a2c941) so a non-battle pet with RandomId == 0 would falsely pass
        // if ItemRemakeScroll.Check used KMS RandomCode(d, rank).
        int probeStat = !kms && gms2Pools.TryGetValue((0x3a2c941, 2), out var p2) && p2.Stats.Count > 0 ? p2.Stats.Keys.First() : 4;

        int pets = 0, pairs = 0, disabled = 0, withPool = 0, withoutPool = 0;
        foreach (var d in t.Pets.Ids.Select(t.Pets.Find).Select(p => t.Items.Get((int)p.GetItemId())).Where(x => x is { IsPetItem: true }))
        {
            pets++;
            for (int rank = 1; rank <= 6; rank++)
            {
                pairs++;
                var scroll = new ItemRemakeScrollData(0, 999, new uint[] { (uint)rank }, Array.Empty<uint>(), 1, Array.Empty<uint>(), 0, 1, 1);
                if (d.RemakeDisable)
                {
                    disabled++;
                    Assert.That(ItemRemakeScroll.Check(With(d, rank, (probeStat, 1)), scroll, o), Is.EqualTo(ItemRemakeScroll.RemakeDisabled),
                        $"pet {d.Id} rank {rank} remakeDisable");
                    continue;
                }

                HashSet<int> poolStats = null, poolSpecials = null;
                bool hasPool = false;
                if (kms)
                {
                    int c = ItemOptionTables.RandomCode(d, rank);
                    if (c != 0 && kmsPools.TryGetValue(c, out var kp))
                    {
                        hasPool = true;
                        poolStats = kp.Stats;
                        poolSpecials = kp.Specials;
                    }
                }
                else if (d.RandomId != 0 && gms2Pools.TryGetValue((d.RandomId, rank), out var gp))
                {
                    hasPool = true;
                    poolStats = gp.Stats.Keys.ToHashSet();
                    poolSpecials = gp.Specials.Keys.ToHashSet();
                }

                if (hasPool && (poolStats.Count > 0 || poolSpecials.Count > 0))
                {
                    withPool++;
                    if (poolStats.Count > 0)
                    {
                        int validStat = poolStats.First();
                        Assert.That(ItemRemakeScroll.Check(With(d, rank, (validStat, 1)), scroll, o), Is.EqualTo(ItemRemakeScroll.Ok),
                            $"pet {d.Id} rank {rank} valid stat {validStat}");
                        int outsideStat = Enumerable.Range(0, 0x23).First(s => !poolStats.Contains(s));
                        Assert.That(ItemRemakeScroll.Check(With(d, rank, (outsideStat, 1)), scroll, o), Is.EqualTo(ItemRemakeScroll.NoOption),
                            $"pet {d.Id} rank {rank} outside stat {outsideStat}");
                    }
                    if (poolSpecials.Count > 0)
                    {
                        int validSpecial = poolSpecials.First();
                        var spItem = With(d, rank);
                        spItem.Record.Options.Special[2][validSpecial] = 1;
                        Assert.That(ItemRemakeScroll.Check(spItem, scroll, o), Is.EqualTo(ItemRemakeScroll.Ok),
                            $"pet {d.Id} rank {rank} valid special {validSpecial}");
                        int outsideSpecial = Enumerable.Range(1, 0xce).First(s => !poolSpecials.Contains(s));
                        var badSpItem = With(d, rank);
                        badSpItem.Record.Options.Special[2][outsideSpecial] = 1;
                        Assert.That(ItemRemakeScroll.Check(badSpItem, scroll, o), Is.EqualTo(ItemRemakeScroll.NoOption),
                            $"pet {d.Id} rank {rank} outside special {outsideSpecial}");
                    }
                }
                else
                {
                    withoutPool++;
                    Assert.That(ItemRemakeScroll.Check(With(d, rank, (probeStat, 1)), scroll, o), Is.EqualTo(ItemRemakeScroll.NoOption),
                        $"pet {d.Id} rank {rank} (randomId {d.RandomId}, constantId {d.ConstantId}) has no option pool");
                }
            }
        }
        TestContext.Out.WriteLine($"pet remake check: {pets} pets, {pairs} pairs ({withPool} with pool, {withoutPool} without, {disabled} remakeDisable)");
        Assert.That(pets, Is.GreaterThan(100));
        Assert.That(withPool, Is.GreaterThan(200));
        Assert.That(withoutPool, Is.GreaterThan(100));
    }

    /// <summary>Whole-list non-pet regression check for ItemRemakeScroll.Check across both data sets: every non-pet item
    /// resolves its random option pool through d.RandomId (and grade on GMS2), unchanged from before the pet fix.</summary>
    [Test, GameData]
    public void EveryNonPetItemRemakeScrollCheckMatchesRandomId()
    {
        var t = Tables();
        var o = t.ItemOptions;
        bool kms = packs.Exists("Xml", "table/itemoptionrandom.xml");
        var (kmsPools, gms2Pools) = LoadRandomPools(packs, o);

        var allIds = new List<int>();
        var perItem = ItemDataTable.PerItemIndex(packs.List("Xml"));
        if (perItem.Count > 0)
        {
            allIds.AddRange(perItem.Keys);
        }
        else
        {
            foreach (var entry in packs.List("Xml").Where(n => n.StartsWith("itemdata/", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                         .OrderBy(n => n, StringComparer.Ordinal))
            {
                var root = GameStrings.Parse(packs.Read("Xml", entry))?.Root;
                if (root == null) continue;
                foreach (var e in root.Elements("item"))
                    if (int.TryParse((string)e.Attribute("id"), out int id)) allIds.Add(id);
            }
        }

        int nonPet = 0, disabled = 0, withPool = 0, withoutPool = 0;
        foreach (int id in allIds)
        {
            var d = t.Items.Get(id);
            if (d == null || d.IsPetItem) continue;
            nonPet++;
            if (d.RemakeDisable) { disabled++; continue; }

            if (kms)
            {
                var scroll = new ItemRemakeScrollData(0, 999, new uint[] { 4 }, Array.Empty<uint>(), 0, new uint[] { (uint)d.Id }, 0, 1, 1);
                if (d.RandomId != 0 && kmsPools.TryGetValue(d.RandomId, out var pool) && (pool.Stats.Count > 0 || pool.Specials.Count > 0))
                {
                    withPool++;
                    if (pool.Stats.Count > 0)
                    {
                        int valid = pool.Stats.First();
                        int outside = Enumerable.Range(0, 0x23).First(s => !pool.Stats.Contains(s));
                        Assert.That(ItemRemakeScroll.Check(With(d, 4, (valid, 1)), scroll, o), Is.EqualTo(ItemRemakeScroll.Ok), $"KMS non-pet {d.Id} valid stat");
                        Assert.That(ItemRemakeScroll.Check(With(d, 4, (outside, 1)), scroll, o), Is.EqualTo(ItemRemakeScroll.NoOption), $"KMS non-pet {d.Id} outside stat");
                    }
                    else
                    {
                        int validSp = pool.Specials.First();
                        var it = With(d, 4);
                        it.Record.Options.Special[2][validSp] = 1;
                        Assert.That(ItemRemakeScroll.Check(it, scroll, o), Is.EqualTo(ItemRemakeScroll.Ok), $"KMS non-pet {d.Id} valid special");
                    }
                }
                else
                {
                    withoutPool++;
                    Assert.That(ItemRemakeScroll.Check(With(d, 4, (4, 1)), scroll, o), Is.EqualTo(ItemRemakeScroll.NoOption), $"KMS non-pet {d.Id} no pool");
                }
            }
            else
            {
                bool any = false;
                for (int rank = 1; rank <= 6; rank++)
                {
                    var scroll = new ItemRemakeScrollData(0, 999, new uint[] { (uint)rank }, Array.Empty<uint>(), 0, new uint[] { (uint)d.Id }, 0, 1, 1);
                    if (d.RandomId != 0 && gms2Pools.TryGetValue((d.RandomId, rank), out var pool) && (pool.Stats.Count > 0 || pool.Specials.Count > 0))
                    {
                        any = true;
                        if (pool.Stats.Count > 0)
                        {
                            var first = pool.Stats.First();
                            int valid = first.Key;
                            int outside = Enumerable.Range(0, 0x23).First(s => !pool.Stats.ContainsKey(s));
                            Assert.That(ItemRemakeScroll.Check(With(d, rank, (valid, 1)), scroll, o), Is.EqualTo(ItemRemakeScroll.Ok), $"GMS2 non-pet {d.Id} rank {rank} valid stat");
                            Assert.That(ItemRemakeScroll.Check(With(d, rank, (outside, 1)), scroll, o), Is.EqualTo(ItemRemakeScroll.NoOption), $"GMS2 non-pet {d.Id} rank {rank} outside stat");
                            if (first.Value.HasRange && d.RandomMakeType != 1)   // a make type 1 item rolls by its slots' table
                                Assert.That(o.RandomOptionRange(d, rank, valid, 0), Is.EqualTo((first.Value.Min, first.Value.Max)), $"GMS2 non-pet {d.Id} rank {rank} manual range");
                        }
                        else
                        {
                            var firstSp = pool.Specials.First();
                            int validSp = firstSp.Key;
                            var it = With(d, rank);
                            it.Record.Options.Special[2][validSp] = 1;
                            Assert.That(ItemRemakeScroll.Check(it, scroll, o), Is.EqualTo(ItemRemakeScroll.Ok), $"GMS2 non-pet {d.Id} rank {rank} valid special");
                            if (firstSp.Value.HasRange && d.RandomMakeType != 1)
                                Assert.That(o.RandomOptionRange(d, rank, -1, validSp), Is.EqualTo((firstSp.Value.Min, firstSp.Value.Max)), $"GMS2 non-pet {d.Id} rank {rank} manual special range");
                        }
                    }
                    else
                    {
                        Assert.That(ItemRemakeScroll.Check(With(d, rank, (4, 1)), scroll, o), Is.EqualTo(ItemRemakeScroll.NoOption), $"GMS2 non-pet {d.Id} rank {rank} no pool");
                    }
                }
                if (any) withPool++; else withoutPool++;
            }
        }
        TestContext.Out.WriteLine($"non-pet remake check: {nonPet} items ({withPool} with pool, {withoutPool} without, {disabled} remakeDisable)");
        Assert.That(nonPet, Is.GreaterThan(10000));
        Assert.That(withPool, Is.GreaterThan(1000));
    }

    /// <summary>
    /// Non-circular GMS2 manual-option checks (FUN_140616170, itemremakescrolldata.cpp:283-355; HasStat / HasSpecialStat,
    /// itemoptiondata_2.cpp:2179, :2185; GetRandomOptionRange / GetRandomSpecialOptionRange / IsHighRollValue /
    /// IsHighRollSpecialValue, itemoptiondata_3.cpp:582-639):
    /// - Scroll 10000027 (rank 6, 55 Ascendant armors): Ok for all 55 with evp (stat 16) and neardistancedamagereduce
    ///   (special 37), Ok for all 44 non-glove armors with pen (stat 31; LoadFromXml itemoptiondata_2.cpp:1394 maps "pen"
    ///   to stat 31, not special 199) and for all 11 gloves with their XML parpen/marpen (special 26/27), and NoOption for
    ///   str (stat 0, present in grades 1..5 of 11300135 but absent in grade 6).
    /// - Scroll 10000025 (rank 6, weapon 13160153): Ok for str (stat 0), pen (stat 31) and parpen (special 26), NoOption for
    ///   evp (stat 16).
    /// - Ranges, IsHighRoll and tooltip text (ItemTooltip.Fill and RemakeOptionText) for manual rows show the row's explicit
    ///   min..max (both bounds, not one), and only the top of it is a MAX and a high roll.
    /// </summary>
    [Test, GameData("gms2")]
    public void Gms2ManualOptionRowsResolveForAscendantScrollsAndTooltips()
    {
        var t = Tables();
        var o = t.ItemOptions;
        var (_, gms2Pools) = LoadRandomPools(packs, o);

        int evp = o.FindStatByName("evp");
        int str = o.FindStatByName("str");
        int pen = o.FindStatByName("pen");
        int near = o.FindSpecialByName("neardistancedamagereduce");
        int parpen = o.FindSpecialByName("parpen");
        int marpen = o.FindSpecialByName("marpen");
        Assert.That((evp, str, pen, near, parpen, marpen), Is.EqualTo((16, 0, 31, 37, 26, 27)));

        // Scroll 10000027 (rank 6): all 55 Ascendant armors
        var s27 = t.RemakeScroll(10000027);
        Assert.That(s27, Is.Not.Null);
        Assert.That(s27.Items.Length, Is.EqualTo(55));
        int penOk = 0, glovePierceOk = 0;
        foreach (uint id in s27.Items)
        {
            var d = t.Items.Get((int)id);
            Assert.That(d, Is.Not.Null, $"scroll 10000027 item {id}");
            Assert.That(gms2Pools.TryGetValue((d.RandomId, 6), out var xmlPool), Is.True, $"item {id} XML pool");
            Assert.That(ItemRemakeScroll.Check(With(d, 6, (evp, 2)), s27, o), Is.EqualTo(ItemRemakeScroll.Ok), $"10000027 item {id} evp");
            Assert.That(o.RandomOptionRange(d, 6, evp, 0), Is.EqualTo((xmlPool.Stats[evp].Min, xmlPool.Stats[evp].Max)), $"10000027 item {id} evp range");

            var nearIt = With(d, 6);
            nearIt.Record.Options.Special[2][near] = 6;
            Assert.That(ItemRemakeScroll.Check(nearIt, s27, o), Is.EqualTo(ItemRemakeScroll.Ok), $"10000027 item {id} near");
            Assert.That(o.RandomOptionRange(d, 6, -1, near), Is.EqualTo((xmlPool.Specials[near].Min, xmlPool.Specials[near].Max)), $"10000027 item {id} near range");

            Assert.That(ItemRemakeScroll.Check(With(d, 6, (str, 1)), s27, o), Is.EqualTo(ItemRemakeScroll.NoOption), $"10000027 item {id} str rejected");
            Assert.That(o.RandomOptionRange(d, 6, str, 0), Is.EqualTo((0, 0)), $"10000027 item {id} str range");

            // LoadFromXml (itemoptiondata_2.cpp:1394) binds "pen" to stat 31, never special 199.
            var penSpIt = With(d, 6);
            penSpIt.Record.Options.Special[2][199] = 3;
            Assert.That(ItemRemakeScroll.Check(penSpIt, s27, o), Is.EqualTo(ItemRemakeScroll.NoOption), $"10000027 item {id} special 199");

            if (xmlPool.Stats.TryGetValue(pen, out var penRange))
            {
                Assert.That(ItemRemakeScroll.Check(With(d, 6, (pen, penRange.Min)), s27, o), Is.EqualTo(ItemRemakeScroll.Ok), $"10000027 item {id} pen");
                Assert.That(o.RandomOptionRange(d, 6, pen, 0), Is.EqualTo((penRange.Min, penRange.Max)), $"10000027 item {id} pen range");
                penOk++;
            }
            else
            {
                Assert.That(ItemRemakeScroll.Check(With(d, 6, (pen, 3)), s27, o), Is.EqualTo(ItemRemakeScroll.NoOption), $"10000027 glove {id} has no pen");
                int pierceSp = xmlPool.Specials.ContainsKey(parpen) ? parpen : marpen;
                var spRange = xmlPool.Specials[pierceSp];
                var gloveIt = With(d, 6);
                gloveIt.Record.Options.Special[2][pierceSp] = spRange.Min;
                Assert.That(ItemRemakeScroll.Check(gloveIt, s27, o), Is.EqualTo(ItemRemakeScroll.Ok), $"10000027 glove {id} special {pierceSp}");
                Assert.That(o.RandomOptionRange(d, 6, -1, pierceSp), Is.EqualTo((spRange.Min, spRange.Max)), $"10000027 glove {id} range");
                glovePierceOk++;
            }
        }
        Assert.That(penOk, Is.EqualTo(44));
        Assert.That(glovePierceOk, Is.EqualTo(11));

        // Scroll 10000025 (rank 6): weapon 13160153 accepts str, pen and parpen; rejects evp.
        var s25 = t.RemakeScroll(10000025);
        Assert.That(s25, Is.Not.Null);
        var w = t.Items.Get(13160153);
        Assert.That(w, Is.Not.Null);
        Assert.That(ItemRemakeScroll.Check(With(w, 6, (str, 4)), s25, o), Is.EqualTo(ItemRemakeScroll.Ok));
        Assert.That(ItemRemakeScroll.Check(With(w, 6, (pen, 11)), s25, o), Is.EqualTo(ItemRemakeScroll.Ok));
        var wParpen = With(w, 6);
        wParpen.Record.Options.Special[2][parpen] = 38;
        Assert.That(ItemRemakeScroll.Check(wParpen, s25, o), Is.EqualTo(ItemRemakeScroll.Ok));
        Assert.That(ItemRemakeScroll.Check(With(w, 6, (evp, 2)), s25, o), Is.EqualTo(ItemRemakeScroll.NoOption));
        Assert.That(o.RandomOptionRange(w, 6, str, 0), Is.EqualTo((4, 9)));
        Assert.That(o.RandomOptionRange(w, 6, pen, 0), Is.EqualTo((11, 16)));
        Assert.That(o.RandomOptionRange(w, 6, -1, parpen), Is.EqualTo((38, 56)));

        // A randomMakeType 1 item (11300135) with the same random code rolls by its slots' table times the row's multiply_factor
        // instead: the same evp, but pen only up to 1.6 %.
        var sharedArmor = t.Items.Get(11300135);
        Assert.That(sharedArmor, Is.Not.Null);
        Assert.That(sharedArmor.RandomMakeType, Is.EqualTo(1));
        Assert.That(o.RandomOptionRange(sharedArmor, 6, evp, 0), Is.EqualTo((2, 6)));
        Assert.That(o.RandomOptionRange(sharedArmor, 6, pen, 0), Is.EqualTo((3, 16)));

        // IsHighRoll and tooltip text (full tooltip + remake range text) for manual row 11360135 rank 6: only the top of the
        // row's range is a high roll.
        var hat = t.Items.Get(11360135);
        Assert.That(hat, Is.Not.Null);
        Assert.That((o.IsHighRoll(hat, 6, evp, 0, 5), o.IsHighRoll(hat, 6, evp, 0, 6)), Is.EqualTo((false, true)));
        Assert.That((o.IsHighRoll(hat, 6, pen, 0, 33), o.IsHighRoll(hat, 6, pen, 0, 34)), Is.EqualTo((false, true)));
        Assert.That((o.IsHighRoll(hat, 6, -1, near, 25), o.IsHighRoll(hat, 6, -1, near, 26)), Is.EqualTo((false, true)));

        var model = new UiModel(t) { HasLocalPlayer = true };
        var tip = new ItemTooltip(model, 0);

        // Mid-roll evp (4 in 2..6): plain row, full range (2..6) shown in remake final text.
        var midIt = With(hat, 6, (evp, 4));
        string midRemake = tip.RemakeOptionText(midIt, 2, final: true, out int midCount);
        string evpMidVal = ClientFormat.Format(o.StatValueText(evp), 4);
        string wantMidRemake = ClientFormat.Format(t.Common("s_tooltip_itemoption_stat_row"),
            ClientFormat.Format(t.Common("s_itemremake_option_with_range"), evpMidVal, 2, 6));
        Assert.That(midCount, Is.EqualTo(1));
        Assert.That(midRemake, Is.EqualTo(wantMidRemake));
        Assert.That(tip.Fill(midIt), Is.True);
        Assert.That((string)tip.Data["itemStatus"], Does.Contain(ClientFormat.Format(t.Common("s_tooltip_itemoption_stat_row"), evpMidVal)));
        Assert.That((string)tip.Data["itemStatus"], Does.Not.Contain(ClientFormat.Format(t.Common("s_word_stat_max"), evpMidVal)));

        // Max-roll evp (6 in 2..6), pen (34 in 3..34), near (26 in 6..26): MAX + best highlight and full min..max range.
        var maxIt = With(hat, 6, (evp, 6), (pen, 34));
        maxIt.Record.Options.Special[2][near] = 26;
        string maxRemake = tip.RemakeOptionText(maxIt, 2, final: true, out int maxCount);
        string evpMaxVal = ClientFormat.Format(t.Common("s_word_stat_max"), ClientFormat.Format(o.StatValueText(evp), 6));
        string penMaxVal = ClientFormat.Format(t.Common("s_word_stat_max"), ClientFormat.Format(o.StatRateText(pen), 34 / 10.0f));
        string nearMaxVal = ClientFormat.Format(t.Common("s_word_stat_max"), ClientFormat.Format(o.SpecialRateText(near), 26 / 10.0f));
        Assert.That(maxCount, Is.EqualTo(3));
        Assert.That(maxRemake, Does.Contain(ClientFormat.Format(t.Common("s_tooltip_itemoption_stat_row_best"),
            ClientFormat.Format(t.Common("s_itemremake_option_with_range"), evpMaxVal, 2, 6))));
        Assert.That(maxRemake, Does.Contain(ClientFormat.Format(t.Common("s_tooltip_itemoption_stat_row_best"),
            ClientFormat.Format(t.Common("s_itemremake_option_with_range_r"), penMaxVal, 0.3f, 3.4f))));
        Assert.That(maxRemake, Does.Contain(ClientFormat.Format(t.Common("s_tooltip_itemoption_stat_row_best"),
            ClientFormat.Format(t.Common("s_itemremake_option_with_range_r"), nearMaxVal, 0.6f, 2.6f))));
        var maxTip = new ItemTooltip(model, 0);
        Assert.That(maxTip.Fill(maxIt), Is.True);
        Assert.That((string)maxTip.Data["itemStatus"], Does.Contain(ClientFormat.Format(t.Common("s_tooltip_itemoption_stat_row_best"), evpMaxVal)));
        Assert.That((string)maxTip.Data["itemStatus"], Does.Contain(ClientFormat.Format(t.Common("s_tooltip_itemoption_stat_row_best"), penMaxVal)));
        Assert.That((string)maxTip.Data["itemStatus"], Does.Contain(ClientFormat.Format(t.Common("s_tooltip_itemoption_stat_row_best"), nearMaxVal)));
    }

    /// <summary>Whole-list non-circular GMS2 check across all 9 manual remake scrolls (10000022..10000030): every listed
    /// item at every rank of its scroll resolves a non-empty pool, accepts every stat and special in its XML manual row with
    /// the exact min..max range from the row (a randomMakeType 1 item has its slots' table instead: Gms2ItemFileTests), and rejects an outside stat with NoOption.</summary>
    [Test, GameData("gms2")]
    public void EveryGms2ManualScroll10000022To10000030ItemResolvesNonEmptyPoolAndRanges()
    {
        var t = Tables();
        var o = t.ItemOptions;
        var (_, gms2Pools) = LoadRandomPools(packs, o);

        int scrolls = 0, pairs = 0, statsChecked = 0, specialsChecked = 0, byTable = 0;
        for (int sid = 10000022; sid <= 10000030; sid++)
        {
            var sr = t.RemakeScroll(sid);
            Assert.That(sr, Is.Not.Null, $"scroll {sid}");
            Assert.That(sr.Items, Is.Not.Empty, $"scroll {sid} item list");
            scrolls++;
            foreach (uint iid in sr.Items)
            {
                var d = t.Items.Get((int)iid);
                Assert.That(d, Is.Not.Null, $"scroll {sid} item {iid}");
                foreach (uint rk in sr.Ranks)
                {
                    int rank = (int)rk;
                    pairs++;
                    Assert.That(gms2Pools.TryGetValue((d.RandomId, rank), out var pool), Is.True,
                        $"scroll {sid} item {iid} (randomId {d.RandomId}) rank {rank} missing XML row");
                    Assert.That(pool.Stats.Count + pool.Specials.Count, Is.GreaterThan(0),
                        $"scroll {sid} item {iid} rank {rank} empty XML pool");

                    foreach (var (st, r) in pool.Stats)
                    {
                        Assert.That(r.HasRange, Is.True, $"scroll {sid} item {iid} stat {st} manual range");
                        Assert.That(ItemRemakeScroll.Check(With(d, rank, (st, r.Min)), sr, o), Is.EqualTo(ItemRemakeScroll.Ok),
                            $"scroll {sid} item {iid} rank {rank} stat {st}");
                        if (d.RandomMakeType == 1) byTable++;
                        else Assert.That(o.RandomOptionRange(d, rank, st, 0), Is.EqualTo((r.Min, r.Max)),
                            $"scroll {sid} item {iid} rank {rank} stat {st} range");
                        statsChecked++;
                    }
                    foreach (var (sp, r) in pool.Specials)
                    {
                        Assert.That(r.HasRange, Is.True, $"scroll {sid} item {iid} special {sp} manual range");
                        var it = With(d, rank);
                        it.Record.Options.Special[2][sp] = r.Min;
                        Assert.That(ItemRemakeScroll.Check(it, sr, o), Is.EqualTo(ItemRemakeScroll.Ok),
                            $"scroll {sid} item {iid} rank {rank} special {sp}");
                        if (d.RandomMakeType == 1) byTable++;
                        else Assert.That(o.RandomOptionRange(d, rank, -1, sp), Is.EqualTo((r.Min, r.Max)),
                            $"scroll {sid} item {iid} rank {rank} special {sp} range");
                        specialsChecked++;
                    }
                    int outside = Enumerable.Range(0, 0x23).First(s => !pool.Stats.ContainsKey(s));
                    Assert.That(ItemRemakeScroll.Check(With(d, rank, (outside, 1)), sr, o), Is.EqualTo(ItemRemakeScroll.NoOption),
                        $"scroll {sid} item {iid} rank {rank} outside stat {outside}");
                }
            }
        }
        TestContext.Out.WriteLine($"GMS2 manual scrolls 10000022..10000030: {scrolls} scrolls, {pairs} item-rank pairs, {statsChecked} stats, {specialsChecked} specials, {byTable} by their slots' table");
        Assert.That(scrolls, Is.EqualTo(9));
        Assert.That(pairs, Is.EqualTo(204));
        Assert.That(statsChecked, Is.GreaterThan(800));
        Assert.That(specialsChecked, Is.GreaterThan(900));
    }
}
