using System.Diagnostics;
using System.Reflection;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The own HUD's tier update (PC::Update's CSkillTierOptionManager::Update, pc.cpp:4469-4473) through
/// <see cref="SkillTierTick"/>: it reads the 14 tier ability totals only when an input changed. Every input change gives the
/// tier levels of the client's read (CEquipment::GetAbilityTotal of each ability into the manager every frame); the writers
/// of the buff sum inputs are listed, so a new writer without a change bump fails here.
/// </summary>
[DataFixture]
public class SkillTierTickTests
{
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static GameTables Tables()
    {
        if (tables == null) tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
        return tables;
    }

    const int First = SkillTierOptionTable.FirstAbility;

    sealed class Body : IBuffBody
    {
        public bool IsPc => true;
        public bool IsLocalPlayer => true;
        public bool IsDead => false;
        public bool HiddenFromLocal => false;
        public bool IsBattleRiding { get; set; }
        public void SetShadow(bool on) { }
        public void SetListHidden(bool hidden) { }
        public void SetHideReason3(bool on) { }
        public void SetAlpha(float alpha) { }
        public void SetScale(float multiplier, float dt) { }
    }

    /// <summary>1: two tier abilities, suspended on a battle mount. 2: needs skill 10000 in use, stays on a mount. 3: level 2
    /// of 1. 4: no special abilities. 5: abilities in and out of the tier range.</summary>
    static readonly AdditionalLevelData Riding = new() { Level = 1, SpecialAbilities = new() { [0x4e] = 1, [0x50] = 2 } };
    static readonly AdditionalLevelData NeedsSkill = new()
    {
        Level = 1, SpecialAbilities = new() { [0x4e] = 3 }, AllowBattleRidingState = true, ImmediateActiveRequireSkill = true,
        UsedSkillIds = new uint[] { 10000 },
    };
    static readonly AdditionalLevelData RidingLevel2 = new() { Level = 2, SpecialAbilities = new() { [0x4e] = 5 } };
    static readonly AdditionalLevelData Plain = new() { Level = 1, AllowBattleRidingState = true };
    static readonly AdditionalLevelData Wide = new()
    {
        Level = 1, AllowBattleRidingState = true, SpecialAbilities = new() { [0x4c] = 9, [0x4d] = 1, [0x5a] = 2, [0x5b] = 9, [4] = 7 },
    };

    static AdditionalLevelData Level(uint id, ushort level) => (id, level) switch
    {
        (1, 2) => RidingLevel2, (1, _) => Riding, (2, _) => NeedsSkill, (4, _) => Plain, (5, _) => Wide, _ => null,
    };

    static BuffPacket Add(int key, uint id, int overlap = 1, byte enabled = 1) =>
        new(BuffPacket.Add, 5, key, 7, 0, new BuffState(0, 0, id, 1, overlap, enabled), 0);

    static BuffPacket Modify(int key, uint id, ushort level, int overlap, byte enabled = 1) =>
        new(BuffPacket.Modify, 5, key, 7, BuffPacket.ModifyState, new BuffState(0, 0, id, level, overlap, enabled), null);

    static SpecialAbilityHotTimeEvent Ev(int id, string ids, string values, bool pcBang = false) => new(id, pcBang, ids, values);

    static GameEventMessage Hot(byte kind, params SpecialAbilityHotTimeEvent[] e) =>
        new(kind, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false) { HotTimes = e };

    sealed class Rig
    {
        public readonly GameTables T = Tables();
        public readonly Body Body = new();
        public readonly AdditionalBuffList Buffs;
        public readonly SpecialAbilityHotTimes HotTimes = new(_ => false);
        public readonly SkillTierOptionManager Manager = new();
        /// <summary>The manager as the client keeps it: the 14 totals read into it every frame.</summary>
        public readonly SkillTierOptionManager EveryFrame = new();
        public readonly SkillTierTick Tick = new();
        public readonly int[] Worn = new int[SkillTierOptionManager.AbilityCount];
        public bool PcBang;
        public int Job = 10;
        readonly List<uint> skills = new();

