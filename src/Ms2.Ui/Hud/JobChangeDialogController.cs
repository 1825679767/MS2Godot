using Ms2.Avm2;
using Ms2.Ui.Skills;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIJobChangeDialog (uijobchangedialog.cpp, UI id 0x4e7c, type name "JobChangeDialog", movie uijobchangedialog): the job
/// preview a job instructor's talk shows beside the talk window, with the job's names, texts, illust, stats, preview video,
/// difficulty and its eight preview skills.
/// <list type="bullet">
/// <item>Open: the talk's OpenDialog script "JobChangeDialog" with the job code as its argument (FUN_141b1eb90,
/// uitalkcinematic.cpp:1121-1131): a code the job table has no row for opens nothing; else FUN_1419dc510 sets the job and
/// the dialog opens (OpenOrQueueDialog).</item>
/// <item>Close: the talk's button set 11, CChangeJobComponent (cinematiccomponent.cpp:956-1008, <see cref="TalkCinematicController"/>),
/// closes it when the talk ends, when its page goes and after the confirm box's yes (Job mode 2).</item>
/// </list>
/// The ctor (@0x1419db000) sets m_2c 0xc (the scene layer) and the open tween, and loads its tables (<see cref="JobPreviewTable"/>).
/// vfunc_28 is UIDialog's alone: the movie calls back nothing of its own.
/// </summary>
public sealed class JobChangeDialogController : UiController
{
    public const int UiId = 0x4e7c;
    /// <summary>The talk's open-dialog name (CompareNoCase, uitalkcinematic.cpp:1123).</summary>
    public const string TypeNameOf = "JobChangeDialog";

    /// <summary>FUN_141b1eb90's check (uitalkcinematic.cpp:1125-1127): the job is atoi of the argument, and a job the job table has
    /// no row for opens nothing.</summary>
    public static bool TryOpen(JobTable jobs, string argument, out int job)
    {
        job = Ms2.Formats.World.ReservedWords.Atoi(argument ?? "");
        return jobs?.GetJobData(job) != null;
    }

    public override string Movie => "uijobchangedialog";
    protected override bool TweenEnabled => true;   // UIJobChangeDialog ctor: SetTweenEnabled(1) (uijobchangedialog.cpp:114)
    public override string TypeName => TypeNameOf;     // GetTypeName (@0x1419db1b0)
    public override int LoadLayer => CommonDepth.Scene;         // m_2c = 0xc in the ctor
    protected override string EntityMethod => "alignment";

    /// <summary>LoadTables (@0x1419db600).</summary>
    public JobPreviewTable Table = JobPreviewTable.Empty;
    /// <summary>SkillDataTableCli::GetSkillData: null skips the skill (FUN_1419dbe30, :280).</summary>
    public Func<uint, SkillData> SkillData = _ => null;
    /// <summary>CStringTable::FUN_141811980(4, id): the skill's name.</summary>
    public Func<uint, string> SkillName = _ => "";
    /// <summary>GetStringCommon(id) (BlockFormat's format).</summary>
    public Func<int, string> Common = _ => "";
    /// <summary>ASTooltip(local player, 0x10, 2) + FUN_1409e1b80(id, 0): the skill's tooltip at its learnt level (1 without
    /// one); null when it builds none.</summary>
    public Func<uint, AsTooltip> SkillTooltip = _ => null;
    /// <summary>FindTalkCinematic(0x4e40)->GetLowerCutGlobalY (uitalkcinematic.cpp:731): -1 without the talk window or its
    /// entity.</summary>
    public Func<int> LowerCutGlobalY = () => -1;
    /// <summary>DAT_143af62d4 / DAT_143af62d8, the client size, and GFxManager::GetMovieScale(m_28) (vfunc_43 :196).</summary>
    public int ClientWidth = 1280, ClientHeight = 720;
    public double MovieScale = 1;
    /// <summary>Reads the client size and the movie scale again at each layout, as vfunc_43 does; null keeps the three values above.</summary>
    public Func<(int Width, int Height, double MovieScale)> ClientSize;

    /// <summary>m_nJob (FUN_1419dc510 @0x1419dc510).</summary>
    public int Job { get; set; }

