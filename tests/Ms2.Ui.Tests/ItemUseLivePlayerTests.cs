using Ms2.Net.Packets;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The item slots' lock / disable marks for a live player (GitHub issue #213): GetItemRequirementError (inventory.cpp:1590) reads
/// the local PC's gender (PC::GetGender, pc.cpp:1804, set from the user block at OnAddUser, scenestategame.cpp:11142), job group
/// and level, so the HUD player built from the live user block (<see cref="PlayerStateLive.Apply"/>) must carry all three.
/// Every item of the data set is checked against the client's rule for each gender and job group, through GetItemUsableState
/// (uihelpers.cpp:480) and the slot builder's flag 4 (FUN_1409c3860: SetItemLock / SetDisable / SetItemConditionLock).
/// </summary>
[DataFixture]
public class ItemUseLivePlayerTests
{
    static readonly PerDataSet<(GameTables Tables, List<ItemData> All)> sets = new();

    static (GameTables Tables, List<ItemData> All) Set()
    {
        if (sets.Value.Tables == null)
        {
            var packs = TestData.Packs(DataSets.Dir());
            var tables = GameTables.Shared(packs, "en");
            sets.Value = (tables, ItemSweep.All(packs, tables.Items));
        }
        return sets.Value;
    }

    /// <summary>Every player job group of the data set's job table (a group with a sub job: GMS2's code 999 has none), so a new
    /// group is checked too; at least the 12 of both data sets (1, 10 ... 110).</summary>
    static List<int> JobGroups(GameTables tables)
    {
        var groups = tables.Skills.Jobs.AllJobs.Where(j => j.SubJob1 != 0).Select(j => j.JobGroupId).ToList();
        Assert.That(groups, Is.SupersetOf(new[] { 1, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110 }), "the job table's groups");
        return groups;
    }
    const int PlayerLevel = 30;

    /// <summary>The HUD player as a live session builds it: the stub's numbers first, then the own user block.</summary>
    static PlayerState LivePlayer(int gender, int jobGroup)
    {
        var p = new PlayerState { Gender = gender == 0 ? 1 : 0 };   // a stale gender the user block must replace
        p.Apply(new MyCharacter { User = new UserBlock { Name = "Live", Level = PlayerLevel, Gender = (byte)gender, JobCode = jobGroup, Job = jobGroup * 10 } });
        return p;
    }

    /// <summary>ItemLimit::IsJobAllowed (itemdatastruct.cpp:690) on the raw lists: job 0 never, a disabled job no, then (job 1 as
    /// 10) a jobLimit entry of 0, 1 or the job, else only an empty jobLimit.</summary>
    static bool JobAllowed(ItemData d, int job)
    {
        if (job == 0 || d.DisableJobLimit.Contains(job)) return false;
        int j = job == 1 ? 10 : job;
        return d.JobLimit.Count == 0 || d.JobLimit.Exists(l => l == 0 || l == 1 || l == j);
    }

    /// <summary>GetItemRequirementError's order (inventory.cpp:1590-1603) for a player outside a PC bang, without VIP, outside a
    /// wedding and with no emotion learned, mapped by GetItemUsableState: 2 disable (6, 2, 3), 1 lock (1), 3 condition lock (7).</summary>
    static int Expected(ItemData d, int gender, int job)
    {
        if (d.PCBang) return 2;
        if (d.GenderLimit != 2 && d.GenderLimit != gender) return 2;
        if (!JobAllowed(d, job)) return 2;
        if (d.LevelLimit > PlayerLevel) return 1;
        if (d.Vip || d.Wedding) return 3;
        return 0;
    }

    [Test]
    public void TheUserBlockGenderReachesTheHudPlayer()
    {
        var p = LivePlayer(1, 30);
        Assert.That((p.Gender, p.JobGroup, p.Level), Is.EqualTo((1, 30, PlayerLevel)));
        var male = LivePlayer(0, 30);
        Assert.That(male.Gender, Is.EqualTo(0));
    }

    /// <summary>Before the own FieldAddUser arrives the HUD player is seeded from the character-list block (the chosen path of
    /// <see cref="PlayerStateLive.Apply"/>), so the first bag draw already carries that character's gender.</summary>
    [Test]
    public void TheCharacterListBlockGivesTheGenderBeforeTheOwnUserBlock()
    {
        var p = new PlayerState { Gender = 0 };
        p.Apply(new MyCharacter(), new UserBlock { Name = "Chosen", Level = PlayerLevel, Gender = 1, JobCode = 30, Job = 300 });
        Assert.That((p.Gender, p.JobGroup, p.Level), Is.EqualTo((1, 30, PlayerLevel)));
        // the own user block, once it arrives, wins over the character-list block
        p.Apply(new MyCharacter { User = new UserBlock { Name = "Live", Level = PlayerLevel, Gender = 0, JobCode = 30, Job = 300 } },
            new UserBlock { Name = "Chosen", Level = PlayerLevel, Gender = 1, JobCode = 30, Job = 300 });
        Assert.That(p.Gender, Is.EqualTo(0));
    }