        public Rig() => Buffs = new AdditionalBuffList(Level) { Body = Body, OwnerIsMyPc = true };

        public bool Run() => Tick.Tick(Manager, T.SkillTiers, T.ItemOptions, Worn, Buffs, HotTimes, PcBang, Job);

        /// <summary>One frame of both: the tick and the client's every-frame read (<see cref="EveryFrame"/>).</summary>
        public void Frame()
        {
            Run();
            EveryFrame.Update(T.SkillTiers, Total, Job);
        }

        int Total(int sa) => T.ItemOptions.IsSpecialNumber(sa) ? WornEquipment.AbilityTotal(Worn[sa - First], sa, Buffs, HotTimes, PcBang) : 0;

        /// <summary>Each tier ability's GetAbilityTotal into a new manager.</summary>
        public SkillTierOptionManager Fresh()
        {
            var m = new SkillTierOptionManager();
            m.Update(T.SkillTiers, Total, Job);
            return m;
        }

        /// <summary>Every tier skill's level of <paramref name="m"/>, "skill:level" for the non-zero ones.</summary>
        public string Levels(SkillTierOptionManager m)
        {
            var parts = new List<string>();
            foreach (uint tier in T.SkillTiers.Tiers.OrderBy(t => t))
            {
                skills.Clear();
                T.SkillTiers.TierSkills(tier, skills);
                foreach (uint s in skills.OrderBy(s => s))
                    if (m.GetSkillLevel(s) is var v and > 0) parts.Add($"{s}:{v}");
            }
            return string.Join(" ", parts);
        }
    }

