using System;

namespace Ms2.Ui;

/// <summary>
/// The shell movie's depth layers (scaleform.ms2.common.CommonDepth, DEPTH_LAYER_*). Every movie the client loads goes into
/// one of them: UISwfEntity passes its layer (m_2c, 0 unless the dialog's constructor sets it, uiswfentity.cpp:39) to
/// MovieClipLoader.loadSwf, and msLoader adds the movie to it (CommonDepth.addLayer).
/// </summary>
public static class CommonDepth
{
    public const int Default = 0, DamageEffect = 1, NameTag = 2, HpBar = 3, Emoticon = 4, DropIcon = 5, Monologue = 6,
        ChatBalloon = 7, Damage = 8, ActionGuide = 9, ScreenMask = 10, UpperHud = 11, Scene = 12, LowerBuiltinDialog = 13,
        BuiltinDialog = 14, ExpBar = 15, AdventureLevelExpBar = 16, Party = 17, UpperHpBar = 18, Timer = 19, KillCount = 20,
        AchieveEffect = 21, FieldName = 22, LobbyClearScreen = 23, SkillHolder = 24, Dialog = 25, PopupDialog = 26,
        CinematicDialog = 27, Cinematic = 28, PopupMenu = 29, MassiveEvent = 30, HeadUpDisplay = 31, CubeHolder = 32,
        Cutscene = 33, PopupModal = 34, GuideEvent = 35, SystemText = 36, Tooltip = 37, TopLayerNotify = 38,
        MouseCursor = 39, Matinee = 40, ClearScreen = 41, Max = 42;
}

/// <summary>GFxSceneService sub scene ids (GetSubSceneId) the HUD tells apart.</summary>
public static class SubSceneId
{
    public const int Field = 0x620001d, BeautyShop = 0x620001f, UiHidden = 0x6200020, MiniGame = 0x6200022, Talk = 0x6200031,
        CutScene = 0x6200041, InstanceEntry = 0x6200086;
}

/// <summary>
/// Which of the <see cref="CommonDepth"/> layers are drawn. CUIService::SetMovieLayerVisible (0x141add1b0) calls
/// GFxManager::SetMoviesLayerVisible (gfxmanager.cpp:402), which has every movie's MovieClipLoader run setVisibleLayer:
/// CommonDepth.setVisibleLayer sets the layer sprite's visible, so every movie in that layer is drawn or not. The layers
/// start visible.
/// </summary>
public sealed class MovieLayers
{
    readonly bool[] visible = new bool[CommonDepth.Max];
    bool moviesVisible = true;
    bool hudHidden, moviesHidden;
    int visibleStep;

    public MovieLayers() { Array.Fill(visible, true); }

    /// <summary>A layer's visible changed: the layer and its new value.</summary>
    public event Action<int, bool> Changed;

    /// <summary>CFeatureManager::IsFeatureEnabled; null: every feature off.</summary>
    public Func<int, bool> FeatureEnabled;

    /// <summary>GFxManager::SetMoviesVisible (@0x1422ae960, gfxmanager.cpp:370): global movie visibility (false in 0x6200020).</summary>
    public bool MoviesVisible => moviesVisible;

    /// <summary>CUIService::m_nCursor (0..3, uiservice.cpp:1798): the active CommonDepth.setVisibleStep step.</summary>
    public int VisibleStep => visibleStep;

    public bool IsVisible(int layer) => moviesVisible && !moviesHidden && (layer < 0 || layer >= visible.Length || visible[layer]);

    /// <summary>The visible a movie entering the tree takes: <see cref="IsVisible"/> without the hide-UI key's hold, which
    /// GFxManager::FUN_1422aed30 (gfxmanager.cpp:418-428) puts only on the movies loaded at the time; a movie loaded later shows.</summary>
    public bool IsVisibleOnLoad(int layer) => moviesVisible && (layer < 0 || layer >= visible.Length || visible[layer]);

    /// <summary>UISwfEntityManager m_0a: the hide-UI key's state (<see cref="SetHudHidden"/>), kept while a cinematic sub scene shows
    /// the movies again.</summary>
    public bool HudHidden => hudHidden;

    /// <summary>GFxManager::FUN_1422aed30's state: every movie's own visible off. The tooltip and cursor movies are no layer's,
    /// so they follow it themselves (<see cref="MoviesHiddenChanged"/>).</summary>
    public bool MoviesHidden => moviesHidden;

