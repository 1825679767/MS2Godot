using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// The movie's calls the cut scene cinematic pane makes (uicutscenecinematic.cpp: InvokeSetCinematic, InvokeSetOpening,
/// InvokeSetIntro, the Invoke("setScript"/"hideScript"/"setSkip"/"setCaption") calls and Close's "hideScript", "hideDirect" and
/// gotoAndPlay("_out")). <see cref="CutSceneCinematicController"/> is the one that runs them on the movie.
/// </summary>
public interface ICinematicPane
{
    /// <summary>The movie's entity is there (m_30).</summary>
    bool Loaded { get; }
    /// <summary>InvokeSetCinematic (:143): setCinematic(id, text).</summary>
    void SetCinematic(int id, string text);
    /// <summary>InvokeSetOpening: setOpening(text, bool).</summary>
    void SetOpening(string text, bool isOpening);
    /// <summary>InvokeSetIntro: setIntro(text).</summary>
    void SetIntro(string text);
    /// <summary>SetScript (FUN_141908750's call): setScript(name, text, illust, align).</summary>
    void SetScript(string name, string text, string illust, int align);
    void HideScript();
    /// <summary>FUN_1419080b0: hideScript, hideDirect, then "_out" on the background and the document.</summary>
    void Close();
    /// <summary>FUN_141907d60's invoke: setSkip(state != 0, key, label) with m_skip visible when the state is not 0.</summary>
    void SetSkip(bool on, string key, string label, bool skipVisible);
    /// <summary>m_spSkip->SetVisible (SkipCinematic hides it once skipped).</summary>
    void SetSkipVisible(bool visible);
    /// <summary>OnPacketSetCaption (:727): setCaption(obj) with the translated texts.</summary>
    void SetCaption(CinematicPacket.Caption caption, string text1, string text2);
}

/// <summary>
/// The cut scene cinematic pane's state (UICutSceneCinematic, ui id 0x4e52, uicutscenecinematic.cpp) as the Cinematic
/// packet drives it. KeyMode (OnPacketKeyMode @0x141909700) sets the cinematic key group: on is sub scene 0x6200041 (and ends an NPC
/// talk first, SendNpcTalkMode0), off is the field's 0x620001d (SetCinematicKeyMode @0x141908040). Start (StartCinematic
/// @0x141907f80) does nothing for id 0, else sets mode 1, the id and the translated text. Close (FUN_1419080b0) hides the script and
/// the direct pane.
/// Types 4 to 12 keep the pane's own lists as the client does: SetSkip (FUN_14190a4c0) sets the skip state to its kind and the
/// message, ResetSkip (@0x14190afb0) empties the talks and the message and sets the state 0, Talk (FUN_141909880) queues a line
/// unless its translated text is empty, ClearTalks empties the queue, BalloonTalk (FUN_141909eb0) queues a line in its object's
/// group (made on first use) unless its text is empty, ClearBalloonGroup (@0x14190a400) empties a group's lines, Opening and
/// Intro (@0x14190ac70, @0x14190aee0) set mode 2 or 3 and the text and turn the key group on when it is off.
/// The pane runs by <see cref="Update"/> (UICutSceneCinematic::vfunc_15): <c>FUN_141908750</c> plays the talk queue (a line stays
/// up for its duration, the longer of the packet's and the voice's), <c>UpdateBalloons</c> starts each balloon line when its delay
/// has passed and hides it at its end. The skip prompt (RequestSkip :450, SkipCinematic) sends the Trigger of
/// <see cref="CinematicSkipTrigger"/> when the player confirms.
/// The key group holds the move channel of the key input layers (<see cref="KeyLayer"/>, <see cref="SetCinematicKeyMode"/>).
/// The voices are the host's: <see cref="SoundLength"/> (FindTriggerVoice / GetSoundLength) sets how long a talk lasts and whether
/// its voice plays, <see cref="PlayVoice"/> plays a talk's or a balloon's and <see cref="StopVoice"/> stops the talk's at its end.
/// Entering the cinematic sub-scene (UISceneGameCinematicCutScene::vfunc_48 @0x141ac9520, uiscenegame.cpp:774-786) zeroes
/// the local player's velocity (<see cref="StopPlayer"/>: <c>pPlayer-&gt;vfunc_22(ZERO)</c>), locks the move key channel
/// (<see cref="KeyLayer"/>), and clears world interactability (<see cref="WorldInteractable"/>: <c>WorldService::FUN_141bd3c00</c>);
/// leaving (vfunc_49 @0x141ac9620, :789-797) restores both. <see cref="SkipCinematic"/> resets the active action key
/// (<see cref="ResetActionKey"/>: <c>ActionKeyManager::FUN_1409536d0</c>, uicutscenecinematic.cpp:486-487) and posts
/// <see cref="Skipped"/> (<c>NotifyCutSceneCinematicSkip</c>).
/// </summary>
public sealed class CutSceneCinematic
{
    public bool KeyMode { get; private set; }
    public int Id { get; private set; }
    public string Text { get; private set; }
    /// <summary>Between a start and a close: the script and direct panes show (the client keeps the id and text after the close).</summary>
    public bool IsShowing { get; private set; }
    /// <summary>The client's m_nMode: 0 none, 1 cinematic, 2 opening, 3 intro.</summary>
    public int Mode { get; private set; }
    public bool IsOpening { get; private set; }
    /// <summary>The client's m_nSkipState: 0 no skip prompt, else the kind of the last SetSkip.</summary>
    public int SkipState { get; private set; }
    public string SkipMessage { get; private set; } = "";
    /// <summary>The talk lines still to come (the client's m_talks); the line on show is <see cref="CurrentTalk"/>.</summary>
    public List<CinematicPacket.Talk> Talks { get; } = new();
    /// <summary>The balloon lines still to come of each object (the client's m_groups).</summary>
    public Dictionary<int, List<CinematicPacket.BalloonTalk>> BalloonGroups { get; } = new();

