using System;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;

namespace Ms2Godot.Net;

// The skill magic guides (GuideObject type 2, CSkillMagicControlGuide): made, synced, released and removed by the server; the
// local player's guide is steered by the move input and sent back as GuideObjectSync (StatePcGuideObjectController).
public sealed partial class LiveSession
{
    /// <summary>The field's skill magic guides (<see cref="RemoteLayer.MagicGuides"/>), null before the first field.</summary>
    public SkillMagicGuides MagicGuides => remote?.MagicGuides;

    /// <summary>The own guide's remove (mode 1): RemoveCasterModels(tag, 1, 1) on the own magics of that tag.</summary>
    public event Action<long> MagicCasterRemoved;

    /// <summary>StatePcGuideObjectController's traffic limit (state.cpp:510-526): one GuideObjectSync each 100 ms at most.</summary>
    const int GuideSyncIntervalMs = 100;

    readonly GuideObjectSyncOut guideSyncOut = new() { Kind = (short)GuideObjectMessage.TypeSkillMagic };
    readonly StateSync guideSyncRecord = new() { State = GuideControlState };
    ulong guideSyncAtMs;
    System.Numerics.Vector3 guideSentPosition, guideSentInput;
    int guideSentId;

    /// <summary>StateSkillMagicControl's state id (0x41), the state the guide's record carries.</summary>
    const byte GuideControlState = 0x41;

    /// <summary>
    /// CSceneStateGame::OnGuideObject (scenestategame.cpp:12256-12366) for type 2. Create (mode 0): the owner pc found by its
    /// character id, else dropped (:12268); CSkillMagicControlGuide::vfunc_127 releases the owner's current guide, puts the new one
    /// in its slot, and for another player makes a magic model per tag at the guide (<see cref="RemoteLayer.OnMagicGuideCreate"/>).
    /// The camera stays on the local player: vfunc_127 and ReleaseGuide move it (FocusConstructionGuideCamera, FUN_14152a700)
    /// only with m_bControl (+0xdc4, cubecraft_1.cpp:1347, :1387), which the constructor clears and nothing in the client sets. Remove (mode 1, vfunc_128):
    /// ReleaseGuide when it is the owner's current guide, then RemoveCasterModels(tag, 1, 1); then, as for every guide type, the own
    /// pc's active cube craft ends (SendCraftModeOff + text 0xbb2, :12334-12338). Sync (mode 2): another player's
    /// guide takes the last record's point and facing. Release (mode 3): ReleaseGuide.
    /// Returns whether the packet was a skill magic guide's (handled here).
    /// </summary>
    bool OnMagicGuideObject(GuideObjectMessage m)
    {
        var guides = MagicGuides;
        switch (m)
        {
            case GuideObjectMessage.Create c when c.Type == GuideObjectMessage.TypeSkillMagic:
            {
                if (guides == null || c.Magic == null) return true;
                bool local = c.OwnerUid == CharacterId;
                if (local ? player == null || !IsInstanceValid(player) : remote?.HasCharacter(c.OwnerUid) != true) return true;
                var skill = CaptionTables().Skills.GetSkillData((uint)c.Magic.SkillId);
                var at = new System.Numerics.Vector3(c.Position.X, c.Position.Y, c.Position.Z);
                var dir = new System.Numerics.Vector3(c.Direction.X, c.Direction.Y, c.Direction.Z);
                var g = guides.Create(c.GuideId, c.OwnerUid, local, at, dir, c.Magic, skill, out var released);
                // PCBase::vfunc_10 (pcbase.cpp:905-925): the guide's own controller at the create point, which its steps sweep
                // (Movement.GuideBody). Only the own guide that can move gets one here: another player's guide takes the
                // syncs' points (no sweep), and one with maxDistance 0 never steps (vfunc_125 returns).
                if (local && g.MaxDistance != 0f && player.GetParent() is Field field)
                {
                    var body = Movement.GuideBody.Create(field, field.FaceGrids, player.BoundsMin, player.BoundsMax, at);
                    body.ForceRegions = player.ForceRegions;   // the guide's vfunc_68 meets the same zones (FUN_141bc8420)
                    body.ForceNpcs = player.ForceNpcs;
                    g.Mover = body;
                }
                if (local) guideSentId = 0;
                else remote.OnMagicGuideCreate(c.OwnerUid, skill, c.Magic, at, dir, CaptionTables().MagicPaths);
                if (LiveCheck) GD.Print($"live: magic guide create {c.GuideId} tag {c.Magic.TagId} skill {c.Magic.SkillId} {(local ? "own" : "other")} at ({at.X:F0},{at.Y:F0},{at.Z:F0}) speed {g.Speed} range {g.MaxDistance}{(released != null ? $", released {released.GuideId}" : "")}");
                return true;
            }
            case GuideObjectMessage.Remove rm:
            {
                var g = guides?.Get(rm.GuideId, rm.OwnerUid);
                if (g == null) return false;   // not a skill guide: the construction guide's remove
                guides.Remove(rm.GuideId, rm.OwnerUid);
                int ended = g.Local ? 0 : remote.RemoveMagicCaster(g.TagId);
                if (g.Local) MagicCasterRemoved?.Invoke(g.TagId);
                // the mode's end runs for every guide type: the own pc's active craft ends (scenestategame.cpp:12334-12338)
                if (CubeCraft.GuideRemovedEndsCraft(g.Local, Me.Dead)) EndCraftForRemovedGuide();
                if (LiveCheck) GD.Print($"live: magic guide remove {rm.GuideId} tag {g.TagId} {(g.Local ? "own" : $"other, {ended} magic(s) ended")}");
                return true;
            }
            case GuideObjectMessage.Sync sy:
            {
                var g = guides?.Get(sy.GuideId);
                if (g == null) return false;
                if (!g.Local && sy.Records.Count > 0)
                {
                    var r = sy.Records[sy.Records.Count - 1];
                    g.Position = new System.Numerics.Vector3(r.Position.X, r.Position.Y, r.Position.Z);
                    float yaw = Mathf.DegToRad(r.Rotation / 10f);
                    g.Forward = new System.Numerics.Vector3(MathF.Sin(yaw), -MathF.Cos(yaw), 0f);
                }
                return true;
            }
            case GuideObjectMessage.Release rl:
            {
                var g = guides?.Release(rl.GuideId, rl.OwnerUid);
                if (g == null) return guides?.Get(rl.GuideId, rl.OwnerUid) != null;
                if (LiveCheck) GD.Print($"live: magic guide release {rl.GuideId} tag {g.TagId} {(g.Local ? "own" : "other")}");
                return true;
            }
        }
        return false;
    }

