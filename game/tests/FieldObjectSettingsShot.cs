using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Pictures of the placed objects' own settings in the real field (res://tests/field_object_settings_shot.tscn, on a display;
/// args after `--`: --field XBLOCK --dir SHOTDIR and one or more of the views):
/// <list type="bullet">
/// <item>--paused: the actors that stand still, from the front, twice two seconds apart;</item>
/// <item>--loops: the SupportBipedLoop models, twice, long after their clips' end;</item>
/// <item>--fade STRENGTH: the player stands behind an object of that TransparencyFadeOutAlpha, the camera's background fade off
/// and on;</item>
/// <item>--shadows: on a house's plot, a placed tree (still copies) and a placed fence (it animates itself) before, during and
/// after a fade, from a camera of its own;</item>
/// <item>--walk: the player is moved along a line away from an effect with a ClippingDistance and back; prints where it goes
/// and comes, and at the start point the draw calls, objects and nodes the rule saves.</item>
/// </list>
/// </summary>
public partial class FieldObjectSettingsShot : Node
{
    string dir = ".", field = "field";
    Camera3D eye;
    Player player;
    Vector3? hold;

    static string Arg(string name)
    {
        var a = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(a, name);
        return i < 0 ? null : i + 1 < a.Length ? a[i + 1] : "";
    }

    public override void _Ready() => CallDeferred(MethodName.Begin);

    async void Begin()
    {
        dir = Arg("--dir") ?? dir;
        field = Arg("--field") ?? field;
        DirAccess.MakeDirRecursiveAbsolute(dir);
        int rc = 0;
        try
        {
            var shown = new FieldKeepingMap { Name = "Field" };
            GetTree().Root.AddChild(shown);
            while (Field.Active is not { IsLoaded: true }) await Frames(1);
            player = Find(Field.Active);
            await Frames(90);
            eye = new Camera3D { Near = 5, Far = 60000, Fov = 40 };
            Field.Active.AddChild(eye);
            var all = shown.Map.Entities;
            if (Arg("--paused") != null) await Still("paused", all.Where(e => e.PausesActor && e.Bool("IsVisible", true)).ToArray(), 2);
            if (Arg("--loops") != null) { await Wait(20); await Still("loops", all.Where(e => e.LoopsControllers).ToArray(), 1.3); }
            if (Arg("--fade") is { } s) await Fade(all.ToArray(), float.Parse(s, System.Globalization.CultureInfo.InvariantCulture));
            if (Arg("--shadows") != null) await Shadows();
            if (Arg("--walk") != null) await Walk();
            if (Arg("--break") != null) await Break(all.ToArray());
        }
        catch (Exception e) { GD.PrintErr(e.ToString()); rc = 1; }
        GetTree().Quit(rc);
    }

    static Player Find(Node n)
    {
        if (n is Player p) return p;
        for (int i = 0; i < n.GetChildCount(); i++) if (Find(n.GetChild(i)) is { } q) return q;
        return null;
    }