    // ---- the pane and what it reads from the game -----------------------------------------------------------------------

    /// <summary>The movie; null before it loads (the state still follows the packets, the invokes are skipped).</summary>
    public ICinematicPane Pane;
    /// <summary>TranslateScriptText (uicutscenecinematic.cpp): "$key$" words of the trigger strings and the reserved words.</summary>
    public Func<string, string> Translate = s => s;
    /// <summary>The pane's clock in ms (GetTickCount64 of its Update).</summary>
    public Func<long> Clock = () => Environment.TickCount64;
    /// <summary>FindTriggerVoice + GetSoundLength (FUN_141909880, uicutscenecinematic.cpp:622-636): the length in ms of the voice named
    /// by the sound key for the local player's gender and job group, 0 when there is none (no local player, no voice, no tag).</summary>
    public Func<string, int> SoundLength = _ => 0;
    /// <summary>A raw BalloonTalk's text (FUN_141909eb0, uicutscenecinematic.cpp:672-675): CServerString's text filter, the npc AI group
    /// (m_npcAi, stringNpcAi.xml) and its GetString (@0x14087ede0): a "$key$" text is the group's text, else "NO KEY : $key$"; any other
    /// text stays as it is. The Maple2 server sends raw lines for an npc AI's say node.</summary>
    public Func<string, string> TextFilter = s => s;
    /// <summary>CEffectService::PlayTriggerVoice of a talk or balloon line's sound key: the play's id (m_nVoice for a talk), 0 when nothing plays.</summary>
    public Func<string, int> PlayVoice = _ => 0;
    /// <summary>CEffectService::FUN_1411a6060 on the talk's voice id: the talk's end and ClearTalks stop it.</summary>
    public Action<int> StopVoice = _ => { };
    /// <summary>The talk's speaker of an npc id (FUN_141908750's FUN_1401aa6a0); <see cref="SpeakFrom"/> sets it.</summary>
    public Func<int, string> NpcName = _ => "";
    /// <summary>The talk's illustration path of the packet's name (FUN_140cc2c70, the client's wide form of it); <see cref="SpeakFrom"/> sets it.</summary>
    public Func<string, string> IllustPath = s => s;
    /// <summary>UICutSceneCinematic::Update's talk (uicutscenecinematic.cpp:413): the speaker is FUN_1401aa6a0 (the npc's title and
    /// name, <see cref="GameTables.NpcNameWithTitle"/>) and the portrait FUN_140cc2c70 (<see cref="TalkIllustPath"/> over the
    /// CommonResource ILLUST_PATH), no existence check.</summary>
    public void SpeakFrom(GameTables t)
    {
        NpcName = t.NpcNameWithTitle;
        IllustPath = name => TalkIllustPath(t.CommonResource("ILLUST_PATH"), name);
    }
    /// <summary>FUN_140cc2c70 (@0x140cc2c70, commonresource.cpp:58): the full path of an illustration, the CommonResource ILLUST_PATH
    /// + name + ".dds"; "" for no name. The cinematic's talk passes it on without looking for the file (uicutscenecinematic.cpp:413).</summary>
    public static string TalkIllustPath(string illustPath, string name) => string.IsNullOrEmpty(name) ? "" : illustPath + name + ".dds";
    /// <summary>The local player's name, or null when there is no local player (a talk of npc 0 is then not shown).</summary>
    public Func<string> PlayerName = () => null;
    /// <summary>The trigger the skip sends (UICutSceneCinematic::SendTrigger @0x141909230); called only for skip state 1 or 2.</summary>
    public Action SendTrigger = () => { };
    /// <summary>The skip confirm box (RequestSkip :476, text key s_cutscene_skip_msg_{message}); the callback gets the button, 0 for yes.</summary>
    public Action<string, Action<int>> ShowSkipBox = (_, _) => { };
    /// <summary>The balloon of an object (FUN_141bd1200, the PC or NPC with that object id): true when the object is there and its
    /// scene root is not culled.</summary>
    public Func<int, bool> BalloonActorReady = _ => false;
    /// <summary>The actor's balloon shows the text (SetText, Keep, the HUD entity, vfunc_2).</summary>
    public Action<int, string> ShowBalloon = (_, _) => { };
    /// <summary>The actor's balloon stops (vfunc_3).</summary>
    public Action<int> HideBalloon = _ => { };
    /// <summary>SetCinematicKeyMode's scene change (0x6200041 on, 0x620001d off).</summary>
    public event Action<bool> KeyModeChanged;
    /// <summary>The shell's depth layers: the cinematic sub scene hides the field's layers (UISceneGamePlay::vfunc_49) while it is
    /// current, and the way back shows them (vfunc_48). Null: no layers to change.</summary>
    public MovieLayers Layers;
    /// <summary>NotifyCutSceneCinematicSkip, posted by SkipCinematic.</summary>
    public event Action Skipped;
    /// <summary>UISceneGameCinematicCutScene::vfunc_48 (uiscenegame.cpp:778): <c>pPlayer-&gt;vfunc_22(ZERO)</c>, zeroes the local player's velocity on entering the cinematic sub-scene.</summary>
    public Action StopPlayer;
    /// <summary>UICutSceneCinematic::SkipCinematic (uicutscenecinematic.cpp:486-487): <c>ActionKeyManager::FUN_1409536d0()</c>.</summary>
    public Action ResetActionKey;

