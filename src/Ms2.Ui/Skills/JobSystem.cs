using Ms2.Net.Packets;

namespace Ms2.Ui.Skills;

/// <summary>One skill of a skill book (JobSkill, src/ms2/guess/jobsystem.cpp:37): the packet's level and flags, and its job table row.</summary>
public sealed class JobSkill
{
    public readonly uint Id;
    public ushort Level = 1;
    public bool Changed, Learned, Extra;
    /// <summary>m_spData: the job table row (of the skill, or of the skill it is a sub skill of).</summary>
    public JobSkillData Data;

    public JobSkill(uint id) { Id = id; }

    /// <summary>The copy constructor the simulator snapshots with.</summary>
    public JobSkill Copy() => new(Id) { Level = Level, Changed = Changed, Learned = Learned, Extra = Extra, Data = Data };

    /// <summary>Init @0x140637ba0 (:44): the job's row (none only for an extra skill) and a skill table row.</summary>
    public bool Init(JobData job, SkillTables t)
    {
        Data = job?.GetSkillData(Id);
        if (!Extra && Data == null) return false;
        return t.GetSkillData(Id) != null;
    }

    /// <summary>GetJobLevel @0x140637e00 (:82): the row's rank, 0 without one.</summary>
    public int JobLevel => Data?.JobLevel ?? 0;
    /// <summary>IsSubSkill @0x140637e50 (:90).</summary>
    public bool IsSubSkill => Data != null && Id != Data.SkillId;
    /// <summary>IsLearn @0x140637ec0 (:98).</summary>
    public bool IsLearn => Data?.IsLearn ?? false;

    /// <summary>GetUsedPoint @0x140637ce0 (:62): 0 without skill data or for a sub skill; a learn-with-rank or extra skill spends
    /// level - 1; another spends its level when learnt.</summary>
    public int UsedPoint(SkillTables t)
    {
        if (t.GetSkillData(Id) == null) return 0;
        if (IsSubSkill) return 0;
        if (IsLearn || Extra) return Level - 1;
        return Learned ? Level : 0;
    }
}

/// <summary>
/// The local player's JobSystem (guess/jobsystem.cpp) as JobSystemCli (client/ms2/jobsystemcli.cpp) reads it: the rank, the
/// job and the skills of the Job / FieldAddUser stream (JobSystem::vfunc_7 @0x140638f10). The skill set (CSkillSystem::GetSkillSet),
/// the skill tier options (CSkillTierOptionManager, PC::GetSkillTree) and the lapenshard levels have no feed here; they are
/// the hooks <see cref="SkillSet"/>, <see cref="TierLevel"/>, <see cref="LapenshardLevel"/> (null / 0 = none);
/// <see cref="ForPlayer"/> sets the first two from the model.
/// </summary>
public sealed class JobSystem
{
    readonly SkillTables t;
    readonly SortedDictionary<uint, JobSkill> skills = new();     // m_skills: std::map by id
    readonly Dictionary<uint, JobSkill> byId = new();              // the same skills for FindSkill (a SortedDictionary lookup allocates)
    readonly Dictionary<int, int> usedPoints = new();

    public int Rank { get; private set; }
    public JobData Job { get; private set; }
    public int TotalPoint { get; private set; }

    /// <summary>CSkillSystem::GetSkillSet of the player's skill system (null = none).</summary>
    public Func<SkillSet> SkillSet = () => null;

    /// <summary>CSkillSet::GetSkillLevel of the current set (0 = no set, or not in it).</summary>
    ushort SkillSetLevel(uint id) => SkillSet() is { } s ? (ushort)s.GetSkillLevel((int)id) : (ushort)0;
    /// <summary>CSkillTierOptionManager::GetSkillLevel (skilltieroptionmanager.cpp:133).</summary>
    public Func<uint, ushort> TierLevel = _ => 0;
    /// <summary>MyPC::GetLapenshardSkillLevel, read with feature 0xd3.</summary>
    public Func<uint, ushort> LapenshardLevel = _ => 0;
    public Func<int, bool> IsFeatureEnabled = _ => false;
    /// <summary>PC::GetNormalAttackSkillId of the player (0 = none), the first answer of the GMS2 learnt test.</summary>
    public Func<int> NormalAttackSkill = () => 0;

    public JobSystem(SkillTables tables) { t = tables ?? SkillTables.Empty; }

