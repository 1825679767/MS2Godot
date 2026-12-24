using System.Text;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The compact auto-cast's rules of the GMS2 client (skillslot.cpp's GMS2 branch, @0x140c40350, @0x140c40870, @0x140c40cf0): a used
/// spirit recovery skill goes to the end of the list, a list of nothing but those refills once the spirit is above the job's
/// baseSP, a survival field casts nothing, and the used entry is the level's origin skill. Then every job's row of
/// table/skillcompactcontrol.xml played for 60 s with the spirit running out, against the client's rules written out a second
/// time here (<see cref="Rules"/>): with the GMS2 rules on GMS2 data, without them on KMS data.
/// </summary>
[DataFixture]
public class CompactCastGms2Tests
{
    const long Action = 0xaae61;
    static readonly Func<long, bool> Down = a => a == Action;

    static SkillTables Skills(bool gms2) => new(JobTable.Empty, new SkillDataTable(() => new[] { XDocument.Parse("<ms2>"
        + "<skill id=\"20\"><basic mainType=\"1\"><kinds type=\"0\"/></basic><level value=\"1\"><consume><stat sp=\"30\"/></consume></level></skill>"
        + "<skill id=\"21\"><basic mainType=\"1\"><kinds type=\"0\" spRecoverySkill=\"1\"/></basic><level value=\"1\"/></skill>"
        + "<skill id=\"22\"><basic mainType=\"1\"><kinds type=\"0\" spRecoverySkill=\"1\"/></basic><level value=\"1\"/></skill>"
        // 23: a combo step of 20; 24: a changed form of 20; 25: a combo step that names no origin; 26: names one in the changeSkill only at level 2
        + "<skill id=\"23\"><basic mainType=\"1\"><kinds type=\"0\"/></basic><level value=\"1\"><combo comboSkill=\"1\" comboOriginSkill=\"20\"/></level></skill>"
        + "<skill id=\"24\"><basic mainType=\"1\"><kinds type=\"0\"/></basic><level value=\"1\"><changeSkill originSkillID=\"20\"/></level></skill>"
        + "<skill id=\"25\"><basic mainType=\"1\"><kinds type=\"0\"/></basic><level value=\"1\"><combo comboSkill=\"1\"/><changeSkill originSkillID=\"20\"/></level></skill>"
        + "<skill id=\"26\"><basic mainType=\"1\"><kinds type=\"0\"/></basic><level value=\"1\"/><level value=\"2\"><changeSkill originSkillID=\"20\"/></level></skill>"
        + "</ms2>") }, (e, n, _) => e.Elements(n).ToList(), gms2Rows: gms2));

    static readonly SkillCompactControlTable Table = new(XDocument.Parse(
        "<ms2><job code=\"0\" baseSP=\"40\"><skill id=\"21\"/><skill id=\"20\" repeatCount=\"1\"/><skill id=\"22\"/><skill id=\"26\"/></job></ms2>"), _ => true, true);

    SlotWorld w;

    // the global client's book: every skill of the table learnt at level 1
    static JobSystem Book(SkillTables t)
    {
        var jobs = new JobSystem(t);
        jobs.Read(0, 0, Enumerable.Range(20, 7).Select(id => new BookSkill(id, 1, false, true, true)));
        return jobs;
    }

    CompactCast Cast(bool gms2, params int[] ticked)
    {
        var t = Skills(gms2);
        w = new SlotWorld
        {
            Tables = t, Jobs = Book(t), Level = 10, Hp = 100, Sp = 100, Ep = 100, Field = new SlotField(),
            CooldownRemain = (_, _) => 0f,
        };
        var c = new CompactCast();
        c.SetConfigs(new[] { new SkillMacroTab("a", Action, ticked) }, true, true, Down, 0, w, Table);
        return c;
    }

    void Update(CompactCast c) => c.Update(false, true, Down, 0, w, Table);
    uint Pick(CompactCast c) => c.Pick(false, false, true, Down, w, 5000, null);
    void Used(CompactCast c, uint id, int level = 1) => c.Used(true, w.Tables.GetSkillData(id), level);

    [Test]
    public void AUsedRecoverySkillGoesToTheEndOfTheList()
    {
        var c = Cast(true, 20, 21, 22);
        Assert.That(c.Chains, Is.EqualTo(new uint[] { 21, 20, 20, 22 }));
        Used(c, 21);
        Assert.That(c.Chains, Is.EqualTo(new uint[] { 20, 20, 22, 21 }));
        Assert.That(Pick(c), Is.EqualTo(20u));
        Used(c, 20);
        Assert.That(c.Chains, Is.EqualTo(new uint[] { 20, 22, 21 }), "any other skill leaves it");
    }

