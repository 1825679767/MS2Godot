using System;
using System.Collections.Generic;
using System.Numerics;
using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui.Hud;

/// <summary>
/// A field player proxy as StateObserver inspects it (CProxyGameObject in WorldService::FUN_141bc9fb0,
/// stateobserver.cpp:154-207): other players of kind 0, with their current state (m_cc) and client-space position.
/// </summary>
public readonly record struct ObservableProxy(long CharacterId, int ObjectId, string Name, int StateId, Vector3 Position, bool PartyMember = false);

/// <summary>
/// StateObserver (state 0x3f, client/ms2/stateobserver.cpp:135-568): the spectator actor state entered by
/// CSceneStateGame::OnSpectateMushtopia (mode 1, scenestategame.cpp:8719-8739).
/// <list type="bullet">
/// <item>Enter (vfunc_4 @0x140ac3d60, :268-290 + FUN_140ac45e0 @0x140ac45e0, :397-415): stores the target id, clears
/// m_nPending, hides the owner's nameplate, body (vfunc_23(1)) and shadow (vfunc_31(false)), closes all closable dialogs,
/// disables action keys, hides UIDamageEffect (0x4e3c), hides UIMainPlayerInfo (0x4e5f) with reason mask 8, hides
/// UIQuestGuideDialog (0x4e43) and UIGameMenuDialog (0x4e28), and listens for NotifyKillPlayer.</item>
/// <item>Leave (vfunc_5 @0x140ac3ed0, :293-301 + FUN_140ac4760 @0x140ac4760, :418-435): skipped when next state is 0x3f;
/// restores owner body and shadow, action keys, UIDamageEffect, UIMainPlayerInfo reason mask 8, UIQuestGuideDialog and
/// UIGameMenuDialog, and stops listening for NotifyKillPlayer.</item>
/// <item>Tick (vfunc_3 @0x140ac3f50, :304-316 + FUN_140ac48e0 :438-483 + FUN_140ac4c00 :486-496): keeps body/shadow hidden,
/// follows the observed target's position (snaps if distance &gt; 1000, else steps (len / 60) * 10 toward target; switches via
/// ObserveOther if the target proxy is missing or in state 0x3f), and flushes a pending camera id 100 target.</item>
/// <item>Input &amp; switching (vfunc_8 :319-323, ObservePrevious :356, ObserveNext :371, ObserveOther :386, FUN_140ac4c90 :499):
/// Space release cycles to ObserveNext; switching flushes state sync (MyPC::FUN_14152e0c0) and sends SpectateMushtopia mode 2
/// (SendOp 0xAB) throttled to 300 ms, ignoring switches to the current target.</item>
/// <item>Kill follow (FUN_140ac4dc0 :522-550): when NotifyKillPlayer reports the observed target died, switches to the killer
/// if present and distinct from the victim, else ObserveOther.</item>
/// </list>
/// All hot-path collections are reused so Tick and target switches allocate 0 B once warm.
/// </summary>
public sealed class StateObserverController
{
    /// <summary>StateObserver::vfunc_1 (@0x140ac5e90, stateobserver.cpp:559).</summary>
    public const int StateId = 0x3f;
    /// <summary>StateDead (0xc, statedead.cpp:104): leaving observer to dead keeps normal body and shadow hidden.</summary>
    public const int DeadStateId = 0xc;
    /// <summary>StateRevival (0x18, statedead.cpp:365): OnRevival clears IsDead before vfunc_59(0x18) (scenestategame.cpp:7397-7401) and StateObserver::vfunc_5(0x18) restores body and shadow (stateobserver.cpp:293-301).</summary>
    public const int RevivalStateId = 0x18;
    /// <summary>FUN_140ac4c90 (@0x140ac4c90, stateobserver.cpp:510): minimum ms between observer target switches.</summary>
    public const uint SwitchCooldownMs = 300;
    /// <summary>FUN_140ac48e0 (@0x140ac48e0, stateobserver.cpp:473): snap distance in client units.</summary>
    public const float SnapDistance = 1000f;
    /// <summary>FUN_140ac48e0 (:478-480): smooth follow step (len / 60) * 10.</summary>
    public const float FollowFrame = 60f, FollowSpeed = 10f;
    /// <summary>UIMainPlayerInfo::SetHideReason mask (stateobserver.cpp:411, :431).</summary>
    public const uint MainPlayerInfoHideMask = 8u;
    /// <summary>FUN_140ac4c00 (:493): camera setup id triggered when a pending target arrives.</summary>
    public const int PendingCameraId = 100;