    // ---- the talk queue and the balloons' groups --------------------------------------------------------------------------

    /// <summary>The line on show (FUN_141908750's current talk), or null.</summary>
    public CinematicPacket.Talk CurrentTalk { get; private set; }
    long talkEnd;
    string currentSound = "";
    int talkVoice;      // m_nVoice
    bool skipped;
    string skipKey = "", skipLabel = "";

    sealed class Line
    {
        public CinematicPacket.BalloonTalk Packet;
        public long Start, End;
        public string Sound = "";
    }

    sealed class Group
    {
        public readonly List<Line> Lines = new();
        public bool Shown;
        public long Hide;
    }

    readonly Dictionary<int, Group> groups = new();

    /// <summary>The sound key of a text: the "$...$" word without its marks (FUN_14016a600, StripDollar).</summary>
    static string Stripped(string text) => text.Length >= 2 && text[0] == '$' && text[^1] == '$' ? text.Replace("$", "") : text;

    /// <summary>How many packets were applied: the HUD makes the pane (the client's entity) on the first one.</summary>
    public int Packets { get; private set; }

    public void Apply(CinematicPacket p)
    {
        Packets++;
        switch (p)
        {
            case CinematicPacket.KeyMode k: SetCinematicKeyMode(k.On); break;
            case CinematicPacket.Start s:
                StartCinematic(s.Id, s.Text);
                break;
            case CinematicPacket.Close:
                IsShowing = false;
                Mode = 0;          // a closed cinematic is not replayed when the pane loads later
                Pane?.Close();
                break;
            case CinematicPacket.SetSkip k:
                SkipMessage = k.Message;
                SetSkipState(k.Kind, SkipKey, k.Kind switch { 2 => "$s_cutscene_skip_state", 1 => "$s_cutscene_skip_scene", _ => "" });
                break;
            case CinematicPacket.ResetSkip:
                Talks.Clear(); SkipMessage = "";
                SetSkipState(0, "", "");
                break;
            case CinematicPacket.Talk t:
                if (Translate(t.Script).Length != 0) Talks.Add(t);
                break;
            case CinematicPacket.ClearTalks: ClearTalks(); break;
            case CinematicPacket.BalloonTalk b: AddBalloon(b); break;
            case CinematicPacket.ClearBalloonGroup g: ClearBalloonGroup(g.ObjectId); break;
            case CinematicPacket.Caption c:
                if (Pane is not { Loaded: true }) break;        // OnPacketSetCaption returns without the movie's entity (:~735)
                var caption = Stripped(c.Text2);
                Pane.SetCaption(c, Translate(c.Text1), Translate(c.Text2));
                if (caption.Length != 0) PlayVoice(caption);
                break;
            case CinematicPacket.Opening o:
                Mode = 2; Text = Translate(o.Text); IsOpening = o.IsOpening;
                Pane?.SetOpening(Text, o.IsOpening);
                if (!KeyMode) SetCinematicKeyMode(true);
                if (Stripped(o.Text) is { Length: > 0 } sound) PlayVoice(sound);
                break;
            case CinematicPacket.Intro i:
                Mode = 3; Text = Translate(i.Text);
                Pane?.SetIntro(Text);
                if (!KeyMode) SetCinematicKeyMode(true);
                break;
        }
    }