    /// <summary>The local player's job system as JobSystemCli reads it: the model's features and the skill set the player holds
    /// now (CSkillSystem::GetSkillSet), the own skill tier and lapenshard levels, the book read.</summary>
    public static JobSystem ForPlayer(UiModel model, SkillBook book)
    {
        var jobs = new JobSystem(model.Tables.Skills)
        {
            IsFeatureEnabled = model.IsFeatureEnabled, SkillSet = () => model.SkillSets.Current, TierLevel = model.SkillTiers.GetSkillLevel,
            NormalAttackSkill = () => model.NormalAttackSkill, LapenshardLevel = id => model.LapenshardSkillLevel(id),
        };
        jobs.Read(book);
        jobs.FollowLevel(model.Player.Level);
        return jobs;
    }

    /// <summary>JobSystem::vfunc_7 @0x140638f10 (:274): rank, job group, the skills (a skill Init drops is not kept), then RecalcPoints.</summary>
    public void Read(int rank, int jobGroup, IEnumerable<BookSkill> list)
    {
        Rank = rank;
        Job = t.Jobs.GetJobData(jobGroup);
        skills.Clear();
        byId.Clear();
        foreach (var b in list)
        {
            var s = new JobSkill((uint)b.SkillId) { Level = (ushort)b.Level, Changed = b.Changed, Learned = b.Learned, Extra = b.Extra };
            if (!s.Init(Job, t)) continue;
            if (skills.TryAdd(s.Id, s)) byId[s.Id] = s;
        }
        RecalcPoints();
    }

    public void Read(SkillBook book) => Read(book?.Rank ?? 0, book?.JobGroup ?? 0, book?.Skills ?? Array.Empty<BookSkill>());

    /// <summary>GetJobGroupID @0x140639340 (:319).</summary>
    public int JobGroupId => Job?.JobGroupId ?? 0;
    /// <summary>GetSubJob @0x1406393f0 (:327): the job's sub job of the rank (PC::GetSubJob).</summary>
    public int SubJob => Job?.GetSubJob(Rank) ?? 0;

    /// <summary>FindSkill @0x1406394d0 (:341).</summary>
    public JobSkill FindSkill(uint id) => byId.TryGetValue(id, out var s) ? s : null;

    /// <summary>GetSkills @0x1406395c0 (:351): in id order, learnt ones only or all, sub skills left out or not.</summary>
    public List<JobSkill> GetSkills(bool learnedOnly, bool noSubSkills) =>
        skills.Values.Where(s => (!learnedOnly || s.Learned) && (!noSubSkills || !s.IsSubSkill)).ToList();

    /// <summary>RecalcPoints @0x140639970 (:400): the learnt skills' used points by rank and in total (left as they were when none is learnt).</summary>
    void RecalcPoints()
    {
        var learnt = GetSkills(true, false);
        if (learnt.Count == 0) return;
        TotalPoint = 0;
        usedPoints.Clear();
        foreach (var s in learnt)
        {
            int p = s.UsedPoint(t);
            usedPoints[s.JobLevel] = usedPoints.GetValueOrDefault(s.JobLevel) + p;
            TotalPoint += p;
        }
    }

    /// <summary>
    /// JobSystemCli::vfunc_4 @0x140a6de80 (jobsystemcli.cpp:123), the level change (OnLevelUp, scenestategame.cpp:9541):
    /// UpdateLearnable @0x140639d90 (jobsystem.cpp:453), then Refresh. UpdateLearnable takes each skill learnt by rank
    /// (IsLearn): learnt when the rank reaches its job level, changed when it was not learnt before, its sub skills synced;
    /// then RecalcPoints. The level itself is not read (checked against the exe: the compare is the rank at +0x5c against
    /// GetJobLevel). Refresh's NotifySkill of each learnt skill (jobsystemcli.cpp:182) has no listener here.
    /// The GMS2 rule (CJobClass::UpdateLearnable @gms 0x1403b6230, jobsystem_gms2.cpp:229) reads the level: learnt from the
    /// &lt;learn&gt; row's level on when the sub job reaches the skill's subJobCode; changed only for a row with a level.
    /// </summary>
    public void UpdateLearnable(int level)
    {
        foreach (var s in skills.Values)
        {
            if (!s.IsLearn) continue;
            bool was = s.Learned;
            if (Job is { IsGms2: true })
            {
                s.Learned = level >= s.Data.LearnLevel && SubJob >= s.Data.SubJobCode;
                s.Changed = !was && s.Learned && s.Data.LearnLevel > 0;
            }
            else
            {
                s.Learned = Rank >= s.JobLevel;
                s.Changed = !was && s.Learned;
            }
            SyncSubSkills(s);
        }
        RecalcPoints();
    }

