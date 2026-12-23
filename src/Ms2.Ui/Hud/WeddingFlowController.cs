using System.Globalization;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// StateWeddingEmotionData payload (client/ms2/stateweddingemotiondata.cpp, StateWeddingEmotion 0x47):
/// either a single animation name (e.g. proposal <c>Emotion_HandKiss_A</c>) or a <see cref="WeddingEmotionTable"/>
/// code (<see cref="UseTable"/> = true) whose animation sequence plays with optional looping and duration.
/// </summary>
public readonly record struct WeddingEmotionPayload(
    bool UseTable,
    uint Code,
    string Anim,
    bool KeepHeldItem,
    bool Loop,
    int DurationMs,
    bool Force);

/// <summary>
/// StateWeddingEmotion::vfunc_4 (@0x140ac67e0) and EndOfSequence (@0x140ac6d10, stateweddingemotiondata.cpp):
/// resolves the animation sequence from <see cref="WeddingEmotionTable"/> or a direct animation name and advances
/// through entries on sequence completion until duration elapses or a non-looping sequence finishes.
/// </summary>
public sealed class WeddingEmotionPlayback
{
    readonly WeddingEmotionPayload payload;
    readonly IReadOnlyList<string> anims;
    readonly long startTickMs;
    int index;

    public WeddingEmotionPlayback(WeddingEmotionPayload payload, WeddingEmotionTable table, long startTickMs)
    {
        this.payload = payload;
        this.startTickMs = startTickMs;
        anims = payload.UseTable ? table?.FindByCode(payload.Code) : null;
    }

    /// <summary>Initial animation to play on entering state 0x47 (vfunc_4); null means fall back to StateIdle (1).</summary>
    public string StartAnimation()
    {
        index = 0;
        if (payload.UseTable)
            return anims is { Count: > 0 } ? anims[0] : null;
        return string.IsNullOrEmpty(payload.Anim) ? null : payload.Anim;
    }

    /// <summary>
    /// EndOfSequence (@0x140ac6d10, stateweddingemotiondata.cpp:74-109): returns the next animation to play
    /// (with loop/restart flags), or null when the state should transition back to StateIdle (1).
    /// </summary>
    public (string Anim, bool Restart)? NextAnimation(long nowTickMs)
    {
        if (payload.Loop && startTickMs + payload.DurationMs < nowTickMs)
            return null;
        if (payload.UseTable)
        {
            if (anims == null || anims.Count == 0) return null;
            int next = (index + 1) % anims.Count;
            if (!payload.Loop && next <= index) return null;
            index = next;
            return (anims[index], true);
        }
        if (payload.Loop)
            return (payload.Anim, false);
        return null;
    }

    /// <summary>
    /// StateWeddingEmotion::vfunc_22 (@0x140ac7090, stateweddingemotiondata.cpp:233-253): returns true when the current
    /// wedding emotion payload differs from the last synced record (useTable differs, or code differs when useTable, or
    /// animation name differs when !useTable), forcing a new UserSync record on 0x47 -&gt; 0x47 changes.
    /// </summary>
    public bool RecordDiffers(bool syncedUseTable, uint syncedCode, string syncedAnim) =>
        payload.UseTable != syncedUseTable
        || (payload.UseTable
            ? payload.Code != syncedCode
            : !string.Equals(payload.Anim ?? "", syncedAnim ?? "", StringComparison.Ordinal));
}

/// <summary>
/// Port of WeddingManager's proposal, divorce, ceremony mutual-agreement and emotion flows
/// (ms2/client/ms2/weddingmanager.cpp:249-1171):
/// <list type="bullet">
/// <item><see cref="SendPropose"/> / <see cref="CheckPropose"/> (@0x141b862d0 / @0x141b87220): gender, ring item, buddy,
/// proxy state checks, then Wedding mode 3.</item>
/// <item>Mode 0x02 (<c>OnResult</c> @0x141b83b80): results 1-6 (propose box, decline/cancel/expire notices, emotion stop
/// and box pop), 0x0F-0x11 reservation sent notices, &gt;= 0x12 errors.</item>
/// <item>Mode 0x03 (<c>OnPropose</c> @0x141b83f90): timed Yes/No box sending mode 4 (1 accept, 2 decline, 6 timeout).</item>
/// <item>Mode 0x06 (<c>OnProposeAccepted</c> @0x141b842b0): pops box, stops emotion, shows <c>s_wedding_propose_ok</c>.</item>
/// <item>Mode 0x08 (<c>OnDivorceRequest</c> @0x141b85710): Yes/No box sending mode 9 (0x0d yes / 0x0e no).</item>
/// <item>Mode 0x1E (<c>OnMode1e</c> @0x141b85920): acting start/end Yes/No boxes (results 1/2) and partner nickname vow
/// boxes with up to 3 retries + final confirm (result 3), sending mode 0x1E.</item>
/// <item>Mode 0x1F (<c>OnMode1f</c> @0x141b85a20): ends step sequence and pops modal box.</item>
/// <item>Mode 0x27 (<c>OnMode27</c> @0x141b85890): plays/stops wedding emotion state 0x47.</item>
/// </list>
/// </summary>
public sealed class WeddingFlowController
{
    public const int WeddingEmotionStateId = 0x47;
    public const string ProposeAnimation = "Emotion_HandKiss_A";
    public const int ProposeAnimationDurationMs = 20000;
    public const int ProposeTimeoutSeconds = 0x14;