    [Test]
    [GameData]
    public void EveryInputChangeGivesTheLevelsOfAFullRead()
    {
        var r = new Rig();
        Assert.That(r.T.ItemOptions.IsSpecialNumber(0x4e) && r.T.ItemOptions.IsSpecialNumber(0x50), Is.True,
            "the tier abilities are plain numbers (IsSpecialNumber), else every total is 0 and nothing here is checked");
        string last = null;
        var seen = new HashSet<string>();
        void Step(string what, Action change, bool levelsMove = true)
        {
            change();
            int reads = r.Tick.Reads;
            r.Frame();
            Assert.That(r.Tick.Reads, Is.EqualTo(reads + 1), $"{what}: an input changed, the totals are read");
            string got = r.Levels(r.Manager), want = r.Levels(r.EveryFrame);
            Assert.That(got, Is.EqualTo(want), $"{what}: the levels of the every-frame read");
            if (levelsMove) Assert.That(got, Is.Not.EqualTo(last), $"{what}: the step moves a level (else it checks nothing)");
            last = got;
            seen.Add(got);
            r.Frame();
            Assert.That(r.Tick.Reads, Is.EqualTo(reads + 1), $"{what}: the next frame without a change is skipped");
            Assert.That(r.Levels(r.Manager), Is.EqualTo(want));
        }

        Step("first frame", () => { }, levelsMove: false);
        Step("buff add", () => r.Buffs.Apply(Add(1, 1)));
        Step("second buff add", () => r.Buffs.Apply(Add(2, 2)));
        Step("modify overlap count", () => r.Buffs.Apply(Modify(1, 1, 1, 2)));
        Step("modify level", () => r.Buffs.Apply(Modify(1, 1, 2, 1)));
        Step("modify level back", () => r.Buffs.Apply(Modify(1, 1, 1, 1)));
        Step("battle mount suspends buff 1", () => { r.Body.IsBattleRiding = true; r.Buffs.UpdateEffects(); });
        Step("mount off resumes it", () => { r.Body.IsBattleRiding = false; r.Buffs.UpdateEffects(); });
        r.Buffs.SumIfDirty();
        r.Frame();
        r.Buffs.CurrentSkillId = () => 10000;
        r.Buffs.UpdateEffects();
        r.Frame();
        int held = r.Tick.Reads;
        r.Buffs.CurrentSkillId = () => 1;
        r.Buffs.UpdateEffects();
        Assert.That(r.Buffs.Find(2) is { Enabled: 0, HeldInSums: true }, Is.True, "FUN_14096db40 disabled buff 2, its sums held");
        Step("required skill gone: disabled, held in the sums", () => { }, levelsMove: false);
        Assert.That(r.Tick.Reads, Is.EqualTo(held + 1), "the disable is a change");
        Step("a buff without abilities", () => r.Buffs.Apply(Add(4, 4)), levelsMove: false);
        Step("the next sum drops the held buff", () => r.Buffs.SumIfDirty());
        Step("modify enables buff 2 again", () => r.Buffs.Apply(Modify(2, 2, 1, 1)));
        Step("modify disables it", () => r.Buffs.Apply(Modify(2, 2, 1, 1, enabled: 0)));
        Step("remove buff 1", () => r.Buffs.Remove(1, 7));
        Step("buff with abilities around the range", () => r.Buffs.Apply(Add(5, 5, overlap: 2)));
        Step("hot time", () => r.HotTimes.Apply(Hot(0, Ev(1, "78", "2"))));
        Step("pc bang hot time held", () => r.HotTimes.Apply(Hot(0, Ev(2, "79", "4", pcBang: true))), levelsMove: false);
        Step("pc bang grade", () => r.PcBang = true);
        Step("hot time update", () => r.HotTimes.Apply(Hot(3, Ev(1, "78", "3"))));
        Step("hot time removed", () => r.HotTimes.Apply(new GameEventMessage(2, Array.Empty<ShutdownInteractObjectEvent>(), new[] { 1 }, false)));
        Step("hot times cleared", () => r.HotTimes.Clear());
        Step("worn tier", () => r.Worn[0x51 - First] = 2);
        Step("worn tier changed in place", () => r.Worn[0x51 - First] = 3);
        Step("job group without a clear (the old job's skills stay, as in the client)", () => r.Job = 20, levelsMove: false);
        Step("manager cleared (the own job change, OnJob mode 2)", () => { r.Manager.Clear(); r.EveryFrame.Clear(); });
        Assert.That(r.Levels(r.Manager), Is.EqualTo(r.Levels(r.Fresh())), "after the clear: the job's levels from scratch");
        Step("job group back, cleared", () => { r.Job = 10; r.Manager.Clear(); r.EveryFrame.Clear(); });
        Step("all buffs cleared", () => r.Buffs.ClearAll());
        Assert.That(seen.Count, Is.GreaterThan(10), "the steps reach many level sets");
    }

    [Test]
    [GameData]
    public void NewObjectsAreReadAgain()
    {
        var r = new Rig();
        r.Buffs.Apply(Add(1, 1));
        r.Run();
        var other = new AdditionalBuffList(Level);
        int reads = r.Tick.Reads;
        r.Tick.Tick(r.Manager, r.T.SkillTiers, r.T.ItemOptions, r.Worn, other, r.HotTimes, r.PcBang, r.Job);
        Assert.That(r.Tick.Reads, Is.EqualTo(reads + 1), "another buff list (a new own player) at the same change count");
        Assert.That(r.Levels(r.Manager), Is.Empty);
        r.Tick.Tick(r.Manager, r.T.SkillTiers, r.T.ItemOptions, r.Worn, other, new SpecialAbilityHotTimes(_ => false), r.PcBang, r.Job);
        Assert.That(r.Tick.Reads, Is.EqualTo(reads + 2), "other hot times");
        r.Tick.Tick(r.Manager, r.T.SkillTiers, ItemOptionTables.Empty, r.Worn, other, r.HotTimes, r.PcBang, r.Job);
        Assert.That(r.Tick.Reads, Is.EqualTo(reads + 3), "other option tables");
        r.Tick.Tick(new SkillTierOptionManager(), r.T.SkillTiers, ItemOptionTables.Empty, r.Worn, other, r.HotTimes, r.PcBang, r.Job);
        Assert.That(r.Tick.Reads, Is.EqualTo(reads + 4), "another manager");
    }