    public override void _PhysicsProcess(double delta) { if (hold is { } h && player != null) player.GlobalPosition = h; }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Wait(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

    void Shot(string name)
    {
        string f = System.IO.Path.Combine(dir, $"{field}_{name}.png");
        GetViewport().GetTexture().GetImage().SavePng(f);
        GD.Print($"object settings shot: {f}");
    }

    /// <summary>The three entities nearest to each other, from the front of the first, two shots <paramref name="apart"/> s apart.</summary>
    async Task Still(string what, FieldEntity[] of, double apart)
    {
        if (of.Length == 0) { GD.Print($"object settings shot: no {what} entity on {field}"); return; }
        Vector3 At(FieldEntity e) => FieldBuilder.ToGodotPoint(e.Position);
        var hub = of.OrderBy(e => of.Select(o => At(o).DistanceTo(At(e))).OrderBy(d => d).Take(4).Sum()).First();
        var near = of.OrderBy(o => At(o).DistanceTo(At(hub))).Take(4).Where(o => At(o).DistanceTo(At(hub)) < 700).ToArray();
        var mid = near.Aggregate(Vector3.Zero, (s, e) => s + At(e)) / near.Length + new Vector3(0, 80, 0);
        double yaw = hub.RotationDeg.Z * Math.PI / 180;
        var front = FieldBuilder.ToGodotPoint(new Vec3(Math.Sin(yaw), -Math.Cos(yaw), 0));
        float back = 450 + near.Max(e => At(e).DistanceTo(mid)) * 1.6f;
        eye.LookAtFromPosition(mid + (front + new Vector3(0, 0.45f, 0)).Normalized() * back, mid, Vector3.Up);
        eye.MakeCurrent();
        await Frames(30);
        Shot(what + "_1");
        await Wait(apart);
        Shot(what + "_2");
        GD.Print($"object settings shot: {what} {field}: {string.Join(", ", near.Select(e => e.Name))}");
        eye.ClearCurrent();
    }

    /// <summary>The player behind an object of that strength: the background fade off, then on.</summary>
    async Task Fade(FieldEntity[] all, float strength)
    {
        var fade = Field.Active.Fade;
        var cam = GetViewport().GetCamera3D();
        var toEye = cam.GlobalPosition - player.GlobalPosition;
        var want = all.Where(e => e.FadeOutAlpha == strength).Select(e => (E: e, B: fade.TargetBound(e))).Where(x => x.B is { Radius: > 60 and < 700 }).ToList();
        GD.Print($"object settings shot: {want.Count} objects at {strength} on {field}");
        var start = player.GlobalPosition;
        int shots = 0;
        foreach (var (e, b) in want.OrderBy(x => x.B.Value.Centre.DistanceTo(start)).Take(400).OrderByDescending(x => x.B.Value.Radius).Take(60))
        {
            var bd = b.Value;
            hold = bd.Centre - toEye.Normalized() * (bd.Radius + 120) - new Vector3(0, 60, 0);
            fade.SetUserFlags(0);
            await Wait(1.2);
            fade.SetUserFlags(1);
            await Wait(1.2);
            if (!fade.Holds(e)) continue;
            Shot($"fade_{shots}_on");
            GD.Print($"object settings shot: {field} {e.Name} at {strength}: {fade.FadeMaterials(e).Count} parts");
            fade.SetUserFlags(0);
            await Wait(1.2);
            Shot($"fade_{shots}_off");
            fade.SetUserFlags(1);
            if (++shots == 5) break;
        }
        hold = null;
    }

    /// <summary>The shadows of placed objects that cast from the node that draws them, while the fade holds them.</summary>
    async Task Shadows()
    {
        var f = Field.Active;
        var cells = player.Cubes.Cells;
        cells.InstallObjectOf = Net.LiveSession.InstallObjectOf;
        foreach (var (what, id, key) in new[] { ("tree", 50200005, Ms2.Ui.CubeCell.Key(-5, -7, 1)), ("fence", 50200996, Ms2.Ui.CubeCell.Key(-9, -5, 1)) })
        {
            cells.Place(key, new Ms2.Net.Packets.CubeItemInfo { ItemId = id }, _ => true, 0);
            await Wait(1);
            var e = f.PlacedCubes.EntityAt(key);
            if (e == null || f.Fade.TargetBound(e) is not { } b) { GD.Print($"object settings shot: {what}: no fade target"); continue; }
            f.Fade.SetUserFlags(0);   // no test of the camera: only the fades asked for here
            eye.LookAtFromPosition(b.Centre + new Vector3(0.5f, 0.9f, 1).Normalized() * (b.Radius * 2 + 500), b.Centre, Vector3.Up);
            eye.MakeCurrent();
            await Wait(1);
            Shot(what + "_1_before");
            f.Fade.FadeOutNow(e);
            await Wait(1.2);
            GD.Print($"object settings shot: {what}: {f.Fade.FadeMaterials(e).Count} parts, {f.Fade.HeldShadows(e).Count} shadow copies, map object shadows {FieldShadows.MapObjects}");
            Shot(what + "_2_held");
            f.Fade.ApplyNone();
            await Wait(1.5);
            Shot(what + "_3_after");
            eye.ClearCurrent();
        }
        f.Fade.SetUserFlags(1);
    }

    /// <summary>A group of breakable actors hidden at once (state 4), a picture every 100 ms. Needs MS2_BREAKABLE_STATE set (a name no marker has).</summary>
    async Task Break(FieldEntity[] all)
    {
        var f = Field.Active;
        var markers = player.Platforms;
        Vector3 At(FieldEntity e) => FieldBuilder.ToGodotPoint(e.Position);
        var of = all.Where(e => f.Breakables.ActorShown(e) != null && markers.Find(e.Raw?.Id) != null).ToArray();
        if (of.Length == 0) { GD.Print($"object settings shot: no breakable actor on {field}"); return; }
        var hub = of.OrderBy(e => of.Select(o => At(o).DistanceTo(At(e))).OrderBy(d => d).Take(6).Sum()).First();
        var mid = At(hub) + new Vector3(0, 60, 0);
        // the first of eight sides with nothing between the camera and the group
        var from = mid;
        float clear = float.MaxValue;
        for (int i = 0; i < 8 && clear > 300; i++)
        {
            float turn = i * Mathf.Pi / 4 + 0.3f;
            var at = mid + new Vector3(Mathf.Sin(turn), 1.1f, Mathf.Cos(turn)).Normalized() * 1200;
            using var ray = PhysicsRayQueryParameters3D.Create(at, mid);
            using var hit = eye.GetWorld3D().DirectSpaceState.IntersectRay(ray);
            float left = hit.Count == 0 ? 0 : hit["position"].AsVector3().DistanceTo(mid);
            if (left < clear) { clear = left; from = at; }
        }
        eye.LookAtFromPosition(from, mid, Vector3.Up);
        eye.MakeCurrent();
        await Wait(2);
        void To(byte state) => markers.Apply(new Ms2.Net.Packets.BreakableUpdate(1, of.Select(e => new Ms2.Net.Packets.BreakableEntry(markers.Find(e.Raw.Id).Name, state, 1, 0, 0)).ToArray()));
        var images = new System.Collections.Generic.List<(string, Image)> { ("break_0_before", GetViewport().GetTexture().GetImage()) };
        ulong t0 = Time.GetTicksUsec();
        To(4);
        double start = (Time.GetTicksUsec() - t0) / 1000.0, worst = 0;
        ulong last = t0;
        for (int next = 0; next <= 600;)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            ulong now = Time.GetTicksUsec();
            worst = Math.Max(worst, (now - last) / 1000.0);
            if (now - t0 >= (ulong)next * 1000) { images.Add(($"break_{(now - t0) / 1000:0000}ms", GetViewport().GetTexture().GetImage())); next += 100; now = Time.GetTicksUsec(); }
            last = now;
        }
        await Wait(1);
        To(2);
        await Wait(0.3);
        images.Add(("break_9_back", GetViewport().GetTexture().GetImage()));
        foreach (var (name, image) in images) image.SavePng(System.IO.Path.Combine(dir, $"{field}_{name}.png"));
        GD.Print($"object settings shot: {field}: {of.Length} breakable actors hidden at once in {start:0.00} ms, the longest frame {worst:0.0} ms");
        eye.ClearCurrent();
    }