    /// <summary><see cref="MoviesHidden"/> switched. The tooltip movie (map id 5, LoadTooltipMovie gfxmanager.cpp:1133-1139) and the cursor
    /// movie (map id 6, LoadMouseCursorMovie gfxmanager.cpp:1151-1166) are in the map FUN_1422aed30 walks; the cursor's
    /// GFxMovieMouseCursor::vfunc_5 (gfxmoviemousecursor.cpp:128-135) skips the hide only for the CN font.</summary>
    public event Action<bool> MoviesHiddenChanged;

    /// <summary>
    /// UISwfEntityManager::SetEnabled (@0x1422d4a30, uiswfentitymanager.cpp:794-798): m_0a = <paramref name="on"/>, then
    /// GFxManager::FUN_1422aed30 (gfxmanager.cpp:418-428) runs GFxMovie::vfunc_5 on every movie, which sets the movie's own
    /// visible to the opposite (gfxmovie.cpp:106-109). That visible is the movie's, apart from the loader's setVisible
    /// (<see cref="SetMoviesVisible"/>) and the layers, so each hides every movie on its own. CUIService::FUN_141adbcd0(0)
    /// (uiservice.cpp:1215) shows them again at a field move's StartProgress (:1330) and at the character list (uiscenelobbyselect.cpp:210).
    /// </summary>
    public void SetHudHidden(bool on)
    {
        hudHidden = on;
        HideMovies(on);
    }

    /// <summary>The hide-UI key, action 0x49404 ("toggleHeadupDIsplay"): UISceneGamePlay::vfunc_14 (uiscenegame.cpp:1110-1112) and
    /// HandleDebugHotkeys (:1491-1493) call CUIService::FUN_141adbbb0 (uiservice.cpp:1067), whose UISwfEntityManager::FUN_1422d49f0
    /// (uiswfentitymanager.cpp:787-790) is SetEnabled(!m_0a). Its region-CN part (the build guide and cube craft guide) is not
    /// ported (no CN region here).</summary>
    public void ToggleHudHidden() => SetHudHidden(!hudHidden);

    /// <summary>GFxManager::FUN_1422aed30(<paramref name="on"/>): every movie's own visible off (true) or on (false).</summary>
    void HideMovies(bool on)
    {
        if (moviesHidden == on) return;
        moviesHidden = on;
        MoviesHiddenChanged?.Invoke(on);
        if (!moviesVisible) return;
        for (int i = 0; i < visible.Length; i++)
            if (visible[i]) Changed?.Invoke(i, !on);
    }

    /// <summary>FUN_141acc6c0 (uiscenegame.cpp:1640-1650): the sub scenes the play scene (0x620001d's UISceneGamePlay) gives way to
    /// with its vfunc_49 and comes back from with its vfunc_48: beauty shop, mini game, talk, cut scene (0x620007f has no
    /// counterpart here).</summary>
    static bool LeavesPlay(int id) => id is SubSceneId.BeautyShop or SubSceneId.MiniGame or SubSceneId.Talk or SubSceneId.CutScene;

    /// <summary>The play scene's hold on the hidden movies across a sub scene change from <paramref name="from"/>: UISceneGamePlay::vfunc_49
    /// (@0x141aca0d0, uiscenegame.cpp:1071-1072) shows them as it leaves for a <see cref="LeavesPlay"/> scene while m_0a is set, and
    /// vfunc_48 (@0x141ac9f20, :1048-1050) hides them again as it comes back from one; m_0a stays.</summary>
    void PlayCrossed(int from)
    {
        bool was = LeavesPlay(from), now = LeavesPlay(CurrentSubScene);
        if (hudHidden && was != now) HideMovies(!now);
    }

    /// <summary>CUIService::SetMovieLayerVisible. setVisibleLayer ignores a layer CommonDepth has no sprite for.</summary>
    public void SetVisible(int layer, bool on)
    {
        if (layer < 0 || layer >= visible.Length || visible[layer] == on) return;
        bool was = IsVisible(layer);
        visible[layer] = on;
        bool now = IsVisible(layer);
        if (was != now) Changed?.Invoke(layer, now);
    }

    /// <summary>GFxManager::SetMoviesVisible (@0x1422ae960, gfxmanager.cpp:370-382): hides or restores every layer without
    /// altering individual layer flags.</summary>
    public void SetMoviesVisible(bool on)
    {
        if (moviesVisible == on) return;
        moviesVisible = on;
        if (moviesHidden) return;
        for (int i = 0; i < visible.Length; i++)
            if (visible[i]) Changed?.Invoke(i, on);
    }