    /// <summary>StartCinematic (@0x141907f80, uicutscenecinematic.cpp:259-269): nothing for id 0, else mode 1, the id and the
    /// translated text, and setCinematic on the movie. OnPacketStartCinematic and the telescope (interactobject.cpp:983) call it.</summary>
    public void StartCinematic(int id, string text)
    {
        if (id == 0) return;
        Mode = 1; Id = id; Text = Translate(text ?? ""); IsShowing = true;
        Pane?.SetCinematic(Id, Text);
    }

    /// <summary>FUN_141907d60 (@0x141907d60, uicutscenecinematic.cpp:241-255), the skip prompt's state, key and label, called
    /// from outside the packets: the telescope's state 3 with its key cap and description (interactobject.cpp:984). A state
    /// other than 1 or 2 sends no trigger when skipped (<see cref="SkipCinematic"/>).</summary>
    public void SetSkip(int state, string key, string label) => SetSkipState(state, key ?? "", label ?? "");

    /// <summary>GFxSceneService::SetSubScene called outside the pane (the telescope, interactobject.cpp:975 and :1015): the
    /// cinematic sub scene 0x6200041 is the one the pane shows in and takes the keys in (the key group on); any other id
    /// leaves it. The pane's own SetCinematicKeyMode also ends an NPC talk first; this call does not.</summary>
    public void SetSubScene(int id)
    {
        bool on = id == CinematicSubScene;
        if (on == KeyMode) return;
        ChangeSubScene(on);
    }