    [Test]
    [GameData]
    public void EveryItemsMarkFollowsTheLivePlayersGenderJobAndLevel()
    {
        var (tables, all) = Set();
        var fails = new Dictionary<string, int>();
        int checks = 0, gendered = 0;
        var byState = new int[4];
        foreach (var d in all) if (d.GenderLimit != 2) gendered++;
        foreach (int gender in new[] { 0, 1 })
            foreach (int job in JobGroups(tables))
            {
                var use = new ItemUse { Player = LivePlayer(gender, job), ServerTime = () => 1000 };
                foreach (var d in all)
                {
                    var item = Item.Create(d, 0);
                    int want = Expected(d, gender, job), got = use.UsableState(item);
                    checks++;
                    byState[want]++;
                    if (got == want) continue;
                    string cause = (d.GenderLimit != 2 ? "gender-limited " : "") + $"mark {got} for {want}";
                    fails[cause] = fails.TryGetValue(cause, out int n) ? n + 1 : 1;
                    if (fails[cause] <= 3) TestContext.WriteLine($"gender {gender} job {job}: item {d.Id} genderLimit {d.GenderLimit} mark {got}, client {want}");
                }
            }
        TestContext.WriteLine($"items {all.Count} ({gendered} with a gender limit), checks {checks}: none {byState[0]}, lock {byState[1]}, disable {byState[2]}, condition lock {byState[3]}; fails {string.Join(", ", fails.Select(f => $"{f.Key} {f.Value}"))}");
        Assert.That(gendered, Is.GreaterThan(0), "the data has gender-limited items");
        Assert.That(fails, Is.Empty);
    }

    /// <summary>recommendJobs never feeds the mark (ItemLimit::IsJobAllowed, itemdatastruct.cpp:690, reads jobLimit and
    /// disableJobLimit only): every item the job may use but is not recommended for (the other classes' weapons) gets no mark from
    /// the job, while the jobLimit items of other jobs get the X; both kinds exist for every job group.</summary>
    [Test]
    [GameData]
    public void RecommendJobsNeverGivesTheJobMark()
    {
        var (tables, all) = Set();
        var plain = all.Where(d => d.GenderLimit == 2 && !d.PCBang && !d.Vip && !d.Wedding && d.LevelLimit <= PlayerLevel).ToList();
        foreach (int job in JobGroups(tables))
        {
            var use = new ItemUse { Player = LivePlayer(0, job), ServerTime = () => 1000 };
            int notRecommended = 0, jobLimited = 0;
            var wrong = new List<int>();
            foreach (var d in plain)
            {
                int got = use.UsableState(Item.Create(d, 0));
                if (!JobAllowed(d, job)) { jobLimited++; if (got != 2) wrong.Add(d.Id); }
                else if (!d.IsJobRecommended(job)) { notRecommended++; if (got != 0) wrong.Add(d.Id); }
            }
            TestContext.WriteLine($"job {job}: jobLimit X {jobLimited}, not recommended without a mark {notRecommended}, wrong {wrong.Count}");
            Assert.That((jobLimited > 0, notRecommended > 0), Is.EqualTo((true, true)), $"job {job}: the data has both kinds");
            Assert.That(wrong, Is.Empty, $"job {job}: items {string.Join(",", wrong.Take(10))}");
        }
    }

    [Test]
    [GameData]
    public void TheInventorySlotGreysOnlyTheOtherGendersItems()
    {
        var (tables, all) = Set();
        var model = new UiModel(tables) { HasLocalPlayer = true };
        int marked = 0, clear = 0;
        foreach (int gender in new[] { 0, 1 })
        {
            var use = new ItemUse { Player = LivePlayer(gender, 30), ServerTime = () => 1000 };
            var sources = new ItemSlot.Sources { UsableState = use.UsableState };
            foreach (var d in all)
            {
                // a gender-limited item every other check passes (the wizard job, the player's level, no PC bang / VIP / wedding)
                if (d.GenderLimit == 2 || d.Type == 0x13 || d.PCBang || d.Vip || d.Wedding || d.LevelLimit > PlayerLevel || !JobAllowed(d, 30)) continue;
                var slot = new List<(string, object)>();
                ItemSlot.Build(slot, Item.Create(d, 0), true, 4, model, sources);
                bool disable = slot.Exists(e => e.Item1 == "disable");
                bool other = d.GenderLimit != gender;
                Assert.That(disable, Is.EqualTo(other), $"gender {gender}: item {d.Id} (genderLimit {d.GenderLimit}) disable mark");
                if (disable) marked++; else clear++;
            }
        }
        TestContext.WriteLine($"gender-limited wizard items: marked {marked} (other gender), clear {clear} (own gender)");
        Assert.That(marked, Is.GreaterThan(0));
        Assert.That(clear, Is.GreaterThan(0));
    }
}