    /// <summary>IsHardJob (@0x1419dc530): the job's preview difficulty is 5 or more.</summary>
    public bool IsHardJob() => Table.IsHardJob(Job);

    /// <summary>OnLoadComplete @0x1419db200 (:130): UIDialog's, then the description (FUN_1419dc1e0) and the preview
    /// (FUN_1419dbe30) of the job.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        ShowDescription(Job);
        ShowPreview(Job);
    }

    /// <summary>vfunc_13 @0x1419db4a0: 0, so Esc never closes it (the talk's Esc ends the talk, which closes it).</summary>
    public override bool EscapeKey() => false;

    /// <summary>
    /// FUN_1419dc1e0 (:298-325): with the job's description, the m_jobDesc and m_jobHistory texts, setJobName(main, sub),
    /// setJob(job) and setVideo(true, job). Nothing without the entity or the row.
    /// </summary>
    public void ShowDescription(int job)
    {
        if (Host?.Entity == null) return;
        if (Table.Description(job) is not { } d) return;
        Host.SetChildText("m_jobDesc", d.Specific);
        Host.SetChildText("m_jobHistory", d.History);
        Host.Invoke("setJobName", new object[] { d.Main, d.Sub });
        Host.Invoke("setJob", (uint)job);
        Host.Invoke("setVideo", true, (uint)job);
    }

    /// <summary>
    /// FUN_1419dbe30 (:266-296): with the job's preview, nothing when its skill and level counts differ; each skill the skill
    /// table has goes to setSkill(index, {skillName, skillLevel = BlockFormat(0x582 s_word_acquire_level, level), imgPath}),
    /// a missing one is skipped with its index; then setDifficulty(difficulty).
    /// </summary>
    public void ShowPreview(int job)
    {
        if (Host?.Entity == null) return;
        if (Table.Preview(job) is not { } p) return;
        if (p.Skills.Count != p.Levels.Count) return;
        for (int i = 0; i < p.Skills.Count; i++)
        {
            uint skill = p.Skills[i];
            if (SkillData(skill) is not { } data) continue;
            string level = Ms2.Quest.ClientFormat.Format(Common(0x582) ?? "", p.Levels[i]);
            Host.Invoke("setSkill", (uint)i, Host.Obj(("skillName", SkillName(skill) ?? ""), ("skillLevel", level), ("imgPath", data.Icon ?? "")));
        }
        Host.Invoke("setDifficulty", (uint)p.Difficulty);
    }

    /// <summary>
    /// vfunc_49 @0x1419db2b0 (:150-170): the index is the 8th character of the asking name (m_skill0..m_skill7, atoi of that
    /// one character); an index past the job's preview skills gives none; else the skill's tooltip with enablePuton emptied
    /// (SetEnablePuton(L"")).
    /// </summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        string arg = args is { Length: > 0 } ? Rt.ToString(args[0]) ?? "" : "";
        int index = arg.Length > 7 && arg[7] is >= '0' and <= '9' ? arg[7] - '0' : 0;
        if (Table.Preview(Job) is not { } p || index >= p.Skills.Count) return null;
        if (SkillTooltip(p.Skills[index]) is not { } tip) return null;
        tip["enablePuton"] = "";
        return tip;
    }

    /// <summary>
    /// vfunc_43 @0x1419db4b0 (:182-198): with the talk window's lower cut line (not -1), the entity aligned (vfunc_2(1, 0, n))
    /// with n = (int)((line - GetHeightCeil) * 0.5); else setStageSize(client w, h, movie scale).
    /// </summary>
    public override void Layout(double stageW, double stageH)
    {
        if (Host?.Entity == null) return;
        int line = LowerCutGlobalY();
        if (line != -1)
        {
            int height = (int)Math.Ceiling(Rt.ToNumber(Host.Get(Host.Entity, "height")));
            Host.Align(Host.Entity, 1, 0, (int)((line - height) * 0.5));
            return;
        }
        if (ClientSize != null) (ClientWidth, ClientHeight, MovieScale) = ClientSize();
        Host.Invoke("setStageSize", ClientWidth, ClientHeight, MovieScale);
    }
}