    /// <summary>
    /// CUIService::CycleCursor (@0x141adbb40, uiservice.cpp:1798-1804): steps m_nCursor 0..3 and runs
    /// <see cref="SetVisibleStep"/>.
    /// </summary>
    public int CycleVisibleStep()
    {
        visibleStep = (visibleStep + 1) % 4;
        SetVisibleStep(visibleStep);
        return visibleStep;
    }

    /// <summary>
    /// CommonDepth.setVisibleStep via GFxManager::SetMoviesVisibleStep (@0x1422aeaa0, gfxmanager.cpp:386-398):
    /// step 0 shows every layer; step 1 keeps Damage, KillCount, UpperHpBar and ScreenMask; step 2 keeps Damage and
    /// ScreenMask; step 3 keeps only ScreenMask.
    /// </summary>
    public void SetVisibleStep(int step)
    {
        visibleStep = step;
        for (int i = 0; i < visible.Length; i++)
            SetVisible(i, step == 0);
        if (step == 1)
        {
            SetVisible(CommonDepth.Damage, true);
            SetVisible(CommonDepth.KillCount, true);
            SetVisible(CommonDepth.UpperHpBar, true);
            SetVisible(CommonDepth.ScreenMask, true);
        }
        else if (step == 2)
        {
            SetVisible(CommonDepth.Damage, true);
            SetVisible(CommonDepth.ScreenMask, true);
        }
        else if (step == 3)
        {
            SetVisible(CommonDepth.ScreenMask, true);
        }
    }

    /// <summary>UISceneGameScreenShot::vfunc_48 (@0x141acd290, uiscenegame.cpp:1689-1723): enters sub scene 0x6200020 and
    /// calls SetMoviesVisible(0).</summary>
    public void EnterUiHidden()
    {
        EnterSubScene(SubSceneId.UiHidden);
        SetMoviesVisible(false);
    }

    /// <summary>UISceneGameScreenShot::vfunc_49 (@0x141acd5e0, uiscenegame.cpp:1727-1744): leaves sub scene 0x6200020 and
    /// calls SetMoviesVisible(1).</summary>
    public void LeaveUiHidden()
    {
        if (OtherSubScene != SubSceneId.UiHidden) return;
        LeaveSubScene(SubSceneId.UiHidden);
        SetMoviesVisible(true);
    }

    /// <summary>
    /// The field's layers (CUIService FUN_141adb4c0, uiservice.cpp:1808). UISceneGamePlay hides them as it leaves for a
    /// cinematic scene (vfunc_49: FUN_141acc6c0 is 1 for scenes 0x620001f, 0x6200022, 0x6200031, 0x6200041, 0x620007f)
    /// and shows them as it comes back from one (vfunc_48). The adventure level bar only with feature 0xbd
    /// (AdventureLevel).
    /// </summary>
    public void SetFieldLayersVisible(bool on)
    {
        SetVisible(CommonDepth.Dialog, on);
        SetVisible(CommonDepth.Party, on);
        SetVisible(CommonDepth.Timer, on);
        SetVisible(CommonDepth.PopupDialog, on);
        SetVisible(CommonDepth.LowerBuiltinDialog, on);
        SetVisible(CommonDepth.BuiltinDialog, on);
        SetVisible(CommonDepth.HpBar, on);
        SetVisible(CommonDepth.ExpBar, on);
        if (FeatureEnabled?.Invoke(Feature.AdventureLevel) == true) SetVisible(CommonDepth.AdventureLevelExpBar, on);
        SetVisible(CommonDepth.Damage, on);
        SetVisible(CommonDepth.Matinee, on);
        SetVisible(CommonDepth.Tooltip, on);
        SetVisible(CommonDepth.Default, on);
        SetVisible(CommonDepth.NameTag, on);
        SetVisible(CommonDepth.Emoticon, on);
        SetVisible(CommonDepth.DropIcon, on);
        SetVisible(CommonDepth.KillCount, on);
        SetVisible(CommonDepth.Monologue, on);
        SetVisible(CommonDepth.FieldName, on);
        SetVisible(CommonDepth.PopupMenu, on);
        SetVisible(CommonDepth.SystemText, on);
        SetVisible(CommonDepth.UpperHpBar, on);
        SetVisible(CommonDepth.ScreenMask, on);
        SetVisible(CommonDepth.ActionGuide, on);
        SetVisible(CommonDepth.ChatBalloon, on);
        SetVisible(CommonDepth.DamageEffect, on);
        SetVisible(CommonDepth.MassiveEvent, on);
        SetVisible(CommonDepth.AchieveEffect, on);
        SetVisible(CommonDepth.HeadUpDisplay, on);
        SetVisible(CommonDepth.LobbyClearScreen, on);
        SetVisible(CommonDepth.GuideEvent, on);
        SetVisible(CommonDepth.UpperHud, on);
    }