    /// <summary>The cinematic sub scene (UISceneGameCinematicCutScene).</summary>
    public const int CinematicSubScene = 0x6200041;

    /// <summary>The pane's movie is wanted: it is loaded only in the cinematic sub scene (vfunc_2 @0x1419075c0 loads it as the
    /// sub scene is entered, uiservice.cpp:846; vfunc_3 unloads it as it is left, :904). Out of it the packets keep the state only.</summary>
    public bool Wanted => KeyMode;

    /// <summary>The key layer of the cinematic sub scene (UISceneGameCinematicCutScene::vfunc_65, 0x4e58): its vfunc_48
    /// (@0x141ac9520, uiscenegame.cpp:774-786) takes the move channel for it, FUN_141901390(0, 0x4e58), and its vfunc_49
    /// (@0x141ac9620, :789-797) gives it back, FUN_141901390(1, 0x4e58).</summary>
    public const int KeyLayer = 0x4e58;

    /// <summary>UITalkManager::GetTalking: an npc talk is open.</summary>
    public Func<bool> Talking = () => false;
    /// <summary>UITalkManager::SendNpcTalkMode0 (@0x141b1feb0): the talk ends (NpcTalk 0, the talk window closes).</summary>
    public Action EndTalk = () => { };

    /// <summary>SetCinematicKeyMode (@0x141908040, uicutscenecinematic.cpp:273-285): on ends an open npc talk first
    /// (SendNpcTalkMode0), then SetSubScene(0x6200041); off is SetSubScene(0x620001d). The KeyMode, Opening and Intro packets
    /// and the Shift+Esc end come here (:228, :586, :771, :785); the telescope and the guide's camera sequence call
    /// GFxSceneService::SetSubScene themselves (<see cref="SetSubScene"/>), which ends no talk. SetSubScene to the sub scene in
    /// force does nothing (@0x1422b9fd0, gfxsceneservice.cpp:127-128), so a second off leaves the pane's state alone: its vfunc_3
    /// runs once, as the sub scene is left.</summary>
    void SetCinematicKeyMode(bool on)
    {
        if (on && Talking()) EndTalk();
        if (on != KeyMode) ChangeSubScene(on);
    }

    /// <summary>GFxSceneService::SetSubScene(0x6200041 / 0x620001d): the sub scene change holds or gives back the
    /// move channel (state flag 0x20 on the own pc: no move, jump, cast or pickup key, no click move), whichever path
    /// turns the group on or off (the KeyMode, Opening and Intro packets, the telescope, the guide's camera sequence, Shift+Esc,
    /// the field's unload).</summary>
    void ChangeSubScene(bool on)
    {
        KeyMode = on;
        if (on) StopPlayer?.Invoke();   // UISceneGameCinematicCutScene::vfunc_48 (uiscenegame.cpp:778): pPlayer->vfunc_22(ZERO)
        if (!on) { BoxOverCutScene(false); LeaveSubScene(); }      // the skip box is no longer drawn over the sub scene's hidden layers
        KeyInput.Move(!on, KeyLayer);
        // WorldService::FUN_141bd3c00(false/true) (uiscenegame.cpp:780,793 -> worldservice_1.cpp:7169-7178 ->
        // GameObject::vfunc_47 gameobject.cpp:966-972) toggles CMeshUpdateGate frame-skipping (/EnableSkipFrame,
        // usercommandcli.cpp:1164-1168); the field's far gate (OffscreenAnimation) reads MovieLayers.InCutScene, which
        // Layers.EnterCutScene / LeaveCutScene below set.
        if (on) Layers?.EnterCutScene(); else Layers?.LeaveCutScene();   // GitHub issue #61: the HUD hides in the sub scene
        KeyModeChanged?.Invoke(on);
    }