    [Test]
    public void OneWalkGivesEachTypesSum()
    {
        var list = new AdditionalBuffList(Level);
        list.Apply(Add(1, 1, overlap: 3));
        list.Apply(Add(2, 2));
        list.Apply(Add(3, 2, enabled: 0));
        list.Apply(Add(5, 5, overlap: 2));
        list.Apply(Add(6, 1));
        list.Find(6).Suspended = true;
        list.Apply(Add(7, 2, enabled: 0));
        list.Find(7).HeldInSums = true;
        Span<int> sums = stackalloc int[SkillTierOptionManager.AbilityCount];
        sums.Fill(-1);
        list.SpecialAbilities(First, sums);
        for (int i = 0; i < sums.Length; i++)
            Assert.That(sums[i], Is.EqualTo(list.SpecialAbility(First + i)), $"ability {First + i:x}");
        Assert.That(sums[0x4e - First], Is.EqualTo(3 + 3 + 3), "buff 1 x3, buff 2, buff 7 held; buff 3 disabled, buff 6 suspended");
        Assert.That((sums[0], sums[^1]), Is.EqualTo((2, 4)), "0x4d and 0x5a of buff 5 x2; 0x4c and 0x5b are out of the range");
    }

    /// <summary>What each AdditionalBuff member is to the buff sums (FUN_140972a00). A sum input must bump the list's change
    /// count on a change (a property whose setter does); a new member has to be put in one of the lists.</summary>
    static readonly string[] SumInputs = { "OverlapCount", "Enabled", "Suspended", "HeldInSums", "LevelData" };
    static readonly string[] NotSumInputs =
    {
        "Key", "CasterId", "OwnerId", "StartTick", "EndTick", "Id", "Level", "Shield", "ShieldMax", "FromList", "KeepEffect",
        "IsValid", "RemainTicks", "Duration", "SortOrder", "Summed", "IsActive", "IsOwnContinuousKeepEffect",
        "RemainOverride", "DurationOverride", "ImmediateTimer",   // the shown timer only (a buff whose countdown follows another clock)
    };

    [Test]
    public void EveryBuffMemberIsClassifiedAndEverySumInputBumps()
    {
        var members = typeof(AdditionalBuff).GetMembers(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m is FieldInfo or PropertyInfo).Select(m => m.Name).OrderBy(n => n).ToList();
        Assert.That(members, Is.EquivalentTo(SumInputs.Concat(NotSumInputs)),
            "a new AdditionalBuff member: list it; when FUN_140972a00's sums read it, make it a property that bumps the list");
        // the non-public state too: the setters' backing fields and the list; a new private field read by the sums has to be
        // listed here as well (compiler-made backing fields of auto properties are the public members above)
        var hidden = typeof(AdditionalBuff).GetMembers(BindingFlags.NonPublic | BindingFlags.Instance)
            .Where(m => m is FieldInfo or PropertyInfo && !m.Name.Contains('<')).Select(m => m.Name).OrderBy(n => n).ToList();
        Assert.That(hidden, Is.EquivalentTo(new[] { "overlapCount", "enabled", "suspended", "heldInSums", "levelData", "list" }),
            "a new non-public AdditionalBuff member: when FUN_140972a00's sums read it, its writers bump the list");
        foreach (string name in SumInputs)
        {
            var p = typeof(AdditionalBuff).GetProperty(name);
            Assert.That(p?.SetMethod is { IsPublic: true }, Is.True, $"{name} is a settable property");
        }

        var list = new AdditionalBuffList(Level);
        list.Apply(Add(1, 1));
        var b = list.Find(1);
        void Bumps(string name, Action set, Action same)
        {
            int c = list.Changes;
            set();
            Assert.That(list.Changes, Is.EqualTo(c + 1), $"{name}: a change bumps");
            same();
            Assert.That(list.Changes, Is.EqualTo(c + 1), $"{name}: the same value does not");
        }
        Bumps("OverlapCount", () => b.OverlapCount = 4, () => b.OverlapCount = 4);
        Bumps("Enabled", () => b.Enabled = 0, () => b.Enabled = 0);
        Bumps("Suspended", () => b.Suspended = true, () => b.Suspended = true);
        Bumps("HeldInSums", () => b.HeldInSums = true, () => b.HeldInSums = true);
        Bumps("LevelData", () => b.LevelData = RidingLevel2, () => b.LevelData = RidingLevel2);
    }