    public WeddingManagerState Manager { get; init; }
    public Func<bool> HasLocalPlayer = () => true;
    public Func<long> CharacterId = () => 0;
    /// <summary>The text to draw for a player's name (streamer mode); what is sent and looked up keeps the real one.</summary>
    public Func<string, string> ShownName = name => name;
    public Func<byte> LocalGender = () => 0;
    /// <summary>Feature 0x105 (same-gender proposal block, IsGenderPairAllowed @0x1409005d0).</summary>
    public Func<bool> BlockSameGender = () => false;
    /// <summary>Find field user by name: returns (characterId, gender), or null if not in the same field.</summary>
    public Func<string, (long CharacterId, byte Gender)?> FindFieldUserByName = _ => null;
    /// <summary>Find field user by characterId: returns gender, or null if not in the same field.</summary>
    public Func<long, byte?> FindFieldUserGender = _ => null;
    /// <summary>g_143ab2a90.FUN_140a5f180(WeddingProposeItemId, 0) > 0: usable propose ring count in bag.</summary>
    public Func<int, int> UsableItemCount = _ => 0;
    public Func<int> ProposeItemId = () => 11600482;
    public Func<int> ProposeCooltimeDays = () => 2;
    public Func<long> Now = () => 0;
    /// <summary>CBuddyManager::FindByAccount(charId)->IsFriend() != 0.</summary>
    public Func<long, bool> IsBuddyFriend = _ => false;
    /// <summary>Local player's current client state id (1=Idle, 2=Walk/Run, 0x47=WeddingEmotion).</summary>
    public Func<int> CurrentStateId = () => 1;

    public Func<string, string> Str = k => k;
    public Func<int, string> StrById = _ => "";
    public Action<int> ShowError = _ => { };
    public Action<string> SystemNotice = _ => { };
    public Action<string, int> ChatNotice = (_, _) => { };
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>Takes back one of the manager's own boxes. The client calls FUN_14151f200, which closes whichever box is up; the box
    /// that is meant can already be answered, and the one that is up can be another window's.</summary>
    public Action<MessageBoxData> CloseBox = MessageBoxQueue.Withdraw;
    /// <summary>The last proposal box, the last box of the ceremony's steps and the box that waits for the partner's answer to a
    /// reservation cancel.</summary>
    MessageBoxData proposeBox, stepBox, waitingBox;
    /// <summary>CMsgBoxData::FUN_141a02d50 (GetInputText): reads typed input from a nickname message box.</summary>
    public Func<MessageBoxData, string> ReadBoxInput = box => MessageBoxQueue.Layer?.InputText(box) ?? "";
    public Action<IOutPacket> Send = _ => { };
    /// <summary>WeddingManager::FacePartner (@0x141b8a4c0): turns local player toward the named partner.</summary>
    public Action<string> FacePartner = _ => { };
    /// <summary>PCBase::vfunc_59(0x47, data, 0, force): enters StateWeddingEmotion.</summary>
    public Action<WeddingEmotionPayload> EnterEmotionState = _ => { };
    /// <summary>PCBase::vfunc_59(1, 0, 0, 0): exits StateWeddingEmotion back to StateIdle.</summary>
    public Action ExitEmotionState = () => { };