    /// <summary>The NPC talk scene (0x6200031) is the current sub scene: from <see cref="EnterTalk"/> to <see cref="LeaveTalk"/>.</summary>
    public bool InTalk { get; private set; }

    /// <summary>
    /// The field gives way to the NPC talk scene (0x6200031): UISceneGamePlay::vfunc_49 hides the field's layers, then
    /// UISceneGameCinematicTalk::vfunc_48 (uiscenegame.cpp:849) opens the scene: CUIService FUN_141ada6f0 shows the layers
    /// the talk draws in (uiservice.cpp:834), and the emoticon layer is shown.
    /// </summary>
    public void EnterTalk()
    {
        int from = CurrentSubScene;
        LeaveUiHidden();
        DropInstanceEntry();
        InTalk = true;
        ShowTalkLayers();
        PlayCrossed(from);
    }

    /// <summary>SetSubScene(talk or cut scene) replaces 0x6200086 as the one current sub scene, and the scene's end goes to 0x620001d, so
    /// 0x6200086 does not come back after it (the other sub scenes, entered by their own dialogs, are left by those dialogs).</summary>
    void DropInstanceEntry()
    {
        if (OtherSubScene == SubSceneId.InstanceEntry) OtherSubScene = 0;
    }

    /// <summary>The talk scene's layers over the hidden field (UISceneGamePlay::vfunc_49, then FUN_141ada6f0(0x6200031)).</summary>
    void ShowTalkLayers()
    {
        SetFieldLayersVisible(false);
        SetVisible(CommonDepth.SystemText, true);
        SetVisible(CommonDepth.Tooltip, true);
        SetVisible(CommonDepth.Cutscene, true);
        SetVisible(CommonDepth.Cinematic, true);
        SetVisible(CommonDepth.ScreenMask, true);
        SetVisible(CommonDepth.DamageEffect, true);
        SetVisible(CommonDepth.CinematicDialog, true);
        SetVisible(CommonDepth.Emoticon, true);
    }

    /// <summary>
    /// The talk scene closes: UISceneGameCinematicTalk::vfunc_49 (uiscenegame.cpp:866) hides the emoticon layer (its
    /// CUIService FUN_141adad20 hides the talk dialog, no layer), then UISceneGamePlay::vfunc_48 shows the field's layers.
    /// </summary>
    public void LeaveTalk()
    {
        int from = CurrentSubScene;
        InTalk = false;
        SetVisible(CommonDepth.Emoticon, false);
        // a cut scene or beauty shop entered over the talk still holds the field's layers hidden, and keeps its own layer set
        // (NPC talk -> OpenDialog(BeautyShopDialog/BeautyStyleDialog/ItemColoringDialog) enters 0x620001f before EndTalk)
        if (InCutScene) ShowCutSceneLayers();
        else if (HidesField(OtherSubScene)) ShowBeautyShopLayers();
        else SetFieldLayersVisible(true);
        PlayCrossed(from);
    }

    /// <summary>The cut scene cinematic sub scene (0x6200041) is the current sub scene: from <see cref="EnterCutScene"/> to
    /// <see cref="LeaveCutScene"/>. The telescope, a guide camera sequence and the key mode packets all enter it.</summary>
    public bool InCutScene { get; private set; }

    /// <summary>Neither the talk nor the cut scene is current: the field's scene (0x620001d) owns the shortcut keys.</summary>
    public bool InFieldScene => !InTalk && !InCutScene;

