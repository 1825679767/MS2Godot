using System;
using Godot;

namespace Ms2Godot.Net;

// UIBanner's players (PC::vfunc_87 @0x141657600: a PC's banner, MyPC's too through PC's).
public sealed partial class RemoteLayer
{
    /// <summary>The banner layer's player of an object id: the local player or another player (an npc has no banner,
    /// PCBase::vfunc_87 returns none). Its node is "Eff_Foot_World" (UIBanner::Entity::vfunc_2 @0x140ba8340).</summary>
    LiveBanners.Target? BannerTarget(int objectId)
    {
        if (objectId == Tracker.SelfObjectId)
        {
            if (LiveSession.Instance?.OwnPlayer is not { } p || !IsInstanceValid(p)) return null;
            var dummies = Dummies().Pc(p.Gender);
            return new(p, () => World.DummyAnchor.Point(dummies, Ms2.Ui.Hud.BannerController.Node,
                    p.Visual?.GetNodeOrNull<Node3D>(ModelPath), p.RootName) ?? p.GlobalPosition,
                LiveSession.Instance?.CharacterId ?? 0, () => p.DeadFlag);
        }
        if (users.TryGetValue(objectId, out var r) && r.Root != null && IsInstanceValid(r.Root))
            return new(r.Root, r.FootAnchor ?? r.Anchor, r.CharacterId, () => r.Pc?.States.Dead ?? false);
        return null;
    }

    /// <summary>
    /// BannerAction::FindNearestMicroGamePC (@0x14095edf0, actionkeyobject.cpp:2809-2854): nearest living remote PC in
    /// StateBanner (0x3b) within +/-50 Z and planar <paramref name="maxDistance"/>. Zero allocations.
    /// </summary>
    public int FindNearestBannerPc(Ms2.Formats.Model.Vec3 myPos, float maxDistance)
    {
        int bestId = 0;
        float bestDist = float.MaxValue;
        foreach (var r in users.Values)
        {
            if (r.Root == null || !IsInstanceValid(r.Root) || r.Pc == null) continue;
            var pos = World.FieldPortals.ToMs2(r.Root.GlobalPosition);
            if (Ms2.Ui.Hud.BannerActionState.IsCloserCandidate(myPos, pos, r.Pc.States.Cur, r.HpCur, maxDistance, ref bestDist))
                bestId = r.ObjectId;
        }
        return bestId;
    }
}
