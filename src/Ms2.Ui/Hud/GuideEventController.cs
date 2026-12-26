using Ms2.Avm2;
using Ms2.Ui.Guide;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIGuideEvent (client/ms2/uiguideeventarrow.cpp, "GuideEvent", UI id 0x4e53, a UIHeadUpDisplay), the C++ side of
/// uiguideevent: the tutorial balloon, the summary panel and the text tips the guide's UI actions show, and the arrows
/// that point at other windows' controls. CUIService creates it at init and loads it with the game scene 0x620001d
/// (FUN_141ada6f0, uiservice.cpp:811); CGuideManager does nothing while it is missing or not loaded
/// (<see cref="GuideManager.UpdateEntities"/>, guideentity_1b.cpp).
/// <para>
/// The texts come from <see cref="GuideStrings"/> (LoadGuideStrings); the [[name:value]] tags of a text name the key
/// buttons and icons the movie builds (FUN_14195a1d0 splits them; the tag names compare case sensitively, and a tag
/// that is none of the known ones is dropped). The tip's close button calls back (onTextTipClose), and Esc runs
/// <see cref="SkipTextTip"/> (FUN_1418fcb70, uichatballoon.cpp:531). The arrows resolve their places through the
/// host's wiring: the world projection of UIGuideEventArrow and the dialog paths of UIGuideEventArrowDialog kind 0,
/// the game menu's included.
/// </para>
/// <para>
/// The dialog arrow kinds 1-12 (the skill slots, the inventory items and tabs, the minimap, the house marks, the party
/// camera, the messenger, the cube palette; GuideKindOf @0x141960620, uiguideeventarrow.cpp:566-591, :677-871) and the
/// focus dialog gate (FUN_141960510, uiguideeventarrow.cpp:947-959, filled from the guide row's focusDialogName) are
/// ported; the host wires each position provider (HudScene.cs, HudScene.GuideHud.cs).
/// </para>
/// <para>
/// The arrow loop effect holds while the scene service is busy (FUN_1422b9ea0, <see cref="SceneBusy"/>) and the movie's
/// unload (vfunc_26 @0x1419596e0, <see cref="OnUnload"/>) drops the child scripts and restarts the sound timer.
/// </para>
/// <para>
/// Out of scope, no on-screen effect: the ChromaSDK calls (ResetKeys, OnKeyName, OnKeySkill at uiguideeventarrow.cpp:121,
/// :151, :157, :164, :388-441) light the keys of a Razer Chroma keyboard through IChromaManager and draw nothing in the game.
/// </para>
/// <para>
/// Not entered: the cinematic play sub scene (0x620007f, uiscenegamecinematicplay.cpp:32) has no caller of
/// GFxSceneService::SetSubScene in the client (only its constructor, layers and name tag, uiservice.cpp:851 and :906),
/// so no game path reaches it and <see cref="SceneBusy"/> covers the cut scene (0x6200041), the only one the client enters.
/// </para>
/// </summary>
public sealed class GuideEventController : UiController, IGuideEventPane
{
    /// <summary>The UI id (vfunc_48).</summary>
    public const int UiId = 0x4e53;

    public override string Movie => "uiguideevent";        // GetSwfFileName: "UI" + GetTypeName
    /// <summary>A method only the GuideEvent entity has (the host takes the first display object with it as m_30).</summary>
    protected override string EntityMethod => "showTextTip";
    protected override bool IsDialog => false;              // a UIObject
    public override int LoadLayer => CommonDepth.GuideEvent;   // LoadSwf(0x23) (uiguideeventarrow.cpp:102)
    /// <summary>The base vfunc_41 (vftable slot 41 = 0x1422dc8c0): no movie clip root, so the load sets no visibility.</summary>
    public override bool LoadSetsVisibility => false;
    public override string TypeName => "GuideEvent";        // GetTypeName (@0x1419594f0)

    /// <summary>GetTickCountMs2: the millisecond tick the summary's expiry runs on (CheckSummaryExpiry).</summary>
    public Func<uint> NowMs = () => (uint)Environment.TickCount;
    /// <summary>The guide texts (LoadGuideStrings' m_strings and m_voices); null = none, every text reads empty.</summary>
    public GuideStrings Strings;
    /// <summary>PlaySystemSound(key, ""): a text tip that shows plays "system_guide_tooltip" (s_guideSound).</summary>
    public Action<string> SystemSound;
    /// <summary>CEffectService::PlayVoiceAt(GetGuideVoice(id), Point3::ZERO): the voice of a text with a voiceID; null
    /// plays nothing.</summary>
    public Action<string> PlayVoiceAt;
    /// <summary>The input device state the summary's keyAction tags read (GetGamepadState of the game option): 0 the
    /// keyboard, 1 a gamepad.</summary>
    public Func<int> GamepadState = () => 0;

    /// <summary>s_guideSound: the system sound of a text tip that shows.</summary>
    public const string TextTipSound = "system_guide_tooltip";

    int guide;                                      // m_guide: the tutorial / summary's guide id
    int tip;                                        // m_tip: the text tip showing's entity id
    readonly Queue<(int Id, int TextId)> tipQueue = new();   // m_tips: the tips waiting
    int lastTip;                                    // m_lastTip
    uint expiry;                                    // m_expiry: the summary's end tick, 0 none
    object tutorial, summary;                       // m_tutorial / m_summary: the child scripts (found on load)
    double tutorialLine, summaryLine;               // each pane's m_offsetX as its parts laid it out (FitLine scales from it)
    double tutorialY = double.NaN, summaryY = double.NaN;   // each pane's m_text.container.y before FitLine moved it
    readonly Dictionary<int, PaneArrow> arrows = new();     // m_arrows: id -> the arrow, with its use count
    /// <summary>Live holds: entity id -> (the movie arrow id it uses in <see cref="arrows"/>, how many adds of this entity
    /// id are live). Every live entity id has an entry, the one that drew the arrow and the ones sharing it alike, so
    /// releasing the first never takes a use of the others, and a released id that comes back for another arrow draws it
    /// under a fresh movie id while the sharers still hold the old drawing.</summary>
    readonly Dictionary<int, (int MovieId, int Count)> holds = new();
    int nextFallbackId = 0x4000_0000;

    /// <summary>FUN_1422dc2d0 (m_4c): the movie is loaded; UpdateEntities waits on this.</summary>
    public bool Loaded => Host?.Entity != null;

