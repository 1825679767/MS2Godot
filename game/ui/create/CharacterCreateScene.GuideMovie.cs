using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Formats.World;

namespace Ms2Godot.Ui.Create;

/// <summary>
/// UIIGuideMovieDialog (0x4ea7, movie uiguidemoviedialog): the character creation guide video. UICharacterCreateDialog opens it
/// once when the account has no characters (OnShow, uicameraeditdialog.cpp:1286-1291) and its guide button opens it again
/// (OnClickGuide, :1413).
/// </summary>
public partial class CharacterCreateScene
{
    GuideMovieDialogController guideMovie;
    MovieDialog guideMovieDialog;
    CanvasLayer guideMovieLayer;

    public bool GuideMovieOpen => guideMovie != null && !guideMovie.IsClosed;
    /// <summary>True when the guide movie dialog is open and its view is live, loaded, and visible in the scene tree.</summary>
    public bool GuideMovieShown => GuideMovieOpen && MovieDialog.IsViewShown(guideMovieDialog);

    /// <summary>The movie's initData argument: Client::Constants charCreateGuideMoviePath.</summary>
    string GuideMoviePath()
    {
        try { return Ms2Godot.World.FieldContents.Constants(uiPacks ?? packs).String("charCreateGuideMoviePath", ""); }
        catch { return ""; }
    }

    /// <summary>Scripted runs: whether the creation guide movie (0x4ea7) is up.</summary>
    public static bool GuideMovieOpenScripted => current != null && current.GuideMovieOpen;

    /// <summary>Scripted runs: the look page's guide button (onclickguide), which opens the movie; whether it is up after.</summary>
    public static bool ClickGuideScripted()
    {
        if (current?.create is not { } c) return false;
        c.OnCallback("onclickguide", System.Array.Empty<object>());
        return current.GuideMovieOpen;
    }

    /// <summary>Scripted runs: Esc on the open movie (vfunc_69 -> onEscapeKey); whether it handled the key.</summary>
    public static bool EscapeGuideScripted() => current is { GuideMovieOpen: true } s && s.guideMovie.EscapeKey();

    void OpenGuideMovie()
    {
        if (GuideMovieOpen) return;
        if (guideMovieDialog != null) { guideMovieDialog.Host.Unload(); guideMovieDialog.QueueFree(); guideMovieDialog = null; }
        var c = guideMovie = new GuideMovieDialogController { MoviePath = GuideMoviePath };
        var m = guideMovieDialog = new MovieDialog(assets, c, StreamerView.Model(new UiModel(GameTables.Shared(assets.Packs, assets.Language))), Screen().Window);
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (guideMovieDialog == m) guideMovieDialog = null;
        };
        // UIIGuideMovieDialog is a UIModalDialog (unit_1412c3ac0_uiiguide-moviedialog.cpp:31, CommonDepth.Dialog = 25)
        // opened during UICharacterCreateDialog::OnShow (uicameraeditdialog.cpp:1290) before BuildCreate adds createDialog to
        // layer: host it on a modal CanvasLayer above layer (and below MessageBoxLayer's 12) so auto-open sits above Customize.
        if (guideMovieLayer == null)
        {
            guideMovieLayer = new CanvasLayer { Name = "GuideMovieLayer", Layer = layer.Layer + 1 };
            AddChild(guideMovieLayer);
        }
        guideMovieLayer.AddChild(m);
        m.AddChild(new MovieVideo(m, uiPacks ?? packs, () => FindVideoPlayer(m)));
    }

    /// <summary>The movie's VideoPlayer (m_moviePlayer, made by initData when the path is not empty).</summary>
    static object FindVideoPlayer(MovieDialog m)
    {
        var h = m.Host;
        return h.Entity == null ? null : h.Get(h.Entity, "m_moviePlayer");
    }
}