    readonly List<ObservableProxy> proxyScratch = new();
    readonly List<long> candidateIds = new();
    bool localCameraTriggered;

    /// <summary>Whether the local player is currently in StateObserver (0x3f).</summary>
    public bool Active { get; private set; }
    /// <summary>m_spObserve->m_nTarget (GetObservedTargetId @0x140ac5ea0, stateobserver.cpp:565).</summary>
    public long TargetId { get; private set; }
    /// <summary>m_nPending (stateobserver.cpp:272, :486-496).</summary>
    public long PendingCameraTargetId { get; set; }
    /// <summary>m_nSwitchTick (stateobserver.cpp:258, :509-518).</summary>
    public uint SwitchTickMs { get; private set; }
    /// <summary>Next state id while <see cref="Leave"/> is running its exit callbacks, else 0.</summary>
    public int LeavingToState { get; private set; }

    /// <summary>GetTickCountMs2 (stateobserver.cpp:509).</summary>
    public Func<uint> NowMs = () => (uint)Environment.TickCount;
    /// <summary>Fills <paramref name="into"/> (cleared first) with all valid other-player proxies of kind 0 in the field.</summary>
    public Action<List<ObservableProxy>> FillProxies;
    /// <summary>Live PC client-space position by character id (WorldService::FUN_141bd1530 -> vfunc_18, :465-469); null when not spawned.</summary>
    public Func<long, Vector3?> FindLivePcPosition;
    /// <summary>Live PC object id by character id (WorldService::FUN_141bd1530 -> GetObjectId, :490-494); 0 when not spawned.</summary>
    public Func<long, int> FindLivePcObjectId;
    /// <summary>Current owner client-space position (m_pOwner->vfunc_18, :201, :470).</summary>
    public Func<Vector3> GetOwnerPosition;
    /// <summary>Sets owner client-space position (m_pOwner->vfunc_19, :475, :482).</summary>
    public Action<Vector3> SetOwnerPosition;
    /// <summary>Owner body hide/show (m_pOwner->vfunc_23, :287, :298, :311).</summary>
    public Action<bool> HideBody;
    /// <summary>Owner shadow off/on (m_pOwner->vfunc_31, :288, :299, :312).</summary>
    public Action<bool> SetShadow;
    /// <summary>Whether the owner is currently dead (DeadFlag / StateDead): leaving observer must not re-show body or shadow.</summary>
    public Func<bool> IsOwnerDead;
    /// <summary>Whether the owner died with revive-in-place (MODEPVP_DEAD, statedead.cpp:129-134): body stays visible while shadow stays off.</summary>
    public Func<bool> IsOwnerDeadReviveInPlace;
    /// <summary>Whether the owner has any PCBase hide reason (field HideMyPC, hideRider mount, buff alpha-0, spawn hide).</summary>
    public Func<bool> IsOwnerHidden;
    /// <summary>Whether the owner has buff alpha-0 hide reason (AdditionalCliList::ComputeAlphaBlending sets vfunc_31(false) + HideReason 3).</summary>
    public Func<bool> IsOwnerGhostHidden;
    /// <summary>Whether the owner is mounted (StateRide hides the rider's own simple shadow, statemanager.cpp:1103).</summary>
    public Func<bool> IsOwnerRiding;
    /// <summary>Owner nameplate hide on enter (vfunc_82()->FUN_140f48dc0(0), :283-285).</summary>
    public Action HideNameplate;
    /// <summary>CloseAllDialogs (:404).</summary>
    public Action CloseAllDialogs;
    /// <summary>ActionKeyManager::SetEnabled(0/1) (:405, :425).</summary>
    public Action<bool> SetActionKeyEnabled;
    /// <summary>UIDamageEffect (0x4e3c) FUN_141910660 (false) / FUN_141910700 (true) (:406-408, :426-428).</summary>
    public Action<bool> SetDamageEffectShown;
    /// <summary>UIMainPlayerInfo (0x4e5f) SetHideReason(8, show) (:409-411, :429-431).</summary>
    public Action<bool> SetMainPlayerInfoShown;
    /// <summary>CUIService::FUN_141add120(0x4e43, show) (:412, :432): UIQuestGuideDialog visibility.</summary>
    public Action<bool> SetQuestGuideVisible;
    /// <summary>CUIService::FUN_141add120(0x4e28, show) (:413, :433): UIGameMenuDialog visibility.</summary>
    public Action<bool> SetGameMenuVisible;
    /// <summary>MyPC::FUN_14152e0c0 (:512): flush pending state sync before sending SpectateMushtopia mode 2.</summary>
    public Action FlushSync;
    /// <summary>FUN_140710590 (:516): sends SpectateMushtopiaRequest (SendOp 0xAB mode 2).</summary>
    public Action<IOutPacket> Send;
    /// <summary>CameraMgr::FUN_140aecbb0(100, objectId, true) (:494): enters LocalCamera setup targeting objectId.</summary>
    public Action<int, int> TriggerCamera;
    /// <summary>CameraMgr::FUN_140aecbb0(100, 0, false): leaves LocalCamera setup entered by <see cref="TriggerCamera"/> on observer exit.</summary>
    public Action<int> ClearCamera;