    [Test]
    public void AListOfRecoverySkillsRefillsAboveTheJobsBaseSpirit()
    {
        var c = Cast(true, 20, 21, 22);
        Used(c, 20); Used(c, 20); Used(c, 21);
        Assert.That(c.Chains, Is.EqualTo(new uint[] { 22, 21 }));
        w.Sp = 40;
        Update(c);
        Assert.That(c.Chains, Is.EqualTo(new uint[] { 22, 21 }), "at the base, not above it");
        w.Sp = 41;
        Update(c);
        Assert.That(c.Chains, Is.EqualTo(new uint[] { 22, 21, 20, 20 }), "what is still there keeps its place");
        Update(c);
        Assert.That(c.Chains.Count, Is.EqualTo(4), "20 is no recovery skill");
    }

    [Test]
    public void KmsRowsKeepTheKmsRules()
    {
        var c = Cast(false, 20, 21, 22);
        Used(c, 21);
        Assert.That(c.Chains, Is.EqualTo(new uint[] { 20, 20, 22 }), "out of the list");
        Used(c, 20); Used(c, 20);
        Update(c);
        Assert.That(c.Chains, Is.EqualTo(new uint[] { 22 }), "one entry left: no refill");
        w.Field.MapType = 15;
        Assert.That(Pick(c), Is.EqualTo(22u));
    }

    [TestCase(14, 20u)]
    [TestCase(15, 0u)]
    [TestCase(16, 0u)]
    [TestCase(17, 20u)]
    public void ASurvivalFieldCastsNothing(int mapType, uint picked)
    {
        var c = Cast(true, 20);
        w.Field.GlobalSurvival = SurvivalFieldRules.Kind(true, mapType) != 0;
        Assert.That(Pick(c), Is.EqualTo(picked));
    }

    [Test]
    public void AKoreanSessionOnGlobalDataCastsOnASurvivalField()
    {
        var c = Cast(true, 20);
        w.Field.MapType = 15;
        w.Field.GlobalSurvival = SurvivalFieldRules.Kind(false, 15) != 0;
        Assert.That(Pick(c), Is.EqualTo(20u), "the rule belongs to the session, not to the data");
    }

    [Test]
    public void TheUsedEntryIsTheLevelsOriginSkill()
    {
        uint[] After(uint used, int level = 1) { var c = Cast(true, 20, 26); Used(c, used, level); return c.Chains.ToArray(); }
        Assert.That(After(23), Is.EqualTo(new uint[] { 20, 26 }), "the combo step's comboOriginSkill");
        Assert.That(After(24), Is.EqualTo(new uint[] { 20, 26 }), "the changed form's originSkillID");
        Assert.That(After(25), Is.EqualTo(new uint[] { 20, 20, 26 }), "a combo step without an origin takes nothing out");
        Assert.That(After(26), Is.EqualTo(new uint[] { 20, 20 }), "level 1 names no origin: itself");
        Assert.That(After(26, 2), Is.EqualTo(new uint[] { 20, 26 }), "level 2 does");
    }

    [Test]
    public void TheRulesAllocateNothing()
    {
        var c = Cast(true, 21, 22);
        var s = w.Tables.GetSkillData(21);
        Assert.That(Alloc.Least(() =>
        {
            for (int i = 0; i < 1000; i++) { Update(c); Pick(c); c.Used(true, s, 1); }
        }), Is.LessThan(512));
    }

    // ---- 60 s per job ----

    /// <summary>The client's lists written out on their own: the KMS rules, and the GMS2 client's with <c>gms2</c>.</summary>
    sealed class Rules(SlotWorld w, SkillCompactControlTable table, int job, int[] ticked, bool gms2, Func<uint, bool> recovery, Func<uint, int, uint> usedId)
    {
        readonly List<uint> ui = new(), chain = new();

        public void Update()
        {
            bool fillUi = ui.Count == 0, fill = chain.Count == 0 || (gms2 && w.Sp > table.GetBaseSP(job) && chain.All(recovery));
            foreach (var row in table.GetJobSkills(job))
            {
                var lv = w.Tables.GetSkillData(row.SkillId)?.GetLevelData(w.Jobs.SkillLevel(row.SkillId));
                if (!ticked.Contains((int)row.SkillId) || !w.Jobs.IsLearned(row.SkillId) || lv == null) continue;
                if (lv.Condition.UseCoolDownShowUI) { if (fillUi) ui.Add(row.SkillId); }
                else if (fill && !chain.Contains(row.SkillId)) chain.AddRange(Enumerable.Repeat(row.SkillId, 1 + row.RepeatCount));
            }
        }

        public uint Pick()
        {
            foreach (uint id in ui.Concat(chain))
            {
                if (CastGate.LevelData(w, id) is not { } lv) continue;
                if (lv.Skill.RechargeMaxCount > 0 ? w.RechargeRemain(lv.Skill) == 0 : w.CooldownRemain(id, 0) > 0) continue;
                if (CastGate.Why(w, lv, false) == 0) return id;
            }
            return 0;
        }

