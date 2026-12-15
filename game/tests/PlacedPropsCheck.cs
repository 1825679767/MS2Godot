using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/placed_props.tscn) of the placed cubes a house draws as scene entities (GitHub issue #174): CreateCube
/// makes a placed cube's entity as any entity (EntityWorldManager::FUN_1411ce7c0, entityworldmanager.cpp:253), so
/// <list type="bullet">
/// <item>a cube whose preset model animates itself (the Garden Party Acorn Fence, he_fi_prop_tgdfence_a01) is built by
/// world/FieldProps with its controllers playing, placed before the props' build (the house's own cubes) and after it (one
/// placed in the house), and its player advances over frames;</item>
/// <item>a cube whose preset sets MS2MapProperties Transparency (the fence again) is a camera fade target
/// (WorldService::FUN_141bbfe30, worldservice_1.cpp:3631-3659; only MS2EntityManagerService::CreateEntity excludes an
/// entity, ms2entitymanagerservice.cpp:167): faded now, its prop meshes draw the fade;</item>
/// <item>removed, the cube leaves the fade and the props;</item>
/// <item>a placed function cube the action key polls is outlined (FunctionCubeAction::vfunc_1 @0x14095ae90,
/// actionkeyobject.cpp:2054-2059; SetEntityHighlight, util.cpp:1426-1435), whatever draws it, and the outline goes as the
/// highlight ends (vfunc_3, :2112-2116);</item>
/// <item>the disco ball's actor meshes draw their detail map (the halo's soft mask on uv set 1) and their maps' texture
/// transforms.</item>
/// </list>
/// MS2_PLACED_OLD: the cubes layer without the props and the fade (the failing-before shape: the fence drawn as still copies
/// and never faded). Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when every check holds, else 1.
/// </summary>
public partial class PlacedPropsCheck : Node3D
{
    const string MapName = "62000000_UGC";
    // the Garden Party Acorn Fence (preset he_fi_prop_tgdfence_A01_, Transparency, its own NiTransformController), in both data sets
    const int Fence = 50200996;
    // the Twinkling Starlight Pink Bean Speaker and the Sparkling Disco Ball (function cubes with an on/off KFM)
    const int Speaker = 50400320, DiscoBall = 50400090;

    readonly List<string> fails = new();
    readonly List<(string Name, Action Act, Action Verify)> steps = new();
    FieldBuilder fb;
    FieldProps props;
    FieldFade fade;
    CubeCellMap cells;
    FieldCubes cubes;
    FieldInteractDraws draws;
    Camera3D cam;
    Vector3? feet;
    bool old;
    int step = -1, wait;

    static int Key(int x, int y, int z) => CubeCell.Key(x, y, z);
    static CubeItemInfo Item(int id) => new() { ItemId = id };
    static bool Exists(int id) => true;

    public override void _Ready()
    {
        old = System.Environment.GetEnvironmentVariable("MS2_PLACED_OLD") != null;
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var flats = new FlatLibrary(packs);
        var map = FieldMap.Load(packs, flats, MapName);
        var assets = AssetIndex.For(packs);
        AddChild(cam = new Camera3D());
        // as Field builds a house: the props take the animated models (FieldContents), the fade is made before the cubes
        props = new FieldProps(builder);
        fb = new FieldBuilder(packs, assets, builder) { IndexCubes = true, DrawsInstance = props.TakesModel };
        foreach (var _ in fb.BuildSteps(map)) { }
        AddChild(fb.World);
        fade = new FieldFade(fb.FadeDraws, () => feet, () => cam);
        AddChild(fade);
        fade.UseProps(props, fb.DrawnElsewhere, fb.ReactableElsewhere);
        cells = Movement.CubeGrid.From(map).Cells;
        cells.InstallObjectOf = Net.LiveSession.InstallObjectOf;
        AddChild(cubes = old ? new FieldCubes(fb, cells, flats, Net.LiveSession.ItemDataOf)
                             : new FieldCubes(fb, cells, flats, Net.LiveSession.ItemDataOf) { Props = props, Fade = fade });
        var people = new Node3D { Name = "Characters" };   // the KFM function cubes' actors (Field: contents.ActorParent)
        AddChild(people);
        cubes.BindSpawner(new FieldNpcs(packs, assets, builder), people);
        draws = new FieldInteractDraws(fb.InteractMeshDraws, fb.Colliders, fb.InteractReactableDraws, fb.InteractColliders)
            { OutlineParent = fb.Visuals, Outline = OutlinePass.Attach(this, cam) };
        if (!old) draws.PlacedNode = cubes.NodeAt;
        GD.Print($"placed props: {MapName}{(old ? ", OLD shape (no props, no fade)" : "")}");
        Steps();
    }

    void Steps()
    {
        int early = Key(-5, -5, 1), late = Key(-9, -5, 1);
        double earlyAt = 0;
        AnimationPlayer earlyPlayer = null;
        FieldEntity earlyEntity = null;
        // a cube of the house's own, placed before the props' build (Field: the cubes come with the enter, before FieldContents.Start)
        steps.Add(("place before build", () =>
        {
            cells.Place(early, Item(Fence), Exists, 0);
            props.Entities.AddRange(fb.DrawnElsewhere);
            AddChild(props.Build());
        }, () =>
        {
            earlyEntity = cubes.EntityAt(early);
            Expect(earlyEntity != null, $"fence {Fence} placed (an entity)");
            Expect(FieldBuilder.IsFadeTarget(earlyEntity), "the fence's preset sets Transparency");
            earlyPlayer = Animated(early, "fence placed before the props' build");
            earlyAt = earlyPlayer?.CurrentAnimationPosition ?? 0;
        }));
        steps.Add(("plays on", () => { }, () =>
        {
            if (earlyPlayer == null) return;
            Expect(GodotObject.IsInstanceValid(earlyPlayer) && earlyPlayer.CurrentAnimationPosition != earlyAt,
                $"the fence's controllers advance over frames ({earlyAt:0.###} s then {earlyPlayer.CurrentAnimationPosition:0.###} s)");
        }));
        steps.Add(("place after build", () => cells.Place(late, Item(Fence), Exists, 0), () => Animated(late, "fence placed after the props' build")));
        steps.Add(("fade", () => { }, () =>
        {
            var e = cubes.EntityAt(late);
            Expect(fade.IsTarget(e), "the placed fence is a camera fade target");
            if (!fade.IsTarget(e)) return;
            fade.FadeOutNow(e);
            Expect(fade.Holds(e), "the placed fence is held by its fade");
            Expect(fade.FadingProps(e).Count > 0, $"the placed fence's prop meshes draw the fade ({fade.FadingProps(e).Count})");
        }));
        steps.Add(("remove", () => { earlyEntity = cubes.EntityAt(early); cells.RemoveCube(early, true); }, () =>
        {
            Expect(cubes.NodeAt(early) == null, "the removed fence has no node");
            Expect(!fade.IsTarget(earlyEntity), "the removed fence left the fade");
            Expect(props.NodeOf(earlyEntity) == null && props.MeshesOf(earlyEntity).Count == 0, "the removed fence left the props");
        }));
        steps.Add(("remove faded", () => { earlyEntity = cubes.EntityAt(late); cells.RemoveCube(late, true); }, () =>
        {
            Expect(!fade.IsTarget(earlyEntity) && !fade.Holds(earlyEntity), "the removed faded fence left the fade");
            Expect(fade.Faded == 0, $"no fade left running ({fade.Faded})");
        }));
        int speaker = Key(-5, -9, 1), disco = Key(-9, -9, 1), fence = Key(-5, -5, 1);
        steps.Add(("outline", () =>
        {
            cells.Place(speaker, Item(Speaker), Exists, 0);
            cells.Place(disco, Item(DiscoBall), Exists, 0);
            cells.Place(fence, Item(Fence), Exists, 0);
        }, () =>
        {
            foreach (var (key, what) in new[] { (speaker, $"speaker {Speaker}"), (disco, $"disco ball {DiscoBall}"), (fence, $"fence {Fence} (drawn by the props)") })
            {
                var node = cubes.NodeAt(key);
                Expect(node != null, $"{what} placed");
                int before = draws.OutlineCopies;
                draws.HighlightPlaced(key, true);
                int copies = draws.OutlineCopies - before;
                Expect(copies > 0 && node != null && Outlines(node) == copies, $"{what}: highlighted, its outline copies drawn with it ({copies}, {(node == null ? 0 : Outlines(node))} under its node)");
                if (key == disco && node != null)
                {
                    // aura_01 and aura_02 carry UserPropBuffer "noOutline": SetEntityHighlight's walk (util.cpp:1407-1409)
                    // skips them, so only the opaque ball and stand get outline copies
                    int skipped = 0, leaked = 0;
                    foreach (var mi in All<MeshInstance3D>(node))
                        if (mi.Layers != OutlinePass.Bit && ModelBuilder.IsNoOutline(mi.Mesh))
                        {
                            skipped++;
                            if (Outlines(mi) > 0) leaked++;
                        }
                    Expect(skipped > 0 && leaked == 0, $"{what}: noOutline aura meshes stay unoutlined ({skipped} tagged, {leaked} outlined)");
                }
                draws.HighlightPlaced(key, false);
                Expect(draws.OutlineCopies == before, $"{what}: the highlight off takes its outline away ({draws.OutlineCopies - before} left)");
            }
        }));
        // the disco ball's halo (ry_functobj_mirrorball_a01): an MS2StandardMaterial whose rainbow maps turn by their texture
        // transform and whose detail map (gradient_2, uv set 1) is the soft mask, colour x2 and alpha into the opacity
        // (MS2StandardMaterial::HandleDetailMap, ms2standardmaterial.cpp:681-694): its actor meshes draw character_lit's MAP_UV
        // form with the detail map on the second uv set, which their mesh carries
        steps.Add(("disco maps", () => { }, () =>
        {
            var node = cubes.NodeAt(disco);
            int detail = 0, turned = 0;
            foreach (var mi in All<MeshInstance3D>(node))
            {
                if (mi.Layers == OutlinePass.Bit || mi.Mesh is not ArrayMesh am || am.GetSurfaceCount() == 0) continue;
                if (am.SurfaceGetMaterial(0) is not ShaderMaterial sm || !ModelBuilder.IsCharacterShader(sm.Shader)) continue;
                bool form = sm.Shader.Code.Contains(ModelBuilder.MapUvDefine, StringComparison.Ordinal);
                if (form && (bool)sm.GetShaderParameter("has_detail") && (bool)sm.GetShaderParameter("detail_uv2")
                    && (am.SurfaceGetFormat(0) & Mesh.ArrayFormat.FormatTexUV2) != 0 && (bool)sm.GetShaderParameter("detail_opacity"))
                    detail++;
                if (form && sm.GetShaderParameter("uv_tt_method").AsInt32Array() is { Length: > 0 } method && method[0] > 0)
                    turned++;
            }
            Expect(detail > 0, $"disco ball {DiscoBall}: meshes draw the detail map on uv set 1 into the opacity ({detail})");
            Expect(turned > 0, $"disco ball {DiscoBall}: meshes draw the base map through its texture transform ({turned})");
        }));
    }

    static IEnumerable<T> All<T>(Node n) where T : Node
    {
        if (n == null) yield break;
        if (n is T t) yield return t;
        for (int i = 0; i < n.GetChildCount(); i++)
            foreach (var c in All<T>(n.GetChild(i))) yield return c;
    }

    /// <summary>The placed cube at the key is drawn by the props, its ctrl animation playing; its player, else null.</summary>
    AnimationPlayer Animated(int key, string what)
    {
        Expect(cubes.ByPropsAt(key), $"{what}: drawn by the props");
        var node = cubes.NodeAt(key);
        var player = node == null ? null : Find<AnimationPlayer>(node);
        Expect(player is { } p && p.IsPlaying() && p.CurrentAnimation == "ctrl", $"{what}: its controllers play ({player?.CurrentAnimation ?? "no player"})");
        return player is { } q && q.IsPlaying() ? q : null;
    }

    /// <summary>The outline copies under the node (not yet freed).</summary>
    static int Outlines(Node n)
    {
        int count = n is MeshInstance3D { Layers: OutlinePass.Bit } && !n.IsQueuedForDeletion() ? 1 : 0;
        for (int i = 0; i < n.GetChildCount(); i++) count += Outlines(n.GetChild(i));
        return count;
    }

    static T Find<T>(Node n) where T : Node
    {
        if (n is T t) return t;
        for (int i = 0; i < n.GetChildCount(); i++)
            if (Find<T>(n.GetChild(i)) is { } f) return f;
        return null;
    }

    void Expect(bool ok, string what)
    {
        GD.Print($"placed props:   {(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) fails.Add(what);
    }

    public override void _Process(double delta)
    {
        if (wait > 0) { wait--; return; }
        if (step >= 0 && step < steps.Count)
        {
            try { steps[step].Verify(); }
            catch (Exception e) { fails.Add($"{steps[step].Name}: {e.InnerException ?? e}"); }
        }
        step++;
        if (step >= steps.Count) { Finish(); return; }
        GD.Print($"placed props: step {steps[step].Name}");
        try { steps[step].Act(); }
        catch (Exception e) { fails.Add($"{steps[step].Name}: {e.InnerException ?? e}"); }
        wait = 3;
    }

    void Finish()
    {
        SetProcess(false);
        GD.Print($"placed props: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