    /// <summary>The global client has one job system, which <see cref="UpdateLearnable"/> brings to each new level; a window here
    /// reads the server's book into its own, which can be older than the last level. A Korean book is left as it came: its rule
    /// reads the rank, which only a new book changes.</summary>
    public void FollowLevel(int level)
    {
        if (Job is { IsGms2: true } && level > 0) UpdateLearnable(level);
    }

    /// <summary>SyncSubSkills @0x14063a330 (:489): the job row's sub skills take the skill's learnt state and its level,
    /// capped by their own max level (SkillData::FUN_1407e9ac0).</summary>
    void SyncSubSkills(JobSkill s)
    {
        if (Job?.FindSkill(s.Id) is not { } d) return;
        foreach (uint sub in d.SubSkillIds)
        {
            if (FindSkill(sub) is not { } ss || t.GetSkillData(sub) is not { } sd) continue;
            ss.Learned = s.Learned;
            ushort max = t.MaxLevel(sd);
            ss.Level = max < s.Level ? max : s.Level;
        }
    }

    /// <summary>JobSystemCli::ChangedMainSkills @0x140a6e4d0 (jobsystemcli.cpp:226): the skills the server flagged changed
    /// (m_bChanged) that have a skill table row and are not sub skills; the game menu's skill book count.</summary>
    public int ChangedMainSkills()
    {
        int n = 0;
        foreach (var s in skills.Values)
            if (s.Changed && t.GetSkillData(s.Id) != null && !s.IsSubSkill) n++;
        return n;
    }

    /// <summary>GetUsedPoint @0x140639b40 (:427).</summary>
    public int GetUsedPoint(int jobLevel) => usedPoints.GetValueOrDefault(jobLevel);

    /// <summary>
    /// JobSystemCli::vfunc_2 @0x140a6da90 (jobsystemcli.cpp:81): an unknown skill is not learnt; a skill that is not a book
    /// skill kind (SkillData::FUN_1407e9f30: main types 1, 3-5, 7, 10, 11, 13-15, 17-19) is; then the skill set, the tier
    /// option, the lapenshard level (feature 0xd3), the tier of the skill it is a sub skill of; then JobSystem::vfunc_2 (:214),
    /// the book's learnt flag. A GMS2 row takes the GMS2 client's (@gms 0x14057cc50, jobsystemcli_gms2.cpp:105): the player's
    /// normal attack skill now (<see cref="NormalAttackSkill"/>) and the kinds of <see cref="SkillData.Gms2NotBookKind"/> are
    /// learnt, every other skill, the swim dash and the wall climbing too, needs one of the rest (the lapenshard level behind
    /// that client's feature 0xe8; INFERRED: KMS 0xd3, the same feature). 0 B.
    /// </summary>
    public bool IsLearned(uint id)
    {
        var d = t.GetSkillData(id);
        if (d == null) return false;
        if (d.Gms2NotBookKind is { } free ? free || id == (uint)NormalAttackSkill() : !IsBookSkillKind(d)) return true;
        return LearnedPastKind(id);
    }

    /// <summary>The skill's row is of the GMS2 data.</summary>
    public bool IsGms2Skill(uint id) => t.GetSkillData(id) is { IsGms2Row: true };

    /// <summary>vfunc_2 after its kind short cut (jobsystemcli.cpp:88-113; GMS2 @0x14057ccf2 on).</summary>
    bool LearnedPastKind(uint id)
    {
        if (SkillSet()?.HasSkill((int)id) == true) return true;            // jobsystemcli.cpp:91-95
        if (TierLevel(id) > 0) return true;
        if (IsFeatureEnabled(0xd3) && LapenshardLevel(id) > 0) return true;
        if (Job != null && Job.FindSubSkill(id) is { } parent && TierLevel(parent.SkillId) > 0) return true;
        return FindSkill(id)?.Learned ?? false;
    }

    /// <summary>SkillData::FUN_1407e9f30 (skilloverlapcompare.cpp:1111).</summary>
    public static bool IsBookSkillKind(SkillData d) => d.MainType is not (1 or 3 or 4 or 5 or 7 or 10 or 11 or 13 or 14 or 15 or 17 or 18 or 19);

    /// <summary>JobSystemCli::vfunc_5 @0x140a6dec0 (:131): the tier level of the skill, else of the skill it is a sub skill of.</summary>
    public ushort BonusLevel(uint id)
    {
        ushort lv = TierLevel(id);
        if (lv != 0) return lv;
        if (Job?.FindSubSkill(id) is not { } parent) return 0;
        return TierLevel(parent.SkillId);
    }

