using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Ui;

namespace Ms2Godot.Net;

// The own pc's StateSwimDash dash effect, StateStun's face, StateTalk's talk animations and talk end and the stun buff's checks, the parts
// of the server-set states (Ms2.Ui.OwnStateExit) that need the field.
public partial class LiveSession
{
    int swimDashEffect;          // StateSwimDash m_nEffect
    object swimDashEffectScope;  // the field's region skill node the id is of
    static SwimGems swimGems;
    bool? gemSwimFeature;

    /// <summary>The live run's count of the dash effects started, and the last one's name.</summary>
    internal int SwimDashEffects;
    internal string LastSwimDashEffect;
    internal int SwimDashEffectId => swimDashEffect;
    internal int SwimDashEffectsStopped;
    /// <summary>The dash effect's name for the own pc now (PC::GetSwimEffectName(0x32)), for the checks.</summary>
    internal string SwimDashEffectName() => SwimEffectName(SwimGems.DashAction);
    /// <summary>The live run's count of the faces the server-set states played, the last name and whether it played.</summary>
    internal int OwnStateFaces;
    internal string LastOwnStateFace;
    internal bool LastOwnStateFacePlayed;
    /// <summary>The live run's count of the stun buff's entries refused by its checks, and the last reason.</summary>
    internal int BuffStunsRefused;
    internal string LastBuffStunRefusal;

    /// <summary>
    /// StateSwimDash::FUN_1417fbec0 (stateswimdash.cpp:221-233): StopEffect, then PC::GetSwimEffectName(0x32) started at the
    /// own pc (SetActor) and kept as m_nEffect, until the state's vfunc_5 stops it (stateswimdash.cpp:102-108).
    /// </summary>
    void StartSwimDashEffect()
    {
        StopSwimDashEffect();
        if (player == null || !IsInstanceValid(player) || player.Visual == null) return;
        string name = SwimEffectName(SwimGems.DashAction);
        swimDashEffect = SpawnKeptEffect(name, player.Visual, Ms2.Audio.SoundMusicEffectState.CasterMyPc);
        swimDashEffectScope = remote?.KeptEffectScope;
        SwimDashEffects++;
        LastSwimDashEffect = name;
        if (LiveCheck) GD.Print($"live: swim dash effect {name}{(swimDashEffect == 0 ? " did not spawn" : "")}");
    }

    /// <summary>StateSwimDash::StopEffect (stateswimdash.cpp:211-218): the kept dash effect stopped, when it is of the field
    /// it was started in (a field move has dropped it already).</summary>
    void StopSwimDashEffect()
    {
        if (swimDashEffect != 0 && ReferenceEquals(swimDashEffectScope, remote?.KeptEffectScope)) { StopKeptEffect(swimDashEffect); SwimDashEffectsStopped++; }
        swimDashEffect = 0;
        swimDashEffectScope = null;
    }

    /// <summary>PC::GetSwimEffectName (pc.cpp:3575-3592) of the own pc: its swim gem's effect, else the gender's tube.</summary>
    string SwimEffectName(int action) => SwimGems.EffectName(action, SwimGemOf(selfObject), Me.User?.Gender ?? 0);

    /// <summary>The live run's count of the own kept swim effects started (StateSwim's run, StateIdle's water idle), and the
    /// last name.</summary>
    internal int OwnSwimEffects;
    internal string LastOwnSwimEffect;

    /// <summary>StateSwim::FUN_1417fb440 (stateswim.cpp:330-334) and StateIdle::StartIdleSound (stateidle.cpp:690-694) for the
    /// own pc: PC::GetSwimEffectName(action) started at it (SetActor) and kept; its id, 0 when it did not spawn.</summary>
    int StartOwnSwimEffect(int action)
    {
        if (player == null || !IsInstanceValid(player) || player.Visual == null) return 0;
        string name = SwimEffectName(action);
        if (string.IsNullOrEmpty(name)) return 0;
        int id = SpawnKeptEffect(name, player.Visual, Ms2.Audio.SoundMusicEffectState.CasterMyPc);
        OwnSwimEffects++;
        LastOwnSwimEffect = name;
        if (LiveCheck) GD.Print($"live: swim effect {name}{(id == 0 ? " did not spawn" : "")}");
        return id;
    }

    object OwnSwimEffectScope() => remote?.KeptEffectScope;