        public void Used(uint id, int level)
        {
            uint entry = usedId(id, level);
            if (chain.Remove(entry) && gms2 && recovery(entry)) chain.Add(entry);
        }
    }

    /// <summary>
    /// One job's 60 s with the key held: a pick every 100 ms, 600 ms a cast, each skill's own cost, cooldown and charges at level 1.
    /// The spirit starts at 100 of 100 and comes back at 1 per second and 15 per cast of a recovery skill: a fixed amount stands
    /// in for the skills' own effects, which the server applies.
    /// </summary>
    static List<(int Ms, uint Id)> Play(SlotWorld w, Action update, Func<uint> pick, Action<uint, int> used, Func<uint, bool> recovery)
    {
        var casts = new List<(int, uint)>();
        var c = new SkillCooltimes(w.Tables.GetSkillData);
        uint now = 1000;
        int busy = 0;
        w.Sp = 100;
        w.CooldownRemain = (id, _) => c.Remain(id, true, now);
        w.RechargeRemain = c.RechargeRemain;
        c.UseJobSystem(() => w.Jobs);
        for (int ms = 0; ms < 60000; ms += 100)
        {
            now = (uint)(1000 + ms);
            if (ms % 1000 == 0) w.Sp = Math.Min(100, w.Sp + 1);
            c.Update(now);
            update();
            if (ms < busy || pick() is not (> 0 and var id)) continue;
            var lv = CastGate.LevelData(w, id);
            casts.Add((ms, id));
            busy = ms + 600;
            w.Sp = Math.Min(100, w.Sp - lv.Sp + (recovery(id) ? 15 : 0));
            c.Start(now, id, lv.Cooldown, 0, false, now);
            c.OnRechargeSkillUsed(lv.Skill, now);
            used(id, lv.Level);
        }
        return casts;
    }

    static XElement File(PackSet packs, uint id) => packs.Exists("Xml", JobTable.Gms2SkillFile(id)) ? GameStrings.Parse(packs.Read("Xml", JobTable.Gms2SkillFile(id))).Root : null;

    [Test, GameData]
    public void EveryJobsRowCastsAsTheClientsRulesFor60Seconds()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var table = tables.SkillCompactControl;
        bool gms2 = !DataSets.HoldsKmsData;
        var files = new Dictionary<uint, XElement>();
        XElement Of(uint id) => files.TryGetValue(id, out var e) ? e : files[id] = File(packs, id);
        bool Recovery(uint id) => (string)Of(id)?.Element("basic")?.Element("kinds")?.Attribute("spRecoverySkill") == "1";
        // the raw files' origin of a used skill; the KMS rows have it as the row's originID
        uint UsedId(uint id, int level)
        {
            if (!gms2) return tables.Skills.GetSkillData(id).OriginId;
            var lv = Of(id).Elements("level").First(l => (string)l.Attribute("value") == level.ToString());
            static uint U(XElement e, string a) => uint.TryParse((string)e?.Attribute(a), out uint v) ? v : 0;
            if (U(lv.Element("combo"), "comboSkill") != 0) return U(lv.Element("combo"), "comboOriginSkill");
            return U(lv.Element("changeSkill"), "originSkillID") is > 0 and var o ? o : id;
        }