    /// <summary>OnLoadComplete (@0x141959540): UIObject's, then the child scripts FUN_14195c230 finds by name.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        tutorial = Host.Child("guideTutorial");
        summary = Host.Child("guideSummary");
    }

    /// <summary>vfunc_43 (@0x141959750): the movie's alignment, which also aligns the children it shows.</summary>
    public override void Layout(double stageW, double stageH)
    {
        FitLine(tutorial, summary: false);
        FitLine(summary, summary: true);
        Host.Invoke(Host.Entity, "alignment");
    }

    /// <summary>vfunc_28 (@0x1419598e0): the tip's close button (GuideTextTip.onTextTipClose).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (!string.Equals(name, "onTextTipClose", StringComparison.OrdinalIgnoreCase)) return false;
        AdvanceTextTip(0);
        return true;
    }

    /// <summary>vfunc_15 (@0x1419597b0), each frame: every arrow's position is pushed to the movie, then the arrow sound
    /// and the summary's expiry.</summary>
    public void Process()
    {
        if (!Loaded) return;
        HoldTips();
        ChooseMenuArrow();
        foreach (var a in arrows.Values) a.Push();          // vfunc_1 per arrow: updateArrow, or hideArrow when the lookup fails
        ArrangeBalloons();
        UpdateArrowSound();
        CheckSummaryExpiry();
    }

    /// <summary>The common resource key of the guide arrow's loop effect (m_strTutorialSoundArrow).</summary>
    public const string ArrowSoundKey = "tutorial_Sound_arrow";

    /// <summary>GFxSceneService::FUN_1422b9ea0: a cinematic sub scene is up (0x6200041, the cut scene; 0x620007f, the
    /// cinematic play, is never entered by the client). The host wires the movie layers' cut scene state.</summary>
    public Func<bool> SceneBusy = () => false;
    /// <summary>The game log (not in the client): a key cap drawn blank names its action and the table's binding count.</summary>
    public Action<string> Log = _ => { };

    /// <summary>vfunc_26 (@0x1419596e0, uiguideeventarrow.cpp:84): UIObject's, then m_summary, m_tutorial and m_hasArrow are
    /// dropped and the sound timer is reset (Init), so the next frame after a reload checks the sound at once.</summary>
    protected internal override void OnUnload()
    {
        tutorial = null;
        summary = null;
        arrowSoundTick = 0;
        tutorialLine = summaryLine = 0;           // FitLine's state is the old movie instance's
        tutorialY = summaryY = double.NaN;
    }

    /// <summary>
    /// UpdateArrowSound (@0x14195be30), every 300 ms (m_timer): the loop effect plays while the movie reports an arrow
    /// and the scene service is not busy (FUN_1422b9ea0 @0x1422b9ea0, gfxsceneservice.cpp:91: sub scene 0x6200041 or
    /// 0x620007f; <see cref="SceneBusy"/>). The effect is the common resource's tutorial_Sound_arrow value
    /// (table/commonResource.xml) the client's m_strTutorialSoundArrow member holds.
    /// </summary>
    void UpdateArrowSound()
    {
        if (arrowSoundTick != 0 && NowMs() - arrowSoundTick < 300) return;
        arrowSoundTick = NowMs();
        bool playing = loopEffect != 0;
        bool wanted = !SceneBusy() && HasGuideArrow();     // FUN_1422b9ea0 == 0, then m_hasArrow->InvokeSelf
        if (playing == wanted) return;
        if (playing)
        {
            StopLoopEffect?.Invoke(loopEffect);
            loopEffect = 0;
        }
        else if (PlayLoopEffect != null)
            loopEffect = PlayLoopEffect(Model.Tables.CommonResource(ArrowSoundKey));
    }
    uint arrowSoundTick;                          // m_timer
    int loopEffect;                               // m_sound: the loop effect's handle

    /// <summary>vfunc_3 (@0x1419599a0, uiguideeventarrow.cpp:104), leaving the game scene / field: FUN_1422dc080 unloads the
    /// movie, so whatever it showed goes whatever its frame. Here the movie is kept and put back as a fresh load has it: the
    /// text tip removed, the summary and the tutorial emptied, sent to their "hide" labels (the movie's hideSummary and
    /// hideTutorial) and hidden. Not gated on isShowing: GuideTutorial.isShowing (the summary's too) is only the "show" label
    /// of the opening frames, so a panel left up reads not showing (a dungeon's trigger summary stayed after the leave). The
    /// queue is dropped, and the loop effect stops.</summary>
    public void Hide()
    {
        if (Loaded)
        {
            Host.Invoke("removeTextTip");
            if (summary != null) { Host.Invoke("hideSummary"); Host.SetVisible(summary, false); }
            if (tutorial != null) { Host.Invoke("hideTutorial"); Host.SetVisible(tutorial, false); }
        }
        tip = 0;
        tipQueue.Clear();
        tipsHeld = false;
        guide = 0;
        LineUp = false;
        expiry = 0;
        tutorialLine = summaryLine = 0;           // a Layout while hidden lays the emptied panes out unscaled
        if (loopEffect != 0)
        {
            StopLoopEffect?.Invoke(loopEffect);
            loopEffect = 0;
        }
    }

    // ---- the summary ----------------------------------------------------------------------------------------------

    /// <summary>ShowSummary (@0x14195ab40): the panel's contents from the text's parts, then the movie's showSummary.
    /// An id other than the one that showed it is ignored at hide time only.</summary>
    public void ShowSummary(int entityId, int textId, int durationMs = 0)
    {
        if (!Loaded || summary == null) return;
        Host.Invoke(summary, "clearContents");
        FillText(summary, textId, summary: true);
        summaryLine = Rt.ToNumber(Host.Get(summary, "m_offsetX"));
        FitLine(summary, summary: true);
        Host.Invoke("showSummary");
        PlayVoice(textId);
        guide = entityId;
        LineUp = true;
        expiry = durationMs > 0 ? NowMs() + (uint)durationMs : 0;
    }

    /// <summary>HideSummary (@0x14195b540).</summary>
    public void HideSummary(int id)
    {
        if (!Loaded) return;
        if (id != 0 && guide != id) return;
        Host.Invoke("hideSummary");
        summaryLine = 0;
        guide = 0;
        LineUp = false;
        expiry = 0;
    }

    /// <summary>Ours: a summary or a tutorial line is up, from its show to its hide. The movie's own isShowing ends with the line's
    /// opening, and asking it is a call into the movie.</summary>
    public bool LineUp { get; private set; }

    /// <summary>IsSummaryShowing (@0x14195b810).</summary>
    public bool SummaryShowing => summary != null && Rt.ToBoolean(Host.Invoke(summary, "isShowing"));

    /// <summary>CheckSummaryExpiry (@0x14195bfc0): the panel closes when its duration is up.</summary>
    void CheckSummaryExpiry()
    {
        if (expiry == 0) return;
        if (NowMs() >= expiry) HideSummary(guide);
    }

    // ---- the tutorial ---------------------------------------------------------------------------------------------

    /// <summary>ShowTutorial (@0x14195a520): the balloon's contents from the text's parts, then showTutorial (first) or
    /// the alignment with gotoAndPlayText (a later step).</summary>
    public void ShowTutorial(int entityId, int textId, bool first)
    {
        if (!Loaded || tutorial == null) return;
        Host.Invoke(tutorial, "clearContents");
        FillText(tutorial, textId, summary: false);
        tutorialLine = Rt.ToNumber(Host.Get(tutorial, "m_offsetX"));
        FitLine(tutorial, summary: false);
        PlayVoice(textId);
        if (first) Host.Invoke("showTutorial");
        else
        {
            Host.Invoke(tutorial, "alignment");
            Host.Invoke(tutorial, "gotoAndPlayText", "show");
        }
        guide = entityId;
        LineUp = true;
    }

    /// <summary>HideTutorial (@0x14195b490).</summary>
    public void HideTutorial(int id)
    {
        if (!Loaded) return;
        if (id != 0 && guide != id) return;
        Host.Invoke("hideTutorial");
        tutorialLine = 0;
        guide = 0;
        LineUp = false;
    }

    /// <summary>IsTutorialShowing (@0x14195b760).</summary>
    public bool TutorialShowing => tutorial != null && Rt.ToBoolean(Host.Invoke(tutorial, "isShowing"));

    /// <summary>Room the tutorial line keeps on each side of the skip button (beside the 12 px of its own alignment).</summary>
    const double SkipGap = 36;
    /// <summary>The summary panel's room to the stage edges: its 50 px of background (GuideSummary.alignment) and 20 px a side.</summary>
    const double SummaryMargin = 90;

    /// <summary>
    /// Not in the client: GuideTutorial.addText / GuideSummary.addText lay a text as one line (46 px, autoSize "left", no
    /// wrap) and alignment centers it, so a line wider than the stage ran past both screen edges and, on the tutorial,
    /// under the Space SKIP button (a long English line; the client's lines were short Korean ones). Before the movie's
    /// alignment runs, a line too wide scales its m_text.container down to fit: the tutorial inside its background band
    /// (no wider than the stage) clear of the skip button on both sides, the summary panel inside the stage. m_offsetX
    /// takes the scaled width so the movie's own alignment centers the line, and the line keeps its vertical centre.
    /// A line that fits keeps scale 1 and the client's layout.
    /// </summary>
    void FitLine(object pane, bool summary)
    {
        if (pane == null || !Loaded) return;
        var stage = Host.Get(pane, "stage");
        var container = Host.Get(Host.Get(pane, "m_text"), "container");
        if (Rt.IsNullish(stage) || Rt.IsNullish(container)) return;
        ref double baseY = ref summary ? ref summaryY : ref tutorialY;
        if (double.IsNaN(baseY)) baseY = Rt.ToNumber(Host.Get(container, "y"));
        double line = summary ? summaryLine : tutorialLine;
        Host.Set(container, "scaleX", 1.0);
        Host.Set(container, "scaleY", 1.0);
        Host.Set(container, "y", baseY);
        double stageW = Rt.ToNumber(Host.Get(stage, "stageWidth"));
        double s = 1, icon = 0;
        if (summary)
        {
            double width = Rt.ToNumber(Host.Get(container, "width"));
            double room = stageW - SummaryMargin;
            if (width > room && width > 0) s = room / width;
        }
        else
        {
            icon = Rt.ToNumber(Host.Get(Host.Get(container, "icon"), "width"));
            double band = Math.Min(Rt.ToNumber(Host.Get(Host.Get(pane, "m_bg"), "width")), stageW);
            double skip = Rt.ToNumber(Host.Get(Host.Get(Host.Get(pane, "m_text"), "skipIcon"), "width"));
            double room = band - 2 * (skip + 12 + SkipGap);
            if (icon + line > room && room > 0) s = room / (icon + line);
        }
        // m_offsetX is an int in the movie's classes: rounded, not truncated, so the line is off centre by half a px at most
        Host.Set(pane, "m_offsetX", Math.Round(summary ? line * s : (icon + line) * s - icon));
        if (s >= 1) return;
        var r = Host.Invoke(container, "getBounds", container);
        double mid = Rt.ToNumber(Host.Get(r, "y")) + Rt.ToNumber(Host.Get(r, "height")) * 0.5;
        Host.Set(container, "scaleX", s);
        Host.Set(container, "scaleY", s);
        Host.Set(container, "y", baseY + mid * (1 - s));
    }

    // ---- the text tips --------------------------------------------------------------------------------------------

    /// <summary>QueueOrShowTextTip (@0x14195b330): a tip while one shows is queued; a showing one plays the sound.</summary>
    public void QueueOrShowTextTip(int entityId, int textId)
    {
        if (!Loaded) return;
        if (tipsHeld || TipsWait() || IsTextTipShowing) tipQueue.Enqueue((entityId, textId));
        else
        {
            Host.Invoke(Host.Entity, "showTextTip", TipText(GetGuideText((uint)textId)));
            (tip, tipText) = (entityId, textId);
            SystemSound?.Invoke(TextTipSound);
        }
    }

    /// <summary>A tip is one plain field: the client hands it a key's tag as it is and the player reads "[[keyAction:totalAction]]"
    /// (text 2900 of the newest global data). Here the key's name stands in brackets, like the other keys of that text.</summary>
    string TipText(string text)
    {
        if (!text.Contains("[[", StringComparison.Ordinal)) return text;
        var o = new System.Text.StringBuilder(text.Length);
        while (text.Length > 0)
        {
            var part = NextPart(ref text, out bool special);
            int colon = special ? part.IndexOf(':') : -1;
            string name = colon < 0 ? "" : part[..colon], value = colon < 0 ? "" : part[(colon + 1)..];
            string key = name switch
            {
                "keyText" => value,
                "keyAction" or "keyActionSub" => KeyOfTag(name, value, summary: false, gamepad: false),
                _ => "",
            };
            if (!special) o.Append(part);
            else if (string.IsNullOrEmpty(key)) o.Append("[[").Append(part).Append("]]");
            else o.Append('[').Append(key).Append(']');
        }
        return o.ToString();
    }

    /// <summary>AdvanceTextTip (@0x14195b600): the next queued tip, or the showing one closes.</summary>
    public void AdvanceTextTip(int id)
    {
        if (id != 0 && tip != id)
        {
            if (tipsHeld || TipsWait()) DropWaiting(id);
            return;
        }
        if (tipQueue.Count != 0)
        {
            var (next, textId) = tipQueue.Dequeue();
            if (Loaded) Host.Invoke("removeTextTip");
            QueueOrShowTextTip(next, textId);
        }
        else
        {
            if (Loaded) Host.Invoke("hideTextTip");
            tip = 0;
        }
        lastTip = tip;
    }

    /// <summary>
    /// DEVIATION from the client, for fingers: true while a page stands that the text tip would lie over (its words are tiny on a
    /// phone, its close button too small for a finger, and it takes the taps of what is under it). The tips wait then: one that shows
    /// is put away, a new one is queued, and one whose guide event ends meanwhile is dropped. The rest show once the page is gone.
    /// </summary>
    public Func<bool> TipsWait = static () => false;

    /// <summary>How long the tips wait after the page: the guide steps every 250 ms (<see cref="GuideManager.Tick"/>), and the events
    /// that end with the page take their tips along.</summary>
    public const uint TipsWaitMs = 1000;

    bool tipsHeld;
    uint tipsHeldAt;                                // the last tick the page stood
    int tipText;                                    // the showing tip's text id

    void HoldTips()
    {
        if (TipsWait())
        {
            (tipsHeld, tipsHeldAt) = (true, NowMs());
            if (tip == 0) return;
            if (IsTextTipShowing)
            {
                var rest = tipQueue.ToArray();
                tipQueue.Clear();
                tipQueue.Enqueue((tip, tipText));
                foreach (var t in rest) tipQueue.Enqueue(t);
                Host.Invoke("removeTextTip");
            }
            tip = 0;
        }
        else if (tipsHeld && NowMs() - tipsHeldAt >= TipsWaitMs)
        {
            tipsHeld = false;
            if (tipQueue.TryDequeue(out var next)) QueueOrShowTextTip(next.Id, next.TextId);
        }
    }

    void DropWaiting(int id)
    {
        for (int i = tipQueue.Count; i > 0; i--)
            if (tipQueue.Dequeue() is var t && t.Id != id) tipQueue.Enqueue(t);
    }

    /// <summary>IsTextTipShowing (@0x14195b8c0).</summary>
    public bool IsTextTipShowing => Loaded && Rt.ToBoolean(Host.Invoke("isShowTextTip"));

    /// <summary>SkipTextTip (@0x141959a20): Esc closes a showing tip; true when it did.</summary>
    public bool SkipTextTip()
    {
        if (!IsTextTipShowing) return false;
        AdvanceTextTip(0);
        return true;
    }

    /// <summary>GetLastTip (@0x14195b950): the entity id of the last closed tip.</summary>
    public int LastClosedTip => lastTip;

    // ---- the arrows -----------------------------------------------------------------------------------------------

    /// <summary>
    /// The world arrows' gate (FUN_141274f80, unit_141274d10_uihelpers.cpp:181): a popup menu or the message box layer
    /// is open — they hide. The host wires it; null = never blocked.
    /// </summary>
    public Func<bool> ArrowBlocked;
    /// <summary>
    /// The dialog arrows' own gates (UIGuideEventArrowDialog::vfunc_2, uiguideeventarrow.cpp:569-575): the cinematic
    /// sub scene 0x6200041 or a shown message box hides them, and so does the arrow's scene list (focusDialogName,
    /// FUN_141960510) while the top dialog of layer 4 is not one of its names (<see cref="TopDialogName"/>).
    /// </summary>
    public Func<bool> DialogArrowBlocked;
    /// <summary>GetUISwfEntityManager()->GetTopEntity(4)->vfunc_1() (FUN_141960510, uiguideeventarrow.cpp:947-959): the type name
    /// of the dialog on top of layer 4, null when that layer is empty. The host wires it; null = no dialog on top.</summary>
    public Func<string> TopDialogName;
    /// <summary>CameraMgr::FUN_140af0700, the world point's place on the screen times the UI scale, its y shifted by
    /// FUN_1412762d0 (UIGuideEventArrow::vfunc_2, uiguideeventarrow.cpp:535); null when the point is behind the camera.
    /// The host's camera wires it; null = every world arrow hides.</summary>
    public Func<System.Numerics.Vector3, (double X, double Y)?> ProjectWorld;
    /// <summary>The dialog registry (CUIService::FindObjectByName / FindObject over the open movies), the guide's
    /// own lookups; null = every dialog arrow hides.</summary>
    public Func<int, GuideDialog> DialogOfId;
    public Func<string, GuideDialog> DialogOfName;
    /// <summary>
    /// GetGameMenuPathPosition's moved-entry step (uiguideeventarrow.cpp:912-929): whether a path element is an entry
    /// the menu table moved into a group, and the movie's getChildObjectPos(shown, original) answer for it. Null when
    /// the element is no moved entry (the plain child walk applies); the fail value when the movie gave no object (the
    /// client's whole lookup fails then, :920-921). The HUD wires the game menu's own
    /// <see cref="GameMenuController.MenuChildPos"/>.
    /// </summary>
    public Func<string, GuideNode, GuideMenuMoved?> GameMenuChildPos;
    /// <summary>Ours: where the one icon is that the whole game menu is folded into (a phone's compact controls), the upper edge's
    /// middle in stage units; null while the menu shows. An arrow to one of its entries points there until the menu is open.</summary>
    public Func<(double X, double Y)?> FoldedMenuPos;
    /// <summary>Ours: the words on the arrow to the folded menu for a finger, "" or null for the client's own, which are a mouse's.</summary>
    public Func<string> FoldedMenuWords;
    /// <summary>Ours: the box of the list a menu icon has open under a finger, in stage units; null for none. An arrow at another icon would
    /// lie on its rows, so it waits until the list is closed.</summary>
    public Func<(double X, double Y, double W, double H)?> OpenMenuList;
    /// <summary>Ours: a phone's layout is up, so the menu's arrows show one at a time (<see cref="ChooseMenuArrow"/>).</summary>
    public Func<bool> OneMenuArrow;
    /// <summary>Ours: what a dialog arrow points at is put away (a phone's compact controls), so the arrow hides.</summary>
    public Func<GuideDialogArrow, bool> TargetAway;
    /// <summary>CKeyTable::FindQuickSlotBySkillAndItemUid(skillId, 0) (keytable.cpp:1584): the current quick slot
    /// page's slot of a skill — 0 with no page, -1 when none holds it. The kind 1 arrows read it; the HUD wires its
    /// key table, null keeps them hidden.</summary>
    public Func<int, int> SkillQuickSlot;
    /// <summary>Ours: where a quick slot is while the touch controls stand in for the skill bar, the upper edge's middle of its
    /// round button in stage units; null while they are not up, and the arrow is at the bar's own slot.</summary>
    public Func<int, (double X, double Y)?> TouchSlotPos;
    /// <summary>UIInventoryDialog as the item arrows ask it (uiguideeventarrow.cpp:717-752): the selected tab's items
    /// in slot order with what IsItemMatchingKind (@0x14195f600) matches on, and the movie's scroll page
    /// (GetScrollPosition, uiinventorydialog.cpp:1125). Null when the inventory is not there.</summary>
    public Func<GuideInventory> InventoryOf;
    /// <summary>The inventory tab bar's and its button's places of a name (uiguideeventarrow.cpp:755-778: GetTabBar,
    /// FindTabIndexByName + GetButtonAt): (the bar's x and y, the button's x and y). Null when the inventory holds
    /// no tab of the name.</summary>
    public Func<string, (double TabsX, double TabsY, double ButtonX, double ButtonY)?> InventoryTabOf;
    /// <summary>UIMinimapDialog's marker global stage position for kind 7 ("minimapMyPc") and kind 8 ("minimapPortalID", param = portalId)
    /// (GetMinimapMarkerPosition @0x14195eee0, uiguideeventarrow.cpp:796-816); null when absent or zero.</summary>
    public Func<int, int, (double X, double Y)?> MinimapMarkerPos;
    /// <summary>UIHouseMark::FindEntity projected to stage coordinates without pitch shift for kind 9 ("houseMark", param = group)
    /// (GetHouseMarkPosition @0x14195f270, uiguideeventarrow.cpp:819-834); null when absent or behind camera.</summary>
    public Func<int, (double X, double Y)?> HouseMarkPos;
    /// <summary>UIPartyDialog::FUN_141a75680 for kind 10 ("partyCamera") (GetPartyDialogPosition @0x14195f3a0, uiguideeventarrow.cpp:837-848).</summary>
    public Func<(double X, double Y)?> PartyCameraPos;
    /// <summary>UIMessengerBrowser::GetFirstWindow root node for kind 11 ("messenger") (GetMessengerTargetPosition @0x14195f530, uiguideeventarrow.cpp:851-860).</summary>
    public Func<GuideNode> MessengerFirstWindow;
    /// <summary>UIUGCCubePaletteDialog::GetCubeTypeRowPosition for kind 12 ("cubeType", param = childIndex)
    /// (GetCubeTypePosition @0x14195f5a0, uiguideeventarrow.cpp:863-871).</summary>
    public Func<int, (double X, double Y)?> CubeTypeRowPos;
    /// <summary>The loop effect while an arrow shows (UpdateArrowSound): the effect's name plays and a handle comes
    /// back (CEffectService FUN_1411a49c0, a target with no object), and the handle stops it (FUN_1411a6060). The host
    /// wires the field's effect service; null leaves the arrows silent.</summary>
    public Func<string, int> PlayLoopEffect;
    public Action<int> StopLoopEffect;

    /// <summary>
    /// AddArrow (@0x141959a60): a second add of the id only bumps the use count; a new arrow's text part names its key
    /// (or its text) and the movie's addTextArrow / addArrow builds it hidden until its position is known.
    /// </summary>
    public void AddArrow(GuideArrow arrow)
    {
        if (holds.TryGetValue(arrow.EntityId, out var held))
        {
            arrows[held.MovieId].UseCount++;
            holds[arrow.EntityId] = (held.MovieId, held.Count + 1);
            return;
        }
        // DEVIATION from the client (every event's arrow is its own movie arrow, so two events pointing at one control
        // with one text draw the same balloon twice on top of each other: a character past the open conditions of
        // several events at once, e.g. a high level with no saved guide progress): an arrow that is drawn exactly like a
        // live one only takes a use of it; it goes when its last user releases it.
        if (arrow is GuideDialogArrow same)
            foreach (var other in arrows.Values)
                if (other.Arrow is GuideDialogArrow o && DrawnAlike(o, same))
                {
                    other.UseCount++;
                    holds[arrow.EntityId] = (other.Id, 1);
                    return;
                }
        int movieId = arrow.EntityId;
        while (arrows.ContainsKey(movieId)) movieId = ++nextFallbackId;
        var a = arrows[movieId] = arrow is GuideDialogArrow dialog ? new PaneDialogArrow(this, dialog, movieId) : new PaneWorldArrow(this, arrow, movieId);
        a.Order = ++added;
        holds[arrow.EntityId] = (movieId, 1);
        a.Info = InfoOf(a, GetGuideText((uint)arrow.TextId));
        if (!Loaded) return;
        if ((uint)arrow.TextId > 0) PlayVoice(arrow.TextId);
        DrawArrow(a);
    }

    void DrawArrow(PaneArrow a) => Host.Invoke((uint)a.Arrow.TextId > 0 ? "addTextArrow" : "addArrow", a.Info);

    int added;                                    // the arrows added so far

    /// <summary>What the movie builds an arrow from.</summary>
    AsObject InfoOf(PaneArrow a, string text)
    {
        var info = Host.Obj(
            ("id", (uint)a.Id),
            ("align", (uint)a.Arrow.Align),
            ("direction", (uint)a.Direction),
            ("x", 0f), ("y", 0f),
            ("hide", 1));            // vfunc_2 failed: the arrow starts hidden until its position resolves
        var part = NextPart(ref text, out bool special);
        if (special)
        {
            var (name, value) = TagNameValue(part);
            if (name == "keyText" || name == "keyAction" || name == "keyActionSub")
                info.SetDynamic("key", KeyOfTag(name, value, summary: false, gamepad: false));     // ChromaSDK's OnKeyName/OnKeySkill: keyboard LEDs only (class doc)
        }
        else info.SetDynamic("text", part);
        return info;
    }

    // Ours, for a phone's layout: the arrow of the menu that shows, its place, and where the folded menu's icon is.
    PaneDialogArrow menuArrow;
    (double X, double Y)? menuPlace, foldedMenu;
    bool oneMenuArrow;
    /// <summary>An entry's arrow stands beside the list, this far at most.</summary>
    const double ListSide = 40;
    /// <summary>The guide's own words for an arrow to the folded menu: "Click menu", in some data "Mouse over and open the menu" alone.</summary>
    const uint ClickMenuText = 600, OpenMenuText = 5;

    /// <summary>
    /// Ours, not the client's: on a phone the menu is one icon, so every arrow to one of its entries would lie at that icon on top
    /// of the others. One of them shows: the next step, which is to open the menu while it is folded (the balloon says so), then
    /// to open a group, then the entry; of two alike the one that came first.
    /// </summary>
    void ChooseMenuArrow()
    {
        foldedMenu = FoldedMenuPos?.Invoke();
        oneMenuArrow = foldedMenu != null || OneMenuArrow?.Invoke() == true;
        menuArrow = null;
        menuPlace = null;
        foreach (var a in arrows.Values)
        {
            if (a is not PaneDialogArrow { AtMenu: true } d) continue;
            if (d.OpensMenu && foldedMenu == null) Reword(d);
            if (d.ForFinger && !oneMenuArrow) Say(d, GetGuideText((uint)d.Arrow.TextId), false);
            if (oneMenuArrow && (menuArrow == null || d.IsBefore(menuArrow)) && d.OwnPosition() is { } place) (menuArrow, menuPlace) = (d, place);
        }
        if (foldedMenu != null && menuArrow is { OpensMenu: false }) Reword(menuArrow);
        else if (menuArrow is { OpensMenu: false } shown && shown.Arrow.TextId is (int)ClickMenuText or (int)OpenMenuText && !shown.ForFinger && FoldedMenuWords?.Invoke() is { Length: > 0 } words)
            Say(shown, words, true);      // the arrow at a group of the open menu
        if (foldedMenu == null && oneMenuArrow && menuPlace is { } at && OpenMenuList?.Invoke() is { } list
            && !(at.X > list.X - ListSide && at.X < list.X + list.W + ListSide && at.Y >= list.Y && at.Y <= list.Y + list.H)) (menuArrow, menuPlace) = (null, null);
    }

    void Say(PaneArrow a, string text, bool finger)
    {
        if (!Loaded) return;
        (a.ForFinger, a.Flipped) = (finger, false);
        Host.Invoke("removeArrow", (uint)a.Id);
        a.Info = InfoOf(a, text);
        DrawArrow(a);
    }

    /// <summary>The balloon is built again with the words for the folded menu, or with its own.</summary>
    void Reword(PaneArrow a)
    {
        if (!Loaded) return;
        a.OpensMenu = !a.OpensMenu;
        a.Flipped = a.ForFinger = false;
        var text = FoldedMenuWords?.Invoke() ?? "";
        if (text.Length == 0) text = GetGuideText(ClickMenuText);
        if (text.Length == 0) text = GetGuideText(OpenMenuText);
        if (!a.OpensMenu || text.Length == 0) text = GetGuideText((uint)a.Arrow.TextId);
        Host.Invoke("removeArrow", (uint)a.Id);
        a.Info = InfoOf(a, text);
        DrawArrow(a);
    }

    /// <summary>The movie's hasGuideArrow: an arrow of its map is visible. Read from the clips found for the pane's arrows
    /// (the movie's map holds the same ids); the movie's call while one of them is not found.</summary>
    bool HasGuideArrow()
    {
        bool any = false;
        foreach (var a in arrows.Values)
        {
            var clip = ClipOf(a);
            if (clip == null) return Rt.ToBoolean(Host.Invoke(Host.Entity, "hasGuideArrow"));
            any |= clip.visible;
        }
        return any;
    }

    /// <summary>
    /// DEVIATION from the client (it has no screen clamp: uiguideeventarrow.cpp:519-600, guideentity_1b.cpp:350-440;
    /// see <see cref="GuideBalloonLayout"/>): after the movie's update placed the text balloons of this frame, each one is
    /// kept on the screen with its arrow's tip on the target. Along the arrow's edge the balloon slides and the arrow moves
    /// back inside the body by the same amount (as far as the arrow reaches); across it, a balloon whose own side has no
    /// room goes to the target's other side (the movie builds it again with the mirrored direction, so the movie's own
    /// direction and align rules place it), and back once its own side has room. Balloons that overlap all show, as in the
    /// client (the three menu events of an empty guide record draw over each other there too). A balloon whose target is
    /// off the screen is left where the movie put it. Per frame it reads and writes the display objects' own properties, found once per arrow, and
    /// allocates nothing (a flip builds the balloon again, once).
    /// </summary>
    internal void ArrangeBalloons()
    {
        double sw = Host.ClientStageW, sh = Host.ClientStageH;
        foreach (var a in arrows.Values)
        {
            if (a.Arrow.TextId <= 0) continue;
            var clip = ClipOf(a);
            if (clip == null || a.Tip == null || !clip.visible) continue;
            if (a.TargetX < 0 || a.TargetX > sw || a.TargetY < 0 || a.TargetY > sh)
            {
                SetTip(a, a.Direction is 0 or 2, 0);     // the movie's own place
                continue;
            }
            var box = new BalloonBox(clip.x + a.BoundsDX, clip.y + a.BoundsDY, clip.width, clip.height);
            bool edgeX = a.Direction is 0 or 2;      // an up or down arrow sits on the balloon's top or bottom edge
            if (!a.Flipped)
            {
                a.OwnOff = edgeX ? box.Y - a.TargetY : box.X - a.TargetX;
                a.OwnLen = edgeX ? box.H : box.W;
            }
            if (GuideBalloonLayout.ShouldFlip(a.Flipped, edgeX ? box.Y : box.X, edgeX ? box.H : box.W,
                    edgeX ? a.TargetY : a.TargetX, a.OwnOff, a.OwnLen, edgeX ? sh : sw))
            {
                Flip(a);
                clip = ClipOf(a);
                if (clip == null || a.Tip == null || !clip.visible) continue;
                box = new BalloonBox(clip.x + a.BoundsDX, clip.y + a.BoundsDY, clip.width, clip.height);
            }
            double shift = GuideBalloonLayout.ShiftKeepingTip(
                edgeX ? GuideBalloonLayout.ShiftIn(box.X, box.W, sw) : GuideBalloonLayout.ShiftIn(box.Y, box.H, sh),
                edgeX ? a.TipX0 : a.TipY0, edgeX ? a.BodyW : a.BodyH, edgeX ? a.TipW : a.TipH);
            if (shift != 0)
            {
                if (edgeX) clip.x += shift;
                else clip.y += shift;
            }
            SetTip(a, edgeX, shift);
        }
    }

    /// <summary>The balloon moved by <paramref name="shift"/> along its arrow's edge: the arrow moves back by it from the
    /// place the movie gave it (setData; the movie never moves it again), so its tip stays on the target.</summary>
    static void SetTip(PaneArrow a, bool edgeX, double shift)
    {
        if (a.Tip == null) return;
        if (edgeX) { double v = a.TipX0 - shift; if (a.Tip.x != v) a.Tip.x = v; }
        else { double v = a.TipY0 - shift; if (a.Tip.y != v) a.Tip.y = v; }
    }

    /// <summary>The balloon goes to its target's other side: the movie removes it and builds it again from the same
    /// info with the mirrored direction (addTextArrow, the align kept), then this frame's place is pushed to it.</summary>
    void Flip(PaneArrow a)
    {
        a.Flipped = !a.Flipped;
        Host.Invoke("removeArrow", (uint)a.Id);
        a.Info.SetDynamic("direction", (uint)a.Direction);
        Host.Invoke("addTextArrow", a.Info);
        a.Push();
    }

    /// <summary>The movie's clip of an arrow (the child of the arrow panel whose id it is, addArrow / addTextArrow; the
    /// panel, GuideEvent.m_arrowPanel, is a protected field: the entity's one unnamed child container), with a text
    /// arrow's body and arrow (GuideTextArrow.m_arrow; the body is the child before it in <c>instance</c>,
    /// GuideTextArrow.setData) and the places the movie gave them. Found once per arrow and clip; found again when the
    /// movie entity changed or the clip left its panel (removed, or built again by a flip).</summary>
    Ms2.Avm2.Flash.AsDisplayObject ClipOf(PaneArrow a)
    {
        var root = Host.Entity;
        if (a.Clip != null && ReferenceEquals(a.ClipRoot, root) && a.Clip.Parent != null) return a.Clip;
        a.Clip = a.Body = a.Tip = null;
        a.OffsetKnown = false;
        a.ClipRoot = root;
        if (root is not Ms2.Avm2.Flash.AsContainer entity) return null;
        Ms2.Avm2.Flash.AsContainer panel = null;
        foreach (var k in entity.Children)
            if (string.IsNullOrEmpty(k.InstanceName) && k is Ms2.Avm2.Flash.AsContainer c) { panel = c; break; }
        if (panel == null) return null;
        Ms2.Avm2.Flash.AsDisplayObject clip = null;
        foreach (var k in panel.Children)
            if (Rt.ToNumber(Host.Get(k, "id")) == a.Id) { clip = k; break; }
        if (clip == null) return null;
        if (Host.Get(clip, "m_offsetX") is { } ox && Host.Get(clip, "m_offsetY") is { } oy && !Rt.IsNullish(ox) && !Rt.IsNullish(oy))
        {
            a.OffX = Rt.ToNumber(ox);
            a.OffY = Rt.ToNumber(oy);
            a.OffsetKnown = !double.IsNaN(a.OffX) && !double.IsNaN(a.OffY);
        }
        if (Host.Get(clip, "instance") is Ms2.Avm2.Flash.AsContainer inst && inst.Children.Count >= 2
            && Host.Get(clip, "m_arrow") is Ms2.Avm2.Flash.AsDisplayObject tip)
        {
            var body = inst.Children[inst.Children.Count - 2];
            a.Tip = tip;
            a.Body = body;
            a.TipX0 = tip.x; a.TipY0 = tip.y; a.TipW = tip.width; a.TipH = tip.height;
            a.BodyW = body.width; a.BodyH = body.height;
        }
        // the balloon's drawn box starts before the clip's origin by its arrow (an up or left arrow)
        var r = clip.GetBounds(clip.Parent);
        a.BoundsDX = r.IsEmpty ? 0 : r.X - clip.x;
        a.BoundsDY = r.IsEmpty ? 0 : r.Y - clip.y;
        return a.Clip = clip;
    }

    /// <summary>ReleaseArrow (@0x14195a0c0): the use count drops, and at zero the movie removes the arrow.</summary>
    public void ReleaseArrow(int id)
    {
        if (!holds.TryGetValue(id, out var held)) return;
        if (held.Count > 1) holds[id] = (held.MovieId, held.Count - 1); else holds.Remove(id);
        var a = arrows[held.MovieId];
        if (--a.UseCount != 0) return;
        if (Loaded) Host.Invoke("removeArrow", (uint)held.MovieId);
        arrows.Remove(held.MovieId);
    }

    /// <summary>Two dialog arrows that the movie would draw as the same balloon at the same place: the same control, text,
    /// offset, direction, alignment and gates.</summary>
    static bool DrawnAlike(GuideDialogArrow a, GuideDialogArrow b) =>
        a.TextId == b.TextId && a.Direction == b.Direction && a.Align == b.Align && a.Offset == b.Offset
        && a.DialogId == b.DialogId && a.DialogName == b.DialogName && a.ChildIndex == b.ChildIndex
        && a.PosKind == b.PosKind && a.PosValue == b.PosValue
        && SameList(a.ChildPath, b.ChildPath) && SameList(a.FocusDialogs, b.FocusDialogs);

    static bool SameList(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        int n = a?.Count ?? 0;
        if (n != (b?.Count ?? 0)) return false;
        for (int i = 0; i < n; i++)
            if (a[i] != b[i]) return false;
        return true;
    }

    /// <summary>The place a live arrow resolves to (vfunc_2's answer before the movie draws its own offsets); null
    /// while it does not resolve. The tests read it; the movie's drawing stays the movie's.</summary>
    internal (double X, double Y)? ArrowPosition(int id)
    {
        ChooseMenuArrow();
        return holds.TryGetValue(id, out var held) ? arrows[held.MovieId].Position() : null;
    }

    /// <summary>The arrows the movie draws (an arrow shared by several events counts once).</summary>
    internal int DrawnArrowCount => arrows.Count;

    /// <summary>
    /// GuideKindOf (@0x141960620): the kind of a customPosType's name. The arrows the tables hold: inventoryItemID (5)
    /// and the other inventory kinds 2-4, inventoryTab (6), myInfoSkillID (1); the rest point at the minimap, the house
    /// marks, the party camera, the messenger and the cube palette.
    /// </summary>
    public static int ArrowKindOf(string name) => name switch
    {
        "myInfoSkillID" => 1,
        "inventoryDesignItem" => 2,
        "inventoryItemType" => 3,
        "inventoryIconType" => 4,
        "inventoryItemID" => 5,
        "inventoryTab" => 6,
        "minimapMyPc" => 7,
        "minimapPortalID" => 8,
        "houseMark" => 9,
        "partyCamera" => 10,
        "messenger" => 11,
        "cubeType" => 12,
        _ => 0,
    };

    // ---- the texts -------------------------------------------------------------------------------------------------

    /// <summary>GetGuideText (@0x14195c010): the id's text with the value words replaced; "" without it. After a finger the
    /// sentence names the touch button or the stick where it named a key (TouchWords.GuideShown).</summary>
    public string GetGuideText(uint id)
    {
        var text = Strings?.Text(id) ?? "";
        if (text.Length == 0) return text;
        return Model.Tables.ReservedWords.ReplaceValueWords(Ms2.Formats.World.TouchWords.GuideShown(text, actionCaption ??= name => Model.Keys.ActionName(GuideNames.ActionId(name))), Model.ShownSelfName);
    }

    Func<string, string> actionCaption;

    /// <summary>GetGuideVoice (@0x14195c0e0): the id's voice file; "" without it.</summary>
    public string GetGuideVoice(uint id) => Strings?.Voice(id) ?? "";

    /// <summary>PlayVoice (@0x14195bd90): the voice file of the id plays at Point3::ZERO.</summary>
    void PlayVoice(int textId)
    {
        var voice = GetGuideVoice((uint)textId);
        if (voice.Length != 0) PlayVoiceAt?.Invoke(voice);
    }

    /// <summary>
    /// The text of an id into the tutorial's or the summary's parts (ShowTutorial @0x14195a520 / ShowSummary
    /// @0x14195ab40): every plain part is added as text, every known tag as its key button (the tutorial also has the
    /// direction keys) or icon; a tag that is none of them is dropped, and only the summary answers to a gamepad with
    /// plain text.
    /// </summary>
    void FillText(object target, int textId, bool summary)
    {
        bool gamepad = GamepadState() != 0;
        var text = GetGuideText((uint)textId);
        while (text.Length != 0)
        {
            var part = NextPart(ref text, out bool special);
            if (!special)
            {
                Host.Invoke(target, "addText", part);
                continue;
            }
            var (name, value) = TagNameValue(part);
            if (name == "keyText")
                Host.Invoke(target, "addKeyButton", value);
            else if (summary && name == "icon")
                Host.Invoke(target, "addIcon", value);
            else if (!summary && name == "keyDirection")
                Host.Invoke(target, "addDirectionKey");
            else if (name == "keyAction" || name == "keyActionSub")
                Host.Invoke(target, gamepad && summary ? "addText" : "addKeyButton", KeyOfTag(name, value, summary, gamepad));
        }
    }

    /// <summary>
    /// A keyAction / keyActionSub tag's key name: FUN_141389500's action id through GetActionKeyName
    /// (keytable.cpp:1395). Only the summary on a gamepad shows the gamepad's binding (priority 2) as plain text; a
    /// keyboard takes the main binding (0), and the sub binding (1) of a keyActionSub anywhere else — the arrows and the
    /// tutorial have no gamepad branch.
    /// </summary>
    string KeyOfTag(string name, string value, bool summary, bool gamepad)
    {
        int action = GuideNames.ActionId(value);
        int priority = summary && gamepad ? 2 : name == "keyActionSub" ? 1 : 0;
        int key = Model.Keys.FindKeyByActionAndPriority(action, priority);
        string n = Model.Keys.GetKeyName(key);
        if (string.IsNullOrEmpty(n))
            Log($"guide: blank key cap {name}:{value} action {action} priority {priority} key {key} ({Model.Keys.BindingCount} keys bound)");
        return n;
    }

    /// <summary>
    /// FUN_14195a1d0: the next part of a guide text, out of <paramref name="text"/>: a plain run up to the next "[[",
    /// or the "[[...]]" tag's inside (<paramref name="special"/>). What follows goes back into
    /// <paramref name="text"/>, which is empty at the end.
    /// </summary>
    static string NextPart(ref string text, out bool special)
    {
        special = false;
        if (text.Length < 5) { var all = text; text = ""; return all; }
        int i = text.IndexOf("[[", StringComparison.Ordinal);
        if (i < 0) { var all = text; text = ""; return all; }
        if (i > 0) { var head = text[..i]; text = text[i..]; return head; }
        i = text.IndexOf("]]", StringComparison.Ordinal);
        if (i < 0) { var all = text; text = ""; return all; }
        var inside = text.Substring(2, i - 2);
        text = text[(i + 2)..];
        special = true;
        return inside;
    }

    /// <summary>ParseTagNameValue (@0x14195bc50): the tag split on ":" into exactly two parts; anything else is no name
    /// and no value, so no tag answers to it.</summary>
    static (string Name, string Value) TagNameValue(string tag)
    {
        var parts = tag.Split(':', StringSplitOptions.RemoveEmptyEntries);    // FUN_14025a680 drops empty parts
        return parts.Length == 2 ? (parts[0], parts[1]) : ("", "");
    }

    /// <summary>An arrow the pane keeps (UIGuideEventArrow, uiguideeventarrow.cpp:519): its record, how many actions
    /// hold it, and the per-frame push of its position to the movie (vfunc_1: updateArrow with the place, hideArrow
    /// while the lookup fails).</summary>
    abstract class PaneArrow
    {
        public readonly GuideArrow Arrow;
        public int UseCount = 1;
        /// <summary>The info the movie built the arrow from (addArrow / addTextArrow); a flip builds it again from it.</summary>
        public AsObject Info;
        /// <summary>The arrow's clip in the movie, a text balloon's body and arrow (<see cref="ClipOf"/>), and the movie
        /// entity they were found under.</summary>
        public Ms2.Avm2.Flash.AsDisplayObject Clip, Body, Tip;
        public object ClipRoot;
        /// <summary>The clip's offset from its target (GuideArrow.m_offsetX / m_offsetY, fixed by setData), read once.</summary>
        public double OffX, OffY;
        public bool OffsetKnown;
        /// <summary>The balloon's arrow place in the balloon as setData left it, and the arrow's and body's sizes.</summary>
        public double TipX0, TipY0, TipW, TipH, BodyW, BodyH;
        /// <summary>The clip's drawn box from its origin (an up or left arrow is drawn before it).</summary>
        public double BoundsDX, BoundsDY;
        /// <summary>The target place last pushed (the screen place the movie's update draws at).</summary>
        public double TargetX = -1, TargetY = -1;
        /// <summary>The balloon is on its target's other side (built with the mirrored direction); OwnOff / OwnLen are its
        /// own side's span along the pointing axis, from the target, as last seen there.</summary>
        public bool Flipped;
        public double OwnOff, OwnLen;
        /// <summary>The arrow stands over the folded menu's icon and says to open it (<see cref="ChooseMenuArrow"/>).</summary>
        public bool OpensMenu;
        /// <summary>It stands at the open menu with a finger's words in place of the mouse's.</summary>
        public bool ForFinger;
        /// <summary>The number of the add that made the arrow.</summary>
        public int Order;
        int OwnDirection => OpensMenu ? 2 : Arrow.Direction;
        /// <summary>The direction the movie built the arrow with.</summary>
        public int Direction => Flipped ? GuideBalloonLayout.Mirror(OwnDirection) : OwnDirection;
        protected readonly GuideEventController Pane;
        protected PaneArrow(GuideEventController pane, GuideArrow arrow, int id) { Pane = pane; Arrow = arrow; Id = id; }
        /// <summary>The movie arrow id: the entity id of the add that drew it, or a fresh one when that id was taken.</summary>
        public readonly int Id;
        /// <summary>vfunc_2: the arrow's place on the screen, null while it does not resolve.</summary>
        public abstract (double X, double Y)? Position();
        /// <summary>The movie's updateArrow / hideArrow, done on the found clip itself (GuideArrow.update: visible, then
        /// the target plus the offset; hideArrow: hidden) so a frame allocates nothing; the movie's calls while the clip
        /// is not found.</summary>
        public void Push()
        {
            if (!Pane.Loaded) return;
            var clip = Pane.ClipOf(this);
            bool own = clip != null && OffsetKnown;
            if (Position() is not { } p)
            {
                if (!own) Pane.Host.Invoke("hideArrow", (uint)Id);
                else if (clip.visible) clip.visible = false;
                return;
            }
            TargetX = p.X; TargetY = p.Y;
            if (!own)
            {
                Pane.Host.Invoke("updateArrow", Pane.Host.Obj(("id", (uint)Id), ("x", p.X), ("y", p.Y)));
                if (clip != null && clip.Parent != null)
                {
                    // the offsets are protected fields of the movie's arrow: the update just placed the clip at the
                    // target plus them
                    OffX = clip.x - p.X;
                    OffY = clip.y - p.Y;
                    OffsetKnown = true;
                }
                return;
            }
            clip.visible = true;
            clip.x = p.X + OffX;
            clip.y = p.Y + OffY;
        }
    }

    /// <summary>UIGuideEventArrow's own arrows (@0x14195dd10): a world offset projected to the screen.</summary>
    sealed class PaneWorldArrow : PaneArrow
    {
        public PaneWorldArrow(GuideEventController pane, GuideArrow arrow, int id) : base(pane, arrow, id) { }

        /// <summary>vfunc_2 (@0x14195dee0): FUN_141274f80's gate, then the camera's projection of the offset, at the
        /// UI scale with the pitch shift.</summary>
        public override (double X, double Y)? Position()
        {
            if (Pane.ArrowBlocked?.Invoke() == true) return null;
            return Pane.ProjectWorld?.Invoke(Arrow.Offset);
        }
    }

    /// <summary>
    /// UIGuideEventArrowDialog (@0x14195e040): an arrow at a dialog's control. The kind is customPosType's
    /// (<see cref="ArrowKindOf"/>); a kind's own lookups fail while their dialog is not there, as the client's do.
    /// </summary>
    sealed class PaneDialogArrow : PaneArrow
    {
        readonly GuideDialogArrow dialog;
        public PaneDialogArrow(GuideEventController pane, GuideDialogArrow arrow, int id) : base(pane, arrow, id)
        {
            dialog = arrow;
            AtMenu = ArrowKindOf(arrow.PosKind) == 0 && (arrow.DialogId == GameMenuId || string.Equals(arrow.DialogName, "GameMenuDialog", StringComparison.OrdinalIgnoreCase));
        }

        const int GameMenuId = 0x4e28;
        /// <summary>The arrow points at the game menu or one of its entries.</summary>
        public readonly bool AtMenu;
        /// <summary>A group's button ("open the menu") stands two names deep, an entry's button three.</summary>
        bool AtGroup => dialog.ChildPath.Count == 2;
        /// <summary>The arrow is the earlier step of the two.</summary>
        public bool IsBefore(PaneDialogArrow other) => AtGroup != other.AtGroup ? AtGroup : Order < other.Order;

        public override (double X, double Y)? Position() =>
            !AtMenu || !Pane.oneMenuArrow ? OwnPosition() : ReferenceEquals(Pane.menuArrow, this) ? Pane.menuPlace : null;

        /// <summary>vfunc_2 (@0x14195e0e0, uiguideeventarrow.cpp:566-591): the gates, then the kind's place plus the offset.</summary>
        public (double X, double Y)? OwnPosition()
        {
            if (Pane.TargetAway?.Invoke(dialog) == true) return null;
            if (Pane.DialogArrowBlocked?.Invoke() == true) return null;
            if (!DialogGates.FocusSceneAllows(dialog.FocusDialogs, Pane.TopDialogName)) return null;
            var kind = ArrowKindOf(dialog.PosKind);
            var p = kind switch
            {
                0 => TargetPosition(),
                1 => SkillSlotPosition(),
                >= 2 and <= 5 => InventoryItemPosition(kind),
                6 => InventoryTabPosition(),
                7 or 8 => Pane.MinimapMarkerPos?.Invoke(kind, dialog.PosValue),
                9 => HouseMarkPosition(),
                10 => Pane.PartyCameraPos?.Invoke(),
                11 => MessengerTargetPosition(),
                12 => dialog.ChildIndex != -1 ? Pane.CubeTypeRowPos?.Invoke(dialog.ChildIndex) : null,
                _ => null,
            };
            if (p == null) return null;
            if (AtMenu && Pane.foldedMenu != null) return p;       // the offset is from an entry's corner, not from the icon
            double size = AtMenu ? menuScale : 1;
            return (p.Value.X + dialog.Offset.X * size, p.Value.Y + dialog.Offset.Y * size);
        }

        /// <summary>Ours: how much larger the touch controls draw the menu entry of the last <see cref="GameMenuPathPosition"/>; the
        /// arrow's offset, from the entry's corner to its edge, grows with it.</summary>
        double menuScale = 1;

        /// <summary>GetHouseMarkPosition (@0x14195f270, uiguideeventarrow.cpp:819-834): FUN_141274f80 gate first, then the mark's projected stage point.</summary>
        (double X, double Y)? HouseMarkPosition()
        {
            if (Pane.ArrowBlocked?.Invoke() == true) return null;
            return Pane.HouseMarkPos?.Invoke(dialog.PosValue);
        }

        /// <summary>GetMessengerTargetPosition (@0x14195f530, uiguideeventarrow.cpp:851-860): element path walk over the first messenger window.</summary>
        (double X, double Y)? MessengerTargetPosition()
        {
            var root = Pane.MessengerFirstWindow?.Invoke();
            return root != null ? ElementPathPosition(root) : null;
        }

        /// <summary>GetTargetPosition (@0x14195e320): the dialog by id, else by name; the game menu takes its own path
        /// resolution, any other dialog the element path.</summary>
        (double X, double Y)? TargetPosition()
        {
            var d = dialog.DialogId != 0 ? Pane.DialogOfId?.Invoke(dialog.DialogId) : null;
            d ??= Pane.DialogOfName?.Invoke(dialog.DialogName);
            var root = d?.Root;
            if (root == null) return null;
            // dynamic_cast&lt;UIGameMenuDialog*&gt;: the type name the port's registry matches
            if (string.Equals(d.TypeName, "GameMenuDialog", StringComparison.OrdinalIgnoreCase))
                return GameMenuPathPosition(root);
            return ElementPathPosition(root);
        }

        /// <summary>The dialog's movie root (GuideUIById / GuideUIByName, uiguideeventarrow.cpp:629-647).</summary>
        GuideNode DialogRoot()
        {
            var d = dialog.DialogId != 0 ? Pane.DialogOfId?.Invoke(dialog.DialogId) : null;
            d ??= Pane.DialogOfName?.Invoke(dialog.DialogName);
            return d?.Root;
        }

        /// <summary>
        /// GetElementPathPosition (@0x14195f870): the dialog root's place plus every named child's, the last one's
        /// half width to its right; a missing or invisible child fails.
        /// </summary>
        (double X, double Y)? ElementPathPosition(GuideNode root)
        {
            var (x, y, _) = root.Position;
            GuideNode last = null;
            var cur = root;
            var path = dialog.ChildPath;
            for (int i = 0; i < path.Count; i++)   // by index: the list's enumerator would be boxed every frame
            {
                var name = path[i];
                cur = cur.Child(name);
                if (cur == null || !cur.Visible) return null;
                var p = cur.Position;
                x += p.X; y += p.Y;
                last = cur;
            }
            if (last != null) x += last.WidthCeil / 2;
            return (x, y);
        }

        /// <summary>
        /// GetGameMenuPathPosition (@0x14195fc40): the walk of <see cref="ElementPathPosition"/> whose element the
        /// menu table moved resolves through the movie's getChildObjectPos instead — the shown entry's place and half
        /// width — and the walk ends there; the last plain element's half width is still added after it (:929-942).
        /// </summary>
        (double X, double Y)? GameMenuPathPosition(GuideNode root)
        {
            if (Pane.foldedMenu is { } folded) return folded;
            var (x, y, _) = root.Position;
            menuScale = 1;
            double inside = 1;      // the size of what cur stands in (ours: 1 but for the touch controls)
            GuideNode last = null;
            var cur = root;
            var path = dialog.ChildPath;
            for (int i = 0; i < path.Count; i++)   // by index: the list's enumerator would be boxed every frame
            {
                var name = path[i];
                if (Pane.GameMenuChildPos?.Invoke(name, cur) is { } moved)
                {
                    if (moved.Fail) return null;        // the movie's answer was no object (:920-921)
                    x += moved.X + moved.HalfWidth;
                    y += moved.Y;
                    menuScale = 1;                      // a list keeps the client's size
                    break;                              // the walk ends at the moved entry (:929)
                }
                inside = menuScale;
                cur = cur.Child(name);
                if (cur == null || !cur.Visible) return null;
                var p = cur.Position;
                x += p.X * inside; y += p.Y * inside;
                menuScale *= cur.Scale;
                last = cur;
            }
            if (last != null) x += last.WidthCeil / 2 * inside;
            return (x, y);
        }

        /// <summary>
        /// GetSkillSlotPosition (@0x14195e3f0, uiguideeventarrow.cpp:677-700): MainPlayerInfo's root plus the quick
        /// slot's grid place — the slot's range base, slot % 4 * 0x44 + 0x20, then +57 / +103. The skill's slot is
        /// CKeyTable::FindQuickSlotBySkillAndItemUid(m_param, 0).
        /// </summary>
        (double X, double Y)? SkillSlotPosition()
        {
            // GuideUIByName2("MainPlayerInfo"), the by-name lookup the port's registry answers
            var root = Pane.DialogOfName?.Invoke("MainPlayerInfo")?.Root;
            if (root == null) return null;
            int slot = Pane.SkillQuickSlot?.Invoke(dialog.PosValue) ?? -1;
            if (slot == -1) return null;
            if (Pane.TouchSlotPos?.Invoke(slot) is { } touch) return touch;
            double baseX, baseY;
            if (slot >= 0 && slot <= 3) { baseX = -88; baseY = -68; }
            else if (slot > 3 && slot <= 7) { baseX = -68; baseY = 0; }
            else if (slot > 7 && slot <= 11) { baseX = 380; baseY = -68; }
            else { baseX = 400; baseY = 0; }
            baseX += slot % 4 * 0x44 + 0x20;
            var (x, y, _) = root.Position;
            return (x + baseX + 57, y + baseY + 103);
        }

        /// <summary>
        /// GetInventoryItemPosition (@0x14195e6e0, uiguideeventarrow.cpp:717-752): the inventory movie's root plus the
        /// first valid item of the selected tab the kind matches — its slot must fall in the scroll page's window
        /// (start = page * 6, end = (page + 6) * 6; a match outside it fails the lookup, the client does not look
        /// further), col * 0x3f + 17 and row * 0x3e + 99.
        /// </summary>
        (double X, double Y)? InventoryItemPosition(int kind)
        {
            var root = InventoryRoot();
            if (root == null || Pane.InventoryOf?.Invoke() is not { } inv) return null;
            foreach (var item in inv.Items)
            {
                if (!item.Valid) continue;                                   // CItem::FUN_140528980
                if (!ItemMatchesKind(item, kind)) continue;                 // IsItemMatchingKind @0x14195f600
                int start = inv.ScrollPage * 6;
                if (item.Slot < start || item.Slot >= start + 6 * 6) return null;
                int col = (item.Slot - start) % 6 + 1;
                int row = (item.Slot - start) / 6;
                var (x, y, _) = root.Position;
                return (x + col * 0x3f + 17, y + row * 0x3e + 99);
            }
            return null;
        }

        /// <summary>IsItemMatchingKind (@0x14195f600): kind 2 a cube mesh item without a UGC id, 3 the data's type,
        /// 4 the data's icon code, 5 the item id.</summary>
        bool ItemMatchesKind(GuideInventoryItem item, int kind) => kind switch
        {
            2 => item.CubeMesh && !item.UgcId,
            3 => item.Type == dialog.PosValue,
            4 => item.IconCode == dialog.PosValue,
            5 => item.ItemId == dialog.PosValue,
            _ => false,
        };

        /// <summary>GetInventoryTabPosition (@0x14195ead0, uiguideeventarrow.cpp:755-778): the inventory movie's root
        /// plus the tab bar's and its button's places of the path's tab name (FindTabIndexByName + GetButtonAt, an
        /// empty path fails as the client's does).</summary>
        (double X, double Y)? InventoryTabPosition()
        {
            var root = InventoryRoot();
            if (root == null || dialog.ChildPath.Count == 0) return null;
            var place = Pane.InventoryTabOf?.Invoke(dialog.ChildPath[0]);
            if (place == null) return null;
            var (x, y, _) = root.Position;
            var p = place.Value;
            return (x + p.TabsX + p.ButtonX, y + p.TabsY + p.ButtonY);
        }

        /// <summary>Unk_BreakDialog&lt;UIInventoryDialog&gt;(0x4e2d) — the inventory dialog by its id, whose movie root
        /// the item and tab arrows sum from.</summary>
        GuideNode InventoryRoot() => Pane.DialogOfId?.Invoke(0x4e2d)?.Root;
    }
}