    /// <summary>StateSkill::vfunc_5 (stateskill.cpp:556-561): the end of the own cast <paramref name="castId"/> of a magic control
    /// skill releases the own guide whose tag is that cast id (<see cref="SkillMagicGuides.ReleaseCast(SkillData, long)"/>).</summary>
    public void ReleaseOwnMagicGuide(SkillData skill, long castId)
    {
        var g = MagicGuides?.ReleaseCast(skill, castId);
        if (g == null) return;
        if (LiveCheck) GD.Print($"live: magic guide {g.GuideId} released by the end of cast {castId}");
    }

    /// <summary>
    /// One frame of the local player's guide: StateSkillMagicControl::vfunc_3 (stateskillmagiccontrol.cpp:83-100) steps it by the
    /// move input through its own controller (<see cref="SkillMagicGuide.Step"/>, <see cref="Movement.GuideBody"/>), and StatePcGuideObjectController::vfunc_0 (state.cpp:510-526) sends its
    /// record (state 0x41, its point, facing, move input and camera mode) at most each 100 ms while it changes. No allocation but
    /// the send's.
    /// </summary>
    void TickMagicGuide(double delta)
    {
        var g = MagicGuides?.OwnCurrent();
        if (g == null || player == null || !IsInstanceValid(player)) return;
        var input = player.SkillSteer;
        var moveInput = new System.Numerics.Vector3(-input.X, input.Y, 0f);   // MoveInputDir: the record's move input
        g.Step(player.SteerDirection(input), moveInput, (float)delta);
        ulong now = Time.GetTicksMsec();
        if (now - guideSyncAtMs < GuideSyncIntervalMs) return;
        if (guideSentId == g.GuideId && g.Position == guideSentPosition && moveInput == guideSentInput) return;
        guideSyncAtMs = now;
        guideSentId = g.GuideId;
        guideSentPosition = g.Position;
        guideSentInput = moveInput;
        SendMagicGuideSync(g, moveInput);
    }

    void SendMagicGuideSync(SkillMagicGuide g, System.Numerics.Vector3 moveInput)
    {
        var r = guideSyncRecord;
        r.Position = new Vector3S((short)g.Position.X, (short)g.Position.Y, (short)g.Position.Z);
        short yaw = (short)(Mathf.RadToDeg(MathF.Atan2(g.Forward.X, -g.Forward.Y)) * 10f);
        r.Rotation = r.Rotation2 = yaw;
        r.Animation = Ms2.Net.Replay.SyncRecord.PackMove(moveInput.X, moveInput.Y, out float f1, out float f2);
        r.Float1 = f1; r.Float2 = f2;
        r.Speed = default;   // m_pos48 = NiPoint3::ZERO (CGuideObject::vfunc_126, cubecraft_1.cpp:438), not the pc's camera
        r.Unknown1 = (byte)(player.CameraModeType?.Invoke() ?? 2);
        r.Unknown3 = 0;
        var records = guideSyncOut.Records;
        records.Clear();
        records.Add((r, game.Session.ServerTick));   // m_nAC = GetServerTick (cubecraft_1.cpp:442), as the pc's own records
        Send(guideSyncOut);
        if (LogPackets) GD.Print($"live: GuideObjectSync sent, guide {g.GuideId} pos ({r.Position.X},{r.Position.Y},{r.Position.Z}) move 0x{r.Animation:x2}");
    }
}
