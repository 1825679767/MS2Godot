using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// UIJobChangeDialog (0x4e7c, <see cref="JobChangeDialogController"/>), the job preview beside a job instructor's talk, opened by
/// the talk's open-dialog action "JobChangeDialog" with the job code (uitalkcinematic.cpp:1121-1131) and closed by the talk's
/// button set 11 (CChangeJobComponent, the talk's CloseDialog(0x4e7c)). Live only, like every talk open-dialog action.
/// </summary>
public partial class HudScene
{
    JobChangeDialogController jobChange;
    MovieDialog jobChangeMovie;
    MovieVideo jobChangeVideo;
    Action<int> jobChangeTalkClose;

    bool JobChangeOpen => jobChange != null && !jobChange.IsClosed;

    void OpenJobChangeDialog(int job)
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live == null) { GD.Print("job change: needs the live session"); return; }
        CloseJobChangeMovie();
        var tables = hudModel.Tables;
        var jobs = LocalJobs();
        var tipPlayer = SkillTooltipPlayer(jobs);
        var size = ScreenMode.PixelSize(GetWindow());
        var c = new JobChangeDialogController
        {
            Job = job,
            Table = tables.JobPreviews,
            SkillData = id => tables.Skills.GetSkillData(id),
            SkillName = id => tables.SkillName(id),
            Common = id => tables.Common(id),
            // ASTooltip(pPlayer, 0x10, 2) + FUN_1409e1b80(id, 0): the learnt level, else 1 (astooltip.cpp:4862-4871)
            SkillTooltip = id =>
            {
                tipPlayer.Level = hudModel.Player.Level;
                return Ms2.Ui.Skills.SkillTooltip.Build(tables, tipPlayer, id, jobs.FindSkill(id)?.Level ?? 1, 0x10, false);
            },
            LowerCutGlobalY = () => World.NpcTalk.Current?.LowerCutGlobalY ?? -1,
            ClientWidth = size.X,
            ClientHeight = size.Y,
            MovieScale = UiScale.MovieScale(size),
        };
        c.Unloaded += CloseJobChangeMovie;
        jobChange = c;
        if (World.NpcTalk.Current is { } talk) talk.JobChangeHard = () => JobChangeOpen && jobChange.IsHardJob();
        Action<int> onClose = id => { if (id == JobChangeDialogController.UiId) jobChange?.Close(); };
        jobChangeTalkClose = onClose;
        live.TalkUiClose += onClose;
        var m = jobChangeMovie = new MovieDialog(assets, c, hudModel, size);
        // setVideo(true, job): Common/jobPreview_<job>.usm in m_video's VideoPlayer
        jobChangeVideo = new MovieVideo(m, assets.Packs, () =>
            m.Host.Child("m_video") is Ms2.Avm2.Flash.AsContainer video ? video.getChildByName("videoPlayer") : null);
        m.AddChild(jobChangeVideo);
        GD.Print($"job change: job {job} load={m.Loaded}");
        uiRoot.AddChild(m);
    }

    void CloseJobChangeMovie()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live != null && jobChangeTalkClose != null) live.TalkUiClose -= jobChangeTalkClose;
        jobChangeTalkClose = null;
        if (World.NpcTalk.Current is { } talk) talk.JobChangeHard = () => false;
        jobChangeVideo = null;
        if (jobChangeMovie == null) return;
        var m = jobChangeMovie;
        jobChangeMovie = null;
        m.Host.Unload();
        m.QueueFree();
    }
}
