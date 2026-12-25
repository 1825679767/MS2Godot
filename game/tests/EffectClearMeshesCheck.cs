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
/// effect_clear_meshes.tscn, in a window; MS2_DATA, MS2_NIFXML). An even sample of the effect files (MS2_CLEAR_FILES, default
/// 200; the maps', the gear's and the skills' folders alike; MS2_CLEAR_PART=i/n: the i-th of n samples that share no file;
/// MS2_CLEAR_ONLY=text: the files with it in their name) runs for four seconds, each in two worlds with the same seed: in one
/// the clear meshes are drawn, in the other they are not. At every step a mesh is drawn exactly when the effect shows it and it
/// is not clear (MS2_CLEAR_BOTH=1: both worlds draw them, for what differs without this). At six moments, and in the first eight steps in which a mesh comes up from alpha 0, both worlds are drawn
/// once: the same picture. The control, the second world without the meshes it draws, must differ in half the moments
/// or more (the rest show particles alone, or meshes that are black, or outside the picture). Quits with 0.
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
            EffectInstance.KeysPaused = true;   // written right before a draw, over the places in the sort given here
            SubViewport World()
            {
                var v = new SubViewport { Size = new Vector2I(320, 320), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
                AddChild(v);
                v.AddChild(new MeshInstance3D { Mesh = new PlaneMesh { Size = new Vector2(8000, 8000) }, Position = new Vector3(0, -400, 0),
                    MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.35f, 0.4f, 0.3f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded } });
                var c = new Camera3D { Far = 20000, Fov = 40, Compositor = Ms2Bloom.GammaOut() };
                v.AddChild(c);
                c.Current = true;
                return v;
            }
            var worlds = new[] { World(), World() };   // the clear meshes drawn, and not
            bool both = System.Environment.GetEnvironmentVariable("MS2_CLEAR_BOTH") == "1";
            string shot = System.Environment.GetEnvironmentVariable("MS2_CLEAR_SHOT");
            int most = int.TryParse(System.Environment.GetEnvironmentVariable("MS2_CLEAR_FILES"), out int f) ? f : 200;
            var all = packs.List(Archive).Where(n => n.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToList();
            string only = System.Environment.GetEnvironmentVariable("MS2_CLEAR_ONLY");
            int files = 0, compared = 0, first = 0, withClear = 0, changed = 0, controls = 0, controlChanged = 0, steps = 0, rises = 0, unread = 0;
            var folders = new SortedDictionary<string, (int Files, int Clear)>();
            var part = (System.Environment.GetEnvironmentVariable("MS2_CLEAR_PART") ?? "0/1").Split('/').Select(int.Parse).ToArray();
            int every = Math.Max(part[1], all.Count / (most * 2));
            foreach (var name in all.Where((_, i) => only != null ? all[i].Contains(only, StringComparison.OrdinalIgnoreCase) : i % every == part[0] * every / part[1]))
            {
                if (files >= most) break;
                EffectScene scene;
                try { scene = EffectScene.Load(NifFile.Load(spec, packs.Read(Archive, name))); }
                catch (Exception) { unread++; continue; }
                if (scene.Meshes.Count == 0) continue;
                var pair = new EffectInstance[2];
                for (int w = 0; w < 2; w++)
                {
                    EffectInstance.ClearDrawn = w == 0 || both;
                    worlds[w].AddChild(pair[w] = new EffectInstance(scene, builder, 3, 1));
                    pair[w].SetProcess(false);
                    pair[w].FileSpace = Transform3D.Identity;
                    Look(worlds[w].GetCamera3D(), pair[w]);
                }
                var fx = pair[1];
                files++;
                string folder = name.Split('/')[0].ToLowerInvariant();
                folders[folder] = (folders.GetValueOrDefault(folder).Files + 1, folders.GetValueOrDefault(folder).Clear);
                var places = new[] { new Dictionary<GeometryInstance3D, float>(), new Dictionary<GeometryInstance3D, float>() };
                int firstHere = 0; bool controlled = false;
                for (int i = 0; i < 240 && !fx.Finished; i++)
                {
                    var before = ClearMeshes.Of(fx).Where(m => m.Clear).Select(m => m.Node).ToHashSet();
                    for (int w = 0; w < 2; w++) { EffectInstance.ClearDrawn = w == 0 || both; pair[w]._Process(1.0 / 60); ClearMeshes.Order(pair[w], places[w]); }
                    if (fx.Finished) break;   // it frees itself
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);   // the tree hands the moved nodes on at the end of its frame, as in the game
                    steps++;
                    int now = 0; bool rise = false;
                    foreach (var m in ClearMeshes.Of(fx))
                    {
                        if (m.Clear) now++;
                        if (m.Shown && m.Alpha > 0 && before.Contains(m.Node)) rise = true;
                        if (m.Shown && m.Alpha > 0 && !m.Node.Visible) { fails.Add($"{name} step {i}: a mesh of alpha {m.Alpha} is not drawn"); break; }
                        if (!m.Shown && m.Node.Visible) { fails.Add($"{name} step {i}: a hidden mesh is drawn"); break; }
                    }
                    if (rise) rises++;
                    bool moment = i % 40 == 7;
                    if (moment) compared++;
                    if (rise && firstHere < 8) { firstHere++; first++; }
                    else if (!moment || now == 0 && !both) continue;
                    if (now > 0) { withClear++; folders[folder] = (folders[folder].Files, folders[folder].Clear + 1); }
                    var (with, without) = ClearMeshes.Pictures(worlds);
                    var (n, d) = ClearMeshes.Apart(with, without);
                    if (n > 0)
                    {
                        changed++;
                        fails.Add($"{name} step {i}: {n} pixels differ by up to {d} without its {now} clear meshes{(rise ? ", one came up from alpha 0 in this step" : "")}");
                        if (shot != null && changed <= 12)
                            foreach (var (tag, px) in new[] { ("with", with), ("without", without) })
                                using (var img = Image.CreateFromData(320, 320, false, Image.Format.Rgba8, px)) img.SavePng($"{shot}-{changed}-{tag}.png");
                    }
                    if (controlled || now == 0) continue;
                    var others = ClearMeshes.Of(fx).Select(m => m.Node).Where(m => m.IsVisibleInTree()).Select(m => (m, m.Layers)).ToList();
                    if (others.Count == 0) continue;
                    controlled = true;
                    controls++;
                    foreach (var (m, _) in others) m.Layers = 0;
                    var (a, b) = ClearMeshes.Pictures(worlds);
                    foreach (var (m, l) in others) m.Layers = l;
                    if (ClearMeshes.Apart(a, b).Pixels > 0) controlChanged++;
                }
                for (int w = 0; w < 2; w++) { worlds[w].RemoveChild(pair[w]); pair[w].QueueFree(); }   // at once: the next effect is drawn alone
                if (files % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            GD.Print($"effect clear meshes: {files} of {all.Count} files ({string.Join(", ", folders.Select(p => $"{p.Key} {p.Value.Files} with {p.Value.Clear} clear moments"))}; {unread} not read), {steps} steps, {rises} with a mesh coming up from alpha 0; " +
                     $"{compared} moments and {first} of those steps, {withClear} with clear meshes: {changed} pictures changed without them; control: {controlChanged} of {controls} changed");
            if (only == null && !both && (withClear < 50 || rises < 20)) fails.Add("too few clear meshes for the check");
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

    static byte[] Draw(SubViewport screen)
    {
        RenderingServer.ForceDraw(false, 0);
        return Read(screen);
    }

    static byte[] Read(SubViewport screen)
    {
        using var img = screen.GetTexture().GetImage();
        img.Convert(Image.Format.Rgba8);
        return img.GetData();
    }

    /// <summary>
    /// Everything of the effect keeps a place of its own in the sort, in the order it was first seen (<paramref name="places"/>):
    /// blended meshes of one depth else change their order between two draws. Holds while the effects' own keys are paused.
    /// </summary>
    public static void Order(Node n, Dictionary<GeometryInstance3D, float> places)
    {
        if (n is GeometryInstance3D g)
        {
            if (!places.TryGetValue(g, out float at)) places[g] = at = (places.Count + 1) * 1e5f;   // past every distance
            if (g.SortingOffset != at) g.SortingOffset = at;
        }
        for (int i = 0, k = n.GetChildCount(true); i < k; i++) Order(n.GetChild(i, true), places);
    }

    /// <summary>Two worlds in one draw.</summary>
    public static (byte[], byte[]) Pictures(SubViewport[] worlds) => (Draw(worlds[0]), Read(worlds[1]));

    /// <summary>The stopped effects with their clear meshes or without.</summary>
    public static byte[] Picture(SubViewport screen, List<EffectInstance> effects, bool clear, HashSet<MeshInstance3D> without = null)
    {
        DrawClear(effects, clear);
        EffectInstance.KeysPaused = true;
        var places = new Dictionary<GeometryInstance3D, float>();
        var back = new List<(GeometryInstance3D G, float Offset, uint Layers)>();
        foreach (var fx in effects) foreach (var n in fx.FindChildren("*", nameof(GeometryInstance3D), true, false)) if (n is GeometryInstance3D g) back.Add((g, g.SortingOffset, g.Layers));
        foreach (var fx in effects) Order(fx, places);
        foreach (var (g, _, _) in back) if (g is MeshInstance3D m && without?.Contains(m) == true) g.Layers = 0;
        var picture = Draw(screen);
        foreach (var (g, o, l) in back) { g.SortingOffset = o; g.Layers = l; }
        EffectInstance.KeysPaused = false;
        DrawClear(effects, false);
        return picture;
    }

    /// <summary>The pixels that differ by more than 2 of 255 in a colour, and the largest difference.</summary>
    public static (int Pixels, int Most) Apart(byte[] a, byte[] b)
    {
        int n = 0, most = 0;
        for (int i = 0; i < a.Length; i += 4)
        {
            int d = 0;
            for (int k = 0; k < 3; k++) d = Math.Max(d, Math.Abs(a[i + k] - b[i + k]));
            if (d > 2) n++;
            most = Math.Max(most, d);
        }
        return (n, most);
    }
}