    /// <summary>
    /// The current sub scene when it is one of the others that leave the field's (0x620001d): <see cref="SubSceneId"/>'s beauty
    /// shop, UI hide key, mini games and 0x6200086; 0 when none. Set by <see cref="EnterSubScene"/>, cleared by <see cref="LeaveSubScene"/>.
    /// <see cref="SubSceneId.BeautyShop"/> and <see cref="SubSceneId.MiniGame"/> hide the field's layers and keep UpperHud, SystemText
    /// and Tooltip (UISceneGamePlay::vfunc_49 @0x141aca0d0 + the scene's vfunc_48); the other ids change no layer here.
    /// </summary>
    public int OtherSubScene { get; private set; }

    /// <summary>The other sub scenes whose entry hides the field's layers here: FUN_141acc6c0 (uiscenegame.cpp:1640-1650) is true for
    /// 0x620001f and 0x6200022 (the talk, cut scene and 0x620007f have their own paths), and CUIService::FUN_141ada6f0 shows the same
    /// three layers for both (uiservice.cpp:830-833, :847-850); their FUN_141adad20 branches hide no layer (uiservice.cpp:899, :905).</summary>
    static bool HidesField(int id) => id == SubSceneId.BeautyShop || id == SubSceneId.MiniGame;

    /// <summary>The beauty shop sub scene's layers over the hidden field: UISceneGamePlay::vfunc_49 (@0x141aca0d0,
    /// uiscenegame.cpp:1068-1080; FUN_141acc6c0(0x620001f) == 1 -> FUN_141adb4c0(0)), then UISceneGameBeautyShop::vfunc_48
    /// (@0x141ac8010, uiscenegame.cpp:422-440 -> CUIService::FUN_141ada6f0(0x620001f) at uiservice.cpp:830-833) shows
    /// UpperHud (0xb), SystemText (0x24) and Tooltip (0x25). Beauty dialogs live in Scene (0xc) and modals in PopupModal (0x22),
    /// neither of which SetFieldLayersVisible hides. The mini game scene (0x6200022) shows the same set (uiservice.cpp:847-850); the
    /// Mapleopoly and card reverse dialogs live in Scene too.</summary>
    void ShowBeautyShopLayers()
    {
        SetFieldLayersVisible(false);
        SetVisible(CommonDepth.UpperHud, true);
        SetVisible(CommonDepth.SystemText, true);
        SetVisible(CommonDepth.Tooltip, true);
    }

    void RestoreLayersAfterBeautyShop()
    {
        if (InCutScene) ShowCutSceneLayers();
        else if (InTalk) ShowTalkLayers();
        else SetFieldLayersVisible(true);
    }

    /// <summary>GFxSceneService::SetSubScene(<paramref name="id"/>). Leaving <see cref="SubSceneId.UiHidden"/> restores global
    /// movie visibility (UISceneGameScreenShot::vfunc_49, uiscenegame.cpp:1727-1744); entering <see cref="SubSceneId.BeautyShop"/>
    /// or <see cref="SubSceneId.MiniGame"/>
    /// hides the field HUD layers (UISceneGamePlay::vfunc_49, uiscenegame.cpp:1068-1080) and shows UpperHud/SystemText/Tooltip.</summary>
    public void EnterSubScene(int id)
    {
        if (OtherSubScene == SubSceneId.UiHidden && id != SubSceneId.UiHidden)
            SetMoviesVisible(true);
        int from = CurrentSubScene;
        int prev = OtherSubScene;
        OtherSubScene = id;
        if (HidesField(id)) ShowBeautyShopLayers();
        else if (HidesField(prev)) RestoreLayersAfterBeautyShop();
        PlayCrossed(from);
    }

    /// <summary>The sub scene <paramref name="id"/> is left for the field's: nothing when another sub scene replaced it meanwhile.
    /// Leaving <see cref="SubSceneId.BeautyShop"/> or <see cref="SubSceneId.MiniGame"/> restores the field's layers (UISceneGamePlay::vfunc_48, uiscenegame.cpp:1042-1064).</summary>
    public void LeaveSubScene(int id)
    {
        if (OtherSubScene != id) return;
        int from = CurrentSubScene;
        OtherSubScene = 0;
        if (HidesField(id)) RestoreLayersAfterBeautyShop();
        PlayCrossed(from);
    }

    /// <summary>
    /// GetSubSceneId() == 0x620001d: the talk and the cut scene as <see cref="InFieldScene"/>, and no <see cref="OtherSubScene"/>.
    /// UIEpProgress::vfunc_57 (@0x1419319a0, uiepprogress.cpp:110-125) hides the gauge outside it; CQuestManager::UpdateQuests
    /// (questmanager_2.cpp:674-689) holds the remote accept walk until it.
    /// </summary>
    public bool InFieldSubScene => InFieldScene && OtherSubScene == 0;

