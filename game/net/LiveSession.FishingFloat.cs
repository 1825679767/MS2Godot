using System;
using Godot;
using Ms2.Net.Packets;

namespace Ms2Godot.Net;

// The own fishing float's steering: CFishingGuideObject (GuideObject type 1) runs StateFishingFloat (0x2e) on its own
// controller, the move keys of the pc in StateFishing are its move target, and its records go back as GuideObjectSync.
public sealed partial class LiveSession
{
    readonly GuideObjectSyncOut floatSyncOut = new() { Kind = (short)GuideObjectMessage.TypeFishing };
    readonly StateSync floatSyncRecord = new() { State = (byte)Ms2.Ui.FishingState.StateFishingFloatId };
    readonly RayQuery floatProbeRay = RayQuery.CastRay(Ms2.Ui.FishingState.FloatProbeGroups);
    Movement.GuideBody floatBody;
    ulong floatSyncAtMs;
    System.Numerics.Vector3 floatSentPosition, floatSentInput, floatForward = new(0f, -1f, 0f);
    long floatSentId;

    /// <summary>
    /// One frame of the own float. StateFishingFloat::vfunc_8 (@0x140ddc180, statefishingdata.cpp:597-607) takes the owner's
    /// move direction (Unk_PCMove FUN_141683900) as the float's move target only in sub state 0x7a; vfunc_3 (@0x140ddbff0,
    /// :583-595) steps it by CalcMoveDirectionNoYaw(target) * 3.5 m/s * dt through the guide's controller (vfunc_68 with
    /// bNoVelocity; PCBase::vfunc_10's controller, <see cref="Movement.GuideBody"/>) when FUN_140ddc4b0 allows the step
    /// (<see cref="Ms2.Ui.FishingState.FloatProbeAllows"/>), which may first set the float on the water's height. The
    /// record goes out as CGuideObject::vfunc_126 (cubecraft_1.cpp:420-447) makes it, at most each 100 ms while it changes.
    /// Ours: outside 0x7a the target is taken as zero (the client keeps the last 0x7a target, which would carry the float
    /// off the bitten cube while a key is held through the bite). No allocation but the send's.
    /// </summary>
    void TickFishingFloat(double delta)
    {
        var g = Fishing.FindGuideByOwner(CharacterId);
        if (g == null || Fishing.FloatPosition is not { } pos || player == null || !IsInstanceValid(player)
            || player.State != Player.MoveState.Fishing)
        {
            ReleaseFloatBody();
            return;
        }
        var input = Fishing.GuideSub == Ms2.Ui.FishingState.FloatIdle ? player.FishingSteer : Vector2.Zero;
        var moveInput = new System.Numerics.Vector3(-input.X, input.Y, 0f);   // MoveInputDir: the record's move input
        var dir = player.SteerDirection(input);
        if (dir != System.Numerics.Vector3.Zero)
        {
            if (floatBody?.Alive != true && player.GetParent() is Field field)
            {
                floatBody?.Dispose();
                floatBody = Movement.GuideBody.Create(field, field.FaceGrids, player.BoundsMin, player.BoundsMax, pos);
            }
            floatForward = dir;
            if (FloatProbe(pos, dir, out var place))
            {
                if (place is { } p) { floatBody?.Place(p); pos = p; }
                var step = dir * (Ms2.Ui.FishingState.FloatSpeed * (float)delta);
                var moved = floatBody != null ? floatBody.Move(step) : pos + step;
                if (moved != Fishing.FloatPosition)
                {
                    Fishing.MoveOwnFloat(CharacterId, moved);
                    FishingFloatMoved();
                }
            }
        }
        ulong now = Time.GetTicksMsec();
        if (now - floatSyncAtMs < (ulong)TrafficOptimizer.GuideLimit()) return;   // the guide object limit (GetTrafficLimit, FUN_14087d500)
        var at = Fishing.FloatPosition ?? pos;
        if (floatSentId == g.GuideId && at == floatSentPosition && moveInput == floatSentInput) return;
        floatSyncAtMs = now;
        floatSentId = g.GuideId;
        floatSentPosition = at;
        floatSentInput = moveInput;
        SendFishingFloatSync(g, at, moveInput);
    }

    /// <summary>FUN_140ddc4b0 (@0x140ddc4b0, statefishingdata.cpp:635-672): the ray from 30 ahead of the float at the owner's
    /// height + 150 straight down on groups 0x301 (the collision layers are the group bits), then the hit's checks.</summary>
    bool FloatProbe(System.Numerics.Vector3 pos, System.Numerics.Vector3 dir, out System.Numerics.Vector3? place)
    {
        place = null;
        var world = player.GetWorld3D();
        if (world == null) return false;
        var o = Ms2.Ui.FishingState.FloatProbeOrigin(pos, dir, player.GlobalPosition.Y);
        // m_maxDist 0: no limit; NearestDown also hits a face near the origin, as the client's CastRay does
        if (floatProbeRay.NearestDown(world.DirectSpaceState, new Vector3(o.X, o.Z, -o.Y), 100000f, default,
                Ms2.Ui.FishingState.FloatProbeGroups) is not { } hit)
            return Fishing.FloatProbeAllows(pos, false, false, 0, default, out place);
        // the hit's entity (a shape with no entity has no tag ground) and its PropCollisionGroup (0xada5c5d2)
        var collider = GodotObject.InstanceFromId(hit.ColliderId);
        var tag = ColliderTags.Of(collider, hit.Shape);
        bool entity = tag.Ground != null;
        int kind = entity ? ColliderTags.EntityGroup(collider, tag) : 0;
        var h = hit.Position;
        return Fishing.FloatProbeAllows(pos, true, entity, kind, new System.Numerics.Vector3(h.X, -h.Z, h.Y), out place);
    }

    /// <summary>CGuideObject::vfunc_126 (cubecraft_1.cpp:420-447): state 0x2e with the float's sub state, its point,
    /// facing, the owner's move input, m_pos48 zero, the camera mode and the server tick.</summary>
    void SendFishingFloatSync(Ms2.Ui.FishingState.GuideEntry g, System.Numerics.Vector3 at, System.Numerics.Vector3 moveInput)
    {
        var r = floatSyncRecord;
        r.SubState = (byte)(Fishing.GuideSub != 0 ? Fishing.GuideSub : Ms2.Ui.FishingState.FloatIdle);
        r.Position = new Vector3S((short)at.X, (short)at.Y, (short)at.Z);
        short yaw = (short)(Mathf.RadToDeg(MathF.Atan2(floatForward.X, -floatForward.Y)) * 10f);
        r.Rotation = r.Rotation2 = yaw;
        r.Animation = Ms2.Net.Replay.SyncRecord.PackMove(moveInput.X, moveInput.Y, out float f1, out float f2);
        r.Float1 = f1; r.Float2 = f2;
        r.Speed = default;
        r.Unknown1 = (byte)(player.CameraModeType?.Invoke() ?? 2);
        r.Unknown3 = 0;
        var records = floatSyncOut.Records;
        records.Clear();
        records.Add((r, game.Session.ServerTick));
        Send(floatSyncOut);
        if (LiveCheck) GD.Print($"live: fishing float sync guide {g.GuideId} pos ({r.Position.X},{r.Position.Y},{r.Position.Z}) cell {Fishing.FloatCell}");
    }

    /// <summary>The float's controller goes with the guide, the state or the field.</summary>
    void ReleaseFloatBody()
    {
        if (floatBody == null) return;
        floatBody.Dispose();
        floatBody = null;
        floatSentId = 0;
    }
}
