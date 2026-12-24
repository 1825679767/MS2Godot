using System;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/side_popup_video.tscn): the side popup's movie plays its video. The dungeon of the Crimson Balrog
/// sends a Trigger 0x13 popup of kind 1 whose name is the video ("Common/WorldInvasionScene1.usm"): SidePopupMovie.popupTalk
/// (uisidepopuptalk) plays it in m_contents.m_videoPlayer, over the popup's frame, and the stream's NetStream.Play.Stop hides
/// the popup again (onMovieStatus -> onTimeout) so the minimap and the quest guide, hidden for the popup of kind 1
/// (uisidepopuptalk_1.cpp, SetMinimapAndQuestGuideVisible @0x140e886f0), come back. On the offline HUD it shows that popup and
/// checks that the video is read and playing at the movie's volume, that it is drawn at the video's own place in the popup's display list, at the frame's size, that the minimap is hidden
/// meanwhile, and that the stop of the stream ends the video, hides the popup and shows the minimap again. Needs MS2_DATA
/// (or local.cfg). Quits with 0 when all hold, else 1.
/// </summary>
public partial class SidePopupVideoCheck : Node
{
    public override void _Ready()
    {
        FieldContents.ShowInputGuide = false;
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new SidePopupVideoDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene change to the HUD.</summary>
public partial class SidePopupVideoDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const string Movie = "Common/WorldInvasionScene1.usm";
    HudScene hud;
    MovieVideo video;
    int wait, failures;
    readonly ulong startMs = Time.GetTicksMsec();
    enum Phase { Hud, Loading, Playing, Restarted, Ending, Reshown, Ended, Stopped }
    Phase phase;
    ulong shownMs;
    double playedTo;

    static object Get(object o, string name) => o?.GetType().GetField(name, Private)?.GetValue(o);
    void Fail(string what) { failures++; GD.Print("side popup video: FAIL " + what); }
    bool MinimapShown() => Get(hud, "minimap") is MovieDialog { Host.Entity: { } e } m && Ms2.Avm2.Rt.ToBoolean(m.Host.Get(e, "visible"));

    bool Settled() => Field.LoadComplete && GetTree().GetFirstNodeInGroup(FieldContents.Group) is FieldContents { Portals: not null };

    void ShowMovie()
    {
        // the Trigger 0x13 popup of kind 1 the dungeon sends: no duration, the video's name
        (Get(hud, "sidePopup") as SidePopupTalkController).ShowPopup(new SidePopupTalkParam(1, Movie, "", 0, "", "", ""));
        shownMs = Time.GetTicksMsec();
        wait = 0;
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 240_000) { Fail($"timed out in {phase}"); Finish(); return; }
        if (phase == Phase.Hud)
        {
            if (GetTree().CurrentScene is not HudScene h || !Settled()) return;
            if (++wait < 30) return;
            hud = h; wait = 0;
            if (Get(hud, "sidePopup") is not SidePopupTalkController) { Fail("the HUD has no side popup"); Finish(); return; }
            if (!MinimapShown()) Fail("the minimap is not shown before the popup");
            ShowMovie();
            phase = Phase.Loading;
            return;
        }
        if (hud == null || !IsInstanceValid(hud)) { Fail("the HUD was freed"); Finish(); return; }
        if (phase == Phase.Loading)
        {
            video = (Get(hud, "sidePopupMovie") as MovieDialog)?.GetChildren().OfType<MovieVideo>().FirstOrDefault();
            if (video == null) { if (++wait > 600) { Fail("the side popup's movie has no video player"); Finish(); } return; }
            if (video.Player.MovieName != Movie || !video.Player.HasFrame) { if (++wait > 1200) { Fail($"the video shows no picture (playing '{video.Player.MovieName}')"); Finish(); } return; }
            wait = 0;
            // the gap the black backdrop of the popup's frame shows: from the popup's start to the movie's first picture
            GD.Print($"side popup video: first frame {Time.GetTicksMsec() - shownMs} ms after the popup");
            if (!video.Visible) Fail("the video is not drawn over the popup's frame");
            if (!video.DrawnInPlace) Fail("the video is not drawn at its own place in the popup's display list");
            // the movie sets the video to its 570x354 frame
            var drawn = video.WindowBox.Size / UiScale.For(GetViewport().GetVisibleRect().Size);
            if (Mathf.Abs(drawn.X - 570f) > 2f || Mathf.Abs(drawn.Y - 354f) > 2f) Fail($"the video is drawn {drawn} stage units, not the popup frame's 570x354");
            if (video.Player.SoundVolume <= 0f) Fail("the video's volume is 0 (the movie volume was not followed)");
            if (MinimapShown()) Fail("the minimap is shown while the video popup is");
            GD.Print($"side popup video: playing {video.Player.MovieName} size {video.Player.Size} volume {video.Player.SoundVolume}");
            phase = Phase.Playing;
            return;
        }
        if (phase == Phase.Playing)
        {
            // the same movie sent again while it plays: popupTalk stops the player and plays the movie again, from its start
            if (video.Player.Time < 1.0) return;
            playedTo = video.Player.Time;
            ShowMovie();
            phase = Phase.Restarted;
            return;
        }
        if (phase == Phase.Restarted)
        {
            if (video.Player.HasFrame && video.Player.Time < playedTo * 0.5) { GD.Print($"side popup video: played again from the start (was at {playedTo:F1} s)"); wait = 0; phase = Phase.Ending; return; }
            if (++wait > 900) { Fail($"the movie shown again did not restart (at {video.Player.Time:F1} s, was at {playedTo:F1} s)"); Finish(); }
            return;
        }
        if (phase == Phase.Ending)
        {
            // the end of the video itself (no call into the player): the stream raises NetStream.Play.Stop and the popup hides
            if (video.Player.Playing) return;
            // the same movie sent again as the first one ended: the popup is hiding (onHide), the new one has to play and end
            ShowMovie();
            phase = Phase.Reshown;
            return;
        }
        if (phase == Phase.Reshown)
        {
            if (video.Player.HasFrame && video.Player.Playing) { wait = 0; phase = Phase.Ended; return; }
            if (++wait > 900) { Fail("the movie shown again as the first ended did not play"); Finish(); }
            return;
        }
        if (phase == Phase.Ended)
        {
            if (video.Player.Playing) { wait = 0; return; }
            // the popup hides over a few frames (onHide, onHideComplete): the minimap is back
            if (MinimapShown())
            {
                // the popup's movie stays loaded until the field is left: with nothing playing the host's per-frame follow
                // allocates nothing
                video.Sync();
                long before = GC.GetAllocatedBytesForCurrentThread();
                var clock = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < 600; i++) video.Sync();
                clock.Stop();
                long perCall = (GC.GetAllocatedBytesForCurrentThread() - before) / 600;
                GD.Print($"side popup video: idle follow allocates {perCall} B and takes {clock.Elapsed.TotalMilliseconds * 1000 / 600:F1} us per frame");
                if (perCall > 0) Fail($"the idle video host allocates {perCall} B per frame");
                phase = Phase.Stopped;
                return;
            }
            if (++wait > 120) { Fail("the video ended but the popup did not hide: the minimap is not back"); Finish(); }
            return;
        }
        Finish();
    }

    void Finish()
    {
        SetProcess(false);
        GD.Print($"side popup video: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }
}
