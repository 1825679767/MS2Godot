namespace Ms2.Ui.Hud;

/// <summary>
/// UIIGuideMovieDialog (dialog 0x4ea7, movie uiguidemoviedialog, GetTypeName "GuideMovieDialog"; unit_1412c3ac0_uiiguide-moviedialog.cpp), a
/// modal dialog that plays one video, the character creation guide. UIModalDialog's tween is on (:34-58). OnLoadComplete
/// (@0x1412c3c80, :74-79) runs the modal dialog's load step and then invokes initData(Client::Constants charCreateGuideMoviePath)
/// on the movie entity (the constants table, +0xcd70; clientconstants.h:751, default "" at constantsblocks.cpp:1488). Esc is the dialog's own
/// close (vfunc_69 @0x1412c3c20 invokes onEscapeKey on the movie), and the key walk (vfunc_13 @0x1412c3d60) takes the
/// key 0x1c (Enter) after UIDialog's own keys. The video itself is the movie's scaleform.ms2.video.VideoPlayer, drawn by the host
/// (MovieVideo).
/// The opener is the character creation dialog: UICharacterCreateDialog::OnShow asks OpenDialog(0x4ea7) once, when the character list
/// has no characters and m_bGuideOpened is 0 (uicameraeditdialog.cpp:1286-1291), and its guide button asks it again (OnClickGuide, :1413).
/// </summary>
public sealed class GuideMovieDialogController : ModalDialogController
{
    public const int UiId = 0x4ea7;
    public override int TypeId => UiId;

    public override string Movie => "uiguidemoviedialog";
    protected override bool TweenEnabled => true;   // UIIGuideMovieDialog ctor: SetTweenEnabled(1) (unit_1412c3ac0_uiiguide-moviedialog.cpp:36)
    protected override string EntityMethod => "initData";
    public override string TypeName => "GuideMovieDialog";

    /// <summary>m_58 = 0 (the constructor, :31-35): the entity starts hidden. initData then sets the movie's visible, whose show event pops
    /// the dialog up and starts the video (a shown entity would have popped up before the path was known and lost it).</summary>
    public override bool VisibleOnLoad => false;

    /// <summary>UIDialog's load step shows nothing here: the movie shows itself in initData.</summary>
    protected override bool ShownByDialogLoad => false;

    /// <summary>m_80 = 0 (:34): the dialog saves and loads no transform (uidialog.cpp:263, :281).</summary>
    public override void SaveTransform() { }
    public override void LoadTransform() { }

    /// <summary>Client::Constants charCreateGuideMoviePath (+0xcd70); "" when the tables do not set it.</summary>
    public Func<string> MoviePath = () => "";

    /// <summary>The path last sent to the movie's initData (for tests).</summary>
    public string Path { get; private set; }

    public override void OnLoadComplete()
    {
        base.OnLoadComplete();            // UIModalDialog::OnLoadComplete
        Path = MoviePath() ?? "";
        Host.Invoke(Host.Entity, "initData", Path);   // m_30->Invoke("initData", strMovie)
    }

    /// <summary>vfunc_69 (@0x1412c3c20): onEscapeKey on the movie; the movie closes itself by its OnCloseDialog callback.</summary>
    public override void EscapeClose() => Host.Invoke(Host.Entity, "onEscapeKey");

    /// <summary>vfunc_13 (@0x1412c3d60): UIDialog's keys (Esc), then key 0x1c (Enter) is taken without an action, so the key
    /// does not reach the scene under the video.</summary>
    public bool TakesKey(int key) => key == 0x1c;
}
