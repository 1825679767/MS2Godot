#if MS2_TESTHOOKS
using System;
using System.Threading.Tasks;
using Godot;
using Ms2Godot.Movement;
using Ms2Godot.World;

namespace Ms2Godot.Net;

/// <summary>
/// The live harness's movement feel steps (among the field moves of MS2_LIVE_MOVES, see <see cref="HarnessSteps"/>). Each sets
/// one experimental option, runs the move through the engine's key input and the server's own answers, and logs the numbers
/// the option changes; no step changes how the game behaves beyond the option it names.
/// feel:rope:on|off[:name]  the field's first rope reachable from the ground (or the named one): Up pressed and held away from
///              it, the player put at its base with /coord --force (the server's move), then Left pressed and held on the rope;
///              logs whether the held Up took the rope and how long the side key took to turn the body. Checks: off = no rope
///              (the client wants a fresh press) and a 0.5 s turn; on = the rope and a turn within two frames.
/// feel:void:on|off  a point of the field's box with no ground under it (the next of three when ground holds the body there):
///              the move key held, the player put there; the fall, the server's return (fall damage and move by portal) and the landing run with the key still held; logs the
///              crossing, the return, the landing, the dip's opacity times, any stagger or server hold after it and the frame
///              the held key walks again, and the frame interval over the fall. Checks: off = no dip; on = black from the crossing to
///              the return, clear within 0.3 s after it; both: the held key walks again with no new press.
/// </summary>
public partial class LiveSession
{
    async Task<bool> FeelStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        var a = step.Split(':');
        if (a.Length < 3 || a[2] is not ("on" or "off")) { check($"{step}: the step is feel:rope|void:on|off", false); return true; }
        bool on = a[2] == "on";
        await until(() => player != null && GodotObject.IsInstanceValid(player), 60 * 20);
        if (player == null) { check($"{step}: a player", false); return true; }
        switch (a[1])
        {
            case "rope": await FeelRope(step, on, a.Length > 3 ? a[3] : null, hud, frames, until, shot, check); break;
            case "void": await FeelVoid(step, on, hud, frames, until, shot, check); break;
            default: check($"{step}: the step is feel:rope|void:on|off", false); break;
        }
        return true;
    }

    static void KeyEv(Key key, bool down) => Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = down });

    // the server's move, then its warp (StateSync -> UserMoveByPortal), which lands a frame after the packet
    async Task<bool> PlaceAt(Vector3 godot, Ui.HudScene hud, Func<Func<bool>, int, Task> until)
    {
        var p = FieldPortals.ToMs2(godot);
        int moves = ServerMoves, warps = player.PortalWarps;
        hud.SubmitChatLine($"/coord {p.X:F0} {p.Y:F0} {p.Z:F0} --force");
        await until(() => ServerMoves > moves, 60 * 10);
        await until(() => player.PortalWarps > warps, 60);
        return ServerMoves > moves && player.PortalWarps > warps;
    }

    // on the ground and standing, so a new press is read by the idle state
    Task Settle(Func<Func<bool>, int, Task> until) => until(() => player.Grounded && player.State == Player.MoveState.Idle, 60 * 5);

    async Task FeelRope(string step, bool on, string name, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        Climbables.Climb rope = null;
        foreach (var c in player.Climbs.All)
            if (c.IsRope && c.Usable && (name == null ? rope == null : c.Name == name)) rope = c;
        check($"{step}: a usable rope in field {FieldId}", rope != null);
        if (rope == null) return;
        Settings.ResponsiveRope = on;
        // stand 300 away first, then hold Up there: the press happens away from the rope
        await PlaceAt(rope.Base + Climbables.Direction(rope.YawDeg) * 300f + new Vector3(0, 30, 0), hud, until);
        await Settle(until);
        await frames(30);
        KeyEv(Key.Up, true);
        await frames(3);
        bool placed = await PlaceAt(rope.Base + new Vector3(0, 10, 0), hud, until);
        int took = -1;
        for (int i = 0; i < 60 && took < 0; i++) { await frames(1); if (player.State == Player.MoveState.Rope) took = i; }
        KeyEv(Key.Up, false);
        GD.Print($"live: feel rope {(on ? "on" : "off")}: {rope.Name} in {FieldId}: placed {placed}; held Up took the rope "
            + (took < 0 ? "no (needs a new press)" : $"{took} frames after the server's move"));
        check($"{step}: held Up {(on ? "takes" : "does not take")} the rope", (took >= 0) == on);
        if (took < 0)
        {
            // the off case: a fresh press at the base takes it, as in the client (the held Up walked the body off the base)
            // after the warp lands and the body stands: a press while it still drops onto the base is read by the fall
            await PlaceAt(rope.Base + new Vector3(0, 10, 0), hud, until);
            await Settle(until);
            await frames(10);
            KeyEv(Key.Up, true);
            await until(() => player.State == Player.MoveState.Rope, 60);
            KeyEv(Key.Up, false);
            GD.Print($"live: feel rope off: a new Up press at the base: {(player.State == Player.MoveState.Rope ? "on the rope" : $"no rope (state {player.State})")}");
        }
        if (player.State != Player.MoveState.Rope) { check($"{step}: on the rope for the turn", false); return; }
        await frames(20);
        float yaw0 = player.Visual.Rotation.Y;
        ulong t0 = Time.GetTicksUsec();
        KeyEv(Key.Left, true);
        int turned = -1;
        for (int i = 0; i < 90 && turned < 0; i++) { await frames(1); if (Mathf.Abs(Mathf.AngleDifference(yaw0, player.Visual.Rotation.Y)) > 0.01f) turned = i + 1; }
        double ms = (Time.GetTicksUsec() - t0) / 1000.0;
        KeyEv(Key.Left, false);
        GD.Print($"live: feel rope {(on ? "on" : "off")}: Left held: the body turned {(turned < 0 ? "never in 1.5 s" : $"after {turned} frames, {ms:0} ms")}");
        check($"{step}: the turn starts {(on ? "at once" : "after the 0.5 s hold")}",
            turned > 0 && (on ? turned <= 2 : ms >= 480));
        shot($"feel_rope_{(on ? "on" : "off")}.png");
        KeyEv(Key.C, true); await frames(3); KeyEv(Key.C, false);   // off the rope
        await frames(60);
    }

    // the skip-th point of the box over no ground, nearest first from g; null when the box has no more in reach
    Vector3? VoidPoint(Vector3 g, int skip)
    {
        var space = player.GetWorld3D().DirectSpaceState;
        float top = player.BoundsMax.Z, floor = player.BoundsMin.Z;
        for (int r = 300; r <= 12000; r += 300)
            for (int k = 0; k < 16; k++)
            {
                float t = k * Mathf.Tau / 16;
                var at = new Vector3(g.X + r * Mathf.Cos(t), 0, g.Z + r * Mathf.Sin(t));
                var ms2 = FieldPortals.ToMs2(at);
                if (ms2.X < player.BoundsMin.X + 200 || ms2.X > player.BoundsMax.X - 200 || ms2.Y < player.BoundsMin.Y + 200 || ms2.Y > player.BoundsMax.Y - 200) continue;
                float y = Mathf.Min(top - 100f, g.Y + 600f);
                var q = PhysicsRayQueryParameters3D.Create(new Vector3(at.X, y, at.Z), new Vector3(at.X, floor - 2000f, at.Z));
                q.HitFromInside = true;   // a start inside a tall block is ground too
                using var hit = space.IntersectRay(q);
                if (hit.Count == 0 && skip-- == 0) return new Vector3(at.X, y, at.Z);
            }
        return null;
    }

    async Task FeelVoid(string step, bool on, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        Settings.VoidFallFade = on;
        var layer = player.GetTree().Root.FindChild("VoidFallFade", true, false) as VoidFallFadeLayer;
        check($"{step}: the dip layer", layer != null);
        if (layer == null) return;
        // a point whose ray found no ground can still hold the body (a collider the ray misses): when the body stands there
        // for half a second before any crossing, the next point is tried
        var from = player.GlobalPosition;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var to = VoidPoint(from, attempt);
            if (to is not { } point) break;
            if (await VoidRun(step, on, point, layer, hud, frames, until, shot, check))
            {
                check($"{step}: a point over no ground in field {FieldId}", true);
                return;
            }
        }
        check($"{step}: a point over no ground in field {FieldId}", false);
    }

    async Task<bool> VoidRun(string step, bool on, Vector3 point, VoidFallFadeLayer layer, Ui.HudScene hud, Func<int, Task> frames,
        Func<Func<bool>, int, Task> until, Action<string> shot, Action<string, bool> check)
    {
        KeyEv(Key.Up, true);   // held through the fall, the return, any stagger and the landing
        await frames(3);
        // PlaceAt waits for the placement's own warp, so the return is the next warp after the crossing
        bool placed = await PlaceAt(point, hud, until);
        int warps = player.PortalWarps, stood = 0;
        ulong t0 = Time.GetTicksUsec(), last = t0;
        double Now() => (Time.GetTicksUsec() - t0) / 1e6;
        double cross = -1, warp = -1, land = -1, shows = -1, black = -1, clear = -1, walk = -1, held = -1, freed = -1, sum = 0, worst = 0;
        bool blackToWarp = true, stagger = false;
        int n = 0;
        for (int i = 0; i < 60 * 15; i++)
        {
            await frames(1);
            if (!GodotObject.IsInstanceValid(player)) break;
            ulong now = Time.GetTicksUsec();
            double frameMs = (now - last) / 1000.0;
            last = now;
            sum += frameMs; if (frameMs > worst) worst = frameMs;
            n++;
            double t = Now();
            float alpha = layer.Alpha;
            if (cross < 0 && player.FieldPosition.Z < player.BoundsMin.Z) cross = t;
            if (cross < 0 && t > 0.5) { if (!player.Grounded) stood = 0; else if (++stood >= 15) break; }
            if (cross >= 0 && warp < 0 && player.PortalWarps != warps) warp = t;
            if (shows < 0 && alpha > 0f) shows = t;
            if (black < 0 && alpha >= 1f) black = t;
            if (black >= 0 && warp < 0 && alpha < 1f) blackToWarp = false;
            if (black >= 0 && clear < 0 && alpha == 0f) clear = t;
            if (warp >= 0 && land < 0 && player.Grounded) land = t;
            if (warp >= 0)
            {
                bool hold = ServerStateHoldsBody() || player.State == Player.MoveState.Hit;
                if (hold) { stagger = true; if (held < 0) held = t; }
                else if (held >= 0 && freed < 0) freed = t;
                if (land >= 0 && walk < 0 && player.State == Player.MoveState.Walk) walk = t;
            }
            if (walk >= 0 && (clear >= 0 || !on) && t > walk + 0.3) break;
        }
        KeyEv(Key.Up, false);
        if (cross < 0 && stood >= 15)
        {
            var at = player.FieldPosition;
            GD.Print($"live: feel void {(on ? "on" : "off")}: ground held the body at ({at.X:F0}, {at.Y:F0}, {at.Z:F0}) under {FieldPortals.ToMs2(point)}: next point");
            await frames(10);
            return false;
        }
        string T(double v) => v < 0 ? "none" : $"{v:0.000} s";
        GD.Print($"live: feel void {(on ? "on" : "off")}: field {FieldId} from {FieldPortals.ToMs2(point)}: placed {placed}; crossing {T(cross)}, return warp {T(warp)},"
            + $" landed {T(land)}; dip shows {T(shows)}, black {T(black)}, clear {T(clear)}; stagger/hold {(stagger ? $"{T(held)} to {T(freed)}" : "none")};"
            + $" held Up walks {T(walk)}; frame {sum / Math.Max(1, n):0.00} ms mean, {worst:0.0} ms worst over {n} frames");
        check($"{step}: the return warp comes after the crossing", cross >= 0 && warp > cross);
        if (!on) check($"{step}: off shows no dip", shows < 0);
        else
        {
            check($"{step}: black from the crossing to the warp", black >= 0 && blackToWarp && warp >= 0);
            check($"{step}: clear within 0.3 s of the warp", clear >= 0 && clear - warp <= 0.3 + 0.05);
        }
        check($"{step}: the held move key walks again after the return with no new press", walk >= 0);
        shot($"feel_void_{(on ? "on" : "off")}.png");
        return true;
    }
}
#endif
