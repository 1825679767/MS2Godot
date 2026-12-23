using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Sweep (res://tests/effect_finite_sweep.tscn, headless, game data): every effect nif of the data set is played over its
/// length and faded out, and at each step every draw of it that is shown must have a finite distance to the camera: its
/// transform, its box and its sorting offset hold no NaN and no infinity (the engine's sort of the transparent draws dies on a
/// NaN, GitHub issue #249; AlphaSortGuard). Each effect plays under four placements, each with a camera of its own: a turned and scaled
/// one, one seen from exactly above, one with the camera on the effect's own place and one collapsed to scale 0 from half time on.
/// <c>--models Npc|Map|Item|Tool|Character</c> builds each model of that archive instead and poses it with every
/// animation of its folder at five times. <c>--shard I/N</c> takes every Nth nif, <c>--only TEXT</c> the names holding it. Prints each nif and draw that fails, once per
/// cause. Quits with 0 when all hold, else 1.
/// </summary>
public partial class EffectFiniteSweep : Node
{
    const string Archive = "Resource/Model/Effect";
    const float Step = 1f / 30;   // the files' key times are multiples of it
    const double MostSeconds = 4;
    static readonly string[] Places = { "turned", "above", "at the camera", "collapsing" };

    readonly SortedDictionary<string, string> fails = new(StringComparer.Ordinal);
    long looks;

    static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    /// <summary>What of this draw is not finite, or null.</summary>
    static string Broken(GeometryInstance3D g)
    {
        var at = g.GlobalTransform;
        if (!at.IsFinite()) return "transform";
        if (!float.IsFinite(g.SortingOffset)) return "sorting offset";
        var box = g.CustomAabb;
        if (box.Size == Vector3.Zero)
            box = g is MultiMeshInstance3D { Multimesh: { } mm } ? mm.CustomAabb : g is MeshInstance3D { Mesh: { } mesh } ? mesh.GetAabb() : g.GetAabb();
        // the engine's sort point: the transformed box's centre
        return Finite(at * box.GetCenter()) && Finite(box.Size) ? null : "box";
    }

    void Look(Node n, string entry, string place, double t)
    {
        if (n is Node3D { Visible: false }) return;
        if (n is Skeleton3D sk)
            for (int b = 0; b < sk.GetBoneCount(); b++)
                if (!sk.GetBoneGlobalPose(b).IsFinite()) Fail(entry, "bone " + b, place, t, "pose");
        if (n is GeometryInstance3D g)
        {
            looks++;
            if (Broken(g) is { } what) Fail(entry, n.Name, place, t, what);
        }
        for (int i = 0, c = n.GetChildCount(); i < c; i++) Look(n.GetChild(i), entry, place, t);
    }

    void Fail(string entry, string draw, string place, double t, string what) =>
        fails.TryAdd($"{entry} [{draw}] {what}", $"first at {t:0.###} s, {place}");

    public override void _Ready()
    {
        try { Run(); }
        catch (Exception e) { GD.Print("effect finite: FAIL " + e); GetTree().Quit(1); }
    }

    void Run()
    {
        var args = OS.GetCmdlineUserArgs();
        string Arg(string name) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : null;
        var shard = (Arg("--shard") ?? "0/1").Split('/').Select(int.Parse).ToArray();
        var only = Arg("--only");
        var packs = PackSet.Shared(Settings.DataDir);
        var spec = ModelBuilder.SharedSpec(Settings.NifXml);
        var builder = new ModelBuilder(spec, packs) { TextureArchives = Array.Empty<string>() };   // no textures: only places are read
        if (Arg("--models") is { } kind) { Models(kind, packs, spec, builder, shard, only); return; }
        var entries = packs.List(Archive).Where(e => e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)).OrderBy(e => e, StringComparer.Ordinal)
            .Where((e, i) => i % shard[1] == shard[0] && (only == null || e.Contains(only, StringComparison.OrdinalIgnoreCase))).ToList();

        // one view per placement, so each has its own camera
        var hosts = new Node3D[Places.Length];
        for (int k = 0; k < hosts.Length; k++)
        {
            var view = new SubViewport { Size = new Vector2I(8, 8), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
            AddChild(view);
            view.AddChild(hosts[k] = new Node3D { Position = new Vector3(100, 20, -50) });
            if (k == 0) { hosts[k].RotationDegrees = new Vector3(20, 130, 5); hosts[k].Scale = Vector3.One * 1.5f; }
            var cam = new Camera3D { Current = true, Far = 20000 };
            view.AddChild(cam);
            cam.Position = hosts[k].Position + (k switch { 0 or 3 => new Vector3(300, 420, 610), 1 => new Vector3(0, 800, 0), _ => Vector3.Zero });
            cam.RotationDegrees = k switch { 0 or 3 => new Vector3(-35, 26, 0), 1 => new Vector3(-90, 0, 0), _ => Vector3.Zero };
        }

        int played = 0, unread = 0;
        foreach (var entry in entries)
        {
            EffectScene scene;
            try { scene = EffectScene.Load(NifFile.Load(spec, packs.Read(Archive, entry))); }
            catch (Exception) { unread++; continue; }   // the loader's own tests name these
            played++;
            double end = Math.Clamp(scene.Duration, 0.5, MostSeconds);
            var fxs = hosts.Select((h, k) =>
            {
                h.Scale = k == 0 ? Vector3.One * 1.5f : Vector3.One;
                var fx = new EffectInstance(scene, builder, (float)end + 1, 1 + k) { ProcessMode = ProcessModeEnum.Disabled, Release = _ => { } };
                h.AddChild(fx);
                return fx;
            }).ToArray();
            int steps = (int)Math.Round(end / Step);
            for (int s = 0; s <= steps + 6; s++)
            {
                if (s == steps / 2) hosts[3].Scale = Vector3.Zero;
                try
                {
                    foreach (var fx in fxs)
                    {
                        if (s == steps) fx.StartFadeOut(5 * Step);
                        fx.StepBy(Step);
                    }
                    EffectInstance.AlphaKeys();
                }
                catch (Exception e) { Fail(entry, "step", "any", s * Step, e.GetType().Name + " " + e.Message + " " + e.StackTrace?.Split('\n').FirstOrDefault()?.Trim()); break; }
                for (int k = 0; k < fxs.Length; k++) if (!fxs[k].Finished) Look(fxs[k], entry, Places[k], (s + 1) * Step);
            }
            foreach (var fx in fxs) fx.Free();
        }
        foreach (var (what, where) in fails) GD.Print($"effect finite: {what}: {where}");
        if (played == 0) fails["no effect"] = "nothing played";
        GD.Print($"effect finite: {played} effects played, {unread} not read, {looks} draws looked at, {fails.Count} broken: {(fails.Count == 0 ? "PASS" : "FAIL")}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    /// <summary>The models of an archive (Npc, Map, Item, Tool, Character) as they are built, and in every animation of their
    /// own folder at five times each: the bones' poses, the meshes' transforms and their boxes.</summary>
    void Models(string kind, PackSet packs, NifSpec spec, ModelBuilder builder, int[] shard, string only)
    {
        string archive = "Resource/Model/" + kind;
        var all = packs.List(archive).OrderBy(e => e, StringComparer.Ordinal).ToList();
        static string Folder(string e) => e[..(e.LastIndexOf('/') + 1)];
        var clips = all.Where(e => e.EndsWith(".kf", StringComparison.OrdinalIgnoreCase)).ToLookup(Folder);
        var entries = all.Where(e => e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase))
            .Where((e, i) => i % shard[1] == shard[0] && (only == null || e.Contains(only, StringComparison.OrdinalIgnoreCase))).ToList();
        var host = new Node3D { Position = new Vector3(100, 20, -50), RotationDegrees = new Vector3(20, 130, 5), Scale = Vector3.One * 1.5f };
        AddChild(host);
        int built = 0, unread = 0, played = 0;
        foreach (var entry in entries)
        {
            ModelData md;
            try { md = ModelData.Load(NifFile.Load(spec, packs.Read(archive, entry))); }
            catch (Exception) { unread++; continue; }   // the loader's own tests name these
            built++;
            var root = builder.Build(md, "m" + built);
            host.AddChild(root);
            Look(root, entry, "as built", 0);
            if (md.Bones.Count > 0 && root.GetNodeOrNull<AnimationPlayer>("Model/AnimationPlayer") is { } player)
                foreach (var clip in clips[Folder(entry)])
                {
                    Animation anim;
                    try { anim = ModelBuilder.BuildAnimation(KfAnimation.Load(NifFile.Load(spec, packs.Read(archive, clip))), md); }
                    catch (Exception) { unread++; continue; }
                    played++;
                    if (!player.HasAnimationLibrary("sweep")) player.AddAnimationLibrary("sweep", new AnimationLibrary());
                    player.GetAnimationLibrary("sweep").AddAnimation("clip", anim);
                    player.Play("sweep/clip");
                    for (int k = 0; k < 5; k++)
                    {
                        player.Seek(anim.Length * k / 4, true);
                        Look(root, entry, clip[(clip.LastIndexOf('/') + 1)..], anim.Length * k / 4);
                    }
                    player.Stop();
                    player.GetAnimationLibrary("sweep").RemoveAnimation("clip");
                }
            root.Free();
        }
        foreach (var (what, where) in fails) GD.Print($"model finite: {what}: {where}");
        if (built == 0) fails["no model"] = "nothing built";
        GD.Print($"model finite: {kind}: {built} models, {played} animations, {unread} not read, {looks} draws looked at, {fails.Count} broken: {(fails.Count == 0 ? "PASS" : "FAIL")}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
