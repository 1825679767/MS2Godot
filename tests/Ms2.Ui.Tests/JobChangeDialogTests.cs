using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The job change preview (uijobchangedialog, UIJobChangeDialog 0x4e7c) run by its own ActionScript, and the talk's button set
/// 11 (CChangeJobComponent) that confirms the job change and closes the preview. NonParallelizable: the confirm box text is read
/// through the process-wide <see cref="MessageBoxData.CommonByKey"/>.
/// </summary>
[DataFixture]
[NonParallelizable]
public class JobChangeDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    Func<string, string> savedCommon;

    [SetUp]
    public void KeysAsText()
    {
        savedCommon = MessageBoxData.CommonByKey;
        MessageBoxData.CommonByKey = k => k;
    }

    [TearDown]
    public void RestoreText() => MessageBoxData.CommonByKey = savedCommon;

    static GameTables Tables()
    {
        if (packs == null)
        {
            packs = TestData.Packs(DataSets.Dir());
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
        }
        return tables;
    }

    // ---- the talk's button set 11 ----

    sealed class Talk
    {
        public TalkCinematicController C;
        public Runtime Rt;
        public MessageBoxData Box;
        public bool Busy, Hard;
        public int Sent, Ended, Closed, Nexts, LoadCompletes;
        public bool LoadedAtEvent;
        public readonly List<MessageBoxData> Taken = new();
    }

    static Talk LoadTalk()
    {
        Tables();
        var t = new Talk();
        var c = t.C = new TalkCinematicController
        {
            Talking = true, TalkNpcId = 11000001, ButtonSet = 11,
            Content = new() { Script = "Are you ready to take up a new path?" },
            NpcName = _ => "Instructor", NpcIllust = _ => "", FileExists = _ => false,
            ClientWidth = 1280, ClientHeight = 720, MovieScale = 1,
            ShowBox = d => t.Box = d,
            BoxFree = () => !t.Busy,
            NextBox = () => t.Nexts++,
            CloseBox = b => t.Taken.Add(b),
            JobChangeHard = () => t.Hard,
        };
        c.SendJobChange += () => t.Sent++;
        c.SendEnd += () => t.Ended++;
        c.CloseJobChangeDialog += () => t.Closed++;
        c.LoadComplete += () => { t.LoadCompletes++; t.LoadedAtEvent = c.IsLoaded; };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        t.Rt = rt;
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, new UiModel(tables));
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 60 && !c.IsLoaded; i++) p.Tick();
        return t;
    }

    /// <summary>The talk window's OnLoadComplete (uitalkcinematic.cpp:276-279) sets m_nLoaded, shows the page and then calls
    /// OpenPendingDialogs: the controller's event fires once, with the window loaded.</summary>
    [Test]
    [GameData]
    public void TheTalkWindowsLoadCompleteFiresOnceAfterItIsLoaded()
    {
        var t = LoadTalk();
        Assert.That(t.C.IsLoaded, Is.True);
        Assert.That(t.LoadCompletes, Is.EqualTo(1));
        Assert.That(t.LoadedAtEvent, Is.True, "m_nLoaded is set before OpenPendingDialogs");
    }

    [Test]
    [GameData]
    public void TheJobChangeButtonAsksAndItsYesSendsTheJobChange()
    {
        var t = LoadTalk();
        t.C.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(t.Box, Is.Not.Null, "CChangeJobComponent::vfunc_2: the confirm box");
        Assert.That((t.Box.Msg, t.Box.Type), Is.EqualTo(("s_cinematic_job_change", 1)), "0x7cb for a job that is not hard");
        Assert.That((t.Sent, t.Ended, t.Closed), Is.EqualTo((0, 0, 0)), "nothing before the answer");
        Assert.That(t.Box.InvokeCallback(0, t.Box), Is.False);
        Assert.That((t.Nexts, t.Sent, t.Ended), Is.EqualTo((1, 1, 1)), "OnMessage: the box first, Job mode 2, SendNpcTalkMode0");
        Assert.That(t.Closed, Is.GreaterThanOrEqualTo(1), "CloseDialog(0x4e7c)");
        Assert.That(t.Rt.Errors, Is.Empty);
    }

    /// <summary>OnMessage (cinematiccomponent.cpp:984-1002) in its order: the box first, Job mode 2, SendNpcTalkMode0, then
    /// CloseDialog(0x4e7c); a second yes on the same box (a double click) finds the component gone and sends nothing.</summary>
    [Test]
    [GameData]
    public void TheYesSendsOnceInTheClientsOrder()
    {
        var t = LoadTalk();
        var order = new List<string>();
        t.C.NextBox = () => order.Add("box");
        t.C.SendJobChange += () => order.Add("job");
        t.C.SendEnd += () => order.Add("end");
        t.C.CloseJobChangeDialog += () => order.Add("close");
        t.C.Key(TalkCinematicController.TalkKey.Next);
        var box = t.Box;
        box.InvokeCallback(0, box);
        Assert.That(order.Take(4), Is.EqualTo(new[] { "box", "job", "end", "close" }));
        box.InvokeCallback(0, box);
        t.C.Key(TalkCinematicController.TalkKey.Next);
        Assert.That((t.Sent, t.Ended), Is.EqualTo((1, 1)), "one Job mode 2 and one talk end");
    }

    [Test]
    [GameData]
    public void AHardJobAsksTheDifficultyBoxAndNoSendsNothing()
    {
        var t = LoadTalk();
        t.Hard = true;
        t.C.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(t.Box?.Msg, Is.EqualTo("s_job_difficulty"), "0x75 for a hard job");
        t.Box.InvokeCallback(1, t.Box);
        Assert.That((t.Nexts, t.Sent, t.Ended, t.Closed), Is.EqualTo((1, 0, 0, 0)), "no: the box closes, nothing else");
    }

    [Test]
    [GameData]
    public void NoBoxWhileAnotherIsShown()
    {
        var t = LoadTalk();
        t.Busy = true;
        t.C.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(t.Box, Is.Null, "FUN_14151f6e0: a shown box blocks the confirm");
    }

    [Test]
    [GameData]
    public void TheEndKeyEndsTheTalkAndClosesThePreview()
    {
        var t = LoadTalk();
        t.C.Key(TalkCinematicController.TalkKey.End);
        Assert.That((t.Ended, t.Sent), Is.EqualTo((1, 0)), "vfunc_2(1): SendNpcTalkMode0");
        Assert.That(t.Closed, Is.GreaterThanOrEqualTo(1), "CloseDialog(0x4e7c)");
    }

    [Test]
    [GameData]
    public void TheServersEndClosesTheConfirmBoxAndAnAnswerAfterSendsNothing()
    {
        var t = LoadTalk();
        t.C.Key(TalkCinematicController.TalkKey.Next);
        var box = t.Box;
        t.C.OnServerEnd();
        Assert.That(t.Taken, Is.EqualTo(new[] { box }), "the component's dtor");
        Assert.That(t.Closed, Is.EqualTo(1), "and CloseDialog(0x4e7c)");
        box.InvokeCallback(0, box);
        Assert.That(t.Sent, Is.EqualTo(0), "a box answered after the component left sends nothing");
    }

    /// <summary>An invitation that came over the confirm box stays when the server ends the talk; the confirm box behind it goes.</summary>
    [Test]
    [GameData]
    public void TheServersEndLeavesABoxOfAnotherWindow()
    {
        var before = MessageBoxQueue.Layer;
        var layer = new MessageBoxController();
        try
        {
            HudTests.Load(layer, HudTests.Model());
            MessageBoxQueue.Layer = layer;
            var t = LoadTalk();
            var live = new TalkCinematicController();
            t.C.ShowBox = b => live.ShowBox(t.Box = b);
            t.C.CloseBox = live.CloseBox;
            t.C.Key(TalkCinematicController.TalkKey.Next);
            Assert.That(MessageBoxQueue.Current(), Is.SameAs(t.Box).And.Not.Null);
            var other = MessageBoxQueue.Create(1, "an invitation", null, "");
            MessageBoxQueue.Show(other);
            t.C.OnServerEnd();
            Assert.That(MessageBoxQueue.Current(), Is.SameAs(other));
            Assert.That(MessageBoxQueue.Contains(t.Box), Is.False);
            Assert.That(t.Sent, Is.EqualTo(0));
        }
        finally
        {
            MessageBoxQueue.Clear(1);
            MessageBoxQueue.Layer = before;
        }
    }

    // ---- the preview dialog ----

    static (JobChangeDialogController, UiHost, Runtime) LoadDialog(int job)
    {
        var tb = Tables();
        var c = new JobChangeDialogController
        {
            Job = job, Table = tb.JobPreviews,
            SkillData = id => tb.Skills.GetSkillData(id), SkillName = tb.SkillName, Common = tb.Common,
        };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var h = new UiHost(p, c, new UiModel(tb));
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        return (c, h, rt);
    }

    static string Text(UiHost h, string name, object parent = null) => Rt.ToString(h.Get(h.Child(name, parent), "text"));

    [Test]
    [GameData]
    public void EveryPreviewJobOpensWithItsSkillsNamesAndDifficulty()
    {
        var tb = Tables();
        var jobs = tb.JobPreviews.PreviewJobs.OrderBy(j => j).ToList();
        Assert.That(jobs, Is.Not.Empty, "table/jobpreview.xml");
        var problems = new List<string>();
        foreach (int job in jobs)
        {
            var p = tb.JobPreviews.Preview(job);
            if (tb.Skills.Jobs.GetJobData(job) == null) problems.Add($"{job}: no job table row (the talk cannot open it)");
            if (p.Skills.Count != p.Levels.Count || p.Skills.Count > 8) problems.Add($"{job}: {p.Skills.Count} skills, {p.Levels.Count} levels");
            var (c, h, rt) = LoadDialog(job);
            for (int i = 0; i < 8; i++)
            {
                var slot = h.Child("m_skill" + i);
                bool shown = Rt.ToBoolean(h.Get(slot, "visible"));
                bool want = i < p.Skills.Count && tb.Skills.GetSkillData(p.Skills[i]) != null;
                if (shown != want) problems.Add($"{job}: m_skill{i} visible {shown}");
                if (!want) continue;
                if (Text(h, "skillName", slot) != tb.SkillName(p.Skills[i])) problems.Add($"{job}: m_skill{i} name");
                string level = Ms2.Quest.ClientFormat.Format(tb.Common(0x582), p.Levels[i]);
                if (Text(h, "skillLevel", slot) != level) problems.Add($"{job}: m_skill{i} level");
            }
            int frame = Rt.ToInt32(h.Get(h.Child("m_difficulty"), "currentFrame"));
            if (frame != p.Difficulty + 1) problems.Add($"{job}: difficulty frame {frame}");
            if (tb.JobPreviews.Description(job) is { } d && Text(h, "m_mainJobName") != d.Main) problems.Add($"{job}: main job name");
            Assert.That(c.IsHardJob(), Is.EqualTo(p.Difficulty >= 5));
            foreach (var e in rt.Errors) problems.Add($"{job}: {e}");
            h.Unload();
        }
        TestContext.WriteLine($"{jobs.Count} preview jobs, {jobs.Sum(j => tb.JobPreviews.Preview(j).Skills.Count)} skills");
        Assert.That(problems, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheSkillTooltipIsTheEighthCharactersSkillWithoutPutOn()
    {
        var tb = Tables();
        int job = tb.JobPreviews.PreviewJobs.First(j => tb.JobPreviews.Preview(j).Skills.Count >= 2);
        var asked = new List<uint>();
        var c = new JobChangeDialogController
        {
            Job = job, Table = tb.JobPreviews,
            SkillTooltip = id => { asked.Add(id); return new AsTooltip { ["enablePuton"] = "1" }; },
        };
        var tip = c.GetTooltip(new object[] { "m_skill1" });
        Assert.That(asked, Is.EqualTo(new[] { tb.JobPreviews.Preview(job).Skills[1] }), "atoi of the 8th character");
        Assert.That(tip["enablePuton"], Is.EqualTo(""), "SetEnablePuton(L\"\")");
        Assert.That(c.GetTooltip(new object[] { "m_skill9" }), Is.Null, "an index past the job's skills");
    }

    [Test]
    [GameData]
    public void OnlyAJobTheJobTableHasOpens()
    {
        var jobs = Tables().Skills.Jobs;
        int known = Tables().JobPreviews.PreviewJobs.First(j => jobs.GetJobData(j) != null);
        Assert.That(JobChangeDialogController.TryOpen(jobs, known.ToString(), out int job), Is.True);
        Assert.That(job, Is.EqualTo(known));
        Assert.That(JobChangeDialogController.TryOpen(jobs, "12345", out _), Is.False, "no JobData: nothing opens");
        Assert.That(JobChangeDialogController.TryOpen(jobs, "", out job), Is.False);
        Assert.That(job, Is.Zero, "atoi of nothing");
    }

    /// <summary>
    /// A second JobChangeDialog action while the dialog closes. FUN_141b1eb90 (uitalkcinematic.cpp:1121) sets the job on the
    /// dialog and queues the open, but UIDialog::vfunc_65 opens only a dialog that is closed (vfunc_55: m_68 and m_c0 2,
    /// uidialog.cpp:487), and the close tween holds m_c0 at 1 until OnEndClose (uidialog.cpp:893). So the dialog is not reopened
    /// during the tween (the host's open test, <see cref="UiController.IsClosed"/>, stays false), the closing dialog keeps the
    /// job it was given, and only after the end of the close does the open take.
    /// </summary>
    [Test]
    [GameData]
    public void ASecondJobChangeDuringTheCloseTweenDoesNotReopenButKeepsItsJob()
    {
        var tb = Tables();
        var jobs = tb.JobPreviews.PreviewJobs.Where(j => tb.Skills.Jobs.GetJobData(j) != null).Take(2).ToList();
        Assert.That(jobs, Has.Count.EqualTo(2));
        var (c, h, rt) = LoadDialog(jobs[0]);
        Assert.That(c.IsClosed, Is.False, "open after its load");
        c.Close();
        Assert.That(c.IsClosed, Is.False, "the close tween runs: m_c0 is 1, not closed (vfunc_55)");
        c.Job = jobs[1];                                                          // the second action sets the job first
        Assert.That(c.IsClosed, Is.False, "and the queued open finds the dialog still closing: no reopen");
        Assert.That(c.Job, Is.EqualTo(jobs[1]), "the closing dialog keeps the job");
        for (int i = 0; i < 600 && !c.IsClosed; i++) h.Player.Tick();
        Assert.That(c.IsClosed, Is.True, "OnEndClose ends the tween (m_c0 2): a later open takes");
        Assert.That(c.Job, Is.EqualTo(jobs[1]));
        Assert.That(rt.Errors, Is.Empty);
    }
}