    /// <summary>GFxSceneService::GetSubSceneId (gfxsceneservice.cpp:125-143), the one scene current: the cut scene (0x6200041) or the
    /// talk (0x6200031) when one is entered, else one of the <see cref="OtherSubScene"/>s, else the field's 0x620001d.</summary>
    public int CurrentSubScene => InCutScene ? SubSceneId.CutScene : InTalk ? SubSceneId.Talk : OtherSubScene != 0 ? OtherSubScene : SubSceneId.Field;

    /// <summary>UISceneGame::vfunc_56 (@0x141ac78f0, uiscenegame.cpp:303-306): when GetSubSceneId() != 0x620001d,
    /// SetSubSceneId(0x620001d) resets the sub-scene back to the field and restores field layer visibility (and global
    /// movie visibility when leaving UiHidden). Returns true when a non-field sub-scene was active so the caller also
    /// invokes UITalkManager::SendNpcTalkMode0.</summary>
    public bool ResetToField()
    {
        if (CurrentSubScene == SubSceneId.Field) return false;
        if (OtherSubScene == SubSceneId.UiHidden) SetMoviesVisible(true);
        InCutScene = false;
        InTalk = false;
        OtherSubScene = 0;
        SetFieldLayersVisible(true);
        return true;
    }

    /// <summary>
    /// The field gives way to the cut scene (0x6200041): UISceneGamePlay::vfunc_49 (@0x141aca0d0, uiscenegame.cpp:1067-1080;
    /// FUN_141acc6c0 is true for this scene) hides the field's layers (FUN_141adb4c0(0), uiservice.cpp:~1807), then
    /// UISceneGameCinematicCutScene::vfunc_48 (@0x141ac9520, uiscenegame.cpp:774-786) opens the scene: CUIService FUN_141ada6f0
    /// (@0x141ada6f0, uiservice.cpp:~843) shows the system text layer (0x24) and the chat balloon layer (7) only. The pane is in
    /// the cinematic layer (0x1c), which the field's hide never touches.
    /// </summary>
    public void EnterCutScene()
    {
        if (InCutScene) return;
        int from = CurrentSubScene;
        LeaveUiHidden();
        DropInstanceEntry();
        InCutScene = true;
        ShowCutSceneLayers();
        PlayCrossed(from);
    }

    void ShowCutSceneLayers()
    {
        SetFieldLayersVisible(false);
        SetVisible(CommonDepth.SystemText, true);
        SetVisible(CommonDepth.ChatBalloon, true);
    }

    /// <summary>
    /// The cut scene is left for the field (SetSubScene(0x620001d)): UISceneGameCinematicCutScene::vfunc_49 (@0x141ac9620,
    /// uiscenegame.cpp:789-797) closes the pane, then UISceneGamePlay::vfunc_48 (@0x141ac9f20, uiscenegame.cpp:1042-1064) shows
    /// the field's layers again (FUN_141adb4c0(1)).
    /// </summary>
    public void LeaveCutScene()
    {
        if (!InCutScene) return;
        int from = CurrentSubScene;
        InCutScene = false;
        // a talk or beauty shop still open gets its layers back
        if (InTalk) ShowTalkLayers();
        else if (HidesField(OtherSubScene)) ShowBeautyShopLayers();
        else SetFieldLayersVisible(true);
        PlayCrossed(from);
    }

    /// <summary>
    /// UISceneGame::vfunc_56 (WorldUnLoadComplete, @0x141ac78f0, uiscenegame.cpp:300-306): a sub scene other than the field's
    /// (0x620001d) still current when the old field is unloaded is replaced by the field's (SetSubSceneId(0x620001d)); the
    /// scenes left on the way give the field its layers back as their own leave does. Its UITalkManager::SendNpcTalkMode0 is the
    /// talk's end, which the field move has already run (FieldContents.BeginMove). Returns whether a scene was left.
    /// </summary>
    public bool ResetToFieldScene()
    {
        if (CurrentSubScene == SubSceneId.Field) return false;
        LeaveCutScene();
        if (InTalk) LeaveTalk();
        if (OtherSubScene == SubSceneId.UiHidden) LeaveUiHidden();
        else if (OtherSubScene != 0) LeaveSubScene(OtherSubScene);
        return true;
    }
}
