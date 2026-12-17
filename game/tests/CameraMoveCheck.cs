using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.World;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Field check (res://tests/camera_move.tscn, game data) of a cameraMove part (CCameraMoveEffect::vfunc_3 @0x140afec50,
/// CameraMgr::FUN_140af0e40 / FUN_140af1f70) on the loaded field's camera:
/// - the camera nif's "Camera01" hangs straight under the scene root (the client attaches Camera01 alone, so the path's
///   chain must not carry other transforms);
/// - another PC's camera cast (kind 3) does not move the camera;
/// - the own player's GM camera cast (ch/common/eff_camera_cast_01.xml, a region skill spawn on the player) places the
///   camera at the path's "Camera01" on the player's model root every frame until the path's end time, turned as the path's
///   NiCamera (its view along the camera's world x, camera.cpp:2335-2350), its fov the path's when it has one;
/// - every camera nif's path turns the camera as its NiCamera's world rotation, built here from the file's matrices
///   (NiMatrix3.cpp:23-30) and keyed rotations apart from ActionCameraPath;
/// - after the end the follow camera comes back where it was, with the field's fov;
/// - a running path's frames across the whole path allocate nothing;
/// - every stop is FUN_140af1a90 (camera.cpp:1658-1684): an early stop in the follow mode ends the path and gives the
///   field's fov back, a trigger camera's lock mode started mid-path (triggeractioncli.cpp:882) takes the camera at once,
///   a new path replaces the running one (:2216-2220), the shake list running empty ends it (FUN_140af1de0, :1700-1702)
///   and leaving the field ends it (:866);
/// - a path started during a fly-by or an action path does not place the camera until that mode is left (m_108,
///   :838-839; flybycameramode.cpp:112/149, actioncameramode.cpp:35/44), its time running on.
///   godot-mono --headless --path . res://tests/camera_move.tscn -- --field 52000100_qd --no-npcs
/// Quits with 0 when it holds, 1 when not, 2 when the field does not load in time.
/// </summary>
public partial class CameraMoveCheck : Node
{
    const string Cast = "ch/common/eff_camera_cast_01.xml", Nif = "eff_beginner_camera_cast_front.nif", CameraDir = "Resource/Model/Camera";
    const int LoadFrames = 60 * 300, Settle = 90;
    readonly List<string> fails = new();
    int frames, stage, wait;
    float elapsed, fov0;
    Field field;
    Player player;
    Node3D model;
    Camera3D camera;
    RegionSkills skills;
    ActionCameraPath path;
    NifFile pathNif;
    KfAnimation pathAnim;
    Transform3D follow;
    Vector3 lastAt, lastEye;
    int still;
    int placedFrames, movedFrames;
    IEnumerator<int> stops;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        ProcessPriority = 1000;   // after the field's frame
        CallDeferred(MethodName.Move);
    }

    void Move()
    {
        var root = GetTree().Root;
        GetParent().RemoveChild(this);
        root.AddChild(this);
        GetTree().ChangeSceneToFile("res://field.tscn");
    }

    void Check(bool ok, string what)
    {
        if (!ok) fails.Add(what);
    }

    static T Find<T>(Node n) where T : class
    {
        if (n is T t) return t;
        foreach (var c in n.GetChildren())
            if (Find<T>(c) is { } f) return f;
        return null;
    }

    public override void _Process(double delta)
    {
        try { Step((float)delta); }
        catch (Exception e) { fails.Add(e.ToString()); Finish(); }
    }

    void Step(float dt)
    {
        if (stage == 0)
        {
            if (!(Field.LoadComplete && GetTree().CurrentScene is Field f))
            {
                if (++frames > LoadFrames) { GD.Print("camera move: FAIL the field did not load"); GetTree().Quit(2); }
                return;
            }
            field = f;
            player = Find<Player>(f);
            camera = GetViewport().GetCamera3D();
            if (player == null || camera == null) { fails.Add("no player or camera in the field"); Finish(); return; }
            model = Net.EffectAttach.SkeletonOf(player)?.GetParentOrNull<Node3D>();
            Check(model != null, "the player has a model root");
            var spec = ModelBuilder.SharedSpec(Settings.NifXml);
            skills = new RegionSkills(f.Packs, new ModelBuilder(spec, f.Packs));
            f.AddChild(skills);
            path = ActionCameraPath.Load(f.Packs, new ActionCameraData("", Nif, false, 0f), spec);
            Check(path is { HasCamera: true } && path.MaxTime > 0.1f, "the camera nif has a camera path");
            Check(skills.Has(Cast), "the cast effect is in the table");
            Camera01Alone(spec);
            if (field.Packs.Exists(CameraDir, Nif))
            {
                pathNif = NifFile.Load(spec, field.Packs.Read(CameraDir, Nif));
                pathAnim = KfAnimation.FromControllers(pathNif);
            }
            if (fails.Count > 0) { Finish(); return; }
            GD.Print($"camera move: path {Nif} max time {path.MaxTime:0.###}");
            stage = 1;
            wait = Settle;
            return;
        }
        if (stage == 1)
        {
            // the player stands and the follow view has settled (it eases in from the spawn)
            var at = player.GlobalPosition;
            var eye = camera.GlobalPosition;
            still = at.DistanceTo(lastAt) < 1e-4f && eye.DistanceTo(lastEye) < 1e-4f ? still + 1 : 0;
            lastAt = at;
            lastEye = eye;
            if (--wait > 0 || still < 60)
            {
                if (wait < -LoadFrames) { fails.Add("the player or the follow view never stood still"); Finish(); }
                return;
            }
            follow = camera.GlobalTransform;
            fov0 = camera.Fov;
            skills.SpawnOn(Cast, player, 3);   // another PC's cast
            stage = 2;
            wait = 3;
            return;
        }
        if (stage == 2)
        {
            Check(Same(camera.GlobalTransform, follow), $"another PC's cast left the camera ({camera.GlobalTransform.Origin} vs {follow.Origin})");
            if (--wait > 0) return;
            skills.SpawnOn(Cast, player, Ms2.Formats.World.EffectOwner.KindMyPc);
            elapsed = 0;
            stage = 3;
            return;
        }
        if (stage == 3)
        {
            elapsed += dt;
            if (elapsed < path.MaxTime - 0.05f)
            {
                var (pos, _, pfov) = path.Sample(elapsed);
                var want = model.GlobalTransform * new Vector3(pos.X, pos.Y, pos.Z);
                bool at = camera.GlobalPosition.DistanceTo(want) < 0.05f;
                string turn = Turned(camera.GlobalTransform, model.GlobalTransform.Basis, ClientRotation(pathNif, pathAnim, elapsed));
                if (at && turn == null) placedFrames++;
                else if (fails.Count < 8) fails.Add(turn == null ? $"at {elapsed:0.###}s the camera is at {camera.GlobalPosition}, the path's Camera01 at {want}" : $"at {elapsed:0.###}s {turn}");
                if (pfov is { } pf) Check(Mathf.Abs(camera.Fov - pf) < 0.01f, $"at {elapsed:0.###}s the fov {camera.Fov} is not the path's {pf}");
                if (camera.GlobalPosition.DistanceTo(follow.Origin) > 1f) movedFrames++;
                return;
            }
            if (elapsed < path.MaxTime + 0.5f) return;
            Check(placedFrames > 10, $"the path placed the camera on {placedFrames} frames");
            Check(movedFrames > 0, "the path moved the camera off the follow view");
            Check(Mathf.Abs(camera.Fov - fov0) < 0.01f, $"after the end the fov is {camera.Fov}, the field's {fov0}");
            Check(camera.GlobalPosition.DistanceTo(follow.Origin) < 0.05f, $"after the end the camera is at {camera.GlobalPosition}, the follow view at {follow.Origin}");
            GD.Print($"camera move: placed {placedFrames} frames, {movedFrames} off the follow view; moves {field.CameraMoves}");
            EveryNif();
            Alloc();
            stops = Stops();
            stage = 4;
            return;
        }
        if (stage == 4 && !stops.MoveNext()) Finish();
    }

    static bool Same(Transform3D a, Transform3D b) => a.Origin.DistanceTo(b.Origin) < 0.01f && a.Basis.IsEqualApprox(b.Basis);

    /// <summary>Camera01's ancestors in the camera nif are identity nodes, so the path's chain is Camera01's own.</summary>
    void Camera01Alone(NifSpec spec)
    {
        if (!field.Packs.Exists(CameraDir, Nif)) { fails.Add($"{Nif} is not in {CameraDir}"); return; }
        var nif = NifFile.Load(spec, field.Packs.Read(CameraDir, Nif));
        var blocks = nif.Blocks;
        var parentOf = new int[blocks.Count];
        Array.Fill(parentOf, -1);
        int cam = -1;
        for (int i = 0; i < blocks.Count; i++)
        {
            if (cam < 0 && string.Equals(nif.NodeName(i), "Camera01", StringComparison.OrdinalIgnoreCase)) cam = i;
            if (!blocks[i].Has("Children")) continue;
            foreach (long c in blocks[i].Ints("Children"))
                if (c >= 0 && c < blocks.Count && parentOf[c] < 0) parentOf[c] = i;
        }
        Check(cam >= 0, "the nif has Camera01");
        for (int p = cam >= 0 ? parentOf[cam] : -1; p >= 0; p = parentOf[p])
        {
            var n = blocks[p];
            var t = n.Has("Translation") ? n.Struct("Translation") : null;
            var r = n.Has("Rotation") ? n.Struct("Rotation") : null;
            bool identity = (t == null || Math.Abs(t.Float("x")) + Math.Abs(t.Float("y")) + Math.Abs(t.Float("z")) < 1e-4)
                && (r == null || Math.Abs(r.Float("m11") - 1) + Math.Abs(r.Float("m22") - 1) + Math.Abs(r.Float("m33") - 1)
                    + Math.Abs(r.Float("m12")) + Math.Abs(r.Float("m13")) + Math.Abs(r.Float("m21")) + Math.Abs(r.Float("m23"))
                    + Math.Abs(r.Float("m31")) + Math.Abs(r.Float("m32")) < 1e-4)
                && (!n.Has("Scale") || Math.Abs(n.Float("Scale") - 1) < 1e-4);
            Check(identity, $"Camera01's ancestor {nif.NodeName(p)} is not an identity node");
        }
    }

    /// <summary>
    /// The client's NiCamera world rotation at <paramref name="t"/> (camera.cpp:2335-2350 copies it to the shown camera):
    /// the chain's matrices as NiMatrix3::LoadBinary streams them, m_pEntry row by row (NiMatrix3.cpp:23-30), the keyed
    /// ones from the controllers, multiplied root first. Row-major; column 0 is the view, column 1 the up vector.
    /// </summary>
    static double[] ClientRotation(NifFile nif, KfAnimation anim, float t)
    {
        var b = nif.Blocks;
        int cam = b.FindIndex(x => x.Type == "NiCamera");
        var chain = new List<int>();
        for (int c = cam; c >= 0;)
        {
            chain.Insert(0, c);
            int up = -1;
            for (int i = 0; i < b.Count && up < 0; i++)
                if (b[i].Has("Children") && Array.IndexOf(b[i].Ints("Children"), (long)c) >= 0) up = i;
            c = up;
        }
        double[] w = { 1, 0, 0, 0, 1, 0, 0, 0, 1 };
        foreach (int i in chain)
        {
            double[] l = b[i].Struct("Rotation").Values.Select(v => (double)(float)v).ToArray();
            if (nif.NodeName(i) is { } name && anim.Channels.TryGetValue(name, out var ch) && ch.R != null) l = ch.R(t).ToMatrix();
            var o = new double[9];
            for (int y = 0; y < 3; y++)
                for (int x = 0; x < 3; x++)
                    o[y * 3 + x] = w[y * 3] * l[x] + w[y * 3 + 1] * l[3 + x] + w[y * 3 + 2] * l[6 + x];
            w = o;
        }
        return w;
    }

    /// <summary>Null when <paramref name="shown"/> looks along <paramref name="m"/>'s column 0 with column 1 up, in the frame <paramref name="mb"/>.</summary>
    static string Turned(Transform3D shown, Basis mb, double[] m)
    {
        var view = (mb * new Vector3((float)m[0], (float)m[3], (float)m[6])).Normalized();
        var up = (mb * new Vector3((float)m[1], (float)m[4], (float)m[7])).Normalized();
        var gotView = (-shown.Basis.Z).Normalized();
        var gotUp = shown.Basis.Y.Normalized();
        return gotView.Dot(view) > 0.9995f && gotUp.Dot(up) > 0.9995f ? null
            : $"the camera looks along {gotView} up {gotUp}, the path's NiCamera along {view} up {up}";
    }

    /// <summary>Every camera nif's path, started on the player, turns the shown camera as its NiCamera at five times.</summary>
    void EveryNif()
    {
        var tc = field.TriggerCamera;
        var spec = ModelBuilder.SharedSpec(Settings.NifXml);
        int n = 0;
        foreach (var e in field.Packs.List(CameraDir))
        {
            if (!e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)) continue;
            var p = ActionCameraPath.Load(field.Packs, new ActionCameraData("", e, false, 0f), spec);
            if (p is not { HasCamera: true }) { fails.Add($"{e} has no camera path"); continue; }
            var nif = NifFile.Load(spec, field.Packs.Read(CameraDir, e));
            var anim = KfAnimation.FromControllers(nif);
            // applyNodeTransform on: the path turns with the model; off: the model's start transform is taken out
            // (camera.cpp:2243-2249), so the path keeps the nif's own axes in the world.
            foreach (bool node in new[] { true, false })
            {
                Check(tc.StartMove(new EffectCameraMoveParam { FilePath = e, ApplyNodeTransform = node }, 0f, p, model), $"{e} starts");
                var frame = node ? model.GlobalTransform.Basis : Ui.EffectNif.ZUp.Basis;
                float t = 0f;
                for (int k = 0; k <= 4; k++)
                {
                    float next = p.MaxTime * k / 4f;
                    tc.MoveFrame(next - t, out var shown, out _);
                    t = next;
                    if (Turned(shown, frame, ClientRotation(nif, anim, t)) is { } bad) fails.Add($"{e} applyNodeTransform={node} at {t:0.###}s: {bad}");
                }
                tc.StopEffects();
            }
            n++;
        }
        Check(n > 0, $"no camera nif in {CameraDir}");
        GD.Print($"camera move: {n} camera nifs turned the camera as their NiCamera");
    }

    /// <summary>
    /// A running path's frames allocate nothing: each window steps the path at 60 fps across its whole time and then
    /// winds it back to the start (a negative step), so the next window runs it again.
    /// </summary>
    void Alloc()
    {
        var tc = field.TriggerCamera;
        var param = new EffectCameraMoveParam { FilePath = Nif };
        Check(tc.StartMove(param, 0f, path, model), "a path starts again");
        const float Dt = 1f / 60f;
        int steps = (int)((path.MaxTime - 0.05f) / Dt);
        int placed = 0;
        long bytes = CheckAlloc.Least(() =>
        {
            placed = 0;
            for (int i = 0; i < steps; i++)
                if ((tc.MoveFrame(Dt, out _, out _) & TriggerCamera.MoveStep.Placed) != 0) placed++;
            tc.MoveFrame(-steps * Dt, out _, out _);
        });
        Check(placed == steps && tc.MoveOn, $"the path placed {placed} of {steps} frames and stayed on");
        Check(bytes == 0, $"{steps} path frames allocated {bytes} B");
        GD.Print($"camera move: {steps} path frames across {path.MaxTime:0.###}s allocated {bytes} B");
        tc.StopEffects();
        Check(!tc.MoveOn, "the stopped path is gone");
    }

    /// <summary>
    /// The stop and gate cases, one per few frames (the field's frame runs before this node's): each yield is one frame.
    /// The fov a path's fov controller would set is stood in for by a raised camera fov (the front path has none).
    /// </summary>
    IEnumerator<int> Stops()
    {
        var tc = field.TriggerCamera;
        var spec = ModelBuilder.SharedSpec(Settings.NifXml);
        const string LeftNif = "eff_beginner_camera_cast_left.nif";
        var left = ActionCameraPath.Load(field.Packs, new ActionCameraData("", LeftNif, false, 0f), spec);
        var leftNif = NifFile.Load(spec, field.Packs.Read(CameraDir, LeftNif));
        var leftAnim = KfAnimation.FromControllers(leftNif);
        var front = new EffectCameraMoveParam { FilePath = Nif, ApplyNodeTransform = true };
        var leftParam = new EffectCameraMoveParam { FilePath = LeftNif, ApplyNodeTransform = true };
        var reported = new HashSet<string>();
        void Once(bool ok, string what, string detail = null)
        {
            if (!ok && reported.Add(what)) fails.Add(detail == null ? what : $"{what}: {detail}");
        }
        bool OnLeft() => Turned(camera.GlobalTransform, model.GlobalTransform.Basis, ClientRotation(leftNif, leftAnim, 0f)) == null;
        bool AtShown() => tc.Shown is { } s && Same(camera.GlobalTransform, s.Transform());
        var lockSet = tc.Current;
        lockSet.Position += new Vector3(0f, 3f, 0f);
        lockSet.Fov = fov0 + 5f;

        // the follow mode: an early stop ends the path, the follow view and the field's fov come back
        Check(tc.StartMove(front, 0f, path, model), "the front path starts in the follow mode");
        int moves = field.CameraMoves;
        for (int i = 0; i < 10; i++) yield return 0;
        Check(field.CameraMoves > moves, "the front path placed the camera before the early stop");
        camera.Fov = fov0 + 7f;
        tc.StopEffects();
        yield return 0;
        Check(!tc.MoveOn, "an early stop in the follow mode ends the path");
        Check(Mathf.Abs(camera.Fov - fov0) < 0.01f, $"after an early stop in the follow mode the fov is {camera.Fov}, the field's {fov0}");
        Check(camera.GlobalPosition.DistanceTo(follow.Origin) < 0.05f, $"after an early stop the camera is at {camera.GlobalPosition}, the follow view at {follow.Origin}");

        // a trigger camera's start mid-path (FieldTriggers.CameraStart: the stop, the setting, the lock mode)
        Check(tc.StartMove(front, 0f, path, model), "the front path starts before the lock mode");
        for (int i = 0; i < 10; i++) yield return 0;
        tc.StopEffects();
        tc.SetSetting(lockSet);
        tc.SetMode(TriggerCamera.Lock, false);
        moves = field.CameraMoves;
        for (int i = 0; i < 10; i++)
        {
            yield return 0;
            Once(Same(camera.GlobalTransform, lockSet.Transform()), "a lock mode started mid-path shows its own camera", $"{camera.GlobalPosition} vs {lockSet.Position}");
        }
        Check(!tc.MoveOn && field.CameraMoves == moves, $"the path placed {field.CameraMoves - moves} frames over the lock mode");
        Check(Mathf.Abs(camera.Fov - lockSet.Fov) < 0.01f, $"the lock mode's fov is {camera.Fov}, its setting's {lockSet.Fov}");
        tc.SetMode(TriggerCamera.Target, false);
        for (int i = 0; i < 120 && camera.GlobalPosition.DistanceTo(follow.Origin) > 0.05f; i++) yield return 0;
        Check(camera.GlobalPosition.DistanceTo(follow.Origin) < 0.05f && Mathf.Abs(camera.Fov - fov0) < 0.01f,
            $"after the lock mode the camera is at {camera.GlobalPosition} fov {camera.Fov}, the follow view at {follow.Origin} fov {fov0}");

        // a path started during a fly-by waits for the fly-by's end, then places the camera
        tc.SetFlyBy(tc.MakeFlyBy(1f, lockSet), 1, 1f);
        tc.SetMode(TriggerCamera.Lock, false);
        Check(tc.ModeType == TriggerCamera.FlyBy, $"the fly-by mode runs ({tc.ModeType})");
        Check(tc.StartMove(leftParam, 0f, left, model), "the left path starts during the fly-by");
        moves = field.CameraMoves;
        int flyFrames = 0;
        while (tc.ModeType == TriggerCamera.FlyBy && flyFrames < 600)
        {
            yield return 0;
            flyFrames++;
            // the frame the fly-by ends in sets the lock mode first (the pending mode), so the path places on that frame
            if (tc.ModeType != TriggerCamera.FlyBy) break;
            Once(AtShown(), "the fly-by shows its own camera over a path started during it", $"frame {flyFrames}");
            Once(field.CameraMoves == moves, "the path placed no frame during the fly-by", $"{field.CameraMoves - moves} by frame {flyFrames}");
        }
        Check(tc.ModeType == TriggerCamera.Lock, $"the fly-by ended in the lock mode ({tc.ModeType} after {flyFrames} frames)");
        Check(tc.MoveOn, "the path runs on through the fly-by");
        yield return 0;
        yield return 0;
        Check(field.CameraMoves > moves && OnLeft(), "after the fly-by the left path places the camera");
        tc.StopEffects();
        tc.SetMode(TriggerCamera.Target, false);
        for (int i = 0; i < 120 && camera.GlobalPosition.DistanceTo(follow.Origin) > 0.05f; i++) yield return 0;

        // a path started during the action mode waits for its end
        tc.SetActionPath(path);
        tc.SetSetting(lockSet);
        tc.SetMode(TriggerCamera.Action, false);
        Check(tc.StartMove(leftParam, 0f, left, model), "the left path starts during the action mode");
        moves = field.CameraMoves;
        for (int i = 0; i < 20; i++)
        {
            yield return 0;
            Once(tc.ModeType == TriggerCamera.Action && AtShown(), "the action mode shows its own camera over a path started during it", $"frame {i}");
        }
        Check(field.CameraMoves == moves, $"the path placed {field.CameraMoves - moves} frames during the action mode");
        tc.SetMode(TriggerCamera.Target, false);
        yield return 0;
        yield return 0;
        Check(field.CameraMoves > moves && OnLeft(), "after the action mode the left path places the camera");
        tc.StopEffects();
        for (int i = 0; i < 120 && camera.GlobalPosition.DistanceTo(follow.Origin) > 0.05f; i++) yield return 0;

        // a new path over a running one takes the camera at once; its stop gives the fov back
        Check(tc.StartMove(front, 0f, path, model), "the front path starts before the overlap");
        for (int i = 0; i < 10; i++) yield return 0;
        Check(tc.StartMove(leftParam, 0f, left, model), "the left path starts over the front one");
        yield return 0;
        Check(OnLeft(), "the left path started over the front one turns the camera as its NiCamera");
        camera.Fov = fov0 + 7f;
        tc.StopEffects();
        yield return 0;
        Check(Mathf.Abs(camera.Fov - fov0) < 0.01f, $"after the overlapping path's stop the fov is {camera.Fov}, the field's {fov0}");

        // the shake list running empty is the stop path too (FUN_140af1de0, camera.cpp:1700-1702): the path ends, the fov is back
        Check(tc.StartMove(front, 0f, path, model), "the front path starts before a shake");
        yield return 0;
        var shakes = Ms2Godot.Net.CameraShakes.Effects;
        double now = Ms2Godot.Net.CameraShakes.Now;
        shakes.Add(new CameraVibrate(now, now + 0.1, 10f, 2f, 1f, now + 0.1), true);
        Check(shakes.Count == 1, "the shake is queued");
        camera.Fov = fov0 + 7f;
        int shakeFrames = 0;
        for (; shakeFrames < 60 && shakes.Count > 0; shakeFrames++) yield return 0;
        Check(shakes.Count == 0, "the shake ran out");
        Check(!tc.MoveOn, $"the shake list running empty ends the running path ({shakeFrames} frames)");
        yield return 0;
        Check(Mathf.Abs(camera.Fov - fov0) < 0.01f, $"after the shake's stop the fov is {camera.Fov}, the field's {fov0}");

        // Item 297: detaching moveParent mid-path ends MoveFrame with MoveStep.Detached so Field snaps camera back to player (camera.cpp:2326)
        var detachParent = new Node3D { Name = "DetachMoveParent" };
        field.AddChild(detachParent);
        Check(tc.StartMove(front, 0f, path, detachParent), "297: path starts on temporary parent");
        field.RemoveChild(detachParent);
        var detachStep = tc.MoveFrame(0.016f, out _, out _);
        Check((detachStep & (TriggerCamera.MoveStep.Ended | TriggerCamera.MoveStep.Detached)) == (TriggerCamera.MoveStep.Ended | TriggerCamera.MoveStep.Detached),
            $"297: detached parent returned {detachStep} (want Ended | Detached)");
        Check(!tc.MoveOn, "297: detached parent ended the running path");
        detachParent.Free();

        // leaving the field ends a running path (FUN_140aead90)
        Check(tc.StartMove(front, 0f, path, model), "the front path starts before the field is left");
        for (int i = 0; i < 5; i++) yield return 0;
        GD.Print($"camera move: stops checked (fly-by {flyFrames} frames); leaving the field");
        GetTree().UnloadCurrentScene();
        yield return 0;
        yield return 0;
        Check(!tc.MoveOn, "leaving the field ends the running path");
    }

    void Finish()
    {
        foreach (var f in fails) GD.PrintErr("camera move: " + f);
        GD.Print(fails.Count == 0 ? "camera move: PASS" : $"camera move: FAIL ({fails.Count})");
        SetProcess(false);
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