    /// <summary>A swim gem put on a PC of the field (OnBadgeEquip mode 0): its current state's vfunc_29.</summary>
    internal void SwimGemEquipped(int objectId)
    {
        if (objectId == selfObject) { if (player != null && IsInstanceValid(player)) player.SwimGemEquipped(); }
        else remote?.SwimGemEquipped(objectId);
    }

    /// <summary>
    /// PC::GetSwimGem (pc.cpp:3015-3025) of a PC of the field with its data (CGemSwim::GetData): feature 0x68 GemSwim on, the
    /// gem equipment's usable gem of type 6 (FUN_141270740, CanUseItem) and its row of table/itemgemproperty_swim.xml; null
    /// without one.
    /// </summary>
    internal SwimGems.Gem SwimGemOf(int objectId)
    {
        if (gemSwimFeature == null)
        {
            try { gemSwimFeature = LobbyFeatures.IsEnabledByName(PackSet.Shared(Settings.DataDir), FeatureTable.Names[SwimGems.Feature - 1]); }
            catch (System.Exception e) { GD.Print($"live: feature table unavailable ({e.Message})"); gemSwimFeature = false; }
        }
        if (gemSwimFeature != true) return null;
        int id = World.NpcEmoticons.Live?.WornGemId(objectId, SwimGems.GemType) ?? 0;
        if (id == 0) return null;
        swimGems ??= SwimGems.Load(PackSet.Shared(Settings.DataDir));   // the pack lookup only on the first gem (per-frame callers)
        return swimGems.Find(id);
    }

    /// <summary>PCBase::FUN_14166ef10(face, 1, 0, false) on the own pc for the face a server-set state's enter played (StateCrawl's
    /// rest, FUN_14166f8f0(0, 1), is the body's own crawl enter, Player.CrawlEnter).</summary>
    void PlayOwnStateFace()
    {
        var face = ownStateExit.TakeFace();
        if (player == null || !IsInstanceValid(player)) return;
        if (face == null) return;
        OwnStateFaces++;
        LastOwnStateFace = face;
        LastOwnStateFacePlayed = player.PlayFace(face, false);
        if (LiveCheck) GD.Print($"live: own face {face} {(LastOwnStateFacePlayed ? "played" : $"not played (now {player.FaceEmotion?.Current ?? "no face"})")}");
    }

    /// <summary>StateTalk's bTalk, bFirst and bSecond (statetalk.cpp:100-123): the open talk's npc has talkAni, the own body
    /// has TALK_UP and TALK_IDLE.</summary>
    bool OwnTalkUp()
    {
        int talkNpc = talkStateNpc != 0 ? talkStateNpc : TalkNpcId;
        var row = talkNpc != 0 && IsTalking() ? remote?.NpcRowOf(talkNpc) : null;   // GetTalkNpc: the open talk's npc (a mode 10 packet's too)
        bool up = player != null && IsInstanceValid(player)
            && OwnStateExit.ChoosesTalkUp(row?.TalkAni == true, player.HasTalkUp, player.HasTalkIdle);
        if (LiveCheck) GD.Print($"live: talk state with npc {TalkNpcId} ({(row == null ? "none" : $"row {row.Id} talkAni {row.TalkAni}")}): {(up ? OwnStateExit.TalkUpAction : OwnStateExit.TalkAction)}");
        return up;
    }

    /// <summary>The live run's count of the open talks StateTalk's leave or hit ended (NpcTalk 0).</summary>
    internal int OwnTalkEnds;
    internal int OwnTalkPhase => ownStateExit.TalkPhase;

    /// <summary>The own pc's chat balloon entity (PCBase::GetChatBalloonEntity, pc.cpp:1586-1590) is active (m_4c), for
    /// StateTalk's phase 0x48.</summary>
    internal bool OwnBalloonActive() =>
        World.NpcEmoticons.Live?.Balloons?.Entities is { } e && e.TryGetValue(selfObject, out var b) && b.Active;

    /// <summary>StateTalk::vfunc_5 and vfunc_6 (statetalk.cpp:142-150, 202-206) for the own pc: with a talk open
    /// (UITalkManager::GetTalking), SendNpcTalkMode0.</summary>
    void EndTalkOfOwnState()
    {
        if (!ownStateExit.TakeTalkEnds() || !IsTalking()) return;
        OwnTalkEnds++;
        if (LiveCheck) GD.Print("live: StateTalk ended with the talk open: NpcTalk 0");
        EndTalk();
    }