    async Task Walk()
    {
        var clip = Field.Active.Clip;
        await Wait(1);
        (double Draws, double Objects, double Nodes) Count() => (Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame),
            Performance.GetMonitor(Performance.Monitor.RenderTotalObjectsInFrame), Performance.GetMonitor(Performance.Monitor.ObjectNodeCount));
        var on = Count();
        int hidden = clip.Hidden, systems = clip.HiddenSystems;
        clip.Off = true;
        await Wait(1);
        var off = Count();
        clip.Off = false;
        await Wait(1);
        GD.Print($"object settings shot: {field} from the start point: {hidden} of {clip.Count} hidden with {systems} particle systems; draw calls {on.Draws:0} (without the rule {off.Draws:0}), "
            + $"drawn objects {on.Objects:0} ({off.Objects:0}), nodes {on.Nodes:0}");
        int was = clip.Hidden, moves = 0;
        var from = player.GlobalPosition;
        var side = new Vector3(1, 0, 0);
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i <= 900; i++)
            {
                hold = from + side * (pass == 0 ? i * 4 : (900 - i) * 4) + new Vector3(0, 300, 0);
                await Frames(1);
                if (clip.Hidden == was) continue;
                moves++;
                GD.Print($"object settings shot: walk {hold.Value.DistanceTo(from):0}: {was} -> {clip.Hidden} hidden, last changed at {clip.LastChange:0} of {clip.LastBorder:0}");
                was = clip.Hidden;
            }
        hold = null;
        GD.Print($"object settings shot: {field} walk: {moves} changes");
    }
}
