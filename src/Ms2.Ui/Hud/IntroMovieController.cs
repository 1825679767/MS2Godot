using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIIntroMovie (ms2/client/ms2/uiintromovie.cpp, 0x1419950d0-0x141996ec0; "IntroMovie", UI id 0x4e33, movie "uiintromovie"): the
/// movie's IntroMovie entity (a VideoContents with an m_videoPlayer) on the generated route. The first scene (UISceneLogo::OnLoadComplete
/// @0x141ad0510, uiscenelogo.cpp:87-89) plays "Common/MS2Intro.usm" through it (vfunc_52); the login scene and the mode select scene
/// stop it (vfunc_53, uiscenelogin.cpp:154-156, uiscenemodeselect.cpp:83-85). OnLoadInit (@0x1419952a0) loads the playlist and sets the
/// player to maintainAspectRatio 16:9 at its own size. The playlist, Esc, the end times and the stream status are
/// <see cref="IntroMovie"/>.
/// Nothing in the game creates this controller, on purpose: the original's company intro movie is not played at the start.
/// The movie raises two player calls. OnMovieStatus (vfunc_30 @0x1419956b0) is <see cref="IntroMovie.Status"/>: the stream's stop or an
/// error of the playing url goes to the next scene. onMovieCuePoint (vfunc_31 @0x141995760) is UISwfEntity's, which does nothing with it.
/// </summary>
public sealed class IntroMovieController : UiController
{
    public const int UiId = 0x4e33;
    const string EntityClass = "scaleform.ms2.video.IntroMovie";

    public override string Movie => "uiintromovie";
    public override int LoadLayer => CommonDepth.Scene;   // m_2c = 0xc (UIVideoContents, uiupperhuddialog.cpp:1051)
    protected override string EntityMethod => "";
    protected override bool IsDialog => false;      // a UISwfEntity on layer 2 (vfunc_52 AddToLayer(this, 2))
    public override AsObject FindEntity() => FindByClass(EntityClass);
    /// <summary>GetTypeName (@0x141995250).</summary>
    public override string TypeName => "IntroMovie";

    public readonly IntroMovie State;
    /// <summary>The window the error status shows (ShowGameWindow of the window service, vfunc_30 :1).</summary>
    public Action ShowGameWindow = () => { };
    /// <summary>The video player's time in seconds (ASVideoPlayer::GetTime).</summary>
    public Func<float> PlayerTime = () => 0;
    /// <summary>ASVideoPlayer::Seek.</summary>
    public Action<float> Seek = _ => { };
    /// <summary>ASVideoPlayer Stop then Play of the next playlist movie (vfunc_15).</summary>
    public Action<string> PlayNext = _ => { };

    /// <summary>The player size OnLoadInit gave the movie's m_videoPlayer, for the tests.</summary>
    public (int Width, int Height)? PlayerSize { get; private set; }
    /// <summary>The scene the client is in (CStateService::GetCurrentSceneId): Esc and the per-frame step run only in the logo scene.</summary>
    public Func<bool> InLogoScene = () => true;

    public IntroMovieController(IntroMovie state) { State = state; }

    /// <summary>OnLoadInit (@0x1419952a0): the playlist is loaded (by the state) and m_videoPlayer is set to maintainAspectRatio 16:9 at its
    /// size. OnLoadComplete (@0x1419953e0) shows the game window.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        ShowGameWindow();
        if (Host?.Entity == null || Host.Child("m_videoPlayer") is not { } player) return;
        int w = Rt.ToInt32(Host.Get(player, "width")), h = Rt.ToInt32(Host.Get(player, "height"));
        Host.Invoke(player, "setScaleMode", "maintainAspectRatio");
        Host.Invoke(player, "setAspectRatio", 16, 9);
        Host.Invoke(player, "setSize", w, h);
        PlayerSize = (w, h);
    }

    /// <summary>vfunc_13 (@0x141995450): Esc in the logo scene runs <see cref="IntroMovie.Escape"/> and takes the key.</summary>
    public override bool EscapeKey()
    {
        if (!InLogoScene()) return false;
        if (State.Escape(PlayerTime()) is { } to) Seek(to);
        return true;
    }

    /// <summary>vfunc_15 (@0x1419954b0): the per-frame playlist step in the logo scene.</summary>
    public void Tick()
    {
        if (!InLogoScene()) return;
        if (State.Tick(PlayerTime()) is { } next) PlayNext(next);
    }

    public override bool OnCallback(string name, object[] args)
    {
        if (name.Equals("OnMovieStatus", StringComparison.OrdinalIgnoreCase))
        {
            if (State.Status(Str(args, 0), Str(args, 1), Str(args, 2))) ShowGameWindow();
            return true;
        }
        // vfunc_31 is UISwfEntity's: nothing happens
        if (name.Equals("onMovieCuePoint", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    static string Str(object[] a, int i) => a != null && i < a.Length && !Rt.IsNullish(a[i]) ? Rt.ToString(a[i]) : "";
}
