using System;
using Godot;

namespace Ms2Godot.Net;

/// <summary>
/// The census's check of the baked players against the skeleton route (MS2_CENSUS_BAKE_CHECK): each frame, after every
/// node's process (so after the AnimationPlayers stepped), one baked player in turn has each bone the bake draws compared
/// with the bone the skeleton route would draw: its clip sampled at the AnimationPlayer's position. Only the bones whose
/// chain the clip turns (a rotation track on the bone and every parent): a part with no track is where an earlier clip left
/// it on the skeleton route and at the bake's fill on the bake. Outside the fades against a
/// mid-frame tolerance (2% of the body's longest side / 15 deg); in a fade the mixer's local blend of the two clips
/// (at the bake's weight and positions) against the bake's skeleton-space one, reported apart (the bake blends in skinning
/// space). The census fails (<see cref="CheckFailure"/>) on a frame over the tolerance, too few frames
/// compared, or a swap over <see cref="CheckMaxSwapMs"/>.
/// </summary>
public sealed partial class RemoteBakes
{
    /// <summary>Set by the census before the remotes spawn.</summary>
    public static bool Check;
    public static long CheckFrames, CheckOver, CheckClipDiffers, CheckFadeFrames;
    public static double CheckWorstPos, CheckWorstRot, CheckWorstPhase, CheckTol, CheckFadePos, CheckFadeRot, CheckSumPos;
    public static int CheckBones, CheckBonesOf;
    public static string CheckWorstAt = "-", CheckFadeAt = "-";
    int checkAt;
    bool checkQueued;

    /// <summary>Clears the check's results (the census's measure start).</summary>
    public static void ResetCheck()
    {
        CheckFrames = CheckOver = CheckClipDiffers = CheckFadeFrames = 0;
        CheckWorstPos = CheckWorstRot = CheckWorstPhase = CheckFadePos = CheckFadeRot = CheckSumPos = 0;
        CheckWorstAt = CheckFadeAt = "-";
    }

    void QueueCheck()
    {
        if (!Check || checkQueued || slots.Count == 0) return;
        checkQueued = true;
        Callable.From(RunCheck).CallDeferred();
    }

    void RunCheck()
    {
        checkQueued = false;
        double now = AnimClock.Now;
        for (int tries = 0; tries < slots.Count; tries++)
        {
            var s = slots[checkAt++ % slots.Count];
            if (s.Player == null || s.Gen == null || !GodotObject.IsInstanceValid(s.Skel) || !GodotObject.IsInstanceValid(s.Pc.Anim)) continue;
            var p = s.Pc.Anim;
            if (s.MirrorDue) continue;
            string key = p.AssignedAnimation;
            if (string.IsNullOrEmpty(key) || !s.Gen.Seq.TryGetValue(key, out int seq)) continue;
            if (s.Player.Current == null || s.Player.Current.SeqId != seq) { CheckClipDiffers++; continue; }
            var anim = s.Gen.Body.Lib.GetAnimation(key);
            if (anim == null) continue;
            var (prev, prevSec, w) = s.Player.FadeAt(now);
            Godot.Animation from = null;
            if (prev != null)
            {
                if ((uint)prev.SeqId >= (uint)s.Gen.Keys.Length || (from = s.Gen.Body.Lib.GetAnimation(s.Gen.Keys[prev.SeqId])) == null) continue;
            }
            else if (!Quiet(s, now)) continue;   // the player's own blend with no bake fade: not comparable
            Compare(s, anim, p.CurrentAnimationPosition, from, prevSec, w, now);
            return;
        }
    }

    static bool Local(Godot.Animation a, NodePath path, double t, Transform3D rest, out Vector3 pos, out Quaternion rot, out Vector3 scl)
    {
        int tp = a.FindTrack(path, Godot.Animation.TrackType.Position3D);
        int tr = a.FindTrack(path, Godot.Animation.TrackType.Rotation3D);
        int ts = a.FindTrack(path, Godot.Animation.TrackType.Scale3D);
        pos = tp >= 0 ? a.PositionTrackInterpolate(tp, t) : rest.Origin;
        rot = tr >= 0 ? a.RotationTrackInterpolate(tr, t) : rest.Basis.GetRotationQuaternion();
        scl = ts >= 0 ? a.ScaleTrackInterpolate(ts, t) : rest.Basis.Scale;
        return tr >= 0;
    }