    /// <summary>WrapIndex (@0x140ac4f90, stateobserver.cpp:135-143): wraps <paramref name="idx"/> into [0, <paramref name="count"/>), or -1 when empty.</summary>
    public static int WrapIndex(int count, int idx)
    {
        if (count == 0) return -1;
        idx %= count;
        if (idx < 0) idx += count;
        return idx;
    }

    /// <summary>StateObserver::vfunc_22 / vfunc_28 (@0x140ac4040 / @0x140ac40f0, stateobserver.cpp:326-341): true when the sync record's target id differs.</summary>
    public bool TargetDiffers(long syncedTargetId) => TargetId != syncedTargetId;

    /// <summary>StateObserver::vfunc_4 (@0x140ac3d60, stateobserver.cpp:268-290) + FUN_140ac45e0 (:397-415).</summary>
    public void Enter(long targetId)
    {
        TargetId = targetId;
        PendingCameraTargetId = 0;
        HideNameplate?.Invoke();
        HideBody?.Invoke(true);
        SetShadow?.Invoke(false);
        if (Active) return;
        Active = true;
        CloseAllDialogs?.Invoke();
        SetActionKeyEnabled?.Invoke(false);
        SetDamageEffectShown?.Invoke(false);
        SetMainPlayerInfoShown?.Invoke(false);
        SetQuestGuideVisible?.Invoke(false);
        SetGameMenuVisible?.Invoke(false);
    }

    /// <summary>Owner visibility state after leaving StateObserver (0x3f) to another state.</summary>
    public readonly record struct ExitVisibility(bool BodyShown, bool ShadowEnabled, bool ShadowVisible);

    /// <summary>
    /// Computes the body and shadow state that must hold after StateObserver::vfunc_5 (@0x140ac3ed0, stateobserver.cpp:293-301)
    /// hands off to <paramref name="nextState"/>:
    /// StateObserver::vfunc_5 restores body (vfunc_23(0)) and shadow (vfunc_31(true)) for any nextState != 0x3f before the
    /// next state's vfunc_4 runs (CStateManager::ChangeState, statemanager.cpp:304-314). Entering StateRevival (0x18) follows
    /// OnRevival clearing IsDead (scenestategame.cpp:7397-7401) and StateRevival::vfunc_4 (statedead.cpp:325-330) keeps body
    /// and shadow shown even while DeadFlag is still waiting on the HP PlayerStat; entering StateDead (0xc, statedead.cpp:129-142)
    /// or force-leaving while still dead keeps shadow disabled and body hidden (unless revive-in-place). PCBase hide reasons
    /// (pcbase.cpp:1188-1203) keep body and simple shadow hidden while still restoring shadow enabled unless buff alpha-0 ghost
    /// hide (additionalcli_2.cpp:512) disabled it; riding keeps the rider's simple shadow hidden.
    /// </summary>
    public static ExitVisibility ComputeExitVisibility(
        int nextState, bool deadFlag, bool isHidden, bool ghostHidden = false, bool riding = false, bool deadReviveInPlace = false)
    {
        bool dead = nextState == DeadStateId || (deadFlag && nextState != RevivalStateId);
        bool bodyShown = (!dead || deadReviveInPlace) && !isHidden;
        bool shadowEnabled = !dead && !ghostHidden;
        bool shadowVisible = !isHidden && !riding;
        return new ExitVisibility(bodyShown, shadowEnabled, shadowVisible);
    }