    /// <summary>
    /// The pane leaves with the sub scene: CUIService::FUN_141adad20(0x6200041) (uiservice.cpp:902-904) calls FUN_141add0b0(0x4e52),
    /// the pane's vfunc_3 (@0x141907630, uicutscenecinematic.cpp:152-167): the skip state, key, label and message are emptied
    /// unless the state is 1 (a scene skip stays for the next load's replay), the cinematic id, the opening flag and the text are
    /// emptied, not skipped, and the movie unloads (FUN_1422dc080 -> UISwfEntity::Unload -> vfunc_26 @0x141907b20, :204-205: the
    /// mode 0). The next sub scene loads the movie anew (vfunc_2 @0x1419075c0, LoadSwf), whose OnLoadComplete then replays no
    /// mode: a fade, cut or opening background of this one does not come back over the next one.
    /// </summary>
    void LeaveSubScene()
    {
        if (SkipState != 1) { SkipState = 0; skipKey = ""; skipLabel = ""; SkipMessage = ""; }
        Id = 0; IsOpening = false; Text = ""; skipped = false;
        Mode = 0;
        IsShowing = false;
    }

    /// <summary>The field's unload in the cinematic sub scene: WorldService::FUN_141bbc580 calls the scene's vfunc_54
    /// (worldservice_1.cpp:10119), which UISceneGameCinematicCutScene answers with SetSubScene(0x620001d) (uiscenegame.cpp:804):
    /// the key group goes off, and the pane with it (<see cref="LeaveSubScene"/>).</summary>
    public void FieldUnloaded()
    {
        if (KeyMode) ChangeSubScene(false);
    }

    // ---- skip ---------------------------------------------------------------------------------------------------------

    /// <summary>FUN_141907d60 (:~160): the state, key and label; not skipped yet; the prompt shows for a state other than 0.</summary>
    void SetSkipState(int state, string key, string label)
    {
        SkipState = state; skipKey = key; skipLabel = label; skipped = false;
        Pane?.SetSkip(state != 0, key, label, state != 0);
    }

    /// <summary>The skip key cap of the packet's prompt and the load's replay (:192-194, :719-721): "$s_cutscene_skip_key", or
    /// with the game pad option on the pad's cancel key (<see cref="KeyTable.SkipKeyCap"/>).</summary>
    static string SkipKey => KeyTable.Game?.SkipKeyCap("$s_cutscene_skip_key") ?? "$s_cutscene_skip_key";

    /// <summary>The loading screen's fade-in is over. NotifyFadeInComplete is posted by the field's own sub scene only
    /// (UISceneGamePlay::vfunc_58, uiscenegame.cpp:1161; the fade's end goes to the sub scene that is up, UISceneEntity::vfunc_58), so
    /// a cut scene that already took the screen keeps its skip, and any other skip left from the field before goes.</summary>
    public void OnFadeInComplete()
    {
        if (!KeyMode) ResetSkipState();
    }

    /// <summary>NotifyFadeInComplete: ResetSkipState, the state, key, label and message all zero.</summary>
    public void ResetSkipState()
    {
        SkipState = 0; skipKey = ""; skipLabel = ""; SkipMessage = "";
    }

    /// <summary>OnLoadComplete's replay (@0x141907720, :175-197): the pane's invokes for the mode in force, then the skip prompt
    /// again with the key "$s_cutscene_skip_key". The client's pane loads as the cinematic sub scene first shows it
    /// (CUIService FUN_141add040(0x4e52), uiservice.cpp:846), before any caller's FUN_141907d60; here the movie loads later,
    /// so a key set from outside the packets before the load (the telescope's key cap) is the one shown, as in the client.</summary>
    public void Replay()
    {
        if (Pane == null) return;
        switch (Mode)
        {
            case 1: if (Text != null) Pane.SetCinematic(Id, Text); break;
            case 2: Pane.SetOpening(Text ?? "", IsOpening); break;
            case 3: Pane.SetIntro(Text ?? ""); break;
        }
        Pane.SetSkip(SkipState != 0, skipKey.Length != 0 ? skipKey : SkipKey, skipLabel, SkipState != 0);
    }

