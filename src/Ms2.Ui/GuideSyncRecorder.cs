using System.Numerics;
using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// A local guide's StatePcGuideObjectController (state.cpp:396-526) as CGuideObject::vfunc_126 (@0x1410a1340,
/// cubecraft_1.cpp:419-447) drives it each scene tick for the own pc's guides (CSceneStateGame, scenestategame.cpp:1370-1375),
/// with the client's default -optimizeUserSync 1 (the current record stays after it went out and is not sent twice).
/// Each tick the current record ages by the frame (FUN_1417b76b0); an unsent one goes out once its age reaches the traffic
/// limit (IsRecordDue, :411-423). A new record is made when there is none, or when the guide's move input (m_pos98) is not
/// the current record's or its state changed (the state manager's vfunc_22 is State's, 0, for StateFloat); an unsent
/// current record goes out first (vfunc_0, :510-526). A record carries the state, the point, the rotation, the move input
/// (zero while the guide is busy at the edge of the build cells, :446-447), no speed (m_pos48 ZERO, :438), the camera mode
/// type, the target yaw, the server tick it was made at and m_nA0 unset.
/// Two deviations, both at the edge, where the client compares the held record with m_pos98 and not with the input the record
/// carries (vfunc_126, :426-428 against :446-447). A guide that flies against the edge with the key still pressed makes no record
/// there, so on the other clients it flies on by 350 a second until the key is let go, then jumps back; here the guide's halt is a
/// record as any other (no input, the point it stands at). And a move key pressed while the guide is already at the edge makes a
/// record each tick, with no frame cap a GuideObjectSync per frame; here the record that holds the zeroed input is kept, as
/// the guide does not move. Every other record is made as the client makes it.
/// Two records, reused; no allocation per tick.
/// </summary>
public sealed class GuideSyncRecorder
{
    /// <summary>CTrafficOptimizer::GetTrafficLimit with no TrafficOptimizer game event: MIN_TRAFFIC, 100 ms.</summary>
    public int TrafficLimitMs = 100;

    readonly StateSync[] records = { new(), new() };
    readonly int[] ticks = new int[2];
    readonly float[] times = new float[2];
    readonly bool[] sent = new bool[2];
    readonly Vector3[] inputs = new Vector3[2];
    int current = -1;

    /// <summary>ClearRecords (state.cpp:403-407): no current record.</summary>
    public void Clear() => current = -1;

    /// <summary>The current record, null when there is none.</summary>
    public StateSync Current => current < 0 ? null : records[current];

    /// <summary>
    /// One tick: <paramref name="seconds"/> the frame, <paramref name="state"/> the guide's state id, <paramref name="moveInput"/>
    /// its m_pos98, <paramref name="busy"/> m_bBusy, <paramref name="position"/> vfunc_18, <paramref name="rotZ"/> vfunc_20's
    /// z and the target yaw (degrees), <paramref name="cameraMode"/> the camera mode type, <paramref name="serverTick"/> the
    /// server tick now. Returns the record to send this tick (one at most) with the tick it was made at, its age in
    /// Unknown3 (WriteShortDivScaled(m_fTime, 1000), statesyncobject.cpp:126); null when nothing goes out.
    /// </summary>
    public StateSync Tick(float seconds, byte state, Vector3 moveInput, bool busy, Vector3 position, float rotZ, byte cameraMode,
        int serverTick, out int recordTick)
    {
        StateSync send = null;
        recordTick = 0;
        if (current >= 0)
        {
            times[current] += seconds;
            if (!sent[current] && (int)(times[current] * 1000f) >= TrafficLimitMs) send = Flush(out recordTick);
        }
        var input = busy ? Vector3.Zero : moveInput;
        if (current >= 0 && records[current].State == state && inputs[current] == input) return send;   // busy: see the deviations above
        if (current >= 0 && !sent[current]) send = Flush(out recordTick);
        int next = current == 0 ? 1 : 0;
        var r = records[next];
        r.State = state;
        r.SubState = 0;
        r.Position = new Vector3S((short)position.X, (short)position.Y, (short)position.Z);
        r.Rotation = r.Rotation2 = (short)(rotZ * 10f);
        r.Animation = Ms2.Net.Replay.SyncRecord.PackMove(input.X, input.Y, out float f1, out float f2);
        r.Float1 = f1; r.Float2 = f2;
        r.Speed = default;
        r.Unknown1 = cameraMode;
        r.Unknown3 = 0;
        r.Flags = StateSync.Flag.None;
        r.SyncNumber = int.MaxValue;
        inputs[next] = input;
        times[next] = 0f;
        sent[next] = false;
        ticks[next] = serverTick;
        current = next;
        return send;
    }

    StateSync Flush(out int recordTick)
    {
        var r = records[current];
        sent[current] = true;
        r.Unknown3 = (short)(times[current] * 1000f);
        recordTick = ticks[current];
        return r;
    }
}