    int ownTalkEffect;            // StateTalk m_n44
    int ownTalkEffectPhase;       // StateTalk m_n40, 0 outside StateTalk
    object ownTalkEffectScope;    // the field's region skill node the id is of
    internal int OwnTalkEffectId => ownTalkEffect;
    /// <summary>The live run's last talk result effect's name.</summary>
    internal string LastOwnTalkEffect;

    /// <summary>UIItemEnchantDialog::UpdateTalkState (uiitemenchantdialog.cpp:857-866): the enchant dialog's result to the own
    /// pc's StateTalk, when it is the current state.</summary>
    internal void SelectOwnTalkBranch(int result)
    {
        if (ownStateExit.Runs(Me.State)) ownStateExit.SelectTalkBranch(result);
    }

    /// <summary>StateTalk::vfunc_9's effect (statetalk.cpp:179-197) for the own pc: a new phase stops the kept one and starts
    /// CommonResource enchant_Success in 0x4a or enchant_Fail in 0x4b at the own pc (SetActor); the state's leave stops it
    /// (vfunc_5, 142-150).</summary>
    void SyncOwnTalkEffect()
    {
        int phase = ownStateExit.TalkPhase;
        if (phase == ownTalkEffectPhase) return;
        ownTalkEffectPhase = phase;
        if (ownTalkEffect != 0 && ReferenceEquals(ownTalkEffectScope, remote?.KeptEffectScope)) StopKeptEffect(ownTalkEffect);
        ownTalkEffect = 0;
        ownTalkEffectScope = null;
        string key = phase == OwnStateExit.TalkPhaseSuccess ? "enchant_Success" : phase == OwnStateExit.TalkPhaseFail ? "enchant_Fail" : null;
        if (key == null || player.Visual == null) return;
        string name = GameTables.Shared(PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage).CommonResource(key);
        if (string.IsNullOrEmpty(name)) return;
        ownTalkEffect = SpawnKeptEffect(name, player.Visual, Ms2.Audio.SoundMusicEffectState.CasterSystem);
        ownTalkEffectScope = remote?.KeptEffectScope;
        LastOwnTalkEffect = name;
        if (LiveCheck) GD.Print($"live: talk result effect {name}{(ownTalkEffect == 0 ? " did not spawn" : "")}");
    }

    /// <summary>A live check's view of an npc's StateStun (<see cref="RemoteLayer.NpcStunView"/>); null when it is not here.</summary>
    internal (byte State, string Playing, int Sub, Godot.Vector3 At)? NpcStunView(int objectId) => remote?.NpcStunView(objectId);
    /// <summary>A live check's view of the stun an npc's buff list keeps (<see cref="RemoteLayer.NpcBuffStunned"/>).</summary>
    internal bool NpcBuffStunned(int objectId) => remote?.NpcBuffStunned(objectId) ?? false;
    internal (int Entries, int Plays, int States) NpcStunCounts => remote?.NpcStunCounts ?? default;

    /// <summary>
    /// AdditionalCliList::FUN_1409713b0's checks (additionalcli_2.cpp:786-797) for the own pc: current health (Health of
    /// the Stat packet), the current state's vfunc_17 (0 in StateGrabTarget only) and PC::FUN_141660120's hold by a riding
    /// PC with event buff 2 (<see cref="StunState.HeldByRidingPc"/>).
    /// </summary>
    bool OwnStunMayEnter()
    {
        long hp = Me.Stats2[PlayerStat.Health];
        int state = ((IHoldPcWorld)this).HoldPcState;
        bool held = false;
        if (state == StunState.StateHold && remote != null)
        {
            var h = remote.HolderOf(player.HoldTargetId, 2);
            held = StunState.HeldByRidingPc(state, h.IsPc, h.Rides, h.EventBuff);
        }
        if (StunState.BuffMayEnter(hp, state, held)) { LastBuffStunRefusal = null; return true; }
        string why = hp == 0 ? "no health" : state == StunState.StateGrabTarget ? "StateGrabTarget" : "held by a riding pc";
        if (why != LastBuffStunRefusal && LiveCheck) GD.Print($"live: stun buff refused: {why}");
        BuffStunsRefused++;
        LastBuffStunRefusal = why;
        return false;
    }
}