    void Compare(Slot s, Godot.Animation anim, double t, Godot.Animation from, double fromT, double w, double now)
    {
        var sk = s.Skel;
        int nb = sk.GetBoneCount();
        var global = new Transform3D[nb];
        var turned = new bool[nb];
        for (int i = 0; i < nb; i++)
        {
            var path = new NodePath($"{ModelBuilder.SkeletonName}:{sk.GetBoneName(i)}");
            var rest = sk.GetBoneRest(i);
            bool tracked = Local(anim, path, t, rest, out var pos, out var rot, out var scl);
            if (from != null)
            {
                // the mixer's blend: the clips' local values, weighted
                tracked &= Local(from, path, fromT, rest, out var p0, out var r0, out var s0);
                pos = p0.Lerp(pos, (float)w); rot = r0.Slerp(rot, (float)w); scl = s0.Lerp(scl, (float)w);
            }
            var local = new Transform3D(new Basis(rot).Scaled(scl), pos);
            int parent = sk.GetBoneParent(i);
            global[i] = parent >= 0 ? global[parent] * local : local;
            turned[i] = tracked && (parent < 0 || turned[parent]);
        }
        if (CheckTol == 0)
        {
            var box = s.Gen.Bake.Bounds;
            CheckTol = 0.02 * box.GetLongestAxisSize();
            GD.Print($"bake check: tolerance {CheckTol:G3} (2% of {box.Size})");
        }
        double wp = 0, wr = 0;
        int at = -1, bones = 0;
        for (int b = 0; b < nb; b++)
        {
            if (!turned[b] || !s.Player.CanPoseBone(b)) continue;
            bones++;
            var x = s.Player.BoneGlobal(b, now);
            double dp = (global[b].Origin - x.Origin).Length();
            double dr = 0;
            if (global[b].Basis.Scale.X > 1e-5f && x.Basis.Scale.X > 1e-5f)
                dr = Mathf.RadToDeg(2 * Math.Acos(Math.Min(1, Math.Abs(global[b].Basis.GetRotationQuaternion().Dot(x.Basis.GetRotationQuaternion())))));
            if (dp > wp) { wp = dp; at = b; }
            wr = Math.Max(wr, dr);
        }
        if (at < 0) return;
        string where = $"{s.Pc.Anim.AssignedAnimation}@{t:0.000}s:{sk.GetBoneName(at)}";
        if (from != null)
        {
            CheckFadeFrames++;
            if (wp > CheckFadePos) { CheckFadePos = wp; CheckFadeAt = $"{where}:w{w:0.00}"; }
            CheckFadeRot = Math.Max(CheckFadeRot, wr);
            return;
        }
        // the bake's position against the player's, in seconds of the clip
        var (a0, _, af) = s.Player.FramesAt(now);
        var c = s.Player.Current;
        double bakedAt = (a0 - c.Row + af) / Math.Max(c.Fps, 1e-3f), phase = Math.Abs(bakedAt - t);
        if (c.Duration > 0 && c.Loop == AnimBake.LoopRepeat) phase = Math.Min(phase, c.Duration - phase);
        CheckFrames++;
        CheckSumPos += wp;
        CheckBones = Math.Max(CheckBones, bones); CheckBonesOf = nb;
        if (wp > CheckTol || wr > CheckMaxRot) CheckOver++;
        CheckWorstRot = Math.Max(CheckWorstRot, wr);
        CheckWorstPhase = Math.Max(CheckWorstPhase, phase);
        if (wp > CheckWorstPos) { CheckWorstPos = wp; CheckWorstAt = where; }
    }

    /// <summary>The fewest frames compared outside the fades (the census's 600 measure 400-560), the rotation tolerance
    /// (deg), the longest swap allowed (ms; one swap is about 1-3 ms with the baked forms warm).</summary>
    public const int CheckMinFrames = 100;
    public const double CheckMaxRot = 15, CheckMaxSwapMs = 8;

    /// <summary>Why the census's check fails (null when it holds): too few frames compared, a frame over the tolerance,
    /// or a swap over <see cref="CheckMaxSwapMs"/> (the field's load included).</summary>
    public static string CheckFailure()
    {
        var why = new System.Collections.Generic.List<string>();
        if (CheckFrames < CheckMinFrames) why.Add($"{CheckFrames} frames compared (fewer than {CheckMinFrames})");
        if (CheckOver > 0) why.Add($"{CheckOver} frames over the tolerance (worst {CheckWorstPos:G3} of {CheckTol:G3}, {CheckWorstRot:G3} of {CheckMaxRot} deg)");
        if (MaxSwapMs > CheckMaxSwapMs) why.Add($"swap_worst {MaxSwapMs:F2} ms over {CheckMaxSwapMs} ms");
        return why.Count == 0 ? null : string.Join("; ", why);
    }

    /// <summary>The check's results as one line (the census).</summary>
    public static string CheckLine() => string.Create(System.Globalization.CultureInfo.InvariantCulture,
        $"bake_check frames {CheckFrames} over {CheckOver} clip_differs {CheckClipDiffers} bones {CheckBones}/{CheckBonesOf} tol {CheckTol:G3} " +
        $"mean_worst_pos {CheckSumPos / Math.Max(1, CheckFrames):G3} worst_pos {CheckWorstPos:G3} worst_rot {CheckWorstRot:G3} worst_phase_s {CheckWorstPhase:G3} at {CheckWorstAt} " +
        $"fade_frames {CheckFadeFrames} fade_worst_pos {CheckFadePos:G3} fade_worst_rot {CheckFadeRot:G3} fade_at {CheckFadeAt}");
}