    /// <summary>WeddingManager::CheckPropose (@0x141b87220, weddingmanager.cpp:1035-1058).</summary>
    public int CheckPropose(long targetCharId)
    {
        if (Manager == null || !Manager.IsEnabled()) return 0x12;
        if (FindFieldUserGender(targetCharId) is not byte targetGender) return 0x22;
        if (!HasLocalPlayer()) return 0x12;
        if (!WeddingManagerState.IsGenderPairAllowed(LocalGender(), targetGender, BlockSameGender())) return 0x15;
        if (UsableItemCount(ProposeItemId()) == 0) return 0x1f;
        if (!IsBuddyFriend(targetCharId)) return 0x16;
        int error = WeddingManagerState.CheckProposeProxy(Manager.Proxy, ProposeCooltimeDays(), Now());
        return error;
    }

    /// <summary>WeddingManager::SendPropose (@0x141b862d0, weddingmanager.cpp:970-991).</summary>
    public bool SendPropose(string name)
    {
        if (Manager == null || !Manager.IsEnabled())
        {
            ShowError(0x12);
            return false;
        }
        Manager.Target = name ?? "";
        var target = FindFieldUserByName(Manager.Target);
        if (target == null)
        {
            ShowError(0x22);
            return false;
        }
        int error = CheckPropose(target.Value.CharacterId);
        if (error != 0)
        {
            ShowError(error);
            return false;
        }
        Send(WeddingAction.ProposeTo(Manager.Target));
        return true;
    }

    /// <summary>Handles WeddingManager's non-reservation modes after <see cref="WeddingManagerState.OnPacket"/> updates state.</summary>
    public bool HandlePacket(WeddingPacket m)
    {
        if (m == null || Manager == null) return false;
        switch (m.Mode)
        {
            case 0x02: OnResult(m.Result); return true;
            case 0x03: OnPropose(m.Id, m.Name); return true;
            case 0x06: OnProposeAccepted(); return true;
            case 0x08: OnDivorceRequest(); return true;
            case 0x1E: OnMode1e(m.Result); return true;
            case 0x1F: OnMode1f(); return true;
            case 0x27: OnMode27(m); return true;
            default: return false;
        }
    }

    /// <summary>FUN_140d73ff0 (unit_140d73aa0_messageboxfactory.cpp:128): an OK box without an answer.</summary>
    MessageBoxData ResultBox(string key)
    {
        var box = MessageBoxQueue.CreateWithCallback(Str(key), 0, null);
        ShowBox(box);
        return box;
    }

    /// <summary>The no-refund question follows (weddingmanager.cpp:632): the box that waited for the partner closes.</summary>
    public void CloseWaitingBox() => CloseBox(waitingBox);

    /// <summary>WeddingManager::OnResult (@0x141b83b80, weddingmanager.cpp:571-597).</summary>
    void OnResult(byte result)
    {
        if (result >= 0x12)
        {
            ShowError(result);
            return;
        }
        switch (result)
        {
            case 3: ShowProposeAnswer(Manager.Target); break;
            case 2: SystemNotice(Fmt("s_wedding_result_decline_propose", ShownName(Manager.Target))); break;
            case 4: SystemNotice(Str("s_wedding_result_cancel_propose_to")); break;
            case 5: SystemNotice(Fmt("s_wedding_result_cancel_propose_from", ShownName(Manager.Target))); break;
            case 6: SystemNotice(Str("s_wedding_result_cancel_propose_expire")); break;
            case 0x0f: ResultBox("s_wedding_result_send_wedding_hall_reservation"); break;
            case 0x10: ResultBox("s_wedding_result_send_wedding_hall_reservation_change"); break;
            case 0x11: waitingBox = ResultBox("s_wedding_result_send_wedding_hall_reservation_cancel"); break;
        }
        if (result is 1 or 2 or 5 or 6)
        {
            PlayEmotion(3);
            CloseBox(proposeBox);
        }
    }

    /// <summary>WeddingManager::OnPropose (@0x141b83f90, weddingmanager.cpp:600-614).</summary>
    void OnPropose(long proposerId, string proposerName)
    {
        string name = proposerName ?? "";
        string message = Fmt("s_wedding_msg_box_propose_from", ShownName(name));
        var box = MessageBoxQueue.Create(1, message, null, "");
        box.SetTimer(ProposeTimeoutSeconds, 1, StrById(0x2b8));
        box.EnterAllowed = false;       // FUN_141a024a0(0)
        box.AddStringArg(proposerId.ToString(CultureInfo.InvariantCulture));
        box.Callback = OnProposeAnswer;
        ShowBox(proposeBox = box);
    }

