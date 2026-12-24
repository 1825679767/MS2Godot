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
    // Notice board (ByProps self-animating function cube with noOutline), Toilet (copies-drawn function cube),
    // DarkWind (KFM function cube with EffectUVDistortionMaskWrap_HO detail slot), Tree (copies-drawn Transparency cube) — all in both data sets
    const int Notice = 50400242, Toilet = 50400054, DarkWind = 50710013, Tree = 50200005;

    sealed partial class ErrorCapture : Logger
    {
        readonly object sync = new();
        readonly List<string> errors = new();

        public int Count { get { lock (sync) return errors.Count; } }

        public string Summary() { lock (sync) return string.Join("; ", errors); }

        public override void _LogError(string function, string file, int line, string code, string rationale, bool editorNotify, int errorType,
            Godot.Collections.Array<ScriptBacktrace> scriptBacktraces)
        {
            if (errorType == (int)ErrorType.Warning) return;
            var text = !string.IsNullOrWhiteSpace(rationale) ? rationale : code;
            var first = (text ?? "").Trim().Split('\n')[0];
            lock (sync) errors.Add(string.IsNullOrEmpty(file) ? first : $"{first} ({System.IO.Path.GetFileName(file)}:{line})");
        }
    }

    ErrorCapture errorLog;
    readonly List<string> fails = new();
    readonly List<(string Name, Action Act, Action Verify)> steps = new();
    FieldBuilder fb;
    FieldProps props;
    OffscreenAnimation gate;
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
        errorLog = new ErrorCapture();
        OS.AddLogger(errorLog);
        old = System.Environment.GetEnvironmentVariable("MS2_PLACED_OLD") != null;
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var flats = new FlatLibrary(packs);
        var map = FieldMap.Load(packs, flats, MapName);
        var assets = AssetIndex.For(packs);
        AddChild(cam = new Camera3D { Compositor = Ms2Bloom.GammaOut() });   // the game's gamma conversion for views without bloom (GammaGuard)
        // point the camera at the plot cells so OffscreenAnimation keeps the placed props in view while testing playback
        cam.GlobalPosition = new Vector3(-750f, 600f, 1500f);
        cam.LookAt(new Vector3(-750f, 150f, 750f), Vector3.Up);
        // as Field builds a house: the props take the animated models (FieldContents), the fade is made before the cubes
        gate = new OffscreenAnimation { Enabled = true };
        AddChild(gate);
        props = new FieldProps(builder) { Gate = gate };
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
        if (!old)
        {
            draws.PlacedNode = cubes.NodeAt;
            cubes.NodeChanged = draws.RefreshPlaced;
        }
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
            Shadows(e, $"fence {Fence}", () => fade.FadingProps(e).Count(p => p.Node.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off));
        }));
        int gateBeforeRemove = 0, gateAfterRemove = 0, gateAfterRemoveFaded = 0;
        steps.Add(("remove", () =>
        {
            gateBeforeRemove = gate.Count;
            earlyEntity = cubes.EntityAt(early);
            cells.RemoveCube(early, true);
            gateAfterRemove = gate.Count;
        }, () =>
        {
            Expect(cubes.NodeAt(early) == null, "the removed fence has no node");
            Expect(!fade.IsTarget(earlyEntity), "the removed fence left the fade");
            Expect(props.NodeOf(earlyEntity) == null && props.MeshesOf(earlyEntity).Count == 0, "the removed fence left the props");
            Expect(gateAfterRemove == gateBeforeRemove - 1 && gate.Count == gateBeforeRemove - 1,
                $"the removed fence left OffscreenAnimation immediately ({gateBeforeRemove} -> {gateAfterRemove} immediately, {gate.Count} after)");
        }));
        steps.Add(("remove faded", () =>
        {
            earlyEntity = cubes.EntityAt(late);
            cells.RemoveCube(late, true);
            gateAfterRemoveFaded = gate.Count;
        }, () =>
        {
            Expect(!fade.IsTarget(earlyEntity) && !fade.Holds(earlyEntity), "the removed faded fence left the fade");
            Expect(fade.Faded == 0, $"no fade left running ({fade.Faded})");
            Expect(gateAfterRemoveFaded == 0 && gate.Count == 0,
                $"no placed prop left in OffscreenAnimation ({gateAfterRemoveFaded} immediately, {gate.Count} after)");
        }));
        int speaker = Key(-5, -9, 1), disco = Key(-9, -9, 1), fence = Key(-5, -5, 1), notice = Key(-7, -9, 1), toilet = Key(-7, -7, 1), darkWind = Key(-9, -7, 1), tree = Key(-5, -7, 1);
        steps.Add(("outline", () =>
        {
            cells.Place(speaker, Item(Speaker), Exists, 0);
            cells.Place(disco, Item(DiscoBall), Exists, 0);
            cells.Place(fence, Item(Fence), Exists, 0);
            cells.Place(notice, Item(Notice), Exists, 0);
            cells.Place(toilet, Item(Toilet), Exists, 0);
            cells.Place(darkWind, Item(DarkWind), Exists, 0);
            cells.Place(tree, Item(Tree), Exists, 0);
        }, () =>
        {
            foreach (var (key, what, expectNoOutline) in new[]
            {
                (speaker, $"speaker {Speaker}", false),
                (disco, $"disco ball {DiscoBall}", true),
                (fence, $"fence {Fence} (drawn by the props)", true),
                (notice, $"notice {Notice} (self-animating function cube)", true),
            })
            {
                var node = cubes.NodeAt(key);
                Expect(node != null, $"{what} placed");
                int before = draws.OutlineCopies;
                draws.HighlightPlaced(key, true);
                int copies = draws.OutlineCopies - before;
                Expect(copies > 0 && node != null && Outlines(node) == copies, $"{what}: highlighted, its outline copies drawn with it ({copies}, {(node == null ? 0 : Outlines(node))} under its node)");
                if (expectNoOutline && node != null)
                {
                    // meshes in a UserPropBuffer "noOutline" subtree: SetEntityHighlight's walk (util.cpp:1407-1409)
                    // skips them on both KFM actors (disco aura_01/aura_02) and FieldProps models (fence, notice board)
                    int skipped = 0, leaked = 0;
                    foreach (var mi in All<MeshInstance3D>(node))
                        if (mi.Layers != OutlinePass.Bit && ModelBuilder.IsNoOutline(mi.Mesh))
                        {
                            skipped++;
                            if (Outlines(mi) > 0) leaked++;
                        }
                    Expect(skipped > 0 && leaked == 0, $"{what}: noOutline meshes stay unoutlined ({skipped} tagged, {leaked} outlined)");
                }
                draws.HighlightPlaced(key, false);
                Expect(draws.OutlineCopies == before, $"{what}: the highlight off takes its outline away ({draws.OutlineCopies - before} left)");
            }
        }));
        // rotating or removing a highlighted non-KFM function cube (copies-drawn toilet or ByProps notice) refreshes its
        // outline on the replaced node instead of dropping it and leaking stale freed entries in outlinedPlaced
        steps.Add(("rotate highlighted", () => { }, () =>
        {
            foreach (var (key, what) in new[] { (toilet, $"toilet {Toilet} (copies)"), (notice, $"notice {Notice} (props)") })
            {
                var oldNode = cubes.NodeAt(key);
                Expect(oldNode != null, $"{what} placed for rotate");
                draws.HighlightPlaced(key, true);
                int before = draws.OutlineCopies;
                Expect(before > 0, $"{what}: highlighted before rotate ({before})");
                cells.Rotate(key, 90f);
                var newNode = cubes.NodeAt(key);
                Expect(newNode != null && !ReferenceEquals(newNode, oldNode), $"{what}: rotate replaced the node");
                Expect(draws.OutlineCopies > 0 && Outlines(newNode) == draws.OutlineCopies,
                    $"{what}: outline rebuilt on the rotated node ({draws.OutlineCopies} tracked, {Outlines(newNode)} under new node)");
                cells.RemoveCube(key, true);
                Expect(draws.OutlineCopies == 0, $"{what}: removing a highlighted cube clears its outline ({draws.OutlineCopies} left)");
            }
        }));
        // the disco ball's halo (ry_functobj_mirrorball_a01): an MS2StandardMaterial whose rainbow maps turn by their texture
        // transform and whose detail map (gradient_2, uv set 1) is the soft mask, colour x2 and alpha into the opacity
        // (MS2StandardMaterial::HandleDetailMap, ms2standardmaterial.cpp:681-694): its actor meshes draw character_lit's MAP_UV
        // form with the detail map on the second uv set, keep ModelBuilder.SourceOf for ActorPick/RemoteBakes, and bake UV2
        steps.Add(("disco maps", () => { }, () =>
        {
            var node = cubes.NodeAt(disco);
            int detail = 0, turned = 0, sourced = 0, bakedUv2 = 0;
            foreach (var mi in All<MeshInstance3D>(node))
            {
                if (mi.Layers == OutlinePass.Bit || mi.Mesh is not ArrayMesh am || am.GetSurfaceCount() == 0) continue;
                if (am.SurfaceGetMaterial(0) is not ShaderMaterial sm || !ModelBuilder.IsCharacterShader(sm.Shader)) continue;
                bool form = sm.Shader.Code.Contains(ModelBuilder.MapUvDefine, StringComparison.Ordinal);
                if (form && (bool)sm.GetShaderParameter("has_detail") && (bool)sm.GetShaderParameter("detail_uv2")
                    && (am.SurfaceGetFormat(0) & Mesh.ArrayFormat.FormatTexUV2) != 0 && (bool)sm.GetShaderParameter("detail_opacity"))
                {
                    detail++;
                    if (ModelBuilder.SourceOf(am, out var srcMesh))
                    {
                        sourced++;
                        using var bakeArr = ModelBuilder.MeshArrays(srcMesh, out _, uv2: ModelBuilder.DetailOnUv2(srcMesh));
                        if (bakeArr[(int)Mesh.ArrayType.TexUV2].VariantType != Variant.Type.Nil) bakedUv2++;
                    }
                }
                if (form && sm.GetShaderParameter("uv_tt_method").AsInt32Array() is { Length: > 0 } method && method[0] > 0)
                    turned++;
            }
            Expect(detail > 0, $"disco ball {DiscoBall}: meshes draw the detail map on uv set 1 into the opacity ({detail})");
            Expect(sourced == detail && bakedUv2 == detail, $"disco ball {DiscoBall}: DetailOnUv2 meshes keep SourceOf ({sourced}/{detail}) and bake UV2 ({bakedUv2}/{detail})");
            Expect(turned > 0, $"disco ball {DiscoBall}: meshes draw the base map through its texture transform ({turned})");
            // EffectUVDistortionMask*_HO actor meshes carry a detail-slot mask texture, not an NiStandardMaterial 2x diffuse tint
            var dwNode = cubes.NodeAt(darkWind);
            int hoChecked = 0, hoDetailOn = 0;
            foreach (var mi in All<MeshInstance3D>(dwNode))
            {
                if (mi.Layers == OutlinePass.Bit || mi.Mesh is not ArrayMesh am || am.GetSurfaceCount() == 0) continue;
                if (!ModelBuilder.SourceOf(am, out var srcMesh) || !srcMesh.Textures.ContainsKey("detail")) continue;
                if (ModelData.IsStandardMaterial(srcMesh.ActiveMaterial) || srcMesh.ActiveMaterial == null) continue;
                hoChecked++;
                if (am.SurfaceGetMaterial(0) is ShaderMaterial sm && sm.Shader.Code.Contains(ModelBuilder.MapUvDefine, StringComparison.Ordinal)
                    && (bool)sm.GetShaderParameter("has_detail"))
                    hoDetailOn++;
            }
            Expect(hoChecked > 0 && hoDetailOn == 0, $"darkwind {DarkWind}: _HO detail-slot meshes do not enable standard has_detail ({hoChecked} _HO checked, {hoDetailOn} enabled)");
        }));
        // the tomb of a player who died on the plot: the map's ground cubes and the placed ones carry their cube
        steps.Add(("tomb", () => { }, () =>
        {
            var space = GetWorld3D().DirectSpaceState;
            var ray = new RayQuery();
            // the speaker and the disco ball are furniture whose item is no cube prop: the ray meets them and the tomb stays with the player
            foreach (var (key, moves) in new[] { (Key(-3, -3, 1), true), (Key(-3, -5, 1), true), (speaker, false), (disco, false), (fence, true), (notice, true), (toilet, true), (tree, true) })
            {
                var (x, y, z) = CubeCell.Unpack(key);
                var at = new Vector3(x * 150 + 30, z * 150 + 400, -y * 150 - 25);
                var t = Movement.PlayerTombstone.Place(ray, space, default, cells, at);
                Expect(t.IsEqualApprox(moves ? new Vector3(x * 150, at.Y, -y * 150) : at), $"tomb over cell {x},{y}: at {t} for a player at {at}, {(moves ? "over the cube's middle" : "left there")}");
            }
        }));
        // a hidden copies-drawn placed fade target (SetAway / OnArea) is skipped by FieldFade's ray pick and Apply
        steps.Add(("hidden copies fade", () => { }, () =>
        {
            var e = cubes.EntityAt(tree);
            Expect(e != null && !cubes.ByPropsAt(tree) && fade.IsTarget(e), $"tree {Tree}: copies-drawn Transparency fade target");
            if (e == null || !fade.IsTarget(e) || fade.TargetBound(e) is not { } b) return;
            cam.GlobalPosition = b.Centre + new Vector3(0, 0, b.Radius + 300f);
            cam.LookAt(b.Centre, Vector3.Up);
            feet = b.Centre - new Vector3(0, 60f, b.Radius + 120f);
            cells.SendAway(tree, 10000, 1);
            fade.TestNow();
            Expect(!fade.Holds(e), $"tree {Tree}: hidden copies-drawn cube is not faded by camera ray");
            cells.TickAway(20000);
            fade.TestNow();
            Expect(fade.Holds(e), $"tree {Tree}: restored copies-drawn cube fades on camera ray");
            Shadows(e, $"tree {Tree}", () => All<MultiMeshInstance3D>(cubes.NodeAt(tree)).Count(m => m.CastShadow == GeometryInstance3D.ShadowCastingSetting.On));
            fade.Release(e);
        }));
    }

    /// <summary>A placed object drawn and cast by one node keeps its shadow while the fade holds it: a shadow-only copy at the
    /// place of each mesh <paramref name="casting"/> counts, none with the shadow level off, back with it, gone with the fade.</summary>
    void Shadows(FieldEntity e, string what, Func<int> casting)
    {
        cubes.ApplyShadowLevel(true); props.ApplyShadowLevel(true); fade.CastersChanged();
        int casters = casting();
        var held = fade.HeldShadows(e);
        Expect(casters > 0 && held.Count == casters, $"{what}: {held.Count} shadow copies while it fades, for its {casters} casting meshes");
        Expect(held.All(g => g.CastShadow == GeometryInstance3D.ShadowCastingSetting.ShadowsOnly && g.IsVisibleInTree() && g.MaterialOverride == null
                && (g is not MeshInstance3D m || m.Skin == null || m.GetNodeOrNull(m.Skeleton) is Skeleton3D)
                && (g is not MultiMeshInstance3D mm || mm.Multimesh.GetInstanceTransform(0).Basis.Determinant() != 0)
                && (g.GlobalTransform * g.GetAabb()).HasVolume()),
            $"{what}: its shadow copies are drawn into the shadow maps only, at its size");
        fade.StepFrame(10_000);
        Expect(held.All(g => g.IsVisibleInTree()), $"{what}: they stay at the floor");
        cubes.ApplyShadowLevel(false); props.ApplyShadowLevel(false); fade.CastersChanged();
        Expect(fade.HeldShadows(e).Count == 0, $"{what}: no shadow copy with the shadows of map objects off");
        cubes.ApplyShadowLevel(true); props.ApplyShadowLevel(true); fade.CastersChanged();
        Expect(fade.HeldShadows(e).Count == casters, $"{what}: its shadow copies are back with them");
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

    public override void _ExitTree()
    {
        if (errorLog != null) { OS.RemoveLogger(errorLog); errorLog.Dispose(); errorLog = null; }
    }

    void Finish()
    {
        SetProcess(false);
        int errCount = 0;
        string errText = "";
        if (errorLog != null)
        {
            OS.RemoveLogger(errorLog);
            errCount = errorLog.Count;
            if (errCount > 0) errText = ": " + errorLog.Summary();
            errorLog.Dispose();
            errorLog = null;
        }
        Expect(errCount == 0, $"no engine errors logged ({errCount}{errText})");
        GD.Print($"placed props: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