    /// <summary>StateObserver::vfunc_5 (@0x140ac3ed0, stateobserver.cpp:293-301) + FUN_140ac4760 (:418-435): does nothing when staying in 0x3f.</summary>
    public void Leave(int nextState)
    {
        if (!Active || nextState == StateId) return;
        Active = false;
        TargetId = 0;
        PendingCameraTargetId = 0;
        LeavingToState = nextState;
        try
        {
            if (localCameraTriggered)
            {
                localCameraTriggered = false;
                ClearCamera?.Invoke(PendingCameraId);
            }
            var vis = ComputeExitVisibility(
                nextState,
                IsOwnerDead?.Invoke() == true,
                IsOwnerHidden?.Invoke() == true,
                IsOwnerGhostHidden?.Invoke() == true,
                IsOwnerRiding?.Invoke() == true,
                IsOwnerDeadReviveInPlace?.Invoke() == true);
            if (vis.BodyShown) HideBody?.Invoke(false);
            if (vis.ShadowEnabled) SetShadow?.Invoke(true);
            SetActionKeyEnabled?.Invoke(true);
            SetDamageEffectShown?.Invoke(true);
            SetMainPlayerInfoShown?.Invoke(true);
            SetQuestGuideVisible?.Invoke(true);
            SetGameMenuVisible?.Invoke(true);
        }
        finally
        {
            LeavingToState = 0;
        }
    }

    /// <summary>Guaranteed exit for field change, relogin, or disconnect: leaves observer state and restores all HUD/player flags.</summary>
    public void ForceLeave() => Leave(1);

    /// <summary>StateObserver::GetTargetName (@0x140ac4170, stateobserver.cpp:344-353).</summary>
    public string GetTargetName()
    {
        if (TargetId == 0) return "";
        RefreshProxies();
        for (int i = 0; i < proxyScratch.Count; i++)
            if (proxyScratch[i].CharacterId == TargetId) return proxyScratch[i].Name ?? "";
        return "";
    }

    /// <summary>StateObserver::vfunc_3 (@0x140ac3f50, stateobserver.cpp:304-316): keeps owner hidden, follows target, flushes pending camera.</summary>
    public void Tick(bool ownerBodyVisible)
    {
        if (!Active) return;
        if (ownerBodyVisible)
        {
            HideBody?.Invoke(true);
            SetShadow?.Invoke(false);
        }
        FollowTarget();
        FlushPendingCamera();
    }

    /// <summary>StateObserver::FUN_140ac48e0 (@0x140ac48e0, stateobserver.cpp:438-483).</summary>
    void FollowTarget()
    {
        RefreshProxies();
        int idx = FindProxyById(TargetId);
        if (idx < 0 || proxyScratch[idx].StateId == StateId)
        {
            ObserveOtherFromLoaded();
            return;
        }
        Vector3 targetPos = FindLivePcPosition?.Invoke(TargetId) ?? proxyScratch[idx].Position;
        Vector3 ownerPos = GetOwnerPosition != null ? GetOwnerPosition() : Vector3.Zero;
        Vector3 dir = targetPos - ownerPos;
        float len = dir.Length();
        if (len > SnapDistance)
        {
            SetOwnerPosition?.Invoke(targetPos);
            return;
        }
        if (len > 0f)
        {
            float step = (len / FollowFrame) * FollowSpeed;
            Vector3 next = ownerPos + (dir / len) * step;
            SetOwnerPosition?.Invoke(next);
        }
    }

    /// <summary>StateObserver::FUN_140ac4c00 (@0x140ac4c00, stateobserver.cpp:486-496).</summary>
    void FlushPendingCamera()
    {
        if (PendingCameraTargetId == 0) return;
        int objId = FindLivePcObjectId?.Invoke(PendingCameraTargetId) ?? 0;
        if (objId == 0) return;
        TriggerCamera?.Invoke(PendingCameraId, objId);
        localCameraTriggered = true;
        PendingCameraTargetId = 0;
    }

    /// <summary>StateObserver::ObservePrevious (@0x140ac4270, stateobserver.cpp:356-368).</summary>
    public void ObservePrevious()
    {
        CollectObservableIds();
        if (candidateIds.Count == 0) return;
        int pos = IndexOfCandidate(TargetId);
        int idx = WrapIndex(candidateIds.Count, pos - 1);
        if (idx >= 0 && idx < candidateIds.Count) SwitchTo(candidateIds[idx]);
    }

    /// <summary>StateObserver::ObserveNext (@0x140ac43e0, stateobserver.cpp:371-383).</summary>
    public void ObserveNext()
    {
        CollectObservableIds();
        if (candidateIds.Count == 0) return;
        int pos = IndexOfCandidate(TargetId);
        int idx = WrapIndex(candidateIds.Count, pos + 1);
        if (idx >= 0 && idx < candidateIds.Count) SwitchTo(candidateIds[idx]);
    }