    /// <summary>RequestSkip (:450): nothing without a prompt or once skipped; a message asks first (OnSkipMsgBox skips on yes).</summary>
    public void RequestSkip()
    {
        if (SkipState == 0 || skipped) return;
        if (SkipMessage.Length != 0)
        {
            BoxOverCutScene(true);
            ShowSkipBox($"s_cutscene_skip_msg_{SkipMessage}", result => { BoxOverCutScene(false); if (result == 0) SkipCinematic(); });
            return;
        }
        SkipCinematic();
    }

    /// <summary>GitHub issue #65, the cinematic's side: RequestSkip asks its box (FUN_140d74090) in the cut scene sub scene
    /// (0x6200041), whose layer set hides the box's own layer (25, UISceneGamePlay::vfunc_49 @0x141aca0d0), so in the client the
    /// box takes the keys without being drawn. Here it is drawn in the cut scene layer until it is answered or the sub scene is
    /// left (<see cref="MessageBoxController.DrawOverCutScene"/>).</summary>
    void BoxOverCutScene(bool on) => MessageBoxQueue.Layer?.DrawOverCutScene(this, on);

    /// <summary>SkipCinematic (@0x141909100, uicutscenecinematic.cpp:482-494): the Trigger packet (only for skip state 1 or 2),
    /// the local player's active action-key reset (FUN_1409536d0), NotifyCutSceneCinematicSkip, and the prompt goes.</summary>
    public void SkipCinematic()
    {
        if (SkipState is 1 or 2) SendTrigger();
        ResetActionKey?.Invoke();
        Skipped?.Invoke();
        skipped = true;
        Pane?.SetSkipVisible(false);
    }

    /// <summary>Esc at the pane (UICutSceneCinematic vfunc_13, @0x141907c80, uicutscenecinematic.cpp:221-237): with the
    /// Develop feature (CFeatureManager 2) on, Shift+Esc ends the cinematic; otherwise Esc, Shift or not, asks to skip
    /// (RequestSkip), so the skip notify goes out. The dialogs' key pass calls a dialog's vfunc_13 only while its root clip is
    /// shown (vfunc_9, uiswfentitymanager.cpp:319; uiswfentity.h:46), and the pane is shown only in the cinematic sub scene,
    /// that is with the key group on. True when the pane took the key.</summary>
    public bool KeyEscape(bool shift, bool develop)
    {
        if (!KeyMode) return false;
        if (shift && develop) ForceEnd(); else RequestSkip();
        return true;
    }

    /// <summary>The key handler's Shift+Esc with the Develop feature (vfunc_13): the trigger, the key group off, the pane
    /// closed (FUN_1419080b0). It posts no skip notify (only SkipCinematic does, :1109-1120), so a telescope's view stays.</summary>
    public void ForceEnd()
    {
        if (SkipState is 1 or 2) SendTrigger();    // UICutSceneCinematic::SendTrigger gates on the skip state (uicutscenecinematic.cpp:495-503)
        SetCinematicKeyMode(false);
        IsShowing = false;
        Pane?.Close();
    }

    // ---- talks ------------------------------------------------------------------------------------------------------

    /// <summary>UICutSceneCinematic::ClearTalks (@0x141908690, uicutscenecinematic.cpp:359-370): the shown line hidden, the queued
    /// ones dropped and the talk's voice stopped. From the server's clear packet and from a field's unload (uiservice.cpp:1329).</summary>
    public void ClearTalks()
    {
        Pane?.HideScript();
        Talks.Clear();
        CurrentTalk = null;
        talkEnd = 0;
        currentSound = "";
        StopTalkVoice();
    }

    /// <summary>ClearTalks and the talk's end (uicutscenecinematic.cpp:365-369, :391-395): the talk's voice stops, m_nVoice = 0.</summary>
    void StopTalkVoice()
    {
        if (talkVoice == 0) return;
        StopVoice(talkVoice);
        talkVoice = 0;
    }