    /// <summary>
    /// JobSystemCli::vfunc_1 @0x140a6d910 (:58): the skill set's level, the lapenshard level (feature 0xd3), else JobSystem::vfunc_1
    /// (:193): a book skill at min(max level, learnt level + bonus), a skill outside the book that is not a book skill kind at level 1
    /// (GMS2, JobSystem::vfunc_1 @gms 0x1403b76d0: only the kinds type 3, so not the emotions).
    /// </summary>
    public SkillLevelData LevelData(uint id)
    {
        ushort set = SkillSetLevel(id);
        if (set != 0) return t.Skills.GetSkillLevelData(id, set);
        if (IsFeatureEnabled(0xd3) && LapenshardLevel(id) is var lp && lp != 0) return t.Skills.GetSkillLevelData(id, lp);
        ushort bonus = BonusLevel(id);
        if (FindSkill(id) is { } s)
        {
            var d = t.GetSkillData(s.Id);
            if (d == null) return null;
            int level = s.Learned ? s.Level : 0;
            return d.GetLevelData(Math.Min((int)d.MaxLevelRaw, level + bonus));
        }
        var other = t.GetSkillData(id);
        return other != null && (other.IsGms2Row ? other.Gms2Type == 3 : !IsBookSkillKind(other)) ? other.GetLevelData(1) : null;
    }

    /// <summary>MyPC::GetSkillLevel @0x141528b80 (mypc.cpp:2727): the level of <see cref="LevelData"/>, 1 without one.</summary>
    public ushort SkillLevel(uint id) => LevelData(id)?.Level ?? 1;

    /// <summary>
    /// JobSystem::GetLevelSkillPoint @0x140639260 (:301): rank 1 points are min(level, SkillPointLimitLevel1) - 9 from level 10;
    /// rank 2 points min(level, SkillPointLimitLevel2) - 59 from level 60.
    /// </summary>
    public static int GetLevelSkillPoint(int level, int rank, int limit1, int limit2)
    {
        if (level < 10) return 0;
        if (rank == 1) return Math.Min(level, limit1) - 9;
        if (rank == 2) return level < 60 ? 0 : Math.Min(level, limit2) - 59;
        return 0;
    }
}

/// <summary>
/// The skill point state of CSceneStateGame::OnSkillPoint @0x14172f210 (scenestategame.cpp:4241): DAT_143ab32e8, the points by
/// source then rank; DAT_143ab32f8, their sum by rank; and the last i32, which MyPC keeps at m_n179c and the skill window adds
/// to every rank's total (GetRemainingSkillPoints, mypc.cpp:3965; read by "GetCharacterLevel", uiskillbookautodistributedialog.cpp:401).
/// </summary>
public sealed class SkillPoints
{
    public readonly Dictionary<int, Dictionary<int, int>> BySource = new();
    public readonly Dictionary<int, int> ByRank = new();
    public int Extra;

    /// <summary>Clears cached skill points across all sources and ranks (full session reset on return to login).</summary>
    public void Clear()
    {
        BySource.Clear();
        ByRank.Clear();
        Extra = 0;
    }

    public void Apply(SkillPointPacket p)
    {
        BySource.Clear();
        ByRank.Clear();
        foreach (var (source, entries) in p.Sources)
        {
            if (!BySource.TryGetValue(source, out var g)) BySource[source] = g = new Dictionary<int, int>();
            foreach (var (rank, value) in entries)
            {
                g[rank] = value;
                ByRank[rank] = ByRank.GetValueOrDefault(rank) + value;
            }
        }
        Extra = p.Extra;
    }

    /// <summary>DAT_143ab32f8[rank].</summary>
    public int RankTotal(int rank) => ByRank.GetValueOrDefault(rank);
    /// <summary>MyPC::GetRemainingSkillPoints @0x14152e970 (mypc.cpp:3965): the rank's points (level, sources, bonus) less the
    /// book's used points, not below 0.</summary>
    public int Remaining(int rank, int level, int used, int limit1, int limit2) =>
        Math.Max(0, RankTotal(rank) + JobSystem.GetLevelSkillPoint(level, rank, limit1, limit2) + Extra - used);
    /// <summary>DAT_143ab32e8[source][rank].</summary>
    public int Source(int source, int rank) => BySource.TryGetValue(source, out var g) ? g.GetValueOrDefault(rank) : 0;
}
