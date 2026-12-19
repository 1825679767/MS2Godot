using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIWatchAGameDialog (client/ms2/uiwatchagamedialog.cpp, UI id 0x4f91, type name "WatchAGameDialog", movie
/// uiwatchagamedialog): the spectator box of the hide and seek game, opened and closed by HideAndSeek mode 7
/// (CSceneStateGame::OnHideAndSeek, scenestategame.cpp:5318-5340). A fold button and four action buttons: the next camera
/// and the camera reset over the field's camera trigger objects, and the light stick and clap emotions. Not closable
/// (SetFlag(1, 1), <see cref="NotClosable"/>); the dialog object outlives its movie, so the value, character and fold flag set before the open stay.
/// </summary>
public sealed class WatchAGameDialogController : UiController
{
    public override string Movie => "uiwatchagamedialog";
    public override string TypeName => Name;
    /// <summary>The ctor's SetFlag(1, 1) (uiwatchagamedialog.cpp:58): the Esc key and CloseAllDialogs pass it by (UIDialog::vfunc_13,
    /// uidialog.cpp:848; CUIService::IsDialogClosable, uiservice.cpp:1009).</summary>
    public override bool NotClosable => true;
    public const string Name = "WatchAGameDialog";
    public const int UiId = 0x4f91;
    public const int ActionCount = 4;
    /// <summary>OnActionButtonClick's emotion skills: the light stick (button 3) and the clap (button 4).</summary>
    public const int LightStickEmotion = 90210002, ClapEmotion = 90210001;
    /// <summary>OnLoadComplete's buttons: the icon and the common string key of each.</summary>
    public static readonly (string Icon, string Key)[] Actions =
    {
        ("./Data/Resource/Image/skill/icon/ChangeCamera.png", "s_watchagame_change_camera"),
        ("./Data/Resource/Image/skill/icon/MoveStage.png", "s_watchagame_reset_camera"),
        ("./Data/Resource/Image/skill/icon/Lightstick.png", "s_music_concert_emotion_shake"),
        ("./Data/Resource/Image/skill/icon/Clap.png", "s_music_concert_emotion_clap"),
    };

    protected override string EntityMethod => "foldDialog";
    /// <summary>The ctor sets no tween (m_c4 stays 0): the close unloads at once.</summary>
    protected override bool TweenEnabled => false;

    /// <summary>CTriggerService::FindObjectsByModel(0x65338ec3): the field's camera trigger objects in id order (the
    /// service's CRBMap).</summary>
    public Func<IReadOnlyList<int>> CameraObjects = () => Array.Empty<int>();
    /// <summary>CTriggerService::QueueCameraStep(id, start).</summary>
    public Action<int, bool> QueueCameraStep = (_, _) => { };
    /// <summary>PlayEmotion's PC side (PCBase::FUN_14166ed70) after its checks.</summary>
    public Action<int> Emotion = _ => { };
    /// <summary>The own PC for PlayEmotion's checks: null without one.</summary>
    public Func<EmotionState> OwnPc = () => null;

    /// <summary>What PlayEmotion reads of the own PC.</summary>
    public sealed class EmotionState
    {
        /// <summary>PCBase::FUN_141675ed0 == 1: the floor under the PC is water.</summary>
        public bool OnWater;
        /// <summary>GetCurStateId.</summary>
        public int StateId;
        /// <summary>The PC's hide and seek record (PC::GetHideAndSeekInfo) has its m_19 flag (FUN_14050a4d0).</summary>
        public bool HideAndSeekFlag;
    }

    /// <summary>m_bFolded.</summary>
    public bool Folded { get; private set; }
    /// <summary>m_nValue (SetValue): kept, never read.</summary>
    public int Value { get; private set; }
    /// <summary>m_nCharId (SetCharId).</summary>
    public int CharId { get; private set; }
    /// <summary>m_bFlag (FUN_140fc0b60): foldDialog's second argument.</summary>
    public bool Flag { get; private set; }
    /// <summary>m_nCamera: the index into the camera list, -1 for none.</summary>
    public int Camera { get; private set; } = -1;
    /// <summary>m_cameras, filled at each load.</summary>
    public IReadOnlyList<int> Cameras => cameras;
    List<int> cameras = new();

    /// <summary>vfunc_67 (the close): everything back to its start.</summary>
    protected internal override void OnUnload()
    {
        Folded = false;
        Value = 0;
        CharId = 0;
        Flag = false;
        Camera = -1;
    }

    public void SetValue(int value) => Value = value;
    public void SetCharId(int charId) => CharId = charId;

    /// <summary>FUN_140fc0b60: m_bFlag, then with the movie foldDialog(folded, flag).</summary>
    public void SetFlag(bool flag)
    {
        Flag = flag;
        if (Host?.Entity == null) return;
        Host.Invoke(Host.Entity, "foldDialog", Folded, Flag);
    }

    /// <summary>OnLoadComplete @0x140fc0bf0: not folded; the drag bar (UIDialog's); each m_actionButton{n}'s m_button gets
    /// the click handler of its index; m_foldButton's; the four buttons' icons and names; the camera objects; then
    /// FUN_140fc0b60(m_bFlag).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        BindDragBar();   // BindDragBar("m_dragBar")
        Folded = false;
        for (int i = 0; i < ActionCount; i++)
        {
            if (Host.Child("m_actionButton" + (i + 1)) is not { } clip) continue;
            if (Host.Child("m_button", clip) is not { } button) continue;
            int index = i;
            Click(button, () => OnActionButtonClick(index));
        }
        if (Host.Child("m_foldButton") is { } fold) Click(fold, OnFoldClick);
        else Host.RT.NoteMissing("watch a game dialog: m_foldButton");
        for (int i = 0; i < ActionCount; i++)
            SetActionButton(i, Actions[i].Icon, Host.Model?.Tables?.Common(Actions[i].Key) ?? "");
        cameras = new List<int>(CameraObjects());
        SetFlag(Flag);
    }

    void Click(object button, Action a)
    {
        Func<object[], object> f = _ => { a(); return null; };
        Host.Invoke(button, "addEventListener", "buttonClick", f, false, 0, false);   // ASButton::AddClickHandler
    }

    /// <summary>vfunc_43: UIDialog's, then align (5, 0, 0x19).</summary>
    public override void Layout(double stageW, double stageH)
    {
        base.Layout(stageW, stageH);
        if (Host?.Entity != null) Host.Align(Host.Entity, 5, 0, 0x19);
    }

    /// <summary>OnActionButtonClick @0x140fc1380: 0 the next camera, 1 the camera reset, 2 the light stick, 3 the clap.</summary>
    public void OnActionButtonClick(int index)
    {
        if (Host?.Entity == null || index is < 0 or >= ActionCount) return;
        switch (index)
        {
            case 0: NextCamera(); break;
            case 1: ResetCamera(); break;
            case 2: PlayEmotion(LightStickEmotion); break;
            case 3: PlayEmotion(ClapEmotion); break;
        }
    }

    /// <summary>FUN_140fc1440: the fold flips, then foldDialog(folded, flag).</summary>
    public void OnFoldClick()
    {
        if (Host?.Entity == null) return;
        Folded = !Folded;
        Host.Invoke(Host.Entity, "foldDialog", Folded, Flag);
    }

    /// <summary>SetActionButton @0x140fc1560: setImage(index + 1, icon) and the clip's m_actionName text.</summary>
    void SetActionButton(int index, string icon, string tooltip)
    {
        if (Host?.Entity == null || index is < 0 or >= ActionCount) return;
        if (Host.Child("m_actionButton" + (index + 1)) is not { } clip) return;
        Host.Invoke(Host.Entity, "setImage", index + 1, icon);
        if (Host.Child("m_actionName", clip) is { } name) Host.Set(name, "text", tooltip);
    }

    /// <summary>NextCamera @0x140fc1710: the next camera object (wrapping to the first), its step started.</summary>
    public void NextCamera()
    {
        if (cameras.Count == 0) return;
        Camera++;
        if (Camera >= cameras.Count) Camera = 0;
        QueueCameraStep(cameras[Camera], true);
    }

    /// <summary>ResetCamera @0x140fc17d0: the current camera object's step stopped.</summary>
    public void ResetCamera()
    {
        if (Camera < 0 || Camera >= cameras.Count) return;
        QueueCameraStep(cameras[Camera], false);
    }

    /// <summary>PlayEmotion @0x140fc1850: the own PC off water, in state 1, 0xb or 0xf, with its hide and seek record's
    /// m_19 flag, plays the emotion.</summary>
    public void PlayEmotion(int emotion)
    {
        if (OwnPc() is not { } pc || pc.OnWater) return;
        if (pc.StateId is not (1 or 0xb or 0xf)) return;
        if (!pc.HideAndSeekFlag) return;
        Emotion(emotion);
    }
}