        var text = new StringBuilder();
        var bad = new List<string>();
        int jobs = 0, changed = 0, total = 0, recoveries = 0;
        foreach (int job in new[] { 1, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110 })
        {
            var rows = table.GetJobSkills(job);
            Assert.That(rows, Is.Not.Null.And.Not.Empty, $"job {job}");
            jobs++;
            SlotWorld World()
            {
                var js = new JobSystem(tables.Skills);
                js.Read(2, job, tables.Skills.Jobs.GetJobData(job).Skills.Select(r => new BookSkill((int)r.SkillId, 1, false, true, false)));
                // the hands the job's skills ask for, each from the first row that names one
                var weapons = rows.Select(r => tables.Skills.GetSkillData(r.SkillId)).Where(s => s != null).SelectMany(s => s.Weapons).ToList();
                int right = weapons.FirstOrDefault(x => x.RightHand != 0).RightHand, left = weapons.FirstOrDefault(x => x.LeftHand != 0).LeftHand;
                return new SlotWorld
                {
                    Tables = tables.Skills, Jobs = js, Level = 99, Hp = 100, MaxHp = 100, Ep = 100, MaxEp = 100, MaxSp = 100, Field = new SlotField(),
                    Weapon = (right, left),
                };
            }
            // twice: with every skill of the row ticked, and with those of the chains list only (short cooldowns of the list before it
            // can fill the whole time)
            foreach (bool chainsOnly in new[] { false, true })
            {
                var ticked = rows.Where(r => !chainsOnly || tables.Skills.GetSkillData(r.SkillId)?.GetLevelData(1) is { Condition.UseCoolDownShowUI: false })
                    .Select(r => (int)r.SkillId).ToArray();
                var tab = new[] { new SkillMacroTab("a", Action, ticked) };

                var own = World();
                var cast = new CompactCast();
                cast.SetConfigs(tab, true, true, Down, job, own, table);
                var got = Play(own, () => cast.Update(false, true, Down, job, own, table), () => cast.Pick(false, false, true, Down, own, 5000, null),
                    (id, lv) => cast.Used(true, tables.Skills.GetSkillData(id), lv), Recovery);

                List<(int, uint)> By(bool rule)
                {
                    var rw = World();
                    var r = new Rules(rw, table, job, ticked, rule, Recovery, rule || !gms2 ? UsedId : (id, _) => tables.Skills.GetSkillData(id).OriginId);
                    return Play(rw, r.Update, r.Pick, r.Used, Recovery);
                }
                var want = By(gms2);
                var before = By(false);
                total += got.Count;
                string play = $"job {job}{(chainsOnly ? " chains" : "")}";
                if (got.Select(x => x.Id).Distinct().Count() < 2) bad.Add($"{play}: the sample plays one skill only");
                recoveries += want.Count(x => Recovery(x.Item2));
                if (!got.SequenceEqual(want))
                {
                    int i = got.Zip(want).TakeWhile(p => p.First == p.Second).Count();
                    bad.Add($"{play}: cast {i} is {(i < got.Count ? got[i] : default)}, the client's {(i < want.Count ? want[i] : default)}");
                }
                if (!before.SequenceEqual(want)) changed++;
                foreach (var (name, list) in new[] { ("before", before), ("after", want) })
                    text.AppendLine($"{DataSets.Name} {play} baseSP {table.GetBaseSP(job)} {name}: {list.Count} casts, {list.Count(x => Recovery(x.Item2))} of recovery skills: "
                        + string.Join(" ", list.Select(x => $"{x.Item1 / 1000.0:0.0}:{x.Item2}{(Recovery(x.Item2) ? "r" : "")}")));
            }
        }
        if (Environment.GetEnvironmentVariable("MS2_COMPACT_CASTS_OUT") is { Length: > 0 } dir)
            System.IO.File.WriteAllText(Path.Combine(dir, $"casts-{DataSets.Name}.txt"), text.ToString());
        TestContext.Progress.WriteLine($"compact casts ({DataSets.Name}): {jobs} jobs, {total} casts in 60 s each, {recoveries} of recovery skills, {changed} of the {2 * jobs} plays cast otherwise than by the KMS rules");
        Assert.That(bad, Is.Empty, string.Join("\n", bad));
        if (gms2) Assert.That(recoveries, Is.GreaterThan(0), "recovery skills are cast");
        if (gms2) Assert.That(changed, Is.GreaterThan(0), "the GMS2 rules show in the sample");
        else Assert.That(changed, Is.Zero);
    }

    [Test, GameData]
    public void EveryMotionThatIgnoresTheAttackSpeedPlaysAtItsOwn()
    {
        // GMS2 StateSkill::GetMotionSpeedScale takes the sequence speed as is for ignoreASP; the row that has it has move type 3,
        // which the KMS client's rule already leaves alone
        if (DataSets.HoldsKmsData) Assert.Pass("the KMS files have no ignoreASP");
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en").Skills;
        var found = new List<uint>();
        int checkedMotions = 0;
        foreach (var s in tables.Skills.Rows.ToList())
        {
            string path = JobTable.Gms2SkillFile(s.Id);
            if (!packs.Exists("Xml", path) || !Encoding.UTF8.GetString(packs.Read("Xml", path)).Contains("ignoreASP=\"1\"")) continue;
            found.Add(s.Id);
            foreach (var lv in File(packs, s.Id).Elements("level"))
            {
                var own = s.GetLevelData(int.Parse((string)lv.Attribute("value")));
                var motions = lv.Elements("motion").ToList();
                if (own == null || own.Motions.Count != motions.Count) continue;
                for (int i = 0; i < motions.Count; i++)
                    if (motions[i].Element("motionProperty") is { } p && (string)p.Attribute("ignoreASP") == "1")
                    {
                        checkedMotions++;
                        Assert.That(SkillCast.MotionSpeedScale(new CastRecord { Skill = s, Level = own, Motion = (byte)i }, 150),
                            Is.EqualTo(float.Parse((string)p.Attribute("sequenceSpeed"), System.Globalization.CultureInfo.InvariantCulture)), $"skill {s.Id} level {own.Level} motion {i}");
                    }
            }
        }
        Assert.That(found, Is.EqualTo(new uint[] { 10500153 }));
        Assert.That(checkedMotions, Is.GreaterThan(0));
    }
}