    /// <summary>StateObserver::ObserveOther (@0x140ac4550, stateobserver.cpp:386-394): nearest observable other player excluding current target.</summary>
    public void ObserveOther()
    {
        RefreshProxies();
        ObserveOtherFromLoaded();
    }

    /// <summary>The own field is a global session's Mushking Royale squad field; not when null.</summary>
    public Func<bool> SquadField;
    /// <summary>A character id is among the last Mushking Royale round's winners (CMapleSurvivalManager::GetWinners, global client only);
    /// not when null.</summary>
    public Func<long, bool> IsWinner;

    /// <summary>The nearest one; on a squad field only the own party's members (FindNearestObservableId, @gms 0x14059de00).</summary>
    void ObserveOtherFromLoaded()
    {
        bool squad = SquadField?.Invoke() == true;
        Vector3 ownerPos = GetOwnerPosition != null ? GetOwnerPosition() : Vector3.Zero;
        float bestDistSq = float.MaxValue;
        long bestId = 0;
        for (int i = 0; i < proxyScratch.Count; i++)
        {
            var p = proxyScratch[i];
            if (p.StateId == StateId || p.CharacterId == TargetId || p.CharacterId == 0 || squad && !p.PartyMember) continue;
            float dSq = Vector3.DistanceSquared(ownerPos, p.Position);
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                bestId = p.CharacterId;
            }
        }
        if (bestId != 0) SwitchTo(bestId);
    }

    /// <summary>StateObserver::FUN_140ac4c90 (@0x140ac4c90, stateobserver.cpp:499-519): throttled target switch sending SpectateMushtopia
    /// mode 2. In the global client (@gms 0x14059d8a0) a target among the round's winners also gets the final scene's camera.</summary>
    public bool SwitchTo(long targetId)
    {
        if (targetId == 0 || TargetId == targetId) return false;
        uint now = NowMs();
        if (unchecked(now - SwitchTickMs) < SwitchCooldownMs) return false;
        FlushSync?.Invoke();
        Send?.Invoke(new SpectateMushtopiaRequest(targetId));
        TargetId = targetId;
        SwitchTickMs = now;
        if (IsWinner?.Invoke(targetId) == true) PendingCameraTargetId = targetId;
        return true;
    }

    /// <summary>StateObserver::FUN_140ac4dc0 (@0x140ac4dc0, stateobserver.cpp:522-550): NotifyKillPlayer handler. On a squad
    /// field the killer is not watched, another squad mate is (@gms 0x14059da60).</summary>
    public void OnKillPlayer(string killerName, string victimName)
    {
        if (!Active || string.IsNullOrEmpty(victimName)) return;
        RefreshProxies();
        int victimIdx = FindProxyByName(victimName);
        if (victimIdx < 0 || proxyScratch[victimIdx].CharacterId != TargetId) return;
        if (string.Equals(victimName, killerName, StringComparison.Ordinal) || SquadField?.Invoke() == true)
        {
            ObserveOtherFromLoaded();
            return;
        }
        int killerIdx = string.IsNullOrEmpty(killerName) ? -1 : FindProxyByName(killerName);
        if (killerIdx >= 0) SwitchTo(proxyScratch[killerIdx].CharacterId);
        else ObserveOtherFromLoaded();
    }

    void RefreshProxies()
    {
        proxyScratch.Clear();
        FillProxies?.Invoke(proxyScratch);
    }

    void CollectObservableIds()
    {
        RefreshProxies();
        candidateIds.Clear();
        for (int i = 0; i < proxyScratch.Count; i++)
        {
            var p = proxyScratch[i];
            if (p.StateId == StateId || p.CharacterId == 0) continue;
            candidateIds.Add(p.CharacterId);
        }
    }

    int IndexOfCandidate(long id)
    {
        for (int i = 0; i < candidateIds.Count; i++)
            if (candidateIds[i] == id) return i;
        return candidateIds.Count;   // matches std::find returning end() -> pos == count (stateobserver.cpp:363, :378)
    }

    int FindProxyById(long id)
    {
        for (int i = 0; i < proxyScratch.Count; i++)
            if (proxyScratch[i].CharacterId == id) return i;
        return -1;
    }

    int FindProxyByName(string name)
    {
        for (int i = 0; i < proxyScratch.Count; i++)
            if (string.Equals(proxyScratch[i].Name, name, StringComparison.Ordinal)) return i;
        return -1;
    }
}