    /// <summary>FUN_141908750 (the talk half of Update): the current line stays until its end, then the next one comes. Nothing
    /// moves without the movie's entity (m_30, uicutscenecinematic.cpp:384): out of the sub scene the pane is unloaded, and the
    /// lines wait for its next load (CUIService FUN_141aec760 calls Update every frame either way; the balloons do not wait).</summary>
    void UpdateTalks(long now)
    {
        if (Pane is not { Loaded: true }) return;
        if (CurrentTalk != null)
        {
            if (now < talkEnd) return;
            Pane?.HideScript();
            CurrentTalk = null;
            currentSound = "";
            StopTalkVoice();
        }
        if (Talks.Count == 0) return;
        var t = Talks[0];
        Talks.RemoveAt(0);
        var text = Translate(t.Script);
        var sound = Stripped(t.Script);
        var length = sound.Length == 0 ? 0 : SoundLength(sound);
        // FUN_141909880: the line lasts the longer of the packet's duration and the voice's; the voice plays only if it has a length
        currentSound = length != 0 ? sound : "";
        CurrentTalk = t;
        talkEnd = now + Math.Max(length, t.Duration);
        if (t.NpcId == 0)
        {
            if (PlayerName() is { } me) Pane?.SetScript(me, text, "", 0);
        }
        else Pane?.SetScript(NpcName(t.NpcId), text, IllustPath(t.Illustration), t.Flag);
        if (currentSound.Length != 0) talkVoice = PlayVoice(currentSound);
    }

    // ---- balloons ---------------------------------------------------------------------------------------------------

    /// <summary>FUN_141909eb0: the line of an object's group, timed from now by its delay and duration.</summary>
    void AddBalloon(CinematicPacket.BalloonTalk b)
    {
        string text, sound = "";
        if (!b.Raw) { sound = Stripped(b.Text); text = Translate(b.Text); }
        else text = TextFilter(b.Text);      // :672-675, the npc AI group's GetString
        if (text.Length == 0) return;
        if (!BalloonGroups.TryGetValue(b.ObjectId, out var list)) BalloonGroups[b.ObjectId] = list = new();
        if (!groups.TryGetValue(b.ObjectId, out var g)) groups[b.ObjectId] = g = new();
        var start = Clock() + b.Delay;
        list.Add(b with { Text = text });
        g.Lines.Add(new Line { Packet = b with { Text = text }, Start = start, End = start + b.Duration, Sound = sound });
    }

    void ClearBalloonGroup(int objectId)
    {
        if (groups.TryGetValue(objectId, out var g))
        {
            if (g.Shown) { HideBalloon(objectId); g.Shown = false; }
            g.Lines.Clear();
        }
        if (BalloonGroups.TryGetValue(objectId, out var lines)) lines.Clear();
    }

    /// <summary>NotifyRemoveGameObject, posted for an object taken off the field (WorldService @0x141bbb7f0, worldservice_1.cpp:3214): its
    /// group goes. A field's unload empties the object maps without it, so the groups outlive the field as in the client.</summary>
    public void RemoveGameObject(int objectId)
    {
        groups.Remove(objectId);
        BalloonGroups.Remove(objectId);
    }

    /// <summary>UpdateBalloons: per group, an actor that is there and not culled hides its shown line at its end, else starts the
    /// first line whose start has passed.</summary>
    void UpdateBalloons(long now)
    {
        foreach (var (id, g) in groups)
        {
            if (!BalloonActorReady(id)) continue;
            if (g.Shown)
            {
                if (now < g.Hide) continue;
                HideBalloon(id);
                g.Shown = false;
            }
            var i = g.Lines.FindIndex(l => l.Start < now);
            if (i < 0) continue;
            var line = g.Lines[i];
            ShowBalloon(id, line.Packet.Text);
            g.Shown = true;
            g.Hide = line.End;
            g.Lines.RemoveAt(i);
            if (BalloonGroups.TryGetValue(id, out var queued)) queued.Remove(line.Packet);     // the record compares by value
            if (line.Sound.Length != 0) PlayVoice(line.Sound);
        }
    }

    /// <summary>UICutSceneCinematic::vfunc_15: the talks, then the balloons, at <paramref name="now"/> ms.</summary>
    public void Update(long now)
    {
        UpdateTalks(now);
        UpdateBalloons(now);
    }

    public void Update() => Update(Clock());
}