    /// <summary>WeddingManager::OnProposeAnswer (@0x141b89bd0, weddingmanager.cpp:735-747).</summary>
    bool OnProposeAnswer(int button, MessageBoxData box)
    {
        long id = box.ArgLong(0, 0);
        short answer = box.Timer.Button != 0 ? (short)6 : (short)(button == 0 ? 1 : 2);
        Send(WeddingAction.ReplyPropose(answer, id));
        return true;
    }

    /// <summary>WeddingManager::ShowProposeAnswer (@0x141b86e20, weddingmanager.cpp:700-718).</summary>
    void ShowProposeAnswer(string name)
    {
        var target = FindFieldUserByName(name ?? "");
        if (target == null) return;
        PlayEmotion(1);
        string message = Fmt("s_wedding_msg_box_propose_to", ShownName(Manager.Target));
        var box = MessageBoxQueue.Create(0, message, null, "");
        box.SetTimer(ProposeTimeoutSeconds, 1, StrById(0x2b8));
        box.SetButtonPreset(4);         // Cancel only
        box.EnterAllowed = false;       // FUN_141a024a0(0)
        box.AddStringArg(target.Value.CharacterId.ToString(CultureInfo.InvariantCulture));
        box.Callback = OnProposeSentAnswer;
        ShowBox(proposeBox = box);
    }

    /// <summary>WeddingManager::OnProposeSentAnswer (@0x141b89ac0, weddingmanager.cpp:721-732).</summary>
    bool OnProposeSentAnswer(int button, MessageBoxData box)
    {
        PlayEmotion(3);
        if (box.Timer.Button != 0) return true;
        long id = box.ArgLong(0, 0);
        Send(WeddingAction.CancelPropose(id));
        return true;
    }

    /// <summary>WeddingManager::OnProposeAccepted (@0x141b842b0, weddingmanager.cpp:249-255).</summary>
    void OnProposeAccepted()
    {
        CloseBox(proposeBox);
        PlayEmotion(3);
        ChatNotice(Fmt("s_wedding_propose_ok", ShownName(Manager.PartnerName(CharacterId()))), 0x14);
    }

    /// <summary>WeddingManager::OnDivorceRequest (@0x141b85710, weddingmanager.cpp:317-321).</summary>
    void OnDivorceRequest()
    {
        string message = Fmt("s_wedding_divorce_mutual_msgbox", ShownName(Manager.PartnerName(CharacterId())));
        ShowBox(MessageBoxQueue.CreateWithCallback(message, 1, OnDivorceAnswer));
    }

    /// <summary>WeddingManager::OnDivorceAnswer (@0x141b89f40, weddingmanager.cpp:478-490).</summary>
    bool OnDivorceAnswer(int button, MessageBoxData box)
    {
        Send(WeddingAction.ReplyDivorce(button == 0));
        return true;
    }

    /// <summary>WeddingManager::OnMode1e (@0x141b85920, weddingmanager.cpp:342-356).</summary>
    void OnMode1e(byte result)
    {
        switch (result)
        {
            case 1:
            case 2:
                ShowStepResult(result);
                break;
            case 3:
                ShowStep();
                break;
        }
    }

    /// <summary>WeddingManager::OnMode1f (@0x141b85a20, weddingmanager.cpp:359-370).</summary>
    void OnMode1f() => CloseBox(stepBox);

    /// <summary>WeddingManager::ShowStepResult (@0x141b85fe0, weddingmanager.cpp:675-697).</summary>
    void ShowStepResult(byte result)
    {
        if (!HasLocalPlayer()) return;
        string message = result switch
        {
            1 => Str("s_wedding_mutual_agree_start_acting"),
            2 => Str("s_wedding_mutual_agree_end_acting"),
            _ => null,
        };
        if (message == null) return;
        var box = MessageBoxQueue.Create(1, message, null, "");
        box.Append((uint)result);
        box.Callback = OnActingAnswer;
        ShowBox(stepBox = box);
    }

    /// <summary>WeddingManager::OnActingAnswer (@0x141b8a3e0, weddingmanager.cpp:821-834).</summary>
    bool OnActingAnswer(int button, MessageBoxData box)
    {
        if (!HasLocalPlayer()) return false;
        byte type = (byte)box.ArgInt(0, 0);
        Send(WeddingAction.ReplyMutualAgree(type, button == 0));
        return true;
    }

    string StepPartnerName()
    {
        string name = Manager.PartnerName(CharacterId());
        return string.IsNullOrEmpty(name) ? Manager.StepPartner : name;
    }

