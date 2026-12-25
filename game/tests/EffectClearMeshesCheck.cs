using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// An effect mesh at alpha 0 is not drawn (EffectInstance.Draw), and nothing seen changes by it (res://tests/
/// effect_clear_meshes.tscn, in a window; MS2_DATA, MS2_NIFXML). An even sample of the effect files that have such a mesh
/// (MS2_CLEAR_FILES, default 200; the maps', the gear's and the skills' folders alike; MS2_CLEAR_PART=i/n: the i-th of n samples
/// that share no file) runs for four seconds. At every step a
/// mesh is drawn exactly when the effect shows it and it is not clear, so also in the first step its alpha leaves 0. At six
/// moments the stopped effect is drawn with the clear meshes and without: the same picture, but for the order of meshes of one
/// depth (<see cref="ClearMeshes.Range"/>). The control, the drawn meshes left out instead, must change half the pictures or
/// more. Quits with 0.
/// </summary>
public partial class EffectClearMeshesCheck : Node
{
    const string Archive = "Resource/Model/Effect";

    public override async void _Ready()
    {
        var fails = new List<string>();
        try
        {
            var packs = PackSet.Shared(Settings.DataDir);
            var spec = ModelBuilder.SharedSpec(Settings.NifXml);
            var builder = new ModelBuilder(spec, packs);
            RenderingServer.RenderLoopEnabled = false;
            var screen = new SubViewport { Size = new Vector2I(320, 320), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
            AddChild(screen);
            screen.AddChild(new MeshInstance3D { Mesh = new PlaneMesh { Size = new Vector2(8000, 8000) }, Position = new Vector3(0, -400, 0),
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.35f, 0.4f, 0.3f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded } });
            var cam = new Camera3D { Far = 20000, Fov = 40, Compositor = Ms2Bloom.GammaOut() };
            screen.AddChild(cam);
            cam.Current = true;
            string shot = System.Environment.GetEnvironmentVariable("MS2_CLEAR_SHOT");
            int most = int.TryParse(System.Environment.GetEnvironmentVariable("MS2_CLEAR_FILES"), out int f) ? f : 200;
            var all = packs.List(Archive).Where(n => n.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToList();
            int files = 0, compared = 0, withClear = 0, changed = 0, controls = 0, controlChanged = 0, steps = 0, rises = 0, unread = 0;
            var folders = new SortedDictionary<string, (int Files, int Clear)>();
            var part = (System.Environment.GetEnvironmentVariable("MS2_CLEAR_PART") ?? "0/1").Split('/').Select(int.Parse).ToArray();
            int every = Math.Max(part[1], all.Count / (most * 2));
            foreach (var name in all.Where((_, i) => i % every == part[0] * every / part[1]))
            {
                if (files >= most) break;
                EffectScene scene;
                try { scene = EffectScene.Load(NifFile.Load(spec, packs.Read(Archive, name))); }
                catch (Exception) { unread++; continue; }
                if (scene.Meshes.Count == 0) continue;
                var fx = new EffectInstance(scene, builder, 3, 1);
                screen.AddChild(fx);
                fx.SetProcess(false);
                fx.FileSpace = Transform3D.Identity;
                files++;
                string folder = name.Split('/')[0].ToLowerInvariant();
                folders[folder] = (folders.GetValueOrDefault(folder).Files + 1, folders.GetValueOrDefault(folder).Clear);
                Look(cam, fx);
                for (int i = 0; i < 240 && !fx.Finished; i++)
                {
                    int before = ClearMeshes.Of(fx).Count(m => m.Clear);
                    fx._Process(1.0 / 60);
                    steps++;
                    int now = 0;
                    foreach (var m in ClearMeshes.Of(fx))
                    {
                        if (m.Clear) now++;
                        if (m.Shown && m.Alpha > 0 && !m.Node.Visible) { fails.Add($"{name} step {i}: a mesh of alpha {m.Alpha} is not drawn"); break; }
                        if (!m.Shown && m.Node.Visible) { fails.Add($"{name} step {i}: a hidden mesh is drawn"); break; }
                    }
                    if (now < before) rises++;
                    if (i % 40 != 7) continue;
                    compared++;
                    if (now == 0) continue;
                    withClear++;
                    folders[folder] = (folders[folder].Files, folders[folder].Clear + 1);
                    var one = new List<EffectInstance> { fx };
                    var with = ClearMeshes.Range(screen, one, true, 3);
                    var without = ClearMeshes.Range(screen, one, false, 3);
                    var (n, d) = ClearMeshes.Apart(with, without);
                    if (n > 0)
                    {
                        var (again, _) = ClearMeshes.Apart(with, ClearMeshes.Range(screen, one, true, 3));
                        changed++;
                        fails.Add($"{name} step {i}: {n} pixels differ by up to {d} without its {now} clear meshes ({again} when they are drawn again): " + string.Join("; ", ClearMeshes.Of(fx).Where(m => m.Clear).Select(m => $"{m.Node.Name} {((ShaderMaterial)m.Node.MaterialOverride)?.Shader?.Code.Split('\n').FirstOrDefault(l => l.StartsWith("render_mode"))}").Distinct()));
                        if (shot != null && changed <= 12)
                            foreach (var (tag, px) in new[] { ("with", with.Hi), ("without", without.Hi) })
                                using (var img = Image.CreateFromData(screen.Size.X, screen.Size.Y, false, Image.Format.Rgba8, px)) img.SavePng($"{shot}-{changed}-{tag}.png");
                    }
                    var others = ClearMeshes.Of(fx).Where(m => m.Node.IsVisibleInTree()).Select(m => m.Node).ToHashSet();
                    if (others.Count == 0) continue;
                    controls++;
                    if (ClearMeshes.Apart(with, ClearMeshes.Range(screen, one, true, 1, others)).Pixels > 0) controlChanged++;
                }
                screen.RemoveChild(fx);   // at once: the next effect is drawn alone
                fx.QueueFree();
                if (files % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            GD.Print($"effect clear meshes: {files} of {all.Count} files ({string.Join(", ", folders.Select(p => $"{p.Key} {p.Value.Files} with {p.Value.Clear} clear moments"))}; {unread} not read), {steps} steps, {rises} with a mesh coming up from alpha 0; " +
                     $"{withClear} of {compared} moments with clear meshes, {changed} pictures changed without them; control: {controlChanged} of {controls} changed");
            if (withClear < 50 || rises < 20) fails.Add("too few clear meshes for the check");
            if (controlChanged * 2 < controls) fails.Add("the control changes too few pictures");
        }
        catch (Exception e) { fails.Add(e.ToString()); }
        foreach (var f in fails.Take(20)) GD.PrintErr("effect clear meshes: FAIL " + f);
        GD.Print(fails.Count == 0 ? "effect clear meshes: PASS" : $"effect clear meshes: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    /// <summary>The camera takes in the effect's meshes, from the play camera's side.</summary>
    static void Look(Camera3D cam, EffectInstance fx)
    {
        Aabb? box = null;
        foreach (var m in ClearMeshes.Of(fx)) if (m.Node.IsInsideTree() && m.Node.GlobalTransform.IsFinite()) { var b = m.Node.GlobalTransform * m.Node.GetAabb(); box = box?.Merge(b) ?? b; }
        var at = box ?? new Aabb(new Vector3(-100, -100, -100), new Vector3(200, 200, 200));
        var mid = at.GetCenter();
        float far = Mathf.Clamp(at.Size.Length(), 60, 6000) * 1.4f;
        cam.LookAtFromPosition(mid + new Vector3(0.1f, 0.65f, 0.75f).Normalized() * far, mid);
    }
}

/// <summary>The meshes of an effect as EffectInstance holds them, and pictures with and without the clear ones.</summary>
static class ClearMeshes
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly FieldInfo meshes = typeof(EffectInstance).GetField("meshes", Any);
    static readonly Type state = typeof(EffectInstance).GetNestedType("MeshState", BindingFlags.NonPublic);
    static readonly FieldInfo node = state.GetField("Node", Any), shown = state.GetField("Shown", Any), drawn = state.GetField("Drawn", Any), alpha = state.GetField("LastAlpha", Any),
        ho = state.GetField("Ho", Any);

    /// <param name="Shown">The effect shows it.</param>
    /// <param name="Clear">Shown, and left out as nothing of it can be seen (while the checks do not draw it all the same).</param>
    /// <param name="Alpha">Its material's alpha; 1 for an _HO block's.</param>
    public readonly record struct State(MeshInstance3D Node, bool Shown, bool Clear, float Alpha);

    public static IEnumerable<State> Of(EffectInstance fx)
    {
        foreach (var ms in (System.Collections.IEnumerable)meshes.GetValue(fx))
            yield return new State((MeshInstance3D)node.GetValue(ms), (bool)shown.GetValue(ms), (bool)shown.GetValue(ms) && !(bool)drawn.GetValue(ms), ho.GetValue(ms) == null ? (float)alpha.GetValue(ms) : 1f);
    }

    static readonly FieldInfo systems = typeof(EffectInstance).GetField("systems", Any);
    static readonly Type system = typeof(EffectInstance).GetNestedType("PSys", BindingFlags.NonPublic);
    static readonly FieldInfo shading = system.GetField("Shading", Any), count = system.GetField("Count", Any), on = system.GetField("Shown", Any);
    /// <summary>The material alpha of each drawn quad system that has particles.</summary>
    public static IEnumerable<float> Quads(EffectInstance fx)
    {
        foreach (var ps in (System.Collections.IEnumerable)systems.GetValue(fx))
            if (shading.GetValue(ps) is { } sm && ho.GetValue(sm) == null && (int)count.GetValue(ps) > 0 && (bool)on.GetValue(ps)) yield return (float)alpha.GetValue(sm);
    }

    /// <summary>Whether clear meshes are drawn, on every effect at once.</summary>
    public static void DrawClear(IEnumerable<EffectInstance> effects, bool on)
    {
        EffectInstance.ClearDrawn = on;
        foreach (var fx in effects) fx.RedrawClear();
    }

    public static byte[] Draw(SubViewport screen)
    {
        RenderingServer.ForceDraw(false, 0);
        using var img = screen.GetTexture().GetImage();
        img.Convert(Image.Format.Rgba8);
        return img.GetData();
    }

    static readonly Random random = new(1);

    /// <summary>
    /// The stopped effects drawn <paramref name="times"/> times, with their clear meshes or without: the least and the most of
    /// each byte. Meshes of one depth change their order between two draws, so before each every mesh is switched off and then
    /// on again in a random order; what lies outside another state's range is a difference. <paramref name="without"/>: meshes
    /// left out as well.
    /// </summary>
    public static (byte[] Lo, byte[] Hi) Range(SubViewport screen, List<EffectInstance> effects, bool clear, int times, HashSet<MeshInstance3D> without = null)
    {
        DrawClear(effects, clear);
        var flip = effects.SelectMany(Of).Where(m => m.Shown).Select(m => (m.Node, m.Node.Layers)).ToList();
        byte[] lo = null, hi = null;
        for (int k = 0; k < times; k++)
        {
            foreach (var (g, _) in flip) g.Layers = 0;
            Draw(screen);
            foreach (var (g, l) in flip.OrderBy(_ => random.Next())) if (without?.Contains(g) != true) g.Layers = l;
            var a = Draw(screen);
            if (k == 0) { lo = a; hi = (byte[])a.Clone(); continue; }
            for (int i = 0; i < a.Length; i++) { if (a[i] < lo[i]) lo[i] = a[i]; if (a[i] > hi[i]) hi[i] = a[i]; }
        }
        foreach (var (g, l) in flip) g.Layers = l;
        DrawClear(effects, false);
        return (lo, hi);
    }

    /// <summary>The pixels whose values in the one state all lie more than 8 from those in the other, and the largest gap.</summary>
    public static (int Pixels, int Most) Apart((byte[] Lo, byte[] Hi) a, (byte[] Lo, byte[] Hi) b)
    {
        int n = 0, most = 0;
        for (int i = 0; i < a.Lo.Length; i += 4)
        {
            int d = 0;
            for (int k = 0; k < 3; k++) d = Math.Max(d, Math.Max(a.Lo[i + k] - b.Hi[i + k], b.Lo[i + k] - a.Hi[i + k]));
            if (d > 8) n++;
            most = Math.Max(most, d);
        }
        return (n, most);
    }
}
