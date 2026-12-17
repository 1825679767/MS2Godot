using System;
using Ms2.Formats.Model;

namespace Ms2.Ui.Hud;

/// <summary>
/// BannerAction (action key 0x19, client/ms2/actionkeyobject.cpp:2757-2857): polls the nearest living remote PC in
/// StateBanner (0x3b) within MicroGameMaxDistance (planar) and +/-50 height, displays the RPS or Couple Dance caption,
/// and invokes UIBanner::OnClick with a 300 ms debounce.
/// </summary>
public sealed class BannerActionState
{
    /// <summary>BannerAction::vfunc_5 (@0x14095ed00, actionkeyobject.cpp:2856).</summary>
    public const int ActionKey = 0x19;
    /// <summary>Client::Constants::MicroGameMaxDistance default (unit_1402ab440_constantsblocks.cpp:895).</summary>
    public const int DefaultMaxDistance = 300;
    /// <summary>BannerAction::FindNearestMicroGamePC (@0x14095edf0, actionkeyobject.cpp:2820-2821, 2838-2841).</summary>
    public const float MaxHeightDiff = 50.0f;
    /// <summary>BannerAction::vfunc_2 (@0x14095ec70, actionkeyobject.cpp:2788): minimum ms between clicks.</summary>
    public const uint ClickCooldownMs = 300;
    /// <summary>BannerAction::vfunc_6 (@0x14095ed20, actionkeyobject.cpp:2795-2807): caption string ids/keys.</summary>
    public const int CaptionDefaultId = 0x65c, CaptionRpsId = 0x65d;
    public const string CaptionCoupleDanceKey = "s_action_banner_couple_dance";

    /// <summary>BannerAction::m_n18 (actionkeyobject.cpp:2774): last polled UIBanner::Entity::FUN_140ba8700().</summary>
    public int BannerType { get; private set; }
    /// <summary>Object id of the last polled target PC (0 when none).</summary>
    public int TargetObjectId { get; private set; }
    /// <summary>BannerAction::m_n1c (actionkeyobject.cpp:2788): tick ms of the last click.</summary>
    uint lastClickTick;

    /// <summary>
    /// Candidate filter from BannerAction::FindNearestMicroGamePC (@0x14095edf0, actionkeyobject.cpp:2826-2851):
    /// living remote PC in state 0x3b within +/-50 Z and planar distance &lt;= <paramref name="maxDistance"/>.
    /// Updates <paramref name="bestDist"/> and returns true when this candidate is strictly closer.
    /// </summary>
    public static bool IsCloserCandidate(Vec3 myPos, Vec3 targetPos, int targetStateId, long targetHp, float maxDistance, ref float bestDist)
    {
        if (targetStateId != BannerState.StateId) return false;
        if (targetHp <= 0) return false;
        float dz = (float)(targetPos.Z - myPos.Z);
        if (dz > MaxHeightDiff || dz < -MaxHeightDiff) return false;
        float dx = (float)(targetPos.X - myPos.X);
        float dy = (float)(targetPos.Y - myPos.Y);
        float dist = MathF.Sqrt(dx * dx + dy * dy);
        if (dist > maxDistance) return false;
        if (dist >= bestDist) return false;
        bestDist = dist;
        return true;
    }

    /// <summary>IsWithinMicroGameDistance (@0x140b88470, statemicrogame.cpp:622-629): 3D distance &lt;= MicroGameMaxDistance.</summary>
    public static bool IsWithinMicroGameDistance(Vec3 a, Vec3 b, float maxDistance)
    {
        float dx = (float)(a.X - b.X);
        float dy = (float)(a.Y - b.Y);
        float dz = (float)(a.Z - b.Z);
        return MathF.Sqrt(dx * dx + dy * dy + dz * dz) <= maxDistance;
    }

    /// <summary>
    /// BannerAction::vfunc_1 (@0x14095eb80, actionkeyobject.cpp:2761-2777): checks local player eligibility
    /// (FUN_140b7f400 = <see cref="BannerState.CanJoinMicroGame"/>), nearest candidate (outside cube mode),
    /// and that the target holds a UIBanner::Entity (vfunc_87 != 0), recording its banner type (m_n18).
    /// </summary>
    public bool Poll(bool hasPlayer, bool canJoinMicroGame, bool inCubeMode, int nearestObjectId, bool hasBannerEntity, int bannerType)
    {
        if (!hasPlayer || !canJoinMicroGame || inCubeMode || nearestObjectId == 0 || !hasBannerEntity)
        {
            TargetObjectId = 0;
            return false;
        }
        TargetObjectId = nearestObjectId;
        BannerType = bannerType;
        return true;
    }

    /// <summary>
    /// BannerAction::vfunc_2 (@0x14095ec70, actionkeyobject.cpp:2779-2793): re-checks the nearest candidate and
    /// enforces the 300 ms cooldown (unsigned nNow - m_n1c &lt; 300), returning the object id to pass to UIBanner::OnClick,
    /// or 0 when blocked.
    /// </summary>
    public int TryActivate(bool hasPlayer, bool inCubeMode, int nearestObjectId, bool hasBannerUi, uint nowMs)
    {
        if (!hasPlayer || inCubeMode || nearestObjectId == 0 || !hasBannerUi) return 0;
        if (nowMs - lastClickTick < ClickCooldownMs) return 0;
        lastClickTick = nowMs;
        return nearestObjectId;
    }

    /// <summary>BannerAction::vfunc_6 (@0x14095ed20, actionkeyobject.cpp:2795-2807): caption for m_n18.</summary>
    public string Caption(Func<int, string> commonId, Func<string, string> commonKey) => BannerType switch
    {
        BannerState.BannerRps => commonId?.Invoke(CaptionRpsId) ?? "",
        BannerState.BannerCoupleDance => commonKey?.Invoke(CaptionCoupleDanceKey) ?? "",
        _ => commonId?.Invoke(CaptionDefaultId) ?? "",
    };

    /// <summary>Resets polled target and debounce state on field leave / session reset.</summary>
    public void Reset()
    {
        BannerType = 0;
        TargetObjectId = 0;
        lastClickTick = 0;
    }
}