    static string Source(params string[] rel)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "src", "Ms2.Ui", "Ms2.Ui.csproj")))
                return File.ReadAllText(Path.Combine(new[] { d.FullName }.Concat(rel).ToArray())).Replace("\r\n", "\n");
        Assert.Fail("the source tree is not above the test output");
        return null;
    }

    [Test]
    public void EveryWriterOfTheHeldEffectsAndTheBackingFieldsIsKnown()
    {
        // code only: a "Bump();" in a comment does not count
        var lines = Source("src", "Ms2.Ui", "Skills", "AdditionalBuffs.cs").Split('\n')
            .Select(l => l.IndexOf("//", StringComparison.Ordinal) is int c and >= 0 ? l[..c] : l).ToArray();
        // the held effects (m_mapAdditional): the field stays private, its writers are Add, Remove and ClearAll, each bumps
        var map = typeof(AdditionalBuffList).GetField("map", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.That(map, Is.Not.Null.And.Property("IsPrivate").True);
        var writer = new System.Text.RegularExpressions.Regex(@"\bmap(\[[^\]]*\]\s*=[^=]|\.(Remove|Clear|Add|TryAdd|TrimExcess|EnsureCapacity)\b)");
        var writers = new List<string>();
        for (int i = 0; i < lines.Length; i++)
        {
            if (!writer.IsMatch(lines[i])) continue;
            writers.Add(lines[i].Trim());
            bool bumped = lines.Skip(i).Take(3).Any(l => l.Contains("Bump();"));
            Assert.That(bumped, Is.True, $"line {i + 1}: a write to the held effects without Bump(): {lines[i].Trim()}");
        }
        Assert.That(writers, Is.EqualTo(new[] { "map[b.Key] = b;", "map.Remove(key);", "map.Clear();" }),
            "the writers of the held effects: a new one bumps the list (AdditionalBuffList.Changes)");
        Assert.That(string.Join("\n", lines), Does.Not.Contain("CollectionsMarshal"), "no write through a ref into the map");

        // a sum input's backing field is written only by its setter
        foreach (string field in new[] { "overlapCount", "enabled", "suspended", "heldInSums", "levelData" })
        {
            var assign = new System.Text.RegularExpressions.Regex($@"(?<![\w.])(this\.)?{field}\s*(=[^=]|\+=|-=|\+\+|--)");
            var at = lines.Select((l, i) => (l, i)).Where(x => assign.IsMatch(x.l)).Select(x => x.i + 1).ToList();
            Assert.That(at, Has.Count.EqualTo(1), $"{field}: written only in its setter (lines {string.Join(",", at)})");
            Assert.That(lines[at[0] - 1], Does.Contain("list.Bump();"), $"{field}'s setter bumps");
        }
    }

    [Test]
    public void EveryWriterOfTheHotTimeEventsRebuilds()
    {
        var lines = Source("src", "Ms2.Ui", "SpecialAbilityHotTimes.cs").Split('\n');
        var writer = new System.Text.RegularExpressions.Regex(@"\b(events|normal|pcBang)(\[[^\]]*\]\s*(=[^=]|\+=|-=)|\.(Remove|Clear|Add|TryAdd|SetAt|RemoveKey|RemoveAll)\b)");
        var at = lines.Select((l, i) => (l: l.Trim(), i)).Where(x => writer.IsMatch(x.l) && !x.l.StartsWith("//")).ToList();
        string Method(int line)
        {
            for (int i = line; i >= 0; i--)
                if (System.Text.RegularExpressions.Regex.Match(lines[i], @"^    (?:public |internal |private )?(?:static )?\w[\w<>,]* (\w+)\(") is { Success: true } m)
                    return m.Groups[1].Value;
            return "?";
        }
        var methods = at.Select(x => Method(x.i)).Distinct().OrderBy(n => n).ToList();
        Assert.That(methods, Is.EqualTo(new[] { "Apply", "Clear", "Rebuild" }),
            "the held events and sums are written by Apply (then Rebuild on a change), Clear (then Rebuild) and Rebuild, which " +
            "bumps Version; a new writer bumps it too");
        var text = string.Join("\n", lines);
        Assert.That(text, Does.Contain("if (changed) Rebuild();"));
        Assert.That(text, Does.Match(@"events\.RemoveAll\(\);\s*Rebuild\(\);"));
        Assert.That(text, Does.Match(@"void Rebuild\(\)\s*\{\s*Version = unchecked\(Version \+ 1\);"));
    }

    /// <summary>Ten buffs as a played session holds (a few with tier abilities), the 14 tier totals each frame.</summary>
    static Rig Played()
    {
        var r = new Rig();
        for (int k = 1; k <= 10; k++) r.Buffs.Apply(Add(k, (uint)(k % 3 == 0 ? 5 : k % 3 == 1 ? 1 : 4)));
        r.HotTimes.Apply(Hot(0, Ev(1, "78", "1")));
        r.Worn[2] = 1;
        return r;
    }

    [Test]
    [GameData]
    public void ATickDoesNotAllocate()
    {
        var r = Played();
        r.Run();
        r.Run();
        long least = long.MaxValue;
        for (int round = 0; round < 3; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) r.Run();                                     // skipped
            for (int i = 0; i < 100; i++) { r.Buffs.Find(1).OverlapCount = 1 + (i & 1); r.Run(); }  // read
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        TestContext.WriteLine($"1000 skipped + 100 read ticks: {least} bytes");
        Assert.That(least, Is.Zero);
    }

    [Test]
    [GameData]
    public void TickCostBeforeAndAfter()
    {
        var r = Played();
        Func<int, int> total = sa => !r.T.ItemOptions.IsSpecialNumber(sa) ? 0
            : WornEquipment.AbilityTotal(r.Worn[sa - First], sa, r.Buffs, r.HotTimes, r.PcBang);
        var full = new SkillTierOptionManager();
        const int n = 20000;
        double Ns(Action a)
        {
            for (int i = 0; i < n; i++) a();                                     // warm (tiered JIT)
            double best = double.MaxValue;
            for (int round = 0; round < 5; round++)
            {
                var sw = Stopwatch.StartNew();
                for (int i = 0; i < n; i++) a();
                best = Math.Min(best, sw.Elapsed.TotalMilliseconds * 1e6 / n);
            }
            return best;
        }
        var b = r.Buffs.Find(1);
        double before = Ns(() => full.Update(r.T.SkillTiers, total, r.Job));
        double beforeChange = Ns(() => { b.OverlapCount ^= 3; full.Update(r.T.SkillTiers, total, r.Job); });
        r.Run();
        double skipped = Ns(() => r.Run());
        double read = Ns(() => { b.OverlapCount ^= 3; r.Run(); });
        TestContext.WriteLine($"10 buffs, 14 tier abilities, a frame without a change: full read {before:F0} ns, tick {skipped:F0} ns; " +
                              $"a frame after a buff change that moves a tier: full read {beforeChange:F0} ns, tick {read:F0} ns");
        Assert.That(r.Levels(r.Manager), Is.EqualTo(r.Levels(r.Fresh())));
        Assert.That(skipped, Is.LessThan(before), "a frame without a change costs less than the full read");
    }
}
