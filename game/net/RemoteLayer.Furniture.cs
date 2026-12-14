using Godot;
using Ms2.Ui;

namespace Ms2Godot.Net;

/// <summary>
/// Remote-PC StateUseFurniture (state 0x29, stateusefurnituredata.cpp:167-358): the enter (vfunc_4, :167-204) plays the
/// cube's animation, emotion and kept start effect; the pose on the cube's bone (vfunc_3, :207-284) runs every frame
/// (<see cref="Ms2.Net.Replay.RemotePcStates.FurnitureFrame"/>), so the next record's correction does not take the PC off the
/// furniture; the exit (vfunc_5, :318-358) stops the start effect, plays the end effect once and, with the cube, puts the
/// PC back on its saved position, upright with its current yaw.
/// </summary>
public partial class RemoteLayer
{
    readonly Dictionary<int, UseFurnitureState> remoteFurniture = new();

    /// <summary>The cube entity's bone in the world (<c>pNode->GetObjectByName(m_strStr98)</c>, :237-241), from the field's
    /// cube layer; <see cref="UseFurnitureState.BoneFind.NoNode"/> for a cube the layer does not draw.</summary>
    public UseFurnitureState.BoneLookup FurnitureBone;

    /// <summary>The cube entity's active sequence time (vfunc_3, :212-229), from the field's cube layer.</summary>
    public UseFurnitureState.SequenceTimeLookup FurnitureCubeTime;

    void OnRemoteFurnitureEntered(Remote r, string key)
    {
        if (r?.Pc == null) return;
        if (!remoteFurniture.TryGetValue(r.ObjectId, out var st))
            remoteFurniture[r.ObjectId] = st = new UseFurnitureState();
        // an entry over a kept one: its start effect stops first
        if (st.ActiveEffectHandle != 0) { StopKeptEffect(st.ActiveEffectHandle); st.ActiveEffectHandle = 0; }
        var cubes = LiveSession.Instance?.FieldCubeCells()?.Functions;
        var enter = st.Enter(key, cubes, r.Pc.Position);
        if (!string.IsNullOrEmpty(enter.EmotionId))
            r.Pc.Face(enter.EmotionId);
        if (!string.IsNullOrEmpty(enter.Animation))
        {
            // the sequence already playing is not played again (animationmanager.cpp:274-275): no AnimActivated
            bool starts = !r.Pc.IsNamed(enter.Animation) || r.Pc.Anim?.IsPlaying() != true;
            if (r.Pc.PlayNamed(enter.Animation, 1f) && starts) st.AnimationStarted(r.Pc.PlayingSequenceName, r.Pc.Clock, r.Pc.StartedBlend);
        }
        if (!string.IsNullOrEmpty(enter.StartEffect) && r.Visual != null)
            st.ActiveEffectHandle = SpawnKeptEffect(enter.StartEffect, r.Visual, Ms2.Audio.SoundMusicEffectState.CasterOtherPc);
        RemoteFurnitureFrame(r);
    }

    /// <summary>StateUseFurniture::vfunc_3 for a remote PC, each frame: once after the furniture sequence activated, its
    /// time from the cube's sequence (:212-229); with the cube and <c>firstUsePCMove</c> the PC on the bone; the cube gone
    /// from the field leaves to StateIdle (:278-283); a node without the bone does nothing.</summary>
    void RemoteFurnitureFrame(Remote r)
    {
        if (r?.Pc == null || !remoteFurniture.TryGetValue(r.ObjectId, out var st)) return;
        if (!st.Active || !st.HasCube) return;
        if (st.TakePhaseSync(FurnitureCubeTime, out double cubeTime)) r.Pc.SyncSequenceTime(cubeTime);
        if (st.ActivationPending) st.TickActivation(r.Pc.Clock, r.Pc.PlayingSequenceName, r.Pc.BlendHolds);
        if (!st.UsePcMove) return;
        var cube = LiveSession.Instance?.FieldCubeCells()?.Functions?.Find(st.FurnitureKey);
        if (cube == null) { r.Pc.States.ChangeState(Ms2.Net.Replay.RemotePcStates.StateIdle); return; }
        System.Numerics.Vector3 bonePos = default;
        System.Numerics.Matrix4x4 boneRot = default;
        var find = FurnitureBone != null
            ? FurnitureBone(st.FurnitureKey, st.BoneName, out bonePos, out boneRot)
            : UseFurnitureState.BoneFind.NoNode;
        if (find == UseFurnitureState.BoneFind.NoBone) return;
        var pose = find == UseFurnitureState.BoneFind.Found
            ? UseFurnitureState.ComputeBonePose(bonePos, boneRot, st.Translation, st.RotationDeg)
            : UseFurnitureState.ComputeBonePose(cube.Position, cube.Rotation, st.Translation, st.RotationDeg);
        r.Pc.Position = pose.Position;
        r.Pc.RotationZ = pose.EulerDeg.Z;
        if (r.Pc.Visual != null) r.Pc.Visual.Quaternion = Player.Ms2Rotation(pose.Rotation).GetRotationQuaternion();
    }

    void OnRemoteFurnitureLeft(Remote r)
    {
        if (r?.Pc == null || !remoteFurniture.TryGetValue(r.ObjectId, out var st)) return;
        var exit = st.Exit(isOwnPc: false);
        if (!exit.WasActive) return;
        if (exit.StopEffectHandle != 0) StopKeptEffect(exit.StopEffectHandle);
        // firstEffectEnd is played once (InsertEffect, :325-332)
        if (!string.IsNullOrEmpty(exit.EndEffect) && r.Visual != null)
            ReleaseKeptEffect(SpawnKeptEffect(exit.EndEffect, r.Visual, Ms2.Audio.SoundMusicEffectState.CasterOtherPc));
        // with the cube, the saved position (:336-347); upright with the current yaw (:349-355)
        if (exit.HadCube) r.Pc.Position = exit.RestorePosition;
        float yaw = r.Pc.RotationZ;
        r.Pc.RotationZ = yaw;   // the setter puts the visual back to the yaw alone
        r.Pc.States.TargetYaw = yaw;
        // the face is not rested here (vfunc_5 has no rest): StateIdle's entry rests it (stateidle.cpp:190)
    }

    void ClearRemoteFurniture(int objectId)
    {
        if (!remoteFurniture.Remove(objectId, out var st)) return;
        var exit = st.Exit(isOwnPc: false);
        if (exit.StopEffectHandle != 0) StopKeptEffect(exit.StopEffectHandle);
    }

    /// <summary>The field's remote PCs go with the layer: their kept start effects with them.</summary>
    void ClearAllRemoteFurniture()
    {
        foreach (var st in remoteFurniture.Values)
        {
            var exit = st.Exit(isOwnPc: false);
            if (exit.StopEffectHandle != 0) StopKeptEffect(exit.StopEffectHandle);
        }
        remoteFurniture.Clear();
    }
}