    /// <summary>WeddingManager::ShowStep (@0x141b85aa0, weddingmanager.cpp:636-655).</summary>
    void ShowStep()
    {
        if (!HasLocalPlayer()) return;
        string message = Fmt("s_wedding_enter_nickname", ShownName(StepPartnerName()));
        var box = MessageBoxQueue.Create(0x0e, message, null, "");
        box.SetInput(2, "", 0, 0, 0);
        box.SetCheckbox0(Str("s_wedding_enter_nickname_confirm_checkbox"), false);
        box.Callback = OnNicknameAnswer;
        ShowBox(stepBox = box);
    }

    /// <summary>WeddingManager::OnNicknameAnswer (@0x141b89fd0, weddingmanager.cpp:780-807).</summary>
    bool OnNicknameAnswer(int button, MessageBoxData box)
    {
        if (!HasLocalPlayer()) return true;
        string expected = StepPartnerName();
        string typed = (ReadBoxInput(box) ?? "").Trim(',');
        // the box asks for the text it shows, so the drawn label is right as well
        if (string.Equals(typed, expected, StringComparison.Ordinal) || string.Equals(typed, ShownName(expected), StringComparison.Ordinal))
        {
            Send(WeddingAction.ReplyMutualAgree(3, true));
            return true;
        }
        var retry = MessageBoxQueue.Create(0, Str("s_wedding_enter_nickname_error"), null, "");
        retry.Callback = OnStepNext;
        ShowBox(stepBox = retry);
        return true;
    }

    /// <summary>WeddingManager::OnStepNext (@0x141b8a2f0, weddingmanager.cpp:493-501).</summary>
    bool OnStepNext(int button, MessageBoxData box)
    {
        Manager.Step++;
        if (Manager.Step == WeddingManagerState.StepMax) ShowLastStep();
        else ShowStep();
        return true;
    }

    /// <summary>WeddingManager::ShowLastStep (@0x141b85db0, weddingmanager.cpp:658-672).</summary>
    void ShowLastStep()
    {
        if (!HasLocalPlayer()) return;
        string message = Fmt("s_wedding_enter_nickname_confirm_final", ShownName(StepPartnerName()));
        var box = MessageBoxQueue.Create(0, message, null, "");
        box.Callback = OnLastStepAnswer;
        ShowBox(stepBox = box);
    }

    /// <summary>WeddingManager::OnLastStepAnswer (@0x141b8a360, weddingmanager.cpp:810-818).</summary>
    bool OnLastStepAnswer(int button, MessageBoxData box)
    {
        Send(WeddingAction.ReplyMutualAgree(3, true));
        return true;
    }

    /// <summary>WeddingManager::OnMode27 (@0x141b85890, weddingmanager.cpp:331-339) &amp; OnMode27Accept (@0x141b86bd0, :1155-1171).</summary>
    void OnMode27(WeddingPacket m)
    {
        if (m.Result == 2)
        {
            if (!HasLocalPlayer()) return;
            int cur = CurrentStateId();
            if (cur is not (1 or 2 or WeddingEmotionStateId)) return;
            EnterEmotionState(new WeddingEmotionPayload(
                UseTable: true,
                Code: unchecked((uint)m.EmotionId),
                Anim: "",
                KeepHeldItem: m.EmotionFlagB2D,
                Loop: m.EmotionFlagB2C,
                DurationMs: m.EmotionFlagB2C ? m.EmotionValue : 0,
                Force: true));
        }
        else
        {
            PlayEmotion(m.Result);
        }
    }

    /// <summary>WeddingManager::PlayEmotion (@0x141b869f0, weddingmanager.cpp:1125-1152).</summary>
    public void PlayEmotion(int type)
    {
        if (!HasLocalPlayer()) return;
        int cur = CurrentStateId();
        switch (type)
        {
            case 1:
                if (cur is not (1 or 2 or WeddingEmotionStateId)) return;
                FacePartner(Manager.Target);
                EnterEmotionState(new WeddingEmotionPayload(
                    UseTable: false,
                    Code: 0,
                    Anim: ProposeAnimation,
                    KeepHeldItem: false,
                    Loop: true,
                    DurationMs: ProposeAnimationDurationMs,
                    Force: false));
                break;
            case 3:
                if (cur != WeddingEmotionStateId) return;
                ExitEmotionState();
                break;
        }
    }

    string Fmt(string key, params object[] args) => ClientFormat.Format(Str(key), args);
}
